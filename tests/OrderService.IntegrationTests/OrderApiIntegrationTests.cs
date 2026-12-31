using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using OrderService.Domain.Models;
using Xunit;

namespace OrderService.IntegrationTests;

public sealed class OrderApiIntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly WebApplicationFactory<Program> _factory;

    public OrderApiIntegrationTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                // Generous limit for functional tests (rate-limiting test uses its own tight-limit factory)
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:PermitLimit"] = "100",
                    ["RateLimiting:WindowSeconds"] = "60"
                });
            });
        });
    }

    [Fact]
    public async Task Hateoas_LifecycleTransitions_ExposeOnlyValidStateLinks()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Client-Id", $"hateoas-{Guid.NewGuid()}");

        // 1. Create Order (Pending) -> should expose self, collection, confirm, cancel (NOT ship)
        var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(new CreateOrderV2Request(
                CustomerEmail: "hateoas@example.com",
                Currency: "USD",
                ShippingAddress: "123 Hypermedia Lane, Austin, TX 78701",
                Items: [new OrderItemDto("KBD-1001", "Mechanical Keyboard", 2, 100.00m)]))
        };
        createReq.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var createRes = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var created = await createRes.Content.ReadFromJsonAsync<Resource<OrderV2Dto>>(JsonOptions);
        Assert.NotNull(created);
        Assert.Equal("Pending", created!.Data.Status);
        Assert.Equal(200.00m, created.Data.Subtotal);
        Assert.Equal(20.00m, created.Data.TaxAmount);
        Assert.Equal(220.00m, created.Data.GrandTotal);

        var pendingRels = created.Links.Select(l => l.Rel).ToHashSet();
        Assert.Contains("self", pendingRels);
        Assert.Contains("confirm", pendingRels);
        Assert.Contains("cancel", pendingRels);
        Assert.DoesNotContain("ship", pendingRels);

        // 2. Follow HATEOAS 'confirm' link -> transitions to Confirmed (now exposes ship & cancel, NOT confirm)
        var confirmLink = created.Links.Single(l => l.Rel == "confirm");
        var confirmRes = await client.PostAsync(new Uri(confirmLink.Href).PathAndQuery, null);
        Assert.Equal(HttpStatusCode.OK, confirmRes.StatusCode);

        var confirmed = await confirmRes.Content.ReadFromJsonAsync<Resource<OrderV2Dto>>(JsonOptions);
        Assert.Equal("Confirmed", confirmed!.Data.Status);
        var confirmedRels = confirmed.Links.Select(l => l.Rel).ToHashSet();
        Assert.Contains("ship", confirmedRels);
        Assert.Contains("cancel", confirmedRels);
        Assert.DoesNotContain("confirm", confirmedRels);

        // 3. Follow HATEOAS 'ship' link -> transitions to Shipped (terminal: no confirm/ship/cancel links)
        var shipLink = confirmed.Links.Single(l => l.Rel == "ship");
        var shipRes = await client.PostAsync(new Uri(shipLink.Href).PathAndQuery, null);
        Assert.Equal(HttpStatusCode.OK, shipRes.StatusCode);

        var shipped = await shipRes.Content.ReadFromJsonAsync<Resource<OrderV2Dto>>(JsonOptions);
        Assert.Equal("Shipped", shipped!.Data.Status);
        Assert.StartsWith("TRK-", shipped.Data.TrackingNumber);

        var shippedRels = shipped.Links.Select(l => l.Rel).ToHashSet();
        Assert.Contains("self", shippedRels);
        Assert.DoesNotContain("confirm", shippedRels);
        Assert.DoesNotContain("ship", shippedRels);
        Assert.DoesNotContain("cancel", shippedRels);
    }

    [Fact]
    public async Task Versioning_SupportsUrlPathAndHeaderNegotiation_AndReportsSupportedVersions()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Client-Id", $"ver-{Guid.NewGuid()}");

        // V1 via URL segment
        var v1Res = await client.GetAsync("/api/v1/orders");
        Assert.Equal(HttpStatusCode.OK, v1Res.StatusCode);
        Assert.True(v1Res.Headers.TryGetValues("api-supported-versions", out var supportedVersions));
        var versionHeader = string.Join(",", supportedVersions!);
        Assert.Contains("1.0", versionHeader);
        Assert.Contains("2.0", versionHeader);

        var v1Body = await v1Res.Content.ReadAsStringAsync();
        Assert.Contains("totalAmount", v1Body);
        Assert.DoesNotContain("grandTotal", v1Body);

        // V2 via X-Api-Version header on unversioned route /api/orders
        var v2HeaderReq = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
        v2HeaderReq.Headers.Add("X-Api-Version", "2.0");
        var v2Res = await client.SendAsync(v2HeaderReq);
        Assert.Equal(HttpStatusCode.OK, v2Res.StatusCode);

        var v2Body = await v2Res.Content.ReadAsStringAsync();
        Assert.Contains("grandTotal", v2Body);
        Assert.Contains("currency", v2Body);
        Assert.Contains("shippingAddress", v2Body);
    }

    [Fact]
    public async Task Idempotency_MissingKey_Returns400_ReplayReturnsOriginal_DifferentPayloadReturns409()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Client-Id", $"idemp-{Guid.NewGuid()}");

        var payload = new CreateOrderV1Request(
            CustomerEmail: "retry@example.com",
            Items: [new OrderItemDto("SSD-5000", "NVMe 2TB SSD", 1, 179.99m)]);

        // 1. Missing Idempotency-Key -> 400 Bad Request
        var missingKeyRes = await client.PostAsJsonAsync("/api/v1/orders", payload);
        Assert.Equal(HttpStatusCode.BadRequest, missingKeyRes.StatusCode);

        // 2. First request with Idempotency-Key -> 201 Created, X-Idempotency-Replayed: false
        var key = $"order-{Guid.NewGuid()}";
        using var firstReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(payload)
        };
        firstReq.Headers.Add("Idempotency-Key", key);

        var firstRes = await client.SendAsync(firstReq);
        Assert.Equal(HttpStatusCode.Created, firstRes.StatusCode);
        Assert.Equal("false", firstRes.Headers.GetValues("X-Idempotency-Replayed").Single());
        var firstOrder = await firstRes.Content.ReadFromJsonAsync<Resource<OrderV1Dto>>(JsonOptions);

        // 3. Duplicate request with SAME key & SAME payload -> replays exact same order ID with X-Idempotency-Replayed: true
        using var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(payload)
        };
        replayReq.Headers.Add("Idempotency-Key", key);

        var replayRes = await client.SendAsync(replayReq);
        Assert.Equal(HttpStatusCode.Created, replayRes.StatusCode);
        Assert.Equal("true", replayRes.Headers.GetValues("X-Idempotency-Replayed").Single());
        var replayedOrder = await replayRes.Content.ReadFromJsonAsync<Resource<OrderV1Dto>>(JsonOptions);
        Assert.Equal(firstOrder!.Data.Id, replayedOrder!.Data.Id);

        // 4. Same key with DIFFERENT payload -> 409 Conflict
        var differentPayload = new CreateOrderV1Request(
            CustomerEmail: "retry@example.com",
            Items: [new OrderItemDto("SSD-5000", "NVMe 2TB SSD", 5, 179.99m)]);

        using var conflictReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(differentPayload)
        };
        conflictReq.Headers.Add("Idempotency-Key", key);

        var conflictRes = await client.SendAsync(conflictReq);
        Assert.Equal(HttpStatusCode.Conflict, conflictRes.StatusCode);
    }

    [Fact]
    public async Task SchemaValidation_RejectsInvalidEmailCurrencySkuAndEmptyItems()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Client-Id", $"val-{Guid.NewGuid()}");

        var invalidPayload = new CreateOrderV2Request(
            CustomerEmail: "not-an-email",
            Currency: "ZZZ",
            ShippingAddress: "short",
            Items: [new OrderItemDto("bad-sku", "X", 0, -5m)]);

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v2/orders")
        {
            Content = JsonContent.Create(invalidPayload)
        };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);

        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("Schema Validation Failed", body);
        Assert.Contains("CustomerEmail", body);
        Assert.Contains("Currency", body);
        Assert.Contains("ShippingAddress", body);
    }

    [Fact]
    public async Task RateLimiting_Returns429WithRetryAfterHeader_WhenLimitExceeded()
    {
        using var tightFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:PermitLimit"] = "3",
                    ["RateLimiting:WindowSeconds"] = "60"
                });
            });
        });

        using var client = tightFactory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Client-Id", "throttled-client");

        // First 3 requests succeed
        for (var i = 0; i < 3; i++)
        {
            var okRes = await client.GetAsync("/api/v1/orders");
            Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);
        }

        // 4th request exceeds FixedWindow limit -> 429 Too Many Requests + Retry-After
        var limitedRes = await client.GetAsync("/api/v1/orders");
        Assert.Equal(HttpStatusCode.TooManyRequests, limitedRes.StatusCode);
        Assert.True(limitedRes.Headers.Contains("Retry-After"));
        var body = await limitedRes.Content.ReadAsStringAsync();
        Assert.Contains("Rate Limit Exceeded", body);
    }

    [Fact]
    public async Task OpenApiAndJsonSchemas_AreServedForBothVersions()
    {
        using var client = _factory.CreateClient();

        var v1Swagger = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, v1Swagger.StatusCode);
        Assert.Contains("/api/v1/orders", await v1Swagger.Content.ReadAsStringAsync());

        var v2Swagger = await client.GetAsync("/swagger/v2/swagger.json");
        Assert.Equal(HttpStatusCode.OK, v2Swagger.StatusCode);
        Assert.Contains("/api/v2/orders", await v2Swagger.Content.ReadAsStringAsync());

        var schemaV2 = await client.GetAsync("/schemas/create-order-v2.schema.json");
        Assert.Equal(HttpStatusCode.OK, schemaV2.StatusCode);
        Assert.Contains("CreateOrderV2Request", await schemaV2.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SqlLabEndpoints_AreDocumentedInV2Swagger_AndValidateInputsGracefully()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Client-Id", $"sqllab-{Guid.NewGuid()}");

        var v2Swagger = await client.GetStringAsync("/swagger/v2/swagger.json");
        Assert.Contains("/api/v2/sql-lab/status", v2Swagger);
        Assert.Contains("/api/v2/sql-lab/setup", v2Swagger);
        Assert.Contains("/api/v2/sql-lab/sp/orders", v2Swagger);
        Assert.Contains("/api/v2/sql-lab/indexes/benchmark", v2Swagger);
        Assert.Contains("/api/v2/sql-lab/dba/diagnostics", v2Swagger);

        // Invalid status should fail fast with 400 Bad Request in the Business layer before hitting SQL Server
        var invalidStatusRes = await client.PostAsJsonAsync(
            "/api/v2/sql-lab/triggers/orders/1/status",
            new UpdateSqlOrderStatusRequest("InvalidStatus"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidStatusRes.StatusCode);
        Assert.Contains("NewStatus must be one of", await invalidStatusRes.Content.ReadAsStringAsync());
    }
}
