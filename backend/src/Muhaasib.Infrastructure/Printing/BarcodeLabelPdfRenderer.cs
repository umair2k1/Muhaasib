using System.Globalization;
using System.Text;
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Domain.Catalog;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Muhaasib.Infrastructure.Printing;

public class BarcodeLabelPdfRenderer : IBarcodeLabelPdfRenderer
{
    public byte[] Render(BarcodeLabelPdfDto dto)
    {
        var modules = InternalBarcodeGenerator.EncodeCode128B(dto.Barcode);
        var barcodeSvg = BuildCode128Svg(modules);
        var qty = Math.Clamp(dto.Quantity, 1, 100);
        var title = string.Equals(dto.VariantName, "Default", StringComparison.OrdinalIgnoreCase)
            ? dto.ProductName
            : $"{dto.ProductName} ({dto.VariantName})";

        var document = Document.Create(container =>
        {
            for (var i = 0; i < qty; i++)
            {
                container.Page(page =>
                {
                    // Standard 50mm x 25mm thermal barcode label (approx 141.7pt x 70.9pt)
                    page.Size(new PageSize(50, 25, Unit.Millimetre));
                    page.MarginHorizontal(2.5f, Unit.Millimetre);
                    page.MarginVertical(1.5f, Unit.Millimetre);
                    page.DefaultTextStyle(x => x.FontSize(6.5f).FontColor("#000000"));

                    page.Content().Column(col =>
                    {
                        col.Spacing(0.8f);

                        col.Item().Row(row =>
                        {
                            row.RelativeItem().Text(dto.ShopName)
                                .FontSize(5.5f)
                                .Bold()
                                .ClampLines(1);
                            row.AutoItem().Text($"Rs. {dto.SellPrice.ToString("0.00", CultureInfo.InvariantCulture)}")
                                .FontSize(6.5f)
                                .Bold();
                        });

                        col.Item().Text(title)
                            .FontSize(6f)
                            .ClampLines(1);

                        col.Item().Height(22).Svg(barcodeSvg).FitArea();

                        col.Item().AlignCenter().Text(dto.Barcode)
                            .FontSize(6.5f)
                            .Bold();
                    });
                });
            }
        });

        return document.GeneratePdf();
    }

    private static string BuildCode128Svg(bool[] modules)
    {
        const int quietZone = 6;
        var totalWidth = modules.Length + (quietZone * 2);
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{totalWidth}\" height=\"32\" viewBox=\"0 0 {totalWidth} 32\" preserveAspectRatio=\"none\">");
        sb.Append($"<rect x=\"0\" y=\"0\" width=\"{totalWidth}\" height=\"32\" fill=\"#FFFFFF\"/>");

        var idx = 0;
        while (idx < modules.Length)
        {
            if (!modules[idx])
            {
                idx++;
                continue;
            }

            var runStart = idx;
            while (idx < modules.Length && modules[idx])
                idx++;

            var runWidth = idx - runStart;
            sb.Append($"<rect x=\"{quietZone + runStart}\" y=\"0\" width=\"{runWidth}\" height=\"32\" fill=\"#000000\"/>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }
}
