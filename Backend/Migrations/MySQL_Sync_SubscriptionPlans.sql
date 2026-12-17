-- Exported from local SQL Server CMSDB.dbo.SubscriptionPlans (Option 2).
-- Deactivates older unused/legacy plan combinations while keeping FK references
-- intact on existing ClinicSubscriptions/SubscriptionPurchases, and upserts the
-- 4 active plans by their unique combination key.

START TRANSACTION;

UPDATE `SubscriptionPlans`
SET `IsActive` = 0,
    `UpdatedAt` = UTC_TIMESTAMP(6)
WHERE `Id` > 0;

INSERT INTO `SubscriptionPlans` (
    `Name`,
    `PlanType`,
    `DurationMonths`,
    `IncludesCms`,
    `IncludesLab`,
    `IncludesPharmacy`,
    `Price`,
    `MaxBranches`,
    `DailyAppointmentLimit`,
    `IsActive`,
    `CreatedAt`,
    `UpdatedAt`
) VALUES
    ('Basic - Without Lab - Without Pharmacy - Monthly', 'Basic', 1, 1, 0, 0, 5999.00, 6, 50, 1, '2026-12-15 08:53:58.535096', '2026-12-15 08:54:40.510868'),
    ('Super - With Lab - With Pharmacy - Monthly', 'Super', 1, 1, 1, 1, 10.00, 10, 150, 1, '2026-12-15 08:55:19.373234', UTC_TIMESTAMP(6)),
    ('Premium Monthly', 'Premium', 1, 1, 1, 1, 9999.00, 10, 500, 1, '2026-12-03 09:57:42.303333', UTC_TIMESTAMP(6)),
    ('Premium - With Lab - With Pharmacy - 3 Months', 'Premium', 3, 1, 1, 1, 15999.00, 15, 500, 1, '2026-12-08 05:39:10.295966', UTC_TIMESTAMP(6))
ON DUPLICATE KEY UPDATE
    `Name` = VALUES(`Name`),
    `Price` = VALUES(`Price`),
    `MaxBranches` = VALUES(`MaxBranches`),
    `DailyAppointmentLimit` = VALUES(`DailyAppointmentLimit`),
    `IsActive` = 1,
    `UpdatedAt` = UTC_TIMESTAMP(6);

COMMIT;
