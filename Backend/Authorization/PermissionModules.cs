namespace AuthDemo.Authorization;

/// <summary>
/// Central list of modules controlled by Admin and staff permissions.
/// When permission rows do not yet exist, access defaults to TRUE.
/// An Admin or SuperAdmin can still explicitly save false values for any module/action.
/// </summary>
public static class PermissionModules
{
    public static readonly string[] AdminModules =
    {
        "Dashboard",
        "Branches",
        "Doctors",
        "Receptionists",
        "Nurses",
        "Pharmacists",
        "Lab Technicians",
        "Lab Files",
        "Patients",
        "Appointments",
        "Schedule Settings",
        "Roles & Permissions",
        "User Management",
        "Settings",
        "Reports"
    };

    public static readonly string[] All =
    {
        "Dashboard",
        "Appointments",
        "Patients",
        "Billing",
        "Reports",
        "Schedule",
        "Prescriptions",
        "Vitals",
        "NursingNotes"
    };

    private static readonly IReadOnlyDictionary<string, string[]> StaffModulesByRole =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Doctor"] = new[] { "Dashboard", "Consultation", "Prescription", "Appointments", "My Schedule" },
            ["Receptionist"] = new[] { "Reception Dashboard", "Patients", "Appointments", "Book Appointment", "Billing" },
            ["Nurse"] = new[] { "Nurse Dashboard", "Patients", "Medical History", "Appointments", "Book Appointment", "Online Bookings", "Offline Bookings", "Billing" },
            ["LabTechnician"] = new[] { "Lab Dashboard", "Patients", "Diagnosis Tests", "Sample Collection", "Create Report", "Reports" },
            ["Pharmacist"] = new[] { "Dashboard", "Medicines", "Stock", "Billing", "Prescriptions" }
        };

    public static IReadOnlyList<string> GetDefaultModulesForRole(string? role) =>
        !string.IsNullOrWhiteSpace(role) && StaffModulesByRole.TryGetValue(role.Trim(), out var modules)
            ? modules
            : All;
}
