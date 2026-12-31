using Asp.Versioning.ApiExplorer;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace OrderService.Api.Swagger;

public sealed class ConfigureSwaggerOptions(IApiVersionDescriptionProvider provider) : IConfigureOptions<SwaggerGenOptions>
{
    public void Configure(SwaggerGenOptions options)
    {
        foreach (var description in provider.ApiVersionDescriptions)
        {
            options.SwaggerDoc(description.GroupName, new OpenApiInfo
            {
                Title = "Order Fulfillment REST API",
                Version = description.ApiVersion.ToString(),
                Description = description.IsDeprecated
                    ? "This API version has been deprecated. Please migrate to v2."
                    : "RESTful Order Service demonstrating HATEOAS, API Versioning, Rate Limiting, Idempotency Keys, and Schema Validation."
            });
        }

        options.OperationFilter<IdempotencyHeaderOperationFilter>();

        var xmlPath = Path.Combine(AppContext.BaseDirectory, $"{typeof(ConfigureSwaggerOptions).Assembly.GetName().Name}.xml");
        if (File.Exists(xmlPath))
        {
            options.IncludeXmlComments(xmlPath);
        }
    }
}

public sealed class IdempotencyHeaderOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var attr = context.MethodInfo.GetCustomAttributes(typeof(Middleware.IdempotentAttribute), false)
            .OfType<Middleware.IdempotentAttribute>()
            .FirstOrDefault();

        if (attr is null) return;

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = Middleware.IdempotencyMiddleware.HeaderName,
            In = ParameterLocation.Header,
            Required = attr.Required,
            Description = "Unique key (e.g., UUID) guaranteeing safe retries without duplicate side effects.",
            Schema = new OpenApiSchema { Type = "string", MaxLength = 128 }
        });
    }
}
