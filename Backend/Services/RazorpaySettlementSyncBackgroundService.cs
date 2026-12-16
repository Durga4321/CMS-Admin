using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

/// <summary>
/// Retired Razorpay worker retained temporarily for startup compatibility.
/// Never contacts a gateway, resolves merchant credentials or changes the database.
/// Cashfree settlement synchronization belongs to CashfreeSettlementSyncBackgroundService.
/// </summary>
public sealed class RazorpaySettlementSyncBackgroundService : BackgroundService
{
    private readonly ILogger<RazorpaySettlementSyncBackgroundService> _logger;

    // Preserve the existing constructor until the legacy DI registration is removed.
    public RazorpaySettlementSyncBackgroundService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<RazorpaySettlementSyncBackgroundService> logger)
    {
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Deliberately ignore the shared settlement sync configuration.
        // Enabling Cashfree must never reactivate this retired worker.
        _logger.LogInformation("Legacy Razorpay settlement worker retired. No synchronization performed.");
        return Task.CompletedTask;
    }
}
