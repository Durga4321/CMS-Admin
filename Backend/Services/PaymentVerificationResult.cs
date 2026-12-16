namespace AuthDemo.Services;

// =====================================================
// PAYMENTS - PAYMENT VERIFICATION RESULT
//
// Shared verification contract across Cashfree payment
// reconciliation services.
// =====================================================

public sealed record PaymentVerificationResult(
    bool Verified,
    string Message);
