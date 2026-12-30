using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SacredVibes.Application.Common.DTOs;
using SacredVibes.Application.Features.CheckIn.DTOs;
using SacredVibes.Application.Features.Payments;
using SacredVibes.Domain.Entities;
using SacredVibes.Domain.Enums;
using SacredVibes.Infrastructure.Data;

namespace SacredVibes.Api.Controllers;

[ApiController]
[Route("api/admin/check-in")]
[Authorize]
public class CheckInController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ISquareCheckInPaymentService _squarePayments;
    private readonly ILogger<CheckInController> _logger;

    private static readonly TimeZoneInfo EasternTimeZone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    public CheckInController(AppDbContext db, ISquareCheckInPaymentService squarePayments, ILogger<CheckInController> logger)
    {
        _db = db;
        _squarePayments = squarePayments;
        _logger = logger;
    }

    private string CurrentUserLabel =>
        User?.Identity?.Name ?? User?.FindFirst("email")?.Value ?? "admin";

    private static (DateTime startUtc, DateTime endUtc) EasternDayRangeUtc(DateOnly day)
    {
        var startLocal = day.ToDateTime(TimeOnly.MinValue);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified), EasternTimeZone);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(startLocal.AddDays(1), DateTimeKind.Unspecified), EasternTimeZone);
        return (startUtc, endUtc);
    }

    // ── Visits list ────────────────────────────────────────────────────────

    [HttpGet("visits")]
    public async Task<ActionResult<ApiResponse<List<VisitListItemDto>>>> GetVisits([FromQuery] string? date, CancellationToken ct = default)
    {
        var day = string.IsNullOrWhiteSpace(date)
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, EasternTimeZone))
            : DateOnly.Parse(date);
        var (startUtc, endUtc) = EasternDayRangeUtc(day);

        var bookings = await _db.Bookings
            .Include(b => b.ServiceOffering)
            .Where(b => b.ServiceOffering != null
                && b.ServiceOffering.ExperienceType == ExperienceType.Private
                && b.RequestedStartAt != null
                && b.RequestedStartAt >= startUtc && b.RequestedStartAt < endUtc
                && b.Status != BookingStatus.Cancelled && b.Status != BookingStatus.Denied)
            .OrderBy(b => b.RequestedStartAt)
            .ToListAsync(ct);

        await EnsureVisitsExistAsync(bookings.Select(b => b.Id).ToList(), ct);

        var visits = await _db.Visits
            .Include(v => v.Checkout)
            .Where(v => bookings.Select(b => b.Id).Contains(v.BookingId))
            .ToListAsync(ct);
        var visitsByBooking = visits.ToDictionary(v => v.BookingId);

        var items = bookings.Select(b =>
        {
            var visit = visitsByBooking[b.Id];
            return new VisitListItemDto
            {
                BookingId = b.Id,
                VisitId = visit.Id,
                RequestedStartAt = b.RequestedStartAt,
                CustomerName = b.CustomerName,
                ServiceName = b.ServiceOffering!.Name,
                AmountDue = b.Amount,
                DisplayStatus = ComputeDisplayStatus(b, visit)
            };
        }).ToList();

        return Ok(ApiResponse<List<VisitListItemDto>>.Ok(items));
    }

    [HttpGet("visits/{visitId:guid}")]
    public async Task<ActionResult<ApiResponse<VisitDetailDto>>> GetVisit(Guid visitId, CancellationToken ct = default)
    {
        var visit = await _db.Visits
            .Include(v => v.Booking).ThenInclude(b => b.ServiceOffering)
            .Include(v => v.Checkout).ThenInclude(c => c!.Lines)
            .Include(v => v.Checkout).ThenInclude(c => c!.PaymentAttempts).ThenInclude(p => p.Refunds)
            .FirstOrDefaultAsync(v => v.Id == visitId, ct);
        if (visit is null) return NotFound();

        var pendingTap = visit.Checkout?.PaymentAttempts
            .Where(a => a.Method == PaymentMethod.TapOnPhone && a.Status is PaymentAttemptStatus.Created or PaymentAttemptStatus.Pending)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefault();
        if (pendingTap is not null)
            await ReconcileTapOnPhoneAsync(pendingTap, visit.Checkout!, ct);

        return Ok(ApiResponse<VisitDetailDto>.Ok(MapVisitDetail(visit)));
    }

    // Tap-on-phone has no verifiable callback (Square's own docs don't sign it), so the
    // browser coming back from the deep link proves nothing by itself. This is the one
    // source of truth: list what actually posted at her location and match by amount,
    // the same way a Cash/Other payment's amount is only ever what staff entered — except
    // here Square itself is the one recording the amount, not us.
    private async Task ReconcileTapOnPhoneAsync(PaymentAttempt attempt, Checkout checkout, CancellationToken ct)
    {
        // Give Square's POS app a moment to actually post the payment before polling.
        if (attempt.CreatedAt > DateTime.UtcNow.AddSeconds(-4)) return;

        // Past 5 minutes, stop guessing — leave it for staff to resolve from the Payments
        // page (rule #4: never assume failed just because we stopped hearing about it).
        if (attempt.CreatedAt < DateTime.UtcNow.AddMinutes(-5))
        {
            if (attempt.Status != PaymentAttemptStatus.Unknown)
            {
                attempt.Status = PaymentAttemptStatus.Unknown;
                await _db.SaveChangesAsync(ct);
            }
            return;
        }

        List<SquareCreatePaymentResult> recent;
        try
        {
            recent = await _squarePayments.ListPaymentsSinceAsync(attempt.CreatedAt.AddMinutes(-1), ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception reconciling tap-on-phone attempt {AttemptId}", attempt.Id);
            return;
        }
        if (recent.Count == 0) return;

        var alreadyClaimed = await _db.PaymentAttempts
            .Where(a => a.SquarePaymentId != null)
            .Select(a => a.SquarePaymentId!)
            .ToListAsync(ct);

        var expectedTotal = attempt.AmountCents + attempt.TipCents;
        var match = recent.FirstOrDefault(p =>
            p.Success &&
            !string.IsNullOrWhiteSpace(p.SquarePaymentId) &&
            !alreadyClaimed.Contains(p.SquarePaymentId!) &&
            p.AmountCents + p.TipCents == expectedTotal);
        if (match is null) return;

        await ApplySuccessfulPaymentAsync(attempt, checkout, match, ct);
    }

    private async Task EnsureVisitsExistAsync(List<Guid> bookingIds, CancellationToken ct)
    {
        var existing = await _db.Visits.Where(v => bookingIds.Contains(v.BookingId)).Select(v => v.BookingId).ToListAsync(ct);
        var missing = bookingIds.Except(existing).ToList();
        if (missing.Count == 0) return;

        foreach (var bookingId in missing)
            await _db.Visits.AddAsync(new Visit { BookingId = bookingId }, ct);
        await _db.SaveChangesAsync(ct);
    }

    private static VisitDisplayStatus ComputeDisplayStatus(Booking booking, Visit visit)
    {
        if (visit.Status == VisitStatus.NoShow) return VisitDisplayStatus.NoShow;
        if (visit.Checkout?.PaymentStatus == CheckoutPaymentStatus.Paid) return VisitDisplayStatus.Paid;
        if (visit.Status == VisitStatus.CheckedIn || visit.Status == VisitStatus.Completed) return VisitDisplayStatus.InSession;
        if (booking.Status == BookingStatus.Confirmed || booking.Status == BookingStatus.Paid) return VisitDisplayStatus.Confirmed;
        return VisitDisplayStatus.Pending;
    }

    private static VisitDetailDto MapVisitDetail(Visit visit)
    {
        var booking = visit.Booking;
        return new VisitDetailDto
        {
            BookingId = booking.Id,
            VisitId = visit.Id,
            BookingStatus = booking.Status,
            VisitStatus = visit.Status,
            RequestedStartAt = booking.RequestedStartAt,
            CustomerName = booking.CustomerName,
            CustomerEmail = booking.CustomerEmail,
            CustomerPhone = booking.CustomerPhone,
            ServiceName = booking.ServiceOffering?.Name ?? string.Empty,
            AmountDue = booking.Amount,
            CheckedInAt = visit.CheckedInAt,
            CompletedAt = visit.CompletedAt,
            DisplayStatus = ComputeDisplayStatus(booking, visit),
            Checkout = visit.Checkout is null ? null : MapCheckout(visit.Checkout)
        };
    }

    private static CheckoutDto MapCheckout(Checkout checkout)
    {
        var attempts = checkout.PaymentAttempts.OrderByDescending(a => a.CreatedAt).Select(MapAttempt).ToList();
        return new CheckoutDto
        {
            Id = checkout.Id,
            VisitId = checkout.VisitId,
            SubtotalCents = checkout.SubtotalCents,
            DiscountCents = checkout.DiscountCents,
            TotalBeforeTipCents = checkout.TotalBeforeTipCents,
            PaymentStatus = checkout.PaymentStatus,
            Lines = checkout.Lines.OrderBy(l => l.SortOrder).Select(l => new CheckoutLineDto
            {
                Id = l.Id, Description = l.Description, AmountCents = l.AmountCents, Kind = l.Kind, SortOrder = l.SortOrder
            }).ToList(),
            Attempts = attempts,
            ActiveAttempt = attempts.FirstOrDefault(a =>
                a.Status is PaymentAttemptStatus.Created or PaymentAttemptStatus.Pending or PaymentAttemptStatus.Unknown)
        };
    }

    private static PaymentAttemptDto MapAttempt(PaymentAttempt a) => new()
    {
        Id = a.Id,
        Method = a.Method,
        OtherType = a.OtherType,
        AmountCents = a.AmountCents,
        TipCents = a.TipCents,
        Status = a.Status,
        FailureCode = a.FailureCode,
        CardBrand = a.CardBrand,
        CardLastFour = a.CardLastFour,
        CompletedAt = a.CompletedAt,
        RefundedCents = a.Refunds.Where(r => r.Status == RefundStatus.Completed).Sum(r => r.AmountCents)
    };

    // ── Walk-in ────────────────────────────────────────────────────────────

    [HttpPost("visits/walk-in")]
    public async Task<ActionResult<ApiResponse<VisitDetailDto>>> AddWalkIn([FromBody] WalkInRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerName))
            return BadRequest(ApiResponse<VisitDetailDto>.Fail("Client name is required"));

        var service = await _db.ServiceOfferings.FirstOrDefaultAsync(s => s.Id == request.ServiceOfferingId && !s.IsDeleted, ct);
        if (service is null) return BadRequest(ApiResponse<VisitDetailDto>.Fail("Service not found"));

        var now = DateTime.UtcNow;
        var booking = new Booking
        {
            BrandId = service.BrandId,
            CustomerName = request.CustomerName,
            CustomerEmail = string.IsNullOrWhiteSpace(request.CustomerEmail) ? $"walkin+{Guid.NewGuid():N}@sacredvibesyoga.com" : request.CustomerEmail,
            CustomerPhone = request.CustomerPhone,
            BookingType = BookingType.General,
            ServiceOfferingId = service.Id,
            Amount = service.Price ?? 0,
            Currency = service.Currency,
            Status = BookingStatus.Confirmed,
            PaymentStatus = PaymentStatus.Pending,
            ConfirmedAt = now,
            RequestedStartAt = now,
            Notes = "Walk-in added from Check In/Out"
        };
        await _db.Bookings.AddAsync(booking, ct);
        await _db.SaveChangesAsync(ct);

        var visit = new Visit
        {
            BookingId = booking.Id,
            Status = VisitStatus.CheckedIn,
            CheckedInAt = now,
            CheckedInBy = CurrentUserLabel
        };
        await _db.Visits.AddAsync(visit, ct);
        await _db.SaveChangesAsync(ct);

        visit.Booking = booking;
        booking.ServiceOffering = service;
        return Ok(ApiResponse<VisitDetailDto>.Ok(MapVisitDetail(visit)));
    }

    // ── Status transitions ────────────────────────────────────────────────

    [HttpPost("visits/{visitId:guid}/confirm-check-in")]
    public async Task<ActionResult<ApiResponse<VisitDetailDto>>> ConfirmAndCheckIn(Guid visitId, CancellationToken ct = default)
    {
        var visit = await LoadVisitAsync(visitId, ct);
        if (visit is null) return NotFound();
        if (visit.Booking.Status != BookingStatus.Pending)
            return BadRequest(ApiResponse<VisitDetailDto>.Fail("This booking isn't pending."));

        var now = DateTime.UtcNow;
        // Mirrors BookingsController.ApproveBooking's status transition, but deliberately
        // skips creating a Square payment-link checkout and skips the "pay via this link"
        // email — she's collecting payment in person right now through Checkout instead.
        visit.Booking.Status = BookingStatus.Confirmed;
        visit.Booking.ConfirmedAt ??= now;
        visit.Status = VisitStatus.CheckedIn;
        visit.CheckedInAt = now;
        visit.CheckedInBy = CurrentUserLabel;
        await _db.SaveChangesAsync(ct);

        return Ok(ApiResponse<VisitDetailDto>.Ok(MapVisitDetail(visit)));
    }

    [HttpPost("visits/{visitId:guid}/check-in")]
    public async Task<ActionResult<ApiResponse<VisitDetailDto>>> CheckIn(Guid visitId, CancellationToken ct = default)
    {
        var visit = await LoadVisitAsync(visitId, ct);
        if (visit is null) return NotFound();
        if (visit.Booking.Status is not (BookingStatus.Confirmed or BookingStatus.Paid))
            return BadRequest(ApiResponse<VisitDetailDto>.Fail("This booking isn't confirmed yet."));

        visit.Status = VisitStatus.CheckedIn;
        visit.CheckedInAt = DateTime.UtcNow;
        visit.CheckedInBy = CurrentUserLabel;
        await _db.SaveChangesAsync(ct);

        return Ok(ApiResponse<VisitDetailDto>.Ok(MapVisitDetail(visit)));
    }

    [HttpPost("visits/{visitId:guid}/undo-check-in")]
    public async Task<ActionResult<ApiResponse<VisitDetailDto>>> UndoCheckIn(Guid visitId, CancellationToken ct = default)
    {
        var visit = await LoadVisitAsync(visitId, ct);
        if (visit is null) return NotFound();
        if (visit.Checkout is not null &&
            (visit.Checkout.PaymentStatus != CheckoutPaymentStatus.Unpaid ||
             visit.Checkout.PaymentAttempts.Any(a => a.Status is PaymentAttemptStatus.Created or PaymentAttemptStatus.Pending or PaymentAttemptStatus.Unknown)))
            return BadRequest(ApiResponse<VisitDetailDto>.Fail("Can't undo check-in once a payment has been made or is in progress."));

        visit.Status = VisitStatus.NotArrived;
        visit.CheckedInAt = null;
        visit.CheckedInBy = null;
        await _db.SaveChangesAsync(ct);

        return Ok(ApiResponse<VisitDetailDto>.Ok(MapVisitDetail(visit)));
    }

    [HttpPost("visits/{visitId:guid}/no-show")]
    public async Task<ActionResult<ApiResponse<VisitDetailDto>>> MarkNoShow(Guid visitId, CancellationToken ct = default)
    {
        var visit = await LoadVisitAsync(visitId, ct);
        if (visit is null) return NotFound();

        visit.Status = VisitStatus.NoShow;
        visit.NoShowAt = DateTime.UtcNow;
        visit.NoShowBy = CurrentUserLabel;
        visit.Booking.Status = BookingStatus.NoShow;
        await _db.SaveChangesAsync(ct);

        return Ok(ApiResponse<VisitDetailDto>.Ok(MapVisitDetail(visit)));
    }

    [HttpPost("visits/{visitId:guid}/undo-no-show")]
    public async Task<ActionResult<ApiResponse<VisitDetailDto>>> UndoNoShow(Guid visitId, CancellationToken ct = default)
    {
        var visit = await LoadVisitAsync(visitId, ct);
        if (visit is null) return NotFound();

        visit.Status = VisitStatus.NotArrived;
        visit.NoShowAt = null;
        visit.NoShowBy = null;
        visit.Booking.Status = BookingStatus.Confirmed;
        await _db.SaveChangesAsync(ct);

        return Ok(ApiResponse<VisitDetailDto>.Ok(MapVisitDetail(visit)));
    }

    private async Task<Visit?> LoadVisitAsync(Guid visitId, CancellationToken ct) =>
        await _db.Visits
            .Include(v => v.Booking).ThenInclude(b => b.ServiceOffering)
            .Include(v => v.Checkout).ThenInclude(c => c!.Lines)
            .Include(v => v.Checkout).ThenInclude(c => c!.PaymentAttempts).ThenInclude(p => p.Refunds)
            .FirstOrDefaultAsync(v => v.Id == visitId, ct);

    // ── Checkout ───────────────────────────────────────────────────────────

    [HttpPost("visits/{visitId:guid}/checkout")]
    public async Task<ActionResult<ApiResponse<CheckoutDto>>> SaveCheckout(
        Guid visitId, [FromBody] SaveCheckoutLinesRequest request, CancellationToken ct = default)
    {
        var visit = await LoadVisitAsync(visitId, ct);
        if (visit is null) return NotFound();
        if (visit.Status is not (VisitStatus.CheckedIn))
            return BadRequest(ApiResponse<CheckoutDto>.Fail("Check the client in before checking out."));

        var checkout = visit.Checkout;
        if (checkout is null)
        {
            checkout = new Checkout { VisitId = visit.Id };
            await _db.Checkouts.AddAsync(checkout, ct);
            await _db.SaveChangesAsync(ct);
            checkout.Lines = new List<CheckoutLine>();

            await _db.CheckoutLines.AddAsync(new CheckoutLine
            {
                CheckoutId = checkout.Id,
                Description = visit.Booking.ServiceOffering?.Name ?? "Service",
                AmountCents = (long)Math.Round(visit.Booking.Amount * 100),
                Kind = CheckoutLineKind.Service,
                SortOrder = 0
            }, ct);
        }
        else if (checkout.PaymentStatus != CheckoutPaymentStatus.Unpaid)
        {
            return BadRequest(ApiResponse<CheckoutDto>.Fail("This checkout has already been paid."));
        }
        else
        {
            var existingNonService = await _db.CheckoutLines.Where(l => l.CheckoutId == checkout.Id && l.Kind != CheckoutLineKind.Service).ToListAsync(ct);
            _db.CheckoutLines.RemoveRange(existingNonService);
        }

        var sortOrder = 1;
        foreach (var item in request.Items)
        {
            if (string.IsNullOrWhiteSpace(item.Description) || item.AmountCents <= 0) continue;
            await _db.CheckoutLines.AddAsync(new CheckoutLine
            {
                CheckoutId = checkout.Id, Description = item.Description, AmountCents = item.AmountCents,
                Kind = CheckoutLineKind.Item, SortOrder = sortOrder++
            }, ct);
        }
        foreach (var discount in request.Discounts)
        {
            if (string.IsNullOrWhiteSpace(discount.Description) || discount.AmountCents <= 0) continue;
            await _db.CheckoutLines.AddAsync(new CheckoutLine
            {
                CheckoutId = checkout.Id, Description = discount.Description, AmountCents = discount.AmountCents,
                Kind = CheckoutLineKind.Discount, SortOrder = sortOrder++
            }, ct);
        }
        await _db.SaveChangesAsync(ct);

        await RecomputeCheckoutTotalsAsync(checkout.Id, ct);

        var reloaded = await _db.Checkouts.Include(c => c.Lines).Include(c => c.PaymentAttempts).ThenInclude(a => a.Refunds)
            .FirstAsync(c => c.Id == checkout.Id, ct);

        if (reloaded.TotalBeforeTipCents <= 0)
        {
            reloaded.PaymentStatus = CheckoutPaymentStatus.Paid;
            visit.Status = VisitStatus.Completed;
            visit.CompletedAt = DateTime.UtcNow;
            visit.CompletedBy = CurrentUserLabel;
            visit.Booking.Status = BookingStatus.Completed;
            visit.Booking.PaymentStatus = PaymentStatus.Completed;
            await _db.SaveChangesAsync(ct);
        }

        return Ok(ApiResponse<CheckoutDto>.Ok(MapCheckout(reloaded)));
    }

    private async Task RecomputeCheckoutTotalsAsync(Guid checkoutId, CancellationToken ct)
    {
        var lines = await _db.CheckoutLines.Where(l => l.CheckoutId == checkoutId).ToListAsync(ct);
        var subtotal = lines.Where(l => l.Kind != CheckoutLineKind.Discount).Sum(l => l.AmountCents);
        var discount = lines.Where(l => l.Kind == CheckoutLineKind.Discount).Sum(l => l.AmountCents);
        var checkout = await _db.Checkouts.FirstAsync(c => c.Id == checkoutId, ct);
        checkout.SubtotalCents = subtotal;
        checkout.DiscountCents = discount;
        checkout.TotalBeforeTipCents = Math.Max(0, subtotal - discount);
        await _db.SaveChangesAsync(ct);
    }

    // ── Pay ────────────────────────────────────────────────────────────────

    [HttpPost("checkouts/{checkoutId:guid}/pay")]
    public async Task<ActionResult<ApiResponse<PaymentAttemptDto>>> Pay(Guid checkoutId, [FromBody] PayRequest request, CancellationToken ct = default)
    {
        var checkout = await _db.Checkouts
            .Include(c => c.Visit).ThenInclude(v => v.Booking).ThenInclude(b => b.ServiceOffering)
            .Include(c => c.PaymentAttempts)
            .FirstOrDefaultAsync(c => c.Id == checkoutId, ct);
        if (checkout is null) return NotFound();
        if (checkout.PaymentStatus != CheckoutPaymentStatus.Unpaid)
            return BadRequest(ApiResponse<PaymentAttemptDto>.Fail("This checkout has already been paid."));
        if (checkout.PaymentAttempts.Any(a => a.Status is PaymentAttemptStatus.Created or PaymentAttemptStatus.Pending or PaymentAttemptStatus.Unknown))
            return BadRequest(ApiResponse<PaymentAttemptDto>.Fail("A payment is already in progress for this checkout."));

        if (request.Method is PaymentMethod.Terminal)
            return StatusCode(501, ApiResponse<PaymentAttemptDto>.Fail($"{request.Method} isn't available yet."));

        var settings = await GetOrCreateSettingsAsync(ct);
        var methodEnabled = request.Method switch
        {
            PaymentMethod.TapOnPhone => settings.TapOnPhoneEnabled,
            PaymentMethod.TypedCard => settings.TypedCardEnabled,
            PaymentMethod.Cash => settings.CashEnabled,
            PaymentMethod.Other => settings.OtherEnabled,
            PaymentMethod.Terminal => settings.TerminalEnabled,
            _ => false
        };
        if (!methodEnabled)
            return BadRequest(ApiResponse<PaymentAttemptDto>.Fail($"{request.Method} is turned off in Square setup."));
        if (!settings.TipPromptEnabled)
            request.TipPercent = null;

        var tipCents = request.TipPercent is > 0
            ? (long)Math.Round(checkout.TotalBeforeTipCents * request.TipPercent.Value / 100m)
            : 0L;

        // Saved before calling Square, per the "never guess, never double-charge" rules —
        // retries of this exact attempt would reuse this same idempotency key.
        var attempt = new PaymentAttempt
        {
            CheckoutId = checkout.Id,
            Method = request.Method,
            OtherType = request.OtherType,
            IdempotencyKey = Guid.NewGuid().ToString(),
            ExternalReference = Guid.NewGuid().ToString(),
            AmountCents = checkout.TotalBeforeTipCents,
            TipCents = tipCents,
            Status = PaymentAttemptStatus.Created
        };
        await _db.PaymentAttempts.AddAsync(attempt, ct);
        await _db.SaveChangesAsync(ct);

        if (request.Method is PaymentMethod.TapOnPhone)
        {
            // Nothing to call yet — the Square POS app on her phone creates the actual
            // payment once she taps. GetVisit reconciles it against Square's own record
            // (rule #3/#4) — we never trust the deep link's own return trip for money.
            return Ok(ApiResponse<PaymentAttemptDto>.Ok(MapAttempt(attempt)));
        }

        var note = $"Sacred Vibes — {checkout.Visit.Booking.ServiceOffering?.Name ?? "Session"} — {checkout.Visit.Booking.CustomerName}";

        SquareCreatePaymentResult result;
        try
        {
            result = request.Method switch
            {
                PaymentMethod.TypedCard => string.IsNullOrWhiteSpace(request.CardToken)
                    ? new SquareCreatePaymentResult { Success = false, Error = "Missing card token" }
                    : await _squarePayments.CreateCardPaymentAsync(new SquareCreatePaymentRequest
                    {
                        IdempotencyKey = attempt.IdempotencyKey, ReferenceId = attempt.ExternalReference, Note = note,
                        AmountCents = attempt.AmountCents, TipCents = attempt.TipCents, CardToken = request.CardToken!
                    }, ct),
                PaymentMethod.Cash => await _squarePayments.CreateCashPaymentAsync(new SquareCreateCashPaymentRequest
                {
                    IdempotencyKey = attempt.IdempotencyKey, ReferenceId = attempt.ExternalReference, Note = note,
                    AmountCents = attempt.AmountCents, TipCents = attempt.TipCents, CashReceivedCents = request.CashReceivedCents
                }, ct),
                PaymentMethod.Other => await _squarePayments.CreateOtherPaymentAsync(new SquareCreateOtherPaymentRequest
                {
                    IdempotencyKey = attempt.IdempotencyKey, ReferenceId = attempt.ExternalReference, Note = note,
                    AmountCents = attempt.AmountCents, TipCents = attempt.TipCents,
                    ExternalType = (request.OtherType ?? OtherPaymentType.Zelle).ToString().ToUpperInvariant() switch
                    {
                        "CASHAPP" => "SQUARE_CASH",
                        "CHECK" => "CHECK",
                        _ => "OTHER"
                    }
                }, ct),
                _ => new SquareCreatePaymentResult { Success = false, Error = "Unsupported method" }
            };
        }
        catch (Exception ex)
        {
            // A network/timeout failure here means we genuinely don't know what happened —
            // leave the attempt as Unknown rather than assuming it failed (rule #4).
            _logger.LogError(ex, "Exception calling Square for payment attempt {AttemptId}", attempt.Id);
            attempt.Status = PaymentAttemptStatus.Unknown;
            await _db.SaveChangesAsync(ct);
            return Ok(ApiResponse<PaymentAttemptDto>.Ok(MapAttempt(attempt), "We couldn't confirm this payment — checking its status."));
        }

        if (!result.Success)
        {
            attempt.Status = PaymentAttemptStatus.Failed;
            attempt.FailureCode = result.FailureCode ?? result.Error;
            await _db.SaveChangesAsync(ct);
            return Ok(ApiResponse<PaymentAttemptDto>.Ok(MapAttempt(attempt), "Card declined. Nothing was charged."));
        }

        await ApplySuccessfulPaymentAsync(attempt, checkout, result, ct);
        return Ok(ApiResponse<PaymentAttemptDto>.Ok(MapAttempt(attempt)));
    }

    private async Task ApplySuccessfulPaymentAsync(PaymentAttempt attempt, Checkout checkout, SquareCreatePaymentResult result, CancellationToken ct)
    {
        attempt.Status = PaymentAttemptStatus.Completed;
        attempt.CompletedAt = DateTime.UtcNow;
        attempt.SquarePaymentId = result.SquarePaymentId;
        attempt.CardBrand = result.CardBrand;
        attempt.CardLastFour = result.CardLastFour;
        // Square's actual recorded amounts are authoritative (rule #3), though for
        // our own synchronous Cash/Other/TypedCard calls they should match what we sent.
        if (result.AmountCents > 0) attempt.AmountCents = result.AmountCents;
        if (result.TipCents > 0) attempt.TipCents = result.TipCents;

        checkout.PaymentStatus = CheckoutPaymentStatus.Paid;

        var visit = await _db.Visits.Include(v => v.Booking).FirstAsync(v => v.Id == checkout.VisitId, ct);
        visit.Status = VisitStatus.Completed;
        visit.CompletedAt = DateTime.UtcNow;
        visit.CompletedBy = CurrentUserLabel;
        visit.Booking.Status = BookingStatus.Completed;
        visit.Booking.PaymentStatus = PaymentStatus.Completed;
        visit.Booking.ConfirmedAt ??= DateTime.UtcNow;

        if (!string.IsNullOrWhiteSpace(result.SquarePaymentId))
        {
            await _db.PaymentRecords.AddAsync(new PaymentRecord
            {
                BookingId = visit.BookingId,
                Provider = "Square",
                ProviderPaymentId = result.SquarePaymentId!,
                // Tips are excluded from revenue by design — only the service/items/discount total counts.
                Amount = attempt.AmountCents / 100m,
                Currency = "USD",
                Status = PaymentStatus.Completed,
                ProcessedAt = DateTime.UtcNow
            }, ct);
        }

        await _db.SaveChangesAsync(ct);
    }

    [HttpPost("payment-attempts/{attemptId:guid}/cancel")]
    public async Task<ActionResult<ApiResponse<PaymentAttemptDto>>> CancelAttempt(Guid attemptId, CancellationToken ct = default)
    {
        var attempt = await _db.PaymentAttempts.FirstOrDefaultAsync(a => a.Id == attemptId, ct);
        if (attempt is null) return NotFound();
        if (attempt.Status is not (PaymentAttemptStatus.Created or PaymentAttemptStatus.Pending))
            return BadRequest(ApiResponse<PaymentAttemptDto>.Fail("This payment can no longer be canceled — check its status."));

        // A cancel is only a request — if Square's tap completes at the same instant, the
        // next poll/webhook will find it Completed regardless of this (rule #5).
        attempt.Status = PaymentAttemptStatus.Canceled;
        attempt.CanceledAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(ApiResponse<PaymentAttemptDto>.Ok(MapAttempt(attempt)));
    }

    [HttpGet("payment-attempts/{attemptId:guid}")]
    public async Task<ActionResult<ApiResponse<PaymentAttemptDto>>> GetAttempt(Guid attemptId, CancellationToken ct = default)
    {
        var attempt = await _db.PaymentAttempts.Include(a => a.Refunds).FirstOrDefaultAsync(a => a.Id == attemptId, ct);
        if (attempt is null) return NotFound();
        return Ok(ApiResponse<PaymentAttemptDto>.Ok(MapAttempt(attempt)));
    }

    // ── Refunds ────────────────────────────────────────────────────────────

    [HttpPost("payment-attempts/{attemptId:guid}/refund")]
    public async Task<ActionResult<ApiResponse<PaymentAttemptDto>>> Refund(Guid attemptId, [FromBody] RefundRequest request, CancellationToken ct = default)
    {
        var attempt = await _db.PaymentAttempts
            .Include(a => a.Refunds)
            .Include(a => a.Checkout).ThenInclude(c => c.Visit).ThenInclude(v => v.Booking)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct);
        if (attempt is null) return NotFound();
        if (attempt.Status != PaymentAttemptStatus.Completed)
            return BadRequest(ApiResponse<PaymentAttemptDto>.Fail("Only a completed payment can be refunded."));

        var alreadyRefunded = attempt.Refunds.Where(r => r.Status == RefundStatus.Completed).Sum(r => r.AmountCents);
        var totalCharged = attempt.AmountCents + attempt.TipCents;
        if (request.AmountCents <= 0 || alreadyRefunded + request.AmountCents > totalCharged)
            return BadRequest(ApiResponse<PaymentAttemptDto>.Fail("Refund amount exceeds what was paid."));

        var refund = new Refund
        {
            PaymentAttemptId = attempt.Id,
            IdempotencyKey = Guid.NewGuid().ToString(),
            AmountCents = request.AmountCents,
            Reason = request.Reason,
            Status = RefundStatus.Pending
        };
        await _db.Refunds.AddAsync(refund, ct);
        await _db.SaveChangesAsync(ct);

        if (attempt.Method is PaymentMethod.Cash or PaymentMethod.Other)
        {
            // Nothing to call in Square — she hands the money back herself.
            refund.Status = RefundStatus.Completed;
        }
        else if (string.IsNullOrWhiteSpace(attempt.SquarePaymentId))
        {
            refund.Status = RefundStatus.Failed;
            await _db.SaveChangesAsync(ct);
            return BadRequest(ApiResponse<PaymentAttemptDto>.Fail("No Square payment on file to refund."));
        }
        else
        {
            var result = await _squarePayments.CreateRefundAsync(new SquareRefundRequest
            {
                IdempotencyKey = refund.IdempotencyKey,
                SquarePaymentId = attempt.SquarePaymentId!,
                AmountCents = request.AmountCents,
                Reason = request.Reason
            }, ct);

            if (!result.Success)
            {
                refund.Status = RefundStatus.Failed;
                await _db.SaveChangesAsync(ct);
                return BadRequest(ApiResponse<PaymentAttemptDto>.Fail(result.Error ?? "Refund failed."));
            }

            refund.Status = RefundStatus.Completed;
            refund.SquareRefundId = result.SquareRefundId;
        }

        var newTotalRefunded = alreadyRefunded + request.AmountCents;
        attempt.Checkout.PaymentStatus = newTotalRefunded >= totalCharged
            ? CheckoutPaymentStatus.Refunded
            : CheckoutPaymentStatus.PartiallyRefunded;

        if (newTotalRefunded >= totalCharged)
            attempt.Checkout.Visit.Booking.Status = BookingStatus.Refunded;

        var paymentRecord = await _db.PaymentRecords.FirstOrDefaultAsync(p => p.ProviderPaymentId == attempt.SquarePaymentId, ct);
        if (paymentRecord is not null)
        {
            // Revenue excludes tips already; only the non-tip portion of the refund affects it.
            var principalPortionRefunded = Math.Min(request.AmountCents, attempt.AmountCents);
            paymentRecord.Amount = Math.Max(0, paymentRecord.Amount - principalPortionRefunded / 100m);
            if (newTotalRefunded >= totalCharged) paymentRecord.Status = PaymentStatus.Refunded;
        }

        await _db.SaveChangesAsync(ct);
        return Ok(ApiResponse<PaymentAttemptDto>.Ok(MapAttempt(attempt)));
    }

    // ── Payments (list/export) ────────────────────────────────────────────

    [HttpGet("payments")]
    public async Task<ActionResult<ApiResponse<List<PaymentsRowDto>>>> GetPayments([FromQuery] string? date, CancellationToken ct = default)
    {
        var rows = await LoadPaymentsRowsAsync(date, ct);
        return Ok(ApiResponse<List<PaymentsRowDto>>.Ok(rows));
    }

    [HttpGet("payments/export")]
    public async Task<IActionResult> ExportPayments([FromQuery] string? date, CancellationToken ct = default)
    {
        var rows = await LoadPaymentsRowsAsync(date, ct);

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Time,Client,Service,Method,Tip,Total,Refunded,Status");
        foreach (var r in rows)
        {
            var eastern = TimeZoneInfo.ConvertTimeFromUtc(r.CompletedAt, EasternTimeZone);
            sb.AppendLine(string.Join(',', new[]
            {
                eastern.ToString("yyyy-MM-dd HH:mm"),
                CsvEscape(r.CustomerName),
                CsvEscape(r.ServiceName),
                r.Method.ToString(),
                (r.TipCents / 100m).ToString("0.00"),
                (r.TotalCents / 100m).ToString("0.00"),
                (r.RefundedCents / 100m).ToString("0.00"),
                r.Status.ToString()
            }));
        }

        var fileName = $"payments-{(string.IsNullOrWhiteSpace(date) ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, EasternTimeZone)).ToString("yyyy-MM-dd") : date)}.csv";
        return File(System.Text.Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", fileName);
    }

    private static string CsvEscape(string value) =>
        value.Contains(',') || value.Contains('"')
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;

    private async Task<List<PaymentsRowDto>> LoadPaymentsRowsAsync(string? date, CancellationToken ct)
    {
        var day = string.IsNullOrWhiteSpace(date)
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, EasternTimeZone))
            : DateOnly.Parse(date);
        var (startUtc, endUtc) = EasternDayRangeUtc(day);

        var attempts = await _db.PaymentAttempts
            .Include(a => a.Refunds)
            .Include(a => a.Checkout).ThenInclude(c => c.Visit).ThenInclude(v => v.Booking).ThenInclude(b => b.ServiceOffering)
            .Where(a => a.Status == PaymentAttemptStatus.Completed
                && a.CompletedAt != null && a.CompletedAt >= startUtc && a.CompletedAt < endUtc)
            .OrderBy(a => a.CompletedAt)
            .ToListAsync(ct);

        return attempts.Select(a => new PaymentsRowDto
        {
            PaymentAttemptId = a.Id,
            CompletedAt = a.CompletedAt!.Value,
            CustomerName = a.Checkout.Visit.Booking.CustomerName,
            ServiceName = a.Checkout.Visit.Booking.ServiceOffering?.Name ?? string.Empty,
            Method = a.Method,
            OtherType = a.OtherType,
            TipCents = a.TipCents,
            TotalCents = a.AmountCents + a.TipCents,
            RefundedCents = a.Refunds.Where(r => r.Status == RefundStatus.Completed).Sum(r => r.AmountCents),
            // Full/partial refund state is read off RefundedCents vs TotalCents; Status here is
            // always Completed since only completed attempts are listed on the Payments page.
            Status = PaymentAttemptStatus.Completed
        }).ToList();
    }

    // ── Square setup ───────────────────────────────────────────────────────

    [HttpGet("square/settings")]
    public async Task<ActionResult<ApiResponse<SquareCheckInSettingsDto>>> GetSquareSettings(CancellationToken ct = default)
    {
        var settings = await GetOrCreateSettingsAsync(ct);
        var location = await _squarePayments.GetLocationAsync(ct);

        return Ok(ApiResponse<SquareCheckInSettingsDto>.Ok(new SquareCheckInSettingsDto
        {
            Connected = location.Success,
            LocationName = location.LocationName,
            TerminalDeviceId = settings.TerminalDeviceId,
            TerminalPaired = !string.IsNullOrWhiteSpace(settings.TerminalDeviceId),
            TapOnPhoneEnabled = settings.TapOnPhoneEnabled,
            TypedCardEnabled = settings.TypedCardEnabled,
            CashEnabled = settings.CashEnabled,
            OtherEnabled = settings.OtherEnabled,
            TerminalEnabled = settings.TerminalEnabled,
            TipPromptEnabled = settings.TipPromptEnabled
        }));
    }

    [HttpPut("square/settings")]
    public async Task<ActionResult<ApiResponse<SquareCheckInSettingsDto>>> UpdateSquareSettings(
        [FromBody] UpdateSquareCheckInSettingsRequest request, CancellationToken ct = default)
    {
        var settings = await GetOrCreateSettingsAsync(ct);
        settings.TapOnPhoneEnabled = request.TapOnPhoneEnabled;
        settings.TypedCardEnabled = request.TypedCardEnabled;
        settings.CashEnabled = request.CashEnabled;
        settings.OtherEnabled = request.OtherEnabled;
        settings.TerminalEnabled = request.TerminalEnabled;
        settings.TipPromptEnabled = request.TipPromptEnabled;
        await _db.SaveChangesAsync(ct);

        return await GetSquareSettings(ct);
    }

    private async Task<SquareCheckInSettings> GetOrCreateSettingsAsync(CancellationToken ct)
    {
        var settings = await _db.SquareCheckInSettings.FirstOrDefaultAsync(ct);
        if (settings is not null) return settings;

        settings = new SquareCheckInSettings();
        await _db.SquareCheckInSettings.AddAsync(settings, ct);
        await _db.SaveChangesAsync(ct);
        return settings;
    }
}
