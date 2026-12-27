using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Muhaasib.Application.Purchasing.Extraction;

namespace Muhaasib.Api.Modules;

/// <summary>
/// Isolated DI registration for the optional §21 OCR/AI invoice extraction module.
/// Disabling via <c>OcrExtraction:Enabled=false</c> or removing this registration leaves
/// all core billing, inventory, purchasing, and accounting flows unaffected.
/// </summary>
public static class InvoiceOcrModuleExtensions
{
    public static IServiceCollection AddInvoiceOcrModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<OcrExtractionOptions>(
            configuration.GetSection(OcrExtractionOptions.SectionName));
        services.AddScoped<IInvoiceOcrModuleGate, InvoiceOcrModuleGate>();
        return services;
    }
}
