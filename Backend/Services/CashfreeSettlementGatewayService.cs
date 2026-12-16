using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;

namespace AuthDemo.Services;

public sealed class CashfreeSettlementGatewayService :
    ICashfreeSettlementSummaryProvider,
    ICashfreeSettlementEvidenceProvider
{
    private const string ApiVersion = "2026-01-01";

    private const int PageSize = 100;
    private const int MaximumPages = 100;
    private const int MaximumRecords = 10000;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AppDbContext _db;
    private readonly CashfreeCredentialStore _credentialStore;

    public CashfreeSettlementGatewayService(
        IHttpClientFactory httpClientFactory,
        AppDbContext db,
        CashfreeCredentialStore credentialStore)
    {
        _httpClientFactory = httpClientFactory;
        _db = db;
        _credentialStore = credentialStore;
    }

    // ==========================================
    // RESOLVE ORIGINAL MERCHANT CREDENTIAL
    // ==========================================

    private async Task<CashfreeMerchantCredential>
        ResolveCredentialAsync(
            string merchantType,
            int? hospitalId,
            string mode,
            int credentialId,
            CancellationToken ct)
    {
        if (merchantType is not ("CMS" or "Hospital"))
            throw new ArgumentException(
                "Invalid merchant type.");

        if (!PaymentModePolicy.IsValidMode(mode))
            throw new ArgumentException(
                "Invalid Cashfree mode.");

        if (credentialId <= 0)
            throw new ArgumentException(
                "Original credential is required.");

        if (merchantType == "Hospital" &&
            hospitalId is null or <= 0)
        {
            throw new ArgumentException(
                "Hospital ID is required.");
        }

        if (merchantType == "CMS" &&
            hospitalId.HasValue)
        {
            throw new ArgumentException(
                "CMS credentials cannot belong to a hospital.");
        }

        var credential = await _db
            .CashfreeMerchantCredentials
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == credentialId &&
                     x.MerchantType == merchantType &&
                     x.HospitalId == hospitalId &&
                     x.Mode == mode &&
                     x.IsVerified,
                ct);

        if (credential == null ||
            !credential.HasStoredCredentials() ||
            !PaymentModePolicy.IsModeAllowed(mode, credential.Mode) ||
            !credential.MatchesHistoricalPayment(merchantType, hospitalId, mode))
        {
            throw new InvalidOperationException(
                "Verified Cashfree credential not found.");
        }

        return credential;
    }

    // ==========================================
    // CASHFREE API TRANSPORT
    // ==========================================

    private async Task<JsonElement> SendAsync(
        CashfreeMerchantCredential credential,
        string path,
        object requestBody,
        CancellationToken ct)
    {
        if (path is not (
            "settlements" or
            "settlement/recon"))
        {
            throw new ArgumentException(
                "Unsupported settlement endpoint.");
        }

        var baseUrl = PaymentModePolicy.GetGatewayBaseUrl(credential.Mode);

        using var client =
            _httpClientFactory.CreateClient("CashfreePG");

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(new Uri(baseUrl), path));

        request.Headers.Add(
            "x-api-version",
            ApiVersion);

        request.Headers.Add(
            "x-client-id",
            _credentialStore.DecryptAppId(
                credential.EncryptedAppId));

        request.Headers.Add(
            "x-client-secret",
            _credentialStore.DecryptSecretKey(
                credential.EncryptedSecretKey));

        request.Headers.Add(
            "x-request-id",
            Guid.NewGuid().ToString());

        request.Headers.Accept.ParseAdd(
            "application/json");

        request.Content = new StringContent(
            JsonSerializer.Serialize(requestBody),
            Encoding.UTF8,
            "application/json");

        using var response =
            await client.SendAsync(request, ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Cashfree settlement API failed. " +
                $"HTTP {(int)response.StatusCode}.");
        }

        var content = await response.Content
            .ReadAsStringAsync(ct);

        using var document =
            JsonDocument.Parse(content);

        return document.RootElement.Clone();
    }

    // ==========================================
    // JSON VALIDATION HELPERS
    // ==========================================

    private static string ReadText(
        JsonElement element,
        string property)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(
                property, out var value))
        {
            throw new InvalidOperationException(
                $"Missing Cashfree field: {property}.");
        }

        string? result = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),

            JsonValueKind.Number => value.GetRawText(),

            _ => null
        };

        if (string.IsNullOrWhiteSpace(result))
        {
            throw new InvalidOperationException(
                $"Invalid Cashfree field: {property}.");
        }

        return result;
    }

    private static string ReadId(
        JsonElement element,
        string property)
    {
        var value = ReadText(element, property);

        if (value.Length > 150 ||
            value != value.Trim())
        {
            throw new InvalidOperationException(
                $"Invalid Cashfree identity: {property}.");
        }

        return value;
    }

    private static decimal ReadAmount(
        JsonElement element,
        string property)
    {
        if (!element.TryGetProperty(
                property, out var value) ||
            value.ValueKind != JsonValueKind.Number ||
            !value.TryGetDecimal(out var amount))
        {
            throw new InvalidOperationException(
                $"Invalid Cashfree amount: {property}.");
        }

        if (decimal.Round(amount, 2) != amount)
        {
            throw new InvalidOperationException(
                $"Invalid currency precision: {property}.");
        }

        return amount;
    }

    private static decimal ReadNonNegativeAmount(
        JsonElement element,
        string property)
    {
        var amount = ReadAmount(element, property);

        if (amount < 0m)
        {
            throw new InvalidOperationException(
                $"Negative Cashfree amount: {property}.");
        }

        return amount;
    }

    private static DateTime ReadUtcDate(
        JsonElement element,
        string property)
    {
        var value = ReadText(element, property);

        // Require an explicit timezone.
        if (!System.Text.RegularExpressions.Regex.IsMatch(
                value,
                @"(Z|[+-]\d{2}:\d{2})$"))
        {
            throw new InvalidOperationException(
                $"Missing timezone: {property}.");
        }

        if (!DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var result))
        {
            throw new InvalidOperationException(
                $"Invalid Cashfree timestamp: {property}.");
        }

        return result.UtcDateTime;
    }

    // ==========================================
    // FETCH COMPLETE PAGINATED RESPONSE
    // ==========================================

    private async Task<IReadOnlyList<JsonElement>>
        FetchAllPagesAsync(
            CashfreeMerchantCredential credential,
            string path,
            object filters,
            CancellationToken ct)
    {
        var records = new List<JsonElement>();

        var seenCursors =
            new HashSet<string>(StringComparer.Ordinal);

        string? cursor = null;

        for (var page = 0; page < MaximumPages; page++)
        {
            ct.ThrowIfCancellationRequested();

            var response = await SendAsync(
                credential,
                path,
                new
                {
                    pagination = new
                    {
                        limit = PageSize,
                        cursor
                    },
                    filters
                },
                ct);

            if (response.ValueKind != JsonValueKind.Object ||
                !response.TryGetProperty(
                    "data", out var data) ||
                data.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException(
                    "Invalid settlement response structure.");
            }

            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidOperationException(
                        "Invalid settlement record.");
                }

                records.Add(item.Clone());

                if (records.Count > MaximumRecords)
                {
                    throw new InvalidOperationException(
                        "Settlement record limit exceeded. " +
                        "Use a smaller reconciliation range.");
                }
            }

            if (!response.TryGetProperty(
                    "cursor", out var cursorValue))
            {
                throw new InvalidOperationException(
                    "Settlement pagination cursor is missing.");
            }

            if (cursorValue.ValueKind ==
                JsonValueKind.Null)
            {
                return records;
            }

            if (cursorValue.ValueKind !=
                JsonValueKind.String)
            {
                throw new InvalidOperationException(
                    "Invalid settlement pagination cursor.");
            }

            cursor = cursorValue.GetString();

            if (cursor == string.Empty)
            {
                return records;
            }

            if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > 8192 ||
                !seenCursors.Add(cursor))
            {
                throw new InvalidOperationException(
                    "Repeated or invalid settlement cursor.");
            }

            if (data.GetArrayLength() == 0)
            {
                throw new InvalidOperationException(
                    "Empty settlement page with continuation cursor.");
            }
        }

        // Never treat truncated results as complete.
        throw new InvalidOperationException(
            "Settlement pagination limit exceeded.");
    }

    // ==========================================
    // NORMALIZE SUCCESSFUL SETTLEMENT SUMMARY
    // ==========================================

    private static CashfreeSettlementSummary
        NormalizeSummary(JsonElement row)
    {
        var settlementId = ReadId(
            row, "cf_settlement_id");

        var status = ReadText(row, "status");

        if (status != "SUCCESS")
        {
            throw new InvalidOperationException(
                "Settlement payout is not successful.");
        }

        var utr = ReadId(
            row, "settlement_utr");

        var amount = ReadNonNegativeAmount(
            row, "amount_settled");

        if (amount <= 0m)
        {
            throw new InvalidOperationException(
                "Settlement payout must be positive.");
        }

        // Keep fee and tax components separate.
        // Do not recalculate the actual payout amount.

        var fees =
            ReadNonNegativeAmount(
                row, "pg_service_charge") +
            ReadNonNegativeAmount(
                row, "settlement_charge") +
            ReadNonNegativeAmount(
                row, "split_service_charge");

        var tax =
            ReadNonNegativeAmount(
                row, "pg_service_tax") +
            ReadNonNegativeAmount(
                row, "settlement_tax") +
            ReadNonNegativeAmount(
                row, "split_service_tax");

        var processedAt = ReadUtcDate(
            row, "settlement_processed_on");

        return new CashfreeSettlementSummary(
            settlementId,
            "processed",
            amount,
            fees,
            tax,
            utr,
            processedAt);
    }

    // ==========================================
    // FETCH HOSPITAL OR CMS SETTLEMENT SUMMARIES
    // ==========================================

    public async Task<IReadOnlyList<CashfreeSettlementSummary>>
        FetchAsync(
            string merchantType,
            int? hospitalId,
            string mode,
            int credentialId,
            DateTime fromUtc,
            DateTime toUtc,
            CancellationToken cancellationToken)
    {
        if (fromUtc.Kind != DateTimeKind.Utc ||
            toUtc.Kind != DateTimeKind.Utc ||
            toUtc <= fromUtc ||
            (toUtc - fromUtc).TotalDays > 93)
        {
            throw new ArgumentException(
                "Invalid UTC settlement date range.");
        }

        var credential = await ResolveCredentialAsync(
            merchantType,
            hospitalId,
            mode,
            credentialId,
            cancellationToken);

        var records = await FetchAllPagesAsync(
            credential,
            "settlements",
            new
            {
                settlement_status =
                    new[] { "SUCCESS" },

                start_date = fromUtc.ToString(
                    "O", CultureInfo.InvariantCulture),

                end_date = toUtc.ToString(
                    "O", CultureInfo.InvariantCulture)
            },
            cancellationToken);

        var summaries =
            new Dictionary<string, CashfreeSettlementSummary>(
                StringComparer.OrdinalIgnoreCase);

        foreach (var row in records)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var summary = NormalizeSummary(row);

            if (summary.CreatedAt < fromUtc ||
                summary.CreatedAt > toUtc)
            {
                throw new InvalidOperationException(
                    "Settlement is outside the requested " +
                    "processed date range.");
            }

            if (summaries.TryGetValue(
                    summary.Id, out var previous))
            {
                if (previous != summary)
                {
                    throw new InvalidOperationException(
                        "Conflicting settlement summaries.");
                }

                continue;
            }

            summaries.Add(summary.Id, summary);
        }

        return summaries.Values
            .OrderBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .ToList();
    }

    // ==========================================
    // FETCH ONE SETTLEMENT SUMMARY
    // ==========================================

    private async Task<CashfreeSettlementSummary>
        FetchSettlementByIdAsync(
            CashfreeMerchantCredential credential,
            string settlementId,
            CancellationToken ct)
    {
        var rows = await FetchAllPagesAsync(
            credential,
            "settlements",
            new
            {
                cf_settlement_ids =
                    new[] { settlementId }
            },
            ct);

        if (rows.Count != 1)
        {
            throw new InvalidOperationException(
                "Unique settlement identity could not be verified.");
        }

        var summary = NormalizeSummary(rows[0]);

        if (summary.Id != settlementId)
        {
            throw new InvalidOperationException(
                "Cashfree settlement identity mismatch.");
        }

        return summary;
    }

    // ==========================================
    // FETCH TRANSACTION-LEVEL SETTLEMENT EVIDENCE
    // ==========================================

    public async Task<CashfreeSettlementEvidenceReport>
        FetchAsync(
            int hospitalId,
            string mode,
            string settlementId,
            int credentialId,
            CancellationToken cancellationToken)
    {
        if (hospitalId <= 0 ||
            string.IsNullOrWhiteSpace(settlementId) ||
            settlementId.Length > 150 ||
            settlementId != settlementId.Trim())
        {
            throw new ArgumentException(
                "Invalid hospital settlement identity.");
        }

        var credential = await ResolveCredentialAsync(
            "Hospital",
            hospitalId,
            mode,
            credentialId,
            cancellationToken);

        var summary = await FetchSettlementByIdAsync(
            credential,
            settlementId,
            cancellationToken);

        var records = await FetchAllPagesAsync(
            credential,
            "settlement/recon",
            new
            {
                cf_settlement_ids =
                    new[] { settlementId }
            },
            cancellationToken);

        if (records.Count == 0)
        {
            throw new InvalidOperationException(
                "Settlement has no transaction evidence.");
        }

        var lines =
            new List<CashfreeSettlementEvidenceLine>();

        var identities =
            new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in records)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var line = NormalizeEvidenceLine(
                row,
                settlementId,
                summary.Utr);

            if (!identities.Add(
                    line.GatewayTransactionId))
            {
                throw new InvalidOperationException(
                    "Duplicate settlement event identity.");
            }

            lines.Add(line);
        }

        // Check provider summary again after reading all pages.
        // Do not reconcile if the payout changed during retrieval.

        var confirmedSummary =
            await FetchSettlementByIdAsync(
                credential,
                settlementId,
                cancellationToken);

        if (confirmedSummary != summary)
        {
            throw new InvalidOperationException(
                "Settlement changed during evidence retrieval.");
        }

        return new CashfreeSettlementEvidenceReport(
            hospitalId,
            mode,
            credentialId,
            settlementId,
            "INR",
            summary.Amount,
            true,
            true,
            lines);
    }


    // CMS evidence uses its own report type; no artificial hospital ID.
    // This is a read-only candidate report, not a bank or accounting confirmation.
    public sealed record CmsSettlementEvidenceReport(
        long SettlementRecordId, string Mode, int CredentialId,
        string SettlementId, string MerchantAccountId, string Utr,
        decimal PayoutAmount, decimal FeeAmount, decimal TaxAmount,
        DateTime ProcessedAtUtc, DateTime EvidenceFetchedAtUtc,
        IReadOnlyList<CashfreeSettlementEvidenceLine> Lines,
        bool BankCreditVerified, bool TransactionMatchingVerified);

    // The caller must enforce the CMS settlement evidence feature gate before
    // calling this method. The inherited gateway contract requires independent
    // verification before use. No database rows are changed by this method.
    public async Task<CmsSettlementEvidenceReport> FetchCmsEvidenceAsync(
        long settlementRecordId, CancellationToken ct = default)
    {
        if (settlementRecordId <= 0)
            throw new ArgumentOutOfRangeException(nameof(settlementRecordId));

        var local = await _db.CmsGatewaySettlements.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == settlementRecordId, ct);
        if (local == null || local.Provider != "Cashfree" ||
            !PaymentModePolicy.IsValidMode(local.Mode) || local.Currency != "INR" ||
            local.CashfreeCredentialId is null or <= 0 ||
            local.Status != "processed" || local.Amount <= 0m ||
            string.IsNullOrWhiteSpace(local.SettlementId) ||
            local.SettlementId.Length > 150 || local.SettlementId != local.SettlementId.Trim() ||
            local.CfSettlementId != local.SettlementId ||
            string.IsNullOrWhiteSpace(local.Utr) ||
            string.IsNullOrWhiteSpace(local.ProviderMerchantAccountId))
            throw new InvalidOperationException("Original CMS settlement identity is incomplete.");

        var mode = local.Mode;
        var credentialId = local.CashfreeCredentialId.Value;
        var settlementId = local.SettlementId;
        var account = local.ProviderMerchantAccountId!;
        var credential = await ResolveCredentialAsync("CMS", null, mode, credentialId, ct);
        // Conservatively reject ambiguous historical merchant mappings.
        if (!await _db.CmsOwnerMerchantSettings.AsNoTracking().AnyAsync(x =>
                x.Id == 1 && x.Provider == "Cashfree" && x.Mode == mode &&
                x.ProviderMerchantAccountId == account, ct) ||
            await _db.HospitalMerchantSettings.AsNoTracking().AnyAsync(x =>
                x.Provider == "Cashfree" && x.Mode == mode &&
                x.ProviderMerchantAccountId == account, ct) ||
            await _db.CashfreeMerchantCredentials.AsNoTracking().CountAsync(x =>
                x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == mode, ct) != 1)
            throw new InvalidOperationException("CMS merchant mapping requires manual review.");

        var summary = await FetchSettlementByIdAsync(credential, settlementId, ct);
        if (summary.Utr != local.Utr || summary.Amount != local.Amount ||
            summary.Fees != local.FeeAmount || summary.Tax != local.TaxAmount ||
            summary.CreatedAt != local.SettledAt)
            throw new InvalidOperationException("Stored CMS settlement differs from gateway summary.");

        var records = await FetchAllPagesAsync(credential, "settlement/recon",
            new { cf_settlement_ids = new[] { settlementId } }, ct);
        if (records.Count == 0)
            throw new InvalidOperationException("CMS settlement has no transaction evidence.");

        var lines = new List<CashfreeSettlementEvidenceLine>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in records)
        {
            ct.ThrowIfCancellationRequested();
            var line = NormalizeEvidenceLine(row, settlementId, summary.Utr);
            if (!seen.Add(line.GatewayTransactionId))
                throw new InvalidOperationException("Duplicate CMS settlement event identity.");
            // Unsupported events are retained for manual review by the caller.
            lines.Add(line);
        }

        var confirmed = await FetchSettlementByIdAsync(credential, settlementId, ct);
        if (confirmed != summary)
            throw new InvalidOperationException("CMS settlement changed during evidence retrieval.");

        var current = await _db.CmsGatewaySettlements.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == settlementRecordId, ct);
        if (current == null || !current.RowVersion.SequenceEqual(local.RowVersion) ||
            !await _db.CashfreeMerchantCredentials.AsNoTracking().AnyAsync(x =>
                x.Id == credentialId && x.MerchantType == "CMS" && x.HospitalId == null &&
                x.Mode == mode && x.IsVerified && x.EncryptedAppId == credential.EncryptedAppId &&
                x.EncryptedSecretKey == credential.EncryptedSecretKey, ct) ||
            !await _db.CmsOwnerMerchantSettings.AsNoTracking().AnyAsync(x =>
                x.Id == 1 && x.Provider == "Cashfree" && x.Mode == mode &&
                x.ProviderMerchantAccountId == account, ct) ||
            await _db.HospitalMerchantSettings.AsNoTracking().AnyAsync(x =>
                x.Provider == "Cashfree" && x.Mode == mode &&
                x.ProviderMerchantAccountId == account, ct) ||
            await _db.CashfreeMerchantCredentials.AsNoTracking().CountAsync(x =>
                x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == mode, ct) != 1)
            throw new InvalidOperationException("CMS settlement or merchant mapping changed.");

        // A successful gateway read does not establish a bank deposit or local
        // transaction matching. The caller must recheck ownership before writing.
        return new CmsSettlementEvidenceReport(settlementRecordId, mode, credentialId,
            settlementId, account, summary.Utr, summary.Amount, summary.Fees,
            summary.Tax, summary.CreatedAt, DateTime.UtcNow, lines.AsReadOnly(), false, false);
    }

    // Chargeback evidence candidates are intentionally separate from the existing
    // settlement allocation interface. A settlement event ID is not a dispute ID.
    public sealed record ChargebackEvidenceCandidate(
        string SettlementId, string SettlementEventId, string EventType,
        string Direction, string Currency, decimal EventAmount,
        decimal SettlementAmount, decimal FeeAmount, decimal TaxAmount,
        bool IsDisputeDebitCandidate);

    public sealed record ChargebackEvidenceCandidateReport(
        int HospitalId, string Mode, int CredentialId, string SettlementId,
        string Utr, decimal PayoutAmount,
        IReadOnlyList<ChargebackEvidenceCandidate> Candidates,
        bool DisputeIdentityVerified, bool FinancialPostingEnabled);

    public async Task<ChargebackEvidenceCandidateReport> FetchChargebackCandidatesAsync(
        int hospitalId, string mode, string settlementId, int credentialId,
        CancellationToken ct = default)
    {
        if (hospitalId <= 0 || string.IsNullOrWhiteSpace(settlementId) ||
            settlementId.Length > 150 || settlementId != settlementId.Trim())
            throw new ArgumentException("Invalid hospital settlement identity.");

        var credential = await ResolveCredentialAsync(
            "Hospital", hospitalId, mode, credentialId, ct);
        var summary = await FetchSettlementByIdAsync(credential, settlementId, ct);
        var rows = await FetchAllPagesAsync(credential, "settlement/recon",
            new { cf_settlement_ids = new[] { settlementId } }, ct);
        if (rows.Count == 0)
            throw new InvalidOperationException("Settlement has no transaction evidence.");

        var candidates = new List<ChargebackEvidenceCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            // Validate every row, including unrelated payments and refunds.
            var line = NormalizeEvidenceLine(row, settlementId, summary.Utr);
            if (!seen.Add(line.GatewayTransactionId))
                throw new InvalidOperationException("Duplicate settlement event identity.");

            var details = row.GetProperty("event_details");
            var type = ReadText(details, "event_type");
            var direction = ReadText(details, "sale_type");
            if (type is "PAYMENT" or "REFUND")
                continue;

            // Cashfree's public settlement guide identifies DISPUTE debits.
            // Other event types and credits remain unclassified. Do not infer
            // reversal semantics, dispute IDs, or fee treatment from the name.
            candidates.Add(new ChargebackEvidenceCandidate(
                settlementId, line.GatewayTransactionId, type, direction,
                ReadText(details, "event_currency"),
                ReadNonNegativeAmount(details, "event_amount"),
                ReadNonNegativeAmount(details, "event_settlement_amount"),
                ReadNonNegativeAmount(details, "event_service_charge"),
                ReadNonNegativeAmount(details, "event_service_tax"),
                type == "DISPUTE" && direction == "DEBIT"));
        }

        var confirmed = await FetchSettlementByIdAsync(credential, settlementId, ct);
        if (confirmed != summary)
            throw new InvalidOperationException("Settlement changed during evidence retrieval.");

        // Read-only candidates, not a verified dispute-level financial report.
        return new ChargebackEvidenceCandidateReport(
            hospitalId, mode, credentialId, settlementId, summary.Utr,
            summary.Amount, candidates.AsReadOnly(), false, false);
    }

    // ==========================================
    // NORMALIZE TRANSACTION EVIDENCE
    // ==========================================

    private static CashfreeSettlementEvidenceLine
        NormalizeEvidenceLine(
            JsonElement row,
            string expectedSettlementId,
            string expectedUtr)
    {
        var settlement =
            row.GetProperty("settlement_details");

        var eventDetails =
            row.GetProperty("event_details");

        var settlementId = ReadId(
            settlement, "cf_settlement_id");

        var utr = ReadId(
            settlement, "settlement_utr");

        if (settlementId != expectedSettlementId ||
            utr != expectedUtr)
        {
            throw new InvalidOperationException(
                "Settlement evidence identity mismatch.");
        }

        var eventId = ReadId(
            eventDetails, "event_id");

        var eventType = ReadText(
            eventDetails, "event_type");

        var currency = ReadText(
            eventDetails, "event_currency");

        var eventStatus = ReadText(
            eventDetails, "event_status");

        var direction = ReadText(
            eventDetails, "sale_type");

        if (currency != "INR" ||
            eventStatus != "SUCCESS" ||
            direction is not ("CREDIT" or "DEBIT"))
        {
            throw new InvalidOperationException(
                "Unsupported settlement event information.");
        }

        var gross = ReadNonNegativeAmount(
            eventDetails, "event_amount");

        var net = ReadNonNegativeAmount(
            eventDetails, "event_settlement_amount");

        var fees = ReadNonNegativeAmount(
            eventDetails, "event_service_charge");

        var tax = ReadNonNegativeAmount(
            eventDetails, "event_service_tax");

        string entityType;
        string entityId;

        switch (eventType)
        {
            case "PAYMENT":
                {
                    entityType = "payment";

                    var payment =
                        row.GetProperty("payment_details");

                    entityId = ReadId(
                        payment, "cf_payment_id");

                    if (direction != "CREDIT" ||
                        ReadText(payment, "status") != "SUCCESS" ||
                        ReadText(
                            payment, "payment_currency") != "INR" ||
                        ReadAmount(
                            payment, "payment_amount") != gross)
                    {
                        throw new InvalidOperationException(
                            "Payment settlement evidence mismatch.");
                    }

                    break;
                }

            case "REFUND":
                {
                    entityType = "refund";

                    if (direction != "DEBIT")
                    {
                        throw new InvalidOperationException(
                            "Unexpected refund settlement direction.");
                    }

                    entityId = ReadRefundId(row);

                    break;
                }

            default:
                {
                    // Preserve unsupported events.
                    // The reconciliation service must mark these
                    // for manual review instead of ignoring them.

                    entityType = eventType.ToLowerInvariant();

                    entityId = eventId;

                    break;
                }
        }

        var credit = direction == "CREDIT"
            ? net
            : 0m;

        var debit = direction == "DEBIT"
            ? net
            : 0m;

        // Some Cashfree event IDs may be shared across
        // different event types.

        var transactionId = $"{eventType}:{eventId}";

        if (transactionId.Length > 150)
        {
            throw new InvalidOperationException(
                "Settlement transaction identity is too long.");
        }

        return new CashfreeSettlementEvidenceLine(
            settlementId,
            entityType,
            entityId,
            transactionId,
            currency,
            gross,
            debit,
            credit,
            fees,
            tax);
    }

    // ==========================================
    // VALIDATE REFUND IDENTITY
    // ==========================================

    private static string ReadRefundId(
        JsonElement row)
    {
        if (!row.TryGetProperty(
                "refund_details", out var refunds) ||
            refunds.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                "Missing refund settlement evidence.");
        }

        var ids = new HashSet<string>(
            StringComparer.Ordinal);

        foreach (var refund in refunds.EnumerateArray())
        {
            if (refund.ValueKind != JsonValueKind.Object ||
                !refund.TryGetProperty(
                    "refund_id", out var id))
            {
                continue;
            }

            if (id.ValueKind == JsonValueKind.Null)
                continue;

            var value = ReadId(refund, "refund_id");

            ids.Add(value);
        }

        if (ids.Count != 1)
        {
            throw new InvalidOperationException(
                "Unique refund identity could not be established.");
        }

        return ids.Single();
    }
}