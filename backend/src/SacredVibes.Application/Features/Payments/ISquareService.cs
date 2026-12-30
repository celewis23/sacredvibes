using SacredVibes.Application.Features.Bookings.DTOs;
using SacredVibes.Domain.Entities;

namespace SacredVibes.Application.Features.Payments;

public interface ISquareService
{
    Task<CheckoutResponse> CreateCheckoutAsync(CreateCheckoutRequest request, BookingDto booking, CancellationToken ct = default);
    Task<SquarePaymentStatusResult> GetPaymentStatusAsync(string squarePaymentId, CancellationToken ct = default);
    Task<WebhookProcessResult> ProcessWebhookAsync(string rawPayload, string squareSignature, CancellationToken ct = default);
    Task<SquareCustomerImportResult> ImportCustomersAsync(CancellationToken ct = default);
    Task<SquareServiceCatalogSyncResult> ImportServiceCatalogAsync(Guid brandId, CancellationToken ct = default);
    Task<SquareServicePushResult> PushServiceToSquareAsync(Guid serviceId, CancellationToken ct = default);
    Task<SquareServiceCatalogSyncResult> PushServiceCatalogAsync(Guid? brandId = null, CancellationToken ct = default);
    Task<SquareServiceDeleteResult> DeleteServiceFromSquareAsync(ServiceOffering service, CancellationToken ct = default);
    Task<bool> ValidateWebhookSignatureAsync(string rawPayload, string squareSignature, CancellationToken ct = default);

    Task<List<SquareAvailabilitySlot>> SearchAvailabilityAsync(string serviceVariationId, DateTime fromUtc, DateTime toUtc, CancellationToken ct = default);
    Task<SquareBookingResult> CreateInstantBookingAsync(SquareBookingRequest request, CancellationToken ct = default);
    Task<SquareBookingCancelResult> CancelSquareBookingAsync(string squareBookingId, CancellationToken ct = default);
}

public class SquareAvailabilitySlot
{
    public DateTime StartAt { get; set; }
    public int DurationMinutes { get; set; }
    public string TeamMemberId { get; set; } = string.Empty;
}

public class SquareBookingRequest
{
    public string ServiceVariationId { get; set; } = string.Empty;
    public string TeamMemberId { get; set; } = string.Empty;
    public DateTime StartAtUtc { get; set; }
    public int DurationMinutes { get; set; }
    public string CustomerEmail { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public string? CustomerNotes { get; set; }
}

public class SquareBookingResult
{
    public bool Success { get; set; }
    public string? SquareBookingId { get; set; }
    public string? SquareCustomerId { get; set; }
    public string? Error { get; set; }
}

public class SquareBookingCancelResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }
}

public class SquarePaymentStatusResult
{
    public bool Found { get; set; }
    public string Status { get; set; } = string.Empty;
    public decimal? Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public DateTime? CompletedAt { get; set; }
    public string? Error { get; set; }
}

public class WebhookProcessResult
{
    public bool Success { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? Message { get; set; }
}

public class SquareCustomerImportResult
{
    public int TotalFetched { get; set; }
    public int Inserted { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

public class SquareServiceCatalogSyncResult
{
    public int TotalFetched { get; set; }
    public int Inserted { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Pushed { get; set; }
    public int Errors { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

public class SquareServicePushResult
{
    public bool Success { get; set; }
    public string? SquareItemId { get; set; }
    public string? SquareVariationId { get; set; }
    public string? Error { get; set; }
}

public class SquareServiceDeleteResult
{
    public bool Success { get; set; }
    public string? SquareItemId { get; set; }
    public string? Error { get; set; }
}
