
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AuthDemo.Models;

public class ClinicSubscription : IValidatableObject
{
    public int Id { get; set; }

    // ============================================
    // CLINIC ASSIGNMENT
    // ============================================

    public int HospitalId { get; set; }

    public Hospital? Hospital { get; set; }

    // ============================================
    // SUBSCRIPTION PLAN
    // ============================================

    // Preserve the original plan relationship for reporting.
    // Purchased entitlements are stored as snapshots.

    public int SubscriptionPlanId { get; set; }

    public SubscriptionPlan? SubscriptionPlan { get; set; }

    // ============================================
    // SUBSCRIPTION VALIDITY
    // ============================================

    // All subscription dates are stored in UTC.
    // StartDate is inclusive.
    // EndDate is exclusive.

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    // ============================================
    // SUBSCRIPTION AMOUNT
    // ============================================

    [Column(TypeName = "decimal(18,2)")]
    [Range(typeof(decimal), "0.00", "999999999.00")]
    public decimal Amount { get; set; }

    // Persisted status is preserved for compatibility.
    // Effective lifecycle status is calculated separately.

    [Required]
    [MaxLength(50)]
    public string Status { get; set; } = "Active";

    // ============================================
    // PURCHASED MODULE SNAPSHOTS
    // ============================================

    // Never recalculate purchased entitlements
    // from subsequently edited subscription plans.

    public bool IncludesCms { get; set; } = true;

    public bool IncludesLab { get; set; } = false;

    public bool IncludesPharmacy { get; set; } = false;

    // ============================================
    // PURCHASED SUBSCRIPTION LIMITS
    // ============================================

    // Main Branch counts as one active branch.
    // Inactive branches do not consume the limit.

    [Range(1, 10000)]
    public int PurchasedMaxBranches { get; set; } = 1;

    // Shared across every branch and booking channel
    // within the clinic.

    [Range(1, 1000000)]
    public int PurchasedDailyAppointmentLimit { get; set; } = 20;

    // ============================================
    // UPGRADE / SUPERSEDED SUBSCRIPTION
    // ============================================

    // When an upgrade replaces this subscription,
    // record the time it was superseded.

    public DateTime? SupersededAt { get; set; }

    // Link to the replacement subscription.

    public int? SupersededBySubscriptionId { get; set; }

    [ForeignKey(nameof(SupersededBySubscriptionId))]
    public ClinicSubscription? SupersededBySubscription
    {
        get;
        set;
    }

    // ============================================
    // AUDIT DETAILS
    // ============================================

    public int? CreatedByUserId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // ============================================
    // AUTOMATIC SUBSCRIPTION LIFECYCLE
    // ============================================

    // These properties are calculated at runtime.
    // They do not create database columns.
    //
    // ClinicSubscription represents an entitlement.
    // Pending payments are tracked in SubscriptionPurchase.

    [NotMapped]
    public bool HasValidSubscriptionPeriod =>
        StartDate != default &&
        EndDate != default &&
        EndDate > StartDate;

    [NotMapped]
    public bool IsSuperseded =>
        SupersededAt.HasValue ||
        SupersededBySubscriptionId.HasValue ||
        Status == "Superseded";

    [NotMapped]
    public bool IsCurrentlyActive =>
        IsActiveAt(DateTime.UtcNow);

    [NotMapped]
    public bool IsExpired =>
        GetLifecycleStatus(DateTime.UtcNow) == "Expired";

    [NotMapped]
    public bool IsScheduled =>
        GetLifecycleStatus(DateTime.UtcNow) == "Scheduled";

    [NotMapped]
    public int RemainingDays =>
        GetRemainingDays(DateTime.UtcNow);

    // Seven-day expiry warning.
    // This is a display helper, not an authorization rule.

    [NotMapped]
    public bool IsExpiringSoon
    {
        get
        {
            var now = DateTime.UtcNow;

            return IsActiveAt(now) &&
                   EndDate - now <= TimeSpan.FromDays(7);
        }
    }

    [NotMapped]
    public string LifecycleStatus =>
        GetLifecycleStatus(DateTime.UtcNow);

    // ============================================
    // AUTOMATIC SUBSCRIPTION STATUS METHODS
    // ============================================

    // These methods are intended for in-memory use.
    // For EF Core database queries, use mapped properties
    // directly inside Where expressions.

    public bool IsActiveAt(DateTime utcNow)
    {
        EnsureUtcTimestamp(utcNow);

        return HasValidSubscriptionPeriod &&
               !IsSuperseded &&
               Status == "Active" &&
               StartDate <= utcNow &&
               EndDate > utcNow;
    }

    public string GetLifecycleStatus(DateTime utcNow)
    {
        EnsureUtcTimestamp(utcNow);

        // A replaced subscription must never become
        // active again simply because its dates are valid.

        if (IsSuperseded)
        {
            return "Superseded";
        }

        // Invalid subscription periods cannot grant access.

        if (!HasValidSubscriptionPeriod)
        {
            return "Invalid";
        }

        // Preserve explicit restrictions.

        if (Status == "Cancelled" || Status == "Canceled")
        {
            return "Cancelled";
        }

        if (Status == "Suspended")
        {
            return "Suspended";
        }

        if (Status == "Revoked")
        {
            return "Revoked";
        }

        if (Status == "Inactive")
        {
            return "Inactive";
        }

        if (Status == "Expired")
        {
            return "Expired";
        }

        // Fail closed for unknown or unsupported statuses.

        if (Status != "Active")
        {
            return "Inactive";
        }

        // Automatically detect a scheduled subscription.
        // Existing persisted Active status is preserved.

        if (StartDate > utcNow)
        {
            return "Scheduled";
        }

        // Automatically detect expiry without requiring
        // a background job to update the persisted status.

        if (EndDate <= utcNow)
        {
            return "Expired";
        }

        if (IsActiveAt(utcNow))
        {
            return "Active";
        }

        return "Inactive";
    }

    public int GetRemainingDays(DateTime utcNow)
    {
        EnsureUtcTimestamp(utcNow);

        // Only currently active subscriptions have
        // remaining usable subscription days.

        if (!IsActiveAt(utcNow))
        {
            return 0;
        }

        var remaining = EndDate - utcNow;

        return Math.Max(
            0,
            (int)Math.Ceiling(remaining.TotalDays));
    }

    private static void EnsureUtcTimestamp(DateTime utcNow)
    {
        if (utcNow.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "The supplied timestamp must be UTC.",
                nameof(utcNow));
        }
    }

    // ============================================
    // SUBSCRIPTION VALIDATION
    // ============================================

    // EF Core SaveChanges does not automatically invoke
    // IValidatableObject.
    // Controllers and services must enforce these rules.

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (HospitalId <= 0)
        {
            yield return new ValidationResult(
                "A valid clinic is required.",
                new[] { nameof(HospitalId) });
        }

        if (SubscriptionPlanId <= 0)
        {
            yield return new ValidationResult(
                "A valid subscription plan is required.",
                new[] { nameof(SubscriptionPlanId) });
        }

        if (!HasValidSubscriptionPeriod)
        {
            yield return new ValidationResult(
                "EndDate must be later than StartDate.",
                new[]
                {
                    nameof(StartDate),
                    nameof(EndDate)
                });
        }

        if (!IncludesCms)
        {
            yield return new ValidationResult(
                "CMS must be included in every clinic subscription.",
                new[] { nameof(IncludesCms) });
        }

        if (string.IsNullOrWhiteSpace(Status))
        {
            yield return new ValidationResult(
                "Subscription status is required.",
                new[] { nameof(Status) });
        }

        if (Amount < 0m ||
            Amount > 999999999m ||
            decimal.Round(Amount, 2) != Amount)
        {
            yield return new ValidationResult(
                "Subscription amount must be valid and have a maximum of two decimal places.",
                new[] { nameof(Amount) });
        }

        // ========================================
        // PURCHASED LIMIT VALIDATION
        // ========================================

        if (PurchasedMaxBranches < 1 ||
            PurchasedMaxBranches > 10000)
        {
            yield return new ValidationResult(
                "PurchasedMaxBranches must be between 1 and 10000.",
                new[] { nameof(PurchasedMaxBranches) });
        }

        if (PurchasedDailyAppointmentLimit < 1 ||
            PurchasedDailyAppointmentLimit > 1000000)
        {
            yield return new ValidationResult(
                "PurchasedDailyAppointmentLimit must be between 1 and 1000000.",
                new[] { nameof(PurchasedDailyAppointmentLimit) });
        }

        // ========================================
        // SUPERSEDED SUBSCRIPTION VALIDATION
        // ========================================

        if (SupersededAt.HasValue &&
            SupersededAt.Value < StartDate)
        {
            yield return new ValidationResult(
                "SupersededAt cannot be earlier than StartDate.",
                new[] { nameof(SupersededAt) });
        }

        if (SupersededBySubscriptionId.HasValue &&
            SupersededBySubscriptionId.Value <= 0)
        {
            yield return new ValidationResult(
                "A valid replacement subscription ID is required.",
                new[] { nameof(SupersededBySubscriptionId) });
        }

        if (SupersededBySubscriptionId.HasValue &&
            SupersededBySubscriptionId.Value == Id &&
            Id > 0)
        {
            yield return new ValidationResult(
                "A subscription cannot supersede itself.",
                new[] { nameof(SupersededBySubscriptionId) });
        }

        if (SupersededBySubscriptionId.HasValue &&
            !SupersededAt.HasValue)
        {
            yield return new ValidationResult(
                "A replacement subscription requires a superseded timestamp.",
                new[]
                {
                    nameof(SupersededAt),
                    nameof(SupersededBySubscriptionId)
                });
        }
    }
}
