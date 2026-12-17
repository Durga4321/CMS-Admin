-- Idempotent MySQL upgrade script for EF migration 20261216091908_AddCashfreePaymentEntities
-- Safe to run repeatedly on databases converted via CMSDB_MySQL_Converted.sql.

DROP PROCEDURE IF EXISTS `__cms_add_col_if_missing`;
DROP PROCEDURE IF EXISTS `__cms_add_idx_if_missing`;
DELIMITER $$
CREATE PROCEDURE `__cms_add_col_if_missing`(IN p_table VARCHAR(128), IN p_col VARCHAR(128), IN p_def TEXT)
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM `INFORMATION_SCHEMA`.`COLUMNS`
        WHERE `TABLE_SCHEMA` = DATABASE() AND `TABLE_NAME` = p_table AND `COLUMN_NAME` = p_col
    ) THEN
        SET @ddl = CONCAT('ALTER TABLE `', p_table, '` ADD COLUMN `', p_col, '` ', p_def);
        PREPARE stmt FROM @ddl;
        EXECUTE stmt;
        DEALLOCATE PREPARE stmt;
    END IF;
END$$
CREATE PROCEDURE `__cms_add_idx_if_missing`(IN p_table VARCHAR(128), IN p_idx VARCHAR(128), IN p_sql TEXT)
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM `INFORMATION_SCHEMA`.`STATISTICS`
        WHERE `TABLE_SCHEMA` = DATABASE() AND `TABLE_NAME` = p_table AND `INDEX_NAME` = p_idx
    ) THEN
        SET @ddl = p_sql;
        PREPARE stmt FROM @ddl;
        EXECUTE stmt;
        DEALLOCATE PREPARE stmt;
    END IF;
END$$
DELIMITER ;

CREATE TABLE IF NOT EXISTS `__EFMigrationsHistory` (
    `MigrationId` varchar(150) CHARACTER SET utf8mb4 NOT NULL,
    `ProductVersion` varchar(32) CHARACTER SET utf8mb4 NOT NULL,
    CONSTRAINT `PK___EFMigrationsHistory` PRIMARY KEY (`MigrationId`)
) CHARACTER SET=utf8mb4;

CREATE TABLE IF NOT EXISTS `CashfreeMerchantCredentials` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Provider` varchar(30) CHARACTER SET utf8mb4 NOT NULL,
    `MerchantType` varchar(20) CHARACTER SET utf8mb4 NOT NULL,
    `HospitalId` int NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 NOT NULL,
    `EncryptedAppId` longtext CHARACTER SET utf8mb4 NOT NULL,
    `EncryptedSecretKey` longtext CHARACTER SET utf8mb4 NOT NULL,
    `Version` int NOT NULL DEFAULT 1,
    `IsActive` tinyint(1) NOT NULL DEFAULT FALSE,
    `IsVerified` tinyint(1) NOT NULL DEFAULT FALSE,
    `LastVerifiedAt` datetime(6) NULL,
    `VerificationMessage` varchar(500) CHARACTER SET utf8mb4 NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `UpdatedAt` datetime(6) NOT NULL,
    `ActivatedAt` datetime(6) NULL,
    `RetiredAt` datetime(6) NULL,
    CONSTRAINT `PK_CashfreeMerchantCredentials` PRIMARY KEY (`Id`),
    CONSTRAINT `CK_CashfreeMerchantCredentials_Hospital` CHECK ((MerchantType = 'CMS' AND HospitalId IS NULL) OR (MerchantType = 'Hospital' AND HospitalId IS NOT NULL)),
    CONSTRAINT `CK_CashfreeMerchantCredentials_MerchantType` CHECK (MerchantType IN ('CMS', 'Hospital')),
    CONSTRAINT `CK_CashfreeMerchantCredentials_Mode` CHECK (Mode IN ('Test', 'Live')),
    CONSTRAINT `CK_CashfreeMerchantCredentials_Provider` CHECK (Provider = 'Cashfree'),
    CONSTRAINT `CK_CashfreeMerchantCredentials_Version` CHECK (Version >= 1),
    CONSTRAINT `FK_CashfreeMerchantCredentials_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) CHARACTER SET=utf8mb4;

CREATE TABLE IF NOT EXISTS `HospitalChargebackAdjustments` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalGatewaySettlementId` bigint NOT NULL,
    `HospitalId` int NOT NULL,
    `BranchId` int NULL,
    `BillingId` int NULL,
    `CashfreeCredentialId` int NOT NULL,
    `HospitalPaymentDisputeId` bigint NULL,
    `HospitalPaymentTransactionId` bigint NULL,
    `Provider` varchar(30) CHARACTER SET utf8mb4 NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 NOT NULL,
    `GatewaySettlementId` varchar(150) CHARACTER SET utf8mb4 NOT NULL,
    `GatewayEventId` varchar(150) CHARACTER SET utf8mb4 NOT NULL,
    `GatewayEventType` varchar(100) CHARACTER SET utf8mb4 NOT NULL,
    `GatewayDisputeId` varchar(150) CHARACTER SET utf8mb4 NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 NULL,
    `GatewayOrderId` varchar(150) CHARACTER SET utf8mb4 NULL,
    `OriginalAdjustmentId` bigint NULL,
    `AdjustmentType` varchar(40) CHARACTER SET utf8mb4 NULL,
    `Currency` varchar(10) CHARACTER SET utf8mb4 NOT NULL,
    `GrossAmount` decimal(18,2) NOT NULL,
    `DebitAmount` decimal(18,2) NOT NULL,
    `CreditAmount` decimal(18,2) NOT NULL,
    `FeeAmount` decimal(18,2) NOT NULL,
    `TaxAmount` decimal(18,2) NOT NULL,
    `PostedAmount` decimal(18,2) NULL,
    `Status` varchar(40) CHARACTER SET utf8mb4 NOT NULL,
    `EvidenceHash` varchar(64) CHARACTER SET utf8mb4 NOT NULL,
    `GatewayApiVersion` varchar(30) CHARACTER SET utf8mb4 NULL,
    `GatewayEventAtUtc` datetime(6) NULL,
    `EvidenceFetchedAtUtc` datetime(6) NOT NULL,
    `GatewayEvidenceVerified` tinyint(1) NOT NULL,
    `OriginalPaymentVerified` tinyint(1) NOT NULL,
    `VerifiedAtUtc` datetime(6) NULL,
    `FinancialImpactApplied` tinyint(1) NOT NULL,
    `PostedAtUtc` datetime(6) NULL,
    `PostingIdempotencyKey` char(36) COLLATE ascii_general_ci NULL,
    `RequiresManualReview` tinyint(1) NOT NULL,
    `FailureCode` varchar(100) CHARACTER SET utf8mb4 NULL,
    `ReviewNotes` varchar(1000) CHARACTER SET utf8mb4 NULL,
    `CreatedAtUtc` datetime(6) NOT NULL,
    `UpdatedAtUtc` datetime(6) NOT NULL,
    `RowVersion` timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    CONSTRAINT `PK_HospitalChargebackAdjustments` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalChargebackAdjustments_CashfreeMerchantCredentials_Ca~` FOREIGN KEY (`CashfreeCredentialId`) REFERENCES `CashfreeMerchantCredentials` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalChargebackAdjustments_HospitalGatewaySettlements_Hos~` FOREIGN KEY (`HospitalGatewaySettlementId`) REFERENCES `HospitalGatewaySettlements` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalChargebackAdjustments_HospitalPaymentDisputes_Hospit~` FOREIGN KEY (`HospitalPaymentDisputeId`) REFERENCES `HospitalPaymentDisputes` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalChargebackAdjustments_HospitalPaymentTransactions_Ho~` FOREIGN KEY (`HospitalPaymentTransactionId`) REFERENCES `HospitalPaymentTransactions` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalChargebackAdjustments_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) CHARACTER SET=utf8mb4;

CREATE TABLE IF NOT EXISTS `HospitalPaymentDisputeActions` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalPaymentDisputeId` bigint NOT NULL,
    `HospitalId` int NOT NULL,
    `BranchId` int NULL,
    `CashfreeCredentialId` int NOT NULL,
    `Provider` varchar(30) CHARACTER SET utf8mb4 NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 NOT NULL,
    `GatewayDisputeId` varchar(150) CHARACTER SET utf8mb4 NOT NULL,
    `ActionType` varchar(40) CHARACTER SET utf8mb4 NOT NULL,
    `Status` varchar(40) CHARACTER SET utf8mb4 NOT NULL,
    `RequestedByUserId` int NOT NULL,
    `RequestedAtUtc` datetime(6) NOT NULL,
    `IdempotencyKey` varchar(100) CHARACTER SET utf8mb4 NOT NULL,
    `GatewayIdempotencyKey` char(36) COLLATE ascii_general_ci NOT NULL,
    `RequestFingerprint` varchar(64) CHARACTER SET utf8mb4 NOT NULL,
    `AttemptCount` int NOT NULL,
    `LastAttemptAtUtc` datetime(6) NULL,
    `SubmittedAtUtc` datetime(6) NULL,
    `CompletedAtUtc` datetime(6) NULL,
    `VerifiedAtUtc` datetime(6) NULL,
    `GatewayActionPerformed` tinyint(1) NOT NULL,
    `GatewayActionVerified` tinyint(1) NOT NULL,
    `GatewayActionReference` varchar(150) CHARACTER SET utf8mb4 NULL,
    `GatewayStatusBefore` varchar(100) CHARACTER SET utf8mb4 NULL,
    `GatewayStatusAfter` varchar(100) CHARACTER SET utf8mb4 NULL,
    `EvidenceType` varchar(100) CHARACTER SET utf8mb4 NULL,
    `GatewayEvidenceReference` varchar(150) CHARACTER SET utf8mb4 NULL,
    `EvidenceContentSha256` varchar(64) CHARACTER SET utf8mb4 NULL,
    `RequiresManualReview` tinyint(1) NOT NULL,
    `NextReconciliationAtUtc` datetime(6) NULL,
    `FailureCode` varchar(100) CHARACTER SET utf8mb4 NULL,
    `FailureReason` varchar(1000) CHARACTER SET utf8mb4 NULL,
    `ReconciliationNotes` varchar(1000) CHARACTER SET utf8mb4 NULL,
    `CreatedAtUtc` datetime(6) NOT NULL,
    `UpdatedAtUtc` datetime(6) NOT NULL,
    `RowVersion` timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    CONSTRAINT `PK_HospitalPaymentDisputeActions` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalPaymentDisputeActions_CashfreeMerchantCredentials_Ca~` FOREIGN KEY (`CashfreeCredentialId`) REFERENCES `CashfreeMerchantCredentials` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentDisputeActions_HospitalPaymentDisputes_Hospit~` FOREIGN KEY (`HospitalPaymentDisputeId`) REFERENCES `HospitalPaymentDisputes` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentDisputeActions_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) CHARACTER SET=utf8mb4;

CALL `__cms_add_col_if_missing`('SubscriptionPurchases', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('SubscriptionPurchases', 'CfOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('SubscriptionPurchases', 'PaymentIdempotencyKey', 'char(36) COLLATE ascii_general_ci NULL');
CALL `__cms_add_col_if_missing`('SubscriptionPurchases', 'PaymentSessionId', 'varchar(2048) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'AllocationCompleted', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'AllocationCompletedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'BillingId', 'int NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'BranchId', 'int NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'CfOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'GatewayIdempotencyKey', 'char(36) COLLATE ascii_general_ci NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'GatewayOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'GatewayPaymentId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'GatewayPaymentVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'GatewayPaymentVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'GatewayStatus', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'HospitalLocalOrderId', 'varchar(80) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'HospitalPaymentTransactionId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'LastErrorCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'LastErrorMessage', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'LastVerificationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'MerchantIdentityVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'MerchantIdentityVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'NextVerificationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'Provider', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'ProviderMerchantAccountId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'RequestFingerprint', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'RequiresManualReview', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'RetryDisabled', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'ReviewNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'RowVersion', 'timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6)');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'UpdatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'VerificationAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('PatientAppointmentPayments', 'VerifiedPaymentAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'Amount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ApiVersion', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'BillingId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'BranchId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'CfLinkId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'CfOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'CfRefundId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'Currency', 'varchar(10) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'DeduplicationKey', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'DuplicateDeliveryCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'EventCategory', 'varchar(50) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'FinancialImpactApplied', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'FinancialImpactAppliedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayChargebackId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayDisputeId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayEventAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayLinkId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayPaymentId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayQrId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayRefundId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewaySettlementId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayStatus', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'GatewayVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'HospitalPaymentDisputeId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'HospitalPaymentLinkId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'HospitalPaymentOrderId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'HospitalPaymentQrId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'HospitalPaymentRefundId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'HospitalPaymentTransactionId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'HospitalSettlementRecordId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'LastDuplicateReceivedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'LastErrorAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'LastErrorCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'LastProcessingAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'LastReceivedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'LastReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'LastRetryAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'NextRetryAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'PayloadHash', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'PayloadSanitized', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ProcessingAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ProcessingLeaseExpiresAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ProcessingStartedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ProcessingToken', 'char(36) COLLATE ascii_general_ci NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'Provider', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ReconciledAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ReconciliationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'RequiresManualReview', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'RetryCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'RetryDisabled', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ReviewNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ReviewedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'ReviewedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'SignatureVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'SignatureVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'UpdatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentWebhookEvents', 'WebhookTimestamp', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'CfRefundId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'Currency', 'varchar(10) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'FailureCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'FailureReason', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'GatewayIdempotencyKey', 'char(36) COLLATE ascii_general_ci NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'GatewayOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'GatewayPaymentId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'GatewayRequestedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'GatewayStatus', 'varchar(50) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'IdempotencyKey', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'LastGatewayCheckAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'LastRefundReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'Mode', 'varchar(10) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'Provider', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'RefundReconciliationAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'RefundReconciliationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'RefundRequiresManualReview', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'RequestedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentRefunds', 'UpdatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentOrders', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentOrders', 'CfOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentOrders', 'PaymentSessionId', 'varchar(2048) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'Amount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'BranchId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'CfLinkId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'Currency', 'varchar(10) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'FailureCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'FailureReason', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayCancelledAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayCreatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayExpiresAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayIdempotencyKey', 'char(36) COLLATE ascii_general_ci NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayLinkId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayPaymentId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayPaymentLinkUrl', 'varchar(2048) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayRequestedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'GatewayStatus', 'varchar(50) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'HospitalPaymentOrderId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'HospitalPaymentTransactionId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'IdempotencyKey', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'LastGatewayCheckAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'LastReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'Mode', 'varchar(10) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'PaidAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'PaidAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'PatientId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'Provider', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'Purpose', 'varchar(300) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'ReconciledAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'ReconciliationAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'ReconciliationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'RequiresManualReview', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'RevocationReason', 'varchar(300) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'RevokedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'Status', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentLinks', 'UpdatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'AcceptanceReason', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'AcceptedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'AcceptedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'BillingId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'BranchId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ChargebackAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ContestReason', 'varchar(2000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ContestedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ContestedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'DisputeFeeAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'DisputeStage', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'DisputeTaxAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'DisputeType', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'EvidenceNotes', 'varchar(2000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'EvidenceSubmissionStatus', 'varchar(40) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'EvidenceSubmissionVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'EvidenceSubmissionVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'EvidenceSubmittedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'EvidenceSubmittedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'FailureCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'FailureReason', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'FinancialImpactAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'FinancialImpactApplied', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'FinancialImpactAppliedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'FinancialReversalApplied', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'FinancialReversalAppliedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayAcceptanceVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayAcceptanceVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayChargebackId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayClosedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayContestVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayContestVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayCreatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayDisputeVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayDisputeVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayEvidenceReference', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayReversalSettlementId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewaySettlementId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayStatus', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayUpdatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayVerificationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'GatewayVerificationStatus', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'HospitalPaymentOrderId', 'bigint NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastActionCompletedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastActionIdempotencyKey', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastActionRequestFingerprint', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastActionRequestedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastActionRequestedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastActionStatus', 'varchar(40) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastActionVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastGatewayActionIdempotencyKey', 'char(36) COLLATE ascii_general_ci NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastGatewayCheckAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastGatewayEventAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastGatewayStatusChangedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastRequestedAction', 'varchar(40) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastWebhookEventId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastWebhookEventType', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'LastWebhookReceivedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'Mode', 'varchar(20) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'NextReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'Provider', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ReasonCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ReasonDescription', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ReconciledAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ReconciliationAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ReconciliationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'RequiresManualReview', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'Resolution', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ResolutionNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ResolvedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'ReversedAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'RowVersion', 'timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6)');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'SettlementReconciledAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'SettlementReconciliationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalPaymentDisputes', 'SettlementReconciliationStatus', 'varchar(40) CHARACTER SET utf8mb4 NOT NULL DEFAULT ''''');
CALL `__cms_add_col_if_missing`('HospitalMerchantSettings', 'ActivatedAt', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalMerchantSettings', 'CreatedAt', 'datetime(6) NOT NULL DEFAULT ''0001-01-01 00:00:00''');
CALL `__cms_add_col_if_missing`('HospitalMerchantSettings', 'CredentialVerificationMessage', 'varchar(500) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalMerchantSettings', 'DeactivatedAt', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalMerchantSettings', 'IsCredentialVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalMerchantSettings', 'LastCredentialVerifiedAt', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'CfSettlementId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'Currency', 'varchar(10) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'DeduplicationKey', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'ExpectedSettlementAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayApiVersion', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayCreatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayEvidenceComplete', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayEvidenceHash', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayEvidenceNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayEvidencePageCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayFailedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayProcessedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayReportId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayReversedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewaySettlementReference', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayStatus', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayUpdatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GatewayVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'GrossAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'LastErrorAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'LastErrorCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'LastErrorMessage', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'LastGatewayCheckAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'LastSuccessfulSyncAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'LastSyncAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'MatchedAdjustmentAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'MatchedAdjustmentCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'MatchedChargebackAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'MatchedChargebackCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'MatchedReversalAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'MatchedReversalCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'MerchantIdentityVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'MerchantIdentityVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'NetAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'NextReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'NextSyncAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'PayoutVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'PayoutVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'Provider', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'ProviderMerchantAccountId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'RetryDisabled', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'ReviewNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'ReviewedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'ReviewedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'SyncAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'TotalAdjustmentAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'TotalChargebackAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'TotalCreditAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'TotalDebitAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'TotalRefundAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'TotalReversalAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('HospitalGatewaySettlements', 'UnsupportedTransactionCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'AcceptedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ActionAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ChargebackAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ChargebackDebitVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ChargebackDebitVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ChargebackReversalVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ChargebackReversalVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ContestedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'DisputeFeeAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'DisputeTaxAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'EvidenceSubmissionStatus', 'varchar(40) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'EvidenceSubmissionVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'EvidenceSubmissionVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'EvidenceSubmittedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'EvidenceType', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'FinancialImpactAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'FinancialImpactApplied', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'FinancialImpactAppliedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'FinancialReversalAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'FinancialReversalApplied', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'FinancialReversalAppliedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayAcceptanceVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayAcceptanceVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayApiVersion', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayClosedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayContestVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayContestVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayCreatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayDebitEventId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayDisputeType', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayDisputeVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayDisputeVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayEvidenceHash', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayEvidenceReference', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayOrderId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayReasonCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayReversalEventId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayReversalSettlementId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewaySettlementId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayStatus', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayUpdatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayVerificationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'GatewayVerificationStatus', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastActionCompletedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastActionError', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastActionIdempotencyKey', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastActionRequestFingerprint', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastActionRequestedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastActionRequestedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastActionStatus', 'varchar(40) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastActionVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastErrorAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastErrorCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastErrorMessage', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastGatewayCheckAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastGatewayIdempotencyKey', 'char(36) COLLATE ascii_general_ci NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastGatewayStatusChangedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'LastRequestedAction', 'varchar(40) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'MerchantIdentityVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'MerchantIdentityVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'NextReconciliationAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'OriginalPaymentAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'OriginalPaymentVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'OriginalPaymentVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'Provider', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ProviderMerchantAccountId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ReconciliationAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'RequiresManualReview', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'RetryDisabled', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ReversedAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ReversedFeeAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ReversedTaxAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ReviewNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ReviewedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'ReviewedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'RowVersion', 'timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6)');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'SettlementReconciledAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'SettlementReconciliationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsSubscriptionDisputes', 'SettlementReconciliationStatus', 'varchar(30) CHARACTER SET utf8mb4 NOT NULL DEFAULT ''''');
CALL `__cms_add_col_if_missing`('CmsOwnerMerchantSettings', 'ActivatedAt', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsOwnerMerchantSettings', 'CreatedAt', 'datetime(6) NOT NULL DEFAULT ''0001-01-01 00:00:00''');
CALL `__cms_add_col_if_missing`('CmsOwnerMerchantSettings', 'CredentialVerificationMessage', 'varchar(500) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsOwnerMerchantSettings', 'DeactivatedAt', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsOwnerMerchantSettings', 'IsCredentialVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsOwnerMerchantSettings', 'LastCredentialVerifiedAt', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'BankCreditAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'BankCreditReference', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'BankCreditVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'BankCreditVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'CashfreeCredentialId', 'int NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'CfSettlementId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'Currency', 'varchar(10) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'DeduplicationKey', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ExpectedNetAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ExpectedSettlementAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayApiVersion', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayCreatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayEvidenceComplete', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayEvidenceFetchedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayEvidenceHash', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayEvidenceNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayEvidencePageCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayFailedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayProcessedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayReportId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayReversedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewaySettlementReference', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayStatus', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayTransactionCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayUpdatedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GatewayVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'GrossAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'LastErrorAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'LastErrorCode', 'varchar(100) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'LastErrorMessage', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'LastGatewayCheckAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'LastReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'LastSuccessfulSyncAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'LastSyncAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedAdjustmentAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedAdjustmentCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedChargebackAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedChargebackCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedPaymentAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedPaymentCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedRefundAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedRefundCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedReversalAmount', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedReversalCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MatchedTransactionEvidenceHash', 'varchar(64) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MerchantIdentityVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'MerchantIdentityVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'NetAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'NextReconciliationAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'NextSyncAttemptAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'PayoutVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'PayoutVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'Provider', 'varchar(30) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ProviderMerchantAccountId', 'varchar(150) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ReconciledAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ReconciliationAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ReconciliationNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ReconciliationStatus', 'varchar(30) CHARACTER SET utf8mb4 NOT NULL DEFAULT ''''');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'RequiresManualReview', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'RetryDisabled', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ReviewNotes', 'varchar(1000) CHARACTER SET utf8mb4 NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ReviewedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'ReviewedByUserId', 'int NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'RowVersion', 'timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6)');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'SettlementDifference', 'decimal(18,2) NOT NULL DEFAULT 0.0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'SyncAttemptCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'TotalAdjustmentAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'TotalChargebackAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'TotalCreditAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'TotalDebitAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'TotalRefundAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'TotalReversalAmount', 'decimal(18,2) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'TransactionMatchingVerified', 'tinyint(1) NOT NULL DEFAULT FALSE');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'TransactionMatchingVerifiedAtUtc', 'datetime(6) NULL');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'UnmatchedGatewayTransactionCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'UnmatchedLocalTransactionCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'UnmatchedTransactionCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'UnsupportedTransactionCount', 'int NOT NULL DEFAULT 0');
CALL `__cms_add_col_if_missing`('CmsGatewaySettlements', 'UpdatedAtUtc', 'datetime(6) NULL');

CALL `__cms_add_idx_if_missing`('CashfreeMerchantCredentials', 'IX_CashfreeMerchantCredentials_HospitalId', 'CREATE INDEX `IX_CashfreeMerchantCredentials_HospitalId` ON `CashfreeMerchantCredentials` (`HospitalId`)');
CALL `__cms_add_idx_if_missing`('CashfreeMerchantCredentials', 'IX_CashfreeMerchantCredentials_Lookup', 'CREATE INDEX `IX_CashfreeMerchantCredentials_Lookup` ON `CashfreeMerchantCredentials` (`Provider`, `MerchantType`, `HospitalId`, `Mode`, `IsActive`, `IsVerified`)');
CALL `__cms_add_idx_if_missing`('CashfreeMerchantCredentials', 'UX_CashfreeMerchantCredentials_Version', 'CREATE UNIQUE INDEX `UX_CashfreeMerchantCredentials_Version` ON `CashfreeMerchantCredentials` (`MerchantType`, `HospitalId`, `Mode`, `Version`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'IX_HospitalChargebackAdjustments_CashfreeCredentialId', 'CREATE INDEX `IX_HospitalChargebackAdjustments_CashfreeCredentialId` ON `HospitalChargebackAdjustments` (`CashfreeCredentialId`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'IX_HospitalChargebackAdjustments_DisputeLookup', 'CREATE INDEX `IX_HospitalChargebackAdjustments_DisputeLookup` ON `HospitalChargebackAdjustments` (`HospitalId`, `HospitalPaymentDisputeId`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'IX_HospitalChargebackAdjustments_HospitalGatewaySettlementId', 'CREATE INDEX `IX_HospitalChargebackAdjustments_HospitalGatewaySettlementId` ON `HospitalChargebackAdjustments` (`HospitalGatewaySettlementId`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'IX_HospitalChargebackAdjustments_HospitalPaymentDisputeId', 'CREATE INDEX `IX_HospitalChargebackAdjustments_HospitalPaymentDisputeId` ON `HospitalChargebackAdjustments` (`HospitalPaymentDisputeId`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'IX_HospitalChargebackAdjustments_HospitalPaymentTransactionId', 'CREATE INDEX `IX_HospitalChargebackAdjustments_HospitalPaymentTransactionId` ON `HospitalChargebackAdjustments` (`HospitalPaymentTransactionId`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'IX_HospitalChargebackAdjustments_SettlementLookup', 'CREATE INDEX `IX_HospitalChargebackAdjustments_SettlementLookup` ON `HospitalChargebackAdjustments` (`HospitalId`, `HospitalGatewaySettlementId`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'IX_HospitalChargebackAdjustments_StatusLookup', 'CREATE INDEX `IX_HospitalChargebackAdjustments_StatusLookup` ON `HospitalChargebackAdjustments` (`HospitalId`, `Mode`, `GatewaySettlementId`, `Status`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'UX_HospitalChargebackAdjustments_EventIdentity', 'CREATE UNIQUE INDEX `UX_HospitalChargebackAdjustments_EventIdentity` ON `HospitalChargebackAdjustments` (`HospitalId`, `Mode`, `GatewayEventType`, `GatewayEventId`)');
CALL `__cms_add_idx_if_missing`('HospitalChargebackAdjustments', 'UX_HospitalChargebackAdjustments_PostingIdempotencyKey', 'CREATE UNIQUE INDEX `UX_HospitalChargebackAdjustments_PostingIdempotencyKey` ON `HospitalChargebackAdjustments` (`PostingIdempotencyKey`)');
CALL `__cms_add_idx_if_missing`('HospitalPaymentDisputeActions', 'IX_HospitalPaymentDisputeActions_CashfreeCredentialId', 'CREATE INDEX `IX_HospitalPaymentDisputeActions_CashfreeCredentialId` ON `HospitalPaymentDisputeActions` (`CashfreeCredentialId`)');
CALL `__cms_add_idx_if_missing`('HospitalPaymentDisputeActions', 'IX_HospitalPaymentDisputeActions_DisputeRequestedAt', 'CREATE INDEX `IX_HospitalPaymentDisputeActions_DisputeRequestedAt` ON `HospitalPaymentDisputeActions` (`HospitalId`, `HospitalPaymentDisputeId`, `RequestedAtUtc`)');
CALL `__cms_add_idx_if_missing`('HospitalPaymentDisputeActions', 'IX_HospitalPaymentDisputeActions_DisputeStatus', 'CREATE INDEX `IX_HospitalPaymentDisputeActions_DisputeStatus` ON `HospitalPaymentDisputeActions` (`HospitalId`, `HospitalPaymentDisputeId`, `Status`)');
CALL `__cms_add_idx_if_missing`('HospitalPaymentDisputeActions', 'IX_HospitalPaymentDisputeActions_HospitalPaymentDisputeId', 'CREATE INDEX `IX_HospitalPaymentDisputeActions_HospitalPaymentDisputeId` ON `HospitalPaymentDisputeActions` (`HospitalPaymentDisputeId`)');
CALL `__cms_add_idx_if_missing`('HospitalPaymentDisputeActions', 'UX_HospitalPaymentDisputeActions_GatewayIdempotency', 'CREATE UNIQUE INDEX `UX_HospitalPaymentDisputeActions_GatewayIdempotency` ON `HospitalPaymentDisputeActions` (`GatewayIdempotencyKey`)');
CALL `__cms_add_idx_if_missing`('HospitalPaymentDisputeActions', 'UX_HospitalPaymentDisputeActions_Idempotency', 'CREATE UNIQUE INDEX `UX_HospitalPaymentDisputeActions_Idempotency` ON `HospitalPaymentDisputeActions` (`HospitalId`, `HospitalPaymentDisputeId`, `IdempotencyKey`)');

INSERT IGNORE INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261216091908_AddCashfreePaymentEntities', '8.0.26');

DROP PROCEDURE IF EXISTS `__cms_add_col_if_missing`;
DROP PROCEDURE IF EXISTS `__cms_add_idx_if_missing`;
