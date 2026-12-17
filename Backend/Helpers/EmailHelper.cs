using System;
using System.Globalization;
using System.Net;
using System.Threading.Tasks;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using AuthDemo.Data;
using AuthDemo.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Helpers;

public class EmailHelper
{
    private readonly IConfiguration _config;
    private readonly ILogger<EmailHelper>? _logger;
    private readonly IHostEnvironment? _environment;
    private readonly IServiceScopeFactory? _scopeFactory;

    public EmailHelper(
        IConfiguration config,
        ILogger<EmailHelper>? logger = null,
        IHostEnvironment? environment = null,
        IServiceScopeFactory? scopeFactory = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _logger = logger;
        _environment = environment;
        _scopeFactory = scopeFactory;
    }

    public async Task SendEmail(string toEmail, string otp)
    {
        if (string.IsNullOrWhiteSpace(otp) || otp.Length != 6 ||
            !System.Linq.Enumerable.All(otp, char.IsDigit))
            throw new ArgumentException("A six-digit OTP is required.", nameof(otp));

        var body = $@"
            <h2>Clinic Management System - Password Verification</h2>
            <p>Use this one-time code to verify your email and set or reset your password:</p>
            <h1 style=""letter-spacing:4px"">{WebUtility.HtmlEncode(otp)}</h1>
            <p>This code expires in <strong>10 minutes</strong>.</p>
            <p>If you did not request this code, you can ignore this email.</p>
            <p>Regards,<br/>Clinic Management Team</p>";

        await SendHtmlAsync(toEmail, "Clinic Management System - Password Verification OTP", body);
    }

    public async Task SendAdminRegistrationOtp(string toEmail, string otp)
    {
        if (string.IsNullOrWhiteSpace(otp) || otp.Length != 6 ||
            !System.Linq.Enumerable.All(otp, char.IsDigit))
            throw new ArgumentException("A six-digit OTP is required.", nameof(otp));

        var body = $@"
            <h2>Verify your CMS Admin account</h2>
            <p>Use this one-time code to verify your email address:</p>
            <h1 style=""letter-spacing:4px"">{WebUtility.HtmlEncode(otp)}</h1>
            <p>This code expires in <strong>10 minutes</strong>.</p>
            <p>If you did not create this account, ignore this email.</p>
            <p>Regards,<br/>Clinic Management Team</p>";

        await SendHtmlAsync(toEmail, "Verify your CMS Admin account", body);
    }

    public async Task SendAdminCredentials(string toEmail, string tempPassword)
    {
        if (string.IsNullOrWhiteSpace(tempPassword))
            throw new ArgumentException("Temporary password is required.", nameof(tempPassword));

        var loginUrl = FirstNonEmpty("App:AdminLoginUrl", "Smtp:AdminLoginUrl");
        var loginLine = Uri.TryCreate(loginUrl, UriKind.Absolute, out var parsedUrl) &&
                        (parsedUrl.Scheme == Uri.UriSchemeHttps || parsedUrl.Scheme == Uri.UriSchemeHttp)
            ? $"<p>Login page: <a href=\"{WebUtility.HtmlEncode(parsedUrl.AbsoluteUri)}\">{WebUtility.HtmlEncode(parsedUrl.AbsoluteUri)}</a></p>"
            : string.Empty;

        var body = $@"
            <h2>Welcome to Clinic Management System</h2>
            <p>Your Admin account has been created successfully.</p>
            <p><strong>Email:</strong> {WebUtility.HtmlEncode(toEmail)}</p>
            <p><strong>Temporary Password:</strong> {WebUtility.HtmlEncode(tempPassword)}</p>
            {loginLine}
            <p>Please log in and change your password immediately.</p>
            <p>If you did not expect this account, contact your administrator.</p>
            <p>Regards,<br/>Clinic Management Team</p>";

        await SendHtmlAsync(toEmail, "Welcome to Clinic Management System", body);
    }

    public async Task SendStaffCredentials(
        string toEmail, string name, string role, string temporaryPassword)
    {
        if (string.IsNullOrWhiteSpace(temporaryPassword))
            throw new ArgumentException("Temporary password is required.", nameof(temporaryPassword));

        var body = $@"
            <h2>Welcome to Clinic Management System</h2>
            <p>Dear {WebUtility.HtmlEncode(name)},</p>
            <p>Your <strong>{WebUtility.HtmlEncode(role)}</strong> account has been created successfully.</p>
            <p><strong>Email:</strong> {WebUtility.HtmlEncode(toEmail)}</p>
            <p><strong>Temporary Password:</strong> {WebUtility.HtmlEncode(temporaryPassword)}</p>
            <p>Please log in and change your password immediately.</p>
            <p>Regards,<br/>Clinic Management Team</p>";

        await SendHtmlAsync(toEmail, $"{role} account created - Clinic Management System", body);
    }

    public async Task SendAppointmentConfirmation(
        string toEmail,
        string patientName,
        string hospitalName,
        string? DoctorName,
        string tokenNumber,
        DateTime appointmentDate,
        TimeSpan appointmentTime)
    {
        var safeHospital = WebUtility.HtmlEncode(hospitalName);
        var formattedDate = appointmentDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        var formattedTime = appointmentTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

        var body = $@"
            <h2>Appointment Confirmation</h2>
            <p>Dear {WebUtility.HtmlEncode(patientName)},</p>
            <p>Your appointment has been booked successfully.</p>
            <p><strong>Hospital:</strong> {safeHospital}</p>
            <p><strong>Token Number:</strong> {WebUtility.HtmlEncode(tokenNumber)}</p>
            <p><strong>Doctor Name:</strong> {WebUtility.HtmlEncode(DoctorName)}</p>
            <p><strong>Date:</strong> {formattedDate}</p>
            <p><strong>Time:</strong> {formattedTime}</p>
            <p>Thank you,<br/>{safeHospital}</p>";

        await SendHtmlAsync(toEmail, "Appointment Booked Successfully", body);
    }

    // Transport only: the caller must load the committed Test or Live payment and
    // verify merchant, ledger, recipient and notification deduplication first.
    // Never call from inside the financial transaction or from a raw webhook.
    public async Task SendVerifiedAppointmentPaymentConfirmationAsync(
        string toEmail,
        string patientName,
        string hospitalName,
        string? doctorName,
        string tokenNumber,
        DateTime appointmentDate,
        TimeSpan appointmentTime,
        int appointmentId,
        long appointmentPaymentId,
        decimal amount,
        string currency,
        string mode,
        bool gatewayPaymentVerified,
        bool allocationCompleted)
    {
        if (mode is not ("Test" or "Live") || !gatewayPaymentVerified || !allocationCompleted)
            throw new InvalidOperationException("A verified and allocated Cashfree payment is required.");

        // This transport helper cannot verify the actual database connection.
        // The caller must enforce database isolation against the committed ledger.
        if (!PaymentModePolicy.IsFinancialEnvironmentConfigured(_config, mode, _environment))
            throw new InvalidOperationException("Payment email mode does not match the deployment isolation configuration.");

        var isSandbox = mode == "Test";
        if (isSandbox)
        {
            // Do not redirect patient information to another mailbox.
            // Only synthetic test patients using the configured SMTP account are eligible.
            var testRecipient = FirstNonEmpty("EmailSettings:Email", "Smtp:Username");
            if (string.IsNullOrWhiteSpace(testRecipient) ||
                !string.Equals(toEmail?.Trim(), testRecipient, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Sandbox payment emails are restricted to the configured SMTP test account.");
        }

        if (appointmentId <= 0 || appointmentPaymentId <= 0 || amount <= 0m ||
            decimal.Round(amount, 2) != amount || currency != "INR")
            throw new ArgumentException("Invalid appointment payment details.");

        if (appointmentTime < TimeSpan.Zero || appointmentTime >= TimeSpan.FromDays(1))
            throw new ArgumentOutOfRangeException(nameof(appointmentTime));

        var safeHospital = WebUtility.HtmlEncode(hospitalName);
        var safeDoctor = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(doctorName)
            ? "Not specified" : doctorName);
        var date = appointmentDate.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        var time = appointmentTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        var formattedAmount = amount.ToString("0.00", CultureInfo.InvariantCulture);
        var heading = isSandbox ? "TEST - Appointment Payment Confirmation" : "Appointment Payment Confirmation";
        var confirmation = isSandbox
            ? "Sandbox payment verified and recorded in the test system. No real money was transferred."
            : "Your Cashfree payment has been verified and recorded.";
        var amountLabel = isSandbox ? "Simulated payment amount" : "Amount received";

        var body = $@"
            <h2>{heading}</h2>
            <p>Dear {WebUtility.HtmlEncode(patientName)},</p>
            <p>{confirmation}</p>
            <p><strong>Hospital:</strong> {safeHospital}</p>
            <p><strong>Appointment ID:</strong> {appointmentId}</p>
            <p><strong>Payment reference:</strong> {appointmentPaymentId}</p>
            <p><strong>{amountLabel}:</strong> INR {formattedAmount}</p>
            <p><strong>Token Number:</strong> {WebUtility.HtmlEncode(tokenNumber)}</p>
            <p><strong>Doctor:</strong> {safeDoctor}</p>
            <p><strong>Date:</strong> {date}</p>
            <p><strong>Time:</strong> {time}</p>
            <p>Please check your appointment status in the patient portal.</p>
            <p>Thank you,<br/>{safeHospital}</p>";

        await SendHtmlAsync(toEmail!, isSandbox ? "TEST - Appointment Payment Received" : "Appointment Payment Received", body);
    }

    private string? FirstNonEmpty(params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = _config[key];
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }
        return null;
    }

    private async Task SendHtmlAsync(string toEmail, string subject, string htmlBody)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
            throw new ArgumentException("Recipient email is required.", nameof(toEmail));

        var username = FirstNonEmpty("Smtp:Username", "EmailSettings:Username", "EmailSettings:Email");
        var password = FirstNonEmpty("Smtp:Password", "EmailSettings:Password");
        var host = FirstNonEmpty("Smtp:Host", "EmailSettings:Host");
        var portText = FirstNonEmpty("Smtp:Port", "EmailSettings:Port");
        var fromEmail = FirstNonEmpty("Smtp:FromEmail", "EmailSettings:FromEmail", "EmailSettings:Email") ?? username;
        var fromName = FirstNonEmpty("Smtp:FromName", "EmailSettings:FromName") ?? "Clinic Management System";

        // Fall back to SuperAdmin-configured Email Settings in the database when
        // SMTP credentials are not supplied via environment variables / appsettings.
        if ((string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password)) &&
            _scopeFactory != null)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<AppDbContext>();
            var dbSetting = db != null
                ? await db.Settings.AsNoTracking().FirstOrDefaultAsync()
                : null;

            if (dbSetting != null)
            {
                var dbEnabled =
                    dbSetting.EmailNotificationsEnabled ||
                    string.IsNullOrWhiteSpace(dbSetting.EmailStatus) ||
                    string.Equals(dbSetting.EmailStatus, "Enabled", StringComparison.OrdinalIgnoreCase);

                if (dbEnabled &&
                    !string.IsNullOrWhiteSpace(dbSetting.SmtpUsername) &&
                    !string.IsNullOrWhiteSpace(dbSetting.SmtpPassword))
                {
                    if (string.IsNullOrWhiteSpace(username))
                        username = dbSetting.SmtpUsername.Trim();
                    if (string.IsNullOrWhiteSpace(password))
                        password = dbSetting.SmtpPassword;
                    if (!string.IsNullOrWhiteSpace(dbSetting.SmtpHost))
                        host = dbSetting.SmtpHost.Trim();
                    if (dbSetting.SmtpPort is > 0 and <= 65535)
                        portText = dbSetting.SmtpPort.Value.ToString(CultureInfo.InvariantCulture);
                    if (!string.IsNullOrWhiteSpace(dbSetting.FromEmail))
                        fromEmail = dbSetting.FromEmail.Trim();
                    else if (string.IsNullOrWhiteSpace(fromEmail))
                        fromEmail = username;
                    if (string.IsNullOrWhiteSpace(FirstNonEmpty("Smtp:FromName", "EmailSettings:FromName")) &&
                        !string.IsNullOrWhiteSpace(dbSetting.SenderName))
                        fromName = dbSetting.SenderName.Trim();
                }
            }
        }

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password) ||
            string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromEmail) ||
            !int.TryParse(portText, out var port) || port < 1 || port > 65535)
        {
            _logger?.LogError(
                "SMTP settings missing or invalid. HostPresent={HostPresent}, PortValid={PortValid}, UsernamePresent={UsernamePresent}, PasswordPresent={PasswordPresent}, FromPresent={FromPresent}",
                !string.IsNullOrWhiteSpace(host),
                int.TryParse(portText, out var configuredPort) && configuredPort > 0 && configuredPort <= 65535,
                !string.IsNullOrWhiteSpace(username),
                !string.IsNullOrWhiteSpace(password),
                !string.IsNullOrWhiteSpace(fromEmail));
            throw new InvalidOperationException("SMTP settings are missing or invalid. Check application configuration.");
        }

        // Default: port 465 uses implicit TLS; other ports require STARTTLS.
        // Optional Smtp:Security values: Auto, StartTls, SslOnConnect.
        var securityText = FirstNonEmpty("Smtp:Security", "EmailSettings:Security");
        var security = port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        if (!string.IsNullOrWhiteSpace(securityText))
        {
            if (securityText.Equals("SslOnConnect", StringComparison.OrdinalIgnoreCase) ||
                securityText.Equals("Ssl", StringComparison.OrdinalIgnoreCase))
                security = SecureSocketOptions.SslOnConnect;
            else if (securityText.Equals("StartTls", StringComparison.OrdinalIgnoreCase))
                security = SecureSocketOptions.StartTls;
            else if (securityText.Equals("Auto", StringComparison.OrdinalIgnoreCase))
                security = SecureSocketOptions.Auto;
            else
                throw new InvalidOperationException("Invalid Smtp:Security value. Use Auto, StartTls, or SslOnConnect.");
        }

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(fromName, fromEmail));
        message.To.Add(MailboxAddress.Parse(toEmail.Trim()));
        message.Subject = subject;
        message.Body = new TextPart("html") { Text = htmlBody };

        using var smtp = new SmtpClient { Timeout = 30000 };
        try
        {
            _logger?.LogInformation("Connecting to SMTP host {Host}:{Port} with {Security}", host, port, security);
            await smtp.ConnectAsync(host, port, security);
            await smtp.AuthenticateAsync(username, password);
            await smtp.SendAsync(message);
            await smtp.DisconnectAsync(true);
            _logger?.LogInformation("SMTP accepted message for recipient; subject {Subject}", subject);
        }
        catch (MailKit.Security.AuthenticationException ex)
        {
            _logger?.LogError(ex, "SMTP authentication failed at {Host}:{Port}. Verify username, app password and account security settings.", host, port);
            throw new InvalidOperationException("SMTP authentication failed. Check the configured username and app password.", ex);
        }
        catch (SmtpCommandException ex)
        {
            _logger?.LogError(ex, "SMTP server rejected command at {Host}:{Port}; status {StatusCode}; error {ErrorCode}", host, port, ex.StatusCode, ex.ErrorCode);
            throw new InvalidOperationException("SMTP server rejected the email. Check application logs for the server response.", ex);
        }
        catch (SmtpProtocolException ex)
        {
            _logger?.LogError(ex, "SMTP protocol error at {Host}:{Port}", host, port);
            throw new InvalidOperationException("SMTP protocol error. Verify host, port and TLS mode.", ex);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "SMTP connection or send failed at {Host}:{Port} using {Security}", host, port, security);
            throw new InvalidOperationException("Email could not be sent. Check SMTP connectivity and application logs.", ex);
        }
    }
}
