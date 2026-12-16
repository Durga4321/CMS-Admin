using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

/// <summary>
/// Synchronizes provider settlement summaries into separate hospital and CMS ledgers.
/// This is NOT transaction-level settlement reconciliation.
/// Disabled by default using Payments:SettlementSync:Enabled.
/// </summary>
public sealed class CashfreeSettlementSyncBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<CashfreeSettlementSyncBackgroundService> _logger;
    private readonly IHostEnvironment? _environment;

    public CashfreeSettlementSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<CashfreeSettlementSyncBackgroundService> logger,
        IHostEnvironment? environment = null)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
        _environment = environment;
    }

    private bool IsEnabled() => _configuration.GetValue<bool>("Payments:SettlementSync:Enabled") &&
        _configuration.GetValue<bool>("Payments:SettlementSync:CashfreeSummaryVerified");

    private bool IsLiveSettlementEnvironment() =>
        PaymentModePolicy.IsLiveSettlementEnvironmentAllowed(_configuration, null, _environment);

    private bool CanSyncLive() => IsEnabled() && IsLiveSettlementEnvironment();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Keep the worker alive while disabled; configuration can be reloaded.
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromMinutes(1);
            try
            {
                if (CanSyncLive())
                {
                    var intervalHours = Math.Clamp(
                        _configuration.GetValue<int?>("Payments:SettlementSync:IntervalHours") ?? 24, 1, 168);
                    var lookbackDays = Math.Clamp(
                        _configuration.GetValue<int?>("Payments:SettlementSync:LookbackDays") ?? 7, 1, 93);
                    await SyncAllAsync(lookbackDays, stoppingToken);
                    delay = TimeSpan.FromHours(intervalHours);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _logger.LogWarning("Scheduled Cashfree settlement sync failed. ErrorType={ErrorType}", ex.GetType().Name);
                delay = TimeSpan.FromMinutes(5);
            }

            // Poll for disablement during the normal interval.
            try
            {
                var until = DateTime.UtcNow + delay;
                while (DateTime.UtcNow < until && !stoppingToken.IsCancellationRequested)
                {
                    var remaining = until - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero) break;
                    await Task.Delay(remaining < TimeSpan.FromMinutes(1) ? remaining : TimeSpan.FromMinutes(1), stoppingToken);
                    if (!CanSyncLive()) break;
                }
                if (!CanSyncLive())
                    await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    private async Task SyncAllAsync(int lookbackDays, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (!CanSyncLive()) return;

        var to = DateTime.UtcNow;
        var from = to.AddDays(-lookbackDays);

        var hospitals = await db.HospitalMerchantSettings
            .AsNoTracking()
            .Where(x => x.Provider == "Cashfree" && x.IsEnabled && x.IsCredentialVerified &&
                        x.KycStatus == "Approved" && x.Mode == "Live" &&
                        x.ProviderMerchantAccountId != null &&
                        x.ProviderMerchantAccountId != "")
            .Select(x => new { x.HospitalId, x.Mode, x.ProviderMerchantAccountId })
            .ToListAsync(cancellationToken);

        // Reject ambiguous account ownership, including inactive settings.
        var allHospitalAccounts = await db.HospitalMerchantSettings.AsNoTracking()
            .Where(x => x.Provider == "Cashfree" && x.Mode == "Live")
            .Select(x => new { x.HospitalId, x.ProviderMerchantAccountId })
            .ToListAsync(cancellationToken);
        var ownerAccount = await db.CmsOwnerMerchantSettings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);

        // Do not sync an unexpected mode or process the same merchant twice.
        foreach (var merchant in hospitals
                     .Where(x => x.HospitalId > 0 && x.Mode == "Live")
                     .Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanSyncLive()) return;

            if (allHospitalAccounts.Count(x => x.HospitalId == merchant.HospitalId) != 1 ||
                allHospitalAccounts.Count(x => string.Equals(x.ProviderMerchantAccountId,
                    merchant.ProviderMerchantAccountId, StringComparison.OrdinalIgnoreCase)) != 1 ||
                string.IsNullOrWhiteSpace(merchant.ProviderMerchantAccountId) ||
                (ownerAccount != null && ownerAccount.Provider == "Cashfree" && ownerAccount.Mode == "Live" &&
                    string.Equals(ownerAccount.ProviderMerchantAccountId, merchant.ProviderMerchantAccountId,
                        StringComparison.OrdinalIgnoreCase)))
            {
                _logger.LogWarning("Ambiguous Cashfree merchant ownership. HospitalId={HospitalId}", merchant.HospitalId);
                continue;
            }

            await using var merchantScope = _scopeFactory.CreateAsyncScope();
            var merchantDb = merchantScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var gateway = merchantScope.ServiceProvider.GetService<ICashfreeSettlementSummaryProvider>();
            if (gateway == null) { _logger.LogWarning("Cashfree settlement summary adapter not registered."); return; }

            try
            {
                var credential = await merchantDb.CashfreeMerchantCredentials.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.MerchantType == "Hospital" && x.HospitalId == merchant.HospitalId && x.Mode == merchant.Mode &&
                    x.IsActive && x.IsVerified && x.RetiredAt == null, cancellationToken);
                if (credential == null || !credential.CanUseForNewPayments("Hospital", merchant.HospitalId, merchant.Mode))
                {
                    _logger.LogWarning("No eligible Cashfree credential for hospital {HospitalId}.", merchant.HospitalId);
                    continue;
                }
                // Preserve the conservative rotation guard until account history is verified.
                // New summary rows now store their original credential ID.
                if (await merchantDb.CashfreeMerchantCredentials.AsNoTracking().CountAsync(x =>
                    x.MerchantType == "Hospital" && x.HospitalId == merchant.HospitalId &&
                    x.Mode == merchant.Mode, cancellationToken) != 1)
                {
                    _logger.LogWarning("Settlement import skipped: ambiguous credential history.");
                    continue;
                }
                if (!CanSyncLive()) return;
                var settlements = await gateway.FetchAsync("Hospital", merchant.HospitalId, merchant.Mode, credential.Id, from, to, cancellationToken);

                if (settlements == null)
                {
                    _logger.LogWarning(
                        "Null settlement response for hospital {HospitalId}, mode {Mode}.",
                        merchant.HospitalId, merchant.Mode);
                    continue;
                }

                if (!CanSyncLive()) return;
                var validated = ValidateBatch(settlements, from, to);
                await using var tx = await merchantDb.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable, cancellationToken);
                var settingsStillEligible = await merchantDb.HospitalMerchantSettings.AsNoTracking().AnyAsync(x =>
                    x.HospitalId == merchant.HospitalId && x.Provider == "Cashfree" &&
                    x.Mode == merchant.Mode && x.IsEnabled && x.IsCredentialVerified &&
                    x.KycStatus == "Approved" && x.ProviderMerchantAccountId == merchant.ProviderMerchantAccountId, cancellationToken);
                var credentialStillEligible = await merchantDb.CashfreeMerchantCredentials.AsNoTracking()
                    .AnyAsync(x => x.Id == credential.Id && x.MerchantType == "Hospital" &&
                        x.HospitalId == merchant.HospitalId && x.Mode == merchant.Mode && x.IsActive &&
                        x.IsVerified && x.RetiredAt == null &&
                        x.EncryptedAppId == credential.EncryptedAppId &&
                        x.EncryptedSecretKey == credential.EncryptedSecretKey, cancellationToken);
                if (!settingsStillEligible || !credentialStillEligible ||
                    await merchantDb.CashfreeMerchantCredentials.CountAsync(x =>
                        x.MerchantType == "Hospital" && x.HospitalId == merchant.HospitalId &&
                        x.Mode == merchant.Mode, cancellationToken) != 1 ||
                    await merchantDb.HospitalMerchantSettings.CountAsync(x =>
                        x.HospitalId == merchant.HospitalId && x.Provider == "Cashfree" &&
                        x.Mode == merchant.Mode, cancellationToken) != 1 ||
                    await merchantDb.HospitalMerchantSettings.CountAsync(x =>
                        x.Provider == "Cashfree" && x.Mode == merchant.Mode &&
                        x.ProviderMerchantAccountId == merchant.ProviderMerchantAccountId, cancellationToken) != 1 ||
                    await merchantDb.CmsOwnerMerchantSettings.AnyAsync(x =>
                        x.Provider == "Cashfree" && x.Mode == merchant.Mode &&
                        x.ProviderMerchantAccountId == merchant.ProviderMerchantAccountId, cancellationToken))
                    throw new InvalidOperationException("Merchant settings or credentials changed during settlement fetch.");
                var synced = 0;

                foreach (var item in validated)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!CanSyncLive()) return;
                    var settlementId = item.Id;

                    var row = await merchantDb.HospitalGatewaySettlements
                        .SingleOrDefaultAsync(x =>
                            x.HospitalId == merchant.HospitalId &&
                            x.Mode == merchant.Mode &&
                            x.SettlementId == settlementId,
                            cancellationToken);

                    if (row != null)
                    {
                        if (row.Provider != "Cashfree" || row.CashfreeCredentialId != credential.Id ||
                            row.ProviderMerchantAccountId != merchant.ProviderMerchantAccountId ||
                            row.CfSettlementId != settlementId || row.Currency != "INR" ||
                            row.Status != item.Status || row.Amount != item.Amount ||
                            row.FeeAmount != item.Fees || row.TaxAmount != item.Tax ||
                            row.Utr != item.Utr || row.SettledAt != item.CreatedAt)
                            _logger.LogWarning("Existing hospital settlement conflicts with gateway summary. HospitalId={HospitalId}, SettlementId={SettlementId}. Manual review required.", merchant.HospitalId, settlementId);
                        continue; // Preserve historical summaries.
                    }
                    if (row == null)
                    {
                        row = new HospitalGatewaySettlement
                        {
                            HospitalId = merchant.HospitalId,
                            Mode = merchant.Mode,
                            SettlementId = settlementId
                        };
                        merchantDb.HospitalGatewaySettlements.Add(row);
                    }

                    // Persist the original credential and provider identity for new rows only.
                    var now = DateTime.UtcNow;
                    row.Provider = "Cashfree";
                    row.CashfreeCredentialId = credential.Id;
                    row.CfSettlementId = settlementId;
                    row.ProviderMerchantAccountId = merchant.ProviderMerchantAccountId;
                    row.Currency = "INR";
                    row.NetAmount = item.Amount;
                    row.GatewayProcessedAtUtc = item.CreatedAt;
                    row.LastGatewayCheckAtUtc = now;
                    row.LastSuccessfulSyncAtUtc = now;
                    row.LastSyncAttemptAtUtc = now;
                    row.SyncAttemptCount = 1;
                    row.UpdatedAtUtc = now;
                    // Summary import is not independent bank or transaction-level verification.
                    row.ReconciliationStatus = "Pending";
                    row.Status = item.Status;
                    row.Amount = item.Amount;
                    row.FeeAmount = item.Fees;
                    row.TaxAmount = item.Tax;
                    row.Utr = item.Utr;
                    row.SettledAt = item.CreatedAt;
                    row.SyncedAt = DateTime.UtcNow;
                    synced++;
                }

                if (!CanSyncLive()) return;
                await merchantDb.SaveChangesAsync(cancellationToken);
                if (!CanSyncLive()) return; // Dispose rolls back the uncommitted transaction.
                await tx.CommitAsync(cancellationToken);
                _logger.LogInformation(
                    "Hospital settlement summaries synced. HospitalId={HospitalId}, Mode={Mode}, Count={Count}",
                    merchant.HospitalId, merchant.Mode, synced);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Settlement sync failed for hospital {HospitalId}, mode {Mode}. ErrorType={ErrorType}",
                    merchant.HospitalId, merchant.Mode, ex.GetType().Name);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!CanSyncLive()) return;

        var cmsMerchant = await db.CmsOwnerMerchantSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == 1, cancellationToken);

        if (cmsMerchant == null ||
            cmsMerchant.Provider != "Cashfree" || !cmsMerchant.IsEnabled || !cmsMerchant.IsCredentialVerified ||
            cmsMerchant.KycStatus != "Approved" ||
            string.IsNullOrWhiteSpace(cmsMerchant.ProviderMerchantAccountId) ||
            cmsMerchant.Mode != "Live")
        {
            _logger.LogDebug("CMS owner settlement sync skipped: eligible merchant not configured.");
            return;
        }

        if (allHospitalAccounts.Any(x => string.Equals(x.ProviderMerchantAccountId,
            cmsMerchant.ProviderMerchantAccountId, StringComparison.OrdinalIgnoreCase)))
        {
            _logger.LogWarning("CMS Cashfree account overlaps a hospital account; sync skipped.");
            return;
        }

        await using var cmsScope = _scopeFactory.CreateAsyncScope();
        var cmsDb = cmsScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cmsGateway = cmsScope.ServiceProvider.GetService<ICashfreeSettlementSummaryProvider>();
        if (cmsGateway == null) { _logger.LogWarning("Cashfree settlement summary adapter not registered."); return; }

        try
        {
            var credential = await cmsDb.CashfreeMerchantCredentials.AsNoTracking().SingleOrDefaultAsync(x =>
                x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == cmsMerchant.Mode &&
                x.IsActive && x.IsVerified && x.RetiredAt == null, cancellationToken);
            if (credential == null || !credential.CanUseForNewPayments("CMS", null, cmsMerchant.Mode)) return;
            // Preserve the conservative rotation guard until account history is verified.
            // New summary rows now store their original credential ID.
            if (await cmsDb.CashfreeMerchantCredentials.AsNoTracking().CountAsync(x =>
                x.MerchantType == "CMS" && x.HospitalId == null &&
                x.Mode == cmsMerchant.Mode, cancellationToken) != 1)
            {
                _logger.LogWarning("Settlement import skipped: ambiguous credential history.");
                return;
            }
            if (!CanSyncLive()) return;
            var settlements = await cmsGateway.FetchAsync("CMS", null, cmsMerchant.Mode, credential.Id, from, to, cancellationToken);
            if (settlements == null)
            {
                _logger.LogWarning("Null CMS settlement response. Mode={Mode}", cmsMerchant.Mode);
                return;
            }

            if (!CanSyncLive()) return;
            var validated = ValidateBatch(settlements, from, to);
            await using var tx = await cmsDb.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken);
            var settingsStillEligible = await cmsDb.CmsOwnerMerchantSettings.AsNoTracking().AnyAsync(x =>
                x.Id == 1 && x.Provider == "Cashfree" && x.Mode == cmsMerchant.Mode &&
                x.IsEnabled && x.IsCredentialVerified && x.KycStatus == "Approved" &&
                x.ProviderMerchantAccountId == cmsMerchant.ProviderMerchantAccountId, cancellationToken);
            var credentialStillEligible = await cmsDb.CashfreeMerchantCredentials.AsNoTracking()
                .AnyAsync(x => x.Id == credential.Id && x.MerchantType == "CMS" &&
                    x.HospitalId == null && x.Mode == cmsMerchant.Mode && x.IsActive &&
                    x.IsVerified && x.RetiredAt == null &&
                    x.EncryptedAppId == credential.EncryptedAppId &&
                    x.EncryptedSecretKey == credential.EncryptedSecretKey, cancellationToken);
            if (!settingsStillEligible || !credentialStillEligible ||
                await cmsDb.CashfreeMerchantCredentials.CountAsync(x =>
                    x.MerchantType == "CMS" && x.HospitalId == null &&
                    x.Mode == cmsMerchant.Mode, cancellationToken) != 1 ||
                await cmsDb.HospitalMerchantSettings.AnyAsync(x =>
                    x.Provider == "Cashfree" && x.Mode == cmsMerchant.Mode &&
                    x.ProviderMerchantAccountId == cmsMerchant.ProviderMerchantAccountId, cancellationToken))
                throw new InvalidOperationException("Merchant settings or credentials changed during settlement fetch.");
            var synced = 0;

            foreach (var item in validated)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!CanSyncLive()) return;
                var settlementId = item.Id;

                var row = await cmsDb.CmsGatewaySettlements
                    .SingleOrDefaultAsync(x =>
                        x.Mode == cmsMerchant.Mode &&
                        x.SettlementId == settlementId,
                        cancellationToken);

                if (row != null)
                {
                    if (row.Provider != "Cashfree" || row.CashfreeCredentialId != credential.Id ||
                        row.ProviderMerchantAccountId != cmsMerchant.ProviderMerchantAccountId ||
                        row.CfSettlementId != settlementId || row.Currency != "INR" ||
                        row.Status != item.Status || row.Amount != item.Amount ||
                        row.FeeAmount != item.Fees || row.TaxAmount != item.Tax ||
                        row.Utr != item.Utr || row.SettledAt != item.CreatedAt)
                        _logger.LogWarning("Existing CMS settlement conflicts with gateway summary. SettlementId={SettlementId}. Manual review required.", settlementId);
                    continue; // Preserve historical summaries.
                }
                if (row == null)
                {
                    row = new CmsGatewaySettlement
                    {
                        Mode = cmsMerchant.Mode,
                        SettlementId = settlementId
                    };
                    cmsDb.CmsGatewaySettlements.Add(row);
                }

                // Persist the original credential and provider identity for new rows only.
                var now = DateTime.UtcNow;
                row.Provider = "Cashfree";
                row.CashfreeCredentialId = credential.Id;
                row.CfSettlementId = settlementId;
                row.ProviderMerchantAccountId = cmsMerchant.ProviderMerchantAccountId;
                row.Currency = "INR";
                row.NetAmount = item.Amount;
                row.GatewayProcessedAtUtc = item.CreatedAt;
                row.LastGatewayCheckAtUtc = now;
                row.LastSuccessfulSyncAtUtc = now;
                row.LastSyncAttemptAtUtc = now;
                row.SyncAttemptCount = 1;
                row.UpdatedAtUtc = now;
                // Summary import is not independent bank or transaction-level verification.
                row.ReconciliationStatus = "Pending";
                row.Status = item.Status;
                row.Amount = item.Amount;
                row.FeeAmount = item.Fees;
                row.TaxAmount = item.Tax;
                row.Utr = item.Utr;
                row.SettledAt = item.CreatedAt;
                row.SyncedAt = DateTime.UtcNow;
                synced++;
            }

            if (!CanSyncLive()) return;
            await cmsDb.SaveChangesAsync(cancellationToken);
            if (!CanSyncLive()) return;
            await tx.CommitAsync(cancellationToken);
            _logger.LogInformation(
                "CMS settlement summaries synced. Mode={Mode}, Count={Count}",
                cmsMerchant.Mode, synced);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Settlement sync failed for CMS owner, mode {Mode}. ErrorType={ErrorType}", cmsMerchant.Mode, ex.GetType().Name);
        }
    }
    // The adapter owns provider pagination and merchant identity validation.
    // Reject conflicting duplicate IDs rather than importing the first occurrence.
    private IReadOnlyList<CashfreeSettlementSummary> ValidateBatch(
        IReadOnlyList<CashfreeSettlementSummary> settlements, DateTime from, DateTime to)
    {
        if (settlements.Count > 10000)
            throw new InvalidOperationException("Settlement batch exceeds import limit; use a shorter lookback window.");
        var accepted = new Dictionary<string, CashfreeSettlementSummary>(StringComparer.OrdinalIgnoreCase);
        var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in settlements)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || item.Id.Length > 150 ||
                item.Id != item.Id.Trim() || item.Id.Any(char.IsControl) || item.Status != "processed" ||
                item.CreatedAt.Kind != DateTimeKind.Utc || item.CreatedAt < from || item.CreatedAt > to ||
                string.IsNullOrWhiteSpace(item.Utr) || item.Utr.Length > 150 || item.Utr != item.Utr.Trim() || item.Utr.Any(char.IsControl) ||
                item.Amount <= 0m || item.Fees < 0m || item.Tax < 0m ||
                decimal.Round(item.Amount, 2) != item.Amount ||
                decimal.Round(item.Fees, 2) != item.Fees || decimal.Round(item.Tax, 2) != item.Tax)
            {
                _logger.LogWarning("Invalid Cashfree settlement summary; batch rejected to avoid partial evidence import.");
                throw new InvalidOperationException("Invalid normalized Cashfree settlement summary.");
            }
            if (accepted.TryGetValue(item.Id, out var previous))
            {
                if (previous != item) conflicts.Add(item.Id);
            }
            else accepted.Add(item.Id, item);
        }
        if (conflicts.Count > 0)
            throw new InvalidOperationException("Conflicting Cashfree settlement IDs require manual review.");
        return accepted.Values.OrderBy(x => x.Id, StringComparer.Ordinal).ToList();
    }
}

// Adapter must authenticate with the exact pinned DB credential, exhaust pagination,
// validate merchant identity and normalize only provider-reported processed payouts.
// A provider payout summary is not independent evidence of bank credit.
// Amount is net payout in INR; fees and taxes are separate INR amounts.
public interface ICashfreeSettlementSummaryProvider
{
    Task<IReadOnlyList<CashfreeSettlementSummary>> FetchAsync(string merchantType,
        int? hospitalId, string mode, int credentialId, DateTime fromUtc, DateTime toUtc,
        CancellationToken cancellationToken);
}

public sealed record CashfreeSettlementSummary(string Id, string Status, decimal Amount,
    decimal Fees, decimal Tax, string Utr, DateTime CreatedAt);
