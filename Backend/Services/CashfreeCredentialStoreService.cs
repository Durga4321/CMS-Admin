using System;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace AuthDemo.Services;

// =====================================================
// PAYMENTS - CASHFREE CREDENTIAL STORE
//
// Secure encryption and decryption of:
//
// 1. Cashfree CMS owner App ID.
// 2. Cashfree CMS owner Secret Key.
// 3. Cashfree hospital App ID.
// 4. Cashfree hospital Secret Key.
//
// Credentials are configured through authorized APIs
// and stored encrypted in the database.
//
// IMPORTANT:
// Do not change the existing protection purpose or
// Data Protection application name. Existing encrypted
// credentials must remain readable.
// =====================================================

public class CashfreeCredentialStore
{
    private readonly IDataProtector _protector;

    private const string ProtectionPurpose =
        "CashfreeMerchantCredentials.v1";

    // =====================================================
    // PAYMENTS - DEPENDENCY INJECTION
    // =====================================================

    public CashfreeCredentialStore(
        IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _protector = provider.CreateProtector(
            ProtectionPurpose);
    }

    // =====================================================
    // PAYMENTS - ENCRYPT CREDENTIAL
    // =====================================================

    public string Encrypt(string plainText)
    {
        ValidateCredential(
            plainText,
            nameof(plainText));

        return _protector.Protect(plainText);
    }

    // =====================================================
    // PAYMENTS - DECRYPT CREDENTIAL
    // =====================================================

    public string Decrypt(string encryptedText)
    {
        if (string.IsNullOrWhiteSpace(encryptedText))
        {
            throw new ArgumentException(
                "Encrypted Cashfree credential cannot be empty.",
                nameof(encryptedText));
        }

        string decrypted;

        try
        {
            decrypted = _protector.Unprotect(
                encryptedText);
        }
        catch (CryptographicException)
        {
            // Never include the encrypted credential
            // or decrypted merchant secret in errors.
            //
            // Keep the exception type compatible with
            // the Cashfree webhook verifier.

            throw new CryptographicException(
                "Unable to decrypt Cashfree credential. " +
                "Verify the configured Data Protection keys.");
        }

        if (string.IsNullOrWhiteSpace(decrypted))
        {
            throw new CryptographicException(
                "Decrypted Cashfree credential is invalid.");
        }

        return decrypted;
    }

    // =====================================================
    // PAYMENTS - ENCRYPT CASHFREE APP ID
    // =====================================================

    public string EncryptAppId(string appId)
    {
        ValidateCredential(
            appId,
            nameof(appId));

        return Encrypt(appId);
    }

    // =====================================================
    // PAYMENTS - ENCRYPT CASHFREE SECRET KEY
    // =====================================================

    public string EncryptSecretKey(string secretKey)
    {
        ValidateCredential(
            secretKey,
            nameof(secretKey));

        return Encrypt(secretKey);
    }

    // =====================================================
    // PAYMENTS - DECRYPT CASHFREE APP ID
    // =====================================================

    public string DecryptAppId(
        string encryptedAppId)
    {
        return Decrypt(encryptedAppId);
    }

    // =====================================================
    // PAYMENTS - DECRYPT CASHFREE SECRET KEY
    // =====================================================

    public string DecryptSecretKey(
        string encryptedSecretKey)
    {
        return Decrypt(encryptedSecretKey);
    }

    // =====================================================
    // PAYMENTS - SAFE CREDENTIAL DECRYPTION
    //
    // Used when checking stored credentials without
    // exposing their values in API error responses.
    // =====================================================

    public bool TryDecrypt(
        string? encryptedText,
        out string decryptedText)
    {
        decryptedText = string.Empty;

        if (string.IsNullOrWhiteSpace(encryptedText))
            return false;

        try
        {
            decryptedText = Decrypt(encryptedText);

            return true;
        }
        catch (CryptographicException)
        {
            decryptedText = string.Empty;

            return false;
        }
        catch (ArgumentException)
        {
            decryptedText = string.Empty;

            return false;
        }
        catch (InvalidOperationException)
        {
            decryptedText = string.Empty;

            return false;
        }
    }

    // =====================================================
    // PAYMENTS - MASK APP ID FOR API RESPONSES
    //
    // Only the last four characters are displayed.
    //
    // Example:
    // ************1234
    //
    // Never expose the complete App ID unnecessarily.
    // =====================================================

    public string MaskAppId(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return string.Empty;

        if (appId.Length <= 4)
        {
            return new string('*', appId.Length);
        }

        return new string(
                   '*',
                   appId.Length - 4)
               + appId[^4..];
    }

    // =====================================================
    // PAYMENTS - MASK ENCRYPTED APP ID
    //
    // Useful for merchant settings GET APIs.
    //
    // Returns only a masked representation.
    // Never returns the decrypted App ID directly.
    // =====================================================

    public string MaskEncryptedAppId(
        string? encryptedAppId)
    {
        if (!TryDecrypt(
                encryptedAppId,
                out var appId))
        {
            return string.Empty;
        }

        return MaskAppId(appId);
    }

    // =====================================================
    // PAYMENTS - MASK SECRET KEY
    //
    // Secret keys are completely masked.
    // Do not expose even their final characters.
    // =====================================================

    public string MaskSecretKey(string? secretKey)
    {
        return string.IsNullOrWhiteSpace(secretKey)
            ? string.Empty
            : "********";
    }

    // =====================================================
    // PAYMENTS - VALIDATE ENCRYPTED CREDENTIAL
    // =====================================================

    public bool CanDecrypt(string encryptedText)
    {
        return TryDecrypt(
            encryptedText,
            out _);
    }

    // =====================================================
    // PAYMENTS - VALIDATE MERCHANT CREDENTIAL PAIR
    //
    // Confirms that both stored values can be decrypted.
    //
    // IMPORTANT:
    // This does not verify credentials with Cashfree.
    // Actual merchant authentication must be performed
    // through a Cashfree gateway API.
    // =====================================================

    public bool CanDecryptCredentials(
        string? encryptedAppId,
        string? encryptedSecretKey)
    {
        return TryDecryptCredentials(
            encryptedAppId,
            encryptedSecretKey,
            out _,
            out _);
    }

    // Resolve both values together for internal gateway calls only.
    // The caller must first select the correct merchant and mode from
    // the database. Never serialize these outputs in an API response.
    public bool TryDecryptCredentials(
        string? encryptedAppId,
        string? encryptedSecretKey,
        out string appId,
        out string secretKey)
    {
        appId = string.Empty;
        secretKey = string.Empty;

        if (!TryDecrypt(encryptedAppId, out var resolvedAppId) ||
            !TryDecrypt(encryptedSecretKey, out var resolvedSecretKey))
        {
            return false;
        }

        appId = resolvedAppId;
        secretKey = resolvedSecretKey;
        return true;
    }

    // =====================================================
    // PAYMENTS - CREDENTIAL INPUT VALIDATION
    //
    // Never silently trim or modify credentials.
    // The exact values supplied by Cashfree are required.
    // =====================================================

    private static void ValidateCredential(
        string? value,
        string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(
                "Cashfree credential cannot be empty.",
                parameterName);
        }

        if (value.Length > 4096)
        {
            throw new ArgumentException(
                "Cashfree credential exceeds the allowed length.",
                parameterName);
        }

        if (!string.Equals(
                value,
                value.Trim(),
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Cashfree credential contains leading " +
                "or trailing whitespace.",
                parameterName);
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                throw new ArgumentException(
                    "Cashfree credential contains invalid characters.",
                    parameterName);
            }
        }
    }
}

// =====================================================
// PAYMENTS - CASHFREE CREDENTIAL STORE COMPATIBILITY
//
// Existing Cashfree services use:
//
// CashfreeCredentialStore
//
// The newly modified webhook verifier uses:
//
// CashfreeCredentialStoreService
//
// This compatibility class ensures both use the same
// encryption purpose and credential storage behaviour.
//
// Register both types correctly in Program.cs during
// the final integration stage.
// =====================================================

public sealed class CashfreeCredentialStoreService
    : CashfreeCredentialStore
{
    public CashfreeCredentialStoreService(
        IDataProtectionProvider provider)
        : base(provider)
    {
    }
}
