using System.Text;
using FluentAssertions;
using QuestPDF.Infrastructure;
using Muhaasib.Infrastructure.Printing;

namespace Muhaasib.IntegrationTests.Printing;

public class SupplierReturnPdfTests
{
    static SupplierReturnPdfTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Fact]
    public void SupplierReturnPdfRenderer_MultipleLinesWithImeis_RendersValidPdf()
    {
        // (b) SupplierReturnPdfRenderer renders successfully with multiple lines including IMEI-bearing ones
        var renderer = new SupplierReturnPdfRenderer();
        var dto = new SupplierReturnPdfDto(
            ShopName: "Mega Electronics",
            ReturnNumber: "RET-2026-0015",
            ReturnDate: DateOnly.FromDateTime(DateTime.UtcNow),
            SupplierName: "Global Tech Distributors Ltd",
            SupplierPhone: "9988776655",
            SupplierAddress: "Sector 18, Electronic City",
            Lines: new List<SupplierReturnLineDto>
            {
                new(
                    ItemName: "Defective Smartphone X100",
                    Qty: 2,
                    ReturnRate: 25000m,
                    LineTotal: 50000m,
                    ImeiNumbers: new[] { "351122334455667", "351122334455668" }
                ),
                new(
                    ItemName: "Faulty USB-C Hub 7-in-1",
                    Qty: 5,
                    ReturnRate: 1200m,
                    LineTotal: 6000m,
                    ImeiNumbers: null
                ),
                new(
                    ItemName: "Damaged Earbuds Wireless",
                    Qty: 3,
                    ReturnRate: 3000m,
                    LineTotal: 9000m,
                    ImeiNumbers: new[] { "EB-101", "EB-102", "EB-103" }
                )
            },
            TotalAmount: 65000m,
            SettlementType: "CreditNote",
            Reason: "Batch manufacturing defect on screen assembly"
        );

        var bytes = renderer.Render(dto);

        bytes.Should().NotBeNull();
        bytes.Length.Should().BeGreaterThan(100);
        var magic = Encoding.ASCII.GetString(bytes[..4]);
        magic.Should().Be("%PDF");
    }
}
