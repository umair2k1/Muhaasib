using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.SetSaleDueDate;

public class SetSaleDueDateHandler : IRequestHandler<SetSaleDueDateCommand, SaleDueDateResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;

    public SetSaleDueDateHandler(IAppDbContext db, IAccessScope scope, IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
    }

    public async Task<SaleDueDateResult> Handle(SetSaleDueDateCommand request, CancellationToken ct)
    {
        var sale = await _db.Set<Sale>()
            .FirstOrDefaultAsync(s => s.Id == request.SaleId, ct)
            ?? throw new DomainValidationException("sale_not_found", $"Sale with id '{request.SaleId}' was not found.");

        CustomerPaymentAllocationHelper.EnsureBranchAccessible(
            _scope,
            sale.BranchId,
            "You do not have access to the branch for this sale.");

        var previousDueDate = sale.DueDate;
        sale.SetDueDate(request.DueDate);

        if (previousDueDate != sale.DueDate)
        {
            await _audit.WriteAsync(
                sale.BranchId,
                "sale.due_date_updated",
                "Sale",
                sale.Id.ToString(),
                new
                {
                    invoiceNumber = sale.InvoiceNumber,
                    previousDueDate,
                    newDueDate = sale.DueDate
                },
                ct);
        }

        await _db.SaveChangesAsync(ct);
        return new SaleDueDateResult(sale.Id, sale.InvoiceNumber, sale.DueDate);
    }
}
