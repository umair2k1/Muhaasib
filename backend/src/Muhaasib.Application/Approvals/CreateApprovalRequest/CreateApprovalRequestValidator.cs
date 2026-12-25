using System.Text.Json;
using FluentValidation;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;

namespace Muhaasib.Application.Approvals.CreateApprovalRequest;

public class CreateApprovalRequestValidator : AbstractValidator<CreateApprovalRequestCommand>
{
    private const decimal MaxNumeric18Scale2 = 9_999_999_999_999_999.99m;

    public CreateApprovalRequestValidator()
    {
        RuleFor(x => x.OperationType).NotEmpty().MaximumLength(80);
        RuleFor(x => x.EntityType).NotEmpty().MaximumLength(80);
        RuleFor(x => x.EntityId).MaximumLength(100);
        RuleFor(x => x.RequestedValue)
            .Must(BeWithinNumeric18Scale2)
            .WithMessage("RequestedValue exceeds the supported numeric(18,2) range.");
        RuleFor(x => x.RequestedValue)
            .NotNull()
            .GreaterThanOrEqualTo(0m)
            .When(x =>
            {
                var op = x.OperationType?.Trim();
                return op == ApprovalOperationTypes.BelowMspSale || op == ApprovalOperationTypes.ExcessDiscount;
            })
            .WithMessage("RequestedValue is required and must be non-negative for BelowMspSale and ExcessDiscount approvals.");
        RuleFor(x => x.RequestedValue)
            .NotNull()
            .GreaterThan(0m)
            .When(x =>
            {
                var op = x.OperationType?.Trim();
                return op == ApprovalOperationTypes.ExpenseThreshold
                    || op == ApprovalOperationTypes.SupplierPaymentThreshold
                    || op == ApprovalOperationTypes.NoBillReturn;
            })
            .WithMessage("RequestedValue is required and must be greater than zero for ExpenseThreshold, SupplierPaymentThreshold, and NoBillReturn approvals.");
        RuleFor(x => x.EntityType)
            .Must(et => string.Equals(et?.Trim(), "Expense", StringComparison.OrdinalIgnoreCase))
            .When(x => string.Equals(x.OperationType?.Trim(), ApprovalOperationTypes.ExpenseThreshold, StringComparison.Ordinal))
            .WithMessage("EntityType must be 'Expense' for ExpenseThreshold approval requests.");
        RuleFor(x => x.EntityType)
            .Must(et => string.Equals(et?.Trim(), "Supplier", StringComparison.OrdinalIgnoreCase))
            .When(x => string.Equals(x.OperationType?.Trim(), ApprovalOperationTypes.SupplierPaymentThreshold, StringComparison.Ordinal))
            .WithMessage("EntityType must be 'Supplier' for SupplierPaymentThreshold approval requests.");
        RuleFor(x => x.EntityId)
            .Must(id => string.IsNullOrWhiteSpace(id) || (Guid.TryParse(id.Trim(), out var parsed) && parsed != Guid.Empty))
            .When(x => string.Equals(x.OperationType?.Trim(), ApprovalOperationTypes.SupplierPaymentThreshold, StringComparison.Ordinal))
            .WithMessage("EntityId must be a valid non-empty supplier GUID when provided for SupplierPaymentThreshold approval requests.");
        RuleFor(x => x.BaselineValue)
            .Must(BeWithinNumeric18Scale2)
            .WithMessage("BaselineValue exceeds the supported numeric(18,2) range.");
        RuleFor(x => x.RequestReason).MaximumLength(500);
        RuleFor(x => x.MetadataJson)
            .MaximumLength(4000)
            .Must(BeValidJsonOrEmpty)
            .WithMessage("MetadataJson must be valid JSON.");
    }

    private static bool BeWithinNumeric18Scale2(decimal? value)
    {
        if (!value.HasValue) return true;
        var rounded = Money.Round2(value.Value);
        return Math.Abs(rounded) <= MaxNumeric18Scale2;
    }

    private static bool BeValidJsonOrEmpty(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return true;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return !ContainsNulCharacter(doc.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool ContainsNulCharacter(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    if (prop.Name.Contains('\0') || ContainsNulCharacter(prop.Value))
                        return true;
                }
                return false;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (ContainsNulCharacter(item))
                        return true;
                }
                return false;
            case JsonValueKind.String:
                return element.GetString()?.Contains('\0') == true;
            default:
                return false;
        }
    }
}
