using OrderService.Domain.Entities;
using OrderService.Domain.Models;

namespace OrderService.Api.Services;

/// <summary>
/// Presentation-layer helper that builds HATEOAS hypermedia links dynamically based on the order's lifecycle state.
/// </summary>
public sealed class HateoasLinkBuilder
{
    public IReadOnlyList<LinkDto> BuildOrderLinks(HttpRequest request, OrderEntity order, string apiVersion)
    {
        var baseUrl = $"{request.Scheme}://{request.Host}/api/{apiVersion}/orders";
        var selfUrl = $"{baseUrl}/{order.Id}";

        var links = new List<LinkDto>
        {
            new(selfUrl, "self", HttpMethods.Get),
            new(baseUrl, "collection", HttpMethods.Get)
        };

        switch (order.Status)
        {
            case OrderStatus.Pending:
                links.Add(new($"{selfUrl}/confirm", "confirm", HttpMethods.Post));
                links.Add(new($"{selfUrl}/cancel", "cancel", HttpMethods.Post));
                break;

            case OrderStatus.Confirmed:
                links.Add(new($"{selfUrl}/ship", "ship", HttpMethods.Post));
                links.Add(new($"{selfUrl}/cancel", "cancel", HttpMethods.Post));
                break;

            case OrderStatus.Shipped:
            case OrderStatus.Cancelled:
                // Terminal states expose no further state-transition links
                break;
        }

        return links;
    }

    public IReadOnlyList<LinkDto> BuildCollectionLinks(HttpRequest request, string apiVersion, int page, int pageSize, int totalPages)
    {
        var baseUrl = $"{request.Scheme}://{request.Host}/api/{apiVersion}/orders";
        var links = new List<LinkDto>
        {
            new($"{baseUrl}?page={page}&pageSize={pageSize}", "self", HttpMethods.Get),
            new(baseUrl, "create", HttpMethods.Post)
        };

        if (page > 1)
        {
            links.Add(new($"{baseUrl}?page={page - 1}&pageSize={pageSize}", "prev", HttpMethods.Get));
        }

        if (page < totalPages)
        {
            links.Add(new($"{baseUrl}?page={page + 1}&pageSize={pageSize}", "next", HttpMethods.Get));
        }

        return links;
    }
}
