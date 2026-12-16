using System;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// Hospital Admin authorization must be enforced by the caller.
// This stage records validated, blocked requests only. It never sends a
// gateway mutation, stores patient documents or posts financial adjustments.
public sealed class HospitalPaymentDisputeActionService
{
    private readonly AppDbContext _db;
    private readonly ILogger<HospitalPaymentDisputeActionService> _logger;

    public HospitalPaymentDisputeActionService(AppDbContext db,
        ILogger<HospitalPaymentDisputeActionService> logger)
    {
        _db = db;
        _logger = logger;
    }

    private static HospitalPaymentDisputeService.DisputeResult Replay(
        HospitalPaymentDisputeAction row, int userId, string action, string fingerprint)
    {
        if (row.RequestedByUserId != userId || row.ActionType != action ||
            row.RequestFingerprint != fingerprint)
            return new("Conflict", "Idempotency key belongs to a different request.", row.HospitalPaymentDisputeId);
        if (row.Status != "Blocked" || row.GatewayActionPerformed || row.GatewayActionVerified)
            return new("ReviewRequired", "Existing action requires reconciliation; do not resubmit.",
                row.HospitalPaymentDisputeId, new { actionId = row.Id, actionStatus = row.Status });
        return Blocked(row, true);
    }

    private static HospitalPaymentDisputeService.DisputeResult Blocked(
        HospitalPaymentDisputeAction row, bool reused) =>
        new("IntegrationPending", "Action recorded; no gateway mutation or financial adjustment performed.",
            row.HospitalPaymentDisputeId, new
            {
                actionId = row.Id,
                action = row.ActionType,
                actionStatus = row.Status,
                recorded = true,
                reused,
                gatewayActionPerformed = false
            });

    private Task<HospitalPaymentDispute?> FindAsync(int hospitalId, long disputeId, CancellationToken ct) =>
        _db.HospitalPaymentDisputes.AsNoTracking().SingleOrDefaultAsync(
            x => x.HospitalId == hospitalId && x.Id == disputeId, ct);

    private Task<HospitalPaymentDisputeAction?> FindActionAsync(int hospitalId, long disputeId,
        string key, CancellationToken ct) => _db.Set<HospitalPaymentDisputeAction>().AsNoTracking()
        .SingleOrDefaultAsync(x => x.HospitalId == hospitalId &&
            x.HospitalPaymentDisputeId == disputeId && x.IdempotencyKey == key, ct);

    internal async Task<HospitalPaymentDisputeService.DisputeResult> RecordBlockedAsync(
        int hospitalId, long disputeId, int userId, string action, string idempotencyKey,
        string? reason,
        Func<int, long, string, CancellationToken, Task<HospitalPaymentDisputeService.DisputeResult>> validate,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0 || userId <= 0) return new("Forbidden", "Hospital and operator required.");
        if (disputeId <= 0 || action is not ("Accept" or "Contest") ||
            string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100 ||
            !Regex.IsMatch(idempotencyKey, @"\A[A-Za-z0-9_-]+\z") ||
            (action == "Accept" && reason?.Length > 1000) ||
            (action == "Contest" && (string.IsNullOrWhiteSpace(reason) || reason.Length > 2000)))
            return new("Invalid", "Invalid action request.", disputeId);
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { action, userId, reason })));
        // This operation owns its unit of work. Never commit unrelated changes.
        if (_db.ChangeTracker.HasChanges())
            return new("ReviewRequired", "Pending database changes must be resolved first.", disputeId);
        try
        {
            var snapshot = await FindAsync(hospitalId, disputeId, ct);
            if (snapshot == null) return new("NotFound", "Dispute not found.");
            var prior = await FindActionAsync(hospitalId, disputeId, idempotencyKey, ct);
            if (prior != null) return Replay(prior, userId, action, fingerprint);
            // Legacy requests were not migrated to the action table. Do not
            // silently overwrite or reinterpret those records.
            if (snapshot.LastActionIdempotencyKey != null &&
                !await _db.Set<HospitalPaymentDisputeAction>().AsNoTracking().AnyAsync(x =>
                    x.HospitalId == hospitalId && x.HospitalPaymentDisputeId == disputeId &&
                    x.IdempotencyKey == snapshot.LastActionIdempotencyKey, ct))
                return new("ReviewRequired", "Legacy action history requires review.", disputeId);
            var validation = await validate(hospitalId, disputeId, action, ct);
            if (validation.Status != "LocallyEligible") return validation;

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var current = await _db.HospitalPaymentDisputes.SingleOrDefaultAsync(x =>
                x.HospitalId == hospitalId && x.Id == disputeId, ct);
            if (current == null) return new("NotFound", "Dispute not found.");
            prior = await FindActionAsync(hospitalId, disputeId, idempotencyKey, ct);
            if (prior != null) return Replay(prior, userId, action, fingerprint);
            if (!current.RowVersion.SequenceEqual(snapshot.RowVersion) ||
                current.CashfreeCredentialId is null or <= 0 || !current.HasVerifiedMerchantIdentity ||
                !(action == "Accept" ? current.CanAccept : current.CanContest))
                return new("ReviewRequired", "Dispute changed during verification.", disputeId);
            if (await _db.Set<HospitalPaymentDisputeAction>().AnyAsync(x =>
                x.HospitalId == hospitalId && x.HospitalPaymentDisputeId == disputeId &&
                (x.Status == "Requested" || x.Status == "Processing" || x.Status == "Submitted" ||
                 x.Status == "Unknown" || x.Status == "ReviewRequired"), ct))
                return new("ReviewRequired", "An unresolved action already exists.", disputeId);
            var credential = await _db.CashfreeMerchantCredentials.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == current.CashfreeCredentialId && x.HospitalId == hospitalId &&
                x.MerchantType == "Hospital" && x.Mode == current.Mode && x.IsVerified, ct);
            if (credential == null || !credential.HasStoredCredentials() ||
                !credential.MatchesMerchant("Hospital", hospitalId, current.Mode!))
                return new("ReviewRequired", "Original merchant credential could not be verified.", disputeId);
            var now = DateTime.UtcNow;
            var row = new HospitalPaymentDisputeAction
            {
                HospitalPaymentDisputeId = disputeId,
                HospitalId = hospitalId,
                BranchId = current.BranchId,
                CashfreeCredentialId = credential.Id,
                Provider = "Cashfree",
                Mode = current.Mode!,
                GatewayDisputeId = current.GatewayDisputeId,
                ActionType = action,
                Status = "Blocked",
                RequestedByUserId = userId,
                RequestedAtUtc = now,
                IdempotencyKey = idempotencyKey,
                GatewayIdempotencyKey = Guid.NewGuid(),
                RequestFingerprint = fingerprint,
                CompletedAtUtc = now,
                FailureCode = "GatewayActionDisabled",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            _db.Set<HospitalPaymentDisputeAction>().Add(row);
            current.LastActionIdempotencyKey = idempotencyKey;
            current.LastGatewayActionIdempotencyKey = row.GatewayIdempotencyKey;
            current.LastActionRequestFingerprint = fingerprint;
            current.LastRequestedAction = action;
            current.LastActionStatus = "Blocked";
            current.LastActionRequestedByUserId = userId;
            current.LastActionRequestedAtUtc = now;
            current.LastActionCompletedAtUtc = now;
            current.LastActionVerifiedAtUtc = null;
            current.FailureCode = "GatewayActionDisabled";
            current.FailureReason = fingerprint;
            current.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Blocked(row, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("Dispute action record not confirmed. Hospital={HospitalId}, Dispute={DisputeId}, ErrorType={ErrorType}",
                hospitalId, disputeId, ex.GetType().Name);
            return new("ReviewRequired", "Check the existing action before retrying with the same key.", disputeId);
        }
        finally { _db.ChangeTracker.Clear(); }
    }

    public async Task<HospitalPaymentDisputeService.DisputeResult> GetHistoryAsync(
        int hospitalId, long disputeId, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (disputeId <= 0 || page is < 1 or > 100000 || pageSize is < 1 or > 100)
            return new("Invalid", "Invalid dispute ID or pagination.");
        if (await FindAsync(hospitalId, disputeId, ct) == null)
            return new("NotFound", "Dispute not found.");
        var query = _db.Set<HospitalPaymentDisputeAction>().AsNoTracking().Where(x =>
            x.HospitalId == hospitalId && x.HospitalPaymentDisputeId == disputeId);
        var total = await query.CountAsync(ct);
        var actions = await query.OrderByDescending(x => x.RequestedAtUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(x => new {
                x.Id,
                x.ActionType,
                x.Status,
                x.RequestedByUserId,
                x.RequestedAtUtc,
                x.CompletedAtUtc,
                x.VerifiedAtUtc,
                x.GatewayActionPerformed,
                x.GatewayActionVerified,
                x.RequiresManualReview,
                x.FailureCode
            }).ToListAsync(ct);
        return new("Success", "Dispute action history retrieved.", disputeId,
            new { page, pageSize, total, actions });
    }
}
