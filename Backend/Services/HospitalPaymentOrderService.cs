using System;
using System.Data;
using System.Globalization;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace AuthDemo.Services;

/// <summary>
/// Creates hospital-specific Cashfree payment orders.
///
/// The caller must authorize access to the billing record
/// before invoking this service.
///
/// This service does not capture payments, reconcile payments,
/// or allocate money to invoices.
/// </summary>
public sealed class HospitalPaymentOrderService
{
    private readonly AppDbContext _db;
    private readonly HospitalCashfreeGatewayService _gateway;
    private readonly ILogger<HospitalPaymentOrderService> _logger;
    private readonly IConfiguration? _configuration;
    private readonly IHostEnvironment? _environment;

    public HospitalPaymentOrderService(
        AppDbContext db,
        HospitalCashfreeGatewayService gateway,
        ILogger<HospitalPaymentOrderService> logger,
        IConfiguration? configuration = null,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _gateway = gateway;
        _logger = logger;
        _configuration = configuration;
        _environment = environment;
    }

    public Task<IActionResult> CreateAsync(
        int hospitalId, Billing bill, decimal? amount, string? idempotencyKey)
        => CreateAsync(hospitalId, bill, amount, idempotencyKey, CancellationToken.None);

    public Task<IActionResult> CreateAsync(
        int hospitalId, Billing bill, decimal? amount, string? idempotencyKey, CancellationToken ct)
        => CreateCoreAsync(hospitalId, bill, amount, idempotencyKey,
            false, null, null, ct);

    // A QR uses the same order and invoice reservation, not a second QR ledger.
    // The caller must authorize the invoice and use a stable idempotency key.
    public Task<IActionResult> CreateDynamicQrAsync(
        int hospitalId, Billing bill, decimal amount, string idempotencyKey,
        string desktopBrowser, string desktopOs, CancellationToken ct = default)
        => CreateCoreAsync(hospitalId, bill, amount, idempotencyKey,
            true, desktopBrowser, desktopOs, ct);

    // Caller must authenticate the patient and enforce appointment ownership.
    // Reuse the same invoice reservation and gateway order as staff checkout.
    public async Task<IActionResult> CreateForAppointmentAsync(
        int hospitalId, int patientId, int appointmentId,
        string idempotencyKey, CancellationToken ct = default)
    {
        if (hospitalId <= 0 || patientId <= 0 || appointmentId <= 0 ||
            string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
            return new BadRequestObjectResult(new { message = "Valid appointment context and stable idempotency key required." });

        var bills = await _db.Billings.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.AppointmentId == appointmentId &&
                x.BillingType == "OP")
            .Take(2).ToListAsync(ct);

        Billing bill;
        if (bills.Count == 1)
        {
            bill = bills[0];
            if (bill.PatientId != patientId)
                return new ConflictObjectResult(new { message = "Unique appointment invoice required." });
        }
        else if (bills.Count == 0)
        {
            // Legacy/online bookings without an OP invoice get one atomic OP bill under a serializable lock.
            await using var billCreationTx = await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);

            var lockedAppointment = (await _db.Appointments
                .FromSqlInterpolated($"SELECT * FROM Appointments WHERE Id = {appointmentId} AND HospitalId = {hospitalId} FOR UPDATE")
                .ToListAsync(ct))
                .SingleOrDefault();

            if (lockedAppointment == null ||
                lockedAppointment.PatientId != patientId ||
                lockedAppointment.BranchId is not > 0 ||
                string.Equals(lockedAppointment.PaymentStatus, "Paid", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lockedAppointment.Status, "Cancelled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lockedAppointment.Status, "Canceled", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lockedAppointment.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                return new ConflictObjectResult(new { message = "Appointment is not eligible for a new online payment." });
            }

            var recheckedBills = await _db.Billings.AsNoTracking()
                .Where(x => x.HospitalId == hospitalId && x.AppointmentId == appointmentId &&
                    x.BillingType == "OP")
                .Take(2).ToListAsync(ct);

            if (recheckedBills.Count > 1)
                return new ConflictObjectResult(new { message = "Unique appointment invoice required." });

            if (recheckedBills.Count == 1)
            {
                bill = recheckedBills[0];
                if (bill.PatientId != patientId)
                    return new ConflictObjectResult(new { message = "Unique appointment invoice required." });
                await billCreationTx.CommitAsync(ct);
                _db.Entry(lockedAppointment).State = EntityState.Detached;
            }
            else
            {
                var consultationFee = lockedAppointment.ConsultationFee > 0m
                    ? lockedAppointment.ConsultationFee
                    : await _db.Doctors.AsNoTracking()
                        .Where(d => d.Id == lockedAppointment.DoctorId && d.HospitalId == hospitalId)
                        .Select(d => d.Fees)
                        .FirstOrDefaultAsync(ct);

                if (consultationFee <= 0m || decimal.Round(consultationFee, 2) != consultationFee)
                    return new BadRequestObjectResult(new { message = "Appointment consultation fee must be greater than zero." });

                bill = new Billing
                {
                    AppointmentId = lockedAppointment.Id,
                    PatientId = patientId,
                    DoctorId = lockedAppointment.DoctorId,
                    HospitalId = hospitalId,
                    BranchId = lockedAppointment.BranchId,
                    BillingType = "OP",
                    ConsultationCharge = consultationFee,
                    LabCharge = 0m,
                    MedicineCharge = 0m,
                    SubTotal = consultationFee,
                    Discount = 0m,
                    TaxableAmount = consultationFee,
                    GstPercentage = 0m,
                    GstAmount = 0m,
                    TaxType = "None",
                    TotalAmount = consultationFee,
                    PaymentMode = "Cashfree",
                    Status = "Pending",
                    CreatedAt = DateTime.UtcNow
                };

                _db.Billings.Add(bill);
                await _db.SaveChangesAsync(ct);
                bill.InvoiceNumber = $"BILL-{bill.Id}";
                await _db.SaveChangesAsync(ct);
                await billCreationTx.CommitAsync(ct);
                _db.Entry(lockedAppointment).State = EntityState.Detached;
                _db.Entry(bill).State = EntityState.Detached;
            }
        }
        else
        {
            return new ConflictObjectResult(new { message = "Unique appointment invoice required." });
        }

        return await CreateCoreAsync(hospitalId, bill, null,
            idempotencyKey, false, null, null, ct, appointmentId);
    }

    private async Task<IActionResult> CreateCoreAsync(
        int hospitalId, Billing bill, decimal? amount, string? idempotencyKey,
        bool qr, string? desktopBrowser, string? desktopOs, CancellationToken ct,
        int? appointmentId = null)
    {
        ct.ThrowIfCancellationRequested();
        if (hospitalId <= 0 ||
            bill == null ||
            bill.HospitalId != hospitalId)
        {
            return new ForbidResult();
        }

        if (bill.TotalAmount <= 0)
        {
            return new BadRequestObjectResult(new
            {
                message = "Invoice total must be greater than zero."
            });
        }

        if (decimal.Round(bill.TotalAmount, 2) !=
            bill.TotalAmount)
        {
            return new BadRequestObjectResult(new
            {
                message = "Invoice total has invalid decimal precision."
            });
        }

        idempotencyKey = idempotencyKey?.Trim();

        if (string.IsNullOrWhiteSpace(idempotencyKey))
            idempotencyKey = null;

        // Reserve a private key namespace so checkout cannot reuse a QR order.
        if (idempotencyKey?.StartsWith("qr:", StringComparison.OrdinalIgnoreCase) == true)
            return new BadRequestObjectResult(new { message = "Reserved idempotency key prefix." });

        if (idempotencyKey?.StartsWith("appt:", StringComparison.OrdinalIgnoreCase) == true)
            return new BadRequestObjectResult(new { message = "Reserved idempotency key prefix." });

        if (appointmentId.HasValue)
        {
            if (idempotencyKey == null)
                return new BadRequestObjectResult(new { message = "Stable idempotency key required." });
            var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes($"{hospitalId}:{bill.PatientId}:{appointmentId}:{idempotencyKey}")));
            idempotencyKey = "appt:" + fingerprint;
        }

        if (qr)
        {
            if (idempotencyKey == null || idempotencyKey.Length > 97 ||
                desktopBrowser is not ("chrome" or "edge" or "firefox" or "safari" or "others") ||
                desktopOs is not ("windows" or "macos" or "linux" or "others"))
                return new BadRequestObjectResult(new { message = "QR requires a stable key (maximum 97 characters) and supported desktop browser and OS." });
            idempotencyKey = "qr:" + idempotencyKey;
        }

        if (idempotencyKey?.Length > 100)
        {
            return new BadRequestObjectResult(new
            {
                message = "IdempotencyKey cannot exceed 100 characters."
            });
        }

        if (amount.HasValue &&
            (amount.Value <= 0 ||
             decimal.Round(amount.Value, 2) != amount.Value))
        {
            return new BadRequestObjectResult(new
            {
                message = "Payment amount must be positive " +
                          "with at most two decimal places."
            });
        }

        // Check existing order for the same idempotency key.
        if (idempotencyKey != null && !appointmentId.HasValue)
        {
            var previous = await _db.HospitalPaymentOrders
                .AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.HospitalId == hospitalId &&
                    x.IdempotencyKey == idempotencyKey, ct);

            if (previous != null)
            {
                return ReuseExistingOrder(
                    hospitalId,
                    bill,
                    amount,
                    previous, qr);
            }
        }

        var (merchant, merchantError) = await ResolveHospitalMerchantAsync(hospitalId, ct);
        if (merchantError != null)
            return merchantError;

        if (merchant == null ||
            !merchant.IsEnabled || !merchant.IsCredentialVerified || merchant.Provider != "Cashfree")
        {
            return new ConflictObjectResult(new
            {
                message =
                    "Hospital Cashfree merchant is not approved or enabled."
            });
        }

        if (!PaymentModePolicy.IsValidMode(merchant.Mode))
        {
            return new ConflictObjectResult(new
            {
                message = "Invalid hospital Cashfree mode."
            });
        }

        if (!IsFinancialEnvironmentAllowed(merchant.Mode))
            return new ConflictObjectResult(new { message = "Merchant mode does not match the configured financial database environment." });

        var patient = await _db.Patients.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Id == bill.PatientId && x.HospitalId == hospitalId, ct);
        if (patient == null || string.IsNullOrWhiteSpace(patient.Phone))
            return new BadRequestObjectResult(new { message = "Patient phone is required for Cashfree." });
        var phone = patient.Phone.Trim();
        if (phone.StartsWith("+91")) phone = phone[3..].Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(phone, "^[0-9]{10}$"))
            return new BadRequestObjectResult(new { message = "Valid 10-digit patient phone is required." });

        HospitalPaymentOrder order = null!;
        decimal charge = 0m;
        decimal available;
        var reusedExistingOrder = false;
        string? previousOrderStatus = null;
        string? expectedGatewayPaymentId = null;

        // Reserve the invoice amount before contacting Cashfree.
        try
        {
            await using (var reservation =
                await _db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable, ct))
            {
                var currentBill = (await _db.Billings
                    .FromSqlInterpolated($"SELECT * FROM Billings WHERE Id = {bill.Id} AND HospitalId = {hospitalId} FOR UPDATE")
                    .AsNoTracking().ToListAsync(ct))
                    .FirstOrDefault();
                if (currentBill == null || currentBill.PatientId != bill.PatientId ||
                    currentBill.BranchId != bill.BranchId || currentBill.TotalAmount != bill.TotalAmount ||
                    currentBill.Status is "Cancelled" or "Canceled" or "Voided")
                    return new ConflictObjectResult(new { message = "Invoice changed. Reload before payment." });

                // Recheck the merchant under the reservation transaction for every order type.
                if (!await _db.HospitalMerchantSettings.AsNoTracking().AnyAsync(x =>
                    x.HospitalId == hospitalId && x.Provider == "Cashfree" &&
                    x.Mode == merchant.Mode && x.IsEnabled && x.IsCredentialVerified &&
                    x.ProviderMerchantAccountId == merchant.ProviderMerchantAccountId, ct))
                    return new ConflictObjectResult(new { message = "Merchant configuration changed. Reload before payment." });

                // The invoice ledger is shared by payment methods. Do not mix gateway modes.
                if (await _db.HospitalPaymentOrders.AsNoTracking().AnyAsync(x =>
                        x.HospitalId == hospitalId && x.BillingId == bill.Id && x.Mode != merchant.Mode, ct) ||
                    await _db.HospitalPaymentTransactions.AsNoTracking().AnyAsync(x =>
                        x.HospitalId == hospitalId && x.BillingId == bill.Id && x.Mode != merchant.Mode, ct) ||
                    await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x =>
                        x.HospitalId == hospitalId && x.BillingId == bill.Id && x.Mode != merchant.Mode, ct))
                    return new ConflictObjectResult(new { message = "Invoice contains payment records from another gateway environment. Reconcile before payment." });

                if (appointmentId.HasValue)
                {
                    if (currentBill.AppointmentId != appointmentId || currentBill.BillingType != "OP" ||
                        currentBill.BranchId is not > 0 ||
                        !await _db.Appointments.AsNoTracking().AnyAsync(x =>
                            x.Id == appointmentId && x.HospitalId == hospitalId &&
                            x.PatientId == bill.PatientId && x.BranchId == currentBill.BranchId &&
                            x.Status != "Cancelled" && x.Status != "Canceled", ct))
                        return new ConflictObjectResult(new { message = "Appointment invoice context mismatch." });

                    var expectedMerchantAccount = merchant.ProviderMerchantAccountId;
                    if (!await _db.HospitalMerchantSettings.AsNoTracking().AnyAsync(x =>
                            x.HospitalId == hospitalId && x.Provider == "Cashfree" &&
                            x.Mode == merchant.Mode && x.IsEnabled && x.IsCredentialVerified &&
                            (expectedMerchantAccount == null
                                ? x.ProviderMerchantAccountId == null
                                : x.ProviderMerchantAccountId == expectedMerchantAccount), ct))
                        return new ConflictObjectResult(new { message = "Appointment merchant context requires verification." });

                    // Legacy attempts have no shared reservation. Never assume they are safe to ignore.
                    if (await _db.PatientAppointmentPayments.AsNoTracking().AnyAsync(x =>
                        x.AppointmentId == appointmentId &&
                        (x.Provider == null || x.Provider != "Cashfree" || x.HospitalLocalOrderId == null), ct))
                        return new ConflictObjectResult(new { message = "Historical appointment payment requires reconciliation." });
                }

                // Recheck the idempotency key inside the transaction.
                if (idempotencyKey != null)
                {
                    var previous = await _db.HospitalPaymentOrders
                        .AsNoTracking()
                        .FirstOrDefaultAsync(x =>
                            x.HospitalId == hospitalId &&
                            x.IdempotencyKey == idempotencyKey, ct);

                    if (previous != null)
                    {
                        var expectedAttemptAccount = merchant.ProviderMerchantAccountId;
                        if (appointmentId.HasValue &&
                            !await _db.PatientAppointmentPayments.AsNoTracking().AnyAsync(x =>
                                x.AppointmentId == appointmentId && x.PatientId == bill.PatientId &&
                                x.HospitalId == hospitalId && x.BillingId == bill.Id &&
                                x.HospitalLocalOrderId == previous.LocalOrderId &&
                                x.Provider == "Cashfree" && x.Mode == merchant.Mode &&
                                x.CashfreeCredentialId == previous.CashfreeCredentialId &&
                                (expectedAttemptAccount == null
                                    ? x.ProviderMerchantAccountId == null
                                    : x.ProviderMerchantAccountId == expectedAttemptAccount), ct))
                            return new ConflictObjectResult(new { message = "Existing appointment payment requires reconciliation." });

                        _db.ChangeTracker.Clear();
                        return ReuseExistingOrder(
                            hospitalId,
                            bill,
                            amount,
                            previous, qr);
                    }
                }

                var (credential, credentialError) = await ResolveActiveHospitalCredentialAsync(hospitalId, merchant.Mode, ct);
                if (credentialError != null)
                    return credentialError;
                if (credential == null || !credential.HasStoredCredentials() ||
                    !PaymentModePolicy.IsModeAllowed(merchant.Mode, credential.Mode) || !credential.CanUseForNewPayments("Hospital", hospitalId, merchant.Mode))
                    return new ConflictObjectResult(new { message = "Verified Cashfree credentials are required." });

                if (await _db.CashfreeMerchantCredentials.AsNoTracking().AnyAsync(x =>
                        x.Provider == CashfreeMerchantCredential.ProviderCashfree &&
                        x.MerchantType == CashfreeMerchantCredential.MerchantTypeHospital &&
                        x.HospitalId == hospitalId && x.Mode == merchant.Mode &&
                        x.RetiredAt == null && x.Version > credential.Version, ct))
                    return new ConflictObjectResult(new { message = "A newer Cashfree credential is awaiting verification." });

                var (balance, balanceError) = await CalculateInvoiceBalanceAsync(hospitalId, bill, ct);
                if (balanceError != null)
                {
                    await reservation.RollbackAsync(CancellationToken.None);
                    _db.ChangeTracker.Clear();
                    return balanceError;
                }

                available = balance!.Available;
                var requestedAmount = amount ?? available;

                if ((available <= 0 || requestedAmount > available) && !appointmentId.HasValue)
                {
                    var compatibleOrder = await FindCompatiblePendingOrderAsync(
                        hospitalId, bill, merchant.Mode, credential.Id, amount, qr, ct);
                    if (compatibleOrder != null)
                    {
                        if (!qr)
                        {
                            await reservation.RollbackAsync(CancellationToken.None);
                            _db.ChangeTracker.Clear();
                            return ReuseExistingOrder(
                                hospitalId,
                                bill,
                                compatibleOrder.Amount,
                                compatibleOrder,
                                false);
                        }

                        if (compatibleOrder.Amount > balance.Outstanding)
                        {
                            await reservation.RollbackAsync(CancellationToken.None);
                            _db.ChangeTracker.Clear();
                            return new ConflictObjectResult(new
                            {
                                message = "Existing order exceeds current outstanding invoice balance.",
                                outstandingAmount = balance.Outstanding,
                                reservedAmount = balance.TotalReserved,
                                reservedPaymentLinkAmount = balance.LinkReserved
                            });
                        }

                        previousOrderStatus = compatibleOrder.Status;
                        expectedGatewayPaymentId = compatibleOrder.GatewayPaymentId;
                        charge = compatibleOrder.Amount;
                        order = compatibleOrder;
                        order.Status = "QrInitiating";
                        reusedExistingOrder = true;
                    }
                }

                if (!reusedExistingOrder)
                {
                    if (available <= 0)
                    {
                        await reservation.RollbackAsync(CancellationToken.None);
                        _db.ChangeTracker.Clear();
                        return new ConflictObjectResult(new
                        {
                            message =
                                "Invoice has no unreserved outstanding balance.",
                            outstandingAmount = balance.Outstanding,
                            reservedAmount = balance.TotalReserved,
                            reservedPaymentLinkAmount = balance.LinkReserved
                        });
                    }

                    charge = amount ?? available;

                    if (charge <= 0 ||
                        charge > available ||
                        decimal.Round(charge, 2) != charge)
                    {
                        await reservation.RollbackAsync(CancellationToken.None);
                        _db.ChangeTracker.Clear();
                        return new BadRequestObjectResult(new
                        {
                            message =
                                "Payment amount must be positive and " +
                                "cannot exceed the available balance.",
                            availableAmount = available
                        });
                    }

                    order = new HospitalPaymentOrder
                    {
                        HospitalId = hospitalId,
                        BillingId = bill.Id,
                        PatientId = bill.PatientId,
                        BranchId = bill.BranchId,
                        Amount = charge,
                        Currency = "INR",
                        Mode = merchant.Mode,
                        IdempotencyKey = idempotencyKey,
                        Status = "Creating",
                        CashfreeCredentialId = credential.Id,
                        ExpiresAt = null
                    };

                    order.GatewayOrderId = order.LocalOrderId;
                    _db.HospitalPaymentOrders.Add(order);

                    if (appointmentId.HasValue)
                    {
                        // Both records commit together before the remote order is created.
                        _db.PatientAppointmentPayments.Add(new PatientAppointmentPayment
                        {
                            AppointmentId = appointmentId.Value,
                            HospitalId = hospitalId,
                            PatientId = bill.PatientId,
                            BranchId = bill.BranchId,
                            BillingId = bill.Id,
                            Amount = charge,
                            Currency = "INR",
                            Mode = order.Mode,
                            Provider = "Cashfree",
                            CashfreeCredentialId = credential.Id,
                            ProviderMerchantAccountId = merchant.ProviderMerchantAccountId,
                            LocalOrderId = order.LocalOrderId,
                            HospitalLocalOrderId = order.LocalOrderId,
                            GatewayOrderId = order.GatewayOrderId,
                            GatewayIdempotencyKey = Guid.ParseExact(order.LocalOrderId, "N"),
                            IdempotencyKey = idempotencyKey,
                            RequestFingerprint = idempotencyKey != null && idempotencyKey.Length > 5
                                ? idempotencyKey[5..]
                                : order.LocalOrderId,
                            Status = "Creating"
                        });
                    }
                }

                await _db.SaveChangesAsync(ct);
                await reservation.CommitAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _db.ChangeTracker.Clear();
            throw;
        }
        catch (DbUpdateException ex) when (ex.InnerException is MySqlConnector.MySqlException mySqlEx && mySqlEx.Number is 1205 or 1213)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning(ex,
                "Transient database lock conflict reserving Cashfree payment order. HospitalId={HospitalId}, BillingId={BillingId}, AppointmentId={AppointmentId}, MySqlNumber={MySqlNumber}",
                hospitalId, bill.Id, appointmentId, mySqlEx.Number);
            return new ObjectResult(new
            {
                message = "Payment reservation is temporarily busy. Please retry creating the payment order."
            })
            {
                StatusCode = 503
            };
        }
        catch (MySqlConnector.MySqlException ex) when (ex.Number is 1205 or 1213)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning(ex,
                "Transient database lock conflict reserving Cashfree payment order. HospitalId={HospitalId}, BillingId={BillingId}, AppointmentId={AppointmentId}, MySqlNumber={MySqlNumber}",
                hospitalId, bill.Id, appointmentId, ex.Number);
            return new ObjectResult(new
            {
                message = "Payment reservation is temporarily busy. Please retry creating the payment order."
            })
            {
                StatusCode = 503
            };
        }
        catch (DbUpdateException ex) when (ex.InnerException is MySqlConnector.MySqlException mySqlEx && mySqlEx.Number == 1062)
        {
            _db.ChangeTracker.Clear();
            if (idempotencyKey != null && !appointmentId.HasValue)
            {
                var existing = await _db.HospitalPaymentOrders.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.HospitalId == hospitalId && x.IdempotencyKey == idempotencyKey, ct);
                if (existing != null)
                {
                    return ReuseExistingOrder(hospitalId, bill, amount, existing, qr);
                }
            }

            _logger.LogWarning(ex,
                "Duplicate constraint conflict reserving hospital Cashfree order. HospitalId={HospitalId}, BillingId={BillingId}, AppointmentId={AppointmentId}, MySqlNumber={MySqlNumber}",
                hospitalId, bill.Id, appointmentId, mySqlEx.Number);
            return new ConflictObjectResult(new
            {
                message = "A concurrent payment request already exists for this invoice. Refresh payment status before retrying."
            });
        }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            var inner = ex.InnerException;
            var baseEx = ex.GetBaseException();
            MySqlConnector.MySqlException? mySqlEx = null;
            for (var cur = ex; cur != null; cur = cur.InnerException)
            {
                if (cur is MySqlConnector.MySqlException found)
                {
                    mySqlEx = found;
                    break;
                }
            }
            _logger.LogError(ex,
                "Failed to reserve hospital Cashfree payment order before gateway call. HospitalId={HospitalId}, BillingId={BillingId}, AppointmentId={AppointmentId}, ErrorType={ErrorType}, InnerErrorType={InnerErrorType}, BaseErrorType={BaseErrorType}, MySqlNumber={MySqlNumber}, MySqlSqlState={MySqlSqlState}, BaseErrorMessage={BaseErrorMessage}",
                hospitalId, bill.Id, appointmentId, ex.GetType().Name, inner?.GetType().Name, baseEx.GetType().Name, mySqlEx?.Number, mySqlEx?.SqlState, baseEx.Message);
            return new ObjectResult(new
            {
                message = "Unable to reserve hospital payment order. Check server logs before retrying."
            })
            {
                StatusCode = 500
            };
        }

        try
        {
            DateTimeOffset remoteExpiry;
            if (!reusedExistingOrder)
            {
                // LocalOrderId is a persisted GUID in N format; use the same
                // order ID and mutation key for reconciliation and retries.
                var created = await _gateway.CreateOrderWithCredentialAsync(
                    hospitalId, order.Mode, charge, order.LocalOrderId,
                    $"patient_{hospitalId}_{order.PatientId}", phone,
                    Guid.ParseExact(order.LocalOrderId, "N"), order.CashfreeCredentialId, ct);

                if (created.CashfreeCredentialId != order.CashfreeCredentialId ||
                    created.GatewayOrderId != order.GatewayOrderId)
                    throw new InvalidOperationException("Cashfree order identity mismatch.");

                // Read authoritative expiry before initiating a QR; do not release
                // reservations solely because an expiry timestamp passes.
                var remoteOrder = await _gateway.FetchOrderAsync(hospitalId, order.Mode,
                    order.GatewayOrderId!, order.CashfreeCredentialId!.Value, ct);
                if (!remoteOrder.TryGetProperty("order_expiry_time", out var expiryValue) ||
                    expiryValue.ValueKind != System.Text.Json.JsonValueKind.String ||
                    !DateTimeOffset.TryParse(expiryValue.GetString(), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out remoteExpiry) ||
                    remoteExpiry <= DateTimeOffset.UtcNow)
                    throw new InvalidOperationException("Cashfree order expiry could not be verified.");

                var nextStatus = qr ? "QrInitiating" : "Pending";
                var changed = await _db.HospitalPaymentOrders
                    .Where(x => x.Id == order.Id && x.HospitalId == hospitalId && x.Status == "Creating")
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.PaymentSessionId, created.PaymentSessionId)
                        .SetProperty(x => x.CfOrderId, created.CfOrderId)
                        .SetProperty(x => x.ExpiresAt, (DateTime?)remoteExpiry.UtcDateTime)
                        .SetProperty(x => x.Status, nextStatus), ct);
                if (changed != 1)
                    return new ConflictObjectResult(new { message = "Order state changed. Check payment status." });
                if (appointmentId.HasValue)
                {
                    var appointmentChanged = await _db.PatientAppointmentPayments
                        .Where(x => x.HospitalLocalOrderId == order.LocalOrderId &&
                            x.HospitalId == hospitalId && x.AppointmentId == appointmentId &&
                            x.Status == "Creating" && !x.GatewayPaymentVerified && !x.AllocationCompleted)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(x => x.CfOrderId, created.CfOrderId)
                            .SetProperty(x => x.ExpiresAt, (DateTime?)remoteExpiry.UtcDateTime)
                            .SetProperty(x => x.UpdatedAtUtc, (DateTime?)DateTime.UtcNow)
                            .SetProperty(x => x.Status, "Pending"), ct);
                    if (appointmentChanged != 1)
                        return new ConflictObjectResult(new { message = "Appointment payment state changed. Check payment status.", order.LocalOrderId });
                }

                order.Status = nextStatus;
                order.PaymentSessionId = created.PaymentSessionId;
                order.CfOrderId = created.CfOrderId;
            }
            else
            {
                var remoteOrder = await _gateway.FetchOrderAsync(hospitalId, order.Mode,
                    order.GatewayOrderId!, order.CashfreeCredentialId!.Value, ct);
                var remoteOrderStatus = remoteOrder.TryGetProperty("order_status", out var statusElement) &&
                    statusElement.ValueKind == System.Text.Json.JsonValueKind.String
                    ? statusElement.GetString()
                    : null;
                if (!string.Equals(remoteOrderStatus, "ACTIVE", StringComparison.OrdinalIgnoreCase))
                {
                    _db.Entry(order).State = EntityState.Detached;
                    if (previousOrderStatus != null)
                    {
                        var restoredStatus = string.Equals(remoteOrderStatus, "EXPIRED", StringComparison.OrdinalIgnoreCase)
                            ? "Expired"
                            : previousOrderStatus;
                        await RestoreReusedOrderStatusAsync(
                            hospitalId, order.Id, expectedGatewayPaymentId, restoredStatus, ct);
                    }

                    var conflictMessage = string.Equals(remoteOrderStatus, "PAID", StringComparison.OrdinalIgnoreCase)
                        ? "Cashfree already recorded a payment for this order. Refresh payment status to confirm it."
                        : $"Existing Cashfree order status is {remoteOrderStatus ?? "unavailable"}. Check payment status or cancel the unpaid request before retrying.";
                    return new ConflictObjectResult(new
                    {
                        message = conflictMessage,
                        order.LocalOrderId,
                        gatewayOrderStatus = remoteOrderStatus
                    });
                }

                if (!remoteOrder.TryGetProperty("order_expiry_time", out var expiryValue) ||
                    expiryValue.ValueKind != System.Text.Json.JsonValueKind.String ||
                    !DateTimeOffset.TryParse(expiryValue.GetString(), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out remoteExpiry) ||
                    remoteExpiry <= DateTimeOffset.UtcNow)
                    throw new InvalidOperationException("Cashfree order expiry could not be verified.");
            }
            _db.Entry(order).State = EntityState.Detached;

            if (qr)
            {
                // Separate deterministic mutation key from Create Order's key, scoped by
                // the client attempt and prior gateway payment attempt so recovery can
                // safely request a fresh dynamic QR without HTTP 422 idempotency conflicts.
                var attemptSeed = string.IsNullOrWhiteSpace(idempotencyKey)
                    ? $"hospital-qr:{order.LocalOrderId}:{expectedGatewayPaymentId ?? "initial"}"
                    : $"hospital-qr:{order.LocalOrderId}:{idempotencyKey}:{expectedGatewayPaymentId ?? "initial"}";
                var keyBytes = System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(attemptSeed));
                var qrAttemptKey = new Guid(keyBytes.AsSpan(0, 16));
                // Cashfree PG 2023-08-01 dynamic UPI QR allows optional transaction_expiry_time
                // between 5 minutes and 5 days; omit it when less than 5 minutes remain on the order.
                var minOrderRemaining = DateTimeOffset.UtcNow.AddMinutes(1);
                if (remoteExpiry <= minOrderRemaining)
                {
                    if (previousOrderStatus != null)
                    {
                        await RestoreReusedOrderStatusAsync(
                            hospitalId, order.Id, expectedGatewayPaymentId, previousOrderStatus, ct);
                    }
                    return new ConflictObjectResult(new
                    {
                        message = "The existing Cashfree order is about to expire. Cancel it and generate a new UPI QR.",
                        order.LocalOrderId,
                        status = previousOrderStatus ?? order.Status
                    });
                }

                DateTimeOffset? qrExpiry = remoteExpiry >= DateTimeOffset.UtcNow.AddMinutes(5)
                    ? (remoteExpiry < DateTimeOffset.UtcNow.AddMinutes(10) ? remoteExpiry : DateTimeOffset.UtcNow.AddMinutes(10))
                    : null;

                HospitalCashfreeGatewayService.DynamicQrResult result;
                try
                {
                    result = await _gateway.CreateDynamicQrAsync(hospitalId, order.Mode,
                        order.GatewayOrderId!, charge, order.CashfreeCredentialId.Value,
                        qrAttemptKey, qrExpiry, desktopBrowser!, desktopOs!, ct);
                }
                catch (HospitalCashfreeGatewayService.CashfreeGatewayException cfEx) when (cfEx.IsClientRejection)
                {
                    var recoveredStatus = previousOrderStatus is "Pending" or "QrIssued" or "Expired" or "Failed"
                        ? previousOrderStatus
                        : "Failed";
                    await RestoreReusedOrderStatusAsync(
                        hospitalId, order.Id, expectedGatewayPaymentId, recoveredStatus, ct);
                    _db.Entry(order).State = EntityState.Detached;

                    _logger.LogWarning(
                        cfEx,
                        "Cashfree rejected dynamic UPI QR request. HospitalId={HospitalId}, BillingId={BillingId}, LocalOrderId={LocalOrderId}, Endpoint={Endpoint}, HttpStatus={HttpStatus}, GatewayCode={GatewayCode}, GatewayType={GatewayType}, GatewayMessage={GatewayMessage}, RequestId={RequestId}",
                        hospitalId, bill.Id, order.LocalOrderId, cfEx.Endpoint, cfEx.HttpStatusCode,
                        cfEx.GatewayCode, cfEx.GatewayType, cfEx.GatewayMessage, cfEx.GatewayRequestId);

                    if (cfEx.IsS2SOrQrPermissionError)
                    {
                        return new ObjectResult(new
                        {
                            code = "CASHFREE_S2S_QR_NOT_ENABLED",
                            message = "Cashfree rejected dynamic UPI QR generation because Server-to-Server (S2S) or dynamic UPI QR permission is not enabled on this hospital merchant account. Use Cashfree Checkout (Card / Net Banking), Payment Link, or Manual Cash, or request S2S Dynamic UPI QR activation from Cashfree Support.",
                            order.LocalOrderId,
                            status = recoveredStatus,
                            requiresMerchantConfiguration = true,
                            gatewayHttpStatus = cfEx.HttpStatusCode,
                            gatewayErrorCode = cfEx.GatewayCode,
                            gatewayErrorType = cfEx.GatewayType,
                            gatewayMessage = cfEx.GatewayMessage,
                            gatewayRequestId = cfEx.GatewayRequestId,
                            canCancelOrder = true
                        })
                        {
                            StatusCode = 422
                        };
                    }

                    return new ObjectResult(new
                    {
                        code = "CASHFREE_GATEWAY_REJECTED",
                        message = !string.IsNullOrWhiteSpace(cfEx.GatewayMessage)
                            ? $"Cashfree rejected UPI QR generation ({cfEx.GatewayCode ?? $"HTTP {cfEx.HttpStatusCode}"}): {cfEx.GatewayMessage}"
                            : $"Cashfree rejected UPI QR generation (HTTP {cfEx.HttpStatusCode}). Check payment status or cancel the unpaid request before retrying.",
                        order.LocalOrderId,
                        status = recoveredStatus,
                        requiresMerchantConfiguration = false,
                        gatewayHttpStatus = cfEx.HttpStatusCode,
                        gatewayErrorCode = cfEx.GatewayCode,
                        gatewayErrorType = cfEx.GatewayType,
                        gatewayMessage = cfEx.GatewayMessage,
                        gatewayRequestId = cfEx.GatewayRequestId,
                        canCancelOrder = true
                    })
                    {
                        StatusCode = 422
                    };
                }
                catch (InvalidOperationException ex) when (
                    ex.Message.StartsWith("Existing payment attempt", StringComparison.Ordinal) ||
                    ex.Message.StartsWith("Cashfree order is not eligible", StringComparison.Ordinal) ||
                    ex.Message.StartsWith("QR expiry exceeds", StringComparison.Ordinal))
                {
                    if (previousOrderStatus != null)
                    {
                        await RestoreReusedOrderStatusAsync(
                            hospitalId, order.Id, expectedGatewayPaymentId, previousOrderStatus, ct);
                    }

                    return new ConflictObjectResult(new
                    {
                        message = "An active or completed UPI QR attempt already exists for this order. Refresh payment status or wait for the current QR to expire before generating a new one.",
                        order.LocalOrderId,
                        status = previousOrderStatus ?? order.Status
                    });
                }

                // The payment ID identifies an attempt, not a captured payment.
                // Do not mark the invoice paid here. A webhook may win this race.
                var saved = await _db.HospitalPaymentOrders
                    .Where(x => x.Id == order.Id && x.HospitalId == hospitalId &&
                        x.Status == "QrInitiating" &&
                        (x.GatewayPaymentId == expectedGatewayPaymentId || x.GatewayPaymentId == result.GatewayPaymentId))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(x => x.GatewayPaymentId, result.GatewayPaymentId)
                        .SetProperty(x => x.ExpiresAt, (DateTime?)remoteExpiry.UtcDateTime)
                        .SetProperty(x => x.Status, "QrIssued"), ct);
                if (saved != 1)
                    return new ConflictObjectResult(new { message = "QR order state changed. Check payment status.", order.LocalOrderId });

                return new OkObjectResult(new
                {
                    order.LocalOrderId,
                    gatewayOrderId = order.GatewayOrderId,
                    gatewayPaymentId = result.GatewayPaymentId,
                    amount = charge,
                    currency = result.Currency,
                    mode = order.Mode,
                    isSandbox = order.Mode == PaymentModePolicy.TestMode,
                    status = "QrIssued",
                    action = result.Action,
                    data = result.Data,
                    requestedQrExpiryUtc = result.RequestedExpiryUtc,
                    orderExpiresAtUtc = remoteExpiry.UtcDateTime,
                    reused = reusedExistingOrder
                });
            }

            _logger.LogInformation(
                "Hospital payment order created. " +
                "HospitalId={HospitalId}, " +
                "BillingId={BillingId}, " +
                "LocalOrderId={LocalOrderId}",
                hospitalId,
                bill.Id,
                order.LocalOrderId);

            return new OkObjectResult(new
            {
                order.LocalOrderId,
                gatewayOrderId = order.GatewayOrderId,
                amount = charge,
                currency = "INR",
                paymentSessionId = order.PaymentSessionId,
                status = order.Status,
                outstandingAmount = available,
                mode = order.Mode,
                isSandbox = order.Mode == PaymentModePolicy.TestMode,
                reused = false
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _db.Entry(order).State = EntityState.Detached;
            throw;
        }
        catch (HospitalCashfreeGatewayService.CashfreeGatewayException cfEx)
        {
            _db.Entry(order).State = EntityState.Detached;
            _logger.LogWarning(
                cfEx,
                "Cashfree hospital order error. HospitalId={HospitalId}, BillingId={BillingId}, LocalOrderId={LocalOrderId}, Endpoint={Endpoint}, HttpStatus={HttpStatus}, GatewayCode={GatewayCode}, GatewayType={GatewayType}, GatewayMessage={GatewayMessage}, RequestId={RequestId}",
                hospitalId, bill.Id, order.LocalOrderId, cfEx.Endpoint, cfEx.HttpStatusCode,
                cfEx.GatewayCode, cfEx.GatewayType, cfEx.GatewayMessage, cfEx.GatewayRequestId);

            if (cfEx.IsClientRejection)
            {
                var updatedStatus = order.Status;
                if (!reusedExistingOrder && order.Status == "Creating" &&
                    string.IsNullOrWhiteSpace(order.PaymentSessionId) &&
                    string.IsNullOrWhiteSpace(order.CfOrderId) &&
                    string.IsNullOrWhiteSpace(order.GatewayPaymentId))
                {
                    await _db.HospitalPaymentOrders
                        .Where(x => x.Id == order.Id && x.HospitalId == hospitalId &&
                            x.Status == "Creating" && x.GatewayPaymentId == null)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(x => x.Status, "Failed"), ct);
                    updatedStatus = "Failed";
                }

                return new ObjectResult(new
                {
                    code = "CASHFREE_GATEWAY_REJECTED",
                    message = !string.IsNullOrWhiteSpace(cfEx.GatewayMessage)
                        ? $"Cashfree rejected the payment request ({cfEx.GatewayCode ?? $"HTTP {cfEx.HttpStatusCode}"}): {cfEx.GatewayMessage}"
                        : $"Cashfree rejected the payment request (HTTP {cfEx.HttpStatusCode}). Check payment status or cancel before retrying.",
                    order.LocalOrderId,
                    status = updatedStatus,
                    gatewayHttpStatus = cfEx.HttpStatusCode,
                    gatewayErrorCode = cfEx.GatewayCode,
                    gatewayErrorType = cfEx.GatewayType,
                    gatewayMessage = cfEx.GatewayMessage,
                    gatewayRequestId = cfEx.GatewayRequestId,
                    canCancelOrder = true
                })
                {
                    StatusCode = 422
                };
            }

            return new ObjectResult(new
            {
                message =
                    "Payment order or QR creation could not be confirmed. " +
                    "Check the payment status before retrying.",
                order.LocalOrderId,
                gatewayHttpStatus = cfEx.HttpStatusCode,
                gatewayErrorCode = cfEx.GatewayCode,
                gatewayRequestId = cfEx.GatewayRequestId
            })
            {
                StatusCode = 502
            };
        }
        catch (Exception ex)
        {
            // The remote Cashfree order might have been created
            // even if the local response or database update failed.
            // Do not automatically create another order.
            _logger.LogError(
                ex,
                "Hospital Cashfree order creation outcome uncertain. " +
                "HospitalId={HospitalId}, " +
                "BillingId={BillingId}, " +
                "LocalOrderId={LocalOrderId}",
                hospitalId,
                bill.Id,
                order.LocalOrderId);

            // Keep the reservation until remote status is confirmed. A timeout
            // is not proof of failure. Recovery must resolve Creating orders.
            _db.Entry(order).State = EntityState.Detached;

            return new ObjectResult(new
            {
                message =
                    "Payment order or QR creation could not be confirmed. " +
                    "Check the payment status before retrying.",
                order.LocalOrderId
            })
            {
                StatusCode = 502
            };
        }
    }

    /// <summary>
    /// Reuses an existing pending Cashfree order only
    /// when hospital, invoice and amount match.
    /// </summary>
    private IActionResult ReuseExistingOrder(
        int hospitalId,
        Billing bill,
        decimal? amount,
        HospitalPaymentOrder previous, bool qr)
    {
        if (previous.HospitalId != hospitalId || previous.BillingId != bill.Id ||
            previous.PatientId != bill.PatientId || previous.BranchId != bill.BranchId ||
            (amount.HasValue &&
             previous.Amount != amount.Value))
        {
            return new ConflictObjectResult(new
            {
                message =
                    "This idempotency key belongs to a " +
                    "different invoice or amount."
            });
        }

        if (!IsFinancialEnvironmentAllowed(previous.Mode))
            return new ConflictObjectResult(new { message = "Existing order belongs to a different financial environment.", previous.LocalOrderId });

        // QR response payload is not persisted by the current schema. Never
        // issue a fresh QR on retry or return a checkout session for a QR order.
        if (qr)
            return new ConflictObjectResult(new
            {
                message = "QR attempt already exists. Check its status or cancel it before starting another attempt.",
                previous.LocalOrderId,
                status = previous.Status,
                canVerify = previous.Status is "Creating" or "Pending" or "QrInitiating" or "QrIssued" or "Expired" or "Failed",
                canCancelOrder = IsCancellableOrder(previous)
            });

        if (previous.Status != "Pending" ||
            string.IsNullOrWhiteSpace(
                previous.GatewayOrderId) ||
            (previous.ExpiresAt.HasValue &&
             previous.ExpiresAt <= DateTime.UtcNow))
        {
            return new ConflictObjectResult(new
            {
                message =
                    "This payment attempt is no longer pending. " +
                    "Check the existing payment status before starting another attempt.",
                previous.LocalOrderId,
                status = previous.Status
            });
        }

        if (previous.CashfreeCredentialId == null ||
            string.IsNullOrWhiteSpace(previous.PaymentSessionId))
            return new ConflictObjectResult(new
            {
                message = "Cashfree session is unavailable. Reconcile the order.",
                previous.LocalOrderId,
                status = previous.Status
            });

        return new OkObjectResult(new
        {
            previous.LocalOrderId,
            gatewayOrderId = previous.GatewayOrderId,
            amount = previous.Amount,
            currency = previous.Currency,
            paymentSessionId = previous.PaymentSessionId,
            status = previous.Status,
            mode = previous.Mode,
            isSandbox = previous.Mode == PaymentModePolicy.TestMode,
            reused = true
        });
    }

    /// <summary>
    /// Finds a single active unpaid order on the invoice that matches the current
    /// merchant, credential, currency, and requested amount so it can be safely
    /// reused without creating a duplicate reservation. When initiating a QR, unpaid
    /// Pending, QrInitiating, QrIssued, Expired, and Failed orders are eligible
    /// because CreateDynamicQrAsync verifies Cashfree payments before issuing a QR.
    /// Caller must hold the invoice Serializable transaction lock.
    /// </summary>
    private async Task<HospitalPaymentOrder?> FindCompatiblePendingOrderAsync(
        int hospitalId,
        Billing bill,
        string mode,
        int credentialId,
        decimal? requestedAmount,
        bool qr,
        CancellationToken ct)
    {
        var minExpiry = DateTime.UtcNow.AddMinutes(1);
        var candidates = qr
            ? await _db.HospitalPaymentOrders
                .FromSqlInterpolated($"SELECT * FROM HospitalPaymentOrders WHERE HospitalId = {hospitalId} AND BillingId = {bill.Id} AND Status IN ('Pending', 'QrInitiating', 'QrIssued', 'Expired', 'Failed') FOR UPDATE")
                .ToListAsync(ct)
            : await _db.HospitalPaymentOrders
                .FromSqlInterpolated($"SELECT * FROM HospitalPaymentOrders WHERE HospitalId = {hospitalId} AND BillingId = {bill.Id} AND Status = 'Pending' FOR UPDATE")
                .AsNoTracking()
                .ToListAsync(ct);

        HospitalPaymentOrder? match = null;
        foreach (var candidate in candidates)
        {
            if (candidate.PatientId != bill.PatientId ||
                candidate.BranchId != bill.BranchId ||
                candidate.Currency != "INR" ||
                candidate.Mode != mode ||
                candidate.CashfreeCredentialId != credentialId ||
                string.IsNullOrWhiteSpace(candidate.GatewayOrderId) ||
                string.IsNullOrWhiteSpace(candidate.PaymentSessionId) ||
                (!qr && !string.IsNullOrWhiteSpace(candidate.GatewayPaymentId)) ||
                (candidate.ExpiresAt.HasValue && candidate.ExpiresAt.Value <= minExpiry) ||
                (candidate.IdempotencyKey != null &&
                 ((!qr && candidate.IdempotencyKey.StartsWith("qr:", StringComparison.OrdinalIgnoreCase)) ||
                  candidate.IdempotencyKey.StartsWith("appt:", StringComparison.OrdinalIgnoreCase))))
                continue;

            if (requestedAmount.HasValue && candidate.Amount != requestedAmount.Value)
                continue;

            if (await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == candidate.Id, ct) ||
                await _db.HospitalPaymentTransactions.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == candidate.Id, ct) ||
                await _db.PatientAppointmentPayments.AsNoTracking().AnyAsync(x => x.HospitalLocalOrderId == candidate.LocalOrderId, ct))
                continue;

            if (match != null)
            {
                if (qr)
                {
                    foreach (var row in candidates)
                        _db.Entry(row).State = EntityState.Detached;
                }
                return null; // Ambiguous multiple pending orders; require explicit review/cancellation.
            }

            match = candidate;
        }

        if (qr)
        {
            foreach (var row in candidates)
            {
                if (!ReferenceEquals(row, match))
                    _db.Entry(row).State = EntityState.Detached;
            }
        }

        return match;
    }

    private async Task<(HospitalMerchantSetting? Merchant, IActionResult? Error)> ResolveHospitalMerchantAsync(
        int hospitalId,
        CancellationToken ct)
    {
        var merchants = await _db.HospitalMerchantSettings
            .AsNoTracking()
            .Where(x => x.HospitalId == hospitalId)
            .OrderByDescending(x => x.Id)
            .Take(2)
            .ToListAsync(ct);

        if (merchants.Count > 1)
        {
            _logger.LogError(
                "Multiple HospitalMerchantSettings rows found for HospitalId={HospitalId}. Reconcile merchant configuration.",
                hospitalId);
            return (null, new ConflictObjectResult(new
            {
                message = "Multiple Cashfree merchant settings exist for this hospital. Reconcile merchant settings before creating a payment order."
            }));
        }

        return (merchants.Count == 1 ? merchants[0] : null, null);
    }

    private async Task<(CashfreeMerchantCredential? Credential, IActionResult? Error)> ResolveActiveHospitalCredentialAsync(
        int hospitalId,
        string mode,
        CancellationToken ct)
    {
        var credentials = await _db.CashfreeMerchantCredentials
            .AsNoTracking()
            .Where(x =>
                x.Provider == CashfreeMerchantCredential.ProviderCashfree &&
                x.MerchantType == CashfreeMerchantCredential.MerchantTypeHospital &&
                x.HospitalId == hospitalId &&
                x.Mode == mode &&
                x.IsActive &&
                x.IsVerified &&
                x.RetiredAt == null)
            .OrderByDescending(x => x.Version)
            .ThenByDescending(x => x.Id)
            .Take(2)
            .ToListAsync(ct);

        if (credentials.Count > 1)
        {
            _logger.LogError(
                "Multiple active verified CashfreeMerchantCredentials found for HospitalId={HospitalId}, Mode={Mode}. Reconcile credentials before creating a payment order.",
                hospitalId, mode);
            return (null, new ConflictObjectResult(new
            {
                message = "Multiple active Cashfree credentials exist for this hospital. Reconcile Payment Settings before creating a payment order."
            }));
        }

        return (credentials.Count == 1 ? credentials[0] : null, null);
    }

    private bool IsFinancialEnvironmentAllowed(string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, _db, mode, _environment);

    private sealed record InvoiceBalanceSummary(
        decimal AlreadyPaid,
        decimal Outstanding,
        decimal OrderReserved,
        decimal LegacyQrReserved,
        decimal LinkReserved,
        decimal TotalReserved,
        decimal Available);

    private async Task<(InvoiceBalanceSummary? Balance, IActionResult? Error)> CalculateInvoiceBalanceAsync(
        int hospitalId, Billing bill, CancellationToken ct)
    {
        var paid = await _db.BillingPaymentTransactions
            .AsNoTracking()
            .Where(x =>
                x.HospitalId == hospitalId &&
                x.BillingId == bill.Id &&
                x.Status == "Paid")
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;

        var refunded = await _db.HospitalPaymentRefunds
            .AsNoTracking()
            .Where(x =>
                x.HospitalId == hospitalId &&
                x.BillingId == bill.Id &&
                (x.Status == "processed" || x.Status == "SUCCESS"))
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;

        var lostDisputes = await _db.HospitalPaymentDisputes.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId &&
                x.Transaction.BillingId == bill.Id && x.Status == "Lost")
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;

        if (paid < 0m || refunded < 0m || lostDisputes < 0m ||
            refunded + lostDisputes > paid)
            return (null, new ConflictObjectResult(new { message = "Invoice ledger requires reconciliation." }));

        var alreadyPaid = paid - refunded - lostDisputes;

        var orderReserved = await _db.HospitalPaymentOrders
            .AsNoTracking()
            .Where(x =>
                x.HospitalId == hospitalId &&
                x.BillingId == bill.Id &&
                x.Status != "Captured" && x.Status != "Cancelled")
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;

        // Legacy standalone QR records can still represent outstanding funds.
        // New order-backed QR attempts never insert a second reservation here.
        var legacyQrReserved = await _db.HospitalPaymentQrs.AsNoTracking()
            .Where(x => x.HospitalId == hospitalId && x.BillingId == bill.Id &&
                (x.Status == "Active" || x.Status == "Creating" || x.Status == "ReviewRequired"))
            .SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;

        // Hosted payment links reserve invoice funds independently of orders.
        // Share the exact same reservation filter across orders, links, and cash billing.
        var linkRows = HospitalPaymentLink.ActiveCashfreeReservations(_db.HospitalPaymentLinks, hospitalId, bill.Id);

        if (await linkRows.AnyAsync(x => x.Amount == null || x.Amount <= 0m ||
                x.Currency != "INR", ct))
            return (null, new ConflictObjectResult(new { message = "Payment link reservation requires reconciliation." }));

        var paymentLinkReserved = await linkRows.SumAsync(x => x.Amount, ct) ?? 0m;

        // A paid link is excluded only after its allocation has been recorded.
        if (await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x =>
            x.HospitalId == hospitalId && x.BillingId == bill.Id &&
            x.Provider == "Cashfree" && x.Status == "Paid" &&
            (x.Amount == null || x.Amount <= 0m || x.PaidAmount != x.Amount ||
             x.PaidAtUtc == null || x.HospitalPaymentOrderId == null ||
             x.HospitalPaymentTransactionId == null || x.GatewayPaymentId == null ||
             !_db.HospitalPaymentTransactions.Any(t =>
                t.Id == x.HospitalPaymentTransactionId && t.HospitalId == hospitalId &&
                t.BillingId == bill.Id && t.HospitalPaymentOrderId == x.HospitalPaymentOrderId &&
                t.GatewayPaymentId == x.GatewayPaymentId && t.Status == "Captured" &&
                t.Amount == x.Amount && _db.BillingPaymentTransactions.Any(l =>
                    l.Id == t.BillingPaymentTransactionId && l.HospitalId == hospitalId &&
                    l.BillingId == bill.Id && l.PaymentMethod == "Cashfree" &&
                    l.ReferenceNumber == t.GatewayPaymentId && l.Status == "Paid" &&
                    l.Amount == t.Amount))), ct))
            return (null, new ConflictObjectResult(new { message = "Paid payment link requires ledger reconciliation." }));

        if (orderReserved < 0m || legacyQrReserved < 0m || paymentLinkReserved < 0m)
            return (null, new ConflictObjectResult(new { message = "Invalid payment reservations require reconciliation." }));

        // Until link-to-order conversion is implemented atomically, count both
        // unresolved reservations conservatively rather than risk overpayment.
        var totalReserved = orderReserved + legacyQrReserved + paymentLinkReserved;
        var outstanding = Math.Max(0m, bill.TotalAmount - alreadyPaid);
        var available = Math.Round(
            bill.TotalAmount - alreadyPaid - totalReserved,
            2,
            MidpointRounding.AwayFromZero);

        return (new InvoiceBalanceSummary(
            alreadyPaid,
            outstanding,
            orderReserved,
            legacyQrReserved,
            paymentLinkReserved,
            totalReserved,
            available), null);
    }

    /// <summary>
    /// Returns non-secret Cashfree gateway availability and dynamic payment mode metadata
    /// for the hospital's billing staff.
    /// </summary>
    public async Task<IActionResult> GetGatewayStatusAsync(
        int hospitalId, CancellationToken ct = default)
    {
        if (hospitalId <= 0)
            return new ForbidResult();

        var (merchant, merchantError) = await ResolveHospitalMerchantAsync(hospitalId, ct);

        bool merchantReady = merchantError == null &&
            merchant != null &&
            merchant.IsEnabled &&
            merchant.IsCredentialVerified &&
            merchant.Provider == "Cashfree" &&
            PaymentModePolicy.IsValidMode(merchant.Mode) &&
            IsFinancialEnvironmentAllowed(merchant.Mode);

        bool credentialReady = false;
        if (merchantReady && merchant != null)
        {
            var (credential, credentialError) = await ResolveActiveHospitalCredentialAsync(hospitalId, merchant.Mode, ct);

            credentialReady = credentialError == null &&
                credential != null &&
                credential.HasStoredCredentials() &&
                PaymentModePolicy.IsModeAllowed(merchant.Mode, credential.Mode) &&
                credential.CanUseForNewPayments("Hospital", hospitalId, merchant.Mode);
        }

        bool enabled = merchantReady && credentialReady;
        bool paymentLinksEnabled = enabled &&
            (_configuration?.GetValue<bool>("Payments:HospitalPaymentLinks:Enabled") ?? false);

        var supportedMethods = enabled
            ? (paymentLinksEnabled
                ? new[] { "qr", "card", "netbanking", "payment_link" }
                : new[] { "qr", "card", "netbanking" })
            : Array.Empty<string>();

        return new OkObjectResult(new
        {
            enabled,
            provider = "Cashfree",
            mode = merchant?.Mode,
            isSandbox = string.Equals(merchant?.Mode, PaymentModePolicy.TestMode, StringComparison.OrdinalIgnoreCase),
            paymentLinksEnabled,
            supportedMethods,
            appliesToBillingTypes = new[] { "OP", "Lab", "Pharmacy" }
        });
    }

    /// <summary>
    /// Lists active non-terminal orders and current reservation balances for a billing invoice.
    /// </summary>
    public async Task<IActionResult> GetBillingOrdersAsync(
        int hospitalId, Billing bill, CancellationToken ct = default)
    {
        if (hospitalId <= 0 || bill == null || bill.HospitalId != hospitalId)
            return new ForbidResult();

        var (balance, balanceError) = await CalculateInvoiceBalanceAsync(hospitalId, bill, ct);
        if (balanceError != null)
            return balanceError;

        var activeOrders = await _db.HospitalPaymentOrders
            .AsNoTracking()
            .Where(x =>
                x.HospitalId == hospitalId &&
                x.BillingId == bill.Id &&
                x.Status != "Captured" && x.Status != "Cancelled")
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        var orderIds = activeOrders.Select(x => x.Id).ToList();
        var linkedOrderIds = orderIds.Count == 0
            ? new System.Collections.Generic.HashSet<long>()
            : (await _db.HospitalPaymentLinks.AsNoTracking()
                .Where(x => x.HospitalId == hospitalId &&
                    x.HospitalPaymentOrderId.HasValue &&
                    orderIds.Contains(x.HospitalPaymentOrderId.Value))
                .Select(x => x.HospitalPaymentOrderId!.Value)
                .ToListAsync(ct)).ToHashSet();

        var now = DateTime.UtcNow;
        var items = activeOrders.Select(x =>
        {
            var isExpired = x.ExpiresAt.HasValue && x.ExpiresAt.Value <= now;
            var isQrOrder = (x.IdempotencyKey != null &&
                x.IdempotencyKey.StartsWith("qr:", StringComparison.OrdinalIgnoreCase)) ||
                x.Status is "QrInitiating" or "QrIssued";
            var isLinked = linkedOrderIds.Contains(x.Id);
            var envAllowed = IsFinancialEnvironmentAllowed(x.Mode);
            var canResumeCheckout = !isLinked && !isQrOrder && x.Status == "Pending" &&
                !string.IsNullOrWhiteSpace(x.PaymentSessionId) && !isExpired && envAllowed;
            var canVerify = !isLinked && x.CashfreeCredentialId is > 0 &&
                !string.IsNullOrWhiteSpace(x.GatewayOrderId) &&
                x.Status is "Creating" or "Pending" or "QrInitiating" or "QrIssued" or "Expired" or "Failed";
            var canCancel = !isLinked && x.CashfreeCredentialId is > 0 &&
                !string.IsNullOrWhiteSpace(x.GatewayOrderId) && envAllowed &&
                IsCancellableOrder(x);

            return new
            {
                x.LocalOrderId,
                gatewayOrderId = x.GatewayOrderId,
                x.Amount,
                x.Currency,
                x.Mode,
                x.Status,
                x.CreatedAt,
                x.ExpiresAt,
                isExpired,
                isQrOrder,
                isSandbox = x.Mode == PaymentModePolicy.TestMode,
                canResumeCheckout,
                paymentSessionId = canResumeCheckout ? x.PaymentSessionId : null,
                canVerify,
                canCancel
            };
        }).ToList();

        var activeLinks = await HospitalPaymentLink
            .ActiveCashfreeReservations(_db.HospitalPaymentLinks, hospitalId, bill.Id)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .ToListAsync(ct);

        var paymentLinks = activeLinks.Select(x =>
        {
            var envAllowed = IsFinancialEnvironmentAllowed(x.Mode);
            var canReconcile = envAllowed &&
                x.CashfreeCredentialId is > 0 &&
                !string.IsNullOrWhiteSpace(x.GatewayLinkId);
            var canRevoke = canReconcile &&
                x.GatewayIdempotencyKey is not null &&
                x.GatewayIdempotencyKey != Guid.Empty &&
                x.Status != HospitalPaymentLink.StatusPaid &&
                !x.HospitalPaymentOrderId.HasValue;

            return new
            {
                paymentLinkId = x.Id,
                x.GatewayLinkId,
                x.Amount,
                x.Currency,
                x.Mode,
                x.Status,
                x.GatewayStatus,
                x.CreatedAtUtc,
                x.ExpiresAtUtc,
                x.GatewayExpiresAtUtc,
                isExpired = x.IsExpired,
                isSandbox = x.Mode == PaymentModePolicy.TestMode,
                paymentLinkUrl = x.IsActive ? x.GatewayPaymentLinkUrl : null,
                canReconcile,
                canRevoke
            };
        }).ToList();

        return new OkObjectResult(new
        {
            billingId = bill.Id,
            totalAmount = bill.TotalAmount,
            paidAmount = balance!.AlreadyPaid,
            outstandingAmount = balance.Outstanding,
            reservedOrderAmount = balance.OrderReserved,
            reservedQrAmount = balance.LegacyQrReserved,
            reservedPaymentLinkAmount = balance.LinkReserved,
            reservedAmount = balance.TotalReserved,
            availableAmount = Math.Max(0m, balance.Available),
            orders = items,
            paymentLinks
        });
    }

    /// <summary>
    /// Cancels an unpaid hospital payment order after confirming Cashfree has no live
    /// or successful payments and terminating the remote order.
    /// </summary>
    public async Task<IActionResult> CancelUnpaidOrderAsync(
        int hospitalId, Billing bill, HospitalPaymentOrder orderSnapshot, CancellationToken ct = default)
    {
        if (hospitalId <= 0 || bill == null || orderSnapshot == null ||
            bill.HospitalId != hospitalId || orderSnapshot.HospitalId != hospitalId ||
            orderSnapshot.BillingId != bill.Id || orderSnapshot.BranchId != bill.BranchId ||
            orderSnapshot.PatientId != bill.PatientId)
            return new ForbidResult();

        if (orderSnapshot.Currency != "INR" || orderSnapshot.Amount <= 0m ||
            decimal.Round(orderSnapshot.Amount, 2) != orderSnapshot.Amount ||
            orderSnapshot.CashfreeCredentialId is null or <= 0 ||
            string.IsNullOrWhiteSpace(orderSnapshot.GatewayOrderId))
            return new ConflictObjectResult(new { message = "Order payment mapping is invalid for cancellation." });

        if (!IsFinancialEnvironmentAllowed(orderSnapshot.Mode))
            return new ConflictObjectResult(new { message = "Order mode does not match the configured financial environment." });

        if (await _db.HospitalPaymentLinks.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == orderSnapshot.Id, ct))
            return new ConflictObjectResult(new { message = "Use payment link revocation for link-backed orders." });

        if (await _db.HospitalPaymentTransactions.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == orderSnapshot.Id, ct))
            return new ConflictObjectResult(new { message = "Order already has a captured payment transaction." });

        if (orderSnapshot.Status == "Cancelled")
            return new OkObjectResult(new { orderSnapshot.LocalOrderId, status = "Cancelled", reservationReleased = true });

        if (!IsCancellableOrder(orderSnapshot))
            return new ConflictObjectResult(new { message = "Order cannot be cancelled in its current state. Check payment status first." });

        try
        {
            var keyBytes = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes("cancel-order:" + orderSnapshot.LocalOrderId));
            var cancelKey = new Guid(keyBytes.AsSpan(0, 16));

            var allowNotFoundOrder = orderSnapshot.Status == "Creating" ||
                (orderSnapshot.Status == "Failed" && string.IsNullOrWhiteSpace(orderSnapshot.PaymentSessionId));

            await _gateway.TerminateOrderAsync(
                hospitalId, orderSnapshot.Mode, orderSnapshot.GatewayOrderId,
                orderSnapshot.CashfreeCredentialId.Value, cancelKey, ct, allowNotFoundOrder);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex,
                "Order cancellation rejected. HospitalId={HospitalId}, OrderId={OrderId}",
                hospitalId, orderSnapshot.Id);
            return new ConflictObjectResult(new
            {
                message = ex.Message,
                orderSnapshot.LocalOrderId
            });
        }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning(ex,
                "Order cancellation outcome uncertain. HospitalId={HospitalId}, OrderId={OrderId}",
                hospitalId, orderSnapshot.Id);
            return new ObjectResult(new
            {
                message = "Order cancellation could not be confirmed. Check payment status before retrying.",
                orderSnapshot.LocalOrderId
            })
            {
                StatusCode = 502
            };
        }

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var current = (await _db.HospitalPaymentOrders
            .FromSqlInterpolated($"SELECT * FROM HospitalPaymentOrders WHERE Id = {orderSnapshot.Id} AND HospitalId = {hospitalId} FOR UPDATE")
            .ToListAsync(ct))
            .SingleOrDefault();

        if (current == null || current.BillingId != bill.Id ||
            current.BranchId != bill.BranchId || current.PatientId != bill.PatientId ||
            current.Amount != orderSnapshot.Amount)
            return new ConflictObjectResult(new { message = "Order changed during cancellation. Reload and check status." });

        await _db.Entry(current).ReloadAsync(ct);

        if (current.Status == "Cancelled")
        {
            await tx.CommitAsync(ct);
            return new OkObjectResult(new { current.LocalOrderId, status = "Cancelled", reservationReleased = true });
        }

        if (!IsCancellableOrder(current) ||
            await _db.HospitalPaymentTransactions.AsNoTracking().AnyAsync(x => x.HospitalPaymentOrderId == current.Id, ct))
            return new ConflictObjectResult(new { message = "Order state changed during cancellation. Reservation retained." });

        var linkedAttempts = await _db.PatientAppointmentPayments
            .FromSqlInterpolated($"SELECT * FROM PatientAppointmentPayments WHERE HospitalLocalOrderId = {current.LocalOrderId} AND HospitalId = {hospitalId} AND BillingId = {bill.Id} FOR UPDATE")
            .ToListAsync(ct);

        if (linkedAttempts.Any(x => x.GatewayPaymentVerified || x.AllocationCompleted || x.Status == "Captured"))
            return new ConflictObjectResult(new { message = "Linked appointment payment requires reconciliation. Reservation retained." });

        var now = DateTime.UtcNow;
        foreach (var attempt in linkedAttempts)
        {
            attempt.Status = "Cancelled";
            attempt.UpdatedAtUtc = now;
        }

        current.Status = "Cancelled";
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new OkObjectResult(new
        {
            current.LocalOrderId,
            status = "Cancelled",
            reservationReleased = true
        });
    }

    private Task<int> RestoreReusedOrderStatusAsync(
        int hospitalId,
        long orderId,
        string? expectedGatewayPaymentId,
        string restoredStatus,
        CancellationToken ct) =>
        _db.HospitalPaymentOrders
            .Where(x => x.Id == orderId && x.HospitalId == hospitalId &&
                x.Status == "QrInitiating" &&
                x.GatewayPaymentId == expectedGatewayPaymentId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, restoredStatus), ct);

    private static bool IsCancellableOrder(HospitalPaymentOrder order) =>
        order.Status is "Creating" or "Pending" or "QrInitiating" or "QrIssued" or "Expired" or "Failed";
}
