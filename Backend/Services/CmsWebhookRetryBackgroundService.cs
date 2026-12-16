using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

// =====================================================
// PAYMENTS - CMS CASHFREE WEBHOOK RETRY BACKGROUND SERVICE
//
// 1. Retry pending Cashfree subscription payment webhooks.
// 2. Recover failed payment reconciliation.
// 3. Prevent concurrent retry batches across instances.
// 4. Preserve existing webhook records.
// 5. Enforce retry limits.
//
// CMS owner subscription payments only.
// Hospital payment recovery is handled separately.
// =====================================================

public sealed class CmsWebhookRetryBackgroundService
    : BackgroundService
{
    private const string LockName =
        "CMS:Cashfree:WebhookRetry:PAYMENT_SUCCESS_WEBHOOK";

    private const string PaymentSuccessEvent =
        "PAYMENT_SUCCESS_WEBHOOK";

    private long _activationCursor;
    private long _retryCursor;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment? _environment;

    private readonly ILogger<CmsWebhookRetryBackgroundService>
        _logger;

    // =====================================================
    // PAYMENTS - DEPENDENCY INJECTION
    // =====================================================

    public CmsWebhookRetryBackgroundService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<CmsWebhookRetryBackgroundService> logger,
        IHostEnvironment? environment = null)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
        _environment = environment;
    }

    // =====================================================
    // PAYMENTS - BACKGROUND SERVICE EXECUTION
    // =====================================================

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue<bool>(
                "Payments:CmsWebhookRetry:Enabled"))
        {
            _logger.LogInformation(
                "CMS Cashfree webhook retry background service is disabled.");

            return;
        }

        var intervalSeconds = Math.Clamp(
            _configuration.GetValue<int?>(
                "Payments:CmsWebhookRetry:IntervalSeconds")
                ?? 120,
            30,
            3600);

        var batchSize = Math.Clamp(
            _configuration.GetValue<int?>(
                "Payments:CmsWebhookRetry:BatchSize")
                ?? 20,
            1,
            100);

        var maxAttempts = Math.Clamp(
            _configuration.GetValue<int?>(
                "Payments:CmsWebhookRetry:MaxAttempts")
                ?? 5,
            1,
            20);

        _logger.LogInformation(
            "CMS Cashfree webhook retry service started. " +
            "IntervalSeconds={IntervalSeconds}, " +
            "BatchSize={BatchSize}, MaxAttempts={MaxAttempts}",
            intervalSeconds,
            batchSize,
            maxAttempts);

        try
        {
            await RunBatchSafelyAsync(
                batchSize,
                maxAttempts,
                stoppingToken);

            using var timer = new PeriodicTimer(
                TimeSpan.FromSeconds(intervalSeconds));

            while (await timer.WaitForNextTickAsync(
                       stoppingToken))
            {
                await RunBatchSafelyAsync(
                    batchSize,
                    maxAttempts,
                    stoppingToken);
            }
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        finally
        {
            _logger.LogInformation(
                "CMS Cashfree webhook retry service stopped.");
        }
    }

    // =====================================================
    // PAYMENTS - SAFE RETRY BATCH EXECUTION
    // =====================================================

    private async Task RunBatchSafelyAsync(
        int batchSize,
        int maxAttempts,
        CancellationToken token)
    {
        try
        {
            if (!_configuration.GetValue<bool>("Payments:CmsWebhookRetry:Enabled")) return;
            await RetryBatchAsync(
                batchSize,
                maxAttempts,
                token);
        }
        catch (OperationCanceledException)
            when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "CMS Cashfree webhook retry batch failed.");
        }
    }

    // =====================================================
    // PAYMENTS - PROCESS RETRY BATCH
    // =====================================================

    private async Task RetryBatchAsync(
        int batchSize,
        int maxAttempts,
        CancellationToken token)
    {
        // SQL Server session-scoped application lock.
        // A separate connection prevents EF transactions
        // from releasing the lock prematurely.

        await using var lockScope =
            _scopeFactory.CreateAsyncScope();

        var lockDb = lockScope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var connectionString =
            lockDb.Database.GetConnectionString();

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "CMS Cashfree webhook retry requires " +
                "a SQL Server connection string.");
        }

        await using var lockConnection =
            new SqlConnection(connectionString);

        await lockConnection.OpenAsync(token);

        // =================================================
        // PAYMENTS - ACQUIRE DISTRIBUTED LOCK
        // =================================================

        await using (
            var command = lockConnection.CreateCommand())
        {
            command.CommandText = "sp_getapplock";
            command.CommandType =
                CommandType.StoredProcedure;

            command.Parameters.Add(
                new SqlParameter(
                    "@Resource",
                    SqlDbType.NVarChar,
                    255)
                {
                    Value = LockName
                });

            command.Parameters.Add(
                new SqlParameter(
                    "@LockMode",
                    SqlDbType.NVarChar,
                    32)
                {
                    Value = "Exclusive"
                });

            command.Parameters.Add(
                new SqlParameter(
                    "@LockOwner",
                    SqlDbType.NVarChar,
                    32)
                {
                    Value = "Session"
                });

            command.Parameters.Add(
                new SqlParameter(
                    "@LockTimeout",
                    SqlDbType.Int)
                {
                    Value = 0
                });

            var result = new SqlParameter(
                "@Result",
                SqlDbType.Int)
            {
                Direction =
                    ParameterDirection.ReturnValue
            };

            command.Parameters.Add(result);

            await command.ExecuteNonQueryAsync(token);

            var lockResult =
                Convert.ToInt32(result.Value);

            if (lockResult < 0)
            {
                _logger.LogDebug(
                    "CMS Cashfree retry lock unavailable. " +
                    "LockResult={LockResult}",
                    lockResult);

                return;
            }
        }

        try
        {
            await using var scope =
                _scopeFactory.CreateAsyncScope();

            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var allowedModes = AllowedModes(db, lockDb);
            if (allowedModes.Length == 0)
            {
                _logger.LogWarning("CMS webhook retry skipped: financial database isolation mismatch.");
                return;
            }
            var now = DateTime.UtcNow;

            var minimumAge = now.AddMinutes(-2);

            var candidates =
                await db.CmsPaymentWebhookEvents
                    .AsNoTracking()
                    .Where(x =>
                        x.EventType == PaymentSuccessEvent &&
                        allowedModes.Contains(x.Mode) && x.EventId.StartsWith("cashfree:") &&
                        (x.ProcessingStatus == "Received" ||
                         x.ProcessingStatus == "Failed" ||
                         x.ProcessingStatus ==
                             "ReconciliationPending") &&
                        x.AttemptCount < maxAttempts &&
                        x.ReceivedAt <= minimumAge && x.Id > _retryCursor)
                    .OrderBy(x => x.Id)
                    .Select(x => new
                    {
                        x.Id,
                        x.ReceivedAt,
                        x.AttemptCount
                    })
                    .Take(batchSize * 5)
                    .ToListAsync(token);

            if (candidates.Count == 0)
                _retryCursor = 0;

            var ids = candidates
                .Where(x =>
                    x.ReceivedAt <= now.Subtract(
                        TimeSpan.FromMinutes(
                            Math.Min(
                                60,
                                2 * (1 << Math.Clamp(
                                    x.AttemptCount,
                                    0,
                                    5))))))
                .Take(batchSize)
                .Select(x => x.Id)
                .ToList();

            foreach (var activeMode in allowedModes)
            {
                await RecoverPendingActivationsAsync(db, activeMode, batchSize, token);
            }
            if (ids.Count == 0)
            {
                if (candidates.Count > 0) _retryCursor = candidates.Last().Id;
                return;
            }

            _logger.LogInformation(
                "CMS Cashfree retry batch contains " +
                "{EventCount} webhook events.",
                ids.Count);

            foreach (var id in ids)
            {
                token.ThrowIfCancellationRequested();
                if (!_configuration.GetValue<bool>("Payments:CmsWebhookRetry:Enabled") ||
                    AllowedModes(db).Length == 0) break;

                _retryCursor = id;
                await ProcessOneAsync(
                    id,
                    maxAttempts,
                    token);
            }
        }
        finally
        {
            // =============================================
            // PAYMENTS - RELEASE DISTRIBUTED LOCK
            // =============================================

            try
            {
                await using var command =
                    lockConnection.CreateCommand();

                command.CommandText =
                    "sp_releaseapplock";

                command.CommandType =
                    CommandType.StoredProcedure;

                command.Parameters.Add(
                    new SqlParameter(
                        "@Resource",
                        SqlDbType.NVarChar,
                        255)
                    {
                        Value = LockName
                    });

                command.Parameters.Add(
                    new SqlParameter(
                        "@LockOwner",
                        SqlDbType.NVarChar,
                        32)
                    {
                        Value = "Session"
                    });

                var releaseResult = new SqlParameter("@Result", SqlDbType.Int)
                { Direction = ParameterDirection.ReturnValue };
                command.Parameters.Add(releaseResult);
                await command.ExecuteNonQueryAsync(CancellationToken.None);
                if (Convert.ToInt32(releaseResult.Value) < 0)
                    throw new InvalidOperationException("SQL application lock release failed.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "CMS Cashfree webhook retry lock " +
                    "release failed.");

                // Prevent a potentially locked SQL session
                // from being reused through connection pooling.
                SqlConnection.ClearPool(lockConnection);
            }
        }
    }

    // =====================================================
    // PAYMENTS - PROCESS SINGLE CASHFREE WEBHOOK
    // =====================================================

    private async Task ProcessOneAsync(
        long id,
        int maxAttempts,
        CancellationToken token)
    {
        int? previousAttemptCount = null;

        try
        {
            await using var scope =
                _scopeFactory.CreateAsyncScope();

            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            // Recheck committed state because the original
            // webhook request may have processed this event
            // after the retry batch selected it.

            var webhook =
                await db.CmsPaymentWebhookEvents
                    .AsNoTracking()
                    .Where(x =>
                        x.Id == id &&
                        x.EventType == PaymentSuccessEvent && x.EventId.StartsWith("cashfree:"))
                    .Select(x => new
                    {
                        x.Id,
                        x.Mode,
                        x.EventId,
                        x.PayloadJson,
                        x.AttemptCount,
                        x.ProcessingStatus
                    })
                    .SingleOrDefaultAsync(token);

            if (webhook == null)
                return;

            if (webhook.ProcessingStatus == "Processed")
                return;

            if (webhook.ProcessingStatus != "Received" &&
                webhook.ProcessingStatus != "Failed" &&
                webhook.ProcessingStatus !=
                    "ReconciliationPending")
            {
                return;
            }

            if (!PaymentModePolicy.IsValidMode(webhook.Mode) ||
                !IsFinancialEnvironmentAllowed(db, webhook.Mode) ||
                !HasValidInboxIdentity(webhook.EventId, webhook.PayloadJson) ||
                !_configuration.GetValue<bool>("Payments:CmsWebhookRetry:Enabled"))
            {
                return;
            }

            if (webhook.AttemptCount >= maxAttempts)
                return;

            previousAttemptCount =
                webhook.AttemptCount;

            // =============================================
            // PAYMENTS - CASHFREE RECONCILIATION SERVICE
            // =============================================

            var service = scope.ServiceProvider
                .GetRequiredService<
                    CmsCashfreeReconciliationService>();

            token.ThrowIfCancellationRequested();

            var result = await service.ProcessAsync(id);

            if (result == "Processed" ||
                result == "AlreadyProcessed")
            {
                if (!await ActivateVerifiedInitialPurchaseAsync(id, token))
                    _logger.LogWarning("Payment reconciled but initial activation requires follow-up. EventId={EventId}", id);
                else
                    await PublishSubscriptionPaymentAsync(id);
                _logger.LogInformation(
                    "CMS Cashfree webhook reconciliation " +
                    "completed. EventId={EventId}, " +
                    "Result={Result}",
                    id,
                    result);

                return;
            }

            // =============================================
            // PAYMENTS - RECORD INCOMPLETE RECONCILIATION
            // =============================================

            await RecordFailureAsync(
                id,
                previousAttemptCount.Value,
                result ?? "UnknownReconciliationResult",
                maxAttempts,
                token);

            _logger.LogWarning(
                "CMS Cashfree webhook retry returned " +
                "{Result} for event {EventId}.",
                result,
                id);
        }
        catch (OperationCanceledException)
            when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "CMS Cashfree webhook retry failed " +
                "for event {EventId}.",
                id);

            // If the event could not be read, do not guess
            // its previous attempt count.

            if (!previousAttemptCount.HasValue)
                return;

            try
            {
                await RecordFailureAsync(
                    id,
                    previousAttemptCount.Value,
                    ex.GetType().Name,
                    maxAttempts,
                    token);
            }
            catch (OperationCanceledException)
                when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception recordEx)
            {
                _logger.LogError(
                    recordEx,
                    "Could not record CMS Cashfree webhook " +
                    "retry failure for event {EventId}.",
                    id);
            }
        }
    }

    // =====================================================
    // PAYMENTS - RECORD FAILURE SAFELY
    //
    // 1. Never overwrite a processed webhook.
    // 2. Never increment the same failed attempt twice.
    // 3. Never modify historical non-Cashfree events.
    // 4. Preserve original webhook payload.
    // =====================================================

    private async Task RecordFailureAsync(
        long id,
        int previousAttemptCount,
        string reason,
        int maxAttempts,
        CancellationToken token)
    {
        await using var scope =
            _scopeFactory.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var identity = await db.CmsPaymentWebhookEvents.AsNoTracking()
            .Where(x => x.Id == id && x.EventType == PaymentSuccessEvent)
            .Select(x => new { x.EventId, x.PayloadJson, x.Mode }).SingleOrDefaultAsync(token);
        if (identity == null || !IsFinancialEnvironmentAllowed(db, identity.Mode) ||
            !HasValidInboxIdentity(identity.EventId, identity.PayloadJson)) return;
        var mode = identity.Mode;

        var safeReason =
            string.IsNullOrWhiteSpace(reason)
                ? "Cashfree reconciliation failed."
                : reason.Length > 1000
                    ? reason[..1000]
                    : reason;

        // =============================================
        // PAYMENTS - ATOMIC CONDITIONAL UPDATE
        //
        // The reconciliation service might already have
        // incremented AttemptCount before returning.
        //
        // Only increment if the attempt count has not
        // changed since this worker started processing.
        //
        // ExecuteUpdateAsync avoids overwriting a webhook
        // that was processed concurrently.
        // =============================================

        var updated =
            await db.CmsPaymentWebhookEvents
                .Where(x =>
                    x.Id == id &&
                    x.EventType == PaymentSuccessEvent && x.Mode == mode &&
                    x.EventId == identity.EventId && x.PayloadJson == identity.PayloadJson &&
                    (x.ProcessingStatus == "Received" ||
                     x.ProcessingStatus == "Failed" ||
                     x.ProcessingStatus ==
                         "ReconciliationPending") &&
                    x.AttemptCount ==
                        previousAttemptCount &&
                    x.AttemptCount < maxAttempts)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(
                            x => x.AttemptCount,
                            x => x.AttemptCount + 1)
                        .SetProperty(
                            x => x.LastError,
                            safeReason)
                        .SetProperty(
                            x => x.ProcessingStatus,
                            previousAttemptCount + 1 >= maxAttempts ? "ReviewRequired" : "Failed"),
                    token);

        if (updated == 0)
        {
            _logger.LogDebug(
                "CMS Cashfree webhook retry failure " +
                "update skipped because the event state " +
                "or attempt count has changed. " +
                "EventId={EventId}",
                id);

            return;
        }

        if (previousAttemptCount + 1 >= maxAttempts)
        {
            _logger.LogWarning(
                "CMS Cashfree webhook reached maximum " +
                "retry attempts. EventId={EventId}, " +
                "MaxAttempts={MaxAttempts}. " +
                "Manual reconciliation may be required.",
                id,
                maxAttempts);
        }
    }

    private string[] AllowedModes(AppDbContext db, AppDbContext? secondaryDb = null)
    {
        var modes = new System.Collections.Generic.List<string>(2);
        if (IsFinancialEnvironmentAllowed(db, PaymentModePolicy.TestMode) &&
            (secondaryDb == null || IsFinancialEnvironmentAllowed(secondaryDb, PaymentModePolicy.TestMode)))
            modes.Add(PaymentModePolicy.TestMode);
        if (IsFinancialEnvironmentAllowed(db, PaymentModePolicy.LiveMode) &&
            (secondaryDb == null || IsFinancialEnvironmentAllowed(secondaryDb, PaymentModePolicy.LiveMode)))
            modes.Add(PaymentModePolicy.LiveMode);
        return modes.ToArray();
    }

    private static bool HasValidInboxIdentity(string? eventId, string? payload) =>
        !string.IsNullOrWhiteSpace(payload) && eventId == "cashfree:" +
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

    // Payment reconciliation and initial activation have separate commits.
    // Recover only verified initial purchases that still need activation.
    private async Task RecoverPendingActivationsAsync(AppDbContext db, string mode,
        int limit, CancellationToken ct)
    {
        var eligible = from e in db.CmsPaymentWebhookEvents.AsNoTracking()
                       join p in db.SubscriptionPurchases.AsNoTracking()
                           on e.SubscriptionPurchaseId equals (int?)p.Id
                       where e.Mode == mode && e.EventType == PaymentSuccessEvent &&
                             e.EventId.StartsWith("cashfree:") && e.ProcessingStatus == "Processed" &&
                             p.GatewayMode == mode && p.PurchaseType == "Initial" &&
                             p.PaymentStatus == "Paid" && p.IsGatewayPaymentVerified &&
                             p.AdminCreationStatus == "Created" && p.AdminUserId > 0 &&
                             p.HospitalId > 0 && p.ActivatedAt == null
                       select e.Id;
        var ids = await eligible.Where(id => id > _activationCursor).OrderBy(id => id).Take(limit).ToListAsync(ct);
        if (ids.Count == 0)
        {
            _activationCursor = 0;
            ids = await eligible.OrderBy(id => id).Take(limit).ToListAsync(ct);
        }
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            if (!_configuration.GetValue<bool>("Payments:CmsWebhookRetry:Enabled") ||
                !IsFinancialEnvironmentAllowed(db, mode)) break;
            _activationCursor = id;
            try
            {
                if (await ActivateVerifiedInitialPurchaseAsync(id, ct))
                    await PublishSubscriptionPaymentAsync(id);
                else
                    _logger.LogWarning("Verified initial purchase activation pending. EventId={EventId}", id);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Initial activation recovery incomplete. EventId={EventId}", id);
            }
        }
    }

    // Same guarded activation and notification rules as CmsSubscriptionWebhookController.
    private async Task<bool> ActivateVerifiedInitialPurchaseAsync(long eventRecordId, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var _db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ct.ThrowIfCancellationRequested();
        if (!_configuration.GetValue<bool>("Payments:CmsWebhookRetry:Enabled")) return false;
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var webhook = await _db.CmsPaymentWebhookEvents.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == eventRecordId, ct);
        if (webhook == null || webhook.ProcessingStatus != "Processed" ||
            webhook.EventType != "PAYMENT_SUCCESS_WEBHOOK" || !webhook.SubscriptionPurchaseId.HasValue)
            return false;

        // Both modes may activate only in their designated financial environment.
        if (!IsFinancialEnvironmentAllowed(_db, webhook.Mode) ||
            !HasValidInboxIdentity(webhook.EventId, webhook.PayloadJson)) return false;

        var purchase = await _db.SubscriptionPurchases
            .FromSqlInterpolated($"SELECT * FROM [SubscriptionPurchases] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {webhook.SubscriptionPurchaseId.Value}")
            .SingleOrDefaultAsync(ct);
        if (purchase == null || purchase.GatewayOrderId != webhook.GatewayOrderId ||
            purchase.GatewayPaymentId != webhook.GatewayPaymentId ||
            purchase.GatewayMode != webhook.Mode ||
             !purchase.HasVerifiedCashfreePayment)
            return false;

        if (!await HasOriginalCredentialAsync(_db, purchase)) return false;
        if (purchase.PurchaseType is not ("Initial" or "Renewal" or "Upgrade")) return false;
        if (purchase.PurchaseType != "Initial")
        {
            await tx.CommitAsync(ct);
            return true;
        }

        // Previously paid onboarding purchases without an Admin or hospital
        // are handled by the existing SuperAdmin onboarding workflow.
        if (purchase.AdminCreationStatus == "Pending" && !purchase.AdminUserId.HasValue &&
            !purchase.HospitalId.HasValue && !purchase.ActivatedAt.HasValue)
        {
            await tx.CommitAsync(ct);
            return true;
        }

        if (purchase.AdminCreationStatus != "Created" ||
            !purchase.AdminUserId.HasValue || !purchase.HospitalId.HasValue ||
            purchase.Amount <= 0 || !purchase.PurchasedIncludesCms ||
            purchase.PurchasedMaxBranches is < 1 or > 10000 ||
            purchase.PurchasedDailyAppointmentLimit is < 1 or > 1000000 ||
            purchase.PurchasedDurationMonths is not (1 or 3 or 6 or 12))
            return false;

        var admin = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Id == purchase.AdminUserId.Value && x.Role == "Admin" &&
            x.IsActive && x.EmailVerified && x.HospitalId == purchase.HospitalId, ct);
        if (admin == null) return false;

        if (purchase.ActivatedAt.HasValue)
        {
            await tx.CommitAsync(ct);
            return true;
        }

        if (await _db.CmsSubscriptionRefunds.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id && x.Status != "failed", ct) ||
            await _db.CmsSubscriptionDisputes.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id || x.GatewayPaymentId == purchase.GatewayPaymentId, ct) ||
            !await _db.Hospitals.AnyAsync(x => x.Id == purchase.HospitalId, ct) ||
            !await _db.SubscriptionPlans.AnyAsync(x => x.Id == purchase.SubscriptionPlanId, ct))
            return false;

        var exists = await _db.ClinicSubscriptions.AnyAsync(x => x.HospitalId == purchase.HospitalId, ct);
        if (exists) return false; // Never create a second initial subscription.

        var now = DateTime.UtcNow;
        _db.ClinicSubscriptions.Add(new ClinicSubscription
        {
            HospitalId = purchase.HospitalId.Value,
            SubscriptionPlanId = purchase.SubscriptionPlanId,
            StartDate = now,
            EndDate = now.AddMonths(purchase.PurchasedDurationMonths),
            Amount = purchase.Amount,
            Status = "Active",
            IncludesCms = purchase.PurchasedIncludesCms,
            IncludesLab = purchase.PurchasedIncludesLab,
            IncludesPharmacy = purchase.PurchasedIncludesPharmacy,
            PurchasedMaxBranches = purchase.PurchasedMaxBranches,
            PurchasedDailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            CreatedByUserId = admin.Id,
            CreatedAt = now
        });
        purchase.ActivatedAt = now;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task PublishSubscriptionPaymentAsync(long eventRecordId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var webhook = await db.CmsPaymentWebhookEvents.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == eventRecordId, ct);
            if (webhook == null || !IsFinancialEnvironmentAllowed(db, webhook.Mode) ||
                webhook.ProcessingStatus != "Processed" ||
                webhook.EventType != "PAYMENT_SUCCESS_WEBHOOK" ||
                !webhook.SubscriptionPurchaseId.HasValue ||
                !HasValidInboxIdentity(webhook.EventId, webhook.PayloadJson))
                return;
            var purchaseId = webhook.SubscriptionPurchaseId.Value;
            var purchase = await db.SubscriptionPurchases.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == purchaseId, ct);
            if (purchase == null || !purchase.HasVerifiedCashfreePayment || purchase.GatewayMode != webhook.Mode ||
                purchase.GatewayOrderId != webhook.GatewayOrderId ||
                purchase.GatewayPaymentId != webhook.GatewayPaymentId ||
                purchase.PaymentStatus != "Paid" || !purchase.IsGatewayPaymentVerified ||
                !purchase.GatewayVerifiedAt.HasValue || !purchase.PaidAt.HasValue ||
                purchase.CashfreeCredentialId is null or <= 0 || purchase.Amount <= 0m ||
                string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
                string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
                purchase.PurchaseType is not ("Initial" or "Renewal" or "Upgrade"))
                return;

            var recipients = await db.Users.AsNoTracking()
                .Where(x => x.IsActive && (x.Role == "SuperAdmin" ||
                    (x.Role == "Admin" && x.Id == purchase.AdminUserId &&
                     x.HospitalId == purchase.HospitalId)))
                .Select(x => x.Id).Distinct().ToListAsync(ct);
            if (!await HasOriginalCredentialAsync(db, purchase)) return;
            var title = PaymentModePolicy.GetNotificationTitle("Subscription payment received", webhook.Mode);
            // Stable text: activation may occur later, so do not include mutable status.
            var message = PaymentModePolicy.GetNotificationMessage(FormattableString.Invariant(
                $"Cashfree subscription payment INR {purchase.Amount:F2} recorded for hospital {purchase.HospitalId}, purchase {purchase.Id}."), webhook.Mode);
            foreach (var userId in recipients)
            {
                var target = userId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (await db.Notifications.AnyAsync(x => x.PatientId == null &&
                    x.TargetUsers == target && x.TargetRoles == null &&
                    x.Title == title && x.Message == message, ct))
                    continue;
                db.Notifications.Add(new Notification
                {
                    Title = title,
                    Message = message,
                    TargetUsers = target,
                    IsRead = false,
                    IsSent = true,
                    CreatedAt = DateTime.UtcNow
                });
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Subscription payment committed; dashboard notification failed. EventRecordId={EventRecordId}", eventRecordId);
        }
    }

    private bool IsFinancialEnvironmentAllowed(AppDbContext db, string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, db, mode, _environment);

    private static async Task<bool> HasOriginalCredentialAsync(AppDbContext db, SubscriptionPurchase purchase)
    {
        var credential = await db.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == purchase.CashfreeCredentialId &&
                x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == purchase.GatewayMode);
        return credential != null && credential.IsVerified && credential.HasStoredCredentials() &&
            PaymentModePolicy.IsModeAllowed(purchase.GatewayMode, credential.Mode);
    }

}
