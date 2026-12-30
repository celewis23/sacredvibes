using SacredVibes.Domain.Enums;

namespace SacredVibes.Application.Features.CheckIn.DTOs;

// The coarse status shown in the Check In/Out list and Dashboard — collapses
// Booking/Visit/Checkout state into the single chip the mockup shows per row.
public enum VisitDisplayStatus
{
    Pending = 0,
    Confirmed = 1,
    InSession = 2,
    Paid = 3,
    NoShow = 4
}

public class VisitListItemDto
{
    public Guid BookingId { get; set; }
    public Guid VisitId { get; set; }
    public DateTime? RequestedStartAt { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public decimal AmountDue { get; set; }
    public VisitDisplayStatus DisplayStatus { get; set; }
}

public class VisitDetailDto
{
    public Guid BookingId { get; set; }
    public Guid VisitId { get; set; }
    public BookingStatus BookingStatus { get; set; }
    public VisitStatus VisitStatus { get; set; }
    public DateTime? RequestedStartAt { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerEmail { get; set; }
    public string? CustomerPhone { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public decimal AmountDue { get; set; }
    public DateTime? CheckedInAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public VisitDisplayStatus DisplayStatus { get; set; }
    public CheckoutDto? Checkout { get; set; }
}

public class CheckoutDto
{
    public Guid Id { get; set; }
    public Guid VisitId { get; set; }
    public long SubtotalCents { get; set; }
    public long DiscountCents { get; set; }
    public long TotalBeforeTipCents { get; set; }
    public CheckoutPaymentStatus PaymentStatus { get; set; }
    public List<CheckoutLineDto> Lines { get; set; } = new();
    public PaymentAttemptDto? ActiveAttempt { get; set; }
    public List<PaymentAttemptDto> Attempts { get; set; } = new();
}

public class CheckoutLineDto
{
    public Guid Id { get; set; }
    public string Description { get; set; } = string.Empty;
    public long AmountCents { get; set; }
    public CheckoutLineKind Kind { get; set; }
    public int SortOrder { get; set; }
}

public class PaymentAttemptDto
{
    public Guid Id { get; set; }
    public PaymentMethod Method { get; set; }
    public OtherPaymentType? OtherType { get; set; }
    public long AmountCents { get; set; }
    public long TipCents { get; set; }
    public PaymentAttemptStatus Status { get; set; }
    public string? FailureCode { get; set; }
    public string? CardBrand { get; set; }
    public string? CardLastFour { get; set; }
    public DateTime? CompletedAt { get; set; }
    public long RefundedCents { get; set; }
}

public class WalkInRequest
{
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerEmail { get; set; }
    public string? CustomerPhone { get; set; }
    public Guid ServiceOfferingId { get; set; }
}

public class SaveCheckoutLinesRequest
{
    public List<SaveCheckoutLineRequest> Items { get; set; } = new();
    public List<SaveCheckoutLineRequest> Discounts { get; set; } = new();
}

public class SaveCheckoutLineRequest
{
    public string Description { get; set; } = string.Empty;
    public long AmountCents { get; set; }
}

public class PayRequest
{
    public PaymentMethod Method { get; set; }
    public int? TipPercent { get; set; }
    public string? CardToken { get; set; }
    public long? CashReceivedCents { get; set; }
    public OtherPaymentType? OtherType { get; set; }
}

public class RefundRequest
{
    public long AmountCents { get; set; }
    public string? Reason { get; set; }
}

public class PaymentsRowDto
{
    public Guid PaymentAttemptId { get; set; }
    public DateTime CompletedAt { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public PaymentMethod Method { get; set; }
    public OtherPaymentType? OtherType { get; set; }
    public long TipCents { get; set; }
    public long TotalCents { get; set; }
    public long RefundedCents { get; set; }
    public PaymentAttemptStatus Status { get; set; }
}

public class SquareCheckInSettingsDto
{
    public bool Connected { get; set; }
    public string? LocationName { get; set; }
    public string? TerminalDeviceId { get; set; }
    public bool TerminalPaired { get; set; }
    public bool TapOnPhoneEnabled { get; set; }
    public bool TypedCardEnabled { get; set; }
    public bool CashEnabled { get; set; }
    public bool OtherEnabled { get; set; }
    public bool TerminalEnabled { get; set; }
    public bool TipPromptEnabled { get; set; }
}

public class UpdateSquareCheckInSettingsRequest
{
    public bool TapOnPhoneEnabled { get; set; }
    public bool TypedCardEnabled { get; set; }
    public bool CashEnabled { get; set; }
    public bool OtherEnabled { get; set; }
    public bool TerminalEnabled { get; set; }
    public bool TipPromptEnabled { get; set; }
}
