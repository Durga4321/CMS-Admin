using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuthDemo.Migrations
{
    /// <inheritdoc />
    public partial class FixVerifiedPaymentColumnCollations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            if (!ActiveProvider.Contains("MySql", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS `__cms_fix_verified_payment_collations`;");

            migrationBuilder.Sql(@"
CREATE PROCEDURE `__cms_fix_verified_payment_collations`()
BEGIN
    DECLARE v_done INT DEFAULT 0;
    DECLARE v_table VARCHAR(128);
    DECLARE v_col VARCHAR(128);
    DECLARE v_col_type VARCHAR(512);
    DECLARE v_nullable VARCHAR(10);
    DECLARE v_default TEXT;
    DECLARE v_data_type VARCHAR(64);
    DECLARE v_null_sql VARCHAR(16);
    DECLARE v_default_sql TEXT;

    -- Explicitly restricted to verified payment-related tables only (no unrelated CMS modules).
    DECLARE cur_tables CURSOR FOR
        SELECT TABLE_NAME
        FROM INFORMATION_SCHEMA.TABLES
        WHERE TABLE_SCHEMA = DATABASE()
          AND TABLE_TYPE = 'BASE TABLE'
          AND TABLE_COLLATION LIKE 'utf8mb4%'
          AND TABLE_COLLATION <> 'utf8mb4_unicode_ci'
          AND TABLE_NAME IN (
              'BillingPaymentTransactions',
              'CashfreeMerchantCredentials',
              'CmsGatewaySettlements',
              'CmsOwnerMerchantSettings',
              'CmsPaymentWebhookEvents',
              'CmsSubscriptionDisputes',
              'CmsSubscriptionPaymentAttempts',
              'CmsSubscriptionRefunds',
              'CmsSubscriptionSettlementRecords',
              'HospitalChargebackAdjustments',
              'HospitalGatewaySettlements',
              'HospitalMerchantSettings',
              'HospitalPaymentDisputeActions',
              'HospitalPaymentDisputes',
              'HospitalPaymentLinks',
              'HospitalPaymentOrders',
              'HospitalPaymentQrs',
              'HospitalPaymentRecoveryAttempts',
              'HospitalPaymentRefunds',
              'HospitalPaymentTransactions',
              'HospitalPaymentWebhookEvents',
              'HospitalSettlementRecords',
              'PatientAppointmentPayments'
          )
        ORDER BY TABLE_NAME;

    -- Align only verified payment-table string columns and gateway join/status columns on SubscriptionPurchases.
    DECLARE cur_cols CURSOR FOR
        SELECT c.TABLE_NAME, c.COLUMN_NAME, c.COLUMN_TYPE, c.IS_NULLABLE, c.COLUMN_DEFAULT, c.DATA_TYPE
        FROM INFORMATION_SCHEMA.COLUMNS c
        INNER JOIN INFORMATION_SCHEMA.TABLES t
            ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME
        WHERE c.TABLE_SCHEMA = DATABASE()
          AND t.TABLE_TYPE = 'BASE TABLE'
          AND c.DATA_TYPE IN ('varchar', 'char', 'tinytext', 'text', 'mediumtext', 'longtext')
          AND c.CHARACTER_SET_NAME = 'utf8mb4'
          AND c.COLLATION_NAME <> 'utf8mb4_unicode_ci'
          AND (c.EXTRA IS NULL OR (c.EXTRA NOT LIKE '%GENERATED%' AND c.EXTRA NOT LIKE '%DEFAULT_GENERATED%'))
          AND (
              c.TABLE_NAME IN (
                  'BillingPaymentTransactions',
                  'CashfreeMerchantCredentials',
                  'CmsGatewaySettlements',
                  'CmsOwnerMerchantSettings',
                  'CmsPaymentWebhookEvents',
                  'CmsSubscriptionDisputes',
                  'CmsSubscriptionPaymentAttempts',
                  'CmsSubscriptionRefunds',
                  'CmsSubscriptionSettlementRecords',
                  'HospitalChargebackAdjustments',
                  'HospitalGatewaySettlements',
                  'HospitalMerchantSettings',
                  'HospitalPaymentDisputeActions',
                  'HospitalPaymentDisputes',
                  'HospitalPaymentLinks',
                  'HospitalPaymentOrders',
                  'HospitalPaymentQrs',
                  'HospitalPaymentRecoveryAttempts',
                  'HospitalPaymentRefunds',
                  'HospitalPaymentTransactions',
                  'HospitalPaymentWebhookEvents',
                  'HospitalSettlementRecords',
                  'PatientAppointmentPayments'
              )
              OR (
                  c.TABLE_NAME = 'SubscriptionPurchases'
                  AND c.COLUMN_NAME IN (
                      'GatewayMode',
                      'GatewayOrderId',
                      'GatewayPaymentId',
                      'CfOrderId',
                      'PaymentSessionId',
                      'PaymentMethod',
                      'PaymentStatus',
                      'AdminCreationStatus',
                      'TransactionReference',
                      'PurchaseType',
                      'UpgradeMode',
                      'PaymentFailureReason'
                  )
              )
          )
        ORDER BY c.TABLE_NAME, c.ORDINAL_POSITION;

    DECLARE CONTINUE HANDLER FOR NOT FOUND SET v_done = 1;

    SET v_done = 0;
    OPEN cur_tables;
    read_tables: LOOP
        FETCH cur_tables INTO v_table;
        IF v_done = 1 THEN
            LEAVE read_tables;
        END IF;
        SET @ddl = CONCAT('ALTER TABLE `', REPLACE(v_table, '`', '``'), '` DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci');
        PREPARE stmt FROM @ddl;
        EXECUTE stmt;
        DEALLOCATE PREPARE stmt;
    END LOOP;
    CLOSE cur_tables;

    SET v_done = 0;
    OPEN cur_cols;
    read_cols: LOOP
        FETCH cur_cols INTO v_table, v_col, v_col_type, v_nullable, v_default, v_data_type;
        IF v_done = 1 THEN
            LEAVE read_cols;
        END IF;
        SET v_null_sql = IF(UPPER(v_nullable) = 'YES', 'NULL', 'NOT NULL');
        IF v_data_type NOT IN ('tinytext', 'text', 'mediumtext', 'longtext') AND v_default IS NOT NULL THEN
            SET v_default_sql = CONCAT(' DEFAULT ''', REPLACE(REPLACE(v_default, '\\', '\\\\'), '''', ''''''), '''');
        ELSE
            SET v_default_sql = '';
        END IF;
        SET @ddl = CONCAT(
            'ALTER TABLE `', REPLACE(v_table, '`', '``'),
            '` MODIFY COLUMN `', REPLACE(v_col, '`', '``'), '` ',
            v_col_type, ' CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci ',
            v_null_sql, v_default_sql
        );
        PREPARE stmt FROM @ddl;
        EXECUTE stmt;
        DEALLOCATE PREPARE stmt;
    END LOOP;
    CLOSE cur_cols;
END;");

            migrationBuilder.Sql("CALL `__cms_fix_verified_payment_collations`();");
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS `__cms_fix_verified_payment_collations`;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Collation alignment to utf8mb4_unicode_ci is non-destructive and intentionally retained.
        }
    }
}
