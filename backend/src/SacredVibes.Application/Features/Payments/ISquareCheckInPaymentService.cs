namespace SacredVibes.Application.Features.Payments;

// Square operations for the in-person Check In/Out checkout flow, kept separate from
// ISquareService (which handles the public booking/checkout-link/catalog/availability side).
// Behind its own interface so tests can fake it, and so a native-app Tap-on-phone
// replacement (Square's Mobile Payments SDK) can swap in later without touching callers.
public interface ISquareCheckInPaymentService
{
    Task<SquareCreatePaymentResult> CreateCardPaymentAsync(SquareCreatePaymentRequest request, CancellationToken ct = default);
    Task<SquareCreatePaymentResult> CreateCashPaymentAsync(SquareCreateCashPaymentRequest request, CancellationToken ct = default);
    Task<SquareCreatePaymentResult> CreateOtherPaymentAsync(SquareCreateOtherPaymentRequest request, CancellationToken ct = default);

    // Resolves a payment server-side by the reference we gave Square — used to confirm a
    // Tap-on-phone/Terminal callback, and to recover from a timeout without guessing.
    Task<SquareCreatePaymentResult> FindPaymentByReferenceAsync(string referenceId, CancellationToken ct = default);
    Task<SquareCreatePaymentResult> GetPaymentAsync(string squarePaymentId, CancellationToken ct = default);

    // Tap-on-phone's deep link to the Square POS app doesn't let us set a reference_id on
    // the resulting payment (not a documented request field for that flow), so reconciling
    // it means listing what actually posted at the location and matching by amount — this
    // lists the raw candidates for the caller to match and exclude already-claimed ones.
    Task<List<SquareCreatePaymentResult>> ListPaymentsSinceAsync(DateTime sinceUtc, CancellationToken ct = default);

    Task<SquareRefundResult> CreateRefundAsync(SquareRefundRequest request, CancellationToken ct = default);

    // Used by the Square setup page's connection-status check.
    Task<SquareLocationResult> GetLocationAsync(CancellationToken ct = default);
}

public class SquareLocationResult
{
    public bool Success { get; set; }
    public string? LocationName { get; set; }
    public string? Error { get; set; }
}

public class SquareCreatePaymentRequest
{
    public string IdempotencyKey { get; set; } = string.Empty;
    public string ReferenceId { get; set; } = string.Empty;
    public string? Note { get; set; }
    public long AmountCents { get; set; }
    public long TipCents { get; set; }
    public string CardToken { get; set; } = string.Empty;
}

public class SquareCreateCashPaymentRequest
{
    public string IdempotencyKey { get; set; } = string.Empty;
    public string ReferenceId { get; set; } = string.Empty;
    public string? Note { get; set; }
    public long AmountCents { get; set; }
    public long TipCents { get; set; }
    // When null, the exact total is recorded as received (no change due).
    public long? CashReceivedCents { get; set; }
}

public class SquareCreateOtherPaymentRequest
{
    public string IdempotencyKey { get; set; } = string.Empty;
    public string ReferenceId { get; set; } = string.Empty;
    public string? Note { get; set; }
    public long AmountCents { get; set; }
    public long TipCents { get; set; }
    public string ExternalType { get; set; } = "OTHER";
    public string Source { get; set; } = "Sacred Vibes check-in";
}

public class SquareCreatePaymentResult
{
    public bool Found { get; set; }
    public bool Success { get; set; }
    public string? SquarePaymentId { get; set; }
    public string Status { get; set; } = string.Empty;
    public long AmountCents { get; set; }
    public long TipCents { get; set; }
    public string? CardBrand { get; set; }
    public string? CardLastFour { get; set; }
    public string? FailureCode { get; set; }
    public string? Error { get; set; }
}

public class SquareRefundRequest
{
    public string IdempotencyKey { get; set; } = string.Empty;
    public string SquarePaymentId { get; set; } = string.Empty;
    public long AmountCents { get; set; }
    public string? Reason { get; set; }
}

public class SquareRefundResult
{
    public bool Success { get; set; }
    public string? SquareRefundId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Error { get; set; }
}
