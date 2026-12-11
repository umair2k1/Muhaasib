using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.Branches.GetBranches;

public record GetBranchesQuery : IRequest<IReadOnlyList<BranchDto>>, IReadOnlyRequest;
