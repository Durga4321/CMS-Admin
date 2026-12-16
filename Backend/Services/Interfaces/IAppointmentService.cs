using AuthDemo.DTOs;

namespace AuthDemo.Services.Interfaces;

public sealed record AppointmentBookingResult(
    int AppointmentId,
    int BillingId,
    int? BranchId,
    string TokenNumber,
    decimal ConsultationFee,
    string PaymentMode,
    string PaymentStatus);

public interface IAppointmentService
{
    // =====================================================
    // CREATE APPOINTMENT
    // =====================================================

    Task<AppointmentBookingResult> CreateAsync(
        BookSlotDto dto,
        int hospitalId
    );

    // =====================================================
    // GET ALL APPOINTMENTS
    // =====================================================

    Task<List<AppointmentResponseDto>>
        GetAllAsync(
            int hospitalId,
            int? doctorId = null
        );

    // =====================================================
    // UPDATE STATUS
    // =====================================================

    Task<bool>
        UpdateStatusAsync(
            int id,
            string status,
            int hospitalId
        );
    //======//
    //method//
    //========//
    Task<List<AppointmentResponseDto>>
    GetByBranchAsync(
        int hospitalId,
        int branchId
    );
}