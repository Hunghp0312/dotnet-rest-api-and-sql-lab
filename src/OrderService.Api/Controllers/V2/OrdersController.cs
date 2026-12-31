using Asp.Versioning;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OrderService.Api.Middleware;
using OrderService.Api.Services;
using OrderService.Domain.Entities;
using OrderService.Domain.Interfaces;
using OrderService.Domain.Models;

namespace OrderService.Api.Controllers.V2;

[ApiController]
[ApiVersion("2.0")]
[Route("api/v{version:apiVersion}/orders")]
[Route("api/orders")]
[EnableRateLimiting("api-fixed")]
[Produces("application/json")]
public sealed class OrdersController(
    IOrderService orderService,
    HateoasLinkBuilder linkBuilder,
    IValidator<CreateOrderV2Request> validator) : ControllerBase
{
    /// <summary>Lists orders with enriched V2 contract (currency, tax breakdown, shipping address, tracking) and HATEOAS links.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResource<Resource<OrderV2Dto>>), StatusCodes.Status200OK)]
    public ActionResult<PagedResource<Resource<OrderV2Dto>>> GetAll([FromQuery] int page = 1, [FromQuery] int pageSize = 10)
    {
        var paged = orderService.GetPaged(page, pageSize);
        var resources = paged.Orders.Select(ToResource).ToList();
        var links = linkBuilder.BuildCollectionLinks(Request, "v2", paged.Page, paged.PageSize, paged.TotalPages);

        return Ok(new PagedResource<Resource<OrderV2Dto>>(resources, paged.Page, paged.PageSize, paged.TotalCount, paged.TotalPages, links));
    }

    /// <summary>Retrieves a single order by ID using the enriched V2 schema.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(Resource<OrderV2Dto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public ActionResult<Resource<OrderV2Dto>> GetById(Guid id)
    {
        var order = orderService.GetById(id);
        if (order is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Order Not Found",
                Detail = $"No order found with ID '{id}'."
            });
        }

        return Ok(ToResource(order));
    }

    /// <summary>Creates a new V2 order requiring Currency, ShippingAddress, Idempotency-Key header, and schema validation.</summary>
    [HttpPost]
    [Idempotent(required: true)]
    [ProducesResponseType(typeof(Resource<OrderV2Dto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<Resource<OrderV2Dto>>> Create([FromBody] CreateOrderV2Request request, CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return ValidationProblem(new ValidationProblemDetails(validation.ToDictionary())
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Schema Validation Failed"
            });
        }

        var entity = orderService.CreateV2(request);
        return CreatedAtAction(nameof(GetById), new { id = entity.Id, version = "2" }, ToResource(entity));
    }

    /// <summary>Confirms a Pending order (HATEOAS state transition, v2).</summary>
    [HttpPost("{id:guid}/confirm")]
    [Idempotent(required: false)]
    [ProducesResponseType(typeof(Resource<OrderV2Dto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public ActionResult<Resource<OrderV2Dto>> Confirm(Guid id) =>
        ToTransitionActionResult(orderService.Confirm(id));

    /// <summary>Ships a Confirmed order and assigns a tracking number (HATEOAS state transition, v2).</summary>
    [HttpPost("{id:guid}/ship")]
    [Idempotent(required: false)]
    [ProducesResponseType(typeof(Resource<OrderV2Dto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public ActionResult<Resource<OrderV2Dto>> Ship(Guid id) =>
        ToTransitionActionResult(orderService.Ship(id));

    /// <summary>Cancels a Pending or Confirmed order (HATEOAS state transition, v2).</summary>
    [HttpPost("{id:guid}/cancel")]
    [Idempotent(required: false)]
    [ProducesResponseType(typeof(Resource<OrderV2Dto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public ActionResult<Resource<OrderV2Dto>> Cancel(Guid id) =>
        ToTransitionActionResult(orderService.Cancel(id));

    private ActionResult<Resource<OrderV2Dto>> ToTransitionActionResult(OrderTransitionResult result)
    {
        if (result.Succeeded)
        {
            return Ok(ToResource(result.Order!));
        }

        if (result.NotFound)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Order Not Found",
                Detail = result.Error
            });
        }

        return Conflict(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Invalid Order State Transition",
            Detail = result.Error
        });
    }

    private Resource<OrderV2Dto> ToResource(OrderEntity order) =>
        new(orderService.MapToV2Dto(order), linkBuilder.BuildOrderLinks(Request, order, "v2"));
}
