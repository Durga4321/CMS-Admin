using System;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace AuthDemo.Services;

// =====================================================
// PAYMENTS - CMS CASHFREE RECONCILIATION SERVICE
//
// CMS owner subscription payments only.
//
// 1. Read signature-verified webhook evidence.
// 2. Identify the subscription purchase.
// 3. Independently verify payment with Cashfree.
// 4. Validate payment identity, amount and merchant mode.
// 5. Prevent duplicate payment allocation.
// 6. Update subscription purchase payment status.
// 7. Preserve existing subscription business logic.
// =====================================================

public sealed class CmsCashfreeReconciliationService
{
    private const string PaymentSuccessEvent =
        "PAYMENT_SUCCESS_WEBHOOK";

    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment? _environment;

    private readonly CmsSubscriptionCashfreeService
        _gateway;

    // =====================================================
    // PAYMENTS - DEPENDENCY INJECTION
    // =====================================================

    public CmsCashfreeReconciliationService(
        AppDbContext db,
        CmsSubscriptionCashfreeService gateway, IConfiguration configuration,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _gateway = gateway;
        _configuration = configuration;
        _environment = environment;
    }

    // =====================================================
    // PAYMENTS - PROCESS CASHFREE WEBHOOK
    // =====================================================

    private bool IsFinancialEnvironmentAllowed(string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, _db, mode, _environment);

    // Called only after independent gateway verification, while the purchase
    // is locked inside the serializable transaction. A false result leaves
    // verified payment evidence intact for onboarding or manual recovery.
    private async Task<bool> TryActivateInitialAsync(SubscriptionPurchase purchase,
        DateTime now)
    {
        if (purchase.PurchaseType != "Initial" || purchase.ActivatedAt.HasValue ||
            !purchase.HasVerifiedCashfreePayment ||
            !IsFinancialEnvironmentAllowed(purchase.GatewayMode) ||
            purchase.AdminCreationStatus != "Created" ||
            purchase.AdminUserId is not > 0 || purchase.HospitalId is not > 0 ||
            purchase.SubscriptionPlanId <= 0 || !purchase.PurchasedIncludesCms ||
            purchase.PurchasedDurationMonths is not (1 or 3 or 6 or 12) ||
            purchase.PurchasedMaxBranches is < 1 or > 10000 ||
            purchase.PurchasedDailyAppointmentLimit is < 1 or > 1000000)
            return false;

        var adminId = purchase.AdminUserId.Value;
        var hospitalId = purchase.HospitalId.Value;
        if (!await _db.Users.AsNoTracking().AnyAsync(x => x.Id == adminId &&
                x.Role == "Admin" && x.IsActive && x.EmailVerified &&
                !x.MustChangePassword && x.HospitalId == hospitalId) ||
            !await _db.Hospitals.AnyAsync(x => x.Id == hospitalId) ||
            !await _db.SubscriptionPlans.AnyAsync(x => x.Id == purchase.SubscriptionPlanId) ||
            await _db.ClinicSubscriptions.AnyAsync(x => x.HospitalId == hospitalId) ||
            await _db.CmsSubscriptionRefunds.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id && x.Status != "failed") ||
            await _db.CmsSubscriptionDisputes.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id ||
                x.GatewayPaymentId == purchase.GatewayPaymentId) ||
            await _db.SubscriptionPurchases.AnyAsync(x => x.Id != purchase.Id &&
                x.GatewayPaymentId == purchase.GatewayPaymentId))
            return false;

        _db.ClinicSubscriptions.Add(new ClinicSubscription
        {
            HospitalId = hospitalId,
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
            CreatedByUserId = adminId,
            CreatedAt = now
        });
        purchase.ActivatedAt = now;
        return true;
    }

    public async Task<string> ProcessAsync(long eventId)
    {
        // =================================================
        // PAYMENTS - LOAD DURABLE WEBHOOK EVENT
        // =================================================

        var webhook = await _db.CmsPaymentWebhookEvents
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == eventId);

        if (webhook == null)
            return "EventNotFound";

        // Never submit historical non-Cashfree events
        // to the Cashfree payment gateway.

        if (webhook.EventType != PaymentSuccessEvent)
            return "UnsupportedEvent";

        if (!PaymentModePolicy.IsValidMode(webhook.Mode))
            return "InvalidMode";

        if (!IsFinancialEnvironmentAllowed(webhook.Mode))
            return "FinancialEnvironmentMismatch";

        // Only the authenticated Cashfree inbox format is accepted. The hash
        // checks stored body integrity, not authentication by itself.
        if (string.IsNullOrWhiteSpace(webhook.PayloadJson) ||
            webhook.EventId != "cashfree:" + Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(webhook.PayloadJson))))
            return "InvalidWebhookIdentity";

        // =================================================
        // PAYMENTS - EXTRACT CASHFREE PAYMENT DETAILS
        // =================================================

        string? paymentId;
        string? orderId;
        string? paymentStatus;
        string? paymentCurrency;
        decimal? paymentAmount;

        try
        {
            using var json = JsonDocument.Parse(
                webhook.PayloadJson);

            var root = json.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
                return "InvalidPayload";

            if (!CashfreeWebhookRequestReader.TryReadEventType(root, out var eventType) ||
                eventType != PaymentSuccessEvent)
                return "WebhookEventTypeMismatch";

            if (!root.TryGetProperty(
                    "data",
                    out var data) ||
                data.ValueKind != JsonValueKind.Object)
            {
                return "InvalidWebhookData";
            }

            if (!data.TryGetProperty(
                    "order",
                    out var order) ||
                order.ValueKind != JsonValueKind.Object)
            {
                return "OrderDetailsMissing";
            }

            if (!data.TryGetProperty(
                    "payment",
                    out var payment) ||
                payment.ValueKind != JsonValueKind.Object)
            {
                return "PaymentDetailsMissing";
            }

            // Cashfree merchant-generated order identifier.

            orderId = ReadJsonString(
                order,
                "order_id");

            // Cashfree payment identifier may be
            // represented as a number or string.

            paymentId = ReadJsonString(
                payment,
                "cf_payment_id");

            paymentStatus = ReadJsonString(
                payment,
                "payment_status");

            paymentCurrency = ReadJsonString(
                payment,
                "payment_currency");

            paymentAmount = ReadJsonDecimal(
                payment,
                "payment_amount");
        }
        catch (JsonException)
        {
            return "InvalidPayload";
        }
        catch (InvalidOperationException)
        {
            return "InvalidPayload";
        }

        // =================================================
        // PAYMENTS - VALIDATE WEBHOOK PAYMENT EVIDENCE
        // =================================================

        if (string.IsNullOrWhiteSpace(paymentId) ||
            string.IsNullOrWhiteSpace(orderId) ||
            paymentId.Length > 150 || orderId.Length > 150 ||
            paymentId != paymentId.Trim() || orderId != orderId.Trim())
        {
            return "InvalidPaymentIdentity";
        }

        if (!string.Equals(
                paymentStatus,
                "SUCCESS",
                StringComparison.Ordinal))
        {
            return "PaymentNotSuccessful";
        }

        if (!string.Equals(
                paymentCurrency,
                "INR",
                StringComparison.Ordinal))
        {
            return "InvalidPaymentCurrency";
        }

        if (!paymentAmount.HasValue ||
            paymentAmount.Value <= 0 || decimal.Round(paymentAmount.Value, 2) != paymentAmount.Value)
        {
            return "InvalidPaymentAmount";
        }

        // =================================================
        // PAYMENTS - FIND MATCHING SUBSCRIPTION PURCHASE OR HISTORICAL ATTEMPT
        // =================================================

        var attempt = await _db.CmsSubscriptionPaymentAttempts
            .AsNoTracking()
            .SingleOrDefaultAsync(x =>
                x.GatewayOrderId == orderId &&
                x.GatewayMode == webhook.Mode);

        var purchase = await _db.SubscriptionPurchases
            .AsNoTracking()
            .SingleOrDefaultAsync(x =>
                (attempt != null && x.Id == attempt.SubscriptionPurchaseId) ||
                (attempt == null &&
                 x.GatewayOrderId == orderId &&
                 x.GatewayMode == webhook.Mode &&
                 x.CashfreeCredentialId.HasValue));

        if (purchase == null)
            return "PurchaseNotFound";

        if (purchase.GatewayMode != webhook.Mode)
            return "GatewayModeMismatch";

        if (purchase.Amount <= 0 || decimal.Round(purchase.Amount, 2) != purchase.Amount)
            return "InvalidPurchaseAmount";

        // Cashfree reports payment amounts in currency
        // units, such as rupees, rather than paise.

        if (purchase.Amount != paymentAmount.Value ||
            (attempt != null && attempt.Amount != paymentAmount.Value))
            return "PaymentAmountMismatch";

        // =================================================
        // PAYMENTS - VALIDATE CASHFREE MERCHANT CREDENTIAL
        //
        // Always verify using the credential version pinned to the
        // specific order attempt (important when older orders are
        // reconciled after credential rotation or order restart).
        // =================================================

        var isHistoricalOrder = attempt != null &&
            !string.Equals(purchase.GatewayOrderId, orderId, StringComparison.Ordinal);

        var credentialId = attempt != null
            ? attempt.CashfreeCredentialId
            : purchase.CashfreeCredentialId ?? 0;

        if (credentialId <= 0 || purchase.RazorpayCredentialId.HasValue)
            return "CashfreeCredentialMissing";

        if (attempt == null && !purchase.HasPinnedCashfreeOrder)
            return "InvalidPinnedCashfreeOrder";

        if (attempt != null &&
            (!PaymentModePolicy.IsValidMode(attempt.GatewayMode) || attempt.GatewayMode != webhook.Mode))
            return "GatewayModeMismatch";

        var expectedCfOrderId = attempt != null ? attempt.CfOrderId : purchase.CfOrderId;

        if (!isHistoricalOrder &&
            !string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) &&
            purchase.GatewayPaymentId != paymentId)
            return "DifferentPaymentAlreadyRecorded";

        // =================================================
        // PAYMENTS - INDEPENDENT CASHFREE VERIFICATION
        //
        // Never mark a subscription purchase as Paid
        // based only on the incoming webhook.
        //
        // Verify:
        // - Cashfree order ID
        // - Cashfree payment ID
        // - Successful payment status
        // - Expected payment amount
        // - Pinned Merchant credential for THAT order
        // - Test/Live environment
        // =================================================

        var captured = await _gateway.FindSuccessfulPaymentAsync(
            webhook.Mode, orderId, purchase.Amount, credentialId);
        if (captured == null || captured.PaymentId != paymentId)
            return "PaymentNotCapturedOrMismatch";

        var remoteOrder = await _gateway.FetchOrderAsync(webhook.Mode, orderId, credentialId);
        var cfOrderId = ReadJsonString(remoteOrder, "cf_order_id");
        if (string.IsNullOrWhiteSpace(cfOrderId) || cfOrderId.Length > 150 ||
            ReadJsonString(remoteOrder, "order_status") != "PAID" ||
            ReadJsonString(remoteOrder, "order_currency") != "INR" ||
            ReadJsonDecimal(remoteOrder, "order_amount") != purchase.Amount ||
            (expectedCfOrderId != null && expectedCfOrderId != cfOrderId))
            return "ProviderOrderIdentityMismatch";

        // =================================================
        // PAYMENTS - START SERIALIZABLE TRANSACTION
        // =================================================

        await using var tx = await _db.Database
            .BeginTransactionAsync(
                IsolationLevel.Serializable);

        // =================================================
        // PAYMENTS - LOCK SUBSCRIPTION PURCHASE
        //
        // Keep the same locking order throughout
        // payment reconciliation.
        // =================================================

        var lockedPurchase =
            (await _db.SubscriptionPurchases
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM SubscriptionPurchases
                       WHERE Id = {purchase.Id}
                       FOR UPDATE")
                .ToListAsync())
                .SingleOrDefault();

        if (lockedPurchase == null)
        {
            await tx.RollbackAsync();

            return "PurchaseNotFound";
        }

        // =================================================
        // PAYMENTS - LOCK WEBHOOK EVENT
        // =================================================

        var lockedEvent =
            (await _db.CmsPaymentWebhookEvents
                .FromSqlInterpolated(
                    $@"SELECT *
                       FROM CmsPaymentWebhookEvents
                       WHERE Id = {eventId}
                       FOR UPDATE")
                .ToListAsync())
                .SingleOrDefault();

        if (lockedEvent == null)
        {
            await tx.RollbackAsync();

            return "EventNotFound";
        }

        // =================================================
        // PAYMENTS - REVALIDATE STORED WEBHOOK IDENTITY
        // =================================================

        if (lockedEvent.EventType != PaymentSuccessEvent ||
            lockedEvent.Mode != webhook.Mode ||
            lockedEvent.EventId != webhook.EventId ||
            lockedEvent.PayloadJson != webhook.PayloadJson)
        {
            await tx.RollbackAsync();

            return "WebhookChanged";
        }

        var lockedAttempts = await _db.CmsSubscriptionPaymentAttempts
            .FromSqlInterpolated(
                $@"SELECT *
                   FROM CmsSubscriptionPaymentAttempts
                   WHERE SubscriptionPurchaseId = {lockedPurchase.Id}
                   FOR UPDATE")
            .ToListAsync();

        var lockedAttempt = lockedAttempts.SingleOrDefault(x =>
            string.Equals(x.GatewayOrderId, orderId, StringComparison.Ordinal));

        // =================================================
        // PAYMENTS - REVALIDATE PURCHASE IDENTITY
        //
        // Ensure the purchase (or historical attempt) has not
        // changed after independent Cashfree payment verification.
        // =================================================

        await _db.Entry(lockedPurchase).ReloadAsync();
        await _db.Entry(lockedEvent).ReloadAsync();
        if (_db.Entry(lockedPurchase).State == EntityState.Detached ||
            _db.Entry(lockedEvent).State == EntityState.Detached ||
            lockedEvent.EventId != webhook.EventId || lockedEvent.Mode != webhook.Mode ||
            lockedEvent.EventType != webhook.EventType || lockedEvent.PayloadJson != webhook.PayloadJson)
            return "WebhookChanged";
        if (!IsFinancialEnvironmentAllowed(webhook.Mode) ||
            lockedPurchase.AdminUserId != purchase.AdminUserId ||
            lockedPurchase.HospitalId != purchase.HospitalId ||
            lockedPurchase.PurchaseType != purchase.PurchaseType ||
            lockedPurchase.SubscriptionPlanId != purchase.SubscriptionPlanId ||
            lockedPurchase.GatewayMode != webhook.Mode ||
            lockedPurchase.Amount != purchase.Amount ||
            lockedPurchase.RazorpayCredentialId.HasValue)
        {
            await tx.RollbackAsync();

            return "PurchaseChanged";
        }

        if (attempt != null)
        {
            if (lockedAttempt == null ||
                lockedAttempt.GatewayOrderId != orderId ||
                lockedAttempt.GatewayMode != webhook.Mode ||
                lockedAttempt.CashfreeCredentialId != credentialId ||
                lockedAttempt.PaymentIdempotencyKey != attempt.PaymentIdempotencyKey ||
                lockedAttempt.Amount != attempt.Amount ||
                (lockedAttempt.CfOrderId != null && lockedAttempt.CfOrderId != cfOrderId))
            {
                await tx.RollbackAsync();
                return "PurchaseChanged";
            }
        }
        else if (!lockedPurchase.HasPinnedCashfreeOrder ||
                 lockedPurchase.PaymentIdempotencyKey != purchase.PaymentIdempotencyKey ||
                 lockedPurchase.GatewayOrderId != orderId ||
                 lockedPurchase.CashfreeCredentialId != purchase.CashfreeCredentialId ||
                 (lockedPurchase.CfOrderId != null && lockedPurchase.CfOrderId != cfOrderId))
        {
            await tx.RollbackAsync();
            return "PurchaseChanged";
        }

        // =================================================
        // PAYMENTS - HANDLE DUPLICATE PROCESSED EVENTS
        // =================================================

        if (lockedEvent.ProcessingStatus == "Processed")
        {
            if (lockedEvent.SubscriptionPurchaseId !=
                    lockedPurchase.Id ||
                lockedEvent.GatewayOrderId != orderId ||
                lockedEvent.GatewayPaymentId != paymentId ||
                lockedPurchase.GatewayPaymentId != paymentId ||
                !lockedPurchase.IsGatewayPaymentVerified ||
                 !lockedPurchase.GatewayVerifiedAt.HasValue || !lockedPurchase.PaidAt.HasValue ||
                 lockedPurchase.CfOrderId != cfOrderId ||
                 lockedPurchase.PaymentStatus is not ("Paid" or "Refunded" or "PartiallyRefunded"))
            {
                await tx.RollbackAsync();

                return "ProcessedEventIdentityConflict";
            }

            // Recover previously verified initial purchases without allocating
            // another payment. Refund/dispute and clinic guards still apply.
            if (await TryActivateInitialAsync(lockedPurchase, DateTime.UtcNow))
                await _db.SaveChangesAsync();

            await tx.CommitAsync();

            return "AlreadyProcessed";
        }

        // =================================================
        // PAYMENTS - PREVENT DUPLICATE PAYMENT ALLOCATION
        //
        // A Cashfree payment must never be allocated
        // to multiple subscription purchases.
        // =================================================

        var paymentAssignedElsewhere =
            await _db.SubscriptionPurchases
                .AsNoTracking()
                .AnyAsync(x =>
                    x.Id != lockedPurchase.Id &&
                    x.GatewayPaymentId == paymentId) ||
            await _db.CmsSubscriptionPaymentAttempts
                .AsNoTracking()
                .AnyAsync(x =>
                    x.SubscriptionPurchaseId != lockedPurchase.Id &&
                    x.GatewayPaymentId == paymentId);

        if (paymentAssignedElsewhere)
        {
            await tx.RollbackAsync();

            return
                "PaymentAlreadyAssignedToAnotherPurchase";
        }

        // =================================================
        // PAYMENTS - PREVENT PAYMENT REPLACEMENT / DOUBLE CHARGE
        // =================================================

        if ((!string.IsNullOrWhiteSpace(lockedPurchase.GatewayPaymentId) &&
             lockedPurchase.GatewayPaymentId != paymentId) ||
            (lockedPurchase.ActivatedAt.HasValue &&
             (!lockedPurchase.IsGatewayPaymentVerified || lockedPurchase.GatewayPaymentId != paymentId)))
        {
            if (lockedAttempt != null &&
                (!string.Equals(lockedPurchase.GatewayOrderId, orderId, StringComparison.Ordinal) ||
                 lockedPurchase.GatewayPaymentId != paymentId))
            {
                var dupNow = DateTime.UtcNow;
                if (string.IsNullOrWhiteSpace(lockedAttempt.GatewayPaymentId))
                {
                    lockedAttempt.CfOrderId ??= cfOrderId;
                    lockedAttempt.GatewayOrderStatus = "PAID";
                    lockedAttempt.GatewayPaymentId = paymentId;
                    lockedAttempt.IsGatewayPaymentVerified = true;
                    lockedAttempt.GatewayVerifiedAtUtc ??= dupNow;
                    lockedAttempt.PaidAtUtc ??= dupNow;
                    lockedAttempt.Status = "DuplicateReviewRequired";
                    lockedAttempt.Notes = $"Late payment {paymentId} captured on order {orderId}; purchase already settled with {lockedPurchase.GatewayPaymentId ?? lockedPurchase.GatewayOrderId}.";
                    lockedAttempt.UpdatedAtUtc = dupNow;
                }

                lockedEvent.SubscriptionPurchaseId = lockedPurchase.Id;
                lockedEvent.GatewayOrderId = orderId;
                lockedEvent.GatewayPaymentId = paymentId;
                lockedEvent.ProcessingStatus = "ReviewRequired";
                lockedEvent.LastError = "Duplicate payment received on superseded order; manual refund review required.";
                if (lockedEvent.AttemptCount < int.MaxValue) lockedEvent.AttemptCount++;

                await _db.SaveChangesAsync();
                await tx.CommitAsync();
                return "DuplicatePaymentRequiresReview";
            }

            await tx.RollbackAsync();
            return "DifferentPaymentAlreadyRecorded";
        }

        // Do not allow a delayed successful-payment
        // webhook to overwrite a refunded purchase.

        if (lockedPurchase.PaymentStatus is "Refunded" or "PartiallyRefunded" ||
            await _db.CmsSubscriptionRefunds.AsNoTracking().AnyAsync(x =>
                x.SubscriptionPurchaseId == lockedPurchase.Id && x.Status != "failed"))
        {
            if (!lockedPurchase.IsGatewayPaymentVerified ||
                lockedPurchase.GatewayPaymentId != paymentId)
            {
                await tx.RollbackAsync();

                return "RefundedPurchaseConflict";
            }

            // Preserve the existing refunded status.
            // The payment event can still be recorded
            // as reconciled.

            var refundEventTime = DateTime.UtcNow;

            lockedEvent.GatewayOrderId = orderId;
            lockedEvent.GatewayPaymentId = paymentId;

            lockedEvent.SubscriptionPurchaseId =
                lockedPurchase.Id;

            lockedEvent.ProcessingStatus = "Processed";
            lockedEvent.ProcessedAt = refundEventTime;
            lockedEvent.LastError = null;
            if (lockedEvent.AttemptCount < int.MaxValue) lockedEvent.AttemptCount++;

            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            return "Processed";
        }

        // =================================================
        // PAYMENTS - UPDATE VERIFIED CASHFREE PAYMENT
        // =================================================

        if (lockedPurchase.PaymentStatus is not ("Pending" or "Failed" or "Paid"))
            return "PurchaseStatusRequiresReview";
        var now = DateTime.UtcNow;

        if (lockedAttempt != null)
        {
            var matchedOlderOrder = !string.Equals(lockedPurchase.GatewayOrderId, orderId, StringComparison.Ordinal);
            lockedAttempt.CfOrderId = cfOrderId;
            lockedAttempt.GatewayOrderStatus = "PAID";
            lockedAttempt.GatewayPaymentId = paymentId;
            lockedAttempt.IsGatewayPaymentVerified = true;
            lockedAttempt.GatewayVerifiedAtUtc ??= now;
            lockedAttempt.PaidAtUtc ??= now;
            lockedAttempt.Status = "Paid";
            if (matchedOlderOrder)
                lockedAttempt.Notes = $"Reconciled late payment webhook for earlier order {orderId}; replacement order {lockedPurchase.GatewayOrderId} superseded.";
            lockedAttempt.UpdatedAtUtc = now;

            if (matchedOlderOrder)
            {
                foreach (var sibling in lockedAttempts.Where(x => x.Id != lockedAttempt.Id && x.Status is "Pending" or "Active"))
                {
                    sibling.Status = "Superseded";
                    sibling.SupersededAtUtc ??= now;
                    sibling.Notes = $"Superseded after verified late webhook payment on earlier order {orderId}.";
                    sibling.UpdatedAtUtc = now;
                }

                // Associate purchase with the actually paid order & credential so refunds/disputes/activation
                // never attribute the old payment to a newer replacement order.
                lockedPurchase.GatewayOrderId = lockedAttempt.GatewayOrderId;
                lockedPurchase.CashfreeCredentialId = lockedAttempt.CashfreeCredentialId;
                lockedPurchase.PaymentIdempotencyKey = lockedAttempt.PaymentIdempotencyKey;
                lockedPurchase.PaymentSessionId = lockedAttempt.PaymentSessionId;
                lockedPurchase.GatewayMode = lockedAttempt.GatewayMode;
            }
        }

        lockedPurchase.CfOrderId = cfOrderId;

        lockedPurchase.GatewayPaymentId =
            paymentId;

        lockedPurchase.TransactionReference =
            paymentId;

        lockedPurchase.IsGatewayPaymentVerified =
            true;

        lockedPurchase.GatewayVerifiedAt ??=
            now;

        lockedPurchase.PaymentStatus =
            "Paid";

        // =================================================
        // PAYMENTS - PRESERVE EXISTING ADMIN ONBOARDING
        // =================================================

        if (lockedPurchase.PurchaseType == "Initial" &&
            lockedPurchase.AdminUserId.HasValue &&
            !lockedPurchase.HospitalId.HasValue)
        {
            lockedPurchase.AdminCreationStatus =
                "Created";
        }

        lockedPurchase.PaidAt ??= now;

        lockedPurchase.PaymentFailureReason =
            null;

        // Initial subscriptions for existing clinics may activate immediately.
        // Renewal/upgrade activation stays in its existing business workflow.
        // If prerequisites are missing, keep the verified Paid record and let
        // the existing verification/onboarding flow resolve activation later.
        await TryActivateInitialAsync(lockedPurchase, now);

        // =================================================
        // PAYMENTS - MARK WEBHOOK AS PROCESSED
        // =================================================

        lockedEvent.GatewayOrderId =
            orderId;

        lockedEvent.GatewayPaymentId =
            paymentId;

        lockedEvent.SubscriptionPurchaseId =
            lockedPurchase.Id;

        lockedEvent.ProcessingStatus =
            "Processed";

        lockedEvent.ProcessedAt =
            now;

        lockedEvent.LastError =
            null;

        if (lockedEvent.AttemptCount < int.MaxValue) lockedEvent.AttemptCount++;

        // =================================================
        // PAYMENTS - COMMIT ATOMIC DATABASE UPDATE
        //
        // Subscription payment verification and webhook
        // processing are committed together.
        // =================================================

        await _db.SaveChangesAsync();

        await tx.CommitAsync();

        return "Processed";
    }

    // =====================================================
    // PAYMENTS - READ CASHFREE JSON STRING OR NUMERIC ID
    // =====================================================

    private static string? ReadJsonString(
        JsonElement element,
        string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(
                propertyName,
                out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String =>
                value.GetString(),

            JsonValueKind.Number =>
                value.GetRawText(),

            _ => null
        };
    }

    // =====================================================
    // PAYMENTS - READ CASHFREE DECIMAL AMOUNT
    // =====================================================

    private static decimal? ReadJsonDecimal(
        JsonElement element,
        string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(
                propertyName,
                out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number &&
            value.TryGetDecimal(out var amount))
        {
            return amount;
        }

        if (value.ValueKind == JsonValueKind.String &&
            decimal.TryParse(
                value.GetString(),
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var stringAmount))
        {
            return stringAmount;
        }

        return null;
    }
}