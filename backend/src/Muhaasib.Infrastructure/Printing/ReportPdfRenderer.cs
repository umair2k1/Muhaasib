using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Reporting.BusinessLedger;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Application.Reporting.InventoryExport;
using Muhaasib.Application.Reporting.MonthlySales;
using Muhaasib.Infrastructure.Time;

namespace Muhaasib.Infrastructure.Printing;

public class ReportPdfRenderer
{
    private readonly IBusinessClock? _clock;

    public ReportPdfRenderer(IBusinessClock? clock = null)
    {
        _clock = clock;
    }

    private DateTimeOffset GeneratedLocalNow =>
        _clock?.LocalNow ?? TimeZoneInfo.ConvertTime(TimeProvider.System.GetUtcNow(), BusinessClock.IstTimeZone);

    public byte[] RenderDailySales(DailySalesReportDto dto, string? shopName = null)
    {
        var branding = new ShopBranding(string.IsNullOrWhiteSpace(shopName) ? "Muhaasib" : shopName);
        return RenderDailySales(dto, branding);
    }

    public byte[] RenderDailySales(DailySalesReportDto dto, ShopBranding? branding)
    {
        var shopName = !string.IsNullOrWhiteSpace(branding?.ShopName) ? branding.ShopName : "Muhaasib";

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(8).FontColor("#0f172a"));

                // ── Header ────────────────────────────────────────────────────────
                page.Header().Column(header =>
                {
                    header.Item().Row(row =>
                    {
                        // Left: Shop Logo & Details
                        row.RelativeItem().Row(brandRow =>
                        {
                            if (branding?.LogoBytes is not null && branding.LogoBytes.Length > 0)
                            {
                                brandRow.AutoItem().PaddingRight(10).MaxWidth(75).MaxHeight(50).Image(branding.LogoBytes).FitArea();
                            }

                            brandRow.RelativeItem().Column(col =>
                            {
                                col.Item().Text(shopName).FontSize(16).Bold().FontColor("#0f172a").LetterSpacing(0.04f);

                                if (!string.IsNullOrWhiteSpace(branding?.Address))
                                {
                                    col.Item().Text(branding.Address).FontSize(8).FontColor("#475569");
                                }

                                var contacts = new List<string>();
                                if (!string.IsNullOrWhiteSpace(branding?.Phone)) contacts.Add($"Phone: {branding.Phone}");
                                if (!string.IsNullOrWhiteSpace(branding?.Email)) contacts.Add($"Email: {branding.Email}");
                                if (contacts.Count > 0)
                                {
                                    col.Item().Text(string.Join("  |  ", contacts)).FontSize(8).FontColor("#475569");
                                }

                                if (!string.IsNullOrWhiteSpace(branding?.Gstin))
                                {
                                    col.Item().Text($"GSTIN: {branding.Gstin}").FontSize(8.5f).Bold().FontColor("#0f172a");
                                }
                            });
                        });

                        // Right: Report Title & Period
                        row.AutoItem().AlignRight().Column(metaCol =>
                        {
                            metaCol.Item().AlignRight().Text("DAILY SALES AUDIT REPORT").FontSize(13).Bold().FontColor("#0f172a");
                            metaCol.Item().AlignRight().Text($"Date: {dto.Date:dd-MMM-yyyy}").FontSize(10).Bold().FontColor("#2563eb");
                            metaCol.Item().AlignRight().Text($"Generated: {GeneratedLocalNow:dd-MMM-yyyy HH:mm} IST").FontSize(7.5f).FontColor("#64748b");
                            metaCol.Item().PaddingTop(2).AlignRight().Text($"Total Invoices: {dto.Sales.InvoiceCount}  ·  Items Sold: {dto.Sales.ItemsSold}").FontSize(8).Bold().FontColor("#475569");
                        });
                    });

                    header.Item().PaddingTop(6).PaddingBottom(8).LineHorizontal(1.5f).LineColor("#0f172a");
                });

                // ── Content ───────────────────────────────────────────────────────
                page.Content().Column(col =>
                {
                    // 1. Executive Summary: 3-Box Grid
                    col.Item().Row(gridRow =>
                    {
                        // Box 1: Inventory Valuation Snapshot
                        gridRow.RelativeItem().Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(6).Column(box =>
                        {
                            box.Item().Text("INVENTORY SNAPSHOT").FontSize(7.5f).Bold().FontColor("#0f172a");
                            box.Item().LineHorizontal(0.5f).LineColor("#e2e8f0");
                            box.Item().PaddingTop(3);

                            box.Item().Row(r => { r.RelativeItem().Text("Stock Volume:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"{dto.Inventory.TotalStockVolume} units").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Worth @ Cost:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Inventory.StockWorthAtCost:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Retail Valuation:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Inventory.RetailValuation:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r =>
                            {
                                r.RelativeItem().Text("Low Stock:").FontSize(7.5f).FontColor("#475569");
                                var color = dto.Inventory.LowStockCount > 0 ? "#b45309" : "#0f172a";
                                r.AutoItem().Text($"{dto.Inventory.LowStockCount}").FontSize(8).Bold().FontColor(color);
                            });
                            box.Item().Row(r =>
                            {
                                r.RelativeItem().Text("Out of Stock:").FontSize(7.5f).FontColor("#475569");
                                var color = dto.Inventory.OutOfStockCount > 0 ? "#dc2626" : "#0f172a";
                                r.AutoItem().Text($"{dto.Inventory.OutOfStockCount}").FontSize(8).Bold().FontColor(color);
                            });
                        });

                        gridRow.ConstantItem(8); // Spacer

                        // Box 2: Payment Breakdown
                        gridRow.RelativeItem().Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(6).Column(box =>
                        {
                            box.Item().Text("PAYMENT BREAKDOWN").FontSize(7.5f).Bold().FontColor("#0f172a");
                            box.Item().LineHorizontal(0.5f).LineColor("#e2e8f0");
                            box.Item().PaddingTop(3);

                            box.Item().Row(r => { r.RelativeItem().Text("Cash:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Payments.Cash:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("UPI / Digital:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Payments.Upi:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Debit Card:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Payments.DebitCard:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Credit Card:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Payments.CreditCard:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Other:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Payments.Other:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("TOTAL:").FontSize(8).Bold().FontColor("#0f172a"); r.AutoItem().Text($"₹{dto.Payments.Total:N2}").FontSize(8.5f).Bold().FontColor("#0f172a"); });

                            if (dto.OutstandingAmount > 0)
                            {
                                box.Item().Row(r => { r.RelativeItem().Text("Outstanding Due:").FontSize(7.5f).Bold().FontColor("#dc2626"); r.AutoItem().Text($"₹{dto.OutstandingAmount:N2}").FontSize(8).Bold().FontColor("#dc2626"); });
                            }
                        });

                        gridRow.ConstantItem(8); // Spacer

                        // Box 3: Sales & Commercial Summary
                        gridRow.RelativeItem().Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(6).Column(box =>
                        {
                            box.Item().Text("SALES PERFORMANCE").FontSize(7.5f).Bold().FontColor("#0f172a");
                            box.Item().LineHorizontal(0.5f).LineColor("#e2e8f0");
                            box.Item().PaddingTop(3);

                            box.Item().Row(r => { r.RelativeItem().Text("Total Revenue:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Sales.Revenue:N2}").FontSize(8.5f).Bold().FontColor("#2563eb"); });
                            box.Item().Row(r => { r.RelativeItem().Text("Buying Cost (COGS):").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Sales.BuyingCost:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Gross Daily Profit:").FontSize(7.5f).Bold().FontColor("#047857"); r.AutoItem().Text($"₹{dto.Sales.Profit:N2}").FontSize(8.5f).Bold().FontColor("#047857"); });
                            box.Item().Row(r => { r.RelativeItem().Text("GST Collected:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"₹{dto.Sales.GstCollected:N2}").FontSize(8).Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Invoices / Items:").FontSize(7.5f).FontColor("#475569"); r.AutoItem().Text($"{dto.Sales.InvoiceCount} inv · {dto.Sales.ItemsSold} items").FontSize(8); });
                        });
                    });

                    // 2. Sales by Category Section
                    col.Item().PaddingTop(12).Text("SALES BY PRODUCT CATEGORY").FontSize(9).Bold().FontColor("#0f172a");
                    col.Item().PaddingTop(2).Table(catTable =>
                    {
                        catTable.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(3); // Category
                            c.ConstantColumn(80); // Items Sold
                            c.ConstantColumn(120); // Revenue
                            c.ConstantColumn(80); // Share %
                        });

                        catTable.Header(h =>
                        {
                            static IContainer HeaderStyle(IContainer cell) =>
                                cell.Background("#f1f5f9").BorderBottom(1.5f).BorderColor("#64748b").PaddingVertical(3).PaddingHorizontal(4);

                            h.Cell().Element(HeaderStyle).Text("Category").FontSize(7.5f).Bold().FontColor("#334155");
                            h.Cell().Element(HeaderStyle).AlignCenter().Text("Qty Sold").FontSize(7.5f).Bold().FontColor("#334155");
                            h.Cell().Element(HeaderStyle).AlignRight().Text("Revenue (₹)").FontSize(7.5f).Bold().FontColor("#334155");
                            h.Cell().Element(HeaderStyle).AlignRight().Text("Share (%)").FontSize(7.5f).Bold().FontColor("#334155");
                        });

                        foreach (var cat in dto.ByCategory)
                        {
                            var share = dto.Sales.Revenue > 0 ? (cat.Revenue / dto.Sales.Revenue * 100).ToString("F1") + "%" : "0.0%";

                            static IContainer RowStyle(IContainer cell) =>
                                cell.BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(3).PaddingHorizontal(4);

                            catTable.Cell().Element(RowStyle).Text(cat.Category).FontSize(8).Bold().FontColor("#0f172a");
                            catTable.Cell().Element(RowStyle).AlignCenter().Text(cat.ItemsSold.ToString()).FontSize(8);
                            catTable.Cell().Element(RowStyle).AlignRight().Text($"₹{cat.Revenue:N2}").FontSize(8).Bold();
                            catTable.Cell().Element(RowStyle).AlignRight().Text(share).FontSize(8).FontColor("#475569");
                        }

                        // Total Row
                        static IContainer TotalStyle(IContainer cell) =>
                            cell.Background("#f1f5f9").BorderTop(1f).BorderColor("#64748b").PaddingVertical(4).PaddingHorizontal(4);

                        catTable.Cell().Element(TotalStyle).Text("Total").FontSize(8).Bold().FontColor("#0f172a");
                        catTable.Cell().Element(TotalStyle).AlignCenter().Text(dto.Sales.ItemsSold.ToString()).FontSize(8).Bold();
                        catTable.Cell().Element(TotalStyle).AlignRight().Text($"₹{dto.Sales.Revenue:N2}").FontSize(8.5f).Bold().FontColor("#0f172a");
                        catTable.Cell().Element(TotalStyle).AlignRight().Text("100.0%").FontSize(8).Bold().FontColor("#0f172a");
                    });

                    // 3. Itemized Sales Log Section
                    col.Item().PaddingTop(14).Row(logHeader =>
                    {
                        logHeader.RelativeItem().Text($"ITEMIZED TRANSACTION LOG ({dto.ItemizedLog.Count} records)").FontSize(9).Bold().FontColor("#0f172a");
                        logHeader.AutoItem().Text("All Phones, Accessories & Services").FontSize(7.5f).FontColor("#64748b");
                    });

                    col.Item().PaddingTop(2);

                    if (dto.ItemizedLog.Count == 0)
                    {
                        col.Item().Border(1).BorderColor("#e2e8f0").Background("#f8fafc").Padding(12).AlignCenter()
                            .Text("No sales transactions recorded on this date.").FontSize(8).Italic().FontColor("#64748b");
                    }
                    else
                    {
                        col.Item().Table(logTable =>
                        {
                            logTable.ColumnsDefinition(c =>
                            {
                                c.ConstantColumn(18);     // #
                                c.ConstantColumn(52);     // Date/Time
                                c.ConstantColumn(68);     // Invoice #
                                c.RelativeColumn(2.5f);   // Customer
                                c.RelativeColumn(3.5f);   // Item Description
                                c.ConstantColumn(24);     // Qty
                                c.ConstantColumn(52);     // Cost
                                c.ConstantColumn(55);     // Selling
                                c.ConstantColumn(52);     // Profit
                                c.ConstantColumn(42);     // Mode
                            });

                            logTable.Header(h =>
                            {
                                static IContainer HeaderStyle(IContainer cell) =>
                                    cell.Background("#f1f5f9").BorderBottom(1.5f).BorderColor("#64748b").PaddingVertical(3).PaddingHorizontal(3);

                                h.Cell().Element(HeaderStyle).AlignCenter().Text("#").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignCenter().Text("Date").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).Text("Invoice #").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).Text("Customer").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).Text("Item / IMEI").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignCenter().Text("Qty").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignRight().Text("Cost (₹)").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignRight().Text("Sell (₹)").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignRight().Text("Profit (₹)").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignCenter().Text("Mode").FontSize(7).Bold().FontColor("#334155");
                            });

                            for (int i = 0; i < dto.ItemizedLog.Count; i++)
                            {
                                var item = dto.ItemizedLog[i];
                                var profit = item.SellingValue - item.CostValue;
                                var profitColor = profit < 0 ? "#dc2626" : "#047857";

                                static IContainer RowStyle(IContainer cell) =>
                                    cell.BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(3).PaddingHorizontal(3);

                                logTable.Cell().Element(RowStyle).AlignCenter().Text((i + 1).ToString()).FontSize(7).FontColor("#64748b");
                                logTable.Cell().Element(RowStyle).AlignCenter().Text($"{item.Date:dd/MM}").FontSize(7).FontColor("#475569");
                                logTable.Cell().Element(RowStyle).Text(item.InvoiceNumber).FontSize(7.5f).Bold().FontColor("#0f172a");
                                logTable.Cell().Element(RowStyle).Text(item.CustomerName).FontSize(7.5f).FontColor("#334155");

                                logTable.Cell().Element(RowStyle).Column(ic =>
                                {
                                    ic.Item().Text(item.ItemName).FontSize(7.5f).Bold().FontColor("#0f172a");
                                    if (!string.IsNullOrWhiteSpace(item.Imei))
                                    {
                                        ic.Item().Text($"IMEI: {item.Imei}").FontSize(6.5f).Italic().FontColor("#64748b");
                                    }
                                });

                                logTable.Cell().Element(RowStyle).AlignCenter().Text(item.Qty.ToString()).FontSize(7.5f).Bold();
                                logTable.Cell().Element(RowStyle).AlignRight().Text(item.CostValue.ToString("F2")).FontSize(7.5f).FontColor("#64748b");
                                logTable.Cell().Element(RowStyle).AlignRight().Text(item.SellingValue.ToString("F2")).FontSize(7.5f).Bold();
                                logTable.Cell().Element(RowStyle).AlignRight().Text((profit >= 0 ? "+" : "") + profit.ToString("F2")).FontSize(7.5f).Bold().FontColor(profitColor);
                                logTable.Cell().Element(RowStyle).AlignCenter().Text(item.PaymentMode ?? "Cash").FontSize(7).FontColor("#475569");
                            }
                        });
                    }

                    // 4. Pending Stock Discrepancies Section (req §5.7, §14.3)
                    if (dto.PendingStockDiscrepancies is { Count: > 0 } discrepancies)
                    {
                        col.Item().PaddingTop(14).Row(discHeader =>
                        {
                            discHeader.RelativeItem().Text($"PENDING STOCK DISCREPANCIES ({discrepancies.Count} unresolved)").FontSize(9).Bold().FontColor("#b91c1c");
                            discHeader.AutoItem().Text("Requires inventory verification & authorized resolution").FontSize(7.5f).FontColor("#64748b");
                        });

                        col.Item().PaddingTop(2).Table(discTable =>
                        {
                            discTable.ColumnsDefinition(c =>
                            {
                                c.ConstantColumn(80);
                                c.RelativeColumn(3f);
                                c.ConstantColumn(55);
                                c.ConstantColumn(55);
                                c.ConstantColumn(55);
                                c.ConstantColumn(65);
                            });

                            discTable.Header(h =>
                            {
                                static IContainer DiscHeaderStyle(IContainer cell) =>
                                    cell.Background("#fef2f2").BorderBottom(1.5f).BorderColor("#dc2626").PaddingVertical(3).PaddingHorizontal(3);

                                h.Cell().Element(DiscHeaderStyle).Text("Invoice #").FontSize(7).Bold().FontColor("#991b1b");
                                h.Cell().Element(DiscHeaderStyle).Text("Item").FontSize(7).Bold().FontColor("#991b1b");
                                h.Cell().Element(DiscHeaderStyle).AlignCenter().Text("Requested").FontSize(7).Bold().FontColor("#991b1b");
                                h.Cell().Element(DiscHeaderStyle).AlignCenter().Text("Available").FontSize(7).Bold().FontColor("#991b1b");
                                h.Cell().Element(DiscHeaderStyle).AlignCenter().Text("Shortage").FontSize(7).Bold().FontColor("#991b1b");
                                h.Cell().Element(DiscHeaderStyle).AlignCenter().Text("Source").FontSize(7).Bold().FontColor("#991b1b");
                            });

                            foreach (var d in discrepancies)
                            {
                                static IContainer DiscRowStyle(IContainer cell) =>
                                    cell.BorderBottom(0.5f).BorderColor("#fecaca").PaddingVertical(3).PaddingHorizontal(3);

                                discTable.Cell().Element(DiscRowStyle).Text(d.InvoiceNumber).FontSize(7.5f).FontColor("#0f172a");
                                discTable.Cell().Element(DiscRowStyle).Text(d.ProductName).FontSize(7.5f).Bold().FontColor("#0f172a");
                                discTable.Cell().Element(DiscRowStyle).AlignCenter().Text(d.RequestedQty.ToString()).FontSize(7.5f);
                                discTable.Cell().Element(DiscRowStyle).AlignCenter().Text(d.AvailableQtyBeforeSale.ToString()).FontSize(7.5f);
                                discTable.Cell().Element(DiscRowStyle).AlignCenter().Text(d.ShortageQty.ToString()).FontSize(7.5f).Bold().FontColor("#b91c1c");
                                discTable.Cell().Element(DiscRowStyle).AlignCenter().Text(d.IsOfflineSync ? "Offline Sync" : "Online").FontSize(7).FontColor("#475569");
                            }
                        });
                    }
                });

                // ── Footer ────────────────────────────────────────────────────────
                page.Footer().AlignCenter().Row(fRow =>
                {
                    fRow.RelativeItem().AlignLeft().Text("Muhaasib Daily Sales Reconciliation Audit").FontSize(7).FontColor("#94a3b8");
                    fRow.RelativeItem().AlignRight().Text(x =>
                    {
                        x.Span("Page ").FontSize(7).FontColor("#94a3b8");
                        x.CurrentPageNumber().FontSize(7).FontColor("#94a3b8");
                        x.Span(" of ").FontSize(7).FontColor("#94a3b8");
                        x.TotalPages().FontSize(7).FontColor("#94a3b8");
                    });
                });
            });
        });

        return document.GeneratePdf();
    }

    public byte[] RenderInventoryExport(InventoryExportDto dto, string? shopName = null)
    {
        var branding = new ShopBranding(string.IsNullOrWhiteSpace(shopName) ? "Muhaasib" : shopName);
        return RenderInventoryExport(dto, branding);
    }

    public byte[] RenderInventoryExport(InventoryExportDto dto, ShopBranding? branding)
    {
        var shopName = !string.IsNullOrWhiteSpace(branding?.ShopName) ? branding.ShopName : "Muhaasib";

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(8).FontColor("#0f172a"));

                // ── Header ────────────────────────────────────────────────────────
                page.Header().Column(header =>
                {
                    header.Item().Row(row =>
                    {
                        row.RelativeItem().Row(brandRow =>
                        {
                            if (branding?.LogoBytes is not null && branding.LogoBytes.Length > 0)
                            {
                                brandRow.AutoItem().PaddingRight(10).MaxWidth(75).MaxHeight(50).Image(branding.LogoBytes).FitArea();
                            }

                            brandRow.RelativeItem().Column(col =>
                            {
                                col.Item().Text(shopName).FontSize(16).Bold().FontColor("#0f172a").LetterSpacing(0.04f);
                                if (!string.IsNullOrWhiteSpace(branding?.Address)) col.Item().Text(branding.Address).FontSize(8).FontColor("#475569");
                                if (!string.IsNullOrWhiteSpace(branding?.Gstin)) col.Item().Text($"GSTIN: {branding.Gstin}").FontSize(8.5f).Bold().FontColor("#0f172a");
                            });
                        });

                        row.AutoItem().AlignRight().Column(metaCol =>
                        {
                            metaCol.Item().AlignRight().Text("INVENTORY CATALOG EXPORT").FontSize(12).Bold().FontColor("#0f172a");
                            metaCol.Item().AlignRight().Text($"Generated: {GeneratedLocalNow:dd-MMM-yyyy HH:mm} IST").FontSize(7.5f).FontColor("#64748b");
                            metaCol.Item().PaddingTop(2).AlignRight().Text($"Physical Items: {dto.PhysicalItems.Count}").FontSize(8).Bold().FontColor("#475569");
                        });
                    });

                    header.Item().PaddingTop(6).PaddingBottom(8).LineHorizontal(1.5f).LineColor("#0f172a");
                });

                // ── Content ───────────────────────────────────────────────────────
                page.Content().Column(col =>
                {
                    // Section 1: Physical Inventory Items
                    col.Item().Text($"PHYSICAL INVENTORY ITEMS ({dto.PhysicalItems.Count} SKUs)").FontSize(9.5f).Bold().FontColor("#0f172a");
                    col.Item().PaddingTop(3);

                    if (dto.PhysicalItems.Count == 0)
                    {
                        col.Item().Border(1).BorderColor("#e2e8f0").Background("#f8fafc").Padding(10).AlignCenter()
                            .Text("No physical inventory items found.").FontSize(8).Italic().FontColor("#64748b");
                    }
                    else
                    {
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(c =>
                            {
                                c.ConstantColumn(18);     // #
                                c.RelativeColumn(3.5f);   // Item Description
                                c.ConstantColumn(65);     // Category
                                c.ConstantColumn(30);     // Qty
                                c.ConstantColumn(58);     // Cost (₹)
                                c.ConstantColumn(58);     // Selling (₹)
                                c.ConstantColumn(35);     // GST%
                                c.ConstantColumn(65);     // Valuation (₹)
                            });

                            table.Header(h =>
                            {
                                static IContainer HeaderStyle(IContainer cell) =>
                                    cell.Background("#f1f5f9").BorderBottom(1.5f).BorderColor("#64748b").PaddingVertical(3).PaddingHorizontal(3);

                                h.Cell().Element(HeaderStyle).AlignCenter().Text("#").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).Text("Item / IMEI Details").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignCenter().Text("Category").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignCenter().Text("Qty").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignRight().Text("Cost (₹)").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignRight().Text("Sell Price (₹)").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignCenter().Text("GST").FontSize(7).Bold().FontColor("#334155");
                                h.Cell().Element(HeaderStyle).AlignRight().Text("Valuation (₹)").FontSize(7).Bold().FontColor("#334155");
                            });

                            for (int i = 0; i < dto.PhysicalItems.Count; i++)
                            {
                                var p = dto.PhysicalItems[i];
                                var valuation = p.Quantity * p.SellingPrice;

                                static IContainer RowStyle(IContainer cell) =>
                                    cell.BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(3).PaddingHorizontal(3);

                                table.Cell().Element(RowStyle).AlignCenter().Text((i + 1).ToString()).FontSize(7).FontColor("#64748b");
                                table.Cell().Element(RowStyle).Column(ic =>
                                {
                                    ic.Item().Text(p.Item).FontSize(8).Bold().FontColor("#0f172a");
                                    if (!string.IsNullOrWhiteSpace(p.ImeiSummary))
                                    {
                                        ic.Item().Text($"IMEIs: {p.ImeiSummary}").FontSize(6.5f).Italic().FontColor("#64748b");
                                    }
                                });

                                table.Cell().Element(RowStyle).AlignCenter().Text(p.Category).FontSize(7.5f).FontColor("#475569");
                                table.Cell().Element(RowStyle).AlignCenter().Text(p.Quantity.ToString()).FontSize(8).Bold();
                                table.Cell().Element(RowStyle).AlignRight().Text(p.PurchasePrice.ToString("F2")).FontSize(7.5f).FontColor("#64748b");
                                table.Cell().Element(RowStyle).AlignRight().Text(p.SellingPrice.ToString("F2")).FontSize(8).Bold();
                                table.Cell().Element(RowStyle).AlignCenter().Text($"{p.Gst:F0}%").FontSize(7.5f).FontColor("#475569");
                                table.Cell().Element(RowStyle).AlignRight().Text(valuation.ToString("F2")).FontSize(8).Bold().FontColor("#0f172a");
                            }
                        });
                    }
                });

                // ── Footer ────────────────────────────────────────────────────────
                page.Footer().AlignCenter().Row(fRow =>
                {
                    fRow.RelativeItem().AlignLeft().Text("Muhaasib Master Inventory Catalog Export").FontSize(7).FontColor("#94a3b8");
                    fRow.RelativeItem().AlignRight().Text(x =>
                    {
                        x.Span("Page ").FontSize(7).FontColor("#94a3b8");
                        x.CurrentPageNumber().FontSize(7).FontColor("#94a3b8");
                        x.Span(" of ").FontSize(7).FontColor("#94a3b8");
                        x.TotalPages().FontSize(7).FontColor("#94a3b8");
                    });
                });
            });
        });

        return document.GeneratePdf();
    }

    public byte[] RenderMonthlySales(MonthlySalesReportDto dto, string? shopName = null)
        => RenderMonthlySales(dto, new ShopBranding(string.IsNullOrWhiteSpace(shopName) ? "Muhaasib" : shopName));

    public byte[] RenderMonthlySales(MonthlySalesReportDto dto, ShopBranding? branding)
    {
        var shopName = !string.IsNullOrWhiteSpace(branding?.ShopName) ? branding.ShopName : "Muhaasib";

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(8).FontColor("#0f172a"));

                page.Header().Column(header =>
                {
                    header.Item().Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text(shopName).FontSize(16).Bold().FontColor("#0f172a");
                            if (!string.IsNullOrWhiteSpace(branding?.Address)) col.Item().Text(branding.Address).FontSize(8).FontColor("#475569");
                            if (!string.IsNullOrWhiteSpace(branding?.Gstin)) col.Item().Text($"GSTIN: {branding.Gstin}").FontSize(8).Bold();
                        });
                        row.AutoItem().AlignRight().Column(meta =>
                        {
                            meta.Item().AlignRight().Text("MONTHLY SALES REPORT").FontSize(13).Bold();
                            meta.Item().AlignRight().Text($"{dto.PeriodStart:dd-MMM-yyyy} to {dto.PeriodEnd:dd-MMM-yyyy}").FontSize(9.5f).Bold().FontColor("#2563eb");
                            meta.Item().AlignRight().Text($"Generated: {GeneratedLocalNow:dd-MMM-yyyy HH:mm} IST").FontSize(7.5f).FontColor("#64748b");
                        });
                    });
                    header.Item().PaddingTop(6).PaddingBottom(8).LineHorizontal(1.5f).LineColor("#0f172a");
                });

                page.Content().Column(col =>
                {
                    col.Item().Row(grid =>
                    {
                        grid.RelativeItem().Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(6).Column(box =>
                        {
                            box.Item().Text("SALES SUMMARY").FontSize(7.5f).Bold();
                            box.Item().Row(r => { r.RelativeItem().Text("Revenue:"); r.AutoItem().Text($"₹{dto.Sales.Revenue:N2}").Bold().FontColor("#2563eb"); });
                            box.Item().Row(r => { r.RelativeItem().Text("COGS:"); r.AutoItem().Text($"₹{dto.Sales.BuyingCost:N2}").Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Gross Profit:"); r.AutoItem().Text($"₹{dto.Sales.Profit:N2}").Bold().FontColor("#047857"); });
                            box.Item().Row(r => { r.RelativeItem().Text("GST Collected:"); r.AutoItem().Text($"₹{dto.Sales.GstCollected:N2}").Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Invoices / Items:"); r.AutoItem().Text($"{dto.Sales.InvoiceCount} / {dto.Sales.ItemsSold}"); });
                        });
                        grid.ConstantItem(8);
                        grid.RelativeItem().Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(6).Column(box =>
                        {
                            box.Item().Text("PAYMENTS & SEPARATE LIABILITIES").FontSize(7.5f).Bold();
                            box.Item().Row(r => { r.RelativeItem().Text("Cash:"); r.AutoItem().Text($"₹{dto.Payments.Cash:N2}").Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("UPI:"); r.AutoItem().Text($"₹{dto.Payments.Upi:N2}").Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Debit / Credit Card:"); r.AutoItem().Text($"₹{(dto.Payments.DebitCard + dto.Payments.CreditCard):N2}").Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Total Collected:"); r.AutoItem().Text($"₹{dto.CollectedAmount:N2}").Bold(); });
                            box.Item().Row(r => { r.RelativeItem().Text("Outstanding:"); r.AutoItem().Text($"₹{dto.OutstandingAmount:N2}").Bold().FontColor(dto.OutstandingAmount > 0 ? "#dc2626" : "#0f172a"); });
                            box.Item().Row(r => { r.RelativeItem().Text("Savings Deposits (Liability):"); r.AutoItem().Text($"₹{dto.SavingsDepositsCollected:N2}").Bold().FontColor("#7c3aed"); });
                        });
                    });

                    col.Item().PaddingTop(10).Text("BY SHOP / BRANCH").FontSize(9).Bold();
                    col.Item().PaddingTop(2).Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(2.5f);
                            c.ConstantColumn(70);
                            c.ConstantColumn(70);
                            c.ConstantColumn(60);
                            c.ConstantColumn(45);
                            c.ConstantColumn(70);
                            c.ConstantColumn(70);
                        });
                        t.Header(h =>
                        {
                            static IContainer H(IContainer c) => c.Background("#f1f5f9").BorderBottom(1).BorderColor("#64748b").Padding(3);
                            h.Cell().Element(H).Text("Branch").Bold();
                            h.Cell().Element(H).AlignRight().Text("Revenue").Bold();
                            h.Cell().Element(H).AlignRight().Text("Profit").Bold();
                            h.Cell().Element(H).AlignRight().Text("GST").Bold();
                            h.Cell().Element(H).AlignCenter().Text("Inv.").Bold();
                            h.Cell().Element(H).AlignRight().Text("Collected").Bold();
                            h.Cell().Element(H).AlignRight().Text("Savings").Bold();
                        });
                        foreach (var b in dto.ByBranch)
                        {
                            static IContainer R(IContainer c) => c.BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(3);
                            t.Cell().Element(R).Text(b.BranchName).Bold();
                            t.Cell().Element(R).AlignRight().Text($"₹{b.Sales.Revenue:N2}");
                            t.Cell().Element(R).AlignRight().Text($"₹{b.Sales.Profit:N2}");
                            t.Cell().Element(R).AlignRight().Text($"₹{b.Sales.GstCollected:N2}");
                            t.Cell().Element(R).AlignCenter().Text(b.Sales.InvoiceCount.ToString());
                            t.Cell().Element(R).AlignRight().Text($"₹{b.CollectedAmount:N2}");
                            t.Cell().Element(R).AlignRight().Text($"₹{b.SavingsDepositsCollected:N2}");
                        }
                    });

                    col.Item().PaddingTop(10).Text("BY CATEGORY").FontSize(9).Bold();
                    col.Item().PaddingTop(2).Table(t =>
                    {
                        t.ColumnsDefinition(c => { c.RelativeColumn(3); c.ConstantColumn(60); c.ConstantColumn(90); });
                        t.Header(h =>
                        {
                            static IContainer H(IContainer c) => c.Background("#f1f5f9").BorderBottom(1).BorderColor("#64748b").Padding(3);
                            h.Cell().Element(H).Text("Category").Bold();
                            h.Cell().Element(H).AlignCenter().Text("Qty").Bold();
                            h.Cell().Element(H).AlignRight().Text("Revenue").Bold();
                        });
                        foreach (var cRow in dto.ByCategory)
                        {
                            static IContainer R(IContainer c) => c.BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(3);
                            t.Cell().Element(R).Text(cRow.Category);
                            t.Cell().Element(R).AlignCenter().Text(cRow.ItemsSold.ToString());
                            t.Cell().Element(R).AlignRight().Text($"₹{cRow.Revenue:N2}");
                        }
                    });

                    if (dto.ByProduct.Count > 0)
                    {
                        col.Item().PaddingTop(10).Text($"BY PRODUCT ({dto.ByProduct.Count} items)").FontSize(9).Bold();
                        col.Item().PaddingTop(2).Table(t =>
                        {
                            t.ColumnsDefinition(c =>
                            {
                                c.RelativeColumn(3);
                                c.RelativeColumn(1.5f);
                                c.ConstantColumn(40);
                                c.ConstantColumn(70);
                                c.ConstantColumn(70);
                                c.ConstantColumn(60);
                            });
                            t.Header(h =>
                            {
                                static IContainer H(IContainer c) => c.Background("#f1f5f9").BorderBottom(1).BorderColor("#64748b").Padding(3);
                                h.Cell().Element(H).Text("Product").Bold();
                                h.Cell().Element(H).Text("Category").Bold();
                                h.Cell().Element(H).AlignCenter().Text("Qty").Bold();
                                h.Cell().Element(H).AlignRight().Text("Revenue").Bold();
                                h.Cell().Element(H).AlignRight().Text("Profit").Bold();
                                h.Cell().Element(H).AlignRight().Text("GST").Bold();
                            });
                            foreach (var p in dto.ByProduct)
                            {
                                static IContainer R(IContainer c) => c.BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(3);
                                t.Cell().Element(R).Text(p.ItemName);
                                t.Cell().Element(R).Text(p.Category);
                                t.Cell().Element(R).AlignCenter().Text(p.QtySold.ToString());
                                t.Cell().Element(R).AlignRight().Text($"₹{p.Revenue:N2}");
                                t.Cell().Element(R).AlignRight().Text($"₹{p.Profit:N2}");
                                t.Cell().Element(R).AlignRight().Text($"₹{p.GstCollected:N2}");
                            }
                        });
                    }
                });

                page.Footer().Row(fRow =>
                {
                    fRow.RelativeItem().Text("Muhaasib Monthly Sales Reconciliation Report").FontSize(7).FontColor("#94a3b8");
                    fRow.RelativeItem().AlignRight().Text(x =>
                    {
                        x.Span("Page ").FontSize(7).FontColor("#94a3b8");
                        x.CurrentPageNumber().FontSize(7).FontColor("#94a3b8");
                        x.Span(" of ").FontSize(7).FontColor("#94a3b8");
                        x.TotalPages().FontSize(7).FontColor("#94a3b8");
                    });
                });
            });
        });

        return document.GeneratePdf();
    }

    public byte[] RenderBusinessLedger(CompleteBusinessLedgerDto dto, string? shopName = null)
        => RenderBusinessLedger(dto, new ShopBranding(string.IsNullOrWhiteSpace(shopName) ? "Muhaasib" : shopName));

    public byte[] RenderBusinessLedger(CompleteBusinessLedgerDto dto, ShopBranding? branding)
    {
        var shopName = !string.IsNullOrWhiteSpace(branding?.ShopName) ? branding.ShopName : "Muhaasib";
        var rec = dto.Reconciliation;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(22);
                page.DefaultTextStyle(x => x.FontSize(7.5f).FontColor("#0f172a"));

                page.Header().Column(header =>
                {
                    header.Item().Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text(shopName).FontSize(15).Bold().FontColor("#0f172a");
                            if (!string.IsNullOrWhiteSpace(branding?.Gstin)) col.Item().Text($"GSTIN: {branding.Gstin}").FontSize(8).Bold();
                        });
                        row.AutoItem().AlignRight().Column(meta =>
                        {
                            meta.Item().AlignRight().Text("COMPLETE BUSINESS LEDGER").FontSize(12.5f).Bold();
                            meta.Item().AlignRight().Text($"{dto.From:dd-MMM-yyyy} to {dto.To:dd-MMM-yyyy}").FontSize(9).Bold().FontColor("#2563eb");
                            meta.Item().AlignRight().Text($"Generated: {GeneratedLocalNow:dd-MMM-yyyy HH:mm} IST  ·  Entries: {rec.TotalEntries}  ·  {(rec.IsBalanced ? "BALANCED" : "CHECK VARIANCE")}").FontSize(7.5f).FontColor(rec.IsBalanced ? "#047857" : "#dc2626");
                        });
                    });
                    header.Item().PaddingTop(5).PaddingBottom(6).LineHorizontal(1.5f).LineColor("#0f172a");
                });

                page.Content().Column(col =>
                {
                    col.Item().Text("CLASSIFICATION SUMMARY (SEPARATED PER §14.2)").FontSize(8.5f).Bold();
                    col.Item().PaddingTop(2).Table(t =>
                    {
                        t.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(115);
                            c.RelativeColumn(2.5f);
                            c.ConstantColumn(45);
                            c.ConstantColumn(80);
                            c.ConstantColumn(80);
                            c.ConstantColumn(80);
                            c.ConstantColumn(60);
                        });
                        t.Header(h =>
                        {
                            static IContainer H(IContainer c) => c.Background("#f1f5f9").BorderBottom(1).BorderColor("#64748b").Padding(3);
                            h.Cell().Element(H).Text("Code").Bold();
                            h.Cell().Element(H).Text("Classification").Bold();
                            h.Cell().Element(H).AlignCenter().Text("Count").Bold();
                            h.Cell().Element(H).AlignRight().Text("Total Debit").Bold();
                            h.Cell().Element(H).AlignRight().Text("Total Credit").Bold();
                            h.Cell().Element(H).AlignRight().Text("Net (Dr-Cr)").Bold();
                            h.Cell().Element(H).AlignCenter().Text("Rev?").Bold();
                        });
                        foreach (var s in dto.ByClassification)
                        {
                            static IContainer R(IContainer c) => c.BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(2.5f);
                            t.Cell().Element(R).Text(s.Classification).Bold();
                            t.Cell().Element(R).Text(s.Label);
                            t.Cell().Element(R).AlignCenter().Text(s.EntryCount.ToString());
                            t.Cell().Element(R).AlignRight().Text($"₹{s.TotalDebit:N2}");
                            t.Cell().Element(R).AlignRight().Text($"₹{s.TotalCredit:N2}");
                            t.Cell().Element(R).AlignRight().Text($"₹{s.NetAmount:N2}");
                            t.Cell().Element(R).AlignCenter().Text(s.AffectsRevenue ? "YES" : "NO");
                        }
                        static IContainer Tot(IContainer c) => c.Background("#f1f5f9").BorderTop(1).BorderColor("#64748b").Padding(3);
                        t.Cell().Element(Tot).Text("TOTAL").Bold();
                        t.Cell().Element(Tot).Text("Trial Balance Totals").Bold();
                        t.Cell().Element(Tot).AlignCenter().Text(rec.TotalEntries.ToString()).Bold();
                        t.Cell().Element(Tot).AlignRight().Text($"₹{rec.GrandTotalDebit:N2}").Bold();
                        t.Cell().Element(Tot).AlignRight().Text($"₹{rec.GrandTotalCredit:N2}").Bold();
                        t.Cell().Element(Tot).AlignRight().Text($"₹{rec.NetMovement:N2}").Bold();
                        t.Cell().Element(Tot).AlignCenter().Text(rec.IsBalanced ? "OK" : "DIFF").Bold();
                    });

                    col.Item().PaddingTop(10).Text($"LEDGER POSTINGS ({dto.Entries.Count})").FontSize(8.5f).Bold();
                    col.Item().PaddingTop(2);
                    if (dto.Entries.Count == 0)
                    {
                        col.Item().Border(1).BorderColor("#e2e8f0").Background("#f8fafc").Padding(10).AlignCenter()
                            .Text("No ledger postings found for this period.").Italic().FontColor("#64748b");
                    }
                    else
                    {
                        col.Item().Table(t =>
                        {
                            t.ColumnsDefinition(c =>
                            {
                                c.ConstantColumn(55);
                                c.ConstantColumn(95);
                                c.ConstantColumn(85);
                                c.ConstantColumn(70);
                                c.RelativeColumn(1.3f);
                                c.RelativeColumn(2.4f);
                                c.ConstantColumn(65);
                                c.ConstantColumn(65);
                                c.ConstantColumn(52);
                            });
                            t.Header(h =>
                            {
                                static IContainer H(IContainer c) => c.Background("#f1f5f9").BorderBottom(1).BorderColor("#64748b").Padding(2.5f);
                                h.Cell().Element(H).Text("Date").Bold();
                                h.Cell().Element(H).Text("Classification").Bold();
                                h.Cell().Element(H).Text("Type").Bold();
                                h.Cell().Element(H).Text("Reference").Bold();
                                h.Cell().Element(H).Text("Branch").Bold();
                                h.Cell().Element(H).Text("Description").Bold();
                                h.Cell().Element(H).AlignRight().Text("Debit").Bold();
                                h.Cell().Element(H).AlignRight().Text("Credit").Bold();
                                h.Cell().Element(H).AlignCenter().Text("Mode").Bold();
                            });
                            foreach (var e in dto.Entries)
                            {
                                static IContainer R(IContainer c) => c.BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(2);
                                t.Cell().Element(R).Text($"{e.EntryDate:dd/MM/yy}");
                                t.Cell().Element(R).Text(e.Classification).Bold();
                                t.Cell().Element(R).Text(e.EntryType);
                                t.Cell().Element(R).Text(e.ReferenceId);
                                t.Cell().Element(R).Text(e.BranchName ?? "Business");
                                t.Cell().Element(R).Text(e.Description);
                                t.Cell().Element(R).AlignRight().Text(e.Debit > 0 ? $"₹{e.Debit:N2}" : "-");
                                t.Cell().Element(R).AlignRight().Text(e.Credit > 0 ? $"₹{e.Credit:N2}" : "-");
                                t.Cell().Element(R).AlignCenter().Text(e.PaymentMode ?? "-");
                            }
                        });
                    }
                });

                page.Footer().Row(fRow =>
                {
                    fRow.RelativeItem().Text("Muhaasib Complete Business Ledger").FontSize(7).FontColor("#94a3b8");
                    fRow.RelativeItem().AlignRight().Text(x =>
                    {
                        x.Span("Page ").FontSize(7).FontColor("#94a3b8");
                        x.CurrentPageNumber().FontSize(7).FontColor("#94a3b8");
                        x.Span(" of ").FontSize(7).FontColor("#94a3b8");
                        x.TotalPages().FontSize(7).FontColor("#94a3b8");
                    });
                });
            });
        });

        return document.GeneratePdf();
    }
}
