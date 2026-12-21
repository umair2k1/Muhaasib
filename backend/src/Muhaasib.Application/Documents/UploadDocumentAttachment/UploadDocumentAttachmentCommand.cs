using System.Text.Json.Serialization;
using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Documents.UploadDocumentAttachment;

public sealed record UploadDocumentAttachmentCommand(
    string OwnerType,
    Guid OwnerId,
    [property: JsonIgnore] byte[] FileBytes,
    string FileSha256,
    string OriginalFileName,
    string DeclaredContentType) : IRequest<DocumentAttachmentDto>, IIdempotentRequest, IReadCommittedWriteRequest
{
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "documents.upload";
    public bool IdempotencyRequired => false;
}
