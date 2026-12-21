using System;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AuthDemo.Data;
using AuthDemo.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AuthDemo.Services;

/// <summary>
/// Shared processor for CMS owner Cashfree subscription webhook payloads.
/// Preserves strict signature verification, durable webhook inbox recording,
/// idempotent reconciliation, and initial subscription activation.
/// </summary>
public sealed class CmsSubscriptionWebhookProcessor
{
    private readonly AppDbContext _db;
    private readonly CmsCashfreeWebhookVerifier _verifier;
    private readonly IConfiguration _configuration;
    private readonly CmsCashfreeReconciliationService _reconciliation;
    private readonly ILogger<CmsSubscriptionWebhookProcessor> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHostEnvironment? _environment;

    public CmsSubscriptionWebhookProcessor(
        AppDbContext db,
        CmsCashfreeWebhookVerifier verifier,
        IConfiguration configuration,
        CmsCashfreeReconciliationService reconciliation,
        ILogger<CmsSubscriptionWebhookProcessor> logger,
        IServiceScopeFactory scopeFactory,
        IHostEnvironment? environment = null)
    {
        _db = db;
        _verifier = verifier;
        _configuration = configuration;
        _reconciliation = reconciliation;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _environment = environment;
    }

    public async Task<IActionResult> ProcessRawAsync(
        byte[] rawBytes,
        string signature,
        string timestamp,
        string? webhookMode = null,
        CancellationToken ct = default)
    {
        var mode = webhookMode ?? PaymentModePolicy.GetConfiguredCashfreeWebhookMode(_configuration);
        if (!PaymentModePolicy.IsValidMode(mode))
        {
            return new ObjectResult(new { message = "Invalid CMS webhook configuration." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (!IsFinancialEnvironmentAllowed(_db, mode))
        {
            _logger.LogWarning("Rejected CMS webhook for disallowed environment mode. Mode={Mode}", mode);
            return new ObjectResult(new
            {
                received = false,
                message = PaymentModePolicy.GetEnvironmentMismatchMessage(_configuration, mode, _environment)
            })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        string rawBody;
        try
        {
            rawBody = new UTF8Encoding(false, true).GetString(rawBytes);
        }
        catch (DecoderFallbackException)
        {
            return new BadRequestObjectResult(new { message = "Invalid UTF-8 webhook body." });
        }

        if (!_verifier.Verify(rawBody, signature, timestamp, mode!))
        {
            return new UnauthorizedObjectResult(new
            {
                message = "Invalid Cashfree webhook signature."
            });
        }

        var eventId = "cashfree:" + Convert.ToHexString(SHA256.HashData(rawBytes));

        string eventType;
        bool isHospitalOwnedEvent = false;
        bool isSyntheticTest = false;
        bool hasCmsEntityMatch = false;
        string? parsedOrderId = null;
        string? parsedRefundId = null;
        string? parsedDisputeId = null;
        try
        {
            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            if (!CashfreeWebhookRequestReader.TryReadEventType(root, out eventType))
            {
                return new BadRequestObjectResult(new { message = "Cashfree event type is missing or conflicting." });
            }

            isSyntheticTest = CashfreeWebhookRequestReader.IsSyntheticTestEvent(root, eventType);

            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                if (data.TryGetProperty("order", out var orderObj) && orderObj.ValueKind == JsonValueKind.Object)
                    parsedOrderId = ReadJsonString(orderObj, "order_id");

                if (data.TryGetProperty("refund", out var refundObj) && refundObj.ValueKind == JsonValueKind.Object)
                {
                    parsedRefundId = ReadJsonString(refundObj, "refund_id");
                    parsedOrderId ??= ReadJsonString(refundObj, "order_id");
                }

                if (data.TryGetProperty("dispute", out var disputeObj) && disputeObj.ValueKind == JsonValueKind.Object)
                {
                    parsedDisputeId = ReadJsonString(disputeObj, "dispute_id");
                    parsedOrderId ??= ReadJsonString(disputeObj, "order_id");
                }
                else
                {
                    parsedDisputeId ??= ReadJsonString(data, "dispute_id");
                }

                if (string.Equals(eventType, "PAYMENT_LINK_EVENT", StringComparison.Ordinal))
                {
                    isHospitalOwnedEvent = true;
                }
            }
        }
        catch (JsonException)
        {
            return new BadRequestObjectResult(new { message = "Invalid Cashfree webhook JSON." });
        }

        if (isSyntheticTest)
        {
            _logger.LogInformation(
                "Acknowledged verified Cashfree dashboard test webhook on CMS endpoint. Mode={Mode}, EventType={EventType}, EventId={EventId}",
                mode, eventType, eventId);
            return new OkObjectResult(new
            {
                received = true,
                ignored = true,
                scope = "CmsTestPing",
                mode,
                eventId,
                eventType,
                message = "Verified Cashfree test webhook acknowledged."
            });
        }

        if (!string.IsNullOrWhiteSpace(parsedOrderId))
        {
            hasCmsEntityMatch = await _db.SubscriptionPurchases.AsNoTracking()
                .AnyAsync(x => x.GatewayOrderId == parsedOrderId && x.GatewayMode == mode, ct) ||
                await _db.CmsSubscriptionPaymentAttempts.AsNoTracking()
                .AnyAsync(x => x.GatewayOrderId == parsedOrderId && x.GatewayMode == mode, ct);
        }

        if (!hasCmsEntityMatch && !string.IsNullOrWhiteSpace(parsedRefundId))
        {
            hasCmsEntityMatch = await _db.CmsSubscriptionRefunds.AsNoTracking()
                .AnyAsync(x => x.GatewayRefundId == parsedRefundId && x.Mode == mode, ct);
        }

        if (!hasCmsEntityMatch && !string.IsNullOrWhiteSpace(parsedDisputeId))
        {
            hasCmsEntityMatch = await _db.CmsSubscriptionDisputes.AsNoTracking()
                .AnyAsync(x => x.GatewayDisputeId == parsedDisputeId && x.Mode == mode, ct);
        }

        if (!hasCmsEntityMatch)
        {
            if (!isHospitalOwnedEvent && !string.IsNullOrWhiteSpace(parsedOrderId))
            {
                isHospitalOwnedEvent = await _db.HospitalPaymentOrders.AsNoTracking()
                    .AnyAsync(x => x.GatewayOrderId == parsedOrderId && x.Mode == mode && x.CashfreeCredentialId > 0, ct);
            }

            if (!isHospitalOwnedEvent && !string.IsNullOrWhiteSpace(parsedRefundId))
            {
                isHospitalOwnedEvent = await _db.HospitalPaymentRefunds.AsNoTracking()
                    .AnyAsync(x => x.GatewayRefundId == parsedRefundId && x.Mode == mode, ct);
            }

            if (!isHospitalOwnedEvent && !string.IsNullOrWhiteSpace(parsedDisputeId))
            {
                isHospitalOwnedEvent = await _db.HospitalPaymentDisputes.AsNoTracking()
                    .AnyAsync(x => x.Provider == "Cashfree" && x.Mode == mode && x.GatewayDisputeId == parsedDisputeId, ct);
            }

            if (isHospitalOwnedEvent ||
                eventType is "PAYMENT_SUCCESS_WEBHOOK" or "PAYMENT_FAILED_WEBHOOK" or "PAYMENT_USER_DROPPED_WEBHOOK" or "REFUND_STATUS_WEBHOOK" ||
                IsDisputeNotification(eventType))
            {
                var scope = isHospitalOwnedEvent ? "Hospital" : "Unmatched";
                _logger.LogInformation(
                    "Ignored verified webhook on CMS subscription endpoint without mutating records. Scope={Scope}, Mode={Mode}, EventType={EventType}, EventId={EventId}",
                    scope, mode, eventType, eventId);
                return new OkObjectResult(new
                {
                    received = true,
                    ignored = true,
                    scope,
                    mode,
                    eventId,
                    eventType,
                    message = isHospitalOwnedEvent
                        ? "Webhook belongs to hospital payments and was acknowledged without modifying CMS or hospital records."
                        : "Authenticated webhook did not match any CMS subscription record and was acknowledged safely."
                });
            }
        }

        var existing = await _db.CmsPaymentWebhookEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.EventId == eventId && x.Mode == mode, ct);

        if (existing != null)
        {
            if (existing.EventType != eventType || existing.PayloadJson != rawBody)
            {
                return new ConflictObjectResult(new
                {
                    message = "Webhook event ID has conflicting content."
                });
            }

            return await ReconcileEventAsync(existing.Id, eventId, eventType, duplicate: true, ct);
        }

        var record = new CmsPaymentWebhookEvent
        {
            EventId = eventId,
            EventType = eventType,
            Mode = mode!,
            PayloadJson = rawBody,
            ProcessingStatus = "Received",
            AttemptCount = 0,
            ReceivedAt = DateTime.UtcNow
        };

        _db.CmsPaymentWebhookEvents.Add(record);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            _db.Entry(record).State = EntityState.Detached;

            var duplicate = await _db.CmsPaymentWebhookEvents
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.EventId == eventId && x.Mode == mode, ct);

            if (duplicate == null)
                throw;

            if (duplicate.EventType != eventType || duplicate.PayloadJson != rawBody)
            {
                return new ConflictObjectResult(new
                {
                    message = "Webhook event ID has conflicting content."
                });
            }

            return await ReconcileEventAsync(duplicate.Id, eventId, eventType, duplicate: true, ct);
        }

        return await ReconcileEventAsync(record.Id, eventId, eventType, duplicate: false, ct);
    }

    private async Task<IActionResult> ReconcileEventAsync(
        long recordId,
        string eventId,
        string eventType,
        bool duplicate,
        CancellationToken ct)
    {
        var alreadyStored = await _db.CmsPaymentWebhookEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == recordId, ct);

        if (alreadyStored == null)
        {
            return new ObjectResult(new { message = "Webhook record missing." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (!IsFinancialEnvironmentAllowed(_db, alreadyStored.Mode))
        {
            return new ObjectResult(new
            {
                received = true,
                eventId,
                message = "Webhook mode does not match the financial database environment."
            })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (IsDisputeNotification(eventType))
            return await HoldDisputeNotificationAsync(alreadyStored, eventId, duplicate, ct);

        if (alreadyStored.ProcessingStatus == "Processed" && eventType == "PAYMENT_SUCCESS_WEBHOOK")
        {
            if (!await ActivateVerifiedInitialPurchaseAsync(recordId, ct))
            {
                return new ObjectResult(new
                {
                    received = true,
                    eventId,
                    paymentReconciled = true,
                    activationPending = true,
                    message = "Payment reconciled but initial subscription activation is pending. Do not pay again."
                })
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                };
            }
            await PublishSubscriptionPaymentAsync(recordId);
        }

        if (alreadyStored.ProcessingStatus == "Processed")
        {
            return new OkObjectResult(new
            {
                received = true,
                duplicate = true,
                eventId,
                processingStatus = "Processed",
                message = "Webhook already processed."
            });
        }

        if (eventType == "REFUND_STATUS_WEBHOOK")
            return await ReconcileRefundWebhookAsync(alreadyStored, recordId, eventId, duplicate, ct);

        if (eventType.Contains("DISPUTE", StringComparison.OrdinalIgnoreCase) ||
            eventType.Contains("CHARGEBACK", StringComparison.OrdinalIgnoreCase) ||
            eventType.Contains("REFUND", StringComparison.OrdinalIgnoreCase))
        {
            return new ObjectResult(new
            {
                received = true,
                eventId,
                processingStatus = "ReconciliationPending",
                message = "Event stored; dedicated Cashfree reconciliation required."
            })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (eventType is "PAYMENT_FAILED_WEBHOOK" or "PAYMENT_USER_DROPPED_WEBHOOK")
            return await RecordFailedPaymentWebhookAsync(recordId, eventId, eventType, duplicate, ct);

        if (eventType != "PAYMENT_SUCCESS_WEBHOOK")
        {
            return new OkObjectResult(new
            {
                received = true,
                duplicate,
                eventId,
                eventType,
                processingStatus = "Received",
                message = "Webhook stored. Event is not eligible for payment reconciliation."
            });
        }

        var stored = await _db.CmsPaymentWebhookEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == recordId, ct);

        if (stored == null)
        {
            return new ObjectResult(new
            {
                received = false,
                message = "Webhook record could not be retrieved."
            })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (stored.ProcessingStatus == "Processed")
        {
            if (!await ActivateVerifiedInitialPurchaseAsync(recordId, ct))
            {
                return new ObjectResult(new
                {
                    received = true,
                    eventId,
                    paymentReconciled = true,
                    activationPending = true,
                    message = "Payment reconciled but initial subscription activation is pending. Do not pay again."
                })
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                };
            }
            await PublishSubscriptionPaymentAsync(recordId);
            return new OkObjectResult(new
            {
                received = true,
                duplicate = true,
                eventId,
                processingStatus = "Processed",
                message = "Webhook payment was already reconciled."
            });
        }

        string result;
        try
        {
            result = await _reconciliation.ProcessAsync(recordId);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "CMS Cashfree reconciliation failed. EventId={EventId}, RecordId={RecordId}",
                eventId,
                recordId);

            return new ObjectResult(new
            {
                received = true,
                eventId,
                processingStatus = "ReconciliationPending",
                message = "Webhook saved but payment reconciliation failed."
            })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (result == "Processed" || result == "AlreadyProcessed")
        {
            if (!await ActivateVerifiedInitialPurchaseAsync(recordId, ct))
            {
                return new ObjectResult(new
                {
                    received = true,
                    eventId,
                    paymentReconciled = true,
                    activationPending = true,
                    message = "Payment reconciled but initial subscription activation is pending. Do not pay again."
                })
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                };
            }
            await PublishSubscriptionPaymentAsync(recordId);
            return new OkObjectResult(new
            {
                received = true,
                duplicate,
                eventId,
                processingStatus = "Processed",
                reconciliation = result,
                message = "Cashfree webhook reconciled; check purchase status for payment mode and activation details."
            });
        }

        if (result is "PaymentAmountMismatch" or "InvalidPaymentCurrency" or "DuplicatePaymentRequiresReview")
        {
            _logger.LogWarning(
                "CMS Cashfree webhook flagged or rejected. EventId={EventId}, Result={Result}",
                eventId,
                result);

            return new ConflictObjectResult(new
            {
                received = result == "DuplicatePaymentRequiresReview",
                duplicate,
                eventId,
                processingStatus = result,
                requiresManualReview = result == "DuplicatePaymentRequiresReview",
                message = result == "DuplicatePaymentRequiresReview"
                    ? "Duplicate payment received for an already-settled subscription purchase. Manual refund review required."
                    : "Webhook payment amount or currency does not match the subscription purchase."
            });
        }

        _logger.LogWarning(
            "CMS Cashfree webhook reconciliation incomplete. EventId={EventId}, Result={Result}",
            eventId,
            result);

        return new ObjectResult(new
        {
            received = true,
            duplicate,
            eventId,
            processingStatus = "ReconciliationPending",
            reconciliation = result,
            message = "Webhook stored but payment reconciliation is incomplete."
        })
        {
            StatusCode = StatusCodes.Status503ServiceUnavailable
        };
    }

    private async Task<IActionResult> ReconcileRefundWebhookAsync(
        CmsPaymentWebhookEvent alreadyStored,
        long recordId,
        string eventId,
        bool duplicate,
        CancellationToken ct)
    {
        string? refundId;
        string? paymentId;
        decimal? refundAmount;
        string? refundCurrency;
        string? refundStatus;
        string? orderId;
        try
        {
            using var refundDoc = JsonDocument.Parse(alreadyStored.PayloadJson);
            if (!refundDoc.RootElement.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("refund", out var entity) ||
                entity.ValueKind != JsonValueKind.Object)
            {
                return new ObjectResult(new { message = "Refund payload requires reconciliation." })
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                };
            }

            refundId = ReadJsonString(entity, "refund_id");
            paymentId = ReadJsonString(entity, "cf_payment_id");
            orderId = ReadJsonString(entity, "order_id");
            refundCurrency = ReadJsonString(entity, "refund_currency");
            refundStatus = ReadJsonString(entity, "refund_status");
            refundAmount = ReadDecimal(entity, "refund_amount");
        }
        catch (JsonException)
        {
            return new ObjectResult(new { message = "Invalid refund webhook JSON." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (string.IsNullOrWhiteSpace(refundId) ||
            string.IsNullOrWhiteSpace(orderId) ||
            !refundAmount.HasValue || refundAmount.Value <= 0 || refundCurrency != "INR" ||
            refundStatus is not ("SUCCESS" or "FAILED"))
        {
            return new ObjectResult(new { message = "Refund details or final status require reconciliation." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        var candidates = await _db.CmsSubscriptionRefunds.AsNoTracking()
            .Where(x => x.GatewayRefundId == refundId && x.Mode == alreadyStored.Mode)
            .Take(2).ToListAsync(ct);
        if (candidates.Count != 1)
        {
            return new ObjectResult(new { message = "Unique original refund required." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        var originalRefund = candidates[0];
        var originalPurchase = await _db.SubscriptionPurchases.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == originalRefund.SubscriptionPurchaseId, ct);
        if (originalPurchase == null || !originalPurchase.HasVerifiedCashfreePayment ||
            originalPurchase.GatewayMode != alreadyStored.Mode ||
            originalPurchase.GatewayOrderId != orderId ||
            originalPurchase.GatewayPaymentId != originalRefund.GatewayPaymentId ||
            originalRefund.Amount != refundAmount ||
            (paymentId != null && paymentId != originalPurchase.GatewayPaymentId))
        {
            return new ObjectResult(new { message = "Original refund context mismatch." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var gateway = scope.ServiceProvider.GetRequiredService<CmsSubscriptionCashfreeService>();
            var remote = await gateway.FetchRefundAsync(alreadyStored.Mode, orderId!, refundId!,
                originalPurchase.CashfreeCredentialId!.Value, ct);
            if (ReadJsonString(remote, "refund_id") != refundId ||
                ReadJsonString(remote, "order_id") != orderId ||
                ReadJsonString(remote, "cf_payment_id") != originalPurchase.GatewayPaymentId ||
                ReadJsonString(remote, "refund_currency") != "INR" ||
                ReadDecimal(remote, "refund_amount") != originalRefund.Amount ||
                ReadJsonString(remote, "refund_status") != refundStatus)
            {
                return new ObjectResult(new { message = "Independent refund evidence differs; reconciliation required." })
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                };
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning("CMS refund verification unavailable. RecordId={RecordId}, ErrorType={ErrorType}", recordId, ex.GetType().Name);
            return new ObjectResult(new { message = "Refund verification unavailable; reservation retained." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

        var refundEvent = (await _db.CmsPaymentWebhookEvents
            .FromSqlInterpolated($"SELECT * FROM CmsPaymentWebhookEvents WHERE Id = {recordId} FOR UPDATE")
            .ToListAsync(ct))
            .SingleOrDefault();

        if (refundEvent == null)
        {
            await tx.RollbackAsync(ct);
            return new ObjectResult(new { message = "Refund webhook record missing." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (refundEvent.EventId != alreadyStored.EventId ||
            refundEvent.EventType != alreadyStored.EventType ||
            refundEvent.Mode != alreadyStored.Mode ||
            refundEvent.PayloadJson != alreadyStored.PayloadJson)
        {
            await tx.RollbackAsync(ct);
            return new ObjectResult(new { message = "Refund webhook changed during processing." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (refundEvent.ProcessingStatus == "Processed")
        {
            await tx.CommitAsync(ct);
            return new OkObjectResult(new
            {
                received = true,
                duplicate = true,
                eventId,
                processingStatus = "Processed"
            });
        }

        var savedRefund = (await _db.CmsSubscriptionRefunds
            .FromSqlInterpolated($"SELECT * FROM CmsSubscriptionRefunds WHERE Id = {originalRefund.Id} FOR UPDATE")
            .ToListAsync(ct))
            .SingleOrDefault();

        if (savedRefund == null || savedRefund.Mode != refundEvent.Mode ||
            savedRefund.GatewayRefundId != refundId ||
            savedRefund.SubscriptionPurchaseId != originalRefund.SubscriptionPurchaseId ||
            savedRefund.GatewayPaymentId != originalRefund.GatewayPaymentId)
        {
            await tx.RollbackAsync(ct);
            return new ObjectResult(new { message = "CMS refund ID not linked for this mode; reconciliation required." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        var purchase = await _db.SubscriptionPurchases
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == savedRefund.SubscriptionPurchaseId, ct);

        if (purchase == null || !purchase.HasVerifiedCashfreePayment ||
            purchase.CashfreeCredentialId != originalPurchase.CashfreeCredentialId ||
            !IsFinancialEnvironmentAllowed(_db, refundEvent.Mode) || purchase.GatewayMode != refundEvent.Mode ||
            purchase.GatewayOrderId != orderId ||
            string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
            (!string.IsNullOrWhiteSpace(paymentId) && purchase.GatewayPaymentId != paymentId) ||
            savedRefund.Amount != refundAmount.Value ||
            (!string.IsNullOrWhiteSpace(savedRefund.GatewayPaymentId) &&
             savedRefund.GatewayPaymentId != purchase.GatewayPaymentId))
        {
            await tx.RollbackAsync(ct);
            return new ObjectResult(new { message = "Refund payment identity or amount does not match its CMS purchase." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if ((savedRefund.Status == "processed" && refundStatus != "SUCCESS") ||
            (savedRefund.Status == "failed" && refundStatus != "FAILED"))
        {
            return new ObjectResult(new { message = "Conflicting terminal refund evidence; manual review required." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        var now = DateTime.UtcNow;
        paymentId = purchase.GatewayPaymentId;
        if (refundStatus == "SUCCESS")
        {
            savedRefund.Status = "processed";
            savedRefund.CompletedAt ??= now;
        }
        else if (savedRefund.Status != "processed")
        {
            savedRefund.Status = "failed";
        }

        savedRefund.GatewayPaymentId ??= paymentId;
        refundEvent.GatewayPaymentId = paymentId;
        refundEvent.GatewayOrderId = purchase.GatewayOrderId;
        refundEvent.SubscriptionPurchaseId = purchase.Id;
        refundEvent.ProcessingStatus = "Processed";
        refundEvent.ProcessedAt = now;
        if (refundEvent.AttemptCount < int.MaxValue) refundEvent.AttemptCount++;

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new OkObjectResult(new
        {
            received = true,
            duplicate,
            eventId,
            processingStatus = "Processed",
            refundId
        });
    }

    private static bool IsDisputeNotification(string eventType) =>
        eventType.Contains("DISPUTE", StringComparison.OrdinalIgnoreCase) ||
        eventType.Contains("CHARGEBACK", StringComparison.OrdinalIgnoreCase);

    private async Task<IActionResult> HoldDisputeNotificationAsync(
        CmsPaymentWebhookEvent snapshot, string eventId, bool duplicate, CancellationToken ct)
    {
        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var stored = (await _db.CmsPaymentWebhookEvents.FromSqlInterpolated(
                $"SELECT * FROM CmsPaymentWebhookEvents WHERE Id = {snapshot.Id} FOR UPDATE")
                .ToListAsync(ct))
                .SingleOrDefault();
            if (stored == null || stored.EventId != eventId ||
                stored.EventId != snapshot.EventId || stored.Mode != snapshot.Mode ||
                stored.EventType != snapshot.EventType || stored.PayloadJson != snapshot.PayloadJson ||
                !stored.EventId.StartsWith("cashfree:", StringComparison.Ordinal) ||
                !IsDisputeNotification(stored.EventType))
            {
                return new ObjectResult(new { received = false, message = "Dispute inbox identity requires review." })
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                };
            }

            if (stored.ProcessingStatus != "Processed")
            {
                stored.ProcessingStatus = "ReviewRequired";
                stored.LastError = "CMS dispute contract and original merchant attribution require verification.";
                await _db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);
            return new ObjectResult(new
            {
                received = true,
                stored = true,
                duplicate,
                eventId,
                recordId = stored.Id,
                processingStatus = stored.ProcessingStatus,
                requiresManualReview = true,
                disputeEvidenceVerified = false,
                originalMerchantAttributionVerified = false,
                financialProcessingConfirmed = false,
                message = "Dispute notification retained; dedicated reconciliation is not enabled."
            })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning("CMS dispute inbox review failed. RecordId={RecordId}, ErrorType={ErrorType}",
                snapshot.Id, ex.GetType().Name);
            return new ObjectResult(new
            {
                received = true,
                eventId,
                message = "Dispute review status could not be confirmed; reconcile stored inbox record."
            })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }
    }

    private async Task<bool> ActivateVerifiedInitialPurchaseAsync(long eventRecordId, CancellationToken ct)
    {
        try
        {
            return await RecoverVerifiedInitialPurchaseAsync(eventRecordId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _db.ChangeTracker.Clear();
            _logger.LogWarning(ex, "CMS subscription activation requires recovery. EventRecordId={EventRecordId}", eventRecordId);
            return false;
        }
    }

    private async Task<bool> RecoverVerifiedInitialPurchaseAsync(long eventRecordId, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var webhook = await _db.CmsPaymentWebhookEvents.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == eventRecordId, ct);
        if (webhook == null || webhook.ProcessingStatus != "Processed" ||
            webhook.EventType != "PAYMENT_SUCCESS_WEBHOOK" || !webhook.SubscriptionPurchaseId.HasValue)
            return false;

        if (!IsFinancialEnvironmentAllowed(_db, webhook.Mode) ||
            string.IsNullOrWhiteSpace(webhook.PayloadJson) ||
            webhook.EventId != "cashfree:" + Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(webhook.PayloadJson))))
            return false;

        var purchase = (await _db.SubscriptionPurchases
            .FromSqlInterpolated($"SELECT * FROM SubscriptionPurchases WHERE Id = {webhook.SubscriptionPurchaseId.Value} FOR UPDATE")
            .ToListAsync(ct))
            .SingleOrDefault();
        if (purchase == null || purchase.GatewayOrderId != webhook.GatewayOrderId ||
            purchase.GatewayPaymentId != webhook.GatewayPaymentId ||
            purchase.GatewayMode != webhook.Mode ||
            !purchase.HasVerifiedCashfreePayment)
            return false;

        if (!await HasOriginalCredentialAsync(_db, purchase, ct)) return false;
        if (purchase.PurchaseType is not ("Initial" or "Renewal" or "Upgrade")) return false;
        if (purchase.ActivatedAt.HasValue)
        {
            await tx.CommitAsync(ct);
            return true;
        }
        if (purchase.PurchaseType != "Initial")
        {
            await tx.CommitAsync(ct);
            return true;
        }

        if (!purchase.HospitalId.HasValue &&
            ((purchase.AdminCreationStatus == "Pending" && !purchase.AdminUserId.HasValue) ||
             (purchase.AdminCreationStatus == "Created" && purchase.AdminUserId is > 0)))
        {
            await tx.CommitAsync(ct);
            return true;
        }

        if (purchase.AdminCreationStatus != "Created" ||
            purchase.AdminUserId is not > 0 || purchase.HospitalId is not > 0 ||
            purchase.SubscriptionPlanId <= 0 || purchase.Amount <= 0 || !purchase.PurchasedIncludesCms ||
            purchase.PurchasedMaxBranches is < 1 or > 10000 ||
            purchase.PurchasedDailyAppointmentLimit is < 1 or > 1000000 ||
            purchase.PurchasedDurationMonths is not (1 or 3 or 6 or 12))
            return false;

        var admin = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x =>
            x.Id == purchase.AdminUserId.Value && x.Role == "Admin" &&
            x.IsActive && x.EmailVerified && !x.MustChangePassword && x.HospitalId == purchase.HospitalId, ct);
        if (admin == null) return false;

        if (await _db.SubscriptionPurchases.AnyAsync(x => x.Id != purchase.Id &&
                x.GatewayPaymentId == purchase.GatewayPaymentId, ct) ||
            await _db.CmsSubscriptionRefunds.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id && x.Status != "failed", ct) ||
            await _db.CmsSubscriptionDisputes.AnyAsync(x =>
                x.SubscriptionPurchaseId == purchase.Id || x.GatewayPaymentId == purchase.GatewayPaymentId, ct) ||
            !await _db.Hospitals.AnyAsync(x => x.Id == purchase.HospitalId, ct) ||
            !await _db.SubscriptionPlans.AnyAsync(x => x.Id == purchase.SubscriptionPlanId, ct))
            return false;

        var exists = await _db.ClinicSubscriptions.AnyAsync(x => x.HospitalId == purchase.HospitalId, ct);
        if (exists) return false;

        var now = DateTime.UtcNow;
        _db.ClinicSubscriptions.Add(new ClinicSubscription
        {
            HospitalId = purchase.HospitalId.Value,
            SubscriptionPlanId = purchase.SubscriptionPlanId,
            StartDate = now,
            EndDate = now.AddMonths(purchase.PurchasedDurationMonths),
            Amount = purchase.Amount,
            Status = "Active",
            IncludesCms = purchase.PurchasedIncludesCms,
            IncludesLab = purchase.PurchasedIncludesLab,
            IncludesPharmacy = purchase.PurchasedIncludesPharmacy,
            PurchasedMaxBranches = purchase.PurchasedMaxBranches,
            PurchasedDailyAppointmentLimit = purchase.PurchasedDailyAppointmentLimit,
            CreatedByUserId = admin.Id,
            CreatedAt = now
        });
        purchase.ActivatedAt = now;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private async Task PublishSubscriptionPaymentAsync(long eventRecordId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var webhook = await db.CmsPaymentWebhookEvents.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == eventRecordId, ct);
            if (webhook == null || !IsFinancialEnvironmentAllowed(db, webhook.Mode) ||
                webhook.ProcessingStatus != "Processed" ||
                webhook.EventType != "PAYMENT_SUCCESS_WEBHOOK" ||
                !webhook.SubscriptionPurchaseId.HasValue ||
                !webhook.EventId.StartsWith("cashfree:", StringComparison.Ordinal))
                return;
            var purchaseId = webhook.SubscriptionPurchaseId.Value;
            var purchase = await db.SubscriptionPurchases.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == purchaseId, ct);
            if (purchase == null || !purchase.HasVerifiedCashfreePayment || purchase.GatewayMode != webhook.Mode ||
                purchase.GatewayOrderId != webhook.GatewayOrderId ||
                purchase.GatewayPaymentId != webhook.GatewayPaymentId ||
                purchase.PaymentStatus != "Paid" || !purchase.IsGatewayPaymentVerified ||
                !purchase.GatewayVerifiedAt.HasValue || !purchase.PaidAt.HasValue ||
                purchase.CashfreeCredentialId is null or <= 0 || purchase.Amount <= 0m ||
                string.IsNullOrWhiteSpace(purchase.GatewayOrderId) ||
                string.IsNullOrWhiteSpace(purchase.GatewayPaymentId) ||
                purchase.PurchaseType is not ("Initial" or "Renewal" or "Upgrade"))
                return;

            var recipients = await db.Users.AsNoTracking()
                .Where(x => x.IsActive && (x.Role == "SuperAdmin" ||
                    (x.Role == "Admin" && x.Id == purchase.AdminUserId &&
                     x.HospitalId == purchase.HospitalId)))
                .Select(x => x.Id).Distinct().ToListAsync(ct);
            if (!await HasOriginalCredentialAsync(db, purchase, ct)) return;
            var title = PaymentModePolicy.GetNotificationTitle("Subscription payment received", webhook.Mode);
            var message = PaymentModePolicy.GetNotificationMessage(FormattableString.Invariant(
                $"Cashfree subscription payment INR {purchase.Amount:F2} recorded for hospital {purchase.HospitalId}, purchase {purchase.Id}."), webhook.Mode);
            foreach (var userId in recipients)
            {
                var target = userId.ToString(CultureInfo.InvariantCulture);
                if (await db.Notifications.AnyAsync(x => x.PatientId == null &&
                    x.TargetUsers == target && x.TargetRoles == null &&
                    x.Title == title && x.Message == message, ct))
                    continue;
                db.Notifications.Add(new Notification
                {
                    Title = title,
                    Message = message,
                    TargetUsers = target,
                    IsRead = false,
                    IsSent = true,
                    CreatedAt = DateTime.UtcNow
                });
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Subscription payment committed; dashboard notification failed. EventRecordId={EventRecordId}", eventRecordId);
        }
    }

    private bool IsFinancialEnvironmentAllowed(AppDbContext db, string? mode) =>
        PaymentModePolicy.IsFinancialEnvironmentAllowed(_configuration, db, mode, _environment);

    private static async Task<bool> HasOriginalCredentialAsync(
        AppDbContext db,
        SubscriptionPurchase purchase,
        CancellationToken ct)
    {
        var credential = await db.CashfreeMerchantCredentials.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == purchase.CashfreeCredentialId &&
                x.MerchantType == "CMS" && x.HospitalId == null && x.Mode == purchase.GatewayMode, ct);
        return credential != null && credential.IsVerified && credential.HasStoredCredentials() &&
            PaymentModePolicy.IsModeAllowed(purchase.GatewayMode, credential.Mode);
    }

    private static decimal? ReadDecimal(JsonElement entity, string name)
    {
        if (!entity.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(),
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number))
            return number;
        return null;
    }

    private async Task<IActionResult> RecordFailedPaymentWebhookAsync(
        long recordId,
        string eventId,
        string eventType,
        bool duplicate,
        CancellationToken ct)
    {
        var webhook = await _db.CmsPaymentWebhookEvents
            .FirstOrDefaultAsync(x => x.Id == recordId, ct);
        if (webhook == null)
        {
            return new ObjectResult(new { received = false, message = "Webhook record could not be retrieved." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
        }

        if (webhook.ProcessingStatus == "Processed")
        {
            return new OkObjectResult(new
            {
                received = true,
                duplicate = true,
                eventId,
                eventType,
                processingStatus = "Processed",
                message = "Failed payment webhook already processed."
            });
        }

        string? orderId = null;
        string failureReason = eventType == "PAYMENT_USER_DROPPED_WEBHOOK"
            ? "Checkout was closed or cancelled before completing payment."
            : "Payment failed at Cashfree.";

        try
        {
            using var document = JsonDocument.Parse(webhook.PayloadJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("data", out var data) &&
                data.ValueKind == JsonValueKind.Object)
            {
                if (data.TryGetProperty("order", out var orderObj) && orderObj.ValueKind == JsonValueKind.Object)
                    orderId = ReadJsonString(orderObj, "order_id");

                if (data.TryGetProperty("payment", out var paymentObj) && paymentObj.ValueKind == JsonValueKind.Object)
                {
                    var message = ReadJsonString(paymentObj, "payment_message");
                    if (!string.IsNullOrWhiteSpace(message))
                        failureReason = message.Trim();
                }
            }
        }
        catch (JsonException)
        {
            return new BadRequestObjectResult(new { message = "Invalid Cashfree webhook JSON." });
        }

        if (failureReason.Length > 500)
            failureReason = failureReason[..500];

        if (!string.IsNullOrWhiteSpace(orderId))
        {
            await using var tx = await _db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable, ct);

            var attempt = await _db.CmsSubscriptionPaymentAttempts
                .FirstOrDefaultAsync(x =>
                    x.GatewayOrderId == orderId &&
                    x.GatewayMode == webhook.Mode, ct);

            var purchase = await _db.SubscriptionPurchases
                .FirstOrDefaultAsync(x =>
                    (attempt != null && x.Id == attempt.SubscriptionPurchaseId) ||
                    (attempt == null &&
                     x.GatewayOrderId == orderId &&
                     x.GatewayMode == webhook.Mode &&
                     x.CashfreeCredentialId > 0 &&
                     x.RazorpayCredentialId == null), ct);

            if (attempt != null && attempt.Status is "Pending" or "Active")
            {
                attempt.Status = "Failed";
                attempt.GatewayOrderStatus ??= eventType == "PAYMENT_USER_DROPPED_WEBHOOK" ? "USER_DROPPED" : "FAILED";
                attempt.Notes = failureReason;
                attempt.UpdatedAtUtc = DateTime.UtcNow;
            }

            if (purchase != null &&
                string.Equals(purchase.GatewayOrderId, orderId, StringComparison.Ordinal) &&
                purchase.CanRequestPaymentResume)
            {
                purchase.PaymentStatus = "Failed";
                purchase.PaymentFailureReason = failureReason;
            }

            webhook.SubscriptionPurchaseId ??= purchase?.Id;
            webhook.GatewayOrderId ??= orderId;
            webhook.ProcessingStatus = "Processed";
            webhook.AttemptCount++;
            webhook.ProcessedAt ??= DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        else
        {
            webhook.ProcessingStatus = "Processed";
            webhook.AttemptCount++;
            webhook.ProcessedAt ??= DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return new OkObjectResult(new
        {
            received = true,
            duplicate,
            eventId,
            eventType,
            processingStatus = "Processed",
            message = "Failed payment webhook recorded."
        });
    }

    private static string? ReadJsonString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }
}
