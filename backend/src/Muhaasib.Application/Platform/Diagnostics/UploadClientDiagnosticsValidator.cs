using System.Text.Json;
using FluentValidation;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Diagnostics;

public sealed class UploadClientDiagnosticsValidator : AbstractValidator<UploadClientDiagnosticsCommand>
{
    public UploadClientDiagnosticsValidator()
    {
        RuleFor(x => x.Reports)
            .NotEmpty()
            .WithMessage("At least one diagnostic report is required.")
            .Must(r => r.Count <= 100)
            .WithMessage("At most 100 diagnostic reports may be uploaded in a single batch.");

        RuleForEach(x => x.Reports)
            .NotNull()
            .WithMessage("Each diagnostic report must not be null.");

        RuleForEach(x => x.Reports).ChildRules(item =>
        {
            item.RuleFor(r => r.Severity)
                .NotEmpty()
                .Must(NoNullChar).WithMessage("Severity must not contain NUL characters.")
                .Must(s => DiagnosticSeverity.All.Contains(s.Trim()))
                .WithMessage("Severity must be one of Warning, Error, Critical, or Fatal.");

            item.RuleFor(r => r.Category)
                .NotEmpty()
                .MaximumLength(64)
                .Must(NoNullChar).WithMessage("Category must not contain NUL characters.");

            item.RuleFor(r => r.Module)
                .NotEmpty()
                .MaximumLength(64)
                .Must(NoNullChar).WithMessage("Module must not contain NUL characters.");

            item.RuleFor(r => r.Message)
                .NotEmpty()
                .MaximumLength(2000)
                .Must(NoNullChar).WithMessage("Message must not contain NUL characters.");

            item.RuleFor(r => r.Action)
                .MaximumLength(128)
                .Must(NoNullChar).WithMessage("Action must not contain NUL characters.");

            item.RuleFor(r => r.AppVersion)
                .MaximumLength(64)
                .Must(NoNullChar).WithMessage("AppVersion must not contain NUL characters.");

            item.RuleFor(r => r.ErrorCode)
                .MaximumLength(128)
                .Must(NoNullChar).WithMessage("ErrorCode must not contain NUL characters.");

            item.RuleFor(r => r.StackTrace)
                .MaximumLength(8000)
                .Must(NoNullChar).WithMessage("StackTrace must not contain NUL characters.");

            item.RuleFor(r => r.OperationId)
                .MaximumLength(128)
                .Must(NoNullChar).WithMessage("OperationId must not contain NUL characters.");

            item.RuleFor(r => r.CorrelationId)
                .MaximumLength(64)
                .Must(NoNullChar).WithMessage("CorrelationId must not contain NUL characters.");

            item.RuleFor(r => r.SyncState)
                .MaximumLength(32)
                .Must(NoNullChar).WithMessage("SyncState must not contain NUL characters.");

            item.RuleFor(r => r.RetryCount)
                .GreaterThanOrEqualTo(0)
                .When(r => r.RetryCount.HasValue);

            item.RuleFor(r => r.MetadataJson)
                .Must(BeValidSafeJson)
                .When(r => !string.IsNullOrWhiteSpace(r.MetadataJson))
                .WithMessage("MetadataJson must be valid JSON without NUL characters.");
        });
    }

    private static bool NoNullChar(string? value) => value is null || !value.Contains('\0');

    private static bool BeValidSafeJson(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return true;

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            return !ContainsNullChar(doc.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    private static bool ContainsNullChar(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    if (prop.Name.Contains('\0') || ContainsNullChar(prop.Value))
                        return true;
                }
                return false;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (ContainsNullChar(item))
                        return true;
                }
                return false;

            case JsonValueKind.String:
                return (element.GetString() ?? string.Empty).Contains('\0');

            default:
                return false;
        }
    }
}
