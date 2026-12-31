using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using OrderService.Domain.Models;

namespace OrderService.Web.Services;

public sealed record ApiCallResult<T>(
    int StatusCode,
    bool IsSuccess,
    long ElapsedMs,
    T? Data,
    string RawBody,
    IReadOnlyDictionary<string, string> Headers);

public sealed record RateLimitBurstItem(
    int RequestNumber,
    int StatusCode,
    long ElapsedMs,
    string? RetryAfter);

public sealed class OrderLabApiClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public string BaseUrl => httpClient.BaseAddress?.ToString().TrimEnd('/') ?? "http://localhost:5190";

    // --- Exercise 2: REST Best Practices ---

    public Task<ApiCallResult<PagedResource<Resource<OrderV2Dto>>>> GetOrdersV2Async(int page = 1, int pageSize = 10, string? clientId = null) =>
        SendAsync<PagedResource<Resource<OrderV2Dto>>>(HttpMethod.Get, $"/api/v2/orders?page={page}&pageSize={pageSize}", clientId: clientId);

    public Task<ApiCallResult<string>> GetRawAsync(string path, Dictionary<string, string>? headers = null) =>
        SendRawAsync(HttpMethod.Get, path, body: null, headers: headers);

    public Task<ApiCallResult<Resource<OrderV2Dto>>> CreateOrderV2Async(CreateOrderV2Request request, string? idempotencyKey, string? clientId = null)
    {
        var headers = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            headers["Idempotency-Key"] = idempotencyKey.Trim();
        }

        return SendAsync<Resource<OrderV2Dto>>(HttpMethod.Post, "/api/v2/orders", request, headers, clientId);
    }

    public Task<ApiCallResult<Resource<OrderV2Dto>>> FollowHateoasLinkAsync(LinkDto link, string? clientId = null)
    {
        var method = new HttpMethod(link.Method);
        var path = Uri.TryCreate(link.Href, UriKind.Absolute, out var uri) ? uri.PathAndQuery : link.Href;
        return SendAsync<Resource<OrderV2Dto>>(method, path, clientId: clientId);
    }

    public async Task<IReadOnlyList<RateLimitBurstItem>> RunRateLimitBurstAsync(string clientId, int count)
    {
        var results = new List<RateLimitBurstItem>(count);
        for (var i = 1; i <= count; i++)
        {
            var sw = Stopwatch.StartNew();
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/orders");
            req.Headers.Add("X-Client-Id", clientId);
            using var res = await httpClient.SendAsync(req);
            sw.Stop();

            res.Headers.TryGetValues("Retry-After", out var retryValues);
            results.Add(new RateLimitBurstItem(
                i,
                (int)res.StatusCode,
                sw.ElapsedMilliseconds,
                retryValues?.FirstOrDefault()));
        }

        return results;
    }

    // --- Exercise 3: SQL Server T-SQL & DBA Lab ---

    public Task<ApiCallResult<SqlServerStatusResponse>> GetSqlStatusAsync() =>
        SendAsync<SqlServerStatusResponse>(HttpMethod.Get, "/api/v2/sql-lab/status");

    public Task<ApiCallResult<SqlSetupResponse>> SetupSqlLabAsync() =>
        SendAsync<SqlSetupResponse>(HttpMethod.Post, "/api/v2/sql-lab/setup");

    public Task<ApiCallResult<SpCreateOrderResponse>> CreateSqlOrderViaSpAsync(SpCreateOrderRequest request) =>
        SendAsync<SpCreateOrderResponse>(HttpMethod.Post, "/api/v2/sql-lab/sp/orders", request);

    public Task<ApiCallResult<SpPagedOrdersResponse>> GetSqlOrdersPagedAsync(int? customerId, string? status, int page, int pageSize)
    {
        var query = new List<string> { $"page={page}", $"pageSize={pageSize}" };
        if (customerId.HasValue) query.Add($"customerId={customerId.Value}");
        if (!string.IsNullOrWhiteSpace(status)) query.Add($"status={Uri.EscapeDataString(status)}");
        return SendAsync<SpPagedOrdersResponse>(HttpMethod.Get, $"/api/v2/sql-lab/sp/orders?{string.Join("&", query)}");
    }

    public Task<ApiCallResult<IReadOnlyList<MonthlySalesRow>>> GetMonthlySalesAsync(int topMonths = 12) =>
        SendAsync<IReadOnlyList<MonthlySalesRow>>(HttpMethod.Get, $"/api/v2/sql-lab/sp/monthly-sales?topMonths={topMonths}");

    public Task<ApiCallResult<SqlProductRow>> UpsertSqlProductAsync(UpsertProductRequest request) =>
        SendAsync<SqlProductRow>(HttpMethod.Put, "/api/v2/sql-lab/sp/products", request);

    public Task<ApiCallResult<OrderStatusAuditEntry>> UpdateSqlOrderStatusAsync(int orderId, string newStatus) =>
        SendAsync<OrderStatusAuditEntry>(HttpMethod.Post, $"/api/v2/sql-lab/triggers/orders/{orderId}/status", new UpdateSqlOrderStatusRequest(newStatus));

    public Task<ApiCallResult<SoftDeleteCustomerResponse>> SoftDeleteSqlCustomerAsync(int customerId) =>
        SendAsync<SoftDeleteCustomerResponse>(HttpMethod.Delete, $"/api/v2/sql-lab/triggers/customers/{customerId}");

    public Task<ApiCallResult<TriggerAuditsResponse>> GetTriggerAuditsAsync(int top = 15) =>
        SendAsync<TriggerAuditsResponse>(HttpMethod.Get, $"/api/v2/sql-lab/triggers/audits?top={top}");

    public Task<ApiCallResult<IndexBenchmarkResponse>> RunIndexBenchmarkAsync(int customerId = 42, string status = "Shipped") =>
        SendAsync<IndexBenchmarkResponse>(HttpMethod.Get, $"/api/v2/sql-lab/indexes/benchmark?customerId={customerId}&status={Uri.EscapeDataString(status)}");

    public Task<ApiCallResult<DbaDiagnosticsResponse>> GetDbaDiagnosticsAsync() =>
        SendAsync<DbaDiagnosticsResponse>(HttpMethod.Get, "/api/v2/sql-lab/dba/diagnostics");

    public Task<ApiCallResult<DbaMaintenanceResponse>> RunDbaMaintenanceAsync(bool includeBackup = true) =>
        SendAsync<DbaMaintenanceResponse>(HttpMethod.Post, $"/api/v2/sql-lab/dba/maintenance?includeBackup={includeBackup.ToString().ToLowerInvariant()}");

    // --- Core HTTP Helpers ---

    private async Task<ApiCallResult<T>> SendAsync<T>(
        HttpMethod method,
        string path,
        object? body = null,
        Dictionary<string, string>? headers = null,
        string? clientId = null)
    {
        var raw = await SendRawAsync(method, path, body, headers, clientId);
        T? data = default;

        if (raw.IsSuccess && !string.IsNullOrWhiteSpace(raw.RawBody))
        {
            try
            {
                data = JsonSerializer.Deserialize<T>(raw.RawBody, JsonOptions);
            }
            catch
            {
                // Leave data null; RawBody still available for inspection
            }
        }

        return new ApiCallResult<T>(raw.StatusCode, raw.IsSuccess, raw.ElapsedMs, data, raw.RawBody, raw.Headers);
    }

    private async Task<ApiCallResult<string>> SendRawAsync(
        HttpMethod method,
        string path,
        object? body = null,
        Dictionary<string, string>? headers = null,
        string? clientId = null)
    {
        var sw = Stopwatch.StartNew();
        using var req = new HttpRequestMessage(method, path);

        req.Headers.Add("X-Client-Id", string.IsNullOrWhiteSpace(clientId) ? "web-ui-tester" : clientId);

        if (headers is not null)
        {
            foreach (var kv in headers)
            {
                req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
            }
        }

        if (body is not null)
        {
            var json = JsonSerializer.Serialize(body, JsonOptions);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var res = await httpClient.SendAsync(req);
        var rawText = await res.Content.ReadAsStringAsync();
        sw.Stop();

        var prettyText = FormatJsonIfPossible(rawText);
        var responseHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in res.Headers)
        {
            responseHeaders[h.Key] = string.Join(", ", h.Value);
        }

        foreach (var h in res.Content.Headers)
        {
            responseHeaders[h.Key] = string.Join(", ", h.Value);
        }

        return new ApiCallResult<string>(
            (int)res.StatusCode,
            res.IsSuccessStatusCode,
            sw.ElapsedMilliseconds,
            prettyText,
            prettyText,
            responseHeaders);
    }

    private static string FormatJsonIfPossible(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return raw;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return JsonSerializer.Serialize(doc.RootElement, JsonOptions);
        }
        catch
        {
            return raw;
        }
    }
}
