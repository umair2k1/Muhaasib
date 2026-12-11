using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.Branches.GetBranchById;

public record GetBranchByIdQuery(Guid Id) : IRequest<BranchDto>, IReadOnlyRequest;
