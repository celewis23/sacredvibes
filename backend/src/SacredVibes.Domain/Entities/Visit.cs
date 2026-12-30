using SacredVibes.Domain.Enums;

namespace SacredVibes.Domain.Entities;

// One per Booking — tracks the in-person arrival/departure side of a private session,
// separate from Booking.Status (which tracks the booking/payment lifecycle up to this point).
public class Visit : BaseEntity
{
    public Guid BookingId { get; set; }
    public Booking Booking { get; set; } = null!;

    public VisitStatus Status { get; set; } = VisitStatus.NotArrived;

    public DateTime? CheckedInAt { get; set; }
    public string? CheckedInBy { get; set; }

    public DateTime? CompletedAt { get; set; }
    public string? CompletedBy { get; set; }

    public DateTime? NoShowAt { get; set; }
    public string? NoShowBy { get; set; }

    public Checkout? Checkout { get; set; }
}

// Snapshots the price due at checkout time so later edits to the service's own price don't
// change history for a visit already in progress or completed.
public class Checkout : BaseEntity
{
    public Guid VisitId { get; set; }
    public Visit Visit { get; set; } = null!;

    public long SubtotalCents { get; set; }
    public long DiscountCents { get; set; }
    public long TotalBeforeTipCents { get; set; }
    public CheckoutPaymentStatus PaymentStatus { get; set; } = CheckoutPaymentStatus.Unpaid;

    public ICollection<CheckoutLine> Lines { get; set; } = new List<CheckoutLine>();
    public ICollection<PaymentAttempt> PaymentAttempts { get; set; } = new List<PaymentAttempt>();
}

public class CheckoutLine : BaseEntity
{
    public Guid CheckoutId { get; set; }
    public Checkout Checkout { get; set; } = null!;

    public string Description { get; set; } = string.Empty;
    public long AmountCents { get; set; }
    public CheckoutLineKind Kind { get; set; } = CheckoutLineKind.Service;
    public int SortOrder { get; set; }
}

public class PaymentAttempt : BaseEntity
{
    public Guid CheckoutId { get; set; }
    public Checkout Checkout { get; set; } = null!;

    public PaymentMethod Method { get; set; }
    public OtherPaymentType? OtherType { get; set; }

    // Idempotency key sent to Square — generated once per attempt, before the first call out.
    // Retries of the same attempt reuse it; a new attempt only gets a new key once this one
    // is confirmed Failed or Canceled.
    public string IdempotencyKey { get; set; } = string.Empty;

    public long AmountCents { get; set; }
    public long TipCents { get; set; }

    public PaymentAttemptStatus Status { get; set; } = PaymentAttemptStatus.Created;

    public string? SquarePaymentId { get; set; }
    public string? SquareTerminalCheckoutId { get; set; }

    // The single-use reference we hand to Square (POS mobile web state/metadata, Terminal
    // reference_id, Payment reference_id) so we can resolve a callback/webhook back to this
    // exact attempt without trusting the browser.
    public string ExternalReference { get; set; } = string.Empty;

    public string? FailureCode { get; set; }
    public string? CardBrand { get; set; }
    public string? CardLastFour { get; set; }

    public DateTime? CompletedAt { get; set; }
    public DateTime? CanceledAt { get; set; }

    public ICollection<Refund> Refunds { get; set; } = new List<Refund>();
}

public class Refund : BaseEntity
{
    public Guid PaymentAttemptId { get; set; }
    public PaymentAttempt PaymentAttempt { get; set; } = null!;

    public string IdempotencyKey { get; set; } = string.Empty;
    public long AmountCents { get; set; }
    public string? Reason { get; set; }
    public RefundStatus Status { get; set; } = RefundStatus.Pending;
    public string? SquareRefundId { get; set; }
}

// Single row, created lazily — her Square location/device/method toggles for check-in.
public class SquareCheckInSettings : BaseEntity
{
    public string? TerminalDeviceId { get; set; }
    public bool TapOnPhoneEnabled { get; set; } = true;
    public bool TypedCardEnabled { get; set; } = true;
    public bool CashEnabled { get; set; } = true;
    public bool OtherEnabled { get; set; } = true;
    public bool TerminalEnabled { get; set; } = false;
    public bool TipPromptEnabled { get; set; } = true;
}
