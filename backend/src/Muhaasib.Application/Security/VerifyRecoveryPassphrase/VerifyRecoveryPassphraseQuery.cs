using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Security.VerifyRecoveryPassphrase;

public record VerifyRecoveryPassphraseQuery(string RecoveryPassphrase, int? KeyVersion = null)
    : IRequest<RecoveryVerificationResult>, IRequiresOwner, IReadOnlyRequest;
