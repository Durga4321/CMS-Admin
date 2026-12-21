using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuthDemo.Migrations
{
    /// <inheritdoc />
    public partial class AddCmsSubscriptionPaymentAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            if (ActiveProvider.Contains("MySql", StringComparison.OrdinalIgnoreCase))
            {
                migrationBuilder.Sql(@"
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
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;");

                migrationBuilder.Sql("DROP PROCEDURE IF EXISTS `__cms_apply_20261221060936`;");

                migrationBuilder.Sql(@"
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
END;");

                migrationBuilder.Sql("CALL `__cms_apply_20261221060936`();");
                migrationBuilder.Sql("DROP PROCEDURE IF EXISTS `__cms_apply_20261221060936`;");

                migrationBuilder.Sql(@"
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
  );");

                return;
            }
            else
            {
                migrationBuilder.DropIndex(
                    name: "UX_BillingPaymentTransactions_RazorpayReference",
                    table: "BillingPaymentTransactions");

                migrationBuilder.CreateTable(
                    name: "CmsSubscriptionPaymentAttempts",
                    columns: table => new
                    {
                        Id = table.Column<long>(type: "bigint", nullable: false)
                            .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                        SubscriptionPurchaseId = table.Column<int>(type: "int", nullable: false),
                        HospitalId = table.Column<int>(type: "int", nullable: true),
                        AdminUserId = table.Column<int>(type: "int", nullable: true),
                        AttemptNumber = table.Column<int>(type: "int", nullable: false),
                        GatewayMode = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        CashfreeCredentialId = table.Column<int>(type: "int", nullable: false),
                        GatewayOrderId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false)
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        PaymentIdempotencyKey = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                        CfOrderId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true)
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        PaymentSessionId = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: true)
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                        Currency = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false, defaultValue: "INR")
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        Status = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false, defaultValue: "Pending")
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        GatewayOrderStatus = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: true)
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        GatewayPaymentId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true)
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        IsGatewayPaymentVerified = table.Column<bool>(type: "tinyint(1)", nullable: false),
                        GatewayVerifiedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                        PaidAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                        TerminatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                        SupersededAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                        ReplacedByGatewayOrderId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true)
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        Notes = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                            .Annotation("MySql:CharSet", "utf8mb4"),
                        CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                        UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                    },
                    constraints: table =>
                    {
                        table.PrimaryKey("PK_CmsSubscriptionPaymentAttempts", x => x.Id);
                        table.ForeignKey(
                            name: "FK_CmsSubPaymentAttempts_SubscriptionPurchases",
                            column: x => x.SubscriptionPurchaseId,
                            principalTable: "SubscriptionPurchases",
                            principalColumn: "Id",
                            onDelete: ReferentialAction.Restrict);
                    })
                    .Annotation("MySql:CharSet", "utf8mb4");

                migrationBuilder.CreateIndex(
                    name: "IX_BillingPaymentTransactions_ReferenceNumber",
                    table: "BillingPaymentTransactions",
                    column: "ReferenceNumber");

                migrationBuilder.CreateIndex(
                    name: "IX_CmsSubscriptionPaymentAttempts_PurchaseAttempt",
                    table: "CmsSubscriptionPaymentAttempts",
                    columns: new[] { "SubscriptionPurchaseId", "AttemptNumber" });

                migrationBuilder.CreateIndex(
                    name: "UX_CmsSubscriptionPaymentAttempts_GatewayOrderId",
                    table: "CmsSubscriptionPaymentAttempts",
                    column: "GatewayOrderId",
                    unique: true);

                migrationBuilder.CreateIndex(
                    name: "UX_CmsSubscriptionPaymentAttempts_GatewayPaymentId",
                    table: "CmsSubscriptionPaymentAttempts",
                    column: "GatewayPaymentId",
                    unique: true);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CmsSubscriptionPaymentAttempts");

            migrationBuilder.DropIndex(
                name: "IX_BillingPaymentTransactions_ReferenceNumber",
                table: "BillingPaymentTransactions");

            migrationBuilder.CreateIndex(
                name: "UX_BillingPaymentTransactions_RazorpayReference",
                table: "BillingPaymentTransactions",
                column: "ReferenceNumber",
                unique: true);
        }
    }
}
