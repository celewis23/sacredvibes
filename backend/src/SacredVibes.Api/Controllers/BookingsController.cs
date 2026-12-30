using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SacredVibes.Application.Common.DTOs;
using SacredVibes.Application.Features.Bookings.DTOs;
using SacredVibes.Application.Features.Bookings.Services;
using SacredVibes.Application.Features.Payments;
using SacredVibes.Application.Features.Push;
using SacredVibes.Domain.Enums;
using SacredVibes.Infrastructure.Data;

namespace SacredVibes.Api.Controllers;

[ApiController]
[Route("api/bookings")]
public class BookingsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ISquareService _square;
    private readonly IBookingNotificationService _notifications;
    private readonly IPushNotificationService _push;
    private readonly IConfiguration _config;
    private readonly ILogger<BookingsController> _logger;

    public BookingsController(
        AppDbContext db,
        ISquareService square,
        IBookingNotificationService notifications,
        IPushNotificationService push,
        IConfiguration config,
        ILogger<BookingsController> logger)
    {
        _db = db;
        _square = square;
        _notifications = notifications;
        _push = push;
        _config = config;
        _logger = logger;
    }

    // ── Public: Create booking & checkout ────────────────────────────────────

    [HttpPost]
    [EnableRateLimiting("bookings")]
    public async Task<ActionResult<ApiResponse<BookingDto>>> CreateBooking(
        [FromBody] CreateBookingRequest request, CancellationToken ct = default)
    {
        // Honeypot: bots fill this field, humans don't
        if (!string.IsNullOrEmpty(request.Website))
            return CreatedAtAction(nameof(GetBooking), new { id = Guid.NewGuid() },
                ApiResponse<BookingDto>.Ok(new BookingDto { Id = Guid.NewGuid(), CreatedAt = DateTime.UtcNow }));

        // Validate service or event exists
        Domain.Entities.ServiceOffering? requestedService = null;
        if (request.ServiceOfferingId.HasValue)
        {
            requestedService = await _db.ServiceOfferings.FindAsync([request.ServiceOfferingId.Value], ct);
            if (requestedService is null || !requestedService.IsActive || !requestedService.IsBookable)
                return BadRequest(ApiResponse<BookingDto>.Fail("Service not available for booking"));
        }

        Domain.Entities.EventOffering? requestedEvent = null;
        if (request.EventOfferingId.HasValue)
        {
            requestedEvent = await _db.EventOfferings.FindAsync([request.EventOfferingId.Value], ct);
            if (requestedEvent is null || !requestedEvent.IsActive || !requestedEvent.IsBookable)
                return BadRequest(ApiResponse<BookingDto>.Fail("Event not available for booking"));

            if (requestedEvent.Capacity.HasValue && requestedEvent.RegisteredCount >= requestedEvent.Capacity.Value)
                return BadRequest(ApiResponse<BookingDto>.Fail("This event is sold out"));
        }
        else if (request.ServiceOfferingId.HasValue && request.RequestedStartAt is null)
        {
            return BadRequest(ApiResponse<BookingDto>.Fail("Please choose a requested date and time for this booking"));
        }

        // Auto-book offerings (typically free/donation classes) skip admin approval entirely —
        // the booking lands straight on the calendar as confirmed, no payment step involved.
        var isAutoBook = requestedService?.IsAutoBook == true || requestedEvent?.IsAutoBook == true;

        // Private, Square-linked services (one-on-one sessions booked against the
        // practitioner's real Square availability) skip the request/approve step entirely:
        // the slot is booked and charged instantly, the way Square's own booking works.
        var isInstantPrivate = !isAutoBook
            && requestedService?.ExperienceType == ExperienceType.Private
            && !string.IsNullOrWhiteSpace(requestedService.ExternalSquareVariationId);

        if (isInstantPrivate && string.IsNullOrWhiteSpace(request.RequestedSquareTeamMemberId))
            return BadRequest(ApiResponse<BookingDto>.Fail("Please choose an available time for this session"));

        // Trust the service's own price for instant, unattended private bookings rather than
        // whatever the client sent — there's no human reviewing this before it's charged.
        var amount = isInstantPrivate && requestedService!.PriceType == PriceType.Fixed && requestedService.Price.HasValue
            ? requestedService.Price.Value
            : request.Amount;

        var booking = new Domain.Entities.Booking
        {
            BrandId = request.BrandId,
            CustomerName = request.CustomerName,
            CustomerEmail = request.CustomerEmail.ToLowerInvariant(),
            CustomerPhone = request.CustomerPhone,
            CustomerNotes = request.CustomerNotes,
            BookingType = request.BookingType,
            ServiceOfferingId = request.ServiceOfferingId,
            EventOfferingId = request.EventOfferingId,
            Amount = amount,
            Currency = request.Currency,
            Notes = request.Notes,
            Status = isAutoBook ? BookingStatus.Paid : BookingStatus.Pending,
            PaymentStatus = isAutoBook ? PaymentStatus.Completed : PaymentStatus.Pending,
            ConfirmedAt = isAutoBook ? DateTime.UtcNow : null,
            ReferralSource = request.ReferralSource,
            RequestedStartAt = requestedEvent?.StartAt ?? request.RequestedStartAt,
            RequestedEndAt = requestedEvent?.EndAt ?? request.RequestedEndAt,
            RequestedTimeZone = requestedEvent?.TimeZone ?? request.RequestedTimeZone
        };

        await _db.Bookings.AddAsync(booking, ct);

        // Update event registration count
        if (requestedEvent is not null) requestedEvent.RegisteredCount++;

        await _db.SaveChangesAsync(ct);

        if (isInstantPrivate)
        {
            var instantResult = await TryBookInstantPrivateAsync(booking, requestedService!, request.RequestedSquareTeamMemberId!, ct);
            if (instantResult is not null)
                return instantResult; // booking failed or payment link couldn't be created — error already returned
        }

        var dto = await GetBookingDtoAsync(booking.Id, ct) ?? MapToDto(booking);
        var notifData = ToNotificationData(booking, dto);
        if (isAutoBook)
            await _notifications.SendBookingConfirmedAsync(notifData, ct);
        else if (isInstantPrivate)
            await _notifications.SendBookingApprovedPendingPaymentAsync(notifData, booking.ExternalCheckoutUrl!, ct);
        else
            await _notifications.SendBookingReceivedAsync(notifData, ct);
        await _notifications.SendAdminNewBookingAsync(notifData, ct);

        try
        {
            await _push.SendToAdminsAsync(
                isAutoBook ? "New signup" : "New booking request",
                isAutoBook
                    ? $"{booking.CustomerName} signed up for {notifData.ServiceName}"
                    : $"{booking.CustomerName} requested {notifData.ServiceName}",
                "/admin/bookings",
                ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send new-booking push notification");
        }

        return CreatedAtAction(nameof(GetBooking), new { id = booking.Id },
            ApiResponse<BookingDto>.Ok(dto!));
    }

    // Books the real Square appointment against the slot the customer picked, then creates
    // the Square payment-link checkout for it. Returns null on success (caller continues);
    // returns an error ActionResult if either step failed, in which case any Square
    // appointment created is rolled back so nothing is left half-done.
    private async Task<ActionResult<ApiResponse<BookingDto>>?> TryBookInstantPrivateAsync(
        Domain.Entities.Booking booking, Domain.Entities.ServiceOffering service, string teamMemberId, CancellationToken ct)
    {
        var squareBooking = await _square.CreateInstantBookingAsync(new SquareBookingRequest
        {
            ServiceVariationId = service.ExternalSquareVariationId!,
            TeamMemberId = teamMemberId,
            StartAtUtc = booking.RequestedStartAt!.Value,
            DurationMinutes = service.DurationMinutes ?? 60,
            CustomerEmail = booking.CustomerEmail,
            CustomerName = booking.CustomerName,
            CustomerPhone = booking.CustomerPhone,
            CustomerNotes = booking.CustomerNotes
        }, ct);

        if (!squareBooking.Success)
        {
            booking.Status = BookingStatus.Denied;
            booking.CancellationReason = "That time was just booked by someone else.";
            await _db.SaveChangesAsync(ct);
            return Conflict(ApiResponse<BookingDto>.Fail("That time was just booked by someone else. Please choose another available time."));
        }

        booking.ExternalSquareAppointmentId = squareBooking.SquareBookingId;
        booking.ExternalSquareCustomerId = squareBooking.SquareCustomerId;

        var returnUrl = _config["Booking:CheckoutReturnUrl"] ?? "https://sacredvibesyoga.com/booking/confirmation";
        var cancelUrl = _config["Booking:CheckoutCancelUrl"] ?? "https://sacredvibesyoga.com/booking/cancelled";
        var bookingDto = MapToDto(booking);

        try
        {
            var checkout = await _square.CreateCheckoutAsync(
                new CreateCheckoutRequest { BookingId = booking.Id, ReturnUrl = returnUrl, CancelUrl = cancelUrl },
                bookingDto, ct);

            booking.ExternalPaymentProvider = "Square";
            booking.ExternalBookingId = checkout.ExternalCheckoutId;
            booking.ExternalCheckoutUrl = checkout.CheckoutUrl;
            booking.Status = BookingStatus.Confirmed;
            booking.ConfirmedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Checkout creation failed after Square appointment was booked for booking {BookingId}; rolling back the appointment", booking.Id);
            await _square.CancelSquareBookingAsync(squareBooking.SquareBookingId!, ct);
            booking.Status = BookingStatus.Denied;
            booking.CancellationReason = "Payment setup failed.";
            await _db.SaveChangesAsync(ct);
            return StatusCode(502, ApiResponse<BookingDto>.Fail("Could not set up payment for this booking. Please try again."));
        }
    }

    [AllowAnonymous]
    [HttpGet("services/{id:guid}/availability")]
    public async Task<ActionResult<ApiResponse<List<AvailabilitySlotDto>>>> GetServiceAvailability(
        Guid id, [FromQuery] int days = 14, CancellationToken ct = default)
    {
        var service = await _db.ServiceOfferings.FindAsync([id], ct);
        if (service is null || !service.IsActive || !service.IsBookable)
            return NotFound();

        if (string.IsNullOrWhiteSpace(service.ExternalSquareVariationId))
            return Ok(ApiResponse<List<AvailabilitySlotDto>>.Ok(new List<AvailabilitySlotDto>()));

        var from = DateTime.UtcNow;
        var to = from.AddDays(Math.Clamp(days, 1, 30));

        var slots = await _square.SearchAvailabilityAsync(service.ExternalSquareVariationId, from, to, ct);
        return Ok(ApiResponse<List<AvailabilitySlotDto>>.Ok(slots.Select(s => new AvailabilitySlotDto
        {
            StartAt = s.StartAt,
            DurationMinutes = s.DurationMinutes,
            TeamMemberId = s.TeamMemberId
        }).ToList()));
    }

    [HttpPost("{id:guid}/checkout")]
    public async Task<ActionResult<ApiResponse<CheckoutResponse>>> CreateCheckout(
        Guid id, [FromBody] CreateCheckoutRequest request, CancellationToken ct = default)
    {
        var booking = await GetBookingDtoAsync(id, ct);
        if (booking is null) return NotFound();
        if (booking.PaymentStatus == PaymentStatus.Completed)
            return BadRequest(ApiResponse<CheckoutResponse>.Fail("Booking is already paid"));

        request = request with { BookingId = id };

        try
        {
            var checkout = await _square.CreateCheckoutAsync(request, booking, ct);

            // Store the checkout URL on the booking
            var entity = await _db.Bookings.FindAsync([id], ct);
            if (entity is not null)
            {
                entity.ExternalPaymentProvider = "Square";
                entity.ExternalBookingId = checkout.ExternalCheckoutId;
                entity.ExternalCheckoutUrl = checkout.CheckoutUrl;
                await _db.SaveChangesAsync(ct);
            }

            return Ok(ApiResponse<CheckoutResponse>.Ok(checkout));
        }
        catch (Exception ex)
        {
            return StatusCode(502, ApiResponse<CheckoutResponse>.Fail($"Payment provider error: {ex.Message}"));
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<BookingDto>>> GetBooking(Guid id, CancellationToken ct = default)
    {
        var dto = await GetBookingDtoAsync(id, ct);
        return dto is null ? NotFound() : Ok(ApiResponse<BookingDto>.Ok(dto));
    }

    // ── Admin Endpoints ───────────────────────────────────────────────────────

    [Authorize]
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<BookingDto>>>> GetBookings(
        [FromQuery] Guid? brandId,
        [FromQuery] BookingStatus? status,
        [FromQuery] PaymentStatus? paymentStatus,
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = _db.Bookings
            .Include(b => b.Brand)
            .Include(b => b.ServiceOffering)
            .Include(b => b.EventOffering)
            .Include(b => b.PaymentRecords)
            .AsQueryable();

        if (brandId.HasValue) query = query.Where(b => b.BrandId == brandId);
        if (status.HasValue) query = query.Where(b => b.Status == status);
        if (paymentStatus.HasValue) query = query.Where(b => b.PaymentStatus == paymentStatus);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(b => b.CustomerName.Contains(search) || b.CustomerEmail.Contains(search));

        var total = await query.CountAsync(ct);
        var bookings = await query
            .OrderByDescending(b => b.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var dtos = bookings.Select(MapToDto).ToList();
        return Ok(ApiResponse<PagedResult<BookingDto>>.Ok(PagedResult<BookingDto>.Create(dtos, total, page, pageSize)));
    }

    // Bookings scheduled within a date range, for the admin calendar view. Covers both
    // service bookings (RequestedStartAt) and event bookings (EventOffering.StartAt).
    [Authorize]
    [HttpGet("calendar")]
    public async Task<ActionResult<ApiResponse<List<BookingDto>>>> GetCalendarBookings(
        [FromQuery] DateTime start, [FromQuery] DateTime end, CancellationToken ct = default)
    {
        var bookings = await _db.Bookings
            .Include(b => b.Brand)
            .Include(b => b.ServiceOffering)
            .Include(b => b.EventOffering)
            .Where(b => b.Status != BookingStatus.Denied && b.Status != BookingStatus.Cancelled)
            .Where(b =>
                (b.RequestedStartAt != null && b.RequestedStartAt >= start && b.RequestedStartAt <= end) ||
                (b.EventOfferingId != null && b.EventOffering!.StartAt >= start && b.EventOffering!.StartAt <= end))
            .ToListAsync(ct);

        return Ok(ApiResponse<List<BookingDto>>.Ok(bookings.Select(MapToDto).ToList()));
    }

    [Authorize]
    [HttpPatch("{id:guid}/status")]
    public async Task<ActionResult<ApiResponse<BookingDto>>> UpdateStatus(
        Guid id, [FromBody] UpdateBookingStatusRequest request, CancellationToken ct = default)
    {
        var booking = await _db.Bookings
            .Include(b => b.Brand)
            .Include(b => b.ServiceOffering)
            .Include(b => b.EventOffering)
            .FirstOrDefaultAsync(b => b.Id == id, ct);
        if (booking is null) return NotFound();

        var previousStatus = booking.Status;
        booking.Status = request.Status;
        if (request.AdminNotes is not null) booking.AdminNotes = request.AdminNotes;
        if (request.Status == BookingStatus.Confirmed) booking.ConfirmedAt ??= DateTime.UtcNow;
        if (request.Status == BookingStatus.Cancelled)
        {
            booking.CancelledAt = DateTime.UtcNow;
            booking.CancellationReason = request.Reason;
        }

        await _db.SaveChangesAsync(ct);

        if (previousStatus != request.Status)
        {
            var dto = await GetBookingDtoAsync(id, ct) ?? MapToDto(booking);
            var notifData = ToNotificationData(booking, dto);
            if (request.Status == BookingStatus.Confirmed)
                await _notifications.SendBookingConfirmedAsync(notifData, ct);
            else if (request.Status == BookingStatus.Cancelled)
                await _notifications.SendBookingCancelledAsync(notifData, ct);
        }

        return Ok(ApiResponse<BookingDto>.Ok(await GetBookingDtoAsync(id, ct) ?? MapToDto(booking)));
    }

    [Authorize]
    [HttpPost("{id:guid}/approve")]
    public async Task<ActionResult<ApiResponse<BookingDto>>> ApproveBooking(
        Guid id, [FromBody] ApproveBookingRequest request, CancellationToken ct = default)
    {
        var booking = await _db.Bookings
            .Include(b => b.Brand)
            .Include(b => b.ServiceOffering)
            .Include(b => b.EventOffering)
            .FirstOrDefaultAsync(b => b.Id == id, ct);
        if (booking is null) return NotFound();
        if (booking.Status != BookingStatus.Pending)
            return BadRequest(ApiResponse<BookingDto>.Fail("Only pending bookings can be approved."));

        if (request.ConfirmRequestedStartAt.HasValue)
            booking.RequestedStartAt = request.ConfirmRequestedStartAt;

        // Approving with a requested date/time is what reserves the slot on the admin
        // calendar — the calendar view reads bookings directly, no separate event to create.
        var dtoForCheckout = MapToDto(booking);

        // A $0 booking (e.g. a normally-paid service manually zeroed out, or auto-book
        // disabled after the fact) has nothing to check out — confirm it directly rather
        // than sending Square a $0 checkout request.
        if (booking.Amount <= 0)
        {
            booking.Status = BookingStatus.Paid;
            booking.PaymentStatus = PaymentStatus.Completed;
            booking.ConfirmedAt ??= DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            var freeDto = await GetBookingDtoAsync(id, ct) ?? MapToDto(booking);
            await _notifications.SendBookingConfirmedAsync(ToNotificationData(booking, freeDto), ct);
            return Ok(ApiResponse<BookingDto>.Ok(freeDto));
        }

        var returnUrl = _config["Booking:CheckoutReturnUrl"] ?? "https://sacredvibesyoga.com/booking/confirmation";
        var cancelUrl = _config["Booking:CheckoutCancelUrl"] ?? "https://sacredvibesyoga.com/booking/cancelled";

        try
        {
            var checkout = await _square.CreateCheckoutAsync(
                new CreateCheckoutRequest { BookingId = id, ReturnUrl = returnUrl, CancelUrl = cancelUrl },
                dtoForCheckout, ct);

            booking.ExternalPaymentProvider = "Square";
            booking.ExternalBookingId = checkout.ExternalCheckoutId;
            booking.ExternalCheckoutUrl = checkout.CheckoutUrl;
        }
        catch (Exception ex)
        {
            return StatusCode(502, ApiResponse<BookingDto>.Fail($"Payment provider error: {ex.Message}"));
        }

        booking.Status = BookingStatus.Confirmed;
        booking.ConfirmedAt ??= DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        var dto = await GetBookingDtoAsync(id, ct) ?? MapToDto(booking);
        await _notifications.SendBookingApprovedPendingPaymentAsync(ToNotificationData(booking, dto), booking.ExternalCheckoutUrl!, ct);

        return Ok(ApiResponse<BookingDto>.Ok(dto));
    }

    [Authorize]
    [HttpPost("{id:guid}/deny")]
    public async Task<ActionResult<ApiResponse<BookingDto>>> DenyBooking(
        Guid id, [FromBody] DenyBookingRequest request, CancellationToken ct = default)
    {
        var booking = await _db.Bookings
            .Include(b => b.Brand)
            .Include(b => b.ServiceOffering)
            .Include(b => b.EventOffering)
            .FirstOrDefaultAsync(b => b.Id == id, ct);
        if (booking is null) return NotFound();
        if (booking.Status != BookingStatus.Pending)
            return BadRequest(ApiResponse<BookingDto>.Fail("Only pending bookings can be denied."));

        if (booking.EventOfferingId.HasValue)
            await DecrementEventCountAsync(booking.EventOfferingId.Value, ct);

        booking.Status = BookingStatus.Denied;
        booking.CancelledAt = DateTime.UtcNow;
        booking.CancellationReason = request.Reason;
        await _db.SaveChangesAsync(ct);

        var dto = await GetBookingDtoAsync(id, ct) ?? MapToDto(booking);
        await _notifications.SendBookingDeniedAsync(ToNotificationData(booking, dto), ct);

        return Ok(ApiResponse<BookingDto>.Ok(dto));
    }

    [Authorize]
    [HttpPost("{id:guid}/reschedule")]
    public async Task<ActionResult<ApiResponse<BookingDto>>> RescheduleBooking(
        Guid id, [FromBody] RescheduleBookingRequest request, CancellationToken ct = default)
    {
        var booking = await _db.Bookings
            .Include(b => b.Brand)
            .Include(b => b.ServiceOffering)
            .Include(b => b.EventOffering)
            .FirstOrDefaultAsync(b => b.Id == id, ct);
        if (booking is null) return NotFound();
        if (booking.Status != BookingStatus.Pending)
            return BadRequest(ApiResponse<BookingDto>.Fail("Only pending bookings can be rescheduled."));

        var previousStartAt = booking.RequestedStartAt;
        booking.RequestedStartAt = request.NewStartAt;
        booking.RequestedEndAt = request.NewEndAt;
        if (!string.IsNullOrWhiteSpace(request.TimeZone)) booking.RequestedTimeZone = request.TimeZone;
        await _db.SaveChangesAsync(ct);

        var dto = await GetBookingDtoAsync(id, ct) ?? MapToDto(booking);
        await _notifications.SendBookingRescheduledAsync(ToNotificationData(booking, dto), previousStartAt, ct);

        return Ok(ApiResponse<BookingDto>.Ok(dto));
    }

    [Authorize]
    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<ApiResponse<BookingDto>>> UpdateBooking(
        Guid id, [FromBody] UpdateBookingRequest request, CancellationToken ct = default)
    {
        // Load without navigation includes to avoid EF Core relationship fixup conflicts
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (booking is null) return NotFound();

        // Capture old display name for change notification (query separately, no tracking)
        var oldServiceName = await _db.ServiceOfferings
            .Where(s => s.Id == booking.ServiceOfferingId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(ct)
            ?? await _db.EventOfferings
                .Where(e => e.Id == booking.EventOfferingId)
                .Select(e => e.Name)
                .FirstOrDefaultAsync(ct)
            ?? booking.BookingType.ToString();

        if (request.ServiceOfferingId.HasValue)
        {
            var service = await _db.ServiceOfferings
                .Include(s => s.Brand)
                .FirstOrDefaultAsync(s => s.Id == request.ServiceOfferingId.Value, ct);

            if (service is null || !service.IsActive)
                return BadRequest(ApiResponse<BookingDto>.Fail("Service not available."));

            // Decrement old event count if switching away from an event
            if (booking.EventOfferingId.HasValue)
                await DecrementEventCountAsync(booking.EventOfferingId.Value, ct);

            booking.ServiceOfferingId = service.Id;
            booking.EventOfferingId = null;
            booking.BrandId = service.BrandId;
            booking.BookingType = BookingTypeFromBrandSlug(service.Brand?.Slug, isEvent: false);
            if (!request.Amount.HasValue) booking.Amount = service.Price ?? 0;
        }
        else if (request.EventOfferingId.HasValue)
        {
            var ev = await _db.EventOfferings
                .Include(e => e.Brand)
                .FirstOrDefaultAsync(e => e.Id == request.EventOfferingId.Value, ct);

            if (ev is null || !ev.IsActive)
                return BadRequest(ApiResponse<BookingDto>.Fail("Event not available."));
            if (ev.Capacity.HasValue && ev.RegisteredCount >= ev.Capacity.Value)
                return BadRequest(ApiResponse<BookingDto>.Fail("This event is sold out."));

            // Decrement old event if switching from a different event
            if (booking.EventOfferingId.HasValue && booking.EventOfferingId != request.EventOfferingId)
                await DecrementEventCountAsync(booking.EventOfferingId.Value, ct);

            // Increment new event count only if it's actually changing
            if (!booking.EventOfferingId.HasValue || booking.EventOfferingId != request.EventOfferingId)
                ev.RegisteredCount++;

            booking.EventOfferingId = ev.Id;
            booking.ServiceOfferingId = null;
            booking.BrandId = ev.BrandId;
            booking.BookingType = BookingTypeFromBrandSlug(ev.Brand?.Slug, isEvent: true);
            if (!request.Amount.HasValue) booking.Amount = ev.Price ?? 0;
        }

        if (request.Amount.HasValue) booking.Amount = request.Amount.Value;
        if (request.Notes is not null) booking.Notes = request.Notes;

        await _db.SaveChangesAsync(ct);

        var updatedDto = await GetBookingDtoAsync(id, ct) ?? MapToDto(booking);
        var newServiceName = updatedDto.ServiceOfferingName ?? updatedDto.EventOfferingName ?? booking.BookingType.ToString();

        if (oldServiceName != newServiceName)
        {
            var notifData = ToNotificationData(booking, updatedDto);
            await _notifications.SendBookingUpdatedAsync(notifData, oldServiceName, ct);
        }

        return Ok(ApiResponse<BookingDto>.Ok(updatedDto));
    }

    private Task DecrementEventCountAsync(Guid eventId, CancellationToken ct) =>
        _db.EventOfferings
            .Where(e => e.Id == eventId && e.RegisteredCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.RegisteredCount, e => e.RegisteredCount - 1), ct);

    private static BookingType BookingTypeFromBrandSlug(string? slug, bool isEvent) => slug switch
    {
        "sacred-hands"   => BookingType.MassageService,
        "sacred-sound"   => isEvent ? BookingType.SoundHealingEvent : BookingType.SoundHealingClass,
        _                => isEvent ? BookingType.YogaEvent : BookingType.YogaClass,
    };

    [Authorize]
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteBooking(Guid id, CancellationToken ct = default)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (booking is null) return NotFound();

        if (booking.EventOfferingId.HasValue)
            await DecrementEventCountAsync(booking.EventOfferingId.Value, ct);

        booking.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
        return Ok(ApiResponse<bool>.Ok(true));
    }

    // ── Square Webhook ────────────────────────────────────────────────────────

    [HttpPost("webhooks/square")]
    [AllowAnonymous]
    public async Task<ActionResult> SquareWebhook(CancellationToken ct = default)
    {
        var signature = Request.Headers["x-square-hmacsha256-signature"].FirstOrDefault() ?? string.Empty;

        using var reader = new System.IO.StreamReader(Request.Body);
        var rawPayload = await reader.ReadToEndAsync(ct);

        var result = await _square.ProcessWebhookAsync(rawPayload, signature, ct);
        return result.Success ? Ok() : BadRequest(new { error = result.Message });
    }

    // ── Services & Events (Public) ────────────────────────────────────────────

    [AllowAnonymous]
    [HttpGet("services")]
    public async Task<ActionResult<ApiResponse<List<ServiceOfferingDto>>>> GetServices(
        [FromQuery] Guid? brandId, [FromQuery] string? category, CancellationToken ct = default)
    {
        var query = _db.ServiceOfferings
            .Where(s => s.IsActive)
            .AsQueryable();

        if (brandId.HasValue) query = query.Where(s => s.BrandId == brandId);
        if (!string.IsNullOrWhiteSpace(category)) query = query.Where(s => s.Category == category);

        var services = await query.OrderBy(s => s.SortOrder).ToListAsync(ct);
        var imageUrls = await GetAssetUrlsAsync(services.Select(s => s.FeaturedImageAssetId), ct);
        return Ok(ApiResponse<List<ServiceOfferingDto>>.Ok(services.Select(s => MapServiceToDto(s, imageUrls)).ToList()));
    }

    [AllowAnonymous]
    [HttpGet("events")]
    public async Task<ActionResult<ApiResponse<List<EventOfferingDto>>>> GetEvents(
        [FromQuery] Guid? brandId,
        [FromQuery] bool? soundOnTheRiver,
        [FromQuery] bool upcomingOnly = true,
        CancellationToken ct = default)
    {
        var query = _db.EventOfferings
            .Where(e => e.IsActive)
            .AsQueryable();

        if (brandId.HasValue) query = query.Where(e => e.BrandId == brandId);
        if (soundOnTheRiver.HasValue) query = query.Where(e => e.IsSoundOnTheRiver == soundOnTheRiver);
        if (upcomingOnly) query = query.Where(e => e.StartAt >= DateTime.UtcNow);

        var events = await query.OrderBy(e => e.StartAt).ToListAsync(ct);
        return Ok(ApiResponse<List<EventOfferingDto>>.Ok(events.Select(MapEventToDto).ToList()));
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private async Task<BookingDto?> GetBookingDtoAsync(Guid id, CancellationToken ct)
    {
        var booking = await _db.Bookings
            .Include(b => b.Brand)
            .Include(b => b.ServiceOffering)
            .Include(b => b.EventOffering)
            .Include(b => b.PaymentRecords)
            .FirstOrDefaultAsync(b => b.Id == id, ct);

        return booking is null ? null : MapToDto(booking);
    }

    private static BookingDto MapToDto(Domain.Entities.Booking b) => new()
    {
        Id = b.Id,
        BrandId = b.BrandId,
        BrandName = b.Brand?.Name ?? "",
        CustomerName = b.CustomerName,
        CustomerEmail = b.CustomerEmail,
        CustomerPhone = b.CustomerPhone,
        CustomerNotes = b.CustomerNotes,
        BookingType = b.BookingType,
        ServiceOfferingId = b.ServiceOfferingId,
        ServiceOfferingName = b.ServiceOffering?.Name,
        EventOfferingId = b.EventOfferingId,
        EventOfferingName = b.EventOffering?.Name,
        Status = b.Status,
        PaymentStatus = b.PaymentStatus,
        Amount = b.Amount,
        Currency = b.Currency,
        Notes = b.Notes,
        AdminNotes = b.AdminNotes,
        ExternalPaymentProvider = b.ExternalPaymentProvider,
        ExternalPaymentId = b.ExternalPaymentId,
        ExternalCheckoutUrl = b.ExternalCheckoutUrl,
        RequestedStartAt = b.RequestedStartAt ?? b.EventOffering?.StartAt,
        RequestedEndAt = b.RequestedEndAt ?? b.EventOffering?.EndAt,
        RequestedTimeZone = b.RequestedTimeZone ?? b.EventOffering?.TimeZone,
        ConfirmedAt = b.ConfirmedAt,
        CancelledAt = b.CancelledAt,
        CancellationReason = b.CancellationReason,
        CreatedAt = b.CreatedAt,
        PaymentRecords = b.PaymentRecords.Select(p => new PaymentRecordDto
        {
            Id = p.Id,
            Provider = p.Provider,
            ProviderPaymentId = p.ProviderPaymentId,
            Amount = p.Amount,
            Currency = p.Currency,
            Status = p.Status,
            ProcessedAt = p.ProcessedAt,
            CreatedAt = p.CreatedAt
        }).ToList()
    };

    private async Task<Dictionary<Guid, string?>> GetAssetUrlsAsync(IEnumerable<Guid?> assetIds, CancellationToken ct)
    {
        var ids = assetIds.Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, string?>();

        return await _db.Assets
            .Where(a => ids.Contains(a.Id) && !a.IsDeleted)
            .ToDictionaryAsync(a => a.Id, a => a.PublicUrl, ct);
    }

    private static ServiceOfferingDto MapServiceToDto(Domain.Entities.ServiceOffering s, IReadOnlyDictionary<Guid, string?>? imageUrls = null) => new()
    {
        Id = s.Id, BrandId = s.BrandId, Name = s.Name, Slug = s.Slug,
        ShortDescription = s.ShortDescription, Description = s.Description, Category = s.Category,
        PriceType = s.PriceType, Price = s.Price, PriceMin = s.PriceMin, PriceMax = s.PriceMax,
        Currency = s.Currency, DurationMinutes = s.DurationMinutes, Location = s.Location,
        IsVirtual = s.IsVirtual, IsBookable = s.IsBookable, IsActive = s.IsActive, SortOrder = s.SortOrder,
        ExperienceType = s.ExperienceType,
        FeaturedImageAssetId = s.FeaturedImageAssetId,
        FeaturedImageUrl = s.FeaturedImageAssetId.HasValue && imageUrls?.TryGetValue(s.FeaturedImageAssetId.Value, out var url) == true ? url : null
    };

    private static BookingNotificationData ToNotificationData(Domain.Entities.Booking b, BookingDto dto) => new(
        CustomerName: b.CustomerName,
        CustomerEmail: b.CustomerEmail,
        ServiceName: dto.ServiceOfferingName ?? dto.EventOfferingName ?? b.BookingType.ToString(),
        BookingType: b.BookingType.ToString(),
        Amount: b.Amount,
        Currency: b.Currency,
        BrandName: b.Brand?.Name ?? dto.BrandName,
        BookingId: b.Id,
        AdminNotes: b.AdminNotes,
        CancellationReason: b.CancellationReason,
        RequestedStartAt: dto.RequestedStartAt,
        RequestedTimeZone: dto.RequestedTimeZone
    );

    private static EventOfferingDto MapEventToDto(Domain.Entities.EventOffering e) => new()
    {
        Id = e.Id, BrandId = e.BrandId, Name = e.Name, Slug = e.Slug,
        ShortDescription = e.ShortDescription, Description = e.Description, Category = e.Category,
        StartAt = e.StartAt, EndAt = e.EndAt, TimeZone = e.TimeZone,
        Venue = e.Venue, Address = e.Address, City = e.City, State = e.State,
        IsVirtual = e.IsVirtual, VirtualUrl = e.VirtualUrl,
        Capacity = e.Capacity, RegisteredCount = e.RegisteredCount,
        PriceType = e.PriceType, Price = e.Price, Currency = e.Currency,
        IsBookable = e.IsBookable, IsActive = e.IsActive, IsFeatured = e.IsFeatured,
        IsSoldOut = e.IsSoldOut || (e.Capacity.HasValue && e.RegisteredCount >= e.Capacity.Value),
        IsSoundOnTheRiver = e.IsSoundOnTheRiver, InstructorName = e.InstructorName,
        ExternalUrl = e.ExternalUrl, ExternalEventbriteId = e.ExternalEventbriteId
    };
}

public record UpdateBookingStatusRequest(BookingStatus Status, string? AdminNotes = null, string? Reason = null);
