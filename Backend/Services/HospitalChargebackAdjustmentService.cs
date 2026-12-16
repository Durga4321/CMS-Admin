using System;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// Admin-authorized callers only. Import candidates, not accounting entries.
// No candidate may be promoted to Verified or Posted by this service.
public sealed class HospitalChargebackAdjustmentService
{
    private readonly AppDbContext _db;
    private readonly CashfreeSettlementGatewayService _gateway;
    private readonly ILogger<HospitalChargebackAdjustmentService> _logger;

    public HospitalChargebackAdjustmentService(AppDbContext db,
        CashfreeSettlementGatewayService gateway,
        ILogger<HospitalChargebackAdjustmentService> logger)
    {
        _db = db;
        _gateway = gateway;
        _logger = logger;
    }

    public sealed record Result(string Status, string Message, object? Data = null);

    private static bool ValidAmount(decimal value) => value >= 0m &&
        value <= 9999999999999999.99m && decimal.Round(value, 2) == value;

    private static bool ValidText(string? value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit &&
        value == value.Trim() && !value.Any(char.IsControl);

    private static bool Eligible(HospitalGatewaySettlement s) =>
        s.HospitalId > 0 && s.Provider == "Cashfree" &&
        s.Mode is ("Test" or "Live") && s.CashfreeCredentialId is > 0 &&
        s.Currency == "INR" && s.Status == "processed" &&
        ValidText(s.SettlementId, 150) && ValidText(s.Utr, 150) &&
        ValidAmount(s.Amount) && s.Amount > 0m;

    private Task<HospitalGatewaySettlement?> FindAsync(int hospitalId, long settlementId,
        CancellationToken ct) => _db.HospitalGatewaySettlements.AsNoTracking()
        .SingleOrDefaultAsync(x => x.Id == settlementId && x.HospitalId == hospitalId, ct);

    private static string Hash(CashfreeSettlementGatewayService.ChargebackEvidenceCandidate c) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            c.SettlementId,
            c.SettlementEventId,
            c.EventType,
            c.Direction,
            c.Currency,
            c.EventAmount,
            c.SettlementAmount,
            c.FeeAmount,
            c.TaxAmount
        })));

    // Fetch outside the SQL transaction; recheck ownership and payout inside it.
    // No caller-provided financial amounts or candidate payloads are accepted.
    public async Task<Result> ImportCandidatesAsync(int hospitalId, long settlementId,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (settlementId <= 0) return new("Invalid", "Valid local settlement ID required.");
        try
        {
            var snapshot = await FindAsync(hospitalId, settlementId, ct);
            if (snapshot == null) return new("NotFound", "Settlement not found.");
            if (!Eligible(snapshot)) return new("ReviewRequired", "Original settlement identity is incomplete.");
            var credentialId = snapshot.CashfreeCredentialId!.Value;
            var report = await _gateway.FetchChargebackCandidatesAsync(hospitalId,
                snapshot.Mode, snapshot.SettlementId, credentialId, ct);
            if (report.HospitalId != hospitalId || report.Mode != snapshot.Mode ||
                report.CredentialId != credentialId || report.SettlementId != snapshot.SettlementId ||
                report.Utr != snapshot.Utr || report.PayoutAmount != snapshot.Amount ||
                report.DisputeIdentityVerified || report.FinancialPostingEnabled ||
                report.Candidates.Count > 10000)
                return new("ReviewRequired", "Settlement evidence does not match the original payout.");

            // Only explicitly identified dispute-debit candidates are imported.
            // Unknown events and possible reversals are counted but not classified.
            var candidates = report.Candidates.Where(x => x.IsDisputeDebitCandidate).ToArray();
            if (candidates.Any(x => x.EventType != "DISPUTE" || x.Direction != "DEBIT" ||
                x.Currency != "INR" || x.SettlementId != report.SettlementId ||
                !ValidText(x.SettlementEventId, 150) || !ValidAmount(x.EventAmount) ||
                !ValidAmount(x.SettlementAmount) || !ValidAmount(x.FeeAmount) ||
                !ValidAmount(x.TaxAmount) || x.SettlementAmount <= 0m) ||
                candidates.Select(x => x.SettlementEventId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != candidates.Length)
                return new("ReviewRequired", "Invalid or duplicate dispute candidate evidence.");

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var current = await FindAsync(hospitalId, settlementId, ct);
            if (current == null || !Eligible(current) || current.Mode != snapshot.Mode ||
                current.CashfreeCredentialId != credentialId || current.SettlementId != snapshot.SettlementId ||
                current.Utr != snapshot.Utr || current.Amount != snapshot.Amount)
                return new("ReviewRequired", "Settlement changed during evidence retrieval.");
            var credential = await _db.CashfreeMerchantCredentials.AsNoTracking().SingleOrDefaultAsync(x =>
                x.Id == credentialId && x.HospitalId == hospitalId && x.MerchantType == "Hospital" &&
                x.Mode == current.Mode && x.IsVerified, ct);
            if (credential == null || !credential.HasStoredCredentials() ||
                !credential.MatchesMerchant("Hospital", hospitalId, current.Mode))
                return new("ReviewRequired", "Original merchant identity cannot be confirmed.");

            var inserted = 0;
            var reused = 0;
            var now = DateTime.UtcNow;
            foreach (var candidate in candidates)
            {
                ct.ThrowIfCancellationRequested();
                var hash = Hash(candidate);
                // Also check prior credentials within this hospital and mode.
                // Never silently reuse an event with changed scope or evidence.
                var matches = await _db.HospitalChargebackAdjustments.AsNoTracking().Where(x =>
                    x.HospitalId == hospitalId && x.Mode == current.Mode &&
                    x.GatewayEventType == candidate.EventType &&
                    x.GatewayEventId == candidate.SettlementEventId).Take(2).ToListAsync(ct);
                if (matches.Count > 0)
                {
                    if (matches.Count != 1 || matches[0].CashfreeCredentialId != credentialId ||
                        matches[0].HospitalGatewaySettlementId != settlementId ||
                        matches[0].GatewaySettlementId != current.SettlementId ||
                        matches[0].EvidenceHash != hash)
                        return new("ReviewRequired", "Existing event conflicts with retrieved evidence. No batch changes committed.");
                    reused++;
                    continue;
                }
                _db.HospitalChargebackAdjustments.Add(new HospitalChargebackAdjustment
                {
                    HospitalId = hospitalId,
                    HospitalGatewaySettlementId = settlementId,
                    CashfreeCredentialId = credentialId,
                    Provider = "Cashfree",
                    Mode = current.Mode,
                    Currency = "INR",
                    GatewaySettlementId = current.SettlementId,
                    GatewayEventId = candidate.SettlementEventId,
                    GatewayEventType = candidate.EventType,
                    GrossAmount = candidate.EventAmount,
                    DebitAmount = candidate.SettlementAmount,
                    CreditAmount = 0m,
                    FeeAmount = candidate.FeeAmount,
                    TaxAmount = candidate.TaxAmount,
                    Status = HospitalChargebackAdjustment.StatusCandidate,
                    EvidenceHash = hash,
                    EvidenceFetchedAtUtc = now,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                    RequiresManualReview = true,
                    ReviewNotes = "Unverified dispute debit candidate; dispute and payment attribution required."
                });
                inserted++;
            }
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new("CandidatesRecorded", "Candidate evidence recorded; no financial posting performed.", new
            {
                settlementId,
                inserted,
                reused,
                unclassifiedEvents = report.Candidates.Count - candidates.Length,
                financialPostingEnabled = false,
                financialImpactChanged = false
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (DbUpdateException)
        {
            return new("ReviewRequired", "Concurrent or conflicting import. Check existing records before retrying.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Chargeback candidate import failed. Hospital={HospitalId}, Settlement={SettlementId}, ErrorType={ErrorType}", hospitalId, settlementId, ex.GetType().Name);
            return new("ReviewRequired", "Candidate import could not be confirmed. No financial posting attempted.");
        }
        finally { _db.ChangeTracker.Clear(); }
    }

    public async Task<Result> GetAdjustmentsAsync(int hospitalId, long settlementId,
        int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        if (hospitalId <= 0) return new("Forbidden", "Hospital required.");
        if (settlementId <= 0 || page is < 1 or > 100000 || pageSize is < 1 or > 100)
            return new("Invalid", "Invalid settlement or pagination.");
        if (await FindAsync(hospitalId, settlementId, ct) == null)
            return new("NotFound", "Settlement not found.");
        var query = _db.HospitalChargebackAdjustments.AsNoTracking().Where(x =>
            x.HospitalId == hospitalId && x.HospitalGatewaySettlementId == settlementId);
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new {
                x.Id,
                x.HospitalGatewaySettlementId,
                x.BranchId,
                x.Mode,
                x.GatewayEventId,
                x.GatewayEventType,
                x.AdjustmentType,
                x.Currency,
                x.GrossAmount,
                x.DebitAmount,
                x.CreditAmount,
                x.FeeAmount,
                x.TaxAmount,
                x.Status,
                x.RequiresManualReview,
                x.GatewayEvidenceVerified,
                x.OriginalPaymentVerified,
                x.FinancialImpactApplied,
                x.PostedAmount,
                x.EvidenceFetchedAtUtc,
                x.PostedAtUtc
            }).ToListAsync(ct);
        return new("Success", "Adjustment history retrieved.", new { page, pageSize, total, adjustments = rows });
    }
}
