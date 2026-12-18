
using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using AuthDemo.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace AuthDemo.Services;

public static class PaymentModePolicy
{
    public const string TestMode = "Test";
    public const string LiveMode = "Live";
    public const string AllowLiveInDevelopmentKey = "Payments:AllowLiveInDevelopment";

    public static bool IsDevelopmentHost(IHostEnvironment? environment = null)
    {
        if (environment != null)
            return environment.IsDevelopment();

        var envName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");

        return string.Equals(envName, Environments.Development, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLiveAllowedInDevelopment(
        IConfiguration? configuration,
        IHostEnvironment? environment = null)
    {
        if (configuration == null || !IsDevelopmentHost(environment))
            return false;

        var server = configuration["Payments:SandboxIsolation:Server"]?.Trim();
        var database = configuration["Payments:SandboxIsolation:Database"]?.Trim();
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(database))
            return false;

        return configuration.GetValue<bool>(AllowLiveInDevelopmentKey);
    }

    /// <summary>
    /// Evaluates whether the requested financial mode ("Test" or "Live") is authorized
    /// for the configured environment and connected database.
    ///
    /// - Production (SandboxIsolation omitted): permits ONLY Live mode; Test is blocked.
    /// - Development (SandboxIsolation configured and matching connected DB):
    ///   permits Test by default, and permits Live ONLY when
    ///   Payments:AllowLiveInDevelopment is explicitly true.
    /// - Any partial SandboxIsolation declaration or mismatched DB fails closed.
    /// </summary>
    public static bool IsFinancialEnvironmentAllowed(
        IConfiguration? configuration,
        AppDbContext? db,
        [NotNullWhen(true)] string? mode,
        IHostEnvironment? environment = null)
    {
        if (db == null)
            return false;

        return IsFinancialEnvironmentAllowed(
            configuration,
            db.Database.GetDbConnection(),
            mode,
            environment);
    }

    public static bool IsFinancialEnvironmentAllowed(
        IConfiguration? configuration,
        DbConnection? connection,
        [NotNullWhen(true)] string? mode,
        IHostEnvironment? environment = null)
    {
        if (configuration == null || !IsValidMode(mode))
            return false;

        var sandboxServer = configuration["Payments:SandboxIsolation:Server"]?.Trim();
        var sandboxDatabase = configuration["Payments:SandboxIsolation:Database"]?.Trim();
        var hasServer = !string.IsNullOrWhiteSpace(sandboxServer);
        var hasDatabase = !string.IsNullOrWhiteSpace(sandboxDatabase);

        // Partial sandbox configuration must always fail closed.
        if (hasServer != hasDatabase)
            return false;

        // Production / non-sandbox deployments permit Live mode only.
        if (!hasServer)
            return mode == LiveMode;

        if (!IsDevelopmentHost(environment))
            return false;

        if (connection == null ||
            !string.Equals(connection.DataSource, sandboxServer, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(connection.Database, sandboxDatabase, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (mode == TestMode)
            return true;

        return configuration.GetValue<bool>(AllowLiveInDevelopmentKey);
    }

    /// <summary>
    /// Config-only environment validation used where a DbContext connection is unavailable
    /// (for example email formatting helpers after ledger persistence has already been checked).
    /// </summary>
    public static bool IsFinancialEnvironmentConfigured(
        IConfiguration? configuration,
        [NotNullWhen(true)] string? mode,
        IHostEnvironment? environment = null)
    {
        if (configuration == null || !IsValidMode(mode))
            return false;

        var sandboxServer = configuration["Payments:SandboxIsolation:Server"]?.Trim();
        var sandboxDatabase = configuration["Payments:SandboxIsolation:Database"]?.Trim();
        var hasServer = !string.IsNullOrWhiteSpace(sandboxServer);
        var hasDatabase = !string.IsNullOrWhiteSpace(sandboxDatabase);

        if (hasServer != hasDatabase)
            return false;

        if (!hasServer)
            return mode == LiveMode;

        if (!IsDevelopmentHost(environment))
            return false;

        if (mode == TestMode)
            return true;

        return configuration.GetValue<bool>(AllowLiveInDevelopmentKey);
    }

    public static bool IsLiveSettlementEnvironmentAllowed(
        IConfiguration? configuration,
        AppDbContext? db = null,
        IHostEnvironment? environment = null)
    {
        return db != null
            ? IsFinancialEnvironmentAllowed(configuration, db, LiveMode, environment)
            : IsFinancialEnvironmentConfigured(configuration, LiveMode, environment);
    }

    public static string GetEnvironmentMismatchMessage(
        IConfiguration? configuration,
        string? requestedMode,
        IHostEnvironment? environment = null)
    {
        if (string.Equals(requestedMode, LiveMode, StringComparison.Ordinal) &&
            IsDevelopmentHost(environment) &&
            configuration != null &&
            !configuration.GetValue<bool>(AllowLiveInDevelopmentKey))
        {
            return "Live mode is disabled in Development. Set Payments:AllowLiveInDevelopment to true only after explicit authorization.";
        }

        return "Selected mode does not match the configured financial environment.";
    }

    public static bool AreCredentialKeysCompatibleWithMode(
        string? mode,
        string? appId,
        string? secretKey,
        out string errorMessage)
    {
        errorMessage = string.Empty;
        if (!IsValidMode(mode))
        {
            errorMessage = "Invalid Cashfree merchant mode.";
            return false;
        }

        var normalizedSecret = secretKey?.Trim() ?? string.Empty;
        var normalizedAppId = appId?.Trim() ?? string.Empty;

        if (mode == TestMode)
        {
            if (normalizedSecret.StartsWith("cfsk_ma_prod_", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "Live Cashfree credentials cannot be verified in Test mode.";
                return false;
            }
        }
        else if (mode == LiveMode)
        {
            if (normalizedSecret.StartsWith("cfsk_ma_test_", StringComparison.OrdinalIgnoreCase) ||
                normalizedAppId.StartsWith("TEST", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "Test Cashfree credentials cannot be verified in Live mode.";
                return false;
            }
        }

        return true;
    }

    // =====================================================
    // NORMALIZE MERCHANT PAYMENT MODE
    // =====================================================

    public static string NormalizeMode(string? mode)
    {
        if (string.Equals(
                mode?.Trim(),
                TestMode,
                StringComparison.OrdinalIgnoreCase))
        {
            return TestMode;
        }

        if (string.Equals(
                mode?.Trim(),
                LiveMode,
                StringComparison.OrdinalIgnoreCase))
        {
            return LiveMode;
        }

        throw new InvalidOperationException(
            "Merchant payment mode must be Test or Live.");
    }

    // =====================================================
    // VALIDATE PAYMENT MODE
    // =====================================================

    public static bool IsValidMode([NotNullWhen(true)] string? mode)
    {
        return mode is TestMode or LiveMode;
    }

    public static bool IsTestMode([NotNullWhen(true)] string? mode)
    {
        return mode == TestMode;
    }

    public static bool IsLiveMode([NotNullWhen(true)] string? mode)
    {
        return mode == LiveMode;
    }

    // =====================================================
    // VALIDATE MERCHANT AND TRANSACTION MODE
    // =====================================================

    public static bool IsModeAllowed(
        string? transactionMode,
        string? merchantMode)
    {
        return IsValidMode(transactionMode) &&
               IsValidMode(merchantMode) &&
               string.Equals(
                   transactionMode,
                   merchantMode,
                   StringComparison.Ordinal);
    }

    public static void EnsureModeAllowed(
        string? transactionMode,
        string? merchantMode)
    {
        if (!IsModeAllowed(transactionMode, merchantMode))
        {
            throw new InvalidOperationException(
                "Transaction mode does not match the " +
                "original merchant credential mode.");
        }
    }

    // =====================================================
    // DYNAMIC CASHFREE GATEWAY URL
    // =====================================================

    public static string GetGatewayBaseUrl(string? merchantMode)
    {
        return NormalizeMode(merchantMode) switch
        {
            TestMode => "https://sandbox.cashfree.com/pg/",

            LiveMode => "https://api.cashfree.com/pg/",

            _ => throw new InvalidOperationException(
                "Invalid Cashfree merchant mode.")
        };
    }

    // =====================================================
    // PAYMENT ALLOCATION
    // =====================================================

    public static bool CanAllocate(
        string? transactionMode,
        string? merchantMode,
        bool paymentVerified,
        bool merchantIdentityVerified,
        bool financialEnvironmentVerified)
    {
        return IsModeAllowed(transactionMode, merchantMode) &&
               paymentVerified &&
               merchantIdentityVerified &&
               financialEnvironmentVerified;
    }

    // =====================================================
    // SUBSCRIPTION ACTIVATION
    // =====================================================

    public static bool CanActivateSubscription(
        string? transactionMode,
        string? merchantMode,
        bool paymentVerified,
        bool merchantIdentityVerified,
        bool financialEnvironmentVerified)
    {
        return CanAllocate(
            transactionMode,
            merchantMode,
            paymentVerified,
            merchantIdentityVerified,
            financialEnvironmentVerified);
    }

    // =====================================================
    // REFUND VALIDATION
    // =====================================================

    public static bool CanProcessRefund(
        string? originalTransactionMode,
        string? originalMerchantMode,
        bool originalPaymentVerified)
    {
        return IsModeAllowed(
                   originalTransactionMode,
                   originalMerchantMode) &&
               originalPaymentVerified;
    }

    // =====================================================
    // ACTUAL BANK SETTLEMENT
    // =====================================================

    public static bool CanConfirmBankSettlement(string? mode)
    {
        return IsLiveMode(mode);
    }

    // =====================================================
    // ACTUAL CHARGEBACK ADJUSTMENT
    // =====================================================

    public static bool CanApplyChargebackAdjustment(string? mode)
    {
        return IsLiveMode(mode);
    }

    // =====================================================
    // PAYMENT NOTIFICATION TITLE
    // =====================================================

    public static string GetNotificationTitle(
        string title,
        string? mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var normalizedMode = NormalizeMode(mode);

        return normalizedMode == TestMode
            ? $"TEST - {title.Trim()}"
            : title.Trim();
    }

    // =====================================================
    // PAYMENT NOTIFICATION MESSAGE
    // =====================================================

    public static string GetNotificationMessage(
        string message,
        string? mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        var normalizedMode = NormalizeMode(mode);

        return normalizedMode == TestMode
            ? $"Sandbox payment. No real money transferred. {message.Trim()}"
            : message.Trim();
    }

    public enum CashfreeWebhookFlow
    {
        Unified = 0,
        CmsSubscription = 1,
        HospitalPayment = 2
    }

    public static string? GetConfiguredCashfreeWebhookUrl(IConfiguration? configuration) =>
        GetConfiguredCashfreeWebhookUrl(configuration, CashfreeWebhookFlow.Unified, null);

    public static string? GetConfiguredCashfreeWebhookUrl(
        IConfiguration? configuration,
        CashfreeWebhookFlow flow,
        string? mode)
    {
        var normalizedMode = NormalizeMode(mode);
        var section = flow switch
        {
            CashfreeWebhookFlow.CmsSubscription => "CmsOwner",
            CashfreeWebhookFlow.HospitalPayment => "Hospital",
            _ => "Cashfree"
        };

        var candidates = new List<string?>();
        if (flow != CashfreeWebhookFlow.Unified)
        {
            var template = configuration?[$"Payments:{section}:WebhookUrlTemplate"]?.Trim();
            if (!string.IsNullOrWhiteSpace(template) && normalizedMode != null)
            {
                candidates.Add(template.Replace("{mode}", normalizedMode, StringComparison.OrdinalIgnoreCase));
            }
            candidates.Add(configuration?[$"Payments:{section}:WebhookUrl"]?.Trim());
        }

        candidates.Add(configuration?["Payments:Cashfree:WebhookUrl"]?.Trim());

        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
                string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return uri.AbsoluteUri;
            }
        }

        return null;
    }

    public static string? GetConfiguredCashfreeReturnUrl(
        IConfiguration? configuration,
        CashfreeWebhookFlow flow,
        string orderId)
    {
        if (string.IsNullOrWhiteSpace(orderId))
            return null;

        var section = flow switch
        {
            CashfreeWebhookFlow.CmsSubscription => "CmsOwner",
            CashfreeWebhookFlow.HospitalPayment => "Hospital",
            _ => "Cashfree"
        };

        var candidates = new[]
        {
            configuration?[$"Payments:{section}:ReturnUrlTemplate"]?.Trim(),
            configuration?["Payments:Cashfree:ReturnUrlTemplate"]?.Trim()
        };

        var escapedOrderId = Uri.EscapeDataString(orderId);
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            var expanded = candidate.Replace("{order_id}", escapedOrderId, StringComparison.OrdinalIgnoreCase);
            if (Uri.TryCreate(expanded, UriKind.Absolute, out var uri) &&
                string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return uri.AbsoluteUri;
            }
        }

        return null;
    }

    public static string? GetConfiguredCashfreeWebhookMode(IConfiguration? configuration)
    {
        var mode = configuration?["Payments:Cashfree:WebhookMode"]
            ?? configuration?["Payments:CmsOwner:WebhookMode"];
        return NormalizeMode(mode);
    }

    public static object BuildCashfreeOrderPayload(
        string orderId,
        decimal amount,
        string customerId,
        string customerPhone,
        IConfiguration? configuration) =>
        BuildCashfreeOrderPayload(
            orderId,
            amount,
            customerId,
            customerPhone,
            configuration,
            CashfreeWebhookFlow.Unified,
            null);

    public static object BuildCashfreeOrderPayload(
        string orderId,
        decimal amount,
        string customerId,
        string customerPhone,
        IConfiguration? configuration,
        CashfreeWebhookFlow flow,
        string? mode = null)
    {
        var customerDetails = new
        {
            customer_id = customerId,
            customer_phone = customerPhone
        };

        var notifyUrl = GetConfiguredCashfreeWebhookUrl(configuration, flow, mode);
        var returnUrl = GetConfiguredCashfreeReturnUrl(configuration, flow, orderId);

        if (!string.IsNullOrWhiteSpace(notifyUrl) && !string.IsNullOrWhiteSpace(returnUrl))
        {
            return new
            {
                order_id = orderId,
                order_amount = amount,
                order_currency = "INR",
                customer_details = customerDetails,
                order_meta = new
                {
                    notify_url = notifyUrl,
                    return_url = returnUrl
                }
            };
        }

        if (!string.IsNullOrWhiteSpace(notifyUrl))
        {
            return new
            {
                order_id = orderId,
                order_amount = amount,
                order_currency = "INR",
                customer_details = customerDetails,
                order_meta = new
                {
                    notify_url = notifyUrl
                }
            };
        }

        if (!string.IsNullOrWhiteSpace(returnUrl))
        {
            return new
            {
                order_id = orderId,
                order_amount = amount,
                order_currency = "INR",
                customer_details = customerDetails,
                order_meta = new
                {
                    return_url = returnUrl
                }
            };
        }

        return new
        {
            order_id = orderId,
            order_amount = amount,
            order_currency = "INR",
            customer_details = customerDetails
        };
    }
}
