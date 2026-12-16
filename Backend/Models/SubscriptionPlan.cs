
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuthDemo.Models;

public class SubscriptionPlan : IValidatableObject
{
    public int Id { get; set; }

    // ============================================
    // PLAN DETAILS
    // ============================================

    [Required]
    [MaxLength(120)]
    public string Name { get; set; } = string.Empty;

    // Supported plan categories:
    // Basic, Super and Premium.

    [Required]
    [MaxLength(20)]
    public string PlanType { get; set; } = "Basic";

    // Allowed durations:
    // 1, 3, 6 and 12 months.

    [Range(1, 12)]
    public int DurationMonths { get; set; }

    // ============================================
    // INCLUDED MODULES
    // ============================================

    // CMS is mandatory.
    // Lab and Pharmacy are optional.

    public bool IncludesCms { get; set; } = true;

    public bool IncludesLab { get; set; } = false;

    public bool IncludesPharmacy { get; set; } = false;

    // ============================================
    // PLAN PRICING
    // ============================================

    // Price for the selected plan, modules and duration.
    // Checkout must snapshot price and entitlements.

    [Range(typeof(decimal), "0.01", "999999999")]
    public decimal Price { get; set; }

    // ============================================
    // PLAN LIMITS
    // ============================================

    // Configurable by Super Admin.
    // Main Branch counts as one active branch.
    // Inactive branches do not consume the limit.

    [Range(1, 10000)]
    public int MaxBranches { get; set; } = 1;

    // Configurable by Super Admin.
    // Shared across all active branches and booking
    // channels within the clinic.

    [Range(1, 1000000)]
    public int DailyAppointmentLimit { get; set; } = 20;

    // ============================================
    // PLAN AVAILABILITY
    // ============================================

    // Inactive plans cannot be selected for new
    // purchases, renewals or upgrades.
    //
    // Existing purchased subscriptions retain
    // their original entitlements and validity.

    public bool IsActive { get; set; } = true;

    // ============================================
    // AUDIT DETAILS
    // ============================================

    public DateTime CreatedAt { get; set; } =
        DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }

    // ============================================
    // DERIVED PLAN PROPERTIES
    // ============================================

    // Runtime properties only.
    // No new database columns are required.

    [NotMapped]
    public int TierLevel =>
        GetTierLevel(PlanType);

    [NotMapped]
    public bool HasValidPlanType =>
        TierLevel > 0;

    [NotMapped]
    public bool HasValidDuration =>
        DurationMonths is 1 or 3 or 6 or 12;

    [NotMapped]
    public bool HasValidPrice =>
        Price >= 0.01m &&
        Price <= 999999999m &&
        decimal.Round(Price, 2) == Price;

    [NotMapped]
    public bool HasValidEntitlements =>
        IncludesCms &&
        MaxBranches >= 1 &&
        MaxBranches <= 10000 &&
        DailyAppointmentLimit >= 1 &&
        DailyAppointmentLimit <= 1000000;

    [NotMapped]
    public bool IsAvailableForPurchase =>
        Id > 0 &&
        IsActive &&
        !string.IsNullOrWhiteSpace(Name) &&
        Name.Trim().Length <= 120 &&
        HasValidPlanType &&
        HasValidDuration &&
        HasValidPrice &&
        HasValidEntitlements;

    // ============================================
    // PLAN HIERARCHY
    // ============================================

    public static int GetTierLevel(string? planType)
    {
        return planType?.Trim().ToUpperInvariant() switch
        {
            "BASIC" => 1,
            "SUPER" => 2,
            "PREMIUM" => 3,
            _ => 0
        };
    }

    public static string? NormalizePlanType(
        string? planType)
    {
        return GetTierLevel(planType) switch
        {
            1 => "Basic",
            2 => "Super",
            3 => "Premium",
            _ => null
        };
    }

    // ============================================
    // RENEWAL ELIGIBILITY
    // ============================================

    // Preliminary plan eligibility only.
    //
    // The controller must independently verify:
    // 1. Authenticated Admin and clinic ownership.
    // 2. Existing subscription history.
    // 3. Pending subscription purchases.
    // 4. Current branch usage.
    // 5. Module and entitlement compatibility.
    // 6. Payment and activation requirements.

    public bool CanRenewFrom(
        ClinicSubscription? existingSubscription,
        DateTime utcNow)
    {
        if (utcNow.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "The supplied timestamp must be UTC.",
                nameof(utcNow));
        }

        if (!IsAvailableForPurchase ||
            existingSubscription == null)
        {
            return false;
        }

        var lifecycleStatus =
            existingSubscription.GetLifecycleStatus(utcNow);

        if (lifecycleStatus != "Active" &&
            lifecycleStatus != "Expired")
        {
            return false;
        }

        var existingTier = GetTierLevel(
            existingSubscription.SubscriptionPlan?.PlanType);

        // Unknown or unloaded plan information
        // must be resolved by the calling service.

        if (existingTier <= 0)
        {
            return false;
        }

        // Active subscription renewal must not
        // silently downgrade the purchased tier
        // or remove existing entitlements.
        //
        // Downgrades require a separate workflow.

        if (lifecycleStatus == "Active")
        {
            if (TierLevel < existingTier)
            {
                return false;
            }

            if (!PreservesEntitlementsOf(existingSubscription))
            {
                return false;
            }
        }

        // Expired subscribers may select another
        // available plan.
        //
        // Actual branch usage and module restrictions
        // must be checked by the backend before activation.

        return true;
    }

    // ============================================
    // UPGRADE ELIGIBILITY
    // ============================================

    // Supported upgrade paths:
    // Basic -> Super
    // Basic -> Premium
    // Super -> Premium
    //
    // Same-tier renewal is not an upgrade.

    public bool CanUpgradeFrom(
        ClinicSubscription? currentSubscription,
        DateTime utcNow)
    {
        if (utcNow.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "The supplied timestamp must be UTC.",
                nameof(utcNow));
        }

        if (!IsAvailableForPurchase ||
            currentSubscription == null)
        {
            return false;
        }

        // Only a currently active subscription
        // can be upgraded using unused-term credit.

        if (!currentSubscription.IsActiveAt(utcNow))
        {
            return false;
        }

        var currentTier = GetTierLevel(
            currentSubscription.SubscriptionPlan?.PlanType);

        if (currentTier <= 0)
        {
            return false;
        }

        if (TierLevel <= currentTier)
        {
            return false;
        }

        // A higher plan category must not remove
        // purchased modules or reduce existing limits.

        if (!PreservesEntitlementsOf(currentSubscription))
        {
            return false;
        }

        return true;
    }

    // ============================================
    // ENTITLEMENT COMPARISON
    // ============================================

    // Compare against purchased subscription snapshots,
    // not the current editable values of the old plan.

    public bool PreservesEntitlementsOf(
        ClinicSubscription? subscription)
    {
        if (subscription == null ||
            !HasValidEntitlements)
        {
            return false;
        }

        if (subscription.IncludesCms &&
            !IncludesCms)
        {
            return false;
        }

        if (subscription.IncludesLab &&
            !IncludesLab)
        {
            return false;
        }

        if (subscription.IncludesPharmacy &&
            !IncludesPharmacy)
        {
            return false;
        }

        if (MaxBranches <
            subscription.PurchasedMaxBranches)
        {
            return false;
        }

        if (DailyAppointmentLimit <
            subscription.PurchasedDailyAppointmentLimit)
        {
            return false;
        }

        return true;
    }

    // ============================================
    // PLAN VALIDATION
    // ============================================

    // EF Core SaveChanges does not automatically
    // invoke IValidatableObject.
    //
    // Controllers and services must enforce
    // these validations independently.

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Name) ||
            Name.Trim().Length > 120)
        {
            yield return new ValidationResult(
                "Plan name is required and must not exceed 120 characters.",
                new[] { nameof(Name) });
        }

        if (!HasValidPlanType)
        {
            yield return new ValidationResult(
                "Plan type must be Basic, Super, or Premium.",
                new[] { nameof(PlanType) });
        }

        if (!HasValidDuration)
        {
            yield return new ValidationResult(
                "Duration must be 1, 3, 6, or 12 months.",
                new[] { nameof(DurationMonths) });
        }

        if (!IncludesCms)
        {
            yield return new ValidationResult(
                "CMS is mandatory for every subscription plan.",
                new[] { nameof(IncludesCms) });
        }

        if (!HasValidPrice)
        {
            yield return new ValidationResult(
                "Price must be between 0.01 and 999999999, with a maximum of two decimal places.",
                new[] { nameof(Price) });
        }

        // Super Admin may configure plan limits
        // independently of the plan category.

        if (MaxBranches < 1 ||
            MaxBranches > 10000)
        {
            yield return new ValidationResult(
                "Maximum branches must be between 1 and 10000.",
                new[] { nameof(MaxBranches) });
        }

        if (DailyAppointmentLimit < 1 ||
            DailyAppointmentLimit > 1000000)
        {
            yield return new ValidationResult(
                "Daily appointment limit must be between 1 and 1000000.",
                new[] { nameof(DailyAppointmentLimit) });
        }
    }
}
