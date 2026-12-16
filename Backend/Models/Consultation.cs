namespace AuthDemo.Models;

public class Consultation
{
    public int Id { get; set; }

    // =====================================================
    // APPOINTMENT
    // =====================================================

    public int AppointmentId
    { get; set; }

    public Appointment Appointment
    { get; set; } = null!;

    // =====================================================
    // PATIENT
    // =====================================================

    public int PatientId
    { get; set; }

    public Patient Patient
    { get; set; } = null!;

    // =====================================================
    // DOCTOR NOTES
    // =====================================================

    public string Diagnosis
    { get; set; } = null!;

    public string ClinicalNotes
    { get; set; } = null!;

    // =====================================================
    // MULTI HOSPITAL SUPPORT
    // =====================================================

    public int HospitalId
    { get; set; }

    public Hospital Hospital
    { get; set; } = null!;

    // =====================================================
    // CREATED DATE
    // =====================================================

    public DateTime CreatedAt
    { get; set; }
        = DateTime.UtcNow;
}