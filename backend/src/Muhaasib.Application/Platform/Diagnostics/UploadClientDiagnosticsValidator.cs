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

        RuleForEach(x => x.Reports).ChildRules(item =>
        {
            item.RuleFor(r => r.Severity)
                .NotEmpty()
                .Must(s => DiagnosticSeverity.All.Contains(s.Trim()))
                .WithMessage("Severity must be one of Warning, Error, Critical, or Fatal.");

            item.RuleFor(r => r.Category)
                .NotEmpty()
                .MaximumLength(64);

            item.RuleFor(r => r.Module)
                .NotEmpty()
                .MaximumLength(64);

            item.RuleFor(r => r.Message)
                .NotEmpty()
                .MaximumLength(2000);

            item.RuleFor(r => r.Action)
                .MaximumLength(128);

            item.RuleFor(r => r.AppVersion)
                .MaximumLength(64);

            item.RuleFor(r => r.ErrorCode)
                .MaximumLength(128);

            item.RuleFor(r => r.StackTrace)
                .MaximumLength(8000);

            item.RuleFor(r => r.OperationId)
                .MaximumLength(128);

            item.RuleFor(r => r.CorrelationId)
                .MaximumLength(64);

            item.RuleFor(r => r.SyncState)
                .MaximumLength(32);

            item.RuleFor(r => r.RetryCount)
                .GreaterThanOrEqualTo(0)
                .When(r => r.RetryCount.HasValue);

            item.RuleFor(r => r.MetadataJson)
                .Must(BeValidSafeJson)
                .When(r => !string.IsNullOrWhiteSpace(r.MetadataJson))
                .WithMessage("MetadataJson must be valid JSON without NUL characters.");
        });
    }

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
