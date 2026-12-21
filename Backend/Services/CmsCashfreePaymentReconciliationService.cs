using System;
using System.Threading;
using System.Text.Json;
using System.Threading.Tasks;
using AuthDemo.Data;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Services;

// =====================================================
// PAYMENTS - CMS CASHFREE PAYMENT RECONCILIATION
//
// Uses CMS Owner credentials only.
// Hospital merchant credentials are never used here.
//
// This service independently verifies Cashfree payment
// evidence. It does not mutate or activate subscription
// purchases.
//
// 1. Validate subscription purchase identity.
// 2. Validate Cashfree payment and order identifiers.
// 3. Validate original merchant credential version.
// 4. Prevent duplicate payment association.
// 5. Independently verify successful Cashfree payment.
// 6. Preserve historical payment records.
// =====================================================

public sealed class CmsCashfreePaymentReconciliationService
{
    private readonly AppDbContext _db;

    private readonly CmsSubscriptionCashfreeService
        _gateway;

    // =====================================================
    // PAYMENTS - DEPENDENCY INJECTION
    // =====================================================

    public CmsCashfreePaymentReconciliationService(
        AppDbContext db,
        CmsSubscriptionCashfreeService gateway)
    {
        _db = db;
        _gateway = gateway;
    }

    // =====================================================
    // PAYMENTS - VERIFY CMS SUBSCRIPTION PAYMENT
    // =====================================================

    public async Task<PaymentVerificationResult> VerifyAsync(
        int purchaseId,
        string paymentId,
        CancellationToken cancellationToken = default)
    {
        // =================================================
        // PAYMENTS - VALIDATE REQUEST
        // =================================================

        if (purchaseId <= 0 ||
            string.IsNullOrWhiteSpace(paymentId))
        {
            return new(
                false,
                "Invalid purchase or payment ID.");
        }

        // Never silently modify a gateway identifier.
        // The caller must supply the exact Cashfree
        // cf_payment_id returned by the gateway.

        if (paymentId != paymentId.Trim() ||
            paymentId.Length > 150)
        {
            return new(
                false,
                "Invalid Cashfree payment ID format.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        // =================================================
        // PAYMENTS - LOAD SUBSCRIPTION PURCHASE
        // =================================================

        var purchase = await _db.SubscriptionPurchases
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.Id == purchaseId,
                cancellationToken);

        if (purchase == null)
        {
            return new(
                false,
                "Subscription purchase not found.");
        }

        // Locate the pinned credential for this payment across current purchase and attempt history.
        var matchingAttempt = await _db.CmsSubscriptionPaymentAttempts
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.SubscriptionPurchaseId == purchaseId &&
                x.GatewayPaymentId == paymentId,
                cancellationToken);

        var orderId = matchingAttempt?.GatewayOrderId ?? purchase.GatewayOrderId;
        var mode = matchingAttempt?.GatewayMode ?? purchase.GatewayMode;
        var credentialId = matchingAttempt?.CashfreeCredentialId ?? purchase.CashfreeCredentialId ?? 0;
        var expectedCfOrderId = matchingAttempt?.CfOrderId ?? purchase.CfOrderId;

        if (string.IsNullOrWhiteSpace(orderId))
        {
            return new(
                false,
                "Cashfree gateway order is missing.");
        }

        if (orderId != orderId.Trim() ||
            orderId.Length > 150)
        {
            return new(
                false,
                "Stored Cashfree order ID is invalid.");
        }

        if (!PaymentModePolicy.IsValidMode(mode))
        {
            return new(
                false,
                "Original Cashfree gateway mode is missing.");
        }

        if (credentialId <= 0 || purchase.RazorpayCredentialId.HasValue)
        {
            return new(
                false,
                "Original Cashfree merchant credential " +
                "is missing. Historical payments require " +
                "separate reconciliation.");
        }

        // =================================================
        // PAYMENTS - VALIDATE EXPECTED AMOUNT
        //
        // Cashfree uses currency units, such as rupees.
        // Do not multiply the purchase amount by 100.
        // =================================================

        if (purchase.Amount <= 0 || decimal.Round(purchase.Amount, 2) != purchase.Amount)
        {
            return new(
                false,
                "Subscription purchase amount is invalid.");
        }

        var expectedAmount = purchase.Amount;

        // =================================================
        // PAYMENTS - PREVENT PAYMENT ID REPLACEMENT
        // =================================================

        if (!string.IsNullOrWhiteSpace(
                purchase.GatewayPaymentId) &&
            !string.Equals(
                purchase.GatewayPaymentId,
                paymentId,
                StringComparison.Ordinal))
        {
            return new(
                false,
                "A different payment is already recorded " +
                "for this subscription purchase.");
        }

        // =================================================
        // PAYMENTS - PREVENT DUPLICATE PAYMENT ASSOCIATION
        //
        // A Cashfree payment must not be associated with
        // multiple CMS subscription purchases in the
        // same gateway environment.
        //
        // Historical non-Cashfree purchases are excluded.
        //
        // Database uniqueness is still required to enforce
        // this invariant across concurrent writers.
        // =================================================

        var usedElsewhere =
            await _db.SubscriptionPurchases
                .AsNoTracking()
                .AnyAsync(
                    x =>
                        x.Id != purchaseId &&
                        x.CashfreeCredentialId.HasValue &&
                        x.GatewayMode == mode &&
                        x.GatewayPaymentId == paymentId,
                    cancellationToken);

        if (usedElsewhere)
        {
            return new(
                false,
                "Cashfree payment is already associated " +
                "with another subscription purchase.");
        }

        // =================================================
        // PAYMENTS - INDEPENDENT CASHFREE VERIFICATION
        //
        // Verify using:
        //
        // 1. Original gateway mode.
        // 2. Original Cashfree order ID.
        // 3. Exact Cashfree payment ID.
        // 4. Expected subscription purchase amount.
        // 5. Original merchant credential version.
        //
        // The gateway service must verify successful
        // payment status, currency, amount and order identity.
        //
        // Never trust frontend payment success alone.
        // =================================================

        cancellationToken.ThrowIfCancellationRequested();

        var captured =
            await _gateway.VerifyCapturedOrderPaymentAsync(
                mode,
                orderId,
                paymentId,
                expectedAmount,
                credentialId,
                cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (!captured)
        {
            return new(
                false,
                "Cashfree could not confirm a matching " +
                "successful payment.");
        }

        // Require a unique successful attempt and confirm the provider order
        // identity using the original credential, including after key rotation.
        var successful = await _gateway.FindSuccessfulPaymentAsync(
            mode, orderId, expectedAmount, credentialId, cancellationToken);
        if (successful == null || successful.PaymentId != paymentId)
            return new(false, "Unique matching Cashfree payment required.");

        var remoteOrder = await _gateway.FetchOrderAsync(
            mode, orderId, credentialId, cancellationToken);
        if (!remoteOrder.TryGetProperty("cf_order_id", out var providerId))
            return new(false, "Cashfree provider order ID is missing.");
        var cfOrderId = providerId.ValueKind switch
        {
            JsonValueKind.String => providerId.GetString(),
            JsonValueKind.Number => providerId.GetRawText(),
            _ => null
        };
        if (string.IsNullOrWhiteSpace(cfOrderId) || cfOrderId.Length > 150 ||
            (!string.IsNullOrWhiteSpace(expectedCfOrderId) &&
             expectedCfOrderId != cfOrderId))
            return new(false, "Cashfree provider order identity mismatch.");

        // =================================================
        // PAYMENTS - RECHECK PURCHASE AFTER VERIFICATION
        //
        // Gateway verification involves an external HTTP
        // request. The purchase could have changed while
        // verification was in progress.
        //
        // Recheck its identity before returning success.
        // =================================================

        var currentPurchase =
            await _db.SubscriptionPurchases
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    x => x.Id == purchaseId,
                    cancellationToken);

        if (currentPurchase == null)
        {
            return new(
                false,
                "Subscription purchase is no longer available.");
        }

        if (matchingAttempt != null)
        {
            var currentAttempt = await _db.CmsSubscriptionPaymentAttempts
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == matchingAttempt.Id, cancellationToken);
            if (currentAttempt == null ||
                currentAttempt.GatewayOrderId != orderId ||
                currentAttempt.GatewayMode != mode ||
                currentAttempt.Amount != expectedAmount ||
                currentAttempt.CashfreeCredentialId != credentialId ||
                currentAttempt.CfOrderId != matchingAttempt.CfOrderId ||
                currentPurchase.RazorpayCredentialId.HasValue ||
                currentPurchase.HospitalId != purchase.HospitalId ||
                currentPurchase.AdminUserId != purchase.AdminUserId ||
                currentPurchase.PurchaseType != purchase.PurchaseType ||
                currentPurchase.SubscriptionPlanId != purchase.SubscriptionPlanId)
            {
                return new(
                    false,
                    "Subscription purchase or payment attempt changed during Cashfree verification. Please retry.");
            }
        }
        else if (currentPurchase.GatewayOrderId != orderId ||
            currentPurchase.GatewayMode != mode ||
            currentPurchase.Amount != expectedAmount ||
            currentPurchase.CashfreeCredentialId != credentialId ||
            currentPurchase.CfOrderId != purchase.CfOrderId ||
            currentPurchase.RazorpayCredentialId.HasValue ||
            currentPurchase.HospitalId != purchase.HospitalId ||
            currentPurchase.AdminUserId != purchase.AdminUserId ||
            currentPurchase.PurchaseType != purchase.PurchaseType ||
            currentPurchase.SubscriptionPlanId != purchase.SubscriptionPlanId ||
            currentPurchase.PaymentIdempotencyKey != purchase.PaymentIdempotencyKey)
        {
            return new(
                false,
                "Subscription purchase changed during " +
                "Cashfree verification. Please retry.");
        }

        // =================================================
        // PAYMENTS - RECHECK PAYMENT ASSOCIATION
        // =================================================

        if (!string.IsNullOrWhiteSpace(
                currentPurchase.GatewayPaymentId) &&
            !string.Equals(
                currentPurchase.GatewayPaymentId,
                paymentId,
                StringComparison.Ordinal))
        {
            return new(
                false,
                "A different payment was recorded during " +
                "Cashfree verification.");
        }

        var paymentAssignedElsewhere =
            await _db.SubscriptionPurchases
                .AsNoTracking()
                .AnyAsync(
                    x =>
                        x.Id != purchaseId &&
                        x.CashfreeCredentialId.HasValue &&
                        x.GatewayMode == mode &&
                        x.GatewayPaymentId == paymentId,
                    cancellationToken);

        if (paymentAssignedElsewhere)
        {
            return new(
                false,
                "Cashfree payment is already assigned " +
                "to another subscription purchase.");
        }

        // =================================================
        // PAYMENTS - SUCCESSFUL VERIFICATION
        //
        // IMPORTANT:
        //
        // This service does not:
        //
        // - Mark the purchase as Paid.
        // - Activate a clinic subscription.
        // - Create an Admin account.
        // - Modify hospital billing records.
        // - Process refunds.
        // - Change existing payment history.
        //
        // The calling reconciliation or payment controller
        // must revalidate and persist verified payment
        // evidence inside its own protected transaction.
        // =================================================

        return new(
            true,
            PaymentModePolicy.IsTestMode(mode)
                ? "Sandbox Cashfree payment verified; no real money collected."
                : "Successful Live Cashfree payment verified.");
    }
}