using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Muhaasib.Infrastructure.Printing;

public record CreditNotePdfLineDto(
    string ItemName,
    string? Hsn,
    decimal GstRate,
    decimal Qty,
    decimal UnitPrice,
    decimal Taxable,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal LineTotal,
    bool IsDamaged,
    string? Imei);

public record CreditNotePdfDto(
    string ShopName,
    string? ShopAddress,
    string? ShopPhone,
    string? ShopEmail,
    string? ShopGstin,
    byte[]? LogoBytes,
    string CreditNoteNumber,
    DateOnly CreditNoteDate,
    string? OriginalInvoiceNumber,
    bool IsNoBillReturn,
    Guid? NoBillApprovalRequestId,
    string? EvidenceNotes,
    string CustomerName,
    string? CustomerGstin,
    string? PlaceOfSupplyStateCode,
    bool IsInterState,
    string Reason,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalIgst,
    decimal GrandTotal,
    IReadOnlyList<CreditNotePdfLineDto> Lines);

public record DebitNotePdfLineDto(
    string ItemName,
    string? Hsn,
    decimal GstRate,
    decimal Qty,
    decimal ReturnRate,
    decimal Taxable,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal LineTotal,
    string[]? ImeiNumbers);

public record DebitNotePdfDto(
    string ShopName,
    string? ShopAddress,
    string? ShopPhone,
    string? ShopEmail,
    string? ShopGstin,
    byte[]? LogoBytes,
    string DebitNoteNumber,
    DateOnly DebitNoteDate,
    string? SupplierInvoiceNumber,
    string SupplierName,
    string? SupplierGstin,
    string? SupplierPhone,
    string? SupplierAddress,
    string? PlaceOfSupplyStateCode,
    bool IsInterState,
    string SettlementType,
    string? Reason,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal TotalIgst,
    decimal GrandTotal,
    IReadOnlyList<DebitNotePdfLineDto> Lines);

public record DeliveryChallanPdfLineDto(
    string ItemName,
    string? Hsn,
    decimal Qty,
    decimal UnitValue,
    decimal LineTotal,
    string? Imei);

public record DeliveryChallanPdfDto(
    string ShopName,
    string? ShopAddress,
    string? ShopPhone,
    string? ShopEmail,
    string? ShopGstin,
    byte[]? LogoBytes,
    string ChallanNumber,
    DateOnly ChallanDate,
    string ChallanType,
    string RecipientName,
    string? RecipientGstin,
    string? RecipientAddress,
    string? PlaceOfSupplyStateCode,
    string? VehicleNumber,
    string? TransporterName,
    string? Notes,
    string Status,
    decimal TotalQty,
    decimal DeclaredValue,
    IReadOnlyList<DeliveryChallanPdfLineDto> Lines);

public record PaymentReceiptPdfDto(
    string ShopName,
    string? ShopAddress,
    string? ShopPhone,
    string? ShopEmail,
    string? ShopGstin,
    byte[]? LogoBytes,
    string ReceiptNumber,
    DateOnly ReceiptDate,
    string CustomerName,
    string? InvoiceNumber,
    string PaymentMode,
    decimal Amount,
    string? Notes);

public class GstDocumentPdfRenderer
{
    public byte[] RenderCreditNote(CreditNotePdfDto dto) =>
        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor("#0f172a"));

                page.Header().Column(header =>
                {
                    RenderBrandHeader(header, dto.ShopName, dto.ShopAddress, dto.ShopPhone, dto.ShopEmail, dto.ShopGstin, dto.LogoBytes,
                        "GST CREDIT NOTE", "Credit Note #:", dto.CreditNoteNumber, $"{dto.CreditNoteDate:dd/MM/yyyy}",
                        dto.IsNoBillReturn ? "No-Bill (Approved)" : (dto.OriginalInvoiceNumber ?? "—"),
                        dto.IsNoBillReturn ? "Source:" : "Orig. Inv #:");

                    header.Item().PaddingTop(6).PaddingBottom(6).Border(1).BorderColor("#e2e8f0").Background("#f8fafc").Padding(6).Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text("CUSTOMER:").FontSize(7.5f).Bold().FontColor("#64748b");
                            c.Item().Text(dto.CustomerName).FontSize(9.5f).Bold();
                            if (!string.IsNullOrWhiteSpace(dto.CustomerGstin))
                                c.Item().Text($"GSTIN: {dto.CustomerGstin}").FontSize(8).Bold();
                            if (!string.IsNullOrWhiteSpace(dto.PlaceOfSupplyStateCode))
                                c.Item().Text($"Place of Supply: State {dto.PlaceOfSupplyStateCode} ({(dto.IsInterState ? "Inter-State IGST" : "Intra-State CGST/SGST")})").FontSize(7.5f).FontColor("#475569");
                        });
                        if (dto.IsNoBillReturn && dto.NoBillApprovalRequestId.HasValue)
                        {
                            r.AutoItem().AlignRight().Column(c =>
                            {
                                c.Item().Text("OWNER APPROVAL REF").FontSize(7).Bold().FontColor("#b45309");
                                c.Item().Text(dto.NoBillApprovalRequestId.Value.ToString()[..8] + "...").FontSize(8).Bold();
                            });
                        }
                    });
                });

                page.Content().Column(col =>
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(20);
                            c.ConstantColumn(44);
                            c.RelativeColumn(3f);
                            c.ConstantColumn(28);
                            c.ConstantColumn(50);
                            c.ConstantColumn(55);
                            if (dto.IsInterState)
                            {
                                c.ConstantColumn(58);
                            }
                            else
                            {
                                c.ConstantColumn(44);
                                c.ConstantColumn(44);
                            }
                            c.ConstantColumn(58);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Element(HeaderCell).AlignCenter().Text("#").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignCenter().Text("HSN").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).Text("Item Description").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignCenter().Text("Qty").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignRight().Text("Rate (₹)").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignRight().Text("Taxable (₹)").FontSize(7.5f).Bold();
                            if (dto.IsInterState)
                            {
                                h.Cell().Element(HeaderCell).AlignRight().Text("IGST (₹)").FontSize(7.5f).Bold();
                            }
                            else
                            {
                                h.Cell().Element(HeaderCell).AlignRight().Text("CGST (₹)").FontSize(7.5f).Bold();
                                h.Cell().Element(HeaderCell).AlignRight().Text("SGST (₹)").FontSize(7.5f).Bold();
                            }
                            h.Cell().Element(HeaderCell).AlignRight().Text("Total (₹)").FontSize(7.5f).Bold();
                        });

                        for (int i = 0; i < dto.Lines.Count; i++)
                        {
                            var line = dto.Lines[i];
                            table.Cell().Element(BodyCell).AlignCenter().Text((i + 1).ToString()).FontSize(7.5f);
                            table.Cell().Element(BodyCell).AlignCenter().Text(line.Hsn ?? "—").FontSize(7.5f);
                            table.Cell().Element(BodyCell).Column(ic =>
                            {
                                ic.Item().Row(lr =>
                                {
                                    lr.RelativeItem().Text(line.ItemName).FontSize(8.5f).Bold();
                                    lr.AutoItem().Background(line.IsDamaged ? "#fee2e2" : "#dcfce7").PaddingHorizontal(3).PaddingVertical(1)
                                        .Text(line.IsDamaged ? "DAMAGED" : "SELLABLE").FontSize(6.5f).Bold()
                                        .FontColor(line.IsDamaged ? "#b91c1c" : "#15803d");
                                });
                                if (!string.IsNullOrWhiteSpace(line.Imei))
                                    ic.Item().Text($"Serial/IMEI: {line.Imei}").FontSize(7).Italic().FontColor("#64748b");
                            });
                            table.Cell().Element(BodyCell).AlignCenter().Text(line.Qty.ToString()).FontSize(8).Bold();
                            table.Cell().Element(BodyCell).AlignRight().Text(line.UnitPrice.ToString("F2")).FontSize(8);
                            table.Cell().Element(BodyCell).AlignRight().Text(line.Taxable.ToString("F2")).FontSize(8);
                            if (dto.IsInterState)
                            {
                                table.Cell().Element(BodyCell).AlignRight().Text(line.Igst.ToString("F2")).FontSize(8);
                            }
                            else
                            {
                                table.Cell().Element(BodyCell).AlignRight().Text(line.Cgst.ToString("F2")).FontSize(8);
                                table.Cell().Element(BodyCell).AlignRight().Text(line.Sgst.ToString("F2")).FontSize(8);
                            }
                            table.Cell().Element(BodyCell).AlignRight().Text(line.LineTotal.ToString("F2")).FontSize(8.5f).Bold();
                        }
                    });

                    col.Item().PaddingTop(10).Row(br =>
                    {
                        br.RelativeItem(5.5f).Column(lc =>
                        {
                            lc.Item().Border(1).BorderColor("#e2e8f0").Background("#fafafa").Padding(6).Column(rc =>
                            {
                                rc.Item().Text("REASON & EVIDENCE").FontSize(7.5f).Bold().FontColor("#475569");
                                rc.Item().LineHorizontal(0.5f).LineColor("#e2e8f0");
                                rc.Item().PaddingTop(3).Text(dto.Reason).FontSize(8);
                                if (!string.IsNullOrWhiteSpace(dto.EvidenceNotes))
                                    rc.Item().PaddingTop(2).Text($"Evidence: {dto.EvidenceNotes}").FontSize(7.5f).FontColor("#475569");
                            });
                            lc.Item().PaddingTop(6).Text("Amount in Words:").FontSize(7.5f).Bold().FontColor("#64748b");
                            lc.Item().Text(IndianCurrencyWords.Convert(dto.GrandTotal)).FontSize(8.5f).Bold().Italic();
                        });
                        br.ConstantItem(15);
                        br.RelativeItem(4.5f).Element(c => RenderGstTotalsBox(c, dto.TotalTaxable, dto.TotalCgst, dto.TotalSgst, dto.TotalIgst, dto.GrandTotal, dto.IsInterState, "TOTAL CREDIT:"));
                    });

                    col.Item().PaddingTop(14).Text("Rule 53(1A) Credit Note — Draft template pending pre-production CA validation.").FontSize(7).Italic().FontColor("#64748b");
                    RenderSignatory(col, dto.ShopName);
                });

                RenderFooter(page, "Computer-generated GST Credit Note.");
            });
        }).GeneratePdf();

    public byte[] RenderDebitNote(DebitNotePdfDto dto) =>
        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor("#0f172a"));

                page.Header().Column(header =>
                {
                    RenderBrandHeader(header, dto.ShopName, dto.ShopAddress, dto.ShopPhone, dto.ShopEmail, dto.ShopGstin, dto.LogoBytes,
                        "GST DEBIT NOTE", "Debit Note #:", dto.DebitNoteNumber, $"{dto.DebitNoteDate:dd/MM/yyyy}",
                        dto.SettlementType, "Settlement:");

                    header.Item().PaddingTop(6).PaddingBottom(6).Border(1).BorderColor("#e2e8f0").Background("#f8fafc").Padding(6).Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text("SUPPLIER / VENDOR:").FontSize(7.5f).Bold().FontColor("#64748b");
                            c.Item().Text(dto.SupplierName).FontSize(9.5f).Bold();
                            if (!string.IsNullOrWhiteSpace(dto.SupplierGstin))
                                c.Item().Text($"GSTIN: {dto.SupplierGstin}").FontSize(8).Bold();
                            if (!string.IsNullOrWhiteSpace(dto.SupplierPhone))
                                c.Item().Text($"Phone: {dto.SupplierPhone}").FontSize(8).FontColor("#475569");
                            if (!string.IsNullOrWhiteSpace(dto.SupplierAddress))
                                c.Item().Text($"Address: {dto.SupplierAddress}").FontSize(8).FontColor("#475569");
                        });
                        r.AutoItem().AlignBottom().Column(c =>
                        {
                            if (!string.IsNullOrWhiteSpace(dto.SupplierInvoiceNumber))
                                c.Item().Text($"Supplier Inv #: {dto.SupplierInvoiceNumber}").FontSize(7.5f).Bold();
                            if (!string.IsNullOrWhiteSpace(dto.PlaceOfSupplyStateCode))
                                c.Item().Text($"Place of Supply: State {dto.PlaceOfSupplyStateCode} ({(dto.IsInterState ? "Inter-State IGST" : "Intra-State CGST/SGST")})").FontSize(7.5f).FontColor("#475569");
                        });
                    });
                });

                page.Content().Column(col =>
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(20);
                            c.ConstantColumn(44);
                            c.RelativeColumn(3f);
                            c.ConstantColumn(28);
                            c.ConstantColumn(50);
                            c.ConstantColumn(55);
                            if (dto.IsInterState)
                            {
                                c.ConstantColumn(58);
                            }
                            else
                            {
                                c.ConstantColumn(44);
                                c.ConstantColumn(44);
                            }
                            c.ConstantColumn(58);
                        });

                        table.Header(h =>
                        {
                            h.Cell().Element(HeaderCell).AlignCenter().Text("#").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignCenter().Text("HSN").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).Text("Item Description").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignCenter().Text("Qty").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignRight().Text("Rate (₹)").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignRight().Text("Taxable (₹)").FontSize(7.5f).Bold();
                            if (dto.IsInterState)
                                h.Cell().Element(HeaderCell).AlignRight().Text("IGST (₹)").FontSize(7.5f).Bold();
                            else
                            {
                                h.Cell().Element(HeaderCell).AlignRight().Text("CGST (₹)").FontSize(7.5f).Bold();
                                h.Cell().Element(HeaderCell).AlignRight().Text("SGST (₹)").FontSize(7.5f).Bold();
                            }
                            h.Cell().Element(HeaderCell).AlignRight().Text("Total (₹)").FontSize(7.5f).Bold();
                        });

                        for (int i = 0; i < dto.Lines.Count; i++)
                        {
                            var line = dto.Lines[i];
                            table.Cell().Element(BodyCell).AlignCenter().Text((i + 1).ToString()).FontSize(7.5f);
                            table.Cell().Element(BodyCell).AlignCenter().Text(line.Hsn ?? "—").FontSize(7.5f);
                            table.Cell().Element(BodyCell).Column(ic =>
                            {
                                ic.Item().Text(line.ItemName).FontSize(8.5f).Bold();
                                if (line.ImeiNumbers is { Length: > 0 })
                                    ic.Item().Text($"IMEIs: {string.Join(", ", line.ImeiNumbers)}").FontSize(7).Italic().FontColor("#64748b");
                            });
                            table.Cell().Element(BodyCell).AlignCenter().Text(line.Qty.ToString()).FontSize(8).Bold();
                            table.Cell().Element(BodyCell).AlignRight().Text(line.ReturnRate.ToString("F2")).FontSize(8);
                            table.Cell().Element(BodyCell).AlignRight().Text(line.Taxable.ToString("F2")).FontSize(8);
                            if (dto.IsInterState)
                                table.Cell().Element(BodyCell).AlignRight().Text(line.Igst.ToString("F2")).FontSize(8);
                            else
                            {
                                table.Cell().Element(BodyCell).AlignRight().Text(line.Cgst.ToString("F2")).FontSize(8);
                                table.Cell().Element(BodyCell).AlignRight().Text(line.Sgst.ToString("F2")).FontSize(8);
                            }
                            table.Cell().Element(BodyCell).AlignRight().Text(line.LineTotal.ToString("F2")).FontSize(8.5f).Bold();
                        }
                    });

                    col.Item().PaddingTop(10).Row(br =>
                    {
                        br.RelativeItem(5.5f).Column(lc =>
                        {
                            lc.Item().Border(1).BorderColor("#e2e8f0").Background("#fafafa").Padding(6).Column(rc =>
                            {
                                rc.Item().Text("RETURN REASON").FontSize(7.5f).Bold().FontColor("#475569");
                                rc.Item().LineHorizontal(0.5f).LineColor("#e2e8f0");
                                rc.Item().PaddingTop(3).Text(string.IsNullOrWhiteSpace(dto.Reason) ? "Purchase return / payable adjustment." : dto.Reason).FontSize(8);
                            });
                            lc.Item().PaddingTop(6).Text("Amount in Words:").FontSize(7.5f).Bold().FontColor("#64748b");
                            lc.Item().Text(IndianCurrencyWords.Convert(dto.GrandTotal)).FontSize(8.5f).Bold().Italic();
                        });
                        br.ConstantItem(15);
                        br.RelativeItem(4.5f).Element(c => RenderGstTotalsBox(c, dto.TotalTaxable, dto.TotalCgst, dto.TotalSgst, dto.TotalIgst, dto.GrandTotal, dto.IsInterState, "TOTAL DEBIT:"));
                    });

                    col.Item().PaddingTop(14).Text("Rule 53(1A) Debit Note — Draft template pending pre-production CA validation.").FontSize(7).Italic().FontColor("#64748b");
                    RenderSignatory(col, dto.ShopName);
                });

                RenderFooter(page, "Computer-generated GST Debit Note.");
            });
        }).GeneratePdf();

    public byte[] RenderDeliveryChallan(DeliveryChallanPdfDto dto) =>
        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor("#0f172a"));

                page.Header().Column(header =>
                {
                    RenderBrandHeader(header, dto.ShopName, dto.ShopAddress, dto.ShopPhone, dto.ShopEmail, dto.ShopGstin, dto.LogoBytes,
                        "DELIVERY CHALLAN", "Challan #:", dto.ChallanNumber, $"{dto.ChallanDate:dd/MM/yyyy}",
                        dto.ChallanType, "Purpose:");

                    header.Item().PaddingTop(6).PaddingBottom(6).Border(1).BorderColor("#e2e8f0").Background("#f8fafc").Padding(6).Row(r =>
                    {
                        r.RelativeItem().Column(c =>
                        {
                            c.Item().Text("CONSIGNEE / RECIPIENT:").FontSize(7.5f).Bold().FontColor("#64748b");
                            c.Item().Text(dto.RecipientName).FontSize(9.5f).Bold();
                            if (!string.IsNullOrWhiteSpace(dto.RecipientGstin))
                                c.Item().Text($"GSTIN: {dto.RecipientGstin}").FontSize(8).Bold();
                            if (!string.IsNullOrWhiteSpace(dto.RecipientAddress))
                                c.Item().Text($"Address: {dto.RecipientAddress}").FontSize(8).FontColor("#475569");
                        });
                        r.AutoItem().Column(c =>
                        {
                            if (!string.IsNullOrWhiteSpace(dto.VehicleNumber))
                                c.Item().Text($"Vehicle: {dto.VehicleNumber}").FontSize(8).Bold();
                            if (!string.IsNullOrWhiteSpace(dto.TransporterName))
                                c.Item().Text($"Transporter: {dto.TransporterName}").FontSize(8).FontColor("#475569");
                            c.Item().Text($"Status: {dto.Status}").FontSize(8).Bold();
                        });
                    });
                });

                page.Content().Column(col =>
                {
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(22);
                            c.ConstantColumn(55);
                            c.RelativeColumn(4f);
                            c.ConstantColumn(40);
                            c.ConstantColumn(70);
                            c.ConstantColumn(78);
                        });
                        table.Header(h =>
                        {
                            h.Cell().Element(HeaderCell).AlignCenter().Text("#").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignCenter().Text("HSN").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).Text("Item Description").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignCenter().Text("Qty").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignRight().Text("Declared Value (₹)").FontSize(7.5f).Bold();
                            h.Cell().Element(HeaderCell).AlignRight().Text("Total (₹)").FontSize(7.5f).Bold();
                        });
                        for (int i = 0; i < dto.Lines.Count; i++)
                        {
                            var line = dto.Lines[i];
                            table.Cell().Element(BodyCell).AlignCenter().Text((i + 1).ToString()).FontSize(7.5f);
                            table.Cell().Element(BodyCell).AlignCenter().Text(line.Hsn ?? "—").FontSize(7.5f);
                            table.Cell().Element(BodyCell).Column(ic =>
                            {
                                ic.Item().Text(line.ItemName).FontSize(8.5f).Bold();
                                if (!string.IsNullOrWhiteSpace(line.Imei))
                                    ic.Item().Text($"Serial/IMEI: {line.Imei}").FontSize(7).Italic().FontColor("#64748b");
                            });
                            table.Cell().Element(BodyCell).AlignCenter().Text(line.Qty.ToString()).FontSize(8).Bold();
                            table.Cell().Element(BodyCell).AlignRight().Text(line.UnitValue.ToString("F2")).FontSize(8);
                            table.Cell().Element(BodyCell).AlignRight().Text(line.LineTotal.ToString("F2")).FontSize(8.5f).Bold();
                        }
                    });

                    col.Item().PaddingTop(10).Row(br =>
                    {
                        br.RelativeItem(6).Text(string.IsNullOrWhiteSpace(dto.Notes)
                            ? "NOT A TAX INVOICE — Issued under CGST Rule 55 for goods movement only."
                            : $"Notes: {dto.Notes}\nNOT A TAX INVOICE — Issued under CGST Rule 55 for goods movement only.")
                            .FontSize(7.5f).Italic().FontColor("#475569");
                        br.ConstantItem(12);
                        br.RelativeItem(4).Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(6).Column(tc =>
                        {
                            tc.Item().Row(r =>
                            {
                                r.RelativeItem().Text("Total Quantity:").FontSize(8);
                                r.AutoItem().Text(dto.TotalQty.ToString()).FontSize(8).Bold();
                            });
                            tc.Item().PaddingTop(2).LineHorizontal(1f).LineColor("#0f172a");
                            tc.Item().PaddingTop(2).Row(r =>
                            {
                                r.RelativeItem().Text("DECLARED VALUE:").FontSize(9.5f).Bold();
                                r.AutoItem().Text($"₹{dto.DeclaredValue:F2}").FontSize(9.5f).Bold();
                            });
                        });
                    });

                    RenderSignatory(col, dto.ShopName);
                });

                RenderFooter(page, "Computer-generated Delivery Challan (Rule 55).");
            });
        }).GeneratePdf();

    public byte[] RenderPaymentReceipt(PaymentReceiptPdfDto dto) =>
        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A5.Landscape());
                page.Margin(20);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor("#0f172a"));

                page.Header().Column(header =>
                {
                    RenderBrandHeader(header, dto.ShopName, dto.ShopAddress, dto.ShopPhone, dto.ShopEmail, dto.ShopGstin, dto.LogoBytes,
                        "PAYMENT RECEIPT", "Receipt #:", dto.ReceiptNumber, $"{dto.ReceiptDate:dd/MM/yyyy}",
                        dto.PaymentMode, "Mode:");
                });

                page.Content().PaddingTop(12).Column(col =>
                {
                    col.Item().Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(12).Column(box =>
                    {
                        box.Item().Row(r =>
                        {
                            r.RelativeItem().Text("Received with thanks from:").FontSize(9).FontColor("#475569");
                            r.AutoItem().Text(dto.CustomerName).FontSize(11).Bold();
                        });
                        box.Item().PaddingTop(6).Row(r =>
                        {
                            r.RelativeItem().Text("Amount Received:").FontSize(9).FontColor("#475569");
                            r.AutoItem().Text($"₹{dto.Amount:F2}").FontSize(14).Bold().FontColor("#0f172a");
                        });
                        box.Item().PaddingTop(4).Text($"In Words: {IndianCurrencyWords.Convert(dto.Amount)}").FontSize(8.5f).Italic().Bold();
                        box.Item().PaddingTop(6).LineHorizontal(0.5f).LineColor("#cbd5e1");
                        box.Item().PaddingTop(6).Row(r =>
                        {
                            r.RelativeItem().Text($"Payment Mode: {dto.PaymentMode}").FontSize(8.5f).Bold();
                            r.AutoItem().Text(string.IsNullOrWhiteSpace(dto.InvoiceNumber)
                                ? "Allocation: On-Account Payment"
                                : $"Against Invoice: {dto.InvoiceNumber}").FontSize(8.5f).Bold();
                        });
                        if (!string.IsNullOrWhiteSpace(dto.Notes))
                        {
                            box.Item().PaddingTop(4).Text($"Notes: {dto.Notes}").FontSize(8).FontColor("#475569");
                        }
                    });

                    RenderSignatory(col, dto.ShopName);
                });

                RenderFooter(page, "Computer-generated Payment Receipt.");
            });
        }).GeneratePdf();

    private static void RenderBrandHeader(
        ColumnDescriptor header,
        string shopName,
        string? shopAddress,
        string? shopPhone,
        string? shopEmail,
        string? shopGstin,
        byte[]? logoBytes,
        string title,
        string numberLabel,
        string numberValue,
        string dateText,
        string extraValue,
        string extraLabel)
    {
        header.Item().Row(row =>
        {
            row.RelativeItem().Row(brandRow =>
            {
                if (logoBytes is { Length: > 0 })
                    brandRow.AutoItem().PaddingRight(10).MaxWidth(75).MaxHeight(50).Image(logoBytes).FitArea();

                brandRow.RelativeItem().Column(brandCol =>
                {
                    brandCol.Item().Text(shopName).FontSize(15).Bold().FontColor("#0f172a");
                    if (!string.IsNullOrWhiteSpace(shopAddress))
                        brandCol.Item().Text(shopAddress).FontSize(8).FontColor("#475569");
                    var contactParts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(shopPhone)) contactParts.Add($"Phone: {shopPhone}");
                    if (!string.IsNullOrWhiteSpace(shopEmail)) contactParts.Add($"Email: {shopEmail}");
                    if (contactParts.Count > 0)
                        brandCol.Item().Text(string.Join("  |  ", contactParts)).FontSize(8).FontColor("#475569");
                    if (!string.IsNullOrWhiteSpace(shopGstin))
                        brandCol.Item().Text($"GSTIN: {shopGstin}").FontSize(8.5f).Bold();
                });
            });

            row.AutoItem().Width(190).Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(6).Column(metaCol =>
            {
                metaCol.Item().AlignCenter().Text(title).FontSize(10.5f).Bold();
                metaCol.Item().PaddingTop(2).Row(r =>
                {
                    r.RelativeItem().Text(numberLabel).FontSize(8).FontColor("#64748b");
                    r.AutoItem().Text(numberValue).FontSize(8.5f).Bold();
                });
                metaCol.Item().Row(r =>
                {
                    r.RelativeItem().Text("Date:").FontSize(8).FontColor("#64748b");
                    r.AutoItem().Text(dateText).FontSize(8);
                });
                metaCol.Item().Row(r =>
                {
                    r.RelativeItem().Text(extraLabel).FontSize(8).FontColor("#64748b");
                    r.AutoItem().Text(extraValue).FontSize(8).Bold();
                });
            });
        });

        header.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor("#0f172a");
    }

    private static void RenderGstTotalsBox(
        IContainer container,
        decimal taxable,
        decimal cgst,
        decimal sgst,
        decimal igst,
        decimal grandTotal,
        bool isInterState,
        string totalLabel)
    {
        container.Border(1).BorderColor("#cbd5e1").Background("#f8fafc").Padding(6).Column(tc =>
        {
            tc.Item().Row(r =>
            {
                r.RelativeItem().Text("Taxable Value:").FontSize(8).FontColor("#475569");
                r.AutoItem().Text($"₹{taxable:F2}").FontSize(8);
            });
            if (isInterState)
            {
                tc.Item().Row(r =>
                {
                    r.RelativeItem().Text("IGST:").FontSize(8).FontColor("#475569");
                    r.AutoItem().Text($"₹{igst:F2}").FontSize(8);
                });
            }
            else
            {
                tc.Item().Row(r =>
                {
                    r.RelativeItem().Text("CGST:").FontSize(8).FontColor("#475569");
                    r.AutoItem().Text($"₹{cgst:F2}").FontSize(8);
                });
                tc.Item().Row(r =>
                {
                    r.RelativeItem().Text("SGST:").FontSize(8).FontColor("#475569");
                    r.AutoItem().Text($"₹{sgst:F2}").FontSize(8);
                });
            }
            tc.Item().PaddingTop(3).LineHorizontal(1.5f).LineColor("#0f172a");
            tc.Item().PaddingTop(3).Row(r =>
            {
                r.RelativeItem().Text(totalLabel).FontSize(10.5f).Bold();
                r.AutoItem().Text($"₹{grandTotal:F2}").FontSize(10.5f).Bold();
            });
        });
    }

    private static void RenderSignatory(ColumnDescriptor col, string shopName)
    {
        col.Item().PaddingTop(18).AlignRight().Column(sc =>
        {
            sc.Item().AlignRight().Text($"For {shopName}").FontSize(8.5f).Bold();
            sc.Item().Height(26);
            sc.Item().AlignRight().Width(130).LineHorizontal(0.75f).LineColor("#94a3b8");
            sc.Item().PaddingTop(2).AlignRight().Text("Authorised Signatory").FontSize(7.5f).Bold().FontColor("#475569");
        });
    }

    private static void RenderFooter(PageDescriptor page, string text)
    {
        page.Footer().AlignCenter().Row(fRow =>
        {
            fRow.RelativeItem().AlignLeft().Text(text).FontSize(7).FontColor("#94a3b8");
            fRow.RelativeItem().AlignRight().Text(x =>
            {
                x.Span("Page ").FontSize(7).FontColor("#94a3b8");
                x.CurrentPageNumber().FontSize(7).FontColor("#94a3b8");
                x.Span(" of ").FontSize(7).FontColor("#94a3b8");
                x.TotalPages().FontSize(7).FontColor("#94a3b8");
            });
        });
    }

    private static IContainer HeaderCell(IContainer cell) =>
        cell.Background("#f1f5f9").BorderBottom(1.5f).BorderColor("#64748b").PaddingVertical(4).PaddingHorizontal(3);

    private static IContainer BodyCell(IContainer cell) =>
        cell.BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(4).PaddingHorizontal(3);
}
