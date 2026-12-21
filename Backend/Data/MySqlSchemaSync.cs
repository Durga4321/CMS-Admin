using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Data;

/// <summary>
/// Ensures MySQL databases imported from CMSDB_MySQL_Converted.sql receive the
/// idempotent Cashfree payment schema changes cleanly even if partial DDL occurred.
/// </summary>
public static class MySqlSchemaSync
{
    private const string CashfreeMigrationId = "20261216091908_AddCashfreePaymentEntities";
    private const string SubscriptionHistoryMigrationId = "20261221060936_AddCmsSubscriptionPaymentAttempts";
    private const string MigrationProductVersion = "8.0.26";

    private static readonly (string Table, string Sql)[] Tables = new[]
    {
        (@"RazorpayMerchantCredentials", @"CREATE TABLE IF NOT EXISTS `RazorpayMerchantCredentials` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `MerchantType` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `HospitalId` int NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `KeyId` varchar(200) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `EncryptedKeySecret` longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `EncryptedWebhookSecret` longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `IsActive` tinyint(1) NOT NULL DEFAULT FALSE,
    `CreatedAt` datetime(6) NOT NULL,
    `RetiredAt` datetime(6) NULL,
    CONSTRAINT `PK_RazorpayMerchantCredentials` PRIMARY KEY (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalMerchantSettings", @"CREATE TABLE IF NOT EXISTS `HospitalMerchantSettings` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `HospitalId` int NOT NULL,
    `Provider` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `MerchantName` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `IsEnabled` tinyint(1) NOT NULL DEFAULT FALSE,
    `CredentialReference` varchar(200) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `UpdatedAt` datetime(6) NOT NULL,
    `KycStatus` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'NotStarted',
    `ProviderMerchantAccountId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `KycNotes` varchar(500) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `KycSubmittedAt` datetime(6) NULL,
    `KycReviewedAt` datetime(6) NULL,
    CONSTRAINT `PK_HospitalMerchantSettings` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalMerchantSettings_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentOrders", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentOrders` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `LocalOrderId` varchar(80) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `HospitalId` int NOT NULL,
    `BillingId` int NOT NULL,
    `PatientId` int NOT NULL,
    `BranchId` int NULL,
    `Amount` decimal(18,2) NOT NULL,
    `Currency` varchar(3) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `Status` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `IdempotencyKey` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `PaidAt` datetime(6) NULL,
    `ExpiresAt` datetime(6) NULL,
    `RazorpayCredentialId` int NULL,
    CONSTRAINT `PK_HospitalPaymentOrders` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalPaymentOrders_Billings_BillingId` FOREIGN KEY (`BillingId`) REFERENCES `Billings` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentOrders_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentQrs", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentQrs` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `LocalReference` varchar(80) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `HospitalId` int NOT NULL,
    `BillingId` int NOT NULL,
    `BranchId` int NULL,
    `Amount` decimal(18,2) NOT NULL,
    `Currency` varchar(3) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `RazorpayCredentialId` int NULL,
    `GatewayQrId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `ImageUrl` varchar(2048) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `Status` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `CreatedAtUtc` datetime(6) NOT NULL,
    `ExpiresAtUtc` datetime(6) NOT NULL,
    `PaidAtUtc` datetime(6) NULL,
    `ClosedAtUtc` datetime(6) NULL,
    `CreatedByUserId` int NULL,
    CONSTRAINT `PK_HospitalPaymentQrs` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalPaymentQrs_Billings_BillingId` FOREIGN KEY (`BillingId`) REFERENCES `Billings` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentQrs_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentTransactions", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentTransactions` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalPaymentOrderId` bigint NULL,
    `HospitalId` int NOT NULL,
    `BillingId` int NOT NULL,
    `BillingPaymentTransactionId` int NOT NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `Amount` decimal(18,2) NOT NULL,
    `RefundedAmount` decimal(18,2) NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Status` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `CapturedAt` datetime(6) NOT NULL,
    `HospitalPaymentQrId` bigint NULL,
    `PaymentSource` varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Order',
    `GatewaySettledAtUtc` datetime(6) NULL,
    `GatewaySettlementId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `SettlementFeeAmount` decimal(18,2) NULL,
    `SettlementNetAmount` decimal(18,2) NULL,
    `SettlementReconciledAtUtc` datetime(6) NULL,
    `SettlementReconciliationNotes` varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `SettlementReconciliationStatus` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Pending',
    `SettlementTaxAmount` decimal(18,2) NULL,
    CONSTRAINT `PK_HospitalPaymentTransactions` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalPaymentTransactions_Billings_BillingId` FOREIGN KEY (`BillingId`) REFERENCES `Billings` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentTransactions_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentRefunds", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentRefunds` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalPaymentTransactionId` bigint NOT NULL,
    `HospitalId` int NOT NULL,
    `BillingId` int NOT NULL,
    `GatewayRefundId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Amount` decimal(18,2) NOT NULL,
    `Status` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Reason` varchar(300) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `CompletedAt` datetime(6) NULL,
    `GatewaySettledAtUtc` datetime(6) NULL,
    `GatewaySettlementId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `SettlementAdjustmentAmount` decimal(18,2) NULL,
    `SettlementFeeAmount` decimal(18,2) NULL,
    `SettlementReconciledAtUtc` datetime(6) NULL,
    `SettlementReconciliationNotes` varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `SettlementReconciliationStatus` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Pending',
    `SettlementTaxAmount` decimal(18,2) NULL,
    CONSTRAINT `PK_HospitalPaymentRefunds` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalPaymentRefunds_HospitalPaymentTransactions_HospitalPaymentTransactionId` FOREIGN KEY (`HospitalPaymentTransactionId`) REFERENCES `HospitalPaymentTransactions` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentRefunds_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentWebhookEvents", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentWebhookEvents` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `EventId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `EventType` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `HospitalId` int NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `ProcessingStatus` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `LastError` varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `PayloadJson` longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `ReceivedAt` datetime(6) NOT NULL,
    `ProcessedAt` datetime(6) NULL,
    CONSTRAINT `PK_HospitalPaymentWebhookEvents` PRIMARY KEY (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentLinks", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentLinks` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalId` int NOT NULL,
    `BillingId` int NOT NULL,
    `TokenHash` varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `CreatedAtUtc` datetime(6) NOT NULL,
    `ExpiresAtUtc` datetime(6) NOT NULL,
    `RevokedAtUtc` datetime(6) NULL,
    `CreatedByUserId` int NULL,
    CONSTRAINT `PK_HospitalPaymentLinks` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalPaymentLinks_Billings_BillingId` FOREIGN KEY (`BillingId`) REFERENCES `Billings` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentDisputes", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentDisputes` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalId` int NOT NULL,
    `HospitalPaymentTransactionId` bigint NOT NULL,
    `GatewayDisputeId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Amount` decimal(18,2) NOT NULL,
    `Currency` varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'INR',
    `Reason` varchar(300) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `Status` varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `EvidenceDueBy` datetime(6) NULL,
    `PayloadJson` longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `EvidenceDocumentIdsJson` longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `UpdatedAt` datetime(6) NOT NULL,
    `ClosedAt` datetime(6) NULL,
    CONSTRAINT `PK_HospitalPaymentDisputes` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalPaymentDisputes_HospitalPaymentTransactions_HospitalPaymentTransactionId` FOREIGN KEY (`HospitalPaymentTransactionId`) REFERENCES `HospitalPaymentTransactions` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentDisputes_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentRecoveryAttempts", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentRecoveryAttempts` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalId` int NOT NULL,
    `PaymentSource` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `HospitalPaymentOrderId` bigint NULL,
    `HospitalPaymentQrId` bigint NULL,
    `AttemptNumber` int NOT NULL,
    `Status` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `ErrorMessage` varchar(2000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `StartedAtUtc` datetime(6) NOT NULL,
    `CompletedAtUtc` datetime(6) NULL,
    `NextRetryAtUtc` datetime(6) NULL,
    CONSTRAINT `PK_HospitalPaymentRecoveryAttempts` PRIMARY KEY (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalGatewaySettlements", @"CREATE TABLE IF NOT EXISTS `HospitalGatewaySettlements` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalId` int NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `SettlementId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Status` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Amount` decimal(18,2) NOT NULL,
    `FeeAmount` decimal(18,2) NOT NULL,
    `TaxAmount` decimal(18,2) NOT NULL,
    `Utr` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `SettledAt` datetime(6) NOT NULL,
    `SyncedAt` datetime(6) NOT NULL,
    `ExpectedNetAmount` decimal(18,2) NOT NULL DEFAULT 0.0,
    `GatewayEvidenceFetchedAtUtc` datetime(6) NULL,
    `GatewayTransactionCount` int NOT NULL DEFAULT 0,
    `LastReconciliationAttemptAtUtc` datetime(6) NULL,
    `MatchedPaymentAmount` decimal(18,2) NOT NULL DEFAULT 0.0,
    `MatchedPaymentCount` int NOT NULL DEFAULT 0,
    `MatchedRefundAmount` decimal(18,2) NOT NULL DEFAULT 0.0,
    `MatchedRefundCount` int NOT NULL DEFAULT 0,
    `ReconciledAtUtc` datetime(6) NULL,
    `ReconciliationAttemptCount` int NOT NULL DEFAULT 0,
    `ReconciliationNotes` varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `ReconciliationStatus` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Pending',
    `RequiresManualReview` tinyint(1) NOT NULL DEFAULT FALSE,
    `SettlementDifference` decimal(18,2) NOT NULL DEFAULT 0.0,
    `UnmatchedGatewayTransactionCount` int NOT NULL DEFAULT 0,
    `UnmatchedLocalTransactionCount` int NOT NULL DEFAULT 0,
    `UnmatchedTransactionCount` int NOT NULL DEFAULT 0,
    `UpdatedAtUtc` datetime(6) NULL,
    CONSTRAINT `PK_HospitalGatewaySettlements` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalGatewaySettlements_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalSettlementRecords", @"CREATE TABLE IF NOT EXISTS `HospitalSettlementRecords` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalId` int NOT NULL,
    `HospitalPaymentTransactionId` bigint NOT NULL,
    `SettlementId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GrossAmount` decimal(18,2) NOT NULL,
    `FeeAmount` decimal(18,2) NOT NULL,
    `TaxAmount` decimal(18,2) NOT NULL,
    `NetAmount` decimal(18,2) NOT NULL,
    `SettledAt` datetime(6) NOT NULL,
    `ReconciliationStatus` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Pending',
    `CreatedAt` datetime(6) NOT NULL,
    `Currency` varchar(3) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'INR',
    `ExpectedGrossAmount` decimal(18,2) NULL,
    `ExpectedNetAmount` decimal(18,2) NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewaySettlementTransactionId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayTransactionType` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GrossDifference` decimal(18,2) NULL,
    `LastReconciliationAttemptAtUtc` datetime(6) NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Test',
    `NetDifference` decimal(18,2) NULL,
    `ReconciledAtUtc` datetime(6) NULL,
    `ReconciliationAttemptCount` int NOT NULL DEFAULT 0,
    `ReconciliationNotes` varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `RequiresManualReview` tinyint(1) NOT NULL DEFAULT FALSE,
    `UpdatedAtUtc` datetime(6) NULL,
    CONSTRAINT `PK_HospitalSettlementRecords` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalSettlementRecords_HospitalPaymentTransactions_HospitalPaymentTransactionId` FOREIGN KEY (`HospitalPaymentTransactionId`) REFERENCES `HospitalPaymentTransactions` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalSettlementRecords_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"PatientAppointmentPayments", @"CREATE TABLE IF NOT EXISTS `PatientAppointmentPayments` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `AppointmentId` int NOT NULL,
    `PatientId` int NOT NULL,
    `HospitalId` int NOT NULL,
    `Amount` decimal(18,2) NOT NULL,
    `Currency` varchar(3) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `LocalOrderId` varchar(80) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `RazorpayOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `RazorpayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `RazorpayCredentialId` int NULL,
    `Status` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `IdempotencyKey` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `CreatedAt` datetime(6) NOT NULL,
    `ExpiresAt` datetime(6) NULL,
    `CapturedAt` datetime(6) NULL,
    CONSTRAINT `PK_PatientAppointmentPayments` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_PatientAppointmentPayments_Appointments_AppointmentId` FOREIGN KEY (`AppointmentId`) REFERENCES `Appointments` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"CashfreeMerchantCredentials", @"CREATE TABLE IF NOT EXISTS `CashfreeMerchantCredentials` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Provider` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `MerchantType` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `HospitalId` int NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `EncryptedAppId` longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `EncryptedSecretKey` longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Version` int NOT NULL DEFAULT 1,
    `IsActive` tinyint(1) NOT NULL DEFAULT FALSE,
    `IsVerified` tinyint(1) NOT NULL DEFAULT FALSE,
    `LastVerifiedAt` datetime(6) NULL,
    `VerificationMessage` varchar(500) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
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
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalChargebackAdjustments", @"CREATE TABLE IF NOT EXISTS `HospitalChargebackAdjustments` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalGatewaySettlementId` bigint NOT NULL,
    `HospitalId` int NOT NULL,
    `BranchId` int NULL,
    `BillingId` int NULL,
    `CashfreeCredentialId` int NOT NULL,
    `HospitalPaymentDisputeId` bigint NULL,
    `HospitalPaymentTransactionId` bigint NULL,
    `Provider` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewaySettlementId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayEventId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayEventType` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayDisputeId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `OriginalAdjustmentId` bigint NULL,
    `AdjustmentType` varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `Currency` varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GrossAmount` decimal(18,2) NOT NULL,
    `DebitAmount` decimal(18,2) NOT NULL,
    `CreditAmount` decimal(18,2) NOT NULL,
    `FeeAmount` decimal(18,2) NOT NULL,
    `TaxAmount` decimal(18,2) NOT NULL,
    `PostedAmount` decimal(18,2) NULL,
    `Status` varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `EvidenceHash` varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayApiVersion` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayEventAtUtc` datetime(6) NULL,
    `EvidenceFetchedAtUtc` datetime(6) NOT NULL,
    `GatewayEvidenceVerified` tinyint(1) NOT NULL,
    `OriginalPaymentVerified` tinyint(1) NOT NULL,
    `VerifiedAtUtc` datetime(6) NULL,
    `FinancialImpactApplied` tinyint(1) NOT NULL,
    `PostedAtUtc` datetime(6) NULL,
    `PostingIdempotencyKey` char(36) COLLATE ascii_general_ci NULL,
    `RequiresManualReview` tinyint(1) NOT NULL,
    `FailureCode` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `ReviewNotes` varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `CreatedAtUtc` datetime(6) NOT NULL,
    `UpdatedAtUtc` datetime(6) NOT NULL,
    `RowVersion` timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    CONSTRAINT `PK_HospitalChargebackAdjustments` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalChargebackAdjustments_CashfreeMerchantCredentials_Ca~` FOREIGN KEY (`CashfreeCredentialId`) REFERENCES `CashfreeMerchantCredentials` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalChargebackAdjustments_HospitalGatewaySettlements_Hos~` FOREIGN KEY (`HospitalGatewaySettlementId`) REFERENCES `HospitalGatewaySettlements` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalChargebackAdjustments_HospitalPaymentDisputes_Hospit~` FOREIGN KEY (`HospitalPaymentDisputeId`) REFERENCES `HospitalPaymentDisputes` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalChargebackAdjustments_HospitalPaymentTransactions_Ho~` FOREIGN KEY (`HospitalPaymentTransactionId`) REFERENCES `HospitalPaymentTransactions` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalChargebackAdjustments_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"HospitalPaymentDisputeActions", @"CREATE TABLE IF NOT EXISTS `HospitalPaymentDisputeActions` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `HospitalPaymentDisputeId` bigint NOT NULL,
    `HospitalId` int NOT NULL,
    `BranchId` int NULL,
    `CashfreeCredentialId` int NOT NULL,
    `Provider` varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Mode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayDisputeId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `ActionType` varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `Status` varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `RequestedByUserId` int NOT NULL,
    `RequestedAtUtc` datetime(6) NOT NULL,
    `IdempotencyKey` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `GatewayIdempotencyKey` char(36) COLLATE ascii_general_ci NOT NULL,
    `RequestFingerprint` varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `AttemptCount` int NOT NULL,
    `LastAttemptAtUtc` datetime(6) NULL,
    `SubmittedAtUtc` datetime(6) NULL,
    `CompletedAtUtc` datetime(6) NULL,
    `VerifiedAtUtc` datetime(6) NULL,
    `GatewayActionPerformed` tinyint(1) NOT NULL,
    `GatewayActionVerified` tinyint(1) NOT NULL,
    `GatewayActionReference` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayStatusBefore` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayStatusAfter` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `EvidenceType` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayEvidenceReference` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `EvidenceContentSha256` varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `RequiresManualReview` tinyint(1) NOT NULL,
    `NextReconciliationAtUtc` datetime(6) NULL,
    `FailureCode` varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `FailureReason` varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `ReconciliationNotes` varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `CreatedAtUtc` datetime(6) NOT NULL,
    `UpdatedAtUtc` datetime(6) NOT NULL,
    `RowVersion` timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    CONSTRAINT `PK_HospitalPaymentDisputeActions` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_HospitalPaymentDisputeActions_CashfreeMerchantCredentials_Ca~` FOREIGN KEY (`CashfreeCredentialId`) REFERENCES `CashfreeMerchantCredentials` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentDisputeActions_HospitalPaymentDisputes_Hospit~` FOREIGN KEY (`HospitalPaymentDisputeId`) REFERENCES `HospitalPaymentDisputes` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_HospitalPaymentDisputeActions_Hospitals_HospitalId` FOREIGN KEY (`HospitalId`) REFERENCES `Hospitals` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
        (@"CmsSubscriptionPaymentAttempts", @"CREATE TABLE IF NOT EXISTS `CmsSubscriptionPaymentAttempts` (
    `Id` bigint NOT NULL AUTO_INCREMENT,
    `SubscriptionPurchaseId` int NOT NULL,
    `HospitalId` int NULL,
    `AdminUserId` int NULL,
    `AttemptNumber` int NOT NULL,
    `GatewayMode` varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `CashfreeCredentialId` int NOT NULL,
    `GatewayOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
    `PaymentIdempotencyKey` char(36) COLLATE ascii_general_ci NOT NULL,
    `CfOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `PaymentSessionId` varchar(2048) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `Amount` decimal(18,2) NOT NULL,
    `Currency` varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'INR',
    `Status` varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Pending',
    `GatewayOrderStatus` varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `GatewayPaymentId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `IsGatewayPaymentVerified` tinyint(1) NOT NULL DEFAULT FALSE,
    `GatewayVerifiedAtUtc` datetime(6) NULL,
    `PaidAtUtc` datetime(6) NULL,
    `TerminatedAtUtc` datetime(6) NULL,
    `SupersededAtUtc` datetime(6) NULL,
    `ReplacedByGatewayOrderId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `Notes` varchar(500) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,
    `CreatedAtUtc` datetime(6) NOT NULL,
    `UpdatedAtUtc` datetime(6) NOT NULL,
    CONSTRAINT `PK_CmsSubscriptionPaymentAttempts` PRIMARY KEY (`Id`),
    CONSTRAINT `FK_CmsSubPaymentAttempts_SubscriptionPurchases` FOREIGN KEY (`SubscriptionPurchaseId`) REFERENCES `SubscriptionPurchases` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci"),
    };

    private static readonly (string Table, string Column, string Definition)[] Columns = new[]
    {
        (@"HospitalPaymentOrders", @"RazorpayCredentialId", @"int NULL"),
        (@"HospitalPaymentTransactions", @"HospitalPaymentQrId", @"bigint NULL"),
        (@"HospitalPaymentTransactions", @"PaymentSource", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Order'"),
        (@"HospitalMerchantSettings", @"KycStatus", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'NotStarted'"),
        (@"HospitalMerchantSettings", @"ProviderMerchantAccountId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalMerchantSettings", @"KycNotes", @"varchar(500) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalMerchantSettings", @"KycSubmittedAt", @"datetime(6) NULL"),
        (@"HospitalMerchantSettings", @"KycReviewedAt", @"datetime(6) NULL"),
        (@"CmsOwnerMerchantSettings", @"KycStatus", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'NotStarted'"),
        (@"CmsOwnerMerchantSettings", @"ProviderMerchantAccountId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsOwnerMerchantSettings", @"KycNotes", @"varchar(500) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsOwnerMerchantSettings", @"KycSubmittedAt", @"datetime(6) NULL"),
        (@"CmsOwnerMerchantSettings", @"KycReviewedAt", @"datetime(6) NULL"),
        (@"SubscriptionPurchases", @"CashfreeCredentialId", @"int NULL"),
        (@"SubscriptionPurchases", @"CfOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"SubscriptionPurchases", @"PaymentIdempotencyKey", @"char(36) COLLATE ascii_general_ci NULL"),
        (@"SubscriptionPurchases", @"PaymentSessionId", @"varchar(2048) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"AllocationCompleted", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"PatientAppointmentPayments", @"AllocationCompletedAtUtc", @"datetime(6) NULL"),
        (@"PatientAppointmentPayments", @"BillingId", @"int NULL"),
        (@"PatientAppointmentPayments", @"BranchId", @"int NULL"),
        (@"PatientAppointmentPayments", @"CashfreeCredentialId", @"int NULL"),
        (@"PatientAppointmentPayments", @"CfOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"GatewayIdempotencyKey", @"char(36) COLLATE ascii_general_ci NULL"),
        (@"PatientAppointmentPayments", @"GatewayOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"GatewayPaymentId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"GatewayPaymentVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"PatientAppointmentPayments", @"GatewayPaymentVerifiedAtUtc", @"datetime(6) NULL"),
        (@"PatientAppointmentPayments", @"GatewayStatus", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"HospitalLocalOrderId", @"varchar(80) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"HospitalPaymentTransactionId", @"bigint NULL"),
        (@"PatientAppointmentPayments", @"LastErrorCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"LastErrorMessage", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"LastVerificationAttemptAtUtc", @"datetime(6) NULL"),
        (@"PatientAppointmentPayments", @"MerchantIdentityVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"PatientAppointmentPayments", @"MerchantIdentityVerifiedAtUtc", @"datetime(6) NULL"),
        (@"PatientAppointmentPayments", @"NextVerificationAttemptAtUtc", @"datetime(6) NULL"),
        (@"PatientAppointmentPayments", @"Provider", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"ProviderMerchantAccountId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"RequestFingerprint", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"RequiresManualReview", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"PatientAppointmentPayments", @"RetryDisabled", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"PatientAppointmentPayments", @"ReviewNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"PatientAppointmentPayments", @"RowVersion", @"timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6)"),
        (@"PatientAppointmentPayments", @"UpdatedAtUtc", @"datetime(6) NULL"),
        (@"PatientAppointmentPayments", @"VerificationAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"PatientAppointmentPayments", @"VerifiedPaymentAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentWebhookEvents", @"Amount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentWebhookEvents", @"ApiVersion", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"BillingId", @"int NULL"),
        (@"HospitalPaymentWebhookEvents", @"BranchId", @"int NULL"),
        (@"HospitalPaymentWebhookEvents", @"CashfreeCredentialId", @"int NULL"),
        (@"HospitalPaymentWebhookEvents", @"CfLinkId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"CfOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"CfRefundId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"Currency", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"DeduplicationKey", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"DuplicateDeliveryCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentWebhookEvents", @"EventCategory", @"varchar(50) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"FinancialImpactApplied", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentWebhookEvents", @"FinancialImpactAppliedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayChargebackId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayDisputeId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayEventAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayLinkId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayPaymentId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayQrId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayRefundId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewaySettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayStatus", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"GatewayVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentWebhookEvents", @"GatewayVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"HospitalPaymentDisputeId", @"bigint NULL"),
        (@"HospitalPaymentWebhookEvents", @"HospitalPaymentLinkId", @"bigint NULL"),
        (@"HospitalPaymentWebhookEvents", @"HospitalPaymentOrderId", @"bigint NULL"),
        (@"HospitalPaymentWebhookEvents", @"HospitalPaymentQrId", @"bigint NULL"),
        (@"HospitalPaymentWebhookEvents", @"HospitalPaymentRefundId", @"bigint NULL"),
        (@"HospitalPaymentWebhookEvents", @"HospitalPaymentTransactionId", @"bigint NULL"),
        (@"HospitalPaymentWebhookEvents", @"HospitalSettlementRecordId", @"bigint NULL"),
        (@"HospitalPaymentWebhookEvents", @"LastDuplicateReceivedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"LastErrorAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"LastErrorCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"LastProcessingAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"LastReceivedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"LastReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"LastRetryAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"NextRetryAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"PayloadHash", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"PayloadSanitized", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentWebhookEvents", @"ProcessingAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentWebhookEvents", @"ProcessingLeaseExpiresAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"ProcessingStartedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"ProcessingToken", @"char(36) COLLATE ascii_general_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"Provider", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"ReconciledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"ReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"RequiresManualReview", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentWebhookEvents", @"RetryCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentWebhookEvents", @"RetryDisabled", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentWebhookEvents", @"ReviewNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentWebhookEvents", @"ReviewedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"ReviewedByUserId", @"int NULL"),
        (@"HospitalPaymentWebhookEvents", @"SignatureVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentWebhookEvents", @"SignatureVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"UpdatedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentWebhookEvents", @"WebhookTimestamp", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"CashfreeCredentialId", @"int NULL"),
        (@"HospitalPaymentRefunds", @"CfRefundId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"Currency", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"FailureCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"FailureReason", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"GatewayIdempotencyKey", @"char(36) COLLATE ascii_general_ci NULL"),
        (@"HospitalPaymentRefunds", @"GatewayOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"GatewayPaymentId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"GatewayRequestedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentRefunds", @"GatewayStatus", @"varchar(50) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"IdempotencyKey", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"LastGatewayCheckAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentRefunds", @"LastRefundReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentRefunds", @"Mode", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"Provider", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"RefundReconciliationAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentRefunds", @"RefundReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"RefundRequiresManualReview", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentRefunds", @"RequestedByUserId", @"int NULL"),
        (@"HospitalPaymentRefunds", @"UpdatedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentOrders", @"CashfreeCredentialId", @"int NULL"),
        (@"HospitalPaymentOrders", @"CfOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentOrders", @"PaymentSessionId", @"varchar(2048) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"Amount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentLinks", @"BranchId", @"int NULL"),
        (@"HospitalPaymentLinks", @"CashfreeCredentialId", @"int NULL"),
        (@"HospitalPaymentLinks", @"CfLinkId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"Currency", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"FailureCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"FailureReason", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"GatewayCancelledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"GatewayCreatedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"GatewayExpiresAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"GatewayIdempotencyKey", @"char(36) COLLATE ascii_general_ci NULL"),
        (@"HospitalPaymentLinks", @"GatewayLinkId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"GatewayOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"GatewayPaymentId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"GatewayPaymentLinkUrl", @"varchar(2048) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"GatewayRequestedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"GatewayStatus", @"varchar(50) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"HospitalPaymentOrderId", @"bigint NULL"),
        (@"HospitalPaymentLinks", @"HospitalPaymentTransactionId", @"bigint NULL"),
        (@"HospitalPaymentLinks", @"IdempotencyKey", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"LastGatewayCheckAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"LastReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"Mode", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"PaidAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentLinks", @"PaidAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"PatientId", @"int NULL"),
        (@"HospitalPaymentLinks", @"Provider", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"Purpose", @"varchar(300) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"ReconciledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"ReconciliationAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentLinks", @"ReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"RequiresManualReview", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentLinks", @"RevocationReason", @"varchar(300) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"RevokedByUserId", @"int NULL"),
        (@"HospitalPaymentLinks", @"Status", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentLinks", @"UpdatedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"AcceptanceReason", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"AcceptedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"AcceptedByUserId", @"int NULL"),
        (@"HospitalPaymentDisputes", @"BillingId", @"int NULL"),
        (@"HospitalPaymentDisputes", @"BranchId", @"int NULL"),
        (@"HospitalPaymentDisputes", @"CashfreeCredentialId", @"int NULL"),
        (@"HospitalPaymentDisputes", @"ChargebackAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentDisputes", @"ContestReason", @"varchar(2000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"ContestedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"ContestedByUserId", @"int NULL"),
        (@"HospitalPaymentDisputes", @"DisputeFeeAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentDisputes", @"DisputeStage", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"DisputeTaxAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentDisputes", @"DisputeType", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"EvidenceNotes", @"varchar(2000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"EvidenceSubmissionStatus", @"varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"EvidenceSubmissionVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentDisputes", @"EvidenceSubmissionVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"EvidenceSubmittedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"EvidenceSubmittedByUserId", @"int NULL"),
        (@"HospitalPaymentDisputes", @"FailureCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"FailureReason", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"FinancialImpactAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentDisputes", @"FinancialImpactApplied", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentDisputes", @"FinancialImpactAppliedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"FinancialReversalApplied", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentDisputes", @"FinancialReversalAppliedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"GatewayAcceptanceVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentDisputes", @"GatewayAcceptanceVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"GatewayChargebackId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"GatewayClosedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"GatewayContestVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentDisputes", @"GatewayContestVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"GatewayCreatedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"GatewayDisputeVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentDisputes", @"GatewayDisputeVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"GatewayEvidenceReference", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"GatewayOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"GatewayReversalSettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"GatewaySettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"GatewayStatus", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"GatewayUpdatedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"GatewayVerificationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"GatewayVerificationStatus", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"HospitalPaymentOrderId", @"bigint NULL"),
        (@"HospitalPaymentDisputes", @"LastActionCompletedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"LastActionIdempotencyKey", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"LastActionRequestFingerprint", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"LastActionRequestedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"LastActionRequestedByUserId", @"int NULL"),
        (@"HospitalPaymentDisputes", @"LastActionStatus", @"varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"LastActionVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"LastGatewayActionIdempotencyKey", @"char(36) COLLATE ascii_general_ci NULL"),
        (@"HospitalPaymentDisputes", @"LastGatewayCheckAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"LastGatewayEventAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"LastGatewayStatusChangedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"LastReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"LastRequestedAction", @"varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"LastWebhookEventId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"LastWebhookEventType", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"LastWebhookReceivedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"Mode", @"varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"NextReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"Provider", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"ReasonCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"ReasonDescription", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"ReconciledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"ReconciliationAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentDisputes", @"ReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"RequiresManualReview", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalPaymentDisputes", @"Resolution", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"ResolutionNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"ResolvedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"ReversedAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentDisputes", @"RowVersion", @"timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6)"),
        (@"HospitalPaymentDisputes", @"SettlementReconciledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"SettlementReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"SettlementReconciliationStatus", @"varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"HospitalMerchantSettings", @"ActivatedAt", @"datetime(6) NULL"),
        (@"HospitalMerchantSettings", @"CreatedAt", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalMerchantSettings", @"CredentialVerificationMessage", @"varchar(500) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalMerchantSettings", @"DeactivatedAt", @"datetime(6) NULL"),
        (@"HospitalMerchantSettings", @"IsCredentialVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalMerchantSettings", @"LastCredentialVerifiedAt", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"CashfreeCredentialId", @"int NULL"),
        (@"HospitalGatewaySettlements", @"CfSettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"Currency", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"DeduplicationKey", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"ExpectedSettlementAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"GatewayApiVersion", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"GatewayCreatedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"GatewayEvidenceComplete", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalGatewaySettlements", @"GatewayEvidenceHash", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"GatewayEvidenceNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"GatewayEvidencePageCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalGatewaySettlements", @"GatewayFailedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"GatewayProcessedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"GatewayReportId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"GatewayReversedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"GatewaySettlementReference", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"GatewayStatus", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"GatewayUpdatedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"GatewayVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalGatewaySettlements", @"GatewayVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"GrossAmount", @"decimal(18,2) NULL"),
        (@"HospitalGatewaySettlements", @"LastErrorAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"LastErrorCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"LastErrorMessage", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"LastGatewayCheckAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"LastSuccessfulSyncAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"LastSyncAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"MatchedAdjustmentAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"HospitalGatewaySettlements", @"MatchedAdjustmentCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalGatewaySettlements", @"MatchedChargebackAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"HospitalGatewaySettlements", @"MatchedChargebackCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalGatewaySettlements", @"MatchedReversalAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"HospitalGatewaySettlements", @"MatchedReversalCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalGatewaySettlements", @"MerchantIdentityVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalGatewaySettlements", @"MerchantIdentityVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"NetAmount", @"decimal(18,2) NULL"),
        (@"HospitalGatewaySettlements", @"NextReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"NextSyncAttemptAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"PayoutVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalGatewaySettlements", @"PayoutVerifiedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"Provider", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"ProviderMerchantAccountId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"RetryDisabled", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"HospitalGatewaySettlements", @"ReviewNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalGatewaySettlements", @"ReviewedAtUtc", @"datetime(6) NULL"),
        (@"HospitalGatewaySettlements", @"ReviewedByUserId", @"int NULL"),
        (@"HospitalGatewaySettlements", @"SyncAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalGatewaySettlements", @"TotalAdjustmentAmount", @"decimal(18,2) NULL"),
        (@"HospitalGatewaySettlements", @"TotalChargebackAmount", @"decimal(18,2) NULL"),
        (@"HospitalGatewaySettlements", @"TotalCreditAmount", @"decimal(18,2) NULL"),
        (@"HospitalGatewaySettlements", @"TotalDebitAmount", @"decimal(18,2) NULL"),
        (@"HospitalGatewaySettlements", @"TotalRefundAmount", @"decimal(18,2) NULL"),
        (@"HospitalGatewaySettlements", @"TotalReversalAmount", @"decimal(18,2) NULL"),
        (@"HospitalGatewaySettlements", @"UnsupportedTransactionCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsSubscriptionDisputes", @"AcceptedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"ActionAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsSubscriptionDisputes", @"CashfreeCredentialId", @"int NULL"),
        (@"CmsSubscriptionDisputes", @"ChargebackAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"ChargebackDebitVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"ChargebackDebitVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"ChargebackReversalVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"ChargebackReversalVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"ContestedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"DisputeFeeAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"DisputeTaxAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"EvidenceSubmissionStatus", @"varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"EvidenceSubmissionVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"EvidenceSubmissionVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"EvidenceSubmittedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"EvidenceType", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"FinancialImpactAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"FinancialImpactApplied", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"FinancialImpactAppliedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"FinancialReversalAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"FinancialReversalApplied", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"FinancialReversalAppliedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayAcceptanceVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"GatewayAcceptanceVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayApiVersion", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayClosedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayContestVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"GatewayContestVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayCreatedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayDebitEventId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayDisputeType", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayDisputeVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"GatewayDisputeVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayEvidenceHash", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayEvidenceReference", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayReasonCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayReversalEventId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayReversalSettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewaySettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayStatus", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayUpdatedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayVerificationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"GatewayVerificationStatus", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"LastActionCompletedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"LastActionError", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"LastActionIdempotencyKey", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"LastActionRequestFingerprint", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"LastActionRequestedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"LastActionRequestedByUserId", @"int NULL"),
        (@"CmsSubscriptionDisputes", @"LastActionStatus", @"varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"LastActionVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"LastErrorAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"LastErrorCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"LastErrorMessage", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"LastGatewayCheckAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"LastGatewayIdempotencyKey", @"char(36) COLLATE ascii_general_ci NULL"),
        (@"CmsSubscriptionDisputes", @"LastGatewayStatusChangedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"LastReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"LastRequestedAction", @"varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"MerchantIdentityVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"MerchantIdentityVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"NextReconciliationAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"OriginalPaymentAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"OriginalPaymentVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"OriginalPaymentVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"Provider", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"ProviderMerchantAccountId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"ReconciliationAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsSubscriptionDisputes", @"RequiresManualReview", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"RetryDisabled", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsSubscriptionDisputes", @"ReversedAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"ReversedFeeAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"ReversedTaxAmount", @"decimal(18,2) NULL"),
        (@"CmsSubscriptionDisputes", @"ReviewNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"ReviewedAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"ReviewedByUserId", @"int NULL"),
        (@"CmsSubscriptionDisputes", @"RowVersion", @"timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6)"),
        (@"CmsSubscriptionDisputes", @"SettlementReconciledAtUtc", @"datetime(6) NULL"),
        (@"CmsSubscriptionDisputes", @"SettlementReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsSubscriptionDisputes", @"SettlementReconciliationStatus", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"CmsOwnerMerchantSettings", @"ActivatedAt", @"datetime(6) NULL"),
        (@"CmsOwnerMerchantSettings", @"CreatedAt", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"CmsOwnerMerchantSettings", @"CredentialVerificationMessage", @"varchar(500) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsOwnerMerchantSettings", @"DeactivatedAt", @"datetime(6) NULL"),
        (@"CmsOwnerMerchantSettings", @"IsCredentialVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsOwnerMerchantSettings", @"LastCredentialVerifiedAt", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"BankCreditAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"BankCreditReference", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"BankCreditVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsGatewaySettlements", @"BankCreditVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"CashfreeCredentialId", @"int NULL"),
        (@"CmsGatewaySettlements", @"CfSettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"Currency", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"DeduplicationKey", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"ExpectedNetAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"CmsGatewaySettlements", @"ExpectedSettlementAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"GatewayApiVersion", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"GatewayCreatedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"GatewayEvidenceComplete", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsGatewaySettlements", @"GatewayEvidenceFetchedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"GatewayEvidenceHash", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"GatewayEvidenceNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"GatewayEvidencePageCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"GatewayFailedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"GatewayProcessedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"GatewayReportId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"GatewayReversedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"GatewaySettlementReference", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"GatewayStatus", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"GatewayTransactionCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"GatewayUpdatedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"GatewayVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsGatewaySettlements", @"GatewayVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"GrossAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"LastErrorAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"LastErrorCode", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"LastErrorMessage", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"LastGatewayCheckAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"LastReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"LastSuccessfulSyncAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"LastSyncAttemptAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"MatchedAdjustmentAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"CmsGatewaySettlements", @"MatchedAdjustmentCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"MatchedChargebackAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"CmsGatewaySettlements", @"MatchedChargebackCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"MatchedPaymentAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"CmsGatewaySettlements", @"MatchedPaymentCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"MatchedRefundAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"CmsGatewaySettlements", @"MatchedRefundCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"MatchedReversalAmount", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"CmsGatewaySettlements", @"MatchedReversalCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"MatchedTransactionEvidenceHash", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"MerchantIdentityVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsGatewaySettlements", @"MerchantIdentityVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"NetAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"NextReconciliationAttemptAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"NextSyncAttemptAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"PayoutVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsGatewaySettlements", @"PayoutVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"Provider", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"ProviderMerchantAccountId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"ReconciledAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"ReconciliationAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"ReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"ReconciliationStatus", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"CmsGatewaySettlements", @"RequiresManualReview", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsGatewaySettlements", @"RetryDisabled", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsGatewaySettlements", @"ReviewNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"CmsGatewaySettlements", @"ReviewedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"ReviewedByUserId", @"int NULL"),
        (@"CmsGatewaySettlements", @"RowVersion", @"timestamp(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6)"),
        (@"CmsGatewaySettlements", @"SettlementDifference", @"decimal(18,2) NOT NULL DEFAULT 0.0"),
        (@"CmsGatewaySettlements", @"SyncAttemptCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"TotalAdjustmentAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"TotalChargebackAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"TotalCreditAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"TotalDebitAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"TotalRefundAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"TotalReversalAmount", @"decimal(18,2) NULL"),
        (@"CmsGatewaySettlements", @"TransactionMatchingVerified", @"tinyint(1) NOT NULL DEFAULT FALSE"),
        (@"CmsGatewaySettlements", @"TransactionMatchingVerifiedAtUtc", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"UnmatchedGatewayTransactionCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"UnmatchedLocalTransactionCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"UnmatchedTransactionCount", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentOrders", @"Amount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"HospitalPaymentOrders", @"BillingId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentOrders", @"BranchId", @"int NULL"),
        (@"HospitalPaymentOrders", @"CreatedAt", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalPaymentOrders", @"Currency", @"varchar(3) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'INR'"),
        (@"HospitalPaymentOrders", @"ExpiresAt", @"datetime(6) NULL"),
        (@"HospitalPaymentOrders", @"GatewayOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentOrders", @"GatewayPaymentId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentOrders", @"HospitalId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentOrders", @"IdempotencyKey", @"varchar(100) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentOrders", @"LocalOrderId", @"varchar(80) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"HospitalPaymentOrders", @"Mode", @"varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Test'"),
        (@"HospitalPaymentOrders", @"PaidAt", @"datetime(6) NULL"),
        (@"HospitalPaymentOrders", @"PatientId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentOrders", @"Status", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Pending'"),
        (@"HospitalPaymentQrs", @"Amount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"HospitalPaymentQrs", @"BillingId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentQrs", @"BranchId", @"int NULL"),
        (@"HospitalPaymentQrs", @"ClosedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentQrs", @"CreatedAtUtc", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalPaymentQrs", @"CreatedByUserId", @"int NULL"),
        (@"HospitalPaymentQrs", @"Currency", @"varchar(3) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'INR'"),
        (@"HospitalPaymentQrs", @"ExpiresAtUtc", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalPaymentQrs", @"GatewayPaymentId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentQrs", @"GatewayQrId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentQrs", @"HospitalId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentQrs", @"ImageUrl", @"varchar(2048) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentQrs", @"LocalReference", @"varchar(80) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"HospitalPaymentQrs", @"Mode", @"varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Test'"),
        (@"HospitalPaymentQrs", @"PaidAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentQrs", @"RazorpayCredentialId", @"int NULL"),
        (@"HospitalPaymentQrs", @"Status", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Active'"),
        (@"HospitalPaymentTransactions", @"Amount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"HospitalPaymentTransactions", @"BillingId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentTransactions", @"BillingPaymentTransactionId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentTransactions", @"CapturedAt", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalPaymentTransactions", @"GatewayOrderId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentTransactions", @"GatewayPaymentId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"HospitalPaymentTransactions", @"GatewaySettledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentTransactions", @"GatewaySettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentTransactions", @"HospitalId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentTransactions", @"HospitalPaymentOrderId", @"bigint NULL"),
        (@"HospitalPaymentTransactions", @"Mode", @"varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Test'"),
        (@"HospitalPaymentTransactions", @"RefundedAmount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"HospitalPaymentTransactions", @"SettlementFeeAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentTransactions", @"SettlementNetAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentTransactions", @"SettlementReconciledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentTransactions", @"SettlementReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentTransactions", @"SettlementReconciliationStatus", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Pending'"),
        (@"HospitalPaymentTransactions", @"SettlementTaxAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentTransactions", @"Status", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Captured'"),
        (@"HospitalPaymentRefunds", @"Amount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"HospitalPaymentRefunds", @"BillingId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentRefunds", @"CompletedAt", @"datetime(6) NULL"),
        (@"HospitalPaymentRefunds", @"CreatedAt", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalPaymentRefunds", @"GatewayRefundId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"HospitalPaymentRefunds", @"GatewaySettledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentRefunds", @"GatewaySettlementId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"HospitalId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentRefunds", @"HospitalPaymentTransactionId", @"bigint NOT NULL DEFAULT 0"),
        (@"HospitalPaymentRefunds", @"Reason", @"varchar(300) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"SettlementAdjustmentAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentRefunds", @"SettlementFeeAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentRefunds", @"SettlementReconciledAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentRefunds", @"SettlementReconciliationNotes", @"varchar(1000) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentRefunds", @"SettlementReconciliationStatus", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Pending'"),
        (@"HospitalPaymentRefunds", @"SettlementTaxAmount", @"decimal(18,2) NULL"),
        (@"HospitalPaymentRefunds", @"Status", @"varchar(30) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Requested'"),
        (@"HospitalPaymentLinks", @"CreatedAtUtc", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalPaymentLinks", @"CreatedByUserId", @"int NULL"),
        (@"HospitalPaymentLinks", @"ExpiresAtUtc", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalPaymentLinks", @"RevokedAtUtc", @"datetime(6) NULL"),
        (@"HospitalPaymentLinks", @"TokenHash", @"varchar(64) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"HospitalPaymentDisputes", @"Amount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"HospitalPaymentDisputes", @"ClosedAt", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"CreatedAt", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"HospitalPaymentDisputes", @"Currency", @"varchar(10) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'INR'"),
        (@"HospitalPaymentDisputes", @"EvidenceDocumentIdsJson", @"longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL"),
        (@"HospitalPaymentDisputes", @"EvidenceDueBy", @"datetime(6) NULL"),
        (@"HospitalPaymentDisputes", @"GatewayDisputeId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"HospitalPaymentDisputes", @"GatewayPaymentId", @"varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT ''"),
        (@"HospitalPaymentDisputes", @"HospitalId", @"int NOT NULL DEFAULT 0"),
        (@"HospitalPaymentDisputes", @"HospitalPaymentTransactionId", @"bigint NOT NULL DEFAULT 0"),
        (@"HospitalPaymentDisputes", @"PayloadJson", @"longtext CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL"),
        (@"HospitalPaymentDisputes", @"Reason", @"varchar(300) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"HospitalPaymentDisputes", @"Status", @"varchar(40) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'Created'"),
        (@"HospitalPaymentDisputes", @"UpdatedAt", @"datetime(6) NOT NULL DEFAULT '0001-01-01 00:00:00'"),
        (@"Billings", @"InvoiceNumber", @"varchar(50) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL"),
        (@"Billings", @"CgstAmount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"Billings", @"CgstPercentage", @"decimal(5,2) NOT NULL DEFAULT 0.00"),
        (@"Billings", @"DiscountAmount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"Billings", @"IgstAmount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"Billings", @"IgstPercentage", @"decimal(5,2) NOT NULL DEFAULT 0.00"),
        (@"Billings", @"SgstAmount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"Billings", @"SgstPercentage", @"decimal(5,2) NOT NULL DEFAULT 0.00"),
        (@"Billings", @"TaxType", @"varchar(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL DEFAULT 'None'"),
        (@"Billings", @"TaxableAmount", @"decimal(18,2) NOT NULL DEFAULT 0.00"),
        (@"BillingPaymentTransactions", @"BranchId", @"int NULL"),
        (@"BillingPaymentTransactions", @"PaidAt", @"datetime(6) NULL"),
        (@"CmsGatewaySettlements", @"UnsupportedTransactionCount", @"int NOT NULL DEFAULT 0"),
        (@"CmsGatewaySettlements", @"UpdatedAtUtc", @"datetime(6) NULL"),
    };

    private static readonly (string Table, string IndexName, string Sql)[] Indexes = new[]
    {
        (@"CashfreeMerchantCredentials", @"IX_CashfreeMerchantCredentials_HospitalId", @"CREATE INDEX `IX_CashfreeMerchantCredentials_HospitalId` ON `CashfreeMerchantCredentials` (`HospitalId`)"),
        (@"CashfreeMerchantCredentials", @"IX_CashfreeMerchantCredentials_Lookup", @"CREATE INDEX `IX_CashfreeMerchantCredentials_Lookup` ON `CashfreeMerchantCredentials` (`Provider`, `MerchantType`, `HospitalId`, `Mode`, `IsActive`, `IsVerified`)"),
        (@"CashfreeMerchantCredentials", @"UX_CashfreeMerchantCredentials_Version", @"CREATE UNIQUE INDEX `UX_CashfreeMerchantCredentials_Version` ON `CashfreeMerchantCredentials` (`MerchantType`, `HospitalId`, `Mode`, `Version`)"),
        (@"HospitalChargebackAdjustments", @"IX_HospitalChargebackAdjustments_CashfreeCredentialId", @"CREATE INDEX `IX_HospitalChargebackAdjustments_CashfreeCredentialId` ON `HospitalChargebackAdjustments` (`CashfreeCredentialId`)"),
        (@"HospitalChargebackAdjustments", @"IX_HospitalChargebackAdjustments_DisputeLookup", @"CREATE INDEX `IX_HospitalChargebackAdjustments_DisputeLookup` ON `HospitalChargebackAdjustments` (`HospitalId`, `HospitalPaymentDisputeId`)"),
        (@"HospitalChargebackAdjustments", @"IX_HospitalChargebackAdjustments_HospitalGatewaySettlementId", @"CREATE INDEX `IX_HospitalChargebackAdjustments_HospitalGatewaySettlementId` ON `HospitalChargebackAdjustments` (`HospitalGatewaySettlementId`)"),
        (@"HospitalChargebackAdjustments", @"IX_HospitalChargebackAdjustments_HospitalPaymentDisputeId", @"CREATE INDEX `IX_HospitalChargebackAdjustments_HospitalPaymentDisputeId` ON `HospitalChargebackAdjustments` (`HospitalPaymentDisputeId`)"),
        (@"HospitalChargebackAdjustments", @"IX_HospitalChargebackAdjustments_HospitalPaymentTransactionId", @"CREATE INDEX `IX_HospitalChargebackAdjustments_HospitalPaymentTransactionId` ON `HospitalChargebackAdjustments` (`HospitalPaymentTransactionId`)"),
        (@"HospitalChargebackAdjustments", @"IX_HospitalChargebackAdjustments_SettlementLookup", @"CREATE INDEX `IX_HospitalChargebackAdjustments_SettlementLookup` ON `HospitalChargebackAdjustments` (`HospitalId`, `HospitalGatewaySettlementId`)"),
        (@"HospitalChargebackAdjustments", @"IX_HospitalChargebackAdjustments_StatusLookup", @"CREATE INDEX `IX_HospitalChargebackAdjustments_StatusLookup` ON `HospitalChargebackAdjustments` (`HospitalId`, `Mode`, `GatewaySettlementId`, `Status`)"),
        (@"HospitalChargebackAdjustments", @"UX_HospitalChargebackAdjustments_EventIdentity", @"CREATE UNIQUE INDEX `UX_HospitalChargebackAdjustments_EventIdentity` ON `HospitalChargebackAdjustments` (`HospitalId`, `Mode`, `GatewayEventType`, `GatewayEventId`)"),
        (@"HospitalChargebackAdjustments", @"UX_HospitalChargebackAdjustments_PostingIdempotencyKey", @"CREATE UNIQUE INDEX `UX_HospitalChargebackAdjustments_PostingIdempotencyKey` ON `HospitalChargebackAdjustments` (`PostingIdempotencyKey`)"),
        (@"HospitalPaymentDisputeActions", @"IX_HospitalPaymentDisputeActions_CashfreeCredentialId", @"CREATE INDEX `IX_HospitalPaymentDisputeActions_CashfreeCredentialId` ON `HospitalPaymentDisputeActions` (`CashfreeCredentialId`)"),
        (@"HospitalPaymentDisputeActions", @"IX_HospitalPaymentDisputeActions_DisputeRequestedAt", @"CREATE INDEX `IX_HospitalPaymentDisputeActions_DisputeRequestedAt` ON `HospitalPaymentDisputeActions` (`HospitalId`, `HospitalPaymentDisputeId`, `RequestedAtUtc`)"),
        (@"HospitalPaymentDisputeActions", @"IX_HospitalPaymentDisputeActions_DisputeStatus", @"CREATE INDEX `IX_HospitalPaymentDisputeActions_DisputeStatus` ON `HospitalPaymentDisputeActions` (`HospitalId`, `HospitalPaymentDisputeId`, `Status`)"),
        (@"HospitalPaymentDisputeActions", @"IX_HospitalPaymentDisputeActions_HospitalPaymentDisputeId", @"CREATE INDEX `IX_HospitalPaymentDisputeActions_HospitalPaymentDisputeId` ON `HospitalPaymentDisputeActions` (`HospitalPaymentDisputeId`)"),
        (@"HospitalPaymentDisputeActions", @"UX_HospitalPaymentDisputeActions_GatewayIdempotency", @"CREATE UNIQUE INDEX `UX_HospitalPaymentDisputeActions_GatewayIdempotency` ON `HospitalPaymentDisputeActions` (`GatewayIdempotencyKey`)"),
        (@"HospitalPaymentDisputeActions", @"UX_HospitalPaymentDisputeActions_Idempotency", @"CREATE UNIQUE INDEX `UX_HospitalPaymentDisputeActions_Idempotency` ON `HospitalPaymentDisputeActions` (`HospitalId`, `HospitalPaymentDisputeId`, `IdempotencyKey`)"),
        (@"HospitalPaymentLinks", @"IX_HospitalPaymentLinks_GatewayPaymentId", @"CREATE INDEX `IX_HospitalPaymentLinks_GatewayPaymentId` ON `HospitalPaymentLinks` (`GatewayPaymentId`)"),
        (@"HospitalPaymentLinks", @"IX_HospitalPaymentLinks_GatewayOrderId", @"CREATE INDEX `IX_HospitalPaymentLinks_GatewayOrderId` ON `HospitalPaymentLinks` (`GatewayOrderId`)"),
        (@"CmsSubscriptionPaymentAttempts", @"UX_CmsSubscriptionPaymentAttempts_GatewayOrderId", @"CREATE UNIQUE INDEX `UX_CmsSubscriptionPaymentAttempts_GatewayOrderId` ON `CmsSubscriptionPaymentAttempts` (`GatewayOrderId`)"),
        (@"CmsSubscriptionPaymentAttempts", @"UX_CmsSubscriptionPaymentAttempts_GatewayPaymentId", @"CREATE UNIQUE INDEX `UX_CmsSubscriptionPaymentAttempts_GatewayPaymentId` ON `CmsSubscriptionPaymentAttempts` (`GatewayPaymentId`)"),
        (@"CmsSubscriptionPaymentAttempts", @"IX_CmsSubscriptionPaymentAttempts_PurchaseAttempt", @"CREATE INDEX `IX_CmsSubscriptionPaymentAttempts_PurchaseAttempt` ON `CmsSubscriptionPaymentAttempts` (`SubscriptionPurchaseId`, `AttemptNumber`)"),
    };

    /// <summary>
    /// Applies any missing Cashfree tables, columns, indexes, and records
    /// the EF migration history row on MySQL databases.
    /// </summary>
    public static async Task EnsureCashfreeSchemaAsync(
        AppDbContext context,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        if (!context.Database.IsMySql())
        {
            return;
        }

        await EnsureCashfreeSchemaAsync(context.Database.GetDbConnection(), logger, cancellationToken);
    }

    public static async Task EnsureCashfreeSchemaAsync(
        DbConnection connection,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            var existingTables = await LoadExistingTablesAsync(connection, cancellationToken);
            if (!existingTables.Contains("Hospitals"))
            {
                return;
            }

            var appliedChanges = 0;

            foreach (var (table, sql) in Tables)
            {
                if (!existingTables.Contains(table))
                {
                    await ExecuteNonQueryAsync(connection, sql, cancellationToken);
                    existingTables.Add(table);
                    appliedChanges++;
                }
            }

            var existingColumns = await LoadExistingColumnsAsync(connection, cancellationToken);
            var existingIndexes = await LoadExistingIndexesAsync(connection, cancellationToken);

            foreach (var group in Columns.GroupBy(c => c.Table, StringComparer.OrdinalIgnoreCase))
            {
                if (!existingTables.Contains(group.Key))
                {
                    continue;
                }

                var missing = group
                    .Where(c => !existingColumns.Contains((c.Table, c.Column)))
                    .ToList();

                if (missing.Count == 0)
                {
                    continue;
                }

                // Apply in modest batches so MySQL packets remain compact and predictable.
                const int batchSize = 20;
                for (var i = 0; i < missing.Count; i += batchSize)
                {
                    var batch = missing.Skip(i).Take(batchSize).ToList();
                    var addClauses = string.Join(", ", batch.Select(b => $"ADD COLUMN `{b.Column}` {b.Definition}"));
                    var alterSql = $"ALTER TABLE `{group.Key}` {addClauses}";
                    await ExecuteNonQueryAsync(connection, alterSql, cancellationToken);
                    appliedChanges += batch.Count;
                }
            }

            appliedChanges += await EnsureNullableColumnsAsync(connection, existingTables, cancellationToken);
            appliedChanges += await EnsureMissingColumnDefaultsAsync(connection, existingTables, cancellationToken);

            foreach (var (table, indexName, sql) in Indexes)
            {
                if (existingTables.Contains(table) && !existingIndexes.Contains((table, indexName)))
                {
                    await ExecuteNonQueryAsync(connection, sql, cancellationToken);
                    existingIndexes.Add((table, indexName));
                    appliedChanges++;
                }
            }

            appliedChanges += await EnsureSafeHospitalPaymentIndexesAndConstraintsAsync(
                connection,
                existingTables,
                existingIndexes,
                logger,
                cancellationToken);

            await EnsureSubscriptionPaymentAttemptBackfillAsync(
                connection,
                existingTables,
                cancellationToken);

            await EnsureMigrationRecordedAsync(
                connection,
                existingTables,
                existingIndexes,
                cancellationToken);

            if (appliedChanges > 0)
            {
                logger.LogInformation("Applied {Count} missing MySQL Cashfree schema change(s).", appliedChanges);
            }
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task<HashSet<string>> LoadExistingTablesAsync(DbConnection connection, CancellationToken ct)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = DATABASE()";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(reader.GetString(0));
        }
        return result;
    }

    private static async Task<HashSet<(string Table, string Column)>> LoadExistingColumnsAsync(DbConnection connection, CancellationToken ct)
    {
        var result = new HashSet<(string, string)>(ValueTupleComparer.OrdinalIgnoreCase);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE()";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add((reader.GetString(0), reader.GetString(1)));
        }
        return result;
    }

    private static async Task<int> EnsureNullableColumnsAsync(
        DbConnection connection,
        HashSet<string> existingTables,
        CancellationToken ct)
    {
        var targets = new (string Table, string Column, string NullableDefinition)[]
        {
            ("HospitalPaymentOrders", "RazorpayCredentialId", "int NULL"),
            ("HospitalPaymentQrs", "RazorpayCredentialId", "int NULL"),
            ("PatientAppointmentPayments", "RazorpayCredentialId", "int NULL"),
            ("SubscriptionPurchases", "RazorpayCredentialId", "int NULL"),
        };

        var nonNullable = new HashSet<(string Table, string Column)>(ValueTupleComparer.OrdinalIgnoreCase);
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND IS_NULLABLE = 'NO'";
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                nonNullable.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var changes = 0;
        foreach (var (table, column, nullableDefinition) in targets)
        {
            if (existingTables.Contains(table) && nonNullable.Contains((table, column)))
            {
                await ExecuteNonQueryAsync(
                    connection,
                    $"ALTER TABLE `{table}` MODIFY COLUMN `{column}` {nullableDefinition}",
                    ct);
                changes++;
            }
        }
        return changes;
    }

    // Databases imported from CMSDB_MySQL_Converted.sql omit some NOT NULL
    // column DEFAULT clauses that EF Core relies on when omitting sentinel values
    // (for example, Users.EmailVerified = true). Restore them idempotently.
    private static async Task<int> EnsureMissingColumnDefaultsAsync(
        DbConnection connection,
        HashSet<string> existingTables,
        CancellationToken ct)
    {
        var targets = new (string Table, string Column, string DefaultSql)[]
        {
            ("Users", "EmailVerified", "1"),
            ("OtpVerifications", "Purpose", "'PasswordReset'"),
            ("Medicines", "RequiresPrescription", "1"),
            ("SubscriptionPlans", "PlanType", "'Basic'"),
            ("SubscriptionPlans", "MaxBranches", "1"),
            ("SubscriptionPlans", "DailyAppointmentLimit", "20"),
            ("SubscriptionPurchases", "PurchaseType", "'Initial'"),
            ("SubscriptionPurchases", "PurchasedMaxBranches", "1"),
            ("SubscriptionPurchases", "PurchasedDailyAppointmentLimit", "20"),
            ("SubscriptionPurchases", "PaymentAttemptCount", "0"),
            ("ClinicSubscriptions", "PurchasedMaxBranches", "1"),
            ("ClinicSubscriptions", "PurchasedDailyAppointmentLimit", "20"),
            ("Billings", "TaxType", "'None'"),
            ("CashfreeMerchantCredentials", "Version", "1"),
            ("CashfreeMerchantCredentials", "IsActive", "0"),
            ("CashfreeMerchantCredentials", "IsVerified", "0"),
            ("CmsOwnerMerchantSettings", "KycStatus", "'NotStarted'"),
            ("HospitalMerchantSettings", "KycStatus", "'NotStarted'"),
            ("HospitalPaymentTransactions", "PaymentSource", "'Order'"),
            ("HospitalPaymentTransactions", "SettlementReconciliationStatus", "'Pending'"),
            ("HospitalPaymentRefunds", "SettlementReconciliationStatus", "'Pending'"),
            ("HospitalSettlementRecords", "ReconciliationStatus", "'Pending'"),
            ("HospitalSettlementRecords", "Mode", "'Test'"),
            ("HospitalSettlementRecords", "Currency", "'INR'"),
            ("HospitalSettlementRecords", "ReconciliationAttemptCount", "0"),
            ("HospitalSettlementRecords", "RequiresManualReview", "0"),
            ("HospitalGatewaySettlements", "ReconciliationStatus", "'Pending'"),
            ("HospitalGatewaySettlements", "MatchedPaymentCount", "0"),
            ("HospitalGatewaySettlements", "MatchedRefundCount", "0"),
            ("HospitalGatewaySettlements", "UnmatchedTransactionCount", "0"),
            ("HospitalGatewaySettlements", "ReconciliationAttemptCount", "0"),
            ("HospitalGatewaySettlements", "RequiresManualReview", "0"),
            ("HospitalGatewaySettlements", "GatewayTransactionCount", "0"),
            ("HospitalGatewaySettlements", "UnmatchedGatewayTransactionCount", "0"),
            ("HospitalGatewaySettlements", "UnmatchedLocalTransactionCount", "0"),
        };

        var missingDefaults = new HashSet<(string Table, string Column)>(ValueTupleComparer.OrdinalIgnoreCase);
        using (var cmd = connection.CreateCommand())
        {
            // MySQL rejects literal DEFAULT clauses on BLOB, TEXT, GEOMETRY, and JSON columns (Error 1101).
            cmd.CommandText = @"
                SELECT TABLE_NAME, COLUMN_NAME
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                  AND IS_NULLABLE = 'NO'
                  AND COLUMN_DEFAULT IS NULL
                  AND DATA_TYPE NOT IN ('tinytext', 'text', 'mediumtext', 'longtext', 'tinyblob', 'blob', 'mediumblob', 'longblob', 'geometry', 'json')";
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                missingDefaults.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var changes = 0;
        foreach (var (table, column, defaultSql) in targets)
        {
            if (existingTables.Contains(table) && missingDefaults.Contains((table, column)))
            {
                await ExecuteNonQueryAsync(
                    connection,
                    $"ALTER TABLE `{table}` ALTER COLUMN `{column}` SET DEFAULT {defaultSql}",
                    ct);
                changes++;
            }
        }
        return changes;
    }

    private static async Task<int> EnsureSafeHospitalPaymentIndexesAndConstraintsAsync(
        DbConnection connection,
        HashSet<string> existingTables,
        HashSet<(string Table, string Index)> existingIndexes,
        ILogger logger,
        CancellationToken ct)
    {
        var changes = 0;

        if (existingTables.Contains("BillingPaymentTransactions"))
        {
            var hasUnfilteredUniqueRef = false;
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM INFORMATION_SCHEMA.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'BillingPaymentTransactions' AND INDEX_NAME = 'UX_BillingPaymentTransactions_RazorpayReference' AND NON_UNIQUE = 0";
                hasUnfilteredUniqueRef = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) > 0;
            }

            if (hasUnfilteredUniqueRef)
            {
                await ExecuteNonQueryAsync(
                    connection,
                    "ALTER TABLE `BillingPaymentTransactions` DROP INDEX `UX_BillingPaymentTransactions_RazorpayReference`",
                    ct);
                existingIndexes.Remove(("BillingPaymentTransactions", "UX_BillingPaymentTransactions_RazorpayReference"));
                changes++;
                logger.LogInformation("Dropped unfiltered UX_BillingPaymentTransactions_RazorpayReference index so manual cash notes do not collide.");
            }

            if (!existingIndexes.Contains(("BillingPaymentTransactions", "IX_BillingPaymentTransactions_ReferenceNumber")))
            {
                await ExecuteNonQueryAsync(
                    connection,
                    "CREATE INDEX `IX_BillingPaymentTransactions_ReferenceNumber` ON `BillingPaymentTransactions` (`ReferenceNumber`)",
                    ct);
                existingIndexes.Add(("BillingPaymentTransactions", "IX_BillingPaymentTransactions_ReferenceNumber"));
                changes++;
            }
        }

        if (existingTables.Contains("HospitalPaymentOrders"))
        {
            if (!existingIndexes.Contains(("HospitalPaymentOrders", "IX_HospitalPaymentOrders_LocalOrderId")))
            {
                using var dupCmd = connection.CreateCommand();
                dupCmd.CommandText = "SELECT 1 FROM `HospitalPaymentOrders` GROUP BY `LocalOrderId` HAVING COUNT(*) > 1 LIMIT 1";
                if (await dupCmd.ExecuteScalarAsync(ct) == null)
                {
                    await ExecuteNonQueryAsync(
                        connection,
                        "CREATE UNIQUE INDEX `IX_HospitalPaymentOrders_LocalOrderId` ON `HospitalPaymentOrders` (`LocalOrderId`)",
                        ct);
                    existingIndexes.Add(("HospitalPaymentOrders", "IX_HospitalPaymentOrders_LocalOrderId"));
                    changes++;
                }
            }

            if (!existingIndexes.Contains(("HospitalPaymentOrders", "IX_HospitalPaymentOrders_GatewayOrderId")))
            {
                using var dupCmd = connection.CreateCommand();
                dupCmd.CommandText = "SELECT 1 FROM `HospitalPaymentOrders` WHERE `GatewayOrderId` IS NOT NULL GROUP BY `GatewayOrderId` HAVING COUNT(*) > 1 LIMIT 1";
                if (await dupCmd.ExecuteScalarAsync(ct) == null)
                {
                    await ExecuteNonQueryAsync(
                        connection,
                        "CREATE UNIQUE INDEX `IX_HospitalPaymentOrders_GatewayOrderId` ON `HospitalPaymentOrders` (`GatewayOrderId`)",
                        ct);
                    existingIndexes.Add(("HospitalPaymentOrders", "IX_HospitalPaymentOrders_GatewayOrderId"));
                    changes++;
                }
            }

            if (!existingIndexes.Contains(("HospitalPaymentOrders", "IX_HospitalPaymentOrders_HospitalId_IdempotencyKey")))
            {
                using var dupCmd = connection.CreateCommand();
                dupCmd.CommandText = "SELECT 1 FROM `HospitalPaymentOrders` WHERE `IdempotencyKey` IS NOT NULL GROUP BY `HospitalId`, `IdempotencyKey` HAVING COUNT(*) > 1 LIMIT 1";
                if (await dupCmd.ExecuteScalarAsync(ct) == null)
                {
                    await ExecuteNonQueryAsync(
                        connection,
                        "CREATE UNIQUE INDEX `IX_HospitalPaymentOrders_HospitalId_IdempotencyKey` ON `HospitalPaymentOrders` (`HospitalId`, `IdempotencyKey`)",
                        ct);
                    existingIndexes.Add(("HospitalPaymentOrders", "IX_HospitalPaymentOrders_HospitalId_IdempotencyKey"));
                    changes++;
                }
            }
        }

        return changes;
    }

    private static async Task<HashSet<(string Table, string Index)>> LoadExistingIndexesAsync(DbConnection connection, CancellationToken ct)
    {
        var result = new HashSet<(string, string)>(ValueTupleComparer.OrdinalIgnoreCase);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT TABLE_NAME, INDEX_NAME FROM INFORMATION_SCHEMA.STATISTICS WHERE TABLE_SCHEMA = DATABASE()";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add((reader.GetString(0), reader.GetString(1)));
        }
        return result;
    }

    private static async Task EnsureSubscriptionPaymentAttemptBackfillAsync(
        DbConnection connection,
        HashSet<string> existingTables,
        CancellationToken ct)
    {
        if (!existingTables.Contains("CmsSubscriptionPaymentAttempts") ||
            !existingTables.Contains("SubscriptionPurchases"))
        {
            return;
        }

        const string backfillSql = @"
INSERT IGNORE INTO `CmsSubscriptionPaymentAttempts`
    (`SubscriptionPurchaseId`, `HospitalId`, `AdminUserId`, `AttemptNumber`, `GatewayMode`, `CashfreeCredentialId`,
     `GatewayOrderId`, `PaymentIdempotencyKey`, `CfOrderId`, `PaymentSessionId`, `Amount`, `Currency`, `Status`,
     `GatewayOrderStatus`, `GatewayPaymentId`, `IsGatewayPaymentVerified`, `GatewayVerifiedAtUtc`, `PaidAtUtc`,
     `Notes`, `CreatedAtUtc`, `UpdatedAtUtc`)
SELECT
    sp.`Id`,
    sp.`HospitalId`,
    sp.`AdminUserId`,
    GREATEST(COALESCE(sp.`PaymentAttemptCount`, 1), 1),
    sp.`GatewayMode`,
    sp.`CashfreeCredentialId`,
    sp.`GatewayOrderId`,
    IFNULL(sp.`PaymentIdempotencyKey`, CONVERT(UUID() USING ascii)),
    sp.`CfOrderId`,
    sp.`PaymentSessionId`,
    sp.`Amount`,
    'INR',
    CASE
        WHEN sp.`PaymentStatus` = 'Paid' THEN 'Paid'
        WHEN sp.`PaymentStatus` = 'Failed' THEN 'Failed'
        ELSE 'Pending'
    END,
    CASE WHEN sp.`PaymentStatus` = 'Paid' THEN 'PAID' ELSE NULL END,
    sp.`GatewayPaymentId`,
    sp.`IsGatewayPaymentVerified`,
    sp.`GatewayVerifiedAt`,
    sp.`PaidAt`,
    'Backfilled from SubscriptionPurchases',
    COALESCE(sp.`LastPaymentAttemptAt`, sp.`CreatedAt`),
    UTC_TIMESTAMP(6)
FROM `SubscriptionPurchases` sp
WHERE sp.`GatewayOrderId` IS NOT NULL
  AND sp.`GatewayOrderId` <> ''
  AND sp.`GatewayMode` IN ('Test', 'Live')
  AND sp.`CashfreeCredentialId` IS NOT NULL
  AND sp.`CashfreeCredentialId` > 0
  AND sp.`RazorpayCredentialId` IS NULL
  AND NOT EXISTS (
      SELECT 1 FROM `CmsSubscriptionPaymentAttempts` a
      WHERE a.`GatewayOrderId` = sp.`GatewayOrderId`
         OR (sp.`GatewayPaymentId` IS NOT NULL AND sp.`GatewayPaymentId` <> '' AND a.`GatewayPaymentId` = sp.`GatewayPaymentId`)
  );";
        await ExecuteNonQueryAsync(connection, backfillSql, ct);
    }

    private static async Task EnsureMigrationRecordedAsync(
        DbConnection connection,
        HashSet<string> existingTables,
        HashSet<(string Table, string Index)> existingIndexes,
        CancellationToken ct)
    {
        const string createHistorySql = @"
            CREATE TABLE IF NOT EXISTS `__EFMigrationsHistory` (
                `MigrationId` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
                `ProductVersion` varchar(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,
                CONSTRAINT `PK___EFMigrationsHistory` PRIMARY KEY (`MigrationId`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;";
        await ExecuteNonQueryAsync(connection, createHistorySql, ct);

        await EnsureMigrationIdAsync(connection, CashfreeMigrationId, ct);

        if (existingTables.Contains("CmsSubscriptionPaymentAttempts") &&
            existingIndexes.Contains(("CmsSubscriptionPaymentAttempts", "UX_CmsSubscriptionPaymentAttempts_GatewayOrderId")) &&
            existingIndexes.Contains(("CmsSubscriptionPaymentAttempts", "UX_CmsSubscriptionPaymentAttempts_GatewayPaymentId")) &&
            existingIndexes.Contains(("CmsSubscriptionPaymentAttempts", "IX_CmsSubscriptionPaymentAttempts_PurchaseAttempt")))
        {
            await EnsureMigrationIdAsync(connection, SubscriptionHistoryMigrationId, ct);
        }
    }

    private static async Task EnsureMigrationIdAsync(DbConnection connection, string migrationId, CancellationToken ct)
    {
        using var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM `__EFMigrationsHistory` WHERE `MigrationId` = @id";
        var idParam = checkCmd.CreateParameter();
        idParam.ParameterName = "@id";
        idParam.Value = migrationId;
        checkCmd.Parameters.Add(idParam);

        var count = Convert.ToInt32(await checkCmd.ExecuteScalarAsync(ct));
        if (count == 0)
        {
            using var insertCmd = connection.CreateCommand();
            insertCmd.CommandText = "INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`) VALUES (@id, @ver)";
            var p1 = insertCmd.CreateParameter();
            p1.ParameterName = "@id";
            p1.Value = migrationId;
            var p2 = insertCmd.CreateParameter();
            p2.ParameterName = "@ver";
            p2.Value = MigrationProductVersion;
            insertCmd.Parameters.Add(p1);
            insertCmd.Parameters.Add(p2);
            await insertCmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task ExecuteNonQueryAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 120;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private sealed class ValueTupleComparer : IEqualityComparer<(string, string)>
    {
        public static readonly ValueTupleComparer OrdinalIgnoreCase = new();
        public bool Equals((string, string) x, (string, string) y) =>
            string.Equals(x.Item1, y.Item1, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Item2, y.Item2, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string, string) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item1),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Item2));
    }
}
