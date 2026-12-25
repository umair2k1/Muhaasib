using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.GetSaleById;

public record GetSaleByIdQuery(Guid Id) : IRequest<SaleDetailDto>, IRepeatableReadRequest;

public record SaleLineDto(
    Guid Id,
    string ItemName,
    string Category,
    decimal Qty,
    decimal PricePerUnit,
    decimal Taxable,
    decimal Cgst,
    decimal Sgst,
    bool IsGift,
    string? Imei,
    string? HsnSnapshot,
    string SerialStatus = SerialRegistrationStatus.NotRequired,
    decimal ListPricePerUnit = 0m,
    decimal DiscountAmount = 0m,
    decimal DiscountPercent = 0m,
    decimal LineTotal = 0m,
    bool IsSavingsSpecialPriceApplied = false,
    decimal? SavingsSpecialPriceSnapshot = null,
    string UnitOfMeasure = "pcs",
    decimal? EnteredQty = null,
    string? EnteredUnit = null,
    decimal Igst = 0m,
    decimal GstRateSnapshot = 0m);

public record PaymentRecordDto(
    Guid Id,
    decimal Amount,
    string PaymentMode,
    DateOnly PaymentDate,
    string? OperationId = null);

public record SaleDetailDto(
    Guid Id,
    string InvoiceNumber,
    string InvoiceType,
    DateTimeOffset SaleDate,
    Guid? CustomerId,
    string CustomerName,
    string? CustomerGstin,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal GrandTotal,
    decimal Discount,
    decimal AmountPaid,
    decimal Balance,
    string Status,
    string? PaymentMode,
    string? GiftDetailsJson,
    string? Description,
    Guid? ConvertedFromEstimateId,
    Guid? LinkedTaxInvoiceId,
    IReadOnlyList<SaleLineDto> Items,
    IReadOnlyList<PaymentRecordDto> Payments,
    Guid BranchId = default,
    decimal ExchangeCreditApplied = 0m,
    DateOnly? DueDate = null,
    decimal SavingsBenefitDiscountAmount = 0m,
    decimal SavingsBenefitPercent = 0m,
    decimal TotalIgst = 0m,
    string? PlaceOfSupplyStateCode = null);

public class GetSaleByIdHandler : IRequestHandler<GetSaleByIdQuery, SaleDetailDto>
{
    private readonly IAppDbContext _db;

    public GetSaleByIdHandler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<SaleDetailDto> Handle(GetSaleByIdQuery request, CancellationToken ct) =>
        await ReadDetailAsync(_db, request.Id, ct);

    public static async Task<SaleDetailDto> ReadDetailAsync(IAppDbContext db, Guid saleId, CancellationToken ct)
    {
        var row = await db.Set<Sale>()
            .AsNoTracking()
            .Where(s => s.Id == saleId)
            .Select(s => new
            {
                s.Id,
                s.InvoiceNumber,
                s.InvoiceType,
                s.SaleDate,
                s.CustomerId,
                CustomerName = s.CustomerName ?? "",
                s.CustomerGstin,
                s.TotalTaxable,
                s.TotalCgst,
                s.TotalSgst,
                s.TotalIgst,
                s.PlaceOfSupplyStateCode,
                s.GrandTotal,
                s.Discount,
                s.AmountPaid,
                s.ExchangeCreditApplied,
                s.Status,
                s.PaymentMode,
                s.GiftDetailsJson,
                s.Description,
                s.ConvertedFromEstimateId,
                s.LinkedTaxInvoiceId,
                s.BranchId,
                s.DueDate,
                s.SavingsBenefitDiscountAmount,
                s.SavingsBenefitPercent,
                Items = s.Items.Select(i => new SaleLineDto(
                    i.Id,
                    i.ItemName,
                    i.Category,
                    i.Qty,
                    i.PricePerUnit,
                    i.Taxable,
                    i.Cgst,
                    i.Sgst,
                    i.IsGift,
                    i.Imei,
                    i.HsnSnapshot,
                    i.SerialStatus,
                    i.ListPricePerUnit,
                    i.DiscountAmount,
                    i.DiscountPercent,
                    i.Taxable + i.Cgst + i.Sgst + i.Igst,
                    i.IsSavingsSpecialPriceApplied,
                    i.SavingsSpecialPriceSnapshot,
                    i.UnitOfMeasureSnapshot,
                    i.EnteredQty,
                    i.EnteredUnit,
                    i.Igst,
                    i.GstRateSnapshot)).ToList(),
                Payments = db.Set<CustomerPayment>()
                    .Where(p => p.SaleId == s.Id)
                    .OrderBy(p => p.CreatedAt)
                    .Select(p => new PaymentRecordDto(p.Id, p.Amount, p.PaymentMode, p.PaymentDate, p.OperationId))
                    .ToList()
            })
            .FirstOrDefaultAsync(ct);

        if (row is null)
        {
            throw new DomainValidationException("sale_not_found", $"Sale with id '{saleId}' was not found.");
        }

        return new SaleDetailDto(
            row.Id,
            row.InvoiceNumber,
            row.InvoiceType,
            row.SaleDate,
            row.CustomerId,
            row.CustomerName,
            row.CustomerGstin,
            row.TotalTaxable,
            row.TotalCgst,
            row.TotalSgst,
            row.GrandTotal,
            row.Discount,
            row.AmountPaid,
            Math.Max(0m, row.GrandTotal - row.AmountPaid - row.ExchangeCreditApplied),
            row.Status,
            row.PaymentMode,
            row.GiftDetailsJson,
            row.Description,
            row.ConvertedFromEstimateId,
            row.LinkedTaxInvoiceId,
            row.Items,
            row.Payments,
            row.BranchId,
            row.ExchangeCreditApplied,
            row.DueDate,
            row.SavingsBenefitDiscountAmount,
            row.SavingsBenefitPercent,
            row.TotalIgst,
            row.PlaceOfSupplyStateCode
        );
    }
}
