using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Sales.Warranties.GetWarrantyById;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.Warranties.ActivateWarranty;

public class ActivateWarrantyHandler : IRequestHandler<ActivateWarrantyCommand, WarrantyRegistrationDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;

    public ActivateWarrantyHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
    }

    public async Task<WarrantyRegistrationDto> Handle(ActivateWarrantyCommand request, CancellationToken ct)
    {
        var registration = await _db.Set<WarrantyRegistration>()
            .FirstOrDefaultAsync(w => w.Id == request.RegistrationId, ct)
            ?? throw new DomainException("warranty_registration_not_found",
                $"Warranty registration '{request.RegistrationId}' was not found.");

        var now = _clock.UtcNow;
        var businessDate = _clock.BusinessDate;

        registration.ActivateWarranty(_scope.UserId, now, businessDate, request.WarrantyMonthsOverride);

        await _audit.WriteAsync(
            registration.BranchId,
            "warranty.activated",
            "WarrantyRegistration",
            registration.Id.ToString(),
            new
            {
                registration.SaleId,
                registration.SaleItemId,
                registration.SerialNumber,
                registration.WarrantyStatus,
                registration.WarrantyStartDate,
                registration.WarrantyEndDate,
                ActivatedByUserId = _scope.UserId,
                ActivatedAt = now
            },
            ct);

        await _db.SaveChangesAsync(ct);

        return await GetWarrantyByIdHandler.ReadByIdAsync(_db, registration.Id, ct);
    }
}
