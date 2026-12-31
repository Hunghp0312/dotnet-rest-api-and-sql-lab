using System.Text.Json;
using System.Threading.RateLimiting;
using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OrderService.Api.Middleware;
using OrderService.Api.Services;
using OrderService.Api.Swagger;
using OrderService.Business.Services;
using OrderService.Business.Validation;
using OrderService.DataAccess.Options;
using OrderService.DataAccess.Repositories;
using OrderService.Domain.Interfaces;
using Swashbuckle.AspNetCore.SwaggerGen;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

// --- N-Layer Dependency Injection Wiring ---
// 1. Data Access Layer (DAL)
var sqlScriptsDir = new[]
{
    Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "scripts")),
    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "scripts")),
    Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "..", "03-sql-server-tsql-dba", "scripts"))
}.FirstOrDefault(Directory.Exists) ?? Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "..", "scripts"));

builder.Services.AddSingleton(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    return new SqlLabConnectionOptions
    {
        ConnectionString = config.GetConnectionString("ShopLabSql")
            ?? "Server=localhost;Database=master;Trusted_Connection=True;",
        TargetDatabase = "ShopLabDb",
        ScriptsDirectory = sqlScriptsDir
    };
});
builder.Services.AddSingleton<IOrderRepository, InMemoryOrderRepository>();
builder.Services.AddSingleton<IIdempotencyStore, InMemoryIdempotencyStore>();
builder.Services.AddScoped<ISqlLabRepository, SqlLabRepository>();

// 2. Business Logic Layer (BLL)
builder.Services.AddScoped<IOrderService, OrderBusinessService>();
builder.Services.AddScoped<ISqlLabService>(sp =>
    new SqlLabBusinessService(
        sp.GetRequiredService<ISqlLabRepository>(),
        sp.GetRequiredService<SqlLabConnectionOptions>().ScriptsDirectory ?? sqlScriptsDir));
builder.Services.AddValidatorsFromAssemblyContaining<CreateOrderV1RequestValidator>();

// 3. Presentation Layer helpers
builder.Services.AddSingleton<HateoasLinkBuilder>();

// API Versioning: supports URL segment (/api/v1/orders), Header (X-Api-Version), and Query (?api-version=)
builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
    options.ApiVersionReader = ApiVersionReader.Combine(
        new UrlSegmentApiVersionReader(),
        new HeaderApiVersionReader("X-Api-Version"),
        new QueryStringApiVersionReader("api-version"));
})
.AddMvc()
.AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

// Rate Limiting: partitioned per client (X-Client-Id header or remote IP)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        var config = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var limit = config.GetValue("RateLimiting:PermitLimit", 20);
        var windowSec = config.GetValue("RateLimiting:WindowSeconds", 60);

        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
        }
        else
        {
            context.HttpContext.Response.Headers.RetryAfter = windowSec.ToString();
        }

        context.HttpContext.Response.ContentType = "application/problem+json";
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Rate Limit Exceeded",
            Detail = $"Maximum of {limit} requests per {windowSec}s exceeded. Please retry later.",
            Instance = context.HttpContext.Request.Path
        };
        await context.HttpContext.Response.WriteAsync(JsonSerializer.Serialize(problem), cancellationToken);
    };

    options.AddPolicy("api-fixed", httpContext =>
    {
        var config = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var limit = config.GetValue("RateLimiting:PermitLimit", 20);
        var windowSec = config.GetValue("RateLimiting:WindowSeconds", 60);

        var partitionKey = httpContext.Request.Headers["X-Client-Id"].FirstOrDefault()
                           ?? httpContext.Connection.RemoteIpAddress?.ToString()
                           ?? "anonymous";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromSeconds(windowSec),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });
});

// Swagger / OpenAPI contract generation per version
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddTransient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerOptions>();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseExceptionHandler();

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    var provider = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();
    foreach (var description in provider.ApiVersionDescriptions)
    {
        options.SwaggerEndpoint($"/swagger/{description.GroupName}/swagger.json", $"Order API {description.GroupName.ToUpperInvariant()}");
    }
});

app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<IdempotencyMiddleware>();

app.MapControllers();

// Expose static JSON Schema files for contract consumers
app.MapGet("/schemas/{name}", async (string name, IWebHostEnvironment env) =>
{
    if (name.Contains("..") || name.Contains('/') || name.Contains('\\'))
        return Results.BadRequest();

    var filePath = Path.Combine(env.ContentRootPath, "Schemas", name);
    if (!File.Exists(filePath))
        return Results.NotFound();

    return Results.Text(await File.ReadAllTextAsync(filePath), "application/schema+json");
});

app.Run();

// Expose Program class for WebApplicationFactory<Program> integration tests
public partial class Program { }
