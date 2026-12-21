-- Idempotent standalone MySQL script for:
--   EF migration 20261221060936_AddCmsSubscriptionPaymentAttempts
--   Creates CmsSubscriptionPaymentAttempts with FK_CmsSubPaymentAttempts_SubscriptionPurchases (43 chars <= 64),
--   adds lookup and unique indexes, aligns HospitalPaymentLinks/BillingPaymentTransactions indexes,
--   and non-destructively backfills existing Cashfree SubscriptionPurchases rows.
--
-- IMPORTANT: Take a verified database backup (mysqldump --single-transaction) and validate in staging first.

CREATE TABLE IF NOT EXISTS `CmsSubscriptionPaymentAttempts` (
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
    CONSTRAINT `FK_CmsSubPaymentAttempts_SubscriptionPurchases`
        FOREIGN KEY (`SubscriptionPurchaseId`) REFERENCES `SubscriptionPurchases` (`Id`) ON DELETE RESTRICT
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

DROP PROCEDURE IF EXISTS `__cms_apply_20261221060936`;
DELIMITER $$
CREATE PROCEDURE `__cms_apply_20261221060936`()
BEGIN
    IF EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE()
          AND TABLE_NAME = 'BillingPaymentTransactions'
          AND INDEX_NAME = 'UX_BillingPaymentTransactions_RazorpayReference'
          AND NON_UNIQUE = 0
    ) THEN
        ALTER TABLE `BillingPaymentTransactions` DROP INDEX `UX_BillingPaymentTransactions_RazorpayReference`;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'BillingPaymentTransactions' AND INDEX_NAME = 'IX_BillingPaymentTransactions_ReferenceNumber'
    ) THEN
        CREATE INDEX `IX_BillingPaymentTransactions_ReferenceNumber` ON `BillingPaymentTransactions` (`ReferenceNumber`);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'HospitalPaymentLinks' AND INDEX_NAME = 'IX_HospitalPaymentLinks_GatewayPaymentId'
    ) THEN
        CREATE INDEX `IX_HospitalPaymentLinks_GatewayPaymentId` ON `HospitalPaymentLinks` (`GatewayPaymentId`);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'HospitalPaymentLinks' AND INDEX_NAME = 'IX_HospitalPaymentLinks_GatewayOrderId'
    ) THEN
        CREATE INDEX `IX_HospitalPaymentLinks_GatewayOrderId` ON `HospitalPaymentLinks` (`GatewayOrderId`);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'CmsSubscriptionPaymentAttempts' AND INDEX_NAME = 'IX_CmsSubscriptionPaymentAttempts_PurchaseAttempt'
    ) THEN
        CREATE INDEX `IX_CmsSubscriptionPaymentAttempts_PurchaseAttempt` ON `CmsSubscriptionPaymentAttempts` (`SubscriptionPurchaseId`, `AttemptNumber`);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'CmsSubscriptionPaymentAttempts' AND INDEX_NAME = 'UX_CmsSubscriptionPaymentAttempts_GatewayOrderId'
    ) THEN
        CREATE UNIQUE INDEX `UX_CmsSubscriptionPaymentAttempts_GatewayOrderId` ON `CmsSubscriptionPaymentAttempts` (`GatewayOrderId`);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM INFORMATION_SCHEMA.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'CmsSubscriptionPaymentAttempts' AND INDEX_NAME = 'UX_CmsSubscriptionPaymentAttempts_GatewayPaymentId'
    ) THEN
        CREATE UNIQUE INDEX `UX_CmsSubscriptionPaymentAttempts_GatewayPaymentId` ON `CmsSubscriptionPaymentAttempts` (`GatewayPaymentId`);
    END IF;
END$$
DELIMITER ;

CALL `__cms_apply_20261221060936`();
DROP PROCEDURE IF EXISTS `__cms_apply_20261221060936`;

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
  );

INSERT IGNORE INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261221060936_AddCmsSubscriptionPaymentAttempts', '8.0.26');
