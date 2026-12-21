using System.Text.Json.Serialization;
using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Documents.ArchiveGeneratedDocument;

public sealed record ArchiveGeneratedDocumentCommand(
    string OwnerType,
    Guid OwnerId,
    [property: JsonIgnore] byte[] FileBytes,
    string FileSha256,
    string OriginalFileName,
    string DeclaredContentType = "application/pdf") : IRequest<DocumentAttachmentDto>, IIdempotentRequest, IReadCommittedWriteRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "documents.archive";
    public bool IdempotencyRequired => false;
}
