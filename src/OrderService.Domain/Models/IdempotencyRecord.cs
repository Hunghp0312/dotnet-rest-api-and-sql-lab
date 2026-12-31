namespace OrderService.Domain.Models;

public sealed record IdempotencyRecord(
    string RequestFingerprint,
    int StatusCode,
    string ContentType,
    string ResponseBody,
    string? LocationHeader,
    DateTimeOffset CreatedAtUtc);
