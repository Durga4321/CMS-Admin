using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AuthDemo.Migrations
{
    /// <inheritdoc />
    public partial class AddCashfreePaymentEntities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "SubscriptionPurchases",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CfOrderId",
                table: "SubscriptionPurchases",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "PaymentIdempotencyKey",
                table: "SubscriptionPurchases",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "PaymentSessionId",
                table: "SubscriptionPurchases",
                type: "varchar(2048)",
                maxLength: 2048,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");


            migrationBuilder.AddColumn<bool>(
                name: "AllocationCompleted",
                table: "PatientAppointmentPayments",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "AllocationCompletedAtUtc",
                table: "PatientAppointmentPayments",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BillingId",
                table: "PatientAppointmentPayments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "PatientAppointmentPayments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "PatientAppointmentPayments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CfOrderId",
                table: "PatientAppointmentPayments",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "GatewayIdempotencyKey",
                table: "PatientAppointmentPayments",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "GatewayOrderId",
                table: "PatientAppointmentPayments",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayPaymentId",
                table: "PatientAppointmentPayments",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "GatewayPaymentVerified",
                table: "PatientAppointmentPayments",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayPaymentVerifiedAtUtc",
                table: "PatientAppointmentPayments",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayStatus",
                table: "PatientAppointmentPayments",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "HospitalLocalOrderId",
                table: "PatientAppointmentPayments",
                type: "varchar(80)",
                maxLength: 80,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentTransactionId",
                table: "PatientAppointmentPayments",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastErrorCode",
                table: "PatientAppointmentPayments",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastErrorMessage",
                table: "PatientAppointmentPayments",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastVerificationAttemptAtUtc",
                table: "PatientAppointmentPayments",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "MerchantIdentityVerified",
                table: "PatientAppointmentPayments",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "MerchantIdentityVerifiedAtUtc",
                table: "PatientAppointmentPayments",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextVerificationAttemptAtUtc",
                table: "PatientAppointmentPayments",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "PatientAppointmentPayments",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ProviderMerchantAccountId",
                table: "PatientAppointmentPayments",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "RequestFingerprint",
                table: "PatientAppointmentPayments",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "RequiresManualReview",
                table: "PatientAppointmentPayments",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RetryDisabled",
                table: "PatientAppointmentPayments",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNotes",
                table: "PatientAppointmentPayments",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "RowVersion",
                table: "PatientAppointmentPayments",
                type: "timestamp(6)",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "PatientAppointmentPayments",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VerificationAttemptCount",
                table: "PatientAppointmentPayments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "VerifiedPaymentAmount",
                table: "PatientAppointmentPayments",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);


            migrationBuilder.AddColumn<decimal>(
                name: "Amount",
                table: "HospitalPaymentWebhookEvents",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApiVersion",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "BillingId",
                table: "HospitalPaymentWebhookEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "HospitalPaymentWebhookEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentWebhookEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CfLinkId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "CfOrderId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "CfRefundId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "DeduplicationKey",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "DuplicateDeliveryCount",
                table: "HospitalPaymentWebhookEvents",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "EventCategory",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(50)",
                maxLength: 50,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "FinancialImpactApplied",
                table: "HospitalPaymentWebhookEvents",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinancialImpactAppliedAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayChargebackId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayDisputeId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayEventAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayLinkId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayPaymentId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayQrId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayRefundId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewaySettlementId",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayStatus",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "GatewayVerified",
                table: "HospitalPaymentWebhookEvents",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayVerifiedAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentDisputeId",
                table: "HospitalPaymentWebhookEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentLinkId",
                table: "HospitalPaymentWebhookEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentOrderId",
                table: "HospitalPaymentWebhookEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentQrId",
                table: "HospitalPaymentWebhookEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentRefundId",
                table: "HospitalPaymentWebhookEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentTransactionId",
                table: "HospitalPaymentWebhookEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HospitalSettlementRecordId",
                table: "HospitalPaymentWebhookEvents",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastDuplicateReceivedAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastErrorAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastErrorCode",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastProcessingAttemptAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReceivedAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReconciliationAttemptAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastRetryAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextRetryAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayloadHash",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "PayloadSanitized",
                table: "HospitalPaymentWebhookEvents",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "ProcessingAttemptCount",
                table: "HospitalPaymentWebhookEvents",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProcessingLeaseExpiresAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProcessingStartedAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ProcessingToken",
                table: "HospitalPaymentWebhookEvents",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReconciledAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReconciliationNotes",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "RequiresManualReview",
                table: "HospitalPaymentWebhookEvents",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "RetryCount",
                table: "HospitalPaymentWebhookEvents",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "RetryDisabled",
                table: "HospitalPaymentWebhookEvents",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNotes",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewedByUserId",
                table: "HospitalPaymentWebhookEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SignatureVerified",
                table: "HospitalPaymentWebhookEvents",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "SignatureVerifiedAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "HospitalPaymentWebhookEvents",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WebhookTimestamp",
                table: "HospitalPaymentWebhookEvents",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");


            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentRefunds",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CfRefundId",
                table: "HospitalPaymentRefunds",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "HospitalPaymentRefunds",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "FailureCode",
                table: "HospitalPaymentRefunds",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "HospitalPaymentRefunds",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<Guid>(
                name: "GatewayIdempotencyKey",
                table: "HospitalPaymentRefunds",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "GatewayOrderId",
                table: "HospitalPaymentRefunds",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayPaymentId",
                table: "HospitalPaymentRefunds",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayRequestedAtUtc",
                table: "HospitalPaymentRefunds",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayStatus",
                table: "HospitalPaymentRefunds",
                type: "varchar(50)",
                maxLength: 50,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "HospitalPaymentRefunds",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayCheckAtUtc",
                table: "HospitalPaymentRefunds",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastRefundReconciliationAttemptAtUtc",
                table: "HospitalPaymentRefunds",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                table: "HospitalPaymentRefunds",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "HospitalPaymentRefunds",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "RefundReconciliationAttemptCount",
                table: "HospitalPaymentRefunds",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "RefundReconciliationNotes",
                table: "HospitalPaymentRefunds",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "RefundRequiresManualReview",
                table: "HospitalPaymentRefunds",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "RequestedByUserId",
                table: "HospitalPaymentRefunds",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "HospitalPaymentRefunds",
                type: "datetime(6)",
                nullable: true);


            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentOrders",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CfOrderId",
                table: "HospitalPaymentOrders",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "PaymentSessionId",
                table: "HospitalPaymentOrders",
                type: "varchar(2048)",
                maxLength: 2048,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");


            migrationBuilder.AddColumn<decimal>(
                name: "Amount",
                table: "HospitalPaymentLinks",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "HospitalPaymentLinks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentLinks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CfLinkId",
                table: "HospitalPaymentLinks",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "HospitalPaymentLinks",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "FailureCode",
                table: "HospitalPaymentLinks",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "HospitalPaymentLinks",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayCancelledAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayCreatedAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayExpiresAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GatewayIdempotencyKey",
                table: "HospitalPaymentLinks",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<string>(
                name: "GatewayLinkId",
                table: "HospitalPaymentLinks",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayOrderId",
                table: "HospitalPaymentLinks",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayPaymentId",
                table: "HospitalPaymentLinks",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayPaymentLinkUrl",
                table: "HospitalPaymentLinks",
                type: "varchar(2048)",
                maxLength: 2048,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayRequestedAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayStatus",
                table: "HospitalPaymentLinks",
                type: "varchar(50)",
                maxLength: 50,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentOrderId",
                table: "HospitalPaymentLinks",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentTransactionId",
                table: "HospitalPaymentLinks",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "HospitalPaymentLinks",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayCheckAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReconciliationAttemptAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                table: "HospitalPaymentLinks",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "PaidAmount",
                table: "HospitalPaymentLinks",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PatientId",
                table: "HospitalPaymentLinks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "HospitalPaymentLinks",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Purpose",
                table: "HospitalPaymentLinks",
                type: "varchar(300)",
                maxLength: 300,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReconciledAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReconciliationAttemptCount",
                table: "HospitalPaymentLinks",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ReconciliationNotes",
                table: "HospitalPaymentLinks",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "RequiresManualReview",
                table: "HospitalPaymentLinks",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "RevocationReason",
                table: "HospitalPaymentLinks",
                type: "varchar(300)",
                maxLength: 300,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "RevokedByUserId",
                table: "HospitalPaymentLinks",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "HospitalPaymentLinks",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "HospitalPaymentLinks",
                type: "datetime(6)",
                nullable: true);


            migrationBuilder.AddColumn<string>(
                name: "AcceptanceReason",
                table: "HospitalPaymentDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "AcceptedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AcceptedByUserId",
                table: "HospitalPaymentDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BillingId",
                table: "HospitalPaymentDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "HospitalPaymentDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ChargebackAmount",
                table: "HospitalPaymentDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContestReason",
                table: "HospitalPaymentDisputes",
                type: "varchar(2000)",
                maxLength: 2000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ContestedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ContestedByUserId",
                table: "HospitalPaymentDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DisputeFeeAmount",
                table: "HospitalPaymentDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisputeStage",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "DisputeTaxAmount",
                table: "HospitalPaymentDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DisputeType",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "EvidenceNotes",
                table: "HospitalPaymentDisputes",
                type: "varchar(2000)",
                maxLength: 2000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "EvidenceSubmissionStatus",
                table: "HospitalPaymentDisputes",
                type: "varchar(40)",
                maxLength: 40,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "EvidenceSubmissionVerified",
                table: "HospitalPaymentDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "EvidenceSubmissionVerifiedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EvidenceSubmittedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EvidenceSubmittedByUserId",
                table: "HospitalPaymentDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureCode",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "HospitalPaymentDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "FinancialImpactAmount",
                table: "HospitalPaymentDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FinancialImpactApplied",
                table: "HospitalPaymentDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinancialImpactAppliedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FinancialReversalApplied",
                table: "HospitalPaymentDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinancialReversalAppliedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayAcceptanceVerified",
                table: "HospitalPaymentDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayAcceptanceVerifiedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayChargebackId",
                table: "HospitalPaymentDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayClosedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayContestVerified",
                table: "HospitalPaymentDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayContestVerifiedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayCreatedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayDisputeVerified",
                table: "HospitalPaymentDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayDisputeVerifiedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayEvidenceReference",
                table: "HospitalPaymentDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayOrderId",
                table: "HospitalPaymentDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayReversalSettlementId",
                table: "HospitalPaymentDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewaySettlementId",
                table: "HospitalPaymentDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayStatus",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayUpdatedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayVerificationNotes",
                table: "HospitalPaymentDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayVerificationStatus",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<long>(
                name: "HospitalPaymentOrderId",
                table: "HospitalPaymentDisputes",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastActionCompletedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastActionIdempotencyKey",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastActionRequestFingerprint",
                table: "HospitalPaymentDisputes",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastActionRequestedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastActionRequestedByUserId",
                table: "HospitalPaymentDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastActionStatus",
                table: "HospitalPaymentDisputes",
                type: "varchar(40)",
                maxLength: 40,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastActionVerifiedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LastGatewayActionIdempotencyKey",
                table: "HospitalPaymentDisputes",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayCheckAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayEventAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayStatusChangedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReconciliationAttemptAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastRequestedAction",
                table: "HospitalPaymentDisputes",
                type: "varchar(40)",
                maxLength: 40,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastWebhookEventId",
                table: "HospitalPaymentDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastWebhookEventType",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastWebhookReceivedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Mode",
                table: "HospitalPaymentDisputes",
                type: "varchar(20)",
                maxLength: 20,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "NextReconciliationAttemptAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "HospitalPaymentDisputes",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ReasonCode",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ReasonDescription",
                table: "HospitalPaymentDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReconciledAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReconciliationAttemptCount",
                table: "HospitalPaymentDisputes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ReconciliationNotes",
                table: "HospitalPaymentDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "RequiresManualReview",
                table: "HospitalPaymentDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Resolution",
                table: "HospitalPaymentDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ResolutionNotes",
                table: "HospitalPaymentDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ResolvedAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReversedAmount",
                table: "HospitalPaymentDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RowVersion",
                table: "HospitalPaymentDisputes",
                type: "timestamp(6)",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "SettlementReconciledAtUtc",
                table: "HospitalPaymentDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SettlementReconciliationNotes",
                table: "HospitalPaymentDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SettlementReconciliationStatus",
                table: "HospitalPaymentDisputes",
                type: "varchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");


            migrationBuilder.AddColumn<DateTime>(
                name: "ActivatedAt",
                table: "HospitalMerchantSettings",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "HospitalMerchantSettings",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "CredentialVerificationMessage",
                table: "HospitalMerchantSettings",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "DeactivatedAt",
                table: "HospitalMerchantSettings",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsCredentialVerified",
                table: "HospitalMerchantSettings",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastCredentialVerifiedAt",
                table: "HospitalMerchantSettings",
                type: "datetime(6)",
                nullable: true);


            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "HospitalGatewaySettlements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CfSettlementId",
                table: "HospitalGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "HospitalGatewaySettlements",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "DeduplicationKey",
                table: "HospitalGatewaySettlements",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpectedSettlementAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayApiVersion",
                table: "HospitalGatewaySettlements",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayCreatedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayEvidenceComplete",
                table: "HospitalGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "GatewayEvidenceHash",
                table: "HospitalGatewaySettlements",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayEvidenceNotes",
                table: "HospitalGatewaySettlements",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "GatewayEvidencePageCount",
                table: "HospitalGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayFailedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayProcessedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayReportId",
                table: "HospitalGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayReversedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewaySettlementReference",
                table: "HospitalGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayStatus",
                table: "HospitalGatewaySettlements",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayUpdatedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayVerified",
                table: "HospitalGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayVerifiedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "GrossAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastErrorAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastErrorCode",
                table: "HospitalGatewaySettlements",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastErrorMessage",
                table: "HospitalGatewaySettlements",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayCheckAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSuccessfulSyncAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSyncAttemptAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedAdjustmentAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MatchedAdjustmentCount",
                table: "HospitalGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedChargebackAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MatchedChargebackCount",
                table: "HospitalGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedReversalAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MatchedReversalCount",
                table: "HospitalGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "MerchantIdentityVerified",
                table: "HospitalGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "MerchantIdentityVerifiedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NetAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextReconciliationAttemptAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextSyncAttemptAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PayoutVerified",
                table: "HospitalGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "PayoutVerifiedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "HospitalGatewaySettlements",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ProviderMerchantAccountId",
                table: "HospitalGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "RetryDisabled",
                table: "HospitalGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNotes",
                table: "HospitalGatewaySettlements",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAtUtc",
                table: "HospitalGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewedByUserId",
                table: "HospitalGatewaySettlements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SyncAttemptCount",
                table: "HospitalGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAdjustmentAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalChargebackAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalCreditAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalDebitAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalRefundAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalReversalAmount",
                table: "HospitalGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnsupportedTransactionCount",
                table: "HospitalGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);


            migrationBuilder.AddColumn<DateTime>(
                name: "AcceptedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ActionAttemptCount",
                table: "CmsSubscriptionDisputes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "CmsSubscriptionDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ChargebackAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ChargebackDebitVerified",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ChargebackDebitVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ChargebackReversalVerified",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ChargebackReversalVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ContestedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DisputeFeeAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DisputeTaxAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EvidenceSubmissionStatus",
                table: "CmsSubscriptionDisputes",
                type: "varchar(40)",
                maxLength: 40,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "EvidenceSubmissionVerified",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "EvidenceSubmissionVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EvidenceSubmittedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EvidenceType",
                table: "CmsSubscriptionDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "FinancialImpactAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FinancialImpactApplied",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinancialImpactAppliedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FinancialReversalAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FinancialReversalApplied",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "FinancialReversalAppliedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayAcceptanceVerified",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayAcceptanceVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayApiVersion",
                table: "CmsSubscriptionDisputes",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayClosedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayContestVerified",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayContestVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayCreatedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayDebitEventId",
                table: "CmsSubscriptionDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayDisputeType",
                table: "CmsSubscriptionDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "GatewayDisputeVerified",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayDisputeVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayEvidenceHash",
                table: "CmsSubscriptionDisputes",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayEvidenceReference",
                table: "CmsSubscriptionDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayOrderId",
                table: "CmsSubscriptionDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayReasonCode",
                table: "CmsSubscriptionDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayReversalEventId",
                table: "CmsSubscriptionDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayReversalSettlementId",
                table: "CmsSubscriptionDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewaySettlementId",
                table: "CmsSubscriptionDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayStatus",
                table: "CmsSubscriptionDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayUpdatedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayVerificationNotes",
                table: "CmsSubscriptionDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayVerificationStatus",
                table: "CmsSubscriptionDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastActionCompletedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastActionError",
                table: "CmsSubscriptionDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastActionIdempotencyKey",
                table: "CmsSubscriptionDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastActionRequestFingerprint",
                table: "CmsSubscriptionDisputes",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastActionRequestedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastActionRequestedByUserId",
                table: "CmsSubscriptionDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastActionStatus",
                table: "CmsSubscriptionDisputes",
                type: "varchar(40)",
                maxLength: 40,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastActionVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastErrorAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastErrorCode",
                table: "CmsSubscriptionDisputes",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastErrorMessage",
                table: "CmsSubscriptionDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayCheckAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LastGatewayIdempotencyKey",
                table: "CmsSubscriptionDisputes",
                type: "char(36)",
                nullable: true,
                collation: "ascii_general_ci");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayStatusChangedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReconciliationAttemptAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastRequestedAction",
                table: "CmsSubscriptionDisputes",
                type: "varchar(40)",
                maxLength: 40,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "MerchantIdentityVerified",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "MerchantIdentityVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextReconciliationAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalPaymentAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OriginalPaymentVerified",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "OriginalPaymentVerifiedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "CmsSubscriptionDisputes",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ProviderMerchantAccountId",
                table: "CmsSubscriptionDisputes",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "ReconciliationAttemptCount",
                table: "CmsSubscriptionDisputes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "RequiresManualReview",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RetryDisabled",
                table: "CmsSubscriptionDisputes",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "ReversedAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReversedFeeAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReversedTaxAmount",
                table: "CmsSubscriptionDisputes",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNotes",
                table: "CmsSubscriptionDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewedByUserId",
                table: "CmsSubscriptionDisputes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RowVersion",
                table: "CmsSubscriptionDisputes",
                type: "timestamp(6)",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "SettlementReconciledAtUtc",
                table: "CmsSubscriptionDisputes",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SettlementReconciliationNotes",
                table: "CmsSubscriptionDisputes",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SettlementReconciliationStatus",
                table: "CmsSubscriptionDisputes",
                type: "varchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");


            migrationBuilder.AddColumn<DateTime>(
                name: "ActivatedAt",
                table: "CmsOwnerMerchantSettings",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "CmsOwnerMerchantSettings",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "CredentialVerificationMessage",
                table: "CmsOwnerMerchantSettings",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "DeactivatedAt",
                table: "CmsOwnerMerchantSettings",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsCredentialVerified",
                table: "CmsOwnerMerchantSettings",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastCredentialVerifiedAt",
                table: "CmsOwnerMerchantSettings",
                type: "datetime(6)",
                nullable: true);


            migrationBuilder.AddColumn<decimal>(
                name: "BankCreditAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankCreditReference",
                table: "CmsGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "BankCreditVerified",
                table: "CmsGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "BankCreditVerifiedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CashfreeCredentialId",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CfSettlementId",
                table: "CmsGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "CmsGatewaySettlements",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "DeduplicationKey",
                table: "CmsGatewaySettlements",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "ExpectedNetAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpectedSettlementAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayApiVersion",
                table: "CmsGatewaySettlements",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayCreatedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayEvidenceComplete",
                table: "CmsGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayEvidenceFetchedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayEvidenceHash",
                table: "CmsGatewaySettlements",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayEvidenceNotes",
                table: "CmsGatewaySettlements",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "GatewayEvidencePageCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayFailedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayProcessedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewayReportId",
                table: "CmsGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayReversedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatewaySettlementReference",
                table: "CmsGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "GatewayStatus",
                table: "CmsGatewaySettlements",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "GatewayTransactionCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayUpdatedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GatewayVerified",
                table: "CmsGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "GatewayVerifiedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "GrossAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastErrorAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastErrorCode",
                table: "CmsGatewaySettlements",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "LastErrorMessage",
                table: "CmsGatewaySettlements",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastGatewayCheckAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReconciliationAttemptAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSuccessfulSyncAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSyncAttemptAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedAdjustmentAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MatchedAdjustmentCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedChargebackAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MatchedChargebackCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedPaymentAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MatchedPaymentCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedRefundAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MatchedRefundCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MatchedReversalAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MatchedReversalCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "MatchedTransactionEvidenceHash",
                table: "CmsGatewaySettlements",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "MerchantIdentityVerified",
                table: "CmsGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "MerchantIdentityVerifiedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NetAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextReconciliationAttemptAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextSyncAttemptAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PayoutVerified",
                table: "CmsGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "PayoutVerifiedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "CmsGatewaySettlements",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ProviderMerchantAccountId",
                table: "CmsGatewaySettlements",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReconciledAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReconciliationAttemptCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ReconciliationNotes",
                table: "CmsGatewaySettlements",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "ReconciliationStatus",
                table: "CmsGatewaySettlements",
                type: "varchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<bool>(
                name: "RequiresManualReview",
                table: "CmsGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RetryDisabled",
                table: "CmsGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReviewNotes",
                table: "CmsGatewaySettlements",
                type: "varchar(1000)",
                maxLength: 1000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewedByUserId",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RowVersion",
                table: "CmsGatewaySettlements",
                type: "timestamp(6)",
                rowVersion: true,
                nullable: false);

            migrationBuilder.AddColumn<decimal>(
                name: "SettlementDifference",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "SyncAttemptCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAdjustmentAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalChargebackAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalCreditAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalDebitAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalRefundAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalReversalAmount",
                table: "CmsGatewaySettlements",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TransactionMatchingVerified",
                table: "CmsGatewaySettlements",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "TransactionMatchingVerifiedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnmatchedGatewayTransactionCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "UnmatchedLocalTransactionCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "UnmatchedTransactionCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "UnsupportedTransactionCount",
                table: "CmsGatewaySettlements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "CmsGatewaySettlements",
                type: "datetime(6)",
                nullable: true);


            migrationBuilder.CreateTable(
                name: "CashfreeMerchantCredentials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Provider = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    MerchantType = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    HospitalId = table.Column<int>(type: "int", nullable: true),
                    Mode = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EncryptedAppId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EncryptedSecretKey = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Version = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    IsVerified = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    LastVerifiedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    VerificationMessage = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ActivatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    RetiredAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashfreeMerchantCredentials", x => x.Id);
                    table.CheckConstraint("CK_CashfreeMerchantCredentials_Hospital", "(MerchantType = 'CMS' AND HospitalId IS NULL) OR (MerchantType = 'Hospital' AND HospitalId IS NOT NULL)");
                    table.CheckConstraint("CK_CashfreeMerchantCredentials_MerchantType", "MerchantType IN ('CMS', 'Hospital')");
                    table.CheckConstraint("CK_CashfreeMerchantCredentials_Mode", "Mode IN ('Test', 'Live')");
                    table.CheckConstraint("CK_CashfreeMerchantCredentials_Provider", "Provider = 'Cashfree'");
                    table.CheckConstraint("CK_CashfreeMerchantCredentials_Version", "Version >= 1");
                    table.ForeignKey(
                        name: "FK_CashfreeMerchantCredentials_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "HospitalChargebackAdjustments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    HospitalGatewaySettlementId = table.Column<long>(type: "bigint", nullable: false),
                    HospitalId = table.Column<int>(type: "int", nullable: false),
                    BranchId = table.Column<int>(type: "int", nullable: true),
                    BillingId = table.Column<int>(type: "int", nullable: true),
                    CashfreeCredentialId = table.Column<int>(type: "int", nullable: false),
                    HospitalPaymentDisputeId = table.Column<long>(type: "bigint", nullable: true),
                    HospitalPaymentTransactionId = table.Column<long>(type: "bigint", nullable: true),
                    Provider = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Mode = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewaySettlementId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayEventId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayEventType = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayDisputeId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayPaymentId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayOrderId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    OriginalAdjustmentId = table.Column<long>(type: "bigint", nullable: true),
                    AdjustmentType = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Currency = table.Column<string>(type: "varchar(10)", maxLength: 10, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GrossAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    DebitAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CreditAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FeeAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TaxAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PostedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Status = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EvidenceHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayApiVersion = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayEventAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    EvidenceFetchedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    GatewayEvidenceVerified = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    OriginalPaymentVerified = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    FinancialImpactApplied = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    PostedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PostingIdempotencyKey = table.Column<Guid>(type: "char(36)", nullable: true, collation: "ascii_general_ci"),
                    RequiresManualReview = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    FailureCode = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ReviewNotes = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RowVersion = table.Column<DateTime>(type: "timestamp(6)", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HospitalChargebackAdjustments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HospitalChargebackAdjustments_CashfreeMerchantCredentials_Ca~",
                        column: x => x.CashfreeCredentialId,
                        principalTable: "CashfreeMerchantCredentials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HospitalChargebackAdjustments_HospitalGatewaySettlements_Hos~",
                        column: x => x.HospitalGatewaySettlementId,
                        principalTable: "HospitalGatewaySettlements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HospitalChargebackAdjustments_HospitalPaymentDisputes_Hospit~",
                        column: x => x.HospitalPaymentDisputeId,
                        principalTable: "HospitalPaymentDisputes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HospitalChargebackAdjustments_HospitalPaymentTransactions_Ho~",
                        column: x => x.HospitalPaymentTransactionId,
                        principalTable: "HospitalPaymentTransactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HospitalChargebackAdjustments_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "HospitalPaymentDisputeActions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    HospitalPaymentDisputeId = table.Column<long>(type: "bigint", nullable: false),
                    HospitalId = table.Column<int>(type: "int", nullable: false),
                    BranchId = table.Column<int>(type: "int", nullable: true),
                    CashfreeCredentialId = table.Column<int>(type: "int", nullable: false),
                    Provider = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Mode = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayDisputeId = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ActionType = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Status = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    RequestedByUserId = table.Column<int>(type: "int", nullable: false),
                    RequestedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayIdempotencyKey = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    RequestFingerprint = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    SubmittedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    VerifiedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    GatewayActionPerformed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    GatewayActionVerified = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    GatewayActionReference = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayStatusBefore = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayStatusAfter = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EvidenceType = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GatewayEvidenceReference = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EvidenceContentSha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    RequiresManualReview = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    NextReconciliationAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    FailureCode = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    FailureReason = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ReconciliationNotes = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RowVersion = table.Column<DateTime>(type: "timestamp(6)", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HospitalPaymentDisputeActions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HospitalPaymentDisputeActions_CashfreeMerchantCredentials_Ca~",
                        column: x => x.CashfreeCredentialId,
                        principalTable: "CashfreeMerchantCredentials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HospitalPaymentDisputeActions_HospitalPaymentDisputes_Hospit~",
                        column: x => x.HospitalPaymentDisputeId,
                        principalTable: "HospitalPaymentDisputes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HospitalPaymentDisputeActions_Hospitals_HospitalId",
                        column: x => x.HospitalId,
                        principalTable: "Hospitals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");


            migrationBuilder.CreateIndex(
                name: "IX_CashfreeMerchantCredentials_HospitalId",
                table: "CashfreeMerchantCredentials",
                column: "HospitalId");

            migrationBuilder.CreateIndex(
                name: "IX_CashfreeMerchantCredentials_Lookup",
                table: "CashfreeMerchantCredentials",
                columns: new[] { "Provider", "MerchantType", "HospitalId", "Mode", "IsActive", "IsVerified" });

            migrationBuilder.CreateIndex(
                name: "UX_CashfreeMerchantCredentials_Version",
                table: "CashfreeMerchantCredentials",
                columns: new[] { "MerchantType", "HospitalId", "Mode", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HospitalChargebackAdjustments_CashfreeCredentialId",
                table: "HospitalChargebackAdjustments",
                column: "CashfreeCredentialId");

            migrationBuilder.CreateIndex(
                name: "IX_HospitalChargebackAdjustments_DisputeLookup",
                table: "HospitalChargebackAdjustments",
                columns: new[] { "HospitalId", "HospitalPaymentDisputeId" });

            migrationBuilder.CreateIndex(
                name: "IX_HospitalChargebackAdjustments_HospitalGatewaySettlementId",
                table: "HospitalChargebackAdjustments",
                column: "HospitalGatewaySettlementId");

            migrationBuilder.CreateIndex(
                name: "IX_HospitalChargebackAdjustments_HospitalPaymentDisputeId",
                table: "HospitalChargebackAdjustments",
                column: "HospitalPaymentDisputeId");

            migrationBuilder.CreateIndex(
                name: "IX_HospitalChargebackAdjustments_HospitalPaymentTransactionId",
                table: "HospitalChargebackAdjustments",
                column: "HospitalPaymentTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_HospitalChargebackAdjustments_SettlementLookup",
                table: "HospitalChargebackAdjustments",
                columns: new[] { "HospitalId", "HospitalGatewaySettlementId" });

            migrationBuilder.CreateIndex(
                name: "IX_HospitalChargebackAdjustments_StatusLookup",
                table: "HospitalChargebackAdjustments",
                columns: new[] { "HospitalId", "Mode", "GatewaySettlementId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_HospitalChargebackAdjustments_EventIdentity",
                table: "HospitalChargebackAdjustments",
                columns: new[] { "HospitalId", "Mode", "GatewayEventType", "GatewayEventId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_HospitalChargebackAdjustments_PostingIdempotencyKey",
                table: "HospitalChargebackAdjustments",
                column: "PostingIdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HospitalPaymentDisputeActions_CashfreeCredentialId",
                table: "HospitalPaymentDisputeActions",
                column: "CashfreeCredentialId");

            migrationBuilder.CreateIndex(
                name: "IX_HospitalPaymentDisputeActions_DisputeRequestedAt",
                table: "HospitalPaymentDisputeActions",
                columns: new[] { "HospitalId", "HospitalPaymentDisputeId", "RequestedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_HospitalPaymentDisputeActions_DisputeStatus",
                table: "HospitalPaymentDisputeActions",
                columns: new[] { "HospitalId", "HospitalPaymentDisputeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_HospitalPaymentDisputeActions_HospitalPaymentDisputeId",
                table: "HospitalPaymentDisputeActions",
                column: "HospitalPaymentDisputeId");

            migrationBuilder.CreateIndex(
                name: "UX_HospitalPaymentDisputeActions_GatewayIdempotency",
                table: "HospitalPaymentDisputeActions",
                column: "GatewayIdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_HospitalPaymentDisputeActions_Idempotency",
                table: "HospitalPaymentDisputeActions",
                columns: new[] { "HospitalId", "HospitalPaymentDisputeId", "IdempotencyKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HospitalChargebackAdjustments");

            migrationBuilder.DropTable(
                name: "HospitalPaymentDisputeActions");

            migrationBuilder.DropTable(
                name: "CashfreeMerchantCredentials");


            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "SubscriptionPurchases");

            migrationBuilder.DropColumn(
                name: "CfOrderId",
                table: "SubscriptionPurchases");

            migrationBuilder.DropColumn(
                name: "PaymentIdempotencyKey",
                table: "SubscriptionPurchases");

            migrationBuilder.DropColumn(
                name: "PaymentSessionId",
                table: "SubscriptionPurchases");

            migrationBuilder.DropColumn(
                name: "AllocationCompleted",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "AllocationCompletedAtUtc",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "BillingId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "CfOrderId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "GatewayIdempotencyKey",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "GatewayOrderId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "GatewayPaymentId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "GatewayPaymentVerified",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "GatewayPaymentVerifiedAtUtc",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "GatewayStatus",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "HospitalLocalOrderId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentTransactionId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "LastErrorCode",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "LastErrorMessage",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "LastVerificationAttemptAtUtc",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "MerchantIdentityVerified",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "MerchantIdentityVerifiedAtUtc",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "NextVerificationAttemptAtUtc",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "ProviderMerchantAccountId",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "RequestFingerprint",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "RequiresManualReview",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "RetryDisabled",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "ReviewNotes",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "VerificationAttemptCount",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "VerifiedPaymentAmount",
                table: "PatientAppointmentPayments");

            migrationBuilder.DropColumn(
                name: "Amount",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ApiVersion",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "BillingId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "CfLinkId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "CfOrderId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "CfRefundId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "DeduplicationKey",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "DuplicateDeliveryCount",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "EventCategory",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "FinancialImpactApplied",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "FinancialImpactAppliedAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayChargebackId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayDisputeId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayEventAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayLinkId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayPaymentId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayQrId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayRefundId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewaySettlementId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayStatus",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayVerified",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "GatewayVerifiedAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentDisputeId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentLinkId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentOrderId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentQrId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentRefundId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentTransactionId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "HospitalSettlementRecordId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "LastDuplicateReceivedAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "LastErrorAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "LastErrorCode",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "LastProcessingAttemptAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "LastReceivedAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "LastReconciliationAttemptAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "LastRetryAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "NextRetryAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "PayloadHash",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "PayloadSanitized",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ProcessingAttemptCount",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ProcessingLeaseExpiresAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ProcessingStartedAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ProcessingToken",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ReconciledAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ReconciliationNotes",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "RequiresManualReview",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "RetryCount",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "RetryDisabled",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ReviewNotes",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ReviewedAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "SignatureVerified",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "SignatureVerifiedAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "WebhookTimestamp",
                table: "HospitalPaymentWebhookEvents");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "CfRefundId",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "FailureCode",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "GatewayIdempotencyKey",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "GatewayOrderId",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "GatewayPaymentId",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "GatewayRequestedAtUtc",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "GatewayStatus",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "LastGatewayCheckAtUtc",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "LastRefundReconciliationAttemptAtUtc",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "RefundReconciliationAttemptCount",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "RefundReconciliationNotes",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "RefundRequiresManualReview",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "RequestedByUserId",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "HospitalPaymentRefunds");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentOrders");

            migrationBuilder.DropColumn(
                name: "CfOrderId",
                table: "HospitalPaymentOrders");

            migrationBuilder.DropColumn(
                name: "PaymentSessionId",
                table: "HospitalPaymentOrders");

            migrationBuilder.DropColumn(
                name: "Amount",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "CfLinkId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "FailureCode",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayCancelledAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayCreatedAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayExpiresAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayIdempotencyKey",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayLinkId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayOrderId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayPaymentId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayPaymentLinkUrl",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayRequestedAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "GatewayStatus",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentOrderId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentTransactionId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "LastGatewayCheckAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "LastReconciliationAttemptAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "PaidAmount",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "PaidAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "PatientId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "Purpose",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "ReconciledAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "ReconciliationAttemptCount",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "ReconciliationNotes",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "RequiresManualReview",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "RevocationReason",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "RevokedByUserId",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "HospitalPaymentLinks");

            migrationBuilder.DropColumn(
                name: "AcceptanceReason",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "AcceptedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "AcceptedByUserId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "BillingId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ChargebackAmount",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ContestReason",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ContestedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ContestedByUserId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "DisputeFeeAmount",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "DisputeStage",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "DisputeTaxAmount",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "DisputeType",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceNotes",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmissionStatus",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmissionVerified",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmissionVerifiedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmittedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmittedByUserId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "FailureCode",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialImpactAmount",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialImpactApplied",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialImpactAppliedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialReversalApplied",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialReversalAppliedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayAcceptanceVerified",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayAcceptanceVerifiedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayChargebackId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayClosedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayContestVerified",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayContestVerifiedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayCreatedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayDisputeVerified",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayDisputeVerifiedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceReference",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayOrderId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayReversalSettlementId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewaySettlementId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayStatus",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayUpdatedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayVerificationNotes",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayVerificationStatus",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "HospitalPaymentOrderId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionCompletedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionIdempotencyKey",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionRequestFingerprint",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionRequestedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionRequestedByUserId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionStatus",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionVerifiedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastGatewayActionIdempotencyKey",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastGatewayCheckAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastGatewayEventAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastGatewayStatusChangedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastReconciliationAttemptAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastRequestedAction",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastWebhookEventId",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastWebhookEventType",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "LastWebhookReceivedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "NextReconciliationAttemptAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ReasonCode",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ReasonDescription",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ReconciledAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ReconciliationAttemptCount",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ReconciliationNotes",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "RequiresManualReview",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "Resolution",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ResolutionNotes",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ResolvedAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ReversedAmount",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "SettlementReconciledAtUtc",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "SettlementReconciliationNotes",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "SettlementReconciliationStatus",
                table: "HospitalPaymentDisputes");

            migrationBuilder.DropColumn(
                name: "ActivatedAt",
                table: "HospitalMerchantSettings");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "HospitalMerchantSettings");

            migrationBuilder.DropColumn(
                name: "CredentialVerificationMessage",
                table: "HospitalMerchantSettings");

            migrationBuilder.DropColumn(
                name: "DeactivatedAt",
                table: "HospitalMerchantSettings");

            migrationBuilder.DropColumn(
                name: "IsCredentialVerified",
                table: "HospitalMerchantSettings");

            migrationBuilder.DropColumn(
                name: "LastCredentialVerifiedAt",
                table: "HospitalMerchantSettings");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "CfSettlementId",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "DeduplicationKey",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ExpectedSettlementAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayApiVersion",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayCreatedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceComplete",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceHash",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceNotes",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidencePageCount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayFailedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayProcessedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayReportId",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayReversedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewaySettlementReference",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayStatus",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayUpdatedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayVerified",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayVerifiedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GrossAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastErrorAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastErrorCode",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastErrorMessage",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastGatewayCheckAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastSuccessfulSyncAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastSyncAttemptAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedAdjustmentAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedAdjustmentCount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedChargebackAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedChargebackCount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedReversalAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedReversalCount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MerchantIdentityVerified",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MerchantIdentityVerifiedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "NetAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "NextReconciliationAttemptAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "NextSyncAttemptAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "PayoutVerified",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "PayoutVerifiedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ProviderMerchantAccountId",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "RetryDisabled",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReviewNotes",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReviewedAtUtc",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "SyncAttemptCount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalAdjustmentAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalChargebackAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalCreditAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalDebitAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalRefundAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalReversalAmount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "UnsupportedTransactionCount",
                table: "HospitalGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "AcceptedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ActionAttemptCount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ChargebackAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ChargebackDebitVerified",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ChargebackDebitVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ChargebackReversalVerified",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ChargebackReversalVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ContestedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "DisputeFeeAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "DisputeTaxAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmissionStatus",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmissionVerified",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmissionVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceSubmittedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "EvidenceType",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialImpactAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialImpactApplied",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialImpactAppliedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialReversalAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialReversalApplied",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "FinancialReversalAppliedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayAcceptanceVerified",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayAcceptanceVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayApiVersion",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayClosedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayContestVerified",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayContestVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayCreatedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayDebitEventId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayDisputeType",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayDisputeVerified",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayDisputeVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceHash",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceReference",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayOrderId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayReasonCode",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayReversalEventId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayReversalSettlementId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewaySettlementId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayStatus",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayUpdatedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayVerificationNotes",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "GatewayVerificationStatus",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionCompletedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionError",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionIdempotencyKey",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionRequestFingerprint",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionRequestedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionRequestedByUserId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionStatus",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastActionVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastErrorAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastErrorCode",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastErrorMessage",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastGatewayCheckAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastGatewayIdempotencyKey",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastGatewayStatusChangedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastReconciliationAttemptAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "LastRequestedAction",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "MerchantIdentityVerified",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "MerchantIdentityVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "NextReconciliationAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "OriginalPaymentAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "OriginalPaymentVerified",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "OriginalPaymentVerifiedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ProviderMerchantAccountId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ReconciliationAttemptCount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "RequiresManualReview",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "RetryDisabled",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ReversedAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ReversedFeeAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ReversedTaxAmount",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ReviewNotes",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ReviewedAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "SettlementReconciledAtUtc",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "SettlementReconciliationNotes",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "SettlementReconciliationStatus",
                table: "CmsSubscriptionDisputes");

            migrationBuilder.DropColumn(
                name: "ActivatedAt",
                table: "CmsOwnerMerchantSettings");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "CmsOwnerMerchantSettings");

            migrationBuilder.DropColumn(
                name: "CredentialVerificationMessage",
                table: "CmsOwnerMerchantSettings");

            migrationBuilder.DropColumn(
                name: "DeactivatedAt",
                table: "CmsOwnerMerchantSettings");

            migrationBuilder.DropColumn(
                name: "IsCredentialVerified",
                table: "CmsOwnerMerchantSettings");

            migrationBuilder.DropColumn(
                name: "LastCredentialVerifiedAt",
                table: "CmsOwnerMerchantSettings");

            migrationBuilder.DropColumn(
                name: "BankCreditAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "BankCreditReference",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "BankCreditVerified",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "BankCreditVerifiedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "CashfreeCredentialId",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "CfSettlementId",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "Currency",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "DeduplicationKey",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ExpectedNetAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ExpectedSettlementAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayApiVersion",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayCreatedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceComplete",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceFetchedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceHash",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidenceNotes",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayEvidencePageCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayFailedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayProcessedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayReportId",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayReversedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewaySettlementReference",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayStatus",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayTransactionCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayUpdatedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayVerified",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GatewayVerifiedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "GrossAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastErrorAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastErrorCode",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastErrorMessage",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastGatewayCheckAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastReconciliationAttemptAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastSuccessfulSyncAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "LastSyncAttemptAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedAdjustmentAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedAdjustmentCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedChargebackAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedChargebackCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedPaymentAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedPaymentCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedRefundAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedRefundCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedReversalAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedReversalCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MatchedTransactionEvidenceHash",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MerchantIdentityVerified",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "MerchantIdentityVerifiedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "NetAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "NextReconciliationAttemptAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "NextSyncAttemptAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "PayoutVerified",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "PayoutVerifiedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ProviderMerchantAccountId",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReconciledAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReconciliationAttemptCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReconciliationNotes",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReconciliationStatus",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "RequiresManualReview",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "RetryDisabled",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReviewNotes",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReviewedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "SettlementDifference",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "SyncAttemptCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalAdjustmentAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalChargebackAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalCreditAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalDebitAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalRefundAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TotalReversalAmount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TransactionMatchingVerified",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "TransactionMatchingVerifiedAtUtc",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "UnmatchedGatewayTransactionCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "UnmatchedLocalTransactionCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "UnmatchedTransactionCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "UnsupportedTransactionCount",
                table: "CmsGatewaySettlements");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "CmsGatewaySettlements");
        }
    }
}
