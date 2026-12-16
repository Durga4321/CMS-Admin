using System;
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MySqlConnector;

namespace AuthDemo.Services;

/// <summary>
/// Shared helper for MySQL session-scoped advisory locks (GET_LOCK / RELEASE_LOCK).
/// Bounds lock names to MySQL's 64-character limit and clears pooled physical
/// connections if lock release fails or the connection drops while locked.
/// </summary>
internal static class MySqlAdvisoryLockHelper
{
    public const int MaxLockNameLength = 64;

    public static string NormalizeLockName(string resource)
    {
        if (string.IsNullOrWhiteSpace(resource))
            throw new ArgumentException("Lock resource name is required.", nameof(resource));

        if (resource.Length <= MaxLockNameLength)
            return resource;

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(resource)));
        return $"cmsl:{hash[..59]}";
    }

    public static async Task<bool> TryAcquireAsync(
        DbConnection connection,
        string resource,
        int timeoutSeconds = 0,
        int? commandTimeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (timeoutSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));

        var normalized = NormalizeLockName(resource);

        await using var command = connection.CreateCommand();
        command.CommandType = CommandType.Text;
        command.CommandText = "SELECT GET_LOCK(@resource, @timeoutSeconds);";
        if (commandTimeoutSeconds.HasValue)
            command.CommandTimeout = commandTimeoutSeconds.Value;

        AddParameter(command, "@resource", normalized);
        AddParameter(command, "@timeoutSeconds", timeoutSeconds);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (result == null || result == DBNull.Value)
        {
            throw new InvalidOperationException(
                "MySQL failed while attempting to acquire the advisory lock.");
        }

        return Convert.ToInt32(result) == 1;
    }

    public static async Task<bool> TryReleaseAsync(
        DbConnection connection,
        string resource,
        int? commandTimeoutSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var normalized = NormalizeLockName(resource);

        await using var command = connection.CreateCommand();
        command.CommandType = CommandType.Text;
        command.CommandText = "SELECT RELEASE_LOCK(@resource);";
        if (commandTimeoutSeconds.HasValue)
            command.CommandTimeout = commandTimeoutSeconds.Value;

        AddParameter(command, "@resource", normalized);

        var result = await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false);
        return result != null && result != DBNull.Value && Convert.ToInt32(result) == 1;
    }

    public static async Task ClearPoolIfMySqlAsync(DbConnection? connection)
    {
        if (connection is MySqlConnection mysqlConnection)
        {
            await MySqlConnection.ClearPoolAsync(mysqlConnection, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var param = command.CreateParameter();
        param.ParameterName = name;
        param.Value = value;
        command.Parameters.Add(param);
    }
}
