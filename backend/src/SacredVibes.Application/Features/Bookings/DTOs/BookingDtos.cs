using SacredVibes.Domain.Enums;

namespace SacredVibes.Application.Features.Bookings.DTOs;

public class BookingDto
{
    public Guid Id { get; set; }
    public Guid BrandId { get; set; }
    public string BrandName { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public string? CustomerNotes { get; set; }
    public BookingType BookingType { get; set; }
    public Guid? ServiceOfferingId { get; set; }
    public string? ServiceOfferingName { get; set; }
    public Guid? EventOfferingId { get; set; }
    public string? EventOfferingName { get; set; }
    public BookingStatus Status { get; set; }
    public PaymentStatus PaymentStatus { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public string? Notes { get; set; }
    public string? AdminNotes { get; set; }
    public string? ExternalPaymentProvider { get; set; }
    public string? ExternalPaymentId { get; set; }
    public string? ExternalCheckoutUrl { get; set; }
    public DateTime? RequestedStartAt { get; set; }
    public DateTime? RequestedEndAt { get; set; }
    public string? RequestedTimeZone { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<PaymentRecordDto> PaymentRecords { get; set; } = new();
}

public class PaymentRecordDto
{
    public Guid Id { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string ProviderPaymentId { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public PaymentStatus Status { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateBookingRequest
{
    public Guid BrandId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public string? CustomerNotes { get; set; }
    public BookingType BookingType { get; set; }
    public Guid? ServiceOfferingId { get; set; }
    public Guid? EventOfferingId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public string? Notes { get; set; }
    public string? ReferralSource { get; set; }
    // Requested appointment slot — required for service bookings (events carry their own date)
    public DateTime? RequestedStartAt { get; set; }
    public DateTime? RequestedEndAt { get; set; }
    public string? RequestedTimeZone { get; set; }
    // Set only for a Private service booked from a real Square availability slot — the
    // Square team member that slot came from, passed back so we can create the matching
    // Square Bookings-API appointment against the same slot.
    public string? RequestedSquareTeamMemberId { get; set; }
    // Honeypot — must be empty; bots fill this field
    public string? Website { get; set; }
}

public class AvailabilitySlotDto
{
    public DateTime StartAt { get; set; }
    public int DurationMinutes { get; set; }
    public string TeamMemberId { get; set; } = string.Empty;
}

public record ApproveBookingRequest
{
    public DateTime? ConfirmRequestedStartAt { get; set; }
}

public record DenyBookingRequest
{
    public string? Reason { get; set; }
}

public record RescheduleBookingRequest
{
    public DateTime NewStartAt { get; set; }
    public DateTime? NewEndAt { get; set; }
    public string? TimeZone { get; set; }
}

public class UpdateBookingRequest
{
    public Guid? ServiceOfferingId { get; set; }
    public Guid? EventOfferingId { get; set; }
    public string? BookingType { get; set; }
    public decimal? Amount { get; set; }
    public string? Notes { get; set; }
}

public record CreateCheckoutRequest
{
    public Guid BookingId { get; set; }
    public string ReturnUrl { get; set; } = string.Empty;
    public string CancelUrl { get; set; } = string.Empty;
}

public class CheckoutResponse
{
    public string CheckoutUrl { get; set; } = string.Empty;
    public string? ExternalCheckoutId { get; set; }
    public string Provider { get; set; } = "Square";
}

public class ServiceOfferingDto
{
    public Guid Id { get; set; }
    public Guid BrandId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? ShortDescription { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public PriceType PriceType { get; set; }
    public decimal? Price { get; set; }
    public decimal? PriceMin { get; set; }
    public decimal? PriceMax { get; set; }
    public string Currency { get; set; } = "USD";
    public int? DurationMinutes { get; set; }
    public string? Location { get; set; }
    public bool IsVirtual { get; set; }
    public bool IsBookable { get; set; }
    public bool IsActive { get; set; }
    public bool IsAutoBook { get; set; }
    public ExperienceType ExperienceType { get; set; }
    public Guid? FeaturedImageAssetId { get; set; }
    public string? FeaturedImageUrl { get; set; }
    public int SortOrder { get; set; }
    public string? ExternalSquareItemId { get; set; }
    public string? ExternalSquareVariationId { get; set; }
}

public class EventOfferingDto
{
    public Guid Id { get; set; }
    public Guid BrandId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? ShortDescription { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime EndAt { get; set; }
    public string? TimeZone { get; set; }
    public string? Venue { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public bool IsVirtual { get; set; }
    public string? VirtualUrl { get; set; }
    public int? Capacity { get; set; }
    public int RegisteredCount { get; set; }
    public int? SpotsRemaining => Capacity.HasValue ? Math.Max(0, Capacity.Value - RegisteredCount) : null;
    public PriceType PriceType { get; set; }
    public decimal? Price { get; set; }
    public string Currency { get; set; } = "USD";
    public bool IsBookable { get; set; }
    public bool IsActive { get; set; }
    public bool IsFeatured { get; set; }
    public bool IsSoldOut { get; set; }
    public bool IsAutoBook { get; set; }
    public bool IsSoundOnTheRiver { get; set; }
    public string? InstructorName { get; set; }
    public string? FeaturedImageUrl { get; set; }
    public string? ExternalUrl { get; set; }
    public string? ExternalEventbriteId { get; set; }
}
