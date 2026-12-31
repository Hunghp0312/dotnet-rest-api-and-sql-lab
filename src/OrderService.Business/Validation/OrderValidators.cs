using FluentValidation;
using OrderService.Domain.Models;

namespace OrderService.Business.Validation;

public sealed class OrderItemValidator : AbstractValidator<OrderItemDto>
{
    public OrderItemValidator()
    {
        RuleFor(x => x.Sku)
            .NotEmpty()
            .Matches(@"^[A-Z]{3}-\d{4}$")
            .WithMessage("SKU must follow pattern AAA-0000 (e.g. KBD-1001).");

        RuleFor(x => x.ProductName)
            .NotEmpty()
            .Length(2, 100);

        RuleFor(x => x.Quantity)
            .InclusiveBetween(1, 100);

        RuleFor(x => x.UnitPrice)
            .GreaterThan(0m)
            .LessThanOrEqualTo(100_000m);
    }
}

public sealed class CreateOrderV1RequestValidator : AbstractValidator<CreateOrderV1Request>
{
    public CreateOrderV1RequestValidator()
    {
        RuleFor(x => x.CustomerEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(254);

        RuleFor(x => x.Items)
            .NotNull()
            .NotEmpty().WithMessage("Order must contain at least one item.")
            .Must(items => items is null || items.Count <= 25)
            .WithMessage("Order cannot exceed 25 line items.");

        RuleForEach(x => x.Items).SetValidator(new OrderItemValidator());
    }
}

public sealed class CreateOrderV2RequestValidator : AbstractValidator<CreateOrderV2Request>
{
    private static readonly HashSet<string> SupportedCurrencies = ["USD", "EUR", "GBP", "JPY", "VND"];

    public CreateOrderV2RequestValidator()
    {
        RuleFor(x => x.CustomerEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(254);

        RuleFor(x => x.Currency)
            .NotEmpty()
            .Must(c => SupportedCurrencies.Contains(c.ToUpperInvariant()))
            .WithMessage($"Currency must be one of: {string.Join(", ", SupportedCurrencies)}.");

        RuleFor(x => x.ShippingAddress)
            .NotEmpty()
            .Length(10, 300);

        RuleFor(x => x.Items)
            .NotNull()
            .NotEmpty().WithMessage("Order must contain at least one item.")
            .Must(items => items is null || items.Count <= 25)
            .WithMessage("Order cannot exceed 25 line items.");

        RuleForEach(x => x.Items).SetValidator(new OrderItemValidator());
    }
}
