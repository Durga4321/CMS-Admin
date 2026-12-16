using System.Data;
using AuthDemo.Data;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace AuthDemo.Services;

/// <summary>
/// Serializes reconciliation of a single hospital settlement across application instances
/// using a MySQL session-owned named advisory lock.
///
/// IMPORTANT: Every reconciliation entry point must use ExecuteAsync with the same
/// hospital ID and gateway-settlement record ID. The operation should use its own
/// DbContext/transaction; this lock connection is deliberately kept separate.
/// </summary>
public sealed class HospitalSettlementReconciliationLockService
{
    private const int LockWaitSeconds = 30;
    private const int AcquireCommandTimeoutSeconds = 40;
    private const int ReleaseCommandTimeoutSeconds = 10;

    private readonly string _connectionString;

    public HospitalSettlementReconciliationLockService(AppDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);

        _connectionString = db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("MySQL connection string is missing.");
    }

    public async Task<T> ExecuteAsync<T>(
        int hospitalId,
        long settlementRecordId,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        if (hospitalId <= 0)
            throw new ArgumentOutOfRangeException(nameof(hospitalId));
        if (settlementRecordId <= 0)
            throw new ArgumentOutOfRangeException(nameof(settlementRecordId));
        ArgumentNullException.ThrowIfNull(operation);

        // MySQL advisory locks are scoped to the server instance (max 64 chars).
        // Use the same ID type/meaning in every caller (gateway settlement row ID).
        string resource = MySqlAdvisoryLockHelper.NormalizeLockName(
            $"HospitalSettlementReconciliation:{hospitalId}:{settlementRecordId}");

        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        bool acquired = false;
        Exception? operationError = null;

        try
        {
            acquired = await MySqlAdvisoryLockHelper.TryAcquireAsync(
                connection,
                resource,
                LockWaitSeconds,
                AcquireCommandTimeoutSeconds,
                cancellationToken).ConfigureAwait(false);

            if (!acquired)
            {
                throw new InvalidOperationException(
                    $"Unable to acquire settlement reconciliation lock for hospital {hospitalId}, " +
                    $"settlement record {settlementRecordId}: timed out waiting for another reconciliation.");
            }

            // A session lock is held only while this MySQL connection remains open.
            // If the session is lost, do not silently treat the operation as protected.
            // Callers must keep financial writes transactional and idempotent.
            T result = await operation(cancellationToken).ConfigureAwait(false);

            if (connection.State != ConnectionState.Open)
                throw new InvalidOperationException(
                    "The MySQL lock connection was lost during settlement reconciliation. " +
                    "Review the result before retrying.");

            return result;
        }
        catch (Exception ex)
        {
            operationError = ex;
            throw;
        }
        finally
        {
            if (acquired && connection.State == ConnectionState.Open)
            {
                try
                {
                    var released = await MySqlAdvisoryLockHelper.TryReleaseAsync(
                        connection,
                        resource,
                        ReleaseCommandTimeoutSeconds).ConfigureAwait(false);

                    if (!released)
                        throw new InvalidOperationException(
                            "MySQL reported failure releasing the settlement reconciliation lock.");
                }
                catch (Exception releaseError)
                {
                    // Do not return a potentially still-locked pooled session.
                    await MySqlAdvisoryLockHelper.ClearPoolIfMySqlAsync(connection)
                        .ConfigureAwait(false);

                    // Preserve the original reconciliation failure, if any.
                    if (operationError is null)
                        throw new InvalidOperationException(
                            "Settlement reconciliation completed but lock release failed. " +
                            "Check reconciliation state before retrying.", releaseError);
                }
            }
            else if (acquired)
            {
                // Ensure a dropped session is never reused with stale lock state.
                await MySqlAdvisoryLockHelper.ClearPoolIfMySqlAsync(connection)
                    .ConfigureAwait(false);
            }
        }
    }
}
