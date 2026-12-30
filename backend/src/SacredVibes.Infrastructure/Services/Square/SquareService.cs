using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SacredVibes.Application.Features.Bookings.DTOs;
using SacredVibes.Application.Features.Bookings.Services;
using SacredVibes.Application.Features.Payments;
using SacredVibes.Application.Features.Subscribers.DTOs;
using SacredVibes.Domain.Entities;
using SacredVibes.Domain.Enums;
using SacredVibes.Infrastructure.Data;

namespace SacredVibes.Infrastructure.Services.Square;

/// <summary>
/// Square integration service.
/// CONFIGURATION REQUIRED: Set Square:AccessToken, Square:LocationId, Square:ApplicationId, and Square:WebhookSignatureKey
/// in appsettings or environment variables. Use the Square Developer Dashboard to obtain these values.
/// For sandbox testing, set Square:Environment to "sandbox".
/// </summary>
public class SquareService : ISquareService
{
    private readonly IConfiguration _config;
    private readonly ILogger<SquareService> _logger;
    private readonly AppDbContext _db;
    private readonly HttpClient _http;
    private readonly IBookingNotificationService _notifications;

    private string AccessToken => _config["Square:AccessToken"] ?? throw new InvalidOperationException("Square:AccessToken not configured");
    private string LocationId => _config["Square:LocationId"] ?? throw new InvalidOperationException("Square:LocationId not configured");
    private string WebhookSignatureKey => _config["Square:WebhookSignatureKey"] ?? string.Empty;
    private bool IsSandbox => (_config["Square:Environment"] ?? "sandbox").Equals("sandbox", StringComparison.OrdinalIgnoreCase);
    private string BaseUrl => IsSandbox ? "https://connect.squareupsandbox.com" : "https://connect.squareup.com";
    private const string SquareVersion = "2026-01-22";

    public SquareService(
        IConfiguration config,
        ILogger<SquareService> logger,
        AppDbContext db,
        IHttpClientFactory httpClientFactory,
        IBookingNotificationService notifications)
    {
        _config = config;
        _logger = logger;
        _db = db;
        _http = httpClientFactory.CreateClient("Square");
        _notifications = notifications;
    }

    public async Task<CheckoutResponse> CreateCheckoutAsync(CreateCheckoutRequest request, BookingDto booking, CancellationToken ct = default)
    {
        ConfigureSquareHeaders();

        var idempotencyKey = Guid.NewGuid().ToString();
        var amountMoney = new
        {
            amount = (long)(booking.Amount * 100), // Square uses cents
            currency = booking.Currency
        };

        var body = new
        {
            idempotency_key = idempotencyKey,
            order = new
            {
                location_id = LocationId,
                reference_id = booking.Id.ToString(),
                line_items = new[]
                {
                    new
                    {
                        name = booking.ServiceOfferingName ?? booking.EventOfferingName ?? "Sacred Vibes Booking",
                        quantity = "1",
                        base_price_money = amountMoney
                    }
                },
                customer_note = booking.CustomerNotes
            },
            checkout_options = new
            {
                redirect_url = request.ReturnUrl,
                merchant_support_email = "info@sacredvibesyoga.com",
                allow_tipping = false,
                ask_for_shipping_address = false
            },
            pre_populated_data = new
            {
                buyer_email = booking.CustomerEmail,
                buyer_phone_number = booking.CustomerPhone
            }
        };

        try
        {
            var json = JsonSerializer.Serialize(body);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await _http.PostAsync($"{BaseUrl}/v2/online-checkout/payment-links", content, ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square checkout creation failed: {Status} {Body}", response.StatusCode, responseBody);
                throw new InvalidOperationException($"Square checkout failed: {responseBody}");
            }

            using var doc = JsonDocument.Parse(responseBody);
            var paymentLink = doc.RootElement.GetProperty("payment_link");
            var checkoutUrl = paymentLink.GetProperty("url").GetString() ?? throw new InvalidOperationException("No checkout URL returned");
            var checkoutId = paymentLink.GetProperty("id").GetString();

            return new CheckoutResponse
            {
                CheckoutUrl = checkoutUrl,
                ExternalCheckoutId = checkoutId,
                Provider = "Square"
            };
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            _logger.LogError(ex, "Exception creating Square checkout for booking {BookingId}", booking.Id);
            throw;
        }
    }

    public async Task<SquarePaymentStatusResult> GetPaymentStatusAsync(string squarePaymentId, CancellationToken ct = default)
    {
        ConfigureSquareHeaders();

        try
        {
            var response = await _http.GetAsync($"{BaseUrl}/v2/payments/{squarePaymentId}", ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Square payment status check failed: {Status} for {PaymentId}", response.StatusCode, squarePaymentId);
                return new SquarePaymentStatusResult { Found = false, Error = $"HTTP {response.StatusCode}" };
            }

            using var doc = JsonDocument.Parse(body);
            var payment = doc.RootElement.GetProperty("payment");
            var status = payment.GetProperty("status").GetString() ?? "UNKNOWN";
            var amountMoney = payment.GetProperty("amount_money");
            var amount = amountMoney.GetProperty("amount").GetInt64() / 100m;
            var currency = amountMoney.GetProperty("currency").GetString() ?? "USD";

            return new SquarePaymentStatusResult
            {
                Found = true,
                Status = status,
                Amount = amount,
                Currency = currency
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception checking Square payment status for {PaymentId}", squarePaymentId);
            return new SquarePaymentStatusResult { Found = false, Error = ex.Message };
        }
    }

    public async Task<WebhookProcessResult> ProcessWebhookAsync(string rawPayload, string squareSignature, CancellationToken ct = default)
    {
        if (!await ValidateWebhookSignatureAsync(rawPayload, squareSignature, ct))
        {
            _logger.LogWarning("Square webhook signature validation failed");
            return new WebhookProcessResult { Success = false, Message = "Invalid signature" };
        }

        using var doc = JsonDocument.Parse(rawPayload);
        var root = doc.RootElement;
        var eventType = root.TryGetProperty("type", out var typeEl) ? typeEl.GetString() ?? "" : "";
        var eventId = root.TryGetProperty("event_id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString() : Guid.NewGuid().ToString();

        // Record the event
        var webhookEvent = new WebhookEvent
        {
            Provider = "Square",
            EventType = eventType,
            ExternalEventId = eventId,
            PayloadJson = rawPayload
        };

        // Check for duplicate
        var existing = await _db.WebhookEvents.FirstOrDefaultAsync(w => w.ExternalEventId == eventId, ct);
        if (existing is not null)
        {
            _logger.LogInformation("Duplicate Square webhook event {EventId} ignored", eventId);
            return new WebhookProcessResult { Success = true, EventType = eventType, Message = "Duplicate ignored" };
        }

        await _db.WebhookEvents.AddAsync(webhookEvent, ct);

        try
        {
            string? entityId = null;

            switch (eventType)
            {
                case "payment.created":
                case "payment.completed":
                case "payment.updated":
                    entityId = await HandlePaymentEventAsync(root, eventType, ct);
                    break;
                case "order.created":
                case "order.completed":
                case "order.updated":
                    entityId = await HandleOrderEventAsync(root, ct);
                    break;
                case "refund.created":
                case "refund.updated":
                    entityId = await HandleRefundEventAsync(root, ct);
                    break;
                default:
                    _logger.LogInformation("Unhandled Square webhook event type: {EventType}", eventType);
                    break;
            }

            webhookEvent.IsProcessed = true;
            webhookEvent.ProcessedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            return new WebhookProcessResult { Success = true, EventType = eventType, EntityId = entityId };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing Square webhook {EventType} {EventId}", eventType, eventId);
            webhookEvent.ProcessingError = ex.Message;
            webhookEvent.RetryCount++;
            await _db.SaveChangesAsync(ct);
            return new WebhookProcessResult { Success = false, EventType = eventType, Message = ex.Message };
        }
    }

    private async Task<string?> HandlePaymentEventAsync(JsonElement root, string eventType, CancellationToken ct)
    {
        if (!root.TryGetProperty("data", out var data)) return null;
        if (!data.TryGetProperty("object", out var obj)) return null;
        if (!obj.TryGetProperty("payment", out var payment)) return null;

        var squarePaymentId = payment.TryGetProperty("id", out var pid) ? pid.GetString() : null;
        if (squarePaymentId is null) return null;

        var referenceId = payment.TryGetProperty("reference_id", out var refEl) ? refEl.GetString() : null;
        var status = payment.TryGetProperty("status", out var statusEl) ? statusEl.GetString() : null;
        var amountMoney = payment.TryGetProperty("amount_money", out var amEl) ? amEl : (JsonElement?)null;
        var amountCents = amountMoney?.TryGetProperty("amount", out var cents) == true ? cents.GetInt64() : 0L;
        var currency = amountMoney?.TryGetProperty("currency", out var curr) == true ? curr.GetString() : "USD";

        // Try to find associated booking by ExternalPaymentId or by reference_id
        Booking? booking = null;
        if (squarePaymentId is not null)
            booking = await _db.Bookings
                .Include(b => b.Brand).Include(b => b.ServiceOffering).Include(b => b.EventOffering)
                .FirstOrDefaultAsync(b => b.ExternalPaymentId == squarePaymentId, ct);

        if (booking is null && referenceId is not null && Guid.TryParse(referenceId, out var bookingId))
            booking = await _db.Bookings
                .Include(b => b.Brand).Include(b => b.ServiceOffering).Include(b => b.EventOffering)
                .FirstOrDefaultAsync(b => b.Id == bookingId, ct);

        if (booking is not null)
        {
            booking.ExternalPaymentId = squarePaymentId;
            booking.PaymentStatus = status switch
            {
                "COMPLETED" => PaymentStatus.Completed,
                "FAILED" or "CANCELED" => PaymentStatus.Failed,
                _ => PaymentStatus.Processing
            };

            if (booking.PaymentStatus == PaymentStatus.Completed)
            {
                booking.Status = BookingStatus.Paid;
                booking.ConfirmedAt ??= DateTime.UtcNow;
                await NotifyPaymentConfirmedAsync(booking, ct);
            }

            // Create or update payment record
            var existingRecord = await _db.PaymentRecords.FirstOrDefaultAsync(p => p.ProviderPaymentId == squarePaymentId, ct);
            if (existingRecord is null)
            {
                await _db.PaymentRecords.AddAsync(new PaymentRecord
                {
                    BookingId = booking.Id,
                    Provider = "Square",
                    ProviderPaymentId = squarePaymentId!,
                    Amount = amountCents / 100m,
                    Currency = currency ?? "USD",
                    Status = booking.PaymentStatus,
                    RawPayloadJson = root.GetRawText(),
                    ProcessedAt = DateTime.UtcNow
                }, ct);
            }
        }

        return squarePaymentId;
    }

    // Best-effort: an email failure must never break webhook processing, since Square
    // expects a prompt 200 and may retry an unacked webhook.
    private async Task NotifyPaymentConfirmedAsync(Booking booking, CancellationToken ct)
    {
        var serviceName = booking.ServiceOffering?.Name ?? booking.EventOffering?.Name ?? booking.BookingType.ToString();
        var requestedStartAt = booking.RequestedStartAt ?? booking.EventOffering?.StartAt;
        var requestedTimeZone = booking.RequestedTimeZone ?? booking.EventOffering?.TimeZone;

        await _notifications.SendBookingPaymentConfirmedAsync(new BookingNotificationData(
            CustomerName: booking.CustomerName,
            CustomerEmail: booking.CustomerEmail,
            ServiceName: serviceName,
            BookingType: booking.BookingType.ToString(),
            Amount: booking.Amount,
            Currency: booking.Currency,
            BrandName: booking.Brand?.Name ?? string.Empty,
            BookingId: booking.Id,
            RequestedStartAt: requestedStartAt,
            RequestedTimeZone: requestedTimeZone
        ), ct);
    }

    private async Task<string?> HandleOrderEventAsync(JsonElement root, CancellationToken ct)
    {
        // Basic order handling — extract order id and log
        if (!root.TryGetProperty("data", out var data)) return null;
        if (!data.TryGetProperty("object", out var obj)) return null;
        if (!obj.TryGetProperty("order_created", out var orderData) &&
            !obj.TryGetProperty("order_updated", out orderData)) return null;

        var orderId = orderData.TryGetProperty("order_id", out var oid) ? oid.GetString() : null;
        _logger.LogInformation("Square order event processed: {OrderId}", orderId);
        await Task.CompletedTask;
        return orderId;
    }

    private async Task<string?> HandleRefundEventAsync(JsonElement root, CancellationToken ct)
    {
        if (!root.TryGetProperty("data", out var data)) return null;
        if (!data.TryGetProperty("object", out var obj)) return null;
        if (!obj.TryGetProperty("refund", out var refund)) return null;

        var paymentId = refund.TryGetProperty("payment_id", out var pid) ? pid.GetString() : null;
        var refundStatus = refund.TryGetProperty("status", out var statusEl) ? statusEl.GetString() : null;

        if (paymentId is not null)
        {
            var payment = await _db.PaymentRecords.FirstOrDefaultAsync(p => p.ProviderPaymentId == paymentId, ct);
            if (payment is not null && refundStatus == "COMPLETED")
            {
                payment.Status = PaymentStatus.Refunded;
                var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == payment.BookingId, ct);
                if (booking is not null)
                {
                    booking.Status = BookingStatus.Refunded;
                    booking.PaymentStatus = PaymentStatus.Refunded;
                }
            }
        }

        return paymentId;
    }

    public async Task<SquareCustomerImportResult> ImportCustomersAsync(CancellationToken ct = default)
    {
        ConfigureSquareHeaders();

        var result = new SquareCustomerImportResult();
        string? cursor = null;
        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        do
        {
            var url = $"{BaseUrl}/v2/customers?limit=100&sort_field=CREATED_AT&sort_order=ASC";
            if (cursor is not null) url += $"&cursor={cursor}";

            var response = await _http.GetAsync(url, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square customer list failed: {Status} {Body}", response.StatusCode, body);
                result.Errors++;
                result.ErrorMessages.Add($"HTTP {response.StatusCode}: {body}");
                break;
            }

            using var doc = JsonDocument.Parse(body);

            if (!doc.RootElement.TryGetProperty("customers", out var customers))
                break;

            if (customers.ValueKind != JsonValueKind.Array)
            {
                _logger.LogInformation("Square customer list returned no importable customers");
                break;
            }

            foreach (var customer in customers.EnumerateArray())
            {
                result.TotalFetched++;
                try
                {
                    var email = NormalizeEmail(customer.TryGetProperty("email_address", out var emailEl) ? emailEl.GetString() : null);
                    if (string.IsNullOrWhiteSpace(email) || !IsValidEmail(email))
                    {
                        result.Skipped++;
                        continue;
                    }

                    if (!seenEmails.Add(email))
                    {
                        result.Skipped++;
                        continue;
                    }

                    var firstName = Truncate(customer.TryGetProperty("given_name", out var fn) ? fn.GetString() : null, 100);
                    var lastName = Truncate(customer.TryGetProperty("family_name", out var ln) ? ln.GetString() : null, 100);
                    var phone = Truncate(customer.TryGetProperty("phone_number", out var ph) ? ph.GetString() : null, 30);
                    var customerId = customer.TryGetProperty("id", out var cid) ? cid.GetString() : null;

                    var existing = await _db.Subscribers.FirstOrDefaultAsync(s => s.Email == email, ct);
                    if (existing is not null)
                    {
                        // Update if needed
                        existing.FirstName ??= firstName;
                        existing.LastName ??= lastName;
                        existing.Phone ??= phone;
                        existing.ExternalSourceId ??= customerId;
                        result.Updated++;
                    }
                    else
                    {
                        await _db.Subscribers.AddAsync(new Subscriber
                        {
                            Email = email,
                            FirstName = firstName,
                            LastName = lastName,
                            Phone = phone,
                            Source = ImportSource.Square,
                            ExternalSourceId = customerId,
                            IsSubscribed = true,
                            ConsentStatus = ConsentStatus.Unknown
                        }, ct);
                        result.Inserted++;
                    }

                    await _db.SaveChangesAsync(ct);
                }
                catch (Exception ex)
                {
                    _db.ChangeTracker.Clear();
                    result.Errors++;
                    result.ErrorMessages.Add($"Customer import error: {GetInnermostMessage(ex)}");
                }
            }

            cursor = doc.RootElement.TryGetProperty("cursor", out var c) ? c.GetString() : null;
        } while (cursor is not null);

        return result;
    }

    public async Task<SquareServiceCatalogSyncResult> ImportServiceCatalogAsync(Guid brandId, CancellationToken ct = default)
    {
        ConfigureSquareHeaders();

        var brandExists = await _db.Brands.AnyAsync(b => b.Id == brandId && !b.IsDeleted, ct);
        if (!brandExists)
            throw new InvalidOperationException("Brand not found");

        var result = new SquareServiceCatalogSyncResult();
        string? cursor = null;

        do
        {
            var url = $"{BaseUrl}/v2/catalog/list?types=ITEM";
            if (cursor is not null) url += $"&cursor={Uri.EscapeDataString(cursor)}";

            var response = await _http.GetAsync(url, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square catalog list failed: {Status} {Body}", response.StatusCode, body);
                result.ErrorMessages.Add($"HTTP {response.StatusCode}: {body}");
                result.Errors++;
                break;
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("objects", out var objects))
                break;

            foreach (var obj in objects.EnumerateArray())
            {
                try
                {
                    if (!IsAppointmentsServiceItem(obj))
                    {
                        result.Skipped++;
                        continue;
                    }

                    result.TotalFetched++;
                    var itemId = obj.GetProperty("id").GetString();
                    if (string.IsNullOrWhiteSpace(itemId) || !obj.TryGetProperty("item_data", out var itemData))
                    {
                        result.Skipped++;
                        continue;
                    }

                    var itemName = GetString(itemData, "name") ?? "Square Service";
                    var itemDescription = GetString(itemData, "description");
                    var category = GetString(itemData, "category_id");
                    // An archived item is Shanna's way of fully retiring a service in Square —
                    // it should disappear from the site too, not just stop syncing updates.
                    var itemArchived = GetBool(itemData, "is_archived", false);

                    // "Deleting" a service in Square's Appointments UI doesn't delete the
                    // catalog item — it just removes it from her real location's presence
                    // list. Treat that the same as turned off, since it's what she actually did.
                    var presentAtAllLocations = GetBool(obj, "present_at_all_locations", true);
                    var absentLocationIds = obj.TryGetProperty("absent_at_location_ids", out var absentEl) && absentEl.ValueKind == JsonValueKind.Array
                        ? absentEl.EnumerateArray().Select(e => e.GetString()).ToHashSet()
                        : new HashSet<string?>();
                    var presentLocationIds = obj.TryGetProperty("present_at_location_ids", out var presentEl) && presentEl.ValueKind == JsonValueKind.Array
                        ? presentEl.EnumerateArray().Select(e => e.GetString()).ToHashSet()
                        : new HashSet<string?>();
                    var atRealLocation = presentAtAllLocations
                        ? !absentLocationIds.Contains(LocationId)
                        : presentLocationIds.Contains(LocationId);
                    var itemUnavailable = itemArchived || !atRealLocation;

                    if (!itemData.TryGetProperty("variations", out var variations) || variations.GetArrayLength() == 0)
                    {
                        await UpsertServiceFromSquareVariationAsync(
                            brandId, itemId, null, itemName, itemDescription, category, null, itemUnavailable, result, ct);
                        continue;
                    }

                    foreach (var variation in variations.EnumerateArray())
                    {
                        await UpsertServiceFromSquareVariationAsync(
                            brandId, itemId, variation, itemName, itemDescription, category, variations.GetArrayLength() > 1 ? itemName : null, itemUnavailable, result, ct);
                    }
                }
                catch (Exception ex)
                {
                    result.Errors++;
                    result.ErrorMessages.Add($"Catalog item error: {ex.Message}");
                }
            }

            await _db.SaveChangesAsync(ct);
            cursor = doc.RootElement.TryGetProperty("cursor", out var c) ? c.GetString() : null;
        } while (cursor is not null);

        return result;
    }

    public async Task<SquareServicePushResult> PushServiceToSquareAsync(Guid serviceId, CancellationToken ct = default)
    {
        ConfigureSquareHeaders();

        var service = await _db.ServiceOfferings.FirstOrDefaultAsync(s => s.Id == serviceId && !s.IsDeleted, ct);
        if (service is null)
            return new SquareServicePushResult { Success = false, Error = "Service not found" };

        try
        {
            var existing = !string.IsNullOrWhiteSpace(service.ExternalSquareItemId)
                ? await RetrieveCatalogObjectNodeAsync(service.ExternalSquareItemId, ct)
                : null;

            var itemId = service.ExternalSquareItemId ?? $"#service-{service.Id:N}";
            var variationId = service.ExternalSquareVariationId ?? $"#variation-{service.Id:N}";
            var catalogObject = BuildSquareServiceCatalogObject(service, itemId, variationId, existing);

            var body = new JsonObject
            {
                ["idempotency_key"] = Guid.NewGuid().ToString(),
                ["batches"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["objects"] = new JsonArray(catalogObject)
                    }
                }
            };

            var response = await _http.PostAsync(
                $"{BaseUrl}/v2/catalog/batch-upsert",
                new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square service upsert failed: {Status} {Body}", response.StatusCode, responseBody);
                return new SquareServicePushResult { Success = false, Error = responseBody };
            }

            ApplySquareIdMappings(service, responseBody);
            await _db.SaveChangesAsync(ct);

            return new SquareServicePushResult
            {
                Success = true,
                SquareItemId = service.ExternalSquareItemId,
                SquareVariationId = service.ExternalSquareVariationId
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception pushing service {ServiceId} to Square", serviceId);
            return new SquareServicePushResult { Success = false, Error = ex.Message };
        }
    }

    public async Task<SquareServiceCatalogSyncResult> PushServiceCatalogAsync(Guid? brandId = null, CancellationToken ct = default)
    {
        var result = new SquareServiceCatalogSyncResult();
        var query = _db.ServiceOfferings.Where(s => !s.IsDeleted && s.IsActive);
        if (brandId.HasValue) query = query.Where(s => s.BrandId == brandId.Value);

        var services = await query.OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ToListAsync(ct);
        foreach (var service in services)
        {
            var push = await PushServiceToSquareAsync(service.Id, ct);
            if (push.Success)
            {
                result.Pushed++;
            }
            else
            {
                result.Errors++;
                result.ErrorMessages.Add($"{service.Name}: {push.Error}");
            }
        }

        return result;
    }

    public async Task<SquareServiceDeleteResult> DeleteServiceFromSquareAsync(ServiceOffering service, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(service.ExternalSquareItemId))
            return new SquareServiceDeleteResult { Success = true };

        ConfigureSquareHeaders();

        var response = await _http.DeleteAsync($"{BaseUrl}/v2/catalog/object/{service.ExternalSquareItemId}", ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Square service delete failed: {Status} {Body}", response.StatusCode, body);
            return new SquareServiceDeleteResult
            {
                Success = false,
                SquareItemId = service.ExternalSquareItemId,
                Error = body
            };
        }

        var deletedItemId = service.ExternalSquareItemId;
        service.ExternalSquareItemId = null;
        service.ExternalSquareVariationId = null;
        await _db.SaveChangesAsync(ct);

        return new SquareServiceDeleteResult { Success = true, SquareItemId = deletedItemId };
    }

    public Task<bool> ValidateWebhookSignatureAsync(string rawPayload, string squareSignature, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(WebhookSignatureKey))
        {
            _logger.LogWarning("Square webhook signature key not configured — skipping validation");
            return Task.FromResult(true); // In production, you should return false here
        }

        try
        {
            // Square webhook HMAC-SHA256 signature validation
            // notificationUrl + rawPayload is signed with the signature key
            var notificationUrl = _config["Square:WebhookNotificationUrl"] ?? "";
            var toSign = notificationUrl + rawPayload;

            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(WebhookSignatureKey));
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(toSign));
            var computed = Convert.ToBase64String(hash);

            return Task.FromResult(computed == squareSignature);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error validating Square webhook signature");
            return Task.FromResult(false);
        }
    }

    public async Task<List<SquareAvailabilitySlot>> SearchAvailabilityAsync(string serviceVariationId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default)
    {
        ConfigureSquareHeaders();

        var body = new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["filter"] = new JsonObject
                {
                    ["start_at_range"] = new JsonObject
                    {
                        ["start_at"] = FormatSquareTimestamp(fromUtc),
                        ["end_at"] = FormatSquareTimestamp(toUtc)
                    },
                    ["location_id"] = LocationId,
                    ["segment_filters"] = new JsonArray(new JsonObject
                    {
                        ["service_variation_id"] = serviceVariationId
                    })
                }
            }
        };

        var response = await _http.PostAsync(
            $"{BaseUrl}/v2/bookings/availability/search",
            new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var responseBody = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Square availability search failed for variation {VariationId}: {Status} {Body}", serviceVariationId, response.StatusCode, responseBody);
            return new List<SquareAvailabilitySlot>();
        }

        using var doc = JsonDocument.Parse(responseBody);
        var slots = new List<SquareAvailabilitySlot>();
        if (!doc.RootElement.TryGetProperty("availabilities", out var availabilities))
            return slots;

        foreach (var availability in availabilities.EnumerateArray())
        {
            if (!availability.TryGetProperty("start_at", out var startAtEl)) continue;
            if (!DateTime.TryParse(startAtEl.GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var startAt))
                continue;

            if (!availability.TryGetProperty("appointment_segments", out var segments) || segments.GetArrayLength() == 0)
                continue;

            var segment = segments[0];
            slots.Add(new SquareAvailabilitySlot
            {
                StartAt = startAt,
                DurationMinutes = segment.TryGetProperty("duration_minutes", out var dur) ? dur.GetInt32() : 60,
                TeamMemberId = segment.TryGetProperty("team_member_id", out var tm) ? tm.GetString() ?? string.Empty : string.Empty
            });
        }

        return slots.OrderBy(s => s.StartAt).ToList();
    }

    public async Task<SquareBookingResult> CreateInstantBookingAsync(SquareBookingRequest request, CancellationToken ct = default)
    {
        ConfigureSquareHeaders();

        try
        {
            var customerId = await FindOrCreateSquareCustomerAsync(request.CustomerEmail, request.CustomerName, request.CustomerPhone, ct);
            if (customerId is null)
                return new SquareBookingResult { Success = false, Error = "Could not find or create a Square customer record" };

            var variationVersion = await GetCatalogObjectVersionAsync(request.ServiceVariationId, ct);

            var bookingBody = new JsonObject
            {
                ["idempotency_key"] = Guid.NewGuid().ToString(),
                ["booking"] = new JsonObject
                {
                    ["location_id"] = LocationId,
                    ["start_at"] = FormatSquareTimestamp(request.StartAtUtc),
                    ["customer_id"] = customerId,
                    ["customer_note"] = request.CustomerNotes,
                    ["appointment_segments"] = new JsonArray(new JsonObject
                    {
                        ["team_member_id"] = request.TeamMemberId,
                        ["service_variation_id"] = request.ServiceVariationId,
                        ["service_variation_version"] = variationVersion,
                        ["duration_minutes"] = request.DurationMinutes
                    })
                }
            };

            var response = await _http.PostAsync(
                $"{BaseUrl}/v2/bookings",
                new StringContent(bookingBody.ToJsonString(), Encoding.UTF8, "application/json"), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square booking creation failed: {Status} {Body}", response.StatusCode, responseBody);
                return new SquareBookingResult { Success = false, SquareCustomerId = customerId, Error = responseBody };
            }

            using var doc = JsonDocument.Parse(responseBody);
            var bookingId = doc.RootElement.GetProperty("booking").GetProperty("id").GetString();

            return new SquareBookingResult { Success = true, SquareBookingId = bookingId, SquareCustomerId = customerId };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception creating Square booking appointment");
            return new SquareBookingResult { Success = false, Error = ex.Message };
        }
    }

    public async Task<SquareBookingCancelResult> CancelSquareBookingAsync(string squareBookingId, CancellationToken ct = default)
    {
        ConfigureSquareHeaders();

        try
        {
            var getResponse = await _http.GetAsync($"{BaseUrl}/v2/bookings/{squareBookingId}", ct);
            var getBody = await getResponse.Content.ReadAsStringAsync(ct);
            if (!getResponse.IsSuccessStatusCode)
                return new SquareBookingCancelResult { Success = false, Error = getBody };

            using var getDoc = JsonDocument.Parse(getBody);
            var version = getDoc.RootElement.GetProperty("booking").GetProperty("version").GetInt32();

            var cancelBody = new JsonObject
            {
                ["idempotency_key"] = Guid.NewGuid().ToString(),
                ["booking_version"] = version
            };

            var response = await _http.PostAsync(
                $"{BaseUrl}/v2/bookings/{squareBookingId}/cancel",
                new StringContent(cancelBody.ToJsonString(), Encoding.UTF8, "application/json"), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square booking cancellation failed: {Status} {Body}", response.StatusCode, responseBody);
                return new SquareBookingCancelResult { Success = false, Error = responseBody };
            }

            return new SquareBookingCancelResult { Success = true };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception cancelling Square booking {BookingId}", squareBookingId);
            return new SquareBookingCancelResult { Success = false, Error = ex.Message };
        }
    }

    private async Task<string?> FindOrCreateSquareCustomerAsync(string email, string fullName, string? phone, CancellationToken ct)
    {
        var searchBody = new JsonObject
        {
            ["query"] = new JsonObject
            {
                ["filter"] = new JsonObject
                {
                    ["email_address"] = new JsonObject { ["exact"] = email }
                }
            }
        };

        var searchResponse = await _http.PostAsync(
            $"{BaseUrl}/v2/customers/search",
            new StringContent(searchBody.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var searchResponseBody = await searchResponse.Content.ReadAsStringAsync(ct);

        if (searchResponse.IsSuccessStatusCode)
        {
            using var doc = JsonDocument.Parse(searchResponseBody);
            if (doc.RootElement.TryGetProperty("customers", out var customers) && customers.GetArrayLength() > 0)
                return customers[0].GetProperty("id").GetString();
        }

        var (givenName, familyName) = SplitName(fullName);
        var createBody = new JsonObject
        {
            ["idempotency_key"] = Guid.NewGuid().ToString(),
            ["given_name"] = givenName,
            ["family_name"] = familyName,
            ["email_address"] = email,
            ["phone_number"] = phone
        };

        var createResponse = await _http.PostAsync(
            $"{BaseUrl}/v2/customers",
            new StringContent(createBody.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var createResponseBody = await createResponse.Content.ReadAsStringAsync(ct);

        if (!createResponse.IsSuccessStatusCode)
        {
            _logger.LogError("Square customer creation failed: {Status} {Body}", createResponse.StatusCode, createResponseBody);
            return null;
        }

        using var createDoc = JsonDocument.Parse(createResponseBody);
        return createDoc.RootElement.GetProperty("customer").GetProperty("id").GetString();
    }

    private async Task<long> GetCatalogObjectVersionAsync(string objectId, CancellationToken ct)
    {
        var response = await _http.GetAsync($"{BaseUrl}/v2/catalog/object/{objectId}", ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            return 0;

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("object").GetProperty("version").GetInt64();
    }

    private static (string givenName, string familyName) SplitName(string fullName)
    {
        fullName = fullName.Trim();
        var parts = fullName.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => ("Guest", ""),
            1 => (parts[0], ""),
            _ => (parts[0], parts[1])
        };
    }

    private static string FormatSquareTimestamp(DateTime dt) =>
        DateTime.SpecifyKind(dt, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ");

    private void ConfigureSquareHeaders()
    {
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        _http.DefaultRequestHeaders.Remove("Square-Version");
        _http.DefaultRequestHeaders.Add("Square-Version", SquareVersion);
    }

    private static bool IsAppointmentsServiceItem(JsonElement obj)
    {
        return obj.TryGetProperty("item_data", out var itemData)
            && itemData.TryGetProperty("product_type", out var productType)
            && productType.GetString()?.Equals("APPOINTMENTS_SERVICE", StringComparison.OrdinalIgnoreCase) == true;
    }

    private async Task UpsertServiceFromSquareVariationAsync(
        Guid brandId,
        string itemId,
        JsonElement? variation,
        string itemName,
        string? itemDescription,
        string? category,
        string? multiVariationItemName,
        bool itemUnavailable,
        SquareServiceCatalogSyncResult result,
        CancellationToken ct)
    {
        string? variationId = null;
        string? variationName = null;
        decimal? price = null;
        string currency = "USD";
        int? durationMinutes = null;
        var priceType = PriceType.Variable;
        // Square's own "available for online booking" toggle for this service, read straight
        // from the variation so turning a service off in Square turns it off on the site too.
        var availableForBooking = true;

        if (variation.HasValue)
        {
            var v = variation.Value;
            variationId = GetString(v, "id");
            if (v.TryGetProperty("item_variation_data", out var variationData))
            {
                variationName = GetString(variationData, "name");
                var pricingType = GetString(variationData, "pricing_type");
                priceType = pricingType == "FIXED_PRICING" ? PriceType.Fixed : PriceType.Variable;

                if (variationData.TryGetProperty("price_money", out var priceMoney))
                {
                    price = GetLong(priceMoney, "amount") / 100m;
                    currency = GetString(priceMoney, "currency") ?? "USD";
                }

                var durationMs = GetLong(variationData, "service_duration");
                if (durationMs > 0)
                    durationMinutes = (int)Math.Round(durationMs / 60000m);

                availableForBooking = GetBool(variationData, "available_for_booking", true);
            }
        }

        var serviceName = BuildImportedServiceName(itemName, variationName, multiVariationItemName);
        var service = await _db.ServiceOfferings.FirstOrDefaultAsync(s =>
            s.ExternalSquareVariationId == variationId && variationId != null, ct);

        service ??= await _db.ServiceOfferings.FirstOrDefaultAsync(s =>
            s.ExternalSquareItemId == itemId && s.ExternalSquareVariationId == null && variationId == null, ct);

        if (service is null)
        {
            service = new ServiceOffering
            {
                BrandId = brandId,
                Name = serviceName,
                Slug = await UniqueServiceSlugAsync(brandId, GenerateSlug(serviceName), ct),
                SortOrder = await _db.ServiceOfferings.Where(s => s.BrandId == brandId).CountAsync(ct),
                // Everything imported from Square is a one-on-one appointment, scheduled
                // against the practitioner's Square availability — never a recurring group class.
                ExperienceType = ExperienceType.Private
            };
            await _db.ServiceOfferings.AddAsync(service, ct);
            result.Inserted++;
        }
        else
        {
            result.Updated++;
        }

        service.BrandId = brandId;
        service.Name = serviceName;
        service.Description = itemDescription;
        service.ShortDescription ??= itemDescription;
        service.Category = category;
        service.PriceType = priceType;
        service.Price = price;
        service.Currency = currency;
        service.DurationMinutes = durationMinutes;
        service.IsActive = !itemUnavailable && availableForBooking;
        service.IsBookable = !itemUnavailable && availableForBooking;
        service.ExternalSquareItemId = itemId;
        service.ExternalSquareVariationId = variationId;
    }

    private async Task<JsonObject?> RetrieveCatalogObjectNodeAsync(string objectId, CancellationToken ct)
    {
        var response = await _http.GetAsync($"{BaseUrl}/v2/catalog/object/{objectId}", ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            return null;

        var root = JsonNode.Parse(body)?.AsObject();
        return root?["object"]?.AsObject();
    }

    private static JsonObject BuildSquareServiceCatalogObject(ServiceOffering service, string itemId, string variationId, JsonObject? existing)
    {
        var item = existing?.DeepClone().AsObject() ?? new JsonObject
        {
            ["type"] = "ITEM",
            ["id"] = itemId,
            ["present_at_all_locations"] = true,
            ["item_data"] = new JsonObject()
        };

        item["type"] = "ITEM";
        item["id"] = itemId;
        item["present_at_all_locations"] = true;

        var itemData = item["item_data"]?.AsObject();
        if (itemData is null)
        {
            itemData = new JsonObject();
            item["item_data"] = itemData;
        }

        itemData["name"] = service.Name;
        itemData["description"] = service.Description ?? service.ShortDescription;
        itemData["product_type"] = "APPOINTMENTS_SERVICE";

        var variations = itemData["variations"]?.AsArray();
        if (variations is null)
        {
            variations = new JsonArray();
            itemData["variations"] = variations;
        }

        var variation = FindVariation(variations, service.ExternalSquareVariationId) ?? variations.FirstOrDefault()?.AsObject();
        if (variation is null)
        {
            variation = new JsonObject
            {
                ["type"] = "ITEM_VARIATION",
                ["id"] = variationId,
                ["present_at_all_locations"] = true,
                ["item_variation_data"] = new JsonObject()
            };
            variations.Add(variation);
        }
        else if (string.IsNullOrWhiteSpace(service.ExternalSquareVariationId))
        {
            variationId = variation["id"]?.GetValue<string>() ?? variationId;
        }

        variation["type"] = "ITEM_VARIATION";
        variation["id"] = variationId;
        variation["present_at_all_locations"] = true;

        var variationData = variation["item_variation_data"]?.AsObject();
        if (variationData is null)
        {
            variationData = new JsonObject();
            variation["item_variation_data"] = variationData;
        }

        variationData["item_id"] = itemId;
        variationData["name"] = service.Name;
        variationData["available_for_booking"] = service.IsBookable;
        variationData["pricing_type"] = service.PriceType == PriceType.Fixed && service.Price.HasValue
            ? "FIXED_PRICING"
            : "VARIABLE_PRICING";

        if (service.PriceType == PriceType.Fixed && service.Price.HasValue)
        {
            variationData["price_money"] = new JsonObject
            {
                ["amount"] = (long)Math.Round(service.Price.Value * 100m),
                ["currency"] = service.Currency
            };
        }
        else
        {
            variationData.Remove("price_money");
        }

        if (service.DurationMinutes.HasValue)
            variationData["service_duration"] = service.DurationMinutes.Value * 60000L;

        return item;
    }

    private static JsonObject? FindVariation(JsonArray variations, string? variationId)
    {
        if (string.IsNullOrWhiteSpace(variationId)) return null;
        foreach (var node in variations)
        {
            var variation = node?.AsObject();
            if (variation?["id"]?.GetValue<string>() == variationId)
                return variation;
        }

        return null;
    }

    private static void ApplySquareIdMappings(ServiceOffering service, string responseBody)
    {
        using var doc = JsonDocument.Parse(responseBody);
        if (doc.RootElement.TryGetProperty("id_mappings", out var mappings))
        {
            foreach (var mapping in mappings.EnumerateArray())
            {
                var clientId = GetString(mapping, "client_object_id");
                var objectId = GetString(mapping, "object_id");
                if (clientId is null || objectId is null) continue;
                if (clientId.StartsWith("#service-", StringComparison.Ordinal))
                    service.ExternalSquareItemId = objectId;
                if (clientId.StartsWith("#variation-", StringComparison.Ordinal))
                    service.ExternalSquareVariationId = objectId;
            }
        }

        if ((string.IsNullOrWhiteSpace(service.ExternalSquareItemId) || string.IsNullOrWhiteSpace(service.ExternalSquareVariationId))
            && doc.RootElement.TryGetProperty("objects", out var objects))
        {
            foreach (var obj in objects.EnumerateArray())
            {
                if (GetString(obj, "type") == "ITEM")
                {
                    service.ExternalSquareItemId ??= GetString(obj, "id");
                    if (obj.TryGetProperty("item_data", out var itemData)
                        && itemData.TryGetProperty("variations", out var variations)
                        && variations.GetArrayLength() > 0)
                    {
                        service.ExternalSquareVariationId ??= GetString(variations[0], "id");
                    }
                }
            }
        }
    }

    private async Task<string> UniqueServiceSlugAsync(Guid brandId, string baseSlug, CancellationToken ct)
    {
        var slug = baseSlug;
        var counter = 1;
        while (await _db.ServiceOfferings.AnyAsync(s => s.BrandId == brandId && s.Slug == slug, ct))
            slug = $"{baseSlug}-{counter++}";
        return slug;
    }

    private static string BuildImportedServiceName(string itemName, string? variationName, string? multiVariationItemName)
    {
        if (string.IsNullOrWhiteSpace(variationName) || variationName.Equals("Regular", StringComparison.OrdinalIgnoreCase))
            return itemName;
        return multiVariationItemName is null ? variationName : $"{multiVariationItemName} - {variationName}";
    }

    private static string GenerateSlug(string name) =>
        System.Text.RegularExpressions.Regex.Replace(
            name.ToLowerInvariant().Trim().Replace("'", "").Replace("\"", "").Replace(" ", "-"),
            @"[^a-z0-9\-]", "").Trim('-');

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind != JsonValueKind.Null
            ? property.GetString()
            : null;

    private static long GetLong(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.Number
            ? property.GetInt64()
            : 0L;

    private static bool GetBool(JsonElement element, string propertyName, bool defaultValue) =>
        element.TryGetProperty(propertyName, out var property) &&
        (property.ValueKind == JsonValueKind.True || property.ValueKind == JsonValueKind.False)
            ? property.GetBoolean()
            : defaultValue;

    private static string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static bool IsValidEmail(string email)
    {
        try
        {
            var addr = new System.Net.Mail.MailAddress(email);
            return addr.Address.Equals(email, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string GetInnermostMessage(Exception ex)
    {
        while (ex.InnerException is not null) ex = ex.InnerException;
        return ex.Message;
    }
}
