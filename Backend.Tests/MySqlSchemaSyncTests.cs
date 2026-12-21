using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using AuthDemo.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AuthDemo.Tests;

public sealed class MySqlSchemaSyncTests
{
    private sealed class FakeMySqlSchemaConnection : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;

        public List<string> ExecutedSql { get; } = new();
        public List<string> ExistingTables { get; set; } = new()
        {
            "Hospitals", "Users", "Billings", "BillingPaymentTransactions",
            "OtpVerifications", "Medicines", "SubscriptionPlans",
            "SubscriptionPurchases", "ClinicSubscriptions",
            "RazorpayMerchantCredentials", "CashfreeMerchantCredentials",
            "CmsOwnerMerchantSettings", "HospitalMerchantSettings",
            "CmsPaymentWebhookEvents", "CmsSubscriptionRefunds",
            "HospitalPaymentOrders", "HospitalPaymentQrs",
            "HospitalPaymentTransactions", "HospitalPaymentRefunds",
            "HospitalPaymentLinks", "HospitalPaymentWebhookEvents",
            "HospitalPaymentDisputes", "CmsSubscriptionDisputes",
            "HospitalPaymentDisputeActions", "HospitalChargebackAdjustments",
            "HospitalSettlementRecords", "HospitalGatewaySettlements",
            "CmsGatewaySettlements", "PatientAppointmentPayments",
            "CmsSubscriptionPaymentAttempts"
        };
        public List<string> MismatchedTableCollations { get; } = new();
        public List<(string Table, string Column, string ColumnType, string IsNullable, string? ColumnDefault, string DataType)> MismatchedColumns { get; } = new();
        public HashSet<string> RecordedMigrations { get; } = new(StringComparer.OrdinalIgnoreCase);

        [AllowNull]
        public override string ConnectionString { get; set; } = "";
        public override string Database => "cms_prod";
        public override string DataSource => "localhost";
        public override string ServerVersion => "8.0.39";
        public override ConnectionState State => _state;

        public override void Open() => _state = ConnectionState.Open;
        public override void Close() => _state = ConnectionState.Closed;
        public override void ChangeDatabase(string databaseName) { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
        protected override DbCommand CreateDbCommand() => new FakeCommand(this);

        private sealed class FakeCommand : DbCommand
        {
            private readonly FakeMySqlSchemaConnection _conn;
            private readonly FakeParameterCollection _parameters = new();

            public FakeCommand(FakeMySqlSchemaConnection conn) => _conn = conn;

            [AllowNull]
            public override string CommandText { get; set; } = "";
            public override int CommandTimeout { get; set; }
            public override CommandType CommandType { get; set; }
            public override bool DesignTimeVisible { get; set; }
            public override UpdateRowSource UpdatedRowSource { get; set; }
            protected override DbConnection? DbConnection { get => _conn; set { } }
            protected override DbParameterCollection DbParameterCollection => _parameters;
            protected override DbTransaction? DbTransaction { get; set; }

            public override void Prepare() { }
            public override void Cancel() { }
            protected override DbParameter CreateDbParameter() => new FakeParameter();

            public override int ExecuteNonQuery()
            {
                _conn.ExecutedSql.Add(CommandText);
                if (CommandText.Contains("ALTER COLUMN `EvidenceDocumentIdsJson` SET DEFAULT", StringComparison.OrdinalIgnoreCase) ||
                    CommandText.Contains("ALTER COLUMN `PayloadJson` SET DEFAULT", StringComparison.OrdinalIgnoreCase) ||
                    Regex.IsMatch(CommandText, @"\b(longtext|mediumtext|tinytext|text|tinyblob|blob|mediumblob|longblob|geometry|json)\b[^,)]*\bDEFAULT\b", RegexOptions.IgnoreCase))
                {
                    throw new InvalidOperationException($"MySQL Error 1101 simulation: LOB/TEXT/JSON column cannot have default in SQL: {CommandText}");
                }
                return 0;
            }

            public override object? ExecuteScalar()
            {
                _conn.ExecutedSql.Add(CommandText);
                if (CommandText.Contains("UX_BillingPaymentTransactions_RazorpayReference", StringComparison.OrdinalIgnoreCase))
                    return 1L;
                if (CommandText.Contains("COUNT(*) FROM `__EFMigrationsHistory`", StringComparison.OrdinalIgnoreCase))
                {
                    var idVal = _parameters.OfType<DbParameter>()
                        .FirstOrDefault(p => string.Equals(p.ParameterName, "@id", StringComparison.Ordinal))?.Value?.ToString();
                    if (idVal != null && _conn.RecordedMigrations.Contains(idVal))
                        return 1;
                    return 0;
                }
                return null;
            }

            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
            {
                _conn.ExecutedSql.Add(CommandText);
                var table = new DataTable();

                if (CommandText.Contains("TABLE_COLLATION", StringComparison.OrdinalIgnoreCase))
                {
                    table.Columns.Add("TABLE_NAME", typeof(string));
                    foreach (var tableName in _conn.MismatchedTableCollations)
                    {
                        table.Rows.Add(tableName);
                    }
                    return table.CreateDataReader();
                }

                if (CommandText.Contains("COLLATION_NAME", StringComparison.OrdinalIgnoreCase))
                {
                    table.Columns.Add("TABLE_NAME", typeof(string));
                    table.Columns.Add("COLUMN_NAME", typeof(string));
                    table.Columns.Add("COLUMN_TYPE", typeof(string));
                    table.Columns.Add("IS_NULLABLE", typeof(string));
                    table.Columns.Add("COLUMN_DEFAULT", typeof(string));
                    table.Columns.Add("DATA_TYPE", typeof(string));
                    foreach (var col in _conn.MismatchedColumns)
                    {
                        table.Rows.Add(col.Table, col.Column, col.ColumnType, col.IsNullable, (object?)col.ColumnDefault ?? DBNull.Value, col.DataType);
                    }
                    return table.CreateDataReader();
                }

                if (CommandText.Contains("FROM INFORMATION_SCHEMA.TABLES", StringComparison.OrdinalIgnoreCase))
                {
                    table.Columns.Add("TABLE_NAME", typeof(string));
                    foreach (var name in _conn.ExistingTables)
                    {
                        table.Rows.Add(name);
                    }
                    return table.CreateDataReader();
                }

                if (CommandText.Contains("COLUMN_DEFAULT IS NULL", StringComparison.OrdinalIgnoreCase))
                {
                    table.Columns.Add("TABLE_NAME", typeof(string));
                    table.Columns.Add("COLUMN_NAME", typeof(string));
                    // Verify DATA_TYPE exclusion prevents LOB columns; even if not filtered by a real MySQL DB,
                    // CmsSubscriptionDisputes / HospitalPaymentDisputes must not attempt SET DEFAULT on EvidenceDocumentIdsJson.
                    if (!CommandText.Contains("'longtext'", StringComparison.OrdinalIgnoreCase))
                    {
                        table.Rows.Add("HospitalPaymentDisputes", "EvidenceDocumentIdsJson");
                        table.Rows.Add("CmsSubscriptionDisputes", "EvidenceDocumentIdsJson");
                    }
                    table.Rows.Add("Users", "EmailVerified");
                    table.Rows.Add("CashfreeMerchantCredentials", "IsActive");
                    return table.CreateDataReader();
                }

                if (CommandText.Contains("IS_NULLABLE = 'NO'", StringComparison.OrdinalIgnoreCase))
                {
                    table.Columns.Add("TABLE_NAME", typeof(string));
                    table.Columns.Add("COLUMN_NAME", typeof(string));
                    return table.CreateDataReader();
                }

                if (CommandText.Contains("FROM INFORMATION_SCHEMA.COLUMNS", StringComparison.OrdinalIgnoreCase))
                {
                    table.Columns.Add("TABLE_NAME", typeof(string));
                    table.Columns.Add("COLUMN_NAME", typeof(string));
                    return table.CreateDataReader();
                }

                if (CommandText.Contains("FROM INFORMATION_SCHEMA.STATISTICS", StringComparison.OrdinalIgnoreCase))
                {
                    table.Columns.Add("TABLE_NAME", typeof(string));
                    table.Columns.Add("INDEX_NAME", typeof(string));
                    table.Rows.Add("BillingPaymentTransactions", "UX_BillingPaymentTransactions_RazorpayReference");
                    return table.CreateDataReader();
                }

                return table.CreateDataReader();
            }
        }

        private sealed class FakeParameter : DbParameter
        {
            public override DbType DbType { get; set; }
            public override ParameterDirection Direction { get; set; }
            public override bool IsNullable { get; set; }
            [AllowNull]
            public override string ParameterName { get; set; } = "";
            [AllowNull]
            public override string SourceColumn { get; set; } = "";
            public override object? Value { get; set; }
            public override bool SourceColumnNullMapping { get; set; }
            public override int Size { get; set; }
            public override void ResetDbType() { }
        }

        private sealed class FakeParameterCollection : DbParameterCollection
        {
            private readonly List<object> _items = new();
            public override int Count => _items.Count;
            public override object SyncRoot => ((ICollection)_items).SyncRoot;
            public override int Add(object value) { _items.Add(value); return _items.Count - 1; }
            public override void AddRange(Array values) { foreach (var v in values) _items.Add(v); }
            public override void Clear() => _items.Clear();
            public override bool Contains(object value) => _items.Contains(value);
            public override bool Contains(string value) => false;
            public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);
            public override IEnumerator GetEnumerator() => _items.GetEnumerator();
            protected override DbParameter GetParameter(int index) => (DbParameter)_items[index];
            protected override DbParameter GetParameter(string parameterName) => throw new IndexOutOfRangeException();
            public override int IndexOf(object value) => _items.IndexOf(value);
            public override int IndexOf(string parameterName) => -1;
            public override void Insert(int index, object value) => _items.Insert(index, value);
            public override void Remove(object value) => _items.Remove(value);
            public override void RemoveAt(int index) => _items.RemoveAt(index);
            public override void RemoveAt(string parameterName) { }
            protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
            protected override void SetParameter(string parameterName, DbParameter value) { }
        }
    }

    [Fact]
    public async System.Threading.Tasks.Task EnsureCashfreeSchemaAsync_SkipsLongTextDefaults_AndDropsUnfilteredReferenceUniqueIndex()
    {
        using var conn = new FakeMySqlSchemaConnection();
        await MySqlSchemaSync.EnsureCashfreeSchemaAsync(conn, NullLogger.Instance);

        Assert.Contains(conn.ExecutedSql, sql => sql.Contains("DATA_TYPE NOT IN", StringComparison.OrdinalIgnoreCase) && sql.Contains("'longtext'", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(conn.ExecutedSql, sql => sql.Contains("EvidenceDocumentIdsJson` SET DEFAULT", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(conn.ExecutedSql, sql => sql.Contains("ALTER TABLE `Users` ALTER COLUMN `EmailVerified` SET DEFAULT 1", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(conn.ExecutedSql, sql => sql.Contains("DROP INDEX `UX_BillingPaymentTransactions_RazorpayReference`", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(conn.ExecutedSql, sql => sql.Contains("CREATE INDEX `IX_BillingPaymentTransactions_ReferenceNumber`", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async System.Threading.Tasks.Task EnsureCashfreeSchemaAsync_DoesNotRunDatabaseWideCollationAlteration_AndTracksMigrationsOnce()
    {
        using var conn = new FakeMySqlSchemaConnection();
        conn.ExistingTables.Remove("CmsSubscriptionPaymentAttempts");

        await MySqlSchemaSync.EnsureCashfreeSchemaAsync(conn, NullLogger.Instance);

        // Must NOT scan/alter unrelated database tables dynamically inside EnsureCashfreeSchemaAsync.
        Assert.DoesNotContain(conn.ExecutedSql, sql => sql.Contains("TABLE_COLLATION", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(conn.ExecutedSql, sql => sql.Contains("COLLATION_NAME", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(conn.ExecutedSql, sql => sql.Contains("MODIFY COLUMN", StringComparison.OrdinalIgnoreCase));

        // Backfills existing Cashfree SubscriptionPurchases cleanly via INSERT IGNORE.
        Assert.Contains(conn.ExecutedSql, sql =>
            sql.Contains("INSERT IGNORE INTO `CmsSubscriptionPaymentAttempts`", StringComparison.Ordinal));

        // Records both AddCashfreePaymentEntities and AddCmsSubscriptionPaymentAttempts so EF MigrateAsync
        // does not recreate CmsSubscriptionPaymentAttempts, while leaving FixVerifiedPaymentColumnCollations pending for EF.
        Assert.Equal(2, conn.ExecutedSql.Count(sql => sql.StartsWith("INSERT INTO `__EFMigrationsHistory`", StringComparison.Ordinal)));
    }

    [Fact]
    public async System.Threading.Tasks.Task EnsureCashfreeSchemaAsync_CreatesNewPaymentTablesAndColumnsWithUtf8mb4UnicodeCi_AndValidConstraintLengths()
    {
        using var conn = new FakeMySqlSchemaConnection();
        conn.ExistingTables.Remove("HospitalPaymentLinks");
        conn.ExistingTables.Remove("HospitalPaymentTransactions");
        conn.ExistingTables.Remove("CmsSubscriptionPaymentAttempts");

        await MySqlSchemaSync.EnsureCashfreeSchemaAsync(conn, NullLogger.Instance);

        var linksCreate = Assert.Single(conn.ExecutedSql, sql => sql.StartsWith("CREATE TABLE IF NOT EXISTS `HospitalPaymentLinks`", StringComparison.Ordinal));
        Assert.Contains("COLLATE=utf8mb4_unicode_ci", linksCreate, StringComparison.Ordinal);

        var txCreate = Assert.Single(conn.ExecutedSql, sql => sql.StartsWith("CREATE TABLE IF NOT EXISTS `HospitalPaymentTransactions`", StringComparison.Ordinal));
        Assert.Contains("`GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL", txCreate, StringComparison.Ordinal);

        var attemptsCreate = Assert.Single(conn.ExecutedSql, sql => sql.StartsWith("CREATE TABLE IF NOT EXISTS `CmsSubscriptionPaymentAttempts`", StringComparison.Ordinal));
        Assert.Contains("COLLATE=utf8mb4_unicode_ci", attemptsCreate, StringComparison.Ordinal);
        Assert.Contains("`PaymentIdempotencyKey` char(36) COLLATE ascii_general_ci NOT NULL", attemptsCreate, StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT `FK_CmsSubPaymentAttempts_SubscriptionPurchases`", attemptsCreate, StringComparison.Ordinal);
        Assert.DoesNotContain("FK_CmsSubscriptionPaymentAttempts_SubscriptionPurchases_SubscriptionPurchaseId", attemptsCreate, StringComparison.Ordinal);

        // Verify all constraints and index names inside new DDL stay within MySQL's 64-character identifier limit.
        foreach (Match m in Regex.Matches(attemptsCreate, @"(?:CONSTRAINT|INDEX)\s+`([^`]+)`"))
        {
            Assert.True(m.Groups[1].Value.Length <= 64, $"Identifier exceeds 64 chars: {m.Groups[1].Value}");
        }

        Assert.Contains(conn.ExecutedSql, sql => sql.Contains("CREATE UNIQUE INDEX `UX_CmsSubscriptionPaymentAttempts_GatewayOrderId`", StringComparison.Ordinal));
        Assert.Contains(conn.ExecutedSql, sql => sql.Contains("CREATE UNIQUE INDEX `UX_CmsSubscriptionPaymentAttempts_GatewayPaymentId`", StringComparison.Ordinal));
        Assert.Contains(conn.ExecutedSql, sql => sql.Contains("CREATE INDEX `IX_CmsSubscriptionPaymentAttempts_PurchaseAttempt`", StringComparison.Ordinal));

        var linksAlters = conn.ExecutedSql
            .Where(sql => sql.StartsWith("ALTER TABLE `HospitalPaymentLinks` ADD COLUMN", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(linksAlters);
        var combinedLinksAlter = string.Join("\n", linksAlters);
        Assert.Contains("`GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL", combinedLinksAlter, StringComparison.Ordinal);
        Assert.Contains("`GatewayOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL", combinedLinksAlter, StringComparison.Ordinal);
        Assert.Contains("`GatewayIdempotencyKey` char(36) COLLATE ascii_general_ci NULL", combinedLinksAlter, StringComparison.Ordinal);
    }
}
