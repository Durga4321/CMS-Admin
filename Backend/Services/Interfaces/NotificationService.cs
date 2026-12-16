using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;
using System.Threading;
using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace AuthDemo.Services;

public class NotificationService
{
    private readonly IConfiguration _config;
    private readonly AppDbContext _context;
    private readonly IHostEnvironment? _environment;

    public NotificationService(IConfiguration config, AppDbContext context, IHostEnvironment? environment = null)
    {
        _config = config;
        _context = context;
        _environment = environment;
    }

    // Existing email functionality, with resource disposal and basic configuration validation.
    public async Task SendEmail(string to, string subject, string body)
    {
        if (string.IsNullOrWhiteSpace(to))
            throw new ArgumentException("Recipient email is required.", nameof(to));

        var host = _config["EmailSettings:Host"];
        var sender = _config["EmailSettings:Email"];
        var password = _config["EmailSettings:Password"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(sender) ||
            string.IsNullOrWhiteSpace(password) ||
            !int.TryParse(_config["EmailSettings:Port"], out var port))
            throw new InvalidOperationException("EmailSettings SMTP configuration is incomplete.");

        using var smtp = new SmtpClient(host)
        {
            Port = port,
            Credentials = new NetworkCredential(sender, password),
            EnableSsl = true
        };
        using var mail = new MailMessage(sender, to, subject, body);
        await smtp.SendMailAsync(mail);
    }

    // For platform subscription events. Super Admin sees these in the dashboard.
    // Optionally include the specific pharmacy Admin as an additional recipient.
    public Task<Notification> SendSubscriptionNotificationAsync(
        string title,
        string message,
        int? pharmacyAdminUserId = null)
    {
        return SaveNotificationAsync(
            title,
            message,
            targetRoles: "SuperAdmin",
            targetUserIds: pharmacyAdminUserId.HasValue
                ? new[] { pharmacyAdminUserId.Value }
                : null);
    }

    // For pharmacy-specific events such as billing, appointments and stock alerts.
    // A concrete recipient is required: TargetRoles="Admin" alone would expose
    // one pharmacy's operational notifications to other pharmacies' Admins.
    public Task<Notification> SendPharmacyAdminNotificationAsync(
        int pharmacyAdminUserId,
        string title,
        string message)
    {
        if (pharmacyAdminUserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(pharmacyAdminUserId));

        return SaveNotificationAsync(
            title,
            message,
            targetRoles: null,
            targetUserIds: new[] { pharmacyAdminUserId });
    }

    // General targeted notification; no global/untargeted dashboard broadcasts.
    public async Task<Notification> SaveNotificationAsync(
        string title,
        string message,
        string? targetRoles,
        IEnumerable<int>? targetUserIds = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Notification title is required.", nameof(title));
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("Notification message is required.", nameof(message));

        var userIds = targetUserIds?.Distinct().ToArray() ?? Array.Empty<int>();
        if (userIds.Any(id => id <= 0))
            throw new ArgumentException("All recipient user IDs must be positive.", nameof(targetUserIds));
        if (string.IsNullOrWhiteSpace(targetRoles) && userIds.Length == 0)
            throw new ArgumentException("A target role or at least one user ID is required.");

        var notification = new Notification
        {
            Title = title.Trim(),
            Message = message.Trim(),
            TargetRoles = string.IsNullOrWhiteSpace(targetRoles) ? null : targetRoles.Trim(),
            TargetUsers = userIds.Length == 0 ? null : string.Join(",", userIds),
            IsRead = false,
            IsSent = true,
            CreatedAt = DateTime.UtcNow
        };

        _context.Notifications.Add(notification);
        await _context.SaveChangesAsync();
        return notification;
    }

    // Invoke only after the payment allocation transaction has committed, using
    // a fresh service scope. No SMTP calls or changes to financial records here.
    // Repeated calls recreate missing dashboard notices, not billing credits.
    public async Task<int> PublishAppointmentPaymentAsync(
        int hospitalId, long appointmentPaymentId, CancellationToken ct = default)
    {
        if (hospitalId <= 0 || appointmentPaymentId <= 0)
            throw new ArgumentOutOfRangeException(nameof(appointmentPaymentId));
        if (_context.Database.CurrentTransaction != null || _context.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Use a clean scope after payment commit.");

        await using var tx = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, ct);
        var attempt = await _context.PatientAppointmentPayments.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == appointmentPaymentId &&
                x.HospitalId == hospitalId, ct);
        if (attempt == null || attempt.Provider != "Cashfree" || !IsFinancialEnvironmentAllowed(attempt.Mode) ||
            !attempt.GatewayPaymentVerified || !attempt.MerchantIdentityVerified ||
            !attempt.AllocationCompleted || attempt.AllocationCompletedAtUtc == null ||
            attempt.GatewayPaymentVerifiedAtUtc == null || attempt.MerchantIdentityVerifiedAtUtc == null ||
            attempt.RequiresManualReview || attempt.Status != "Captured" ||
            attempt.Amount <= 0m || decimal.Round(attempt.Amount, 2) != attempt.Amount || attempt.Currency != "INR" ||
            attempt.VerifiedPaymentAmount != attempt.Amount ||
            attempt.CashfreeCredentialId is null or <= 0 ||
            attempt.BranchId is null or <= 0 || attempt.BillingId is null or <= 0 ||
            attempt.HospitalPaymentTransactionId is null or <= 0 ||
            string.IsNullOrWhiteSpace(attempt.HospitalLocalOrderId) ||
            attempt.LocalOrderId != attempt.HospitalLocalOrderId ||
            string.IsNullOrWhiteSpace(attempt.GatewayOrderId) ||
            string.IsNullOrWhiteSpace(attempt.GatewayPaymentId))
            return 0;

        var order = await _context.HospitalPaymentOrders.AsNoTracking()
            .SingleOrDefaultAsync(x => x.LocalOrderId == attempt.HospitalLocalOrderId &&
                x.HospitalId == hospitalId, ct);
        var payment = await _context.HospitalPaymentTransactions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == attempt.HospitalPaymentTransactionId &&
                x.HospitalId == hospitalId, ct);
        if (order == null || payment == null || order.Mode != attempt.Mode ||
            order.Status != "Captured" || order.Currency != "INR" || order.CashfreeCredentialId != attempt.CashfreeCredentialId ||
            order.PatientId != attempt.PatientId || order.BranchId != attempt.BranchId ||
            order.BillingId != attempt.BillingId || order.Amount != attempt.Amount ||
            order.GatewayOrderId != attempt.GatewayOrderId ||
            order.GatewayPaymentId != attempt.GatewayPaymentId ||
            payment.HospitalPaymentOrderId != order.Id || payment.Mode != attempt.Mode ||
            payment.Status != "Captured" || payment.PaymentSource != "Order" ||
            payment.HospitalPaymentQrId != null || payment.Amount != attempt.Amount ||
            payment.BillingId != attempt.BillingId || payment.GatewayOrderId != order.GatewayOrderId ||
            payment.GatewayPaymentId != attempt.GatewayPaymentId)
            return 0;

        var credential = await _context.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == attempt.CashfreeCredentialId, ct);
        if (credential == null || !credential.IsVerified || !credential.HasStoredCredentials() ||
            !credential.MatchesHistoricalPayment(CashfreeMerchantCredential.MerchantTypeHospital,
                hospitalId, attempt.Mode))
            return 0;

        var ledger = await _context.BillingPaymentTransactions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == payment.BillingPaymentTransactionId &&
                x.HospitalId == hospitalId && x.BillingId == attempt.BillingId, ct);
        if (ledger == null || ledger.BranchId != attempt.BranchId || ledger.Status != "Paid" ||
            ledger.PaymentMethod != "Cashfree" || ledger.ReferenceNumber != attempt.GatewayPaymentId ||
            ledger.Amount != attempt.Amount)
            return 0;

        var bill = await _context.Billings.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == attempt.BillingId && x.HospitalId == hospitalId && x.BranchId == attempt.BranchId &&
            x.PatientId == attempt.PatientId && x.AppointmentId == attempt.AppointmentId &&
            x.BillingType == "OP", ct);
        var appointmentExists = await _context.Appointments.AsNoTracking().AnyAsync(x =>
            x.Id == attempt.AppointmentId && x.HospitalId == hospitalId &&
            x.PatientId == attempt.PatientId && x.BranchId == attempt.BranchId, ct);
        if (bill == null || !appointmentExists) return 0;

        // Explicit user IDs prevent broadcasting to admins of other hospitals.
        var recipients = await _context.Users.AsNoTracking().Where(x =>
            x.IsActive && x.HospitalId == hospitalId && x.Role == "Admin")
            .Select(x => x.Id).Distinct().ToListAsync(ct);
        var title = PaymentModePolicy.GetNotificationTitle("Appointment payment received", attempt.Mode);
        var message = PaymentModePolicy.GetNotificationMessage(FormattableString.Invariant(
            $"Cashfree payment INR {attempt.Amount:F2} recorded for appointment {attempt.AppointmentId}, invoice {bill.Id}, transaction {payment.Id}."), attempt.Mode);
        if (!IsFinancialEnvironmentAllowed(attempt.Mode)) return 0;
        var count = 0;
        foreach (var userId in recipients)
        {
            var target = userId.ToString(CultureInfo.InvariantCulture);
            // Exact event text and recipient form a stable local deduplication key.
            // Serializable isolation protects concurrent calls to this method.
            if (await _context.Notifications.AnyAsync(x => x.PatientId == null &&
                x.TargetUsers == target && x.TargetRoles == null &&
                x.Title == title && x.Message == message, ct)) continue;
            _context.Notifications.Add(new Notification
            {
                Title = title,
                Message = message,
                TargetUsers = target,
                IsRead = false,
                IsSent = true,
                CreatedAt = DateTime.UtcNow
            });
            count++;
        }
        await _context.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return count;
    }
    private bool IsFinancialEnvironmentAllowed(string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_config, _context, mode, _environment);
}
