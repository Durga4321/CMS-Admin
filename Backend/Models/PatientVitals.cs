namespace AuthDemo.Models;

public class PatientVitals
{
    public int Id { get; set; }

    public int AppointmentId { get; set; }

    public Appointment Appointment { get; set; } = null!;

    public int PatientId { get; set; }

    public Patient Patient { get; set; } = null!;

    public string Symptoms { get; set; } = null!;

    public string BloodPressure { get; set; } = null!;

    public string SugarLevel { get; set; } = null!;

    public string Temperature { get; set; } = null!;

    public string Weight { get; set; } = null!;

    public string PulseRate { get; set; } = null!;

    public string RespiratoryRate { get; set; } = null!;

    public int HospitalId { get; set; }

    public Hospital Hospital { get; set; } = null!;

    public DateTime CreatedAt { get; set; }
        = DateTime.UtcNow;
}