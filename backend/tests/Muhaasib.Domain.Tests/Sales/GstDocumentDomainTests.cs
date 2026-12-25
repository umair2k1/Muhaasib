using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Domain.Tests.Sales;

public class GstDocumentDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 25);

    [Theory]
    [InlineData(DocumentSeriesCodes.BillOfSupply, "B01/BS2627/00001")]
    [InlineData(DocumentSeriesCodes.CashMemo, "B01/CM2627/00001")]
    [InlineData(DocumentSeriesCodes.Quotation, "B01/QT2627/00001")]
    [InlineData(DocumentSeriesCodes.DeliveryChallan, "B01/DC2627/00001")]
    [InlineData(DocumentSeriesCodes.PaymentReceipt, "B01/PR2627/00001")]
    [InlineData(DocumentSeriesCodes.CreditNote, "B01/CN2627/00001")]
    [InlineData(DocumentSeriesCodes.DebitNote, "B01/DN2627/00001")]
    public void FormatDocumentNumber_AllSeries_AreRule46bCompliantMax16Chars(string docCode, string expected)
    {
        var num = InvoiceNumberFormatter.FormatDocumentNumber("B01", docCode, "26-27", 1);

        num.Should().Be(expected);
        num.Length.Should().BeLessThanOrEqualTo(16);
        InvoiceNumberFormatter.SeriesKeyFor(docCode, "26-27").Should().Be($"{docCode}-FY26-27");
    }

    [Fact]
    public void FormatDocumentNumber_Exceeding16Chars_Throws()
    {
        var act = () => InvoiceNumberFormatter.FormatDocumentNumber("B01", "CN", "26-27", 123456);
        act.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("invoice_number_exceeds_rule46b");
    }

    [Fact]
    public void CreditNote_NoBillReturn_RequiresApprovalAndEvidence()
    {
        var missingApproval = () => CreditNote.Create(
            Guid.NewGuid(), Guid.NewGuid(), "B01/CN2627/00001", Today,
            originalSaleId: null, originalInvoiceNumber: null, saleExchangeId: null,
            customerId: null, customerName: "Walk-in", customerGstin: null,
            placeOfSupplyStateCode: "29", isInterState: false,
            isNoBillReturn: true, noBillApprovalRequestId: null, evidenceNotes: "Photo attached",
            reason: "Defective", 100m, 9m, 9m, 0m, 118m, Guid.NewGuid(), Now);
        missingApproval.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("no_bill_return_approval_required");

        var missingEvidence = () => CreditNote.Create(
            Guid.NewGuid(), Guid.NewGuid(), "B01/CN2627/00001", Today,
            originalSaleId: null, originalInvoiceNumber: null, saleExchangeId: null,
            customerId: null, customerName: "Walk-in", customerGstin: null,
            placeOfSupplyStateCode: "29", isInterState: false,
            isNoBillReturn: true, noBillApprovalRequestId: Guid.NewGuid(), evidenceNotes: "  ",
            reason: "Defective", 100m, 9m, 9m, 0m, 118m, Guid.NewGuid(), Now);
        missingEvidence.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("no_bill_return_evidence_required");

        var valid = CreditNote.Create(
            Guid.NewGuid(), Guid.NewGuid(), "B01/CN2627/00001", Today,
            originalSaleId: null, originalInvoiceNumber: null, saleExchangeId: null,
            customerId: null, customerName: "Walk-in", customerGstin: null,
            placeOfSupplyStateCode: "27", isInterState: true,
            isNoBillReturn: true, noBillApprovalRequestId: Guid.NewGuid(), evidenceNotes: "Serial verified against warranty card",
            reason: "Defective", 100m, 0m, 0m, 18m, 118m, Guid.NewGuid(), Now);
        valid.IsInterState.Should().BeTrue();
        valid.TotalIgst.Should().Be(18m);
    }

    [Fact]
    public void PaymentReceipt_RequiresExactlyOneSourcePayment()
    {
        var neither = () => PaymentReceipt.Create(
            Guid.NewGuid(), Guid.NewGuid(), "B01/PR2627/00001", Today,
            null, null, null, null, null, "Walk-in", "Cash", 100m, null, Guid.NewGuid(), Now);
        neither.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("invalid_receipt_source");

        var both = () => PaymentReceipt.Create(
            Guid.NewGuid(), Guid.NewGuid(), "B01/PR2627/00001", Today,
            Guid.NewGuid(), Guid.NewGuid(), null, null, null, "Walk-in", "Cash", 100m, null, Guid.NewGuid(), Now);
        both.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("invalid_receipt_source");
    }

    [Fact]
    public void DeliveryChallan_TracksTotalsAndPreventsDoubleCancel()
    {
        var dc = DeliveryChallan.Create(
            Guid.NewGuid(), Guid.NewGuid(), "B01/DC2627/00001", Today,
            "onapproval", null, "Acme Traders", null, "Main Rd", "29",
            "KA01AB1234", "Self", "Sample dispatch", Guid.NewGuid(), Now);
        dc.ChallanType.Should().Be(DeliveryChallanType.OnApproval);
        dc.AddItem(DeliveryChallanItem.Create(dc.TenantId, dc.Id, null, null, "Cooker", "7615", 3, 500m));
        dc.TotalQty.Should().Be(3);
        dc.DeclaredValue.Should().Be(1500m);

        dc.Cancel("Customer cancelled");
        dc.Status.Should().Be(DeliveryChallanStatus.Cancelled);

        var secondCancel = () => dc.Cancel("Again");
        secondCancel.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("challan_not_issued");
    }

    [Fact]
    public void DebitNote_RejectsInvalidSettlementOrZeroGrandTotal()
    {
        var badSettlement = () => DebitNote.Create(
            Guid.NewGuid(), Guid.NewGuid(), "B01/DN2627/00001", Today,
            Guid.NewGuid(), null, null, Guid.NewGuid(), "Vendor", null, null, null,
            "29", false, "Invalid", "Return", null, 1, 100m, 9m, 9m, 0m, 118m, Guid.NewGuid(), Now);
        badSettlement.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("invalid_settlement_type");

        var zeroTotal = () => DebitNote.Create(
            Guid.NewGuid(), Guid.NewGuid(), "B01/DN2627/00001", Today,
            Guid.NewGuid(), null, null, Guid.NewGuid(), "Vendor", null, null, null,
            "29", false, SettlementType.PayableDeduction, "Return", null, 1, 0m, 0m, 0m, 0m, 0m, Guid.NewGuid(), Now);
        zeroTotal.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("invalid_debit_note_amount");
    }

    [Fact]
    public void Gstr1CsvWriter_NeutralizesFormulaInjection()
    {
        Muhaasib.Application.Reporting.Gstr1Export.Gstr1CsvWriter.Escape("=SUM(A1)")
            .Should().Be("'=SUM(A1)");
        Muhaasib.Application.Reporting.Gstr1Export.Gstr1CsvWriter.Escape("+cmd|' /C calc'!A0")
            .Should().Be("'+cmd|' /C calc'!A0");
    }

    [Fact]
    public void GstValidators_RejectOutOfRangeRates_NulBytes_AndMaxDate()
    {
        var cnValidator = new Muhaasib.Application.Sales.CreditNotes.CreateCreditNoteValidator();
        var badRateCn = new Muhaasib.Application.Sales.CreditNotes.CreateCreditNoteCommand(
            null, null, null, null, null, "Bad rate",
            IsNoBillReturn: true, NoBillApprovalRequestId: Guid.NewGuid(), EvidenceNotes: "Proof",
            NoBillLines: new[]
            {
                new Muhaasib.Application.Sales.CreditNotes.NoBillReturnLineInput(
                    null, null, "Item\0Bad", "Cat", "7615", 105.123m, 1, 100m)
            });
        cnValidator.Validate(badRateCn).IsValid.Should().BeFalse();

        var approvalValidator = new Muhaasib.Application.Approvals.CreateApprovalRequest.CreateApprovalRequestValidator();
        var badApproval = new Muhaasib.Application.Approvals.CreateApprovalRequest.CreateApprovalRequestCommand(
            Muhaasib.Domain.Approvals.ApprovalOperationTypes.NoBillReturn, "CreditNote", "pending",
            RequestedValue: null, BaselineValue: null, RequestReason: "Lost receipt", MetadataJson: null);
        approvalValidator.Validate(badApproval).IsValid.Should().BeFalse();

        var gstr1Validator = new Muhaasib.Application.Reporting.Gstr1Export.GetGstr1ExportValidator();
        gstr1Validator.Validate(new Muhaasib.Application.Reporting.Gstr1Export.GetGstr1ExportQuery(
            new DateOnly(2026, 12, 1), DateOnly.MaxValue)).IsValid.Should().BeFalse();
    }
}
