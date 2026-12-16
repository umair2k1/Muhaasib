using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Security.GetKeyStatus;

public record GetKeyStatusQuery : IRequest<IReadOnlyList<TenantEncryptionKeyDto>>, IRequiresOwner, IReadOnlyRequest;
