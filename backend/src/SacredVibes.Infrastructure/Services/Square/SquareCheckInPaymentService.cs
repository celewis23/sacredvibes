using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SacredVibes.Application.Features.Payments;

namespace SacredVibes.Infrastructure.Services.Square;

// Square payment operations for the in-person Check In/Out checkout flow. Separate client
// instance/config lookup from SquareService, but talks to the same Square account.
public class SquareCheckInPaymentService : ISquareCheckInPaymentService
{
    private readonly IConfiguration _config;
    private readonly ILogger<SquareCheckInPaymentService> _logger;
    private readonly HttpClient _http;

    private string AccessToken => _config["Square:AccessToken"] ?? throw new InvalidOperationException("Square:AccessToken not configured");
    private string LocationId => _config["Square:LocationId"] ?? throw new InvalidOperationException("Square:LocationId not configured");
    private bool IsSandbox => (_config["Square:Environment"] ?? "sandbox").Equals("sandbox", StringComparison.OrdinalIgnoreCase);
    private string BaseUrl => IsSandbox ? "https://connect.squareupsandbox.com" : "https://connect.squareup.com";
    private const string SquareVersion = "2026-01-22";

    public SquareCheckInPaymentService(IConfiguration config, ILogger<SquareCheckInPaymentService> logger, IHttpClientFactory httpClientFactory)
    {
        _config = config;
        _logger = logger;
        _http = httpClientFactory.CreateClient("Square");
    }

    private void ConfigureHeaders()
    {
        _http.DefaultRequestHeaders.Remove("Authorization");
        _http.DefaultRequestHeaders.Remove("Square-Version");
        _http.DefaultRequestHeaders.Add("Authorization", $"Bearer {AccessToken}");
        _http.DefaultRequestHeaders.Add("Square-Version", SquareVersion);
    }

    public Task<SquareCreatePaymentResult> CreateCardPaymentAsync(SquareCreatePaymentRequest request, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["idempotency_key"] = request.IdempotencyKey,
            ["source_id"] = request.CardToken,
            ["location_id"] = LocationId,
            ["reference_id"] = request.ReferenceId,
            ["amount_money"] = new JsonObject { ["amount"] = request.AmountCents, ["currency"] = "USD" },
            ["customer_details"] = new JsonObject { ["seller_keyed_in"] = true }
        };
        if (request.TipCents > 0)
            body["tip_money"] = new JsonObject { ["amount"] = request.TipCents, ["currency"] = "USD" };
        if (!string.IsNullOrWhiteSpace(request.Note))
            body["note"] = Truncate(request.Note, 500);

        return CreatePaymentAsync(body, ct);
    }

    public Task<SquareCreatePaymentResult> CreateCashPaymentAsync(SquareCreateCashPaymentRequest request, CancellationToken ct = default)
    {
        var total = request.AmountCents + request.TipCents;
        var buyerSupplied = request.CashReceivedCents ?? total;

        var body = new JsonObject
        {
            ["idempotency_key"] = request.IdempotencyKey,
            ["source_id"] = "CASH",
            ["location_id"] = LocationId,
            ["reference_id"] = request.ReferenceId,
            ["amount_money"] = new JsonObject { ["amount"] = request.AmountCents, ["currency"] = "USD" },
            ["cash_details"] = new JsonObject
            {
                ["buyer_supplied_money"] = new JsonObject { ["amount"] = buyerSupplied, ["currency"] = "USD" }
            }
        };
        if (request.TipCents > 0)
            body["tip_money"] = new JsonObject { ["amount"] = request.TipCents, ["currency"] = "USD" };
        if (!string.IsNullOrWhiteSpace(request.Note))
            body["note"] = Truncate(request.Note, 500);

        return CreatePaymentAsync(body, ct);
    }

    public Task<SquareCreatePaymentResult> CreateOtherPaymentAsync(SquareCreateOtherPaymentRequest request, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["idempotency_key"] = request.IdempotencyKey,
            ["source_id"] = "EXTERNAL",
            ["location_id"] = LocationId,
            ["reference_id"] = request.ReferenceId,
            ["amount_money"] = new JsonObject { ["amount"] = request.AmountCents, ["currency"] = "USD" },
            ["external_details"] = new JsonObject
            {
                ["type"] = request.ExternalType,
                ["source"] = request.Source
            }
        };
        if (request.TipCents > 0)
            body["tip_money"] = new JsonObject { ["amount"] = request.TipCents, ["currency"] = "USD" };
        if (!string.IsNullOrWhiteSpace(request.Note))
            body["note"] = Truncate(request.Note, 500);

        return CreatePaymentAsync(body, ct);
    }

    private async Task<SquareCreatePaymentResult> CreatePaymentAsync(JsonObject body, CancellationToken ct)
    {
        ConfigureHeaders();
        try
        {
            var response = await _http.PostAsync(
                $"{BaseUrl}/v2/payments",
                new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square CreatePayment failed: {Status} {Body}", response.StatusCode, responseBody);
                return new SquareCreatePaymentResult { Success = false, Error = responseBody };
            }

            using var doc = JsonDocument.Parse(responseBody);
            if (!doc.RootElement.TryGetProperty("payment", out var payment))
                return new SquareCreatePaymentResult { Success = false, Error = "No payment in response" };

            return MapPayment(payment);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception calling Square CreatePayment");
            return new SquareCreatePaymentResult { Success = false, Error = ex.Message };
        }
    }

    public async Task<SquareCreatePaymentResult> GetPaymentAsync(string squarePaymentId, CancellationToken ct = default)
    {
        ConfigureHeaders();
        try
        {
            var response = await _http.GetAsync($"{BaseUrl}/v2/payments/{squarePaymentId}", ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                return new SquareCreatePaymentResult { Found = false, Error = body };

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("payment", out var payment))
                return new SquareCreatePaymentResult { Found = false };

            var result = MapPayment(payment);
            result.Found = true;
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception fetching Square payment {PaymentId}", squarePaymentId);
            return new SquareCreatePaymentResult { Found = false, Error = ex.Message };
        }
    }

    // NOTE: Square's Payments API has no documented "search by reference_id" endpoint as of
    // this writing — this lists recent payments at the location and matches reference_id
    // client-side. Verify this against Square's current docs before relying on it for the
    // Tap-on-phone callback-resolution step (ground rule: don't trust memory for request
    // shapes). A narrower begin_time window and the one-in-flight-per-checkout DB constraint
    // keep a false match extremely unlikely in the meantime.
    public async Task<SquareCreatePaymentResult> FindPaymentByReferenceAsync(string referenceId, CancellationToken ct = default)
    {
        ConfigureHeaders();
        try
        {
            var beginTime = DateTime.UtcNow.AddMinutes(-30).ToString("yyyy-MM-ddTHH:mm:ssZ");
            var url = $"{BaseUrl}/v2/payments?location_id={LocationId}&begin_time={beginTime}&sort_order=DESC";
            var response = await _http.GetAsync(url, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                return new SquareCreatePaymentResult { Found = false, Error = body };

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("payments", out var payments))
                return new SquareCreatePaymentResult { Found = false };

            foreach (var payment in payments.EnumerateArray())
            {
                var refId = payment.TryGetProperty("reference_id", out var r) ? r.GetString() : null;
                if (refId == referenceId)
                {
                    var result = MapPayment(payment);
                    result.Found = true;
                    return result;
                }
            }

            return new SquareCreatePaymentResult { Found = false };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception searching Square payments for reference {ReferenceId}", referenceId);
            return new SquareCreatePaymentResult { Found = false, Error = ex.Message };
        }
    }

    public async Task<List<SquareCreatePaymentResult>> ListPaymentsSinceAsync(DateTime sinceUtc, CancellationToken ct = default)
    {
        ConfigureHeaders();
        var results = new List<SquareCreatePaymentResult>();
        try
        {
            var beginTime = sinceUtc.ToString("yyyy-MM-ddTHH:mm:ssZ");
            var url = $"{BaseUrl}/v2/payments?location_id={LocationId}&begin_time={beginTime}&sort_order=ASC";
            var response = await _http.GetAsync(url, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square ListPayments failed: {Status} {Body}", response.StatusCode, body);
                return results;
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("payments", out var payments))
                return results;

            foreach (var payment in payments.EnumerateArray())
            {
                var result = MapPayment(payment);
                result.Found = true;
                results.Add(result);
            }
            return results;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception listing Square payments since {SinceUtc}", sinceUtc);
            return results;
        }
    }

    public async Task<SquareRefundResult> CreateRefundAsync(SquareRefundRequest request, CancellationToken ct = default)
    {
        ConfigureHeaders();
        var body = new JsonObject
        {
            ["idempotency_key"] = request.IdempotencyKey,
            ["payment_id"] = request.SquarePaymentId,
            ["amount_money"] = new JsonObject { ["amount"] = request.AmountCents, ["currency"] = "USD" }
        };
        if (!string.IsNullOrWhiteSpace(request.Reason))
            body["reason"] = Truncate(request.Reason, 190);

        try
        {
            var response = await _http.PostAsync(
                $"{BaseUrl}/v2/refunds",
                new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Square CreateRefund failed: {Status} {Body}", response.StatusCode, responseBody);
                return new SquareRefundResult { Success = false, Error = responseBody };
            }

            using var doc = JsonDocument.Parse(responseBody);
            if (!doc.RootElement.TryGetProperty("refund", out var refund))
                return new SquareRefundResult { Success = false, Error = "No refund in response" };

            var status = refund.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
            var refundId = refund.TryGetProperty("id", out var id) ? id.GetString() : null;

            return new SquareRefundResult { Success = true, SquareRefundId = refundId, Status = status };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception calling Square CreateRefund");
            return new SquareRefundResult { Success = false, Error = ex.Message };
        }
    }

    private static SquareCreatePaymentResult MapPayment(JsonElement payment)
    {
        var id = payment.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        var status = payment.TryGetProperty("status", out var statusEl) ? statusEl.GetString() ?? "" : "";
        var amount = payment.TryGetProperty("amount_money", out var am) && am.TryGetProperty("amount", out var amAmt) ? amAmt.GetInt64() : 0L;
        var tip = payment.TryGetProperty("tip_money", out var tm) && tm.TryGetProperty("amount", out var tmAmt) ? tmAmt.GetInt64() : 0L;

        string? cardBrand = null;
        string? lastFour = null;
        if (payment.TryGetProperty("card_details", out var cardDetails) && cardDetails.TryGetProperty("card", out var card))
        {
            cardBrand = card.TryGetProperty("card_brand", out var brand) ? brand.GetString() : null;
            lastFour = card.TryGetProperty("last_4", out var last4) ? last4.GetString() : null;
        }

        string? failureCode = null;
        if (status == "FAILED" && payment.TryGetProperty("card_details", out var failedCard) &&
            failedCard.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0)
        {
            failureCode = errors[0].TryGetProperty("code", out var code) ? code.GetString() : null;
        }

        var success = status is "COMPLETED" or "APPROVED";

        return new SquareCreatePaymentResult
        {
            Success = success,
            SquarePaymentId = id,
            Status = status,
            AmountCents = amount,
            TipCents = tip,
            CardBrand = cardBrand,
            CardLastFour = lastFour,
            FailureCode = failureCode,
            Error = success ? null : (failureCode ?? status)
        };
    }

    public async Task<SquareLocationResult> GetLocationAsync(CancellationToken ct = default)
    {
        ConfigureHeaders();
        try
        {
            var response = await _http.GetAsync($"{BaseUrl}/v2/locations/{LocationId}", ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                return new SquareLocationResult { Success = false, Error = body };

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("location", out var location))
                return new SquareLocationResult { Success = false, Error = "No location in response" };

            var name = location.TryGetProperty("name", out var n) ? n.GetString() : null;
            return new SquareLocationResult { Success = true, LocationName = name };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception fetching Square location");
            return new SquareLocationResult { Success = false, Error = ex.Message };
        }
    }

    private static string? Truncate(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
