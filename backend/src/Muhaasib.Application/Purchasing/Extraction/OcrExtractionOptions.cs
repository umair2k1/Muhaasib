using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Purchasing.Extraction;

public sealed class OcrExtractionOptions
{
    public const string SectionName = "OcrExtraction";

    /// <summary>
    /// Host-level kill-switch for the optional §21 OCR/AI invoice extraction module.
    /// Defaults to false so core deployments run with the module disabled unless explicitly enabled.
    /// </summary>
    public bool Enabled { get; set; }
}

public interface IInvoiceOcrModuleGate
{
    Task<bool> IsEnabledAsync(CancellationToken ct = default);
    Task EnsureEnabledAsync(CancellationToken ct = default);
}

public sealed class InvoiceOcrModuleGate : IInvoiceOcrModuleGate
{
    public const string TenantFeatureKey = "ocr_invoice_extraction";

    private readonly OcrExtractionOptions _options;
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public InvoiceOcrModuleGate(
        IOptions<OcrExtractionOptions> options,
        IAppDbContext db,
        IAccessScope scope)
    {
        _options = options.Value;
        _db = db;
        _scope = scope;
    }

    public async Task<bool> IsEnabledAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled)
            return false;

        if (_scope.TenantId == Guid.Empty)
            return true;

        var featuresJson = await _db.Set<Tenant>()
            .AsNoTracking()
            .Where(t => t.Id == _scope.TenantId)
            .Select(t => t.FeaturesJson)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(featuresJson))
            return true;

        try
        {
            using var doc = JsonDocument.Parse(featuresJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            if (doc.RootElement.TryGetProperty(TenantFeatureKey, out var prop))
            {
                return prop.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => false
                };
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task EnsureEnabledAsync(CancellationToken ct = default)
    {
        if (!await IsEnabledAsync(ct))
        {
            throw new DomainException(
                "module_disabled",
                "The optional OCR/AI invoice extraction module is disabled.");
        }
    }
}
