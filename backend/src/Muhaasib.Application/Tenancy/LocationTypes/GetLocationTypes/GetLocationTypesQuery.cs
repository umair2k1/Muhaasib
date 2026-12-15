using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.LocationTypes.GetLocationTypes;

public record GetLocationTypesQuery(bool IncludeInactive = false)
    : IRequest<IReadOnlyList<LocationTypeDto>>, IReadOnlyRequest;
