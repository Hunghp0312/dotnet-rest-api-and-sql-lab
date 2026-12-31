using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using OrderService.Domain.Interfaces;
using OrderService.Domain.Models;

namespace OrderService.Api.Middleware;

[AttributeUsage(AttributeTargets.Method)]
public sealed class IdempotentAttribute(bool required = true) : Attribute
{
    public bool Required { get; } = required;
}

/// <summary>
/// Enforces idempotency for mutating requests annotated with [Idempotent].
/// - Replays the cached response (with X-Idempotency-Replayed: true) when the same key and payload are reused.
/// - Returns 409 Conflict when the same key is reused with a different payload.
/// - Returns 400 Bad Request when a required Idempotency-Key header is missing.
/// </summary>
public sealed class IdempotencyMiddleware(RequestDelegate next, IIdempotencyStore store, ILogger<IdempotencyMiddleware> logger)
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "X-Idempotency-Replayed";

    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        var idempotentAttr = endpoint?.Metadata.GetMetadata<IdempotentAttribute>();

        if (idempotentAttr is null)
        {
            await next(context);
            return;
        }

        var hasHeader = context.Request.Headers.TryGetValue(HeaderName, out var keyValues);
        var idempotencyKey = keyValues.ToString().Trim();

        if (!hasHeader || string.IsNullOrWhiteSpace(idempotencyKey))
        {
            if (idempotentAttr.Required)
            {
                await WriteProblemDetailsAsync(
                    context,
                    StatusCodes.Status400BadRequest,
                    "Missing Idempotency-Key Header",
                    $"A unique '{HeaderName}' header (e.g., a UUID) is required for this operation.");
                return;
            }

            await next(context);
            return;
        }

        if (idempotencyKey.Length > 128)
        {
            await WriteProblemDetailsAsync(
                context,
                StatusCodes.Status400BadRequest,
                "Invalid Idempotency-Key Header",
                $"'{HeaderName}' must be 128 characters or fewer.");
            return;
        }

        // Buffer and fingerprint the incoming request body
        context.Request.EnableBuffering();
        string requestBody;
        using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true))
        {
            requestBody = await reader.ReadToEndAsync();
            context.Request.Body.Position = 0;
        }

        var scopedKey = $"{context.Request.Method}:{context.Request.Path}:{idempotencyKey}";
        var fingerprint = ComputeSha256($"{context.Request.Method}|{context.Request.Path}|{requestBody}");

        var existing = store.Get(scopedKey);
        if (existing is not null)
        {
            if (!string.Equals(existing.RequestFingerprint, fingerprint, StringComparison.Ordinal))
            {
                logger.LogWarning("Idempotency conflict detected for key {IdempotencyKey} on {Path}", idempotencyKey, context.Request.Path);
                await WriteProblemDetailsAsync(
                    context,
                    StatusCodes.Status409Conflict,
                    "Idempotency Key Conflict",
                    "This Idempotency-Key was already used with a different request payload.");
                return;
            }

            logger.LogInformation("Replaying cached idempotent response for key {IdempotencyKey}", idempotencyKey);
            context.Response.StatusCode = existing.StatusCode;
            context.Response.ContentType = existing.ContentType;
            context.Response.Headers[ReplayedHeaderName] = "true";
            if (!string.IsNullOrEmpty(existing.LocationHeader))
            {
                context.Response.Headers.Location = existing.LocationHeader;
            }

            await context.Response.WriteAsync(existing.ResponseBody);
            return;
        }

        // Capture the downstream response
        var originalBodyStream = context.Response.Body;
        await using var captureStream = new MemoryStream();
        context.Response.Body = captureStream;

        try
        {
            await next(context);

            captureStream.Position = 0;
            var responseBody = await new StreamReader(captureStream, Encoding.UTF8).ReadToEndAsync();

            // Cache only 2xx responses so transient 4xx/5xx failures can be retried with the same key
            if (context.Response.StatusCode is >= 200 and < 300)
            {
                var record = new IdempotencyRecord(
                    RequestFingerprint: fingerprint,
                    StatusCode: context.Response.StatusCode,
                    ContentType: context.Response.ContentType ?? "application/json; charset=utf-8",
                    ResponseBody: responseBody,
                    LocationHeader: context.Response.Headers.Location.FirstOrDefault(),
                    CreatedAtUtc: DateTimeOffset.UtcNow);

                store.TryAdd(scopedKey, record);
            }

            context.Response.Headers[ReplayedHeaderName] = "false";
            captureStream.Position = 0;
            await captureStream.CopyToAsync(originalBodyStream);
        }
        finally
        {
            context.Response.Body = originalBodyStream;
        }
    }

    private static string ComputeSha256(string raw)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes);
    }

    private static async Task WriteProblemDetailsAsync(HttpContext context, int statusCode, string title, string detail)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path
        };
        await context.Response.WriteAsync(JsonSerializer.Serialize(problem));
    }
}
