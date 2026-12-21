using System.Security.Cryptography;
using System.Text;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Documents;

/// <summary>
/// Server-side validation for uploaded/archived document binaries: allowed MIME types,
/// strict magic-byte signature verification, max size enforcement, and filename sanitization.
/// </summary>
public static class DocumentFileValidator
{
    public const long DefaultMaxSizeBytes = 10L * 1024 * 1024; // 10 MiB

    public static readonly IReadOnlySet<string> AllowedContentTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp",
        "application/pdf"
    };

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] PdfSignature = [0x25, 0x50, 0x44, 0x46, 0x2D]; // "%PDF-"
    private static readonly byte[] RiffSignature = [0x52, 0x49, 0x46, 0x46]; // "RIFF"
    private static readonly byte[] WebpSignature = [0x57, 0x45, 0x42, 0x50]; // "WEBP"

    public static bool IsAllowedContentType(string? contentType) =>
        !string.IsNullOrWhiteSpace(contentType) && AllowedContentTypes.Contains(contentType.Trim());

    public static string ValidateAndComputeSha256(
        byte[]? content,
        string? declaredContentType,
        long maxSizeBytes = DefaultMaxSizeBytes)
    {
        if (content is null || content.Length == 0)
            throw new DomainValidationException("attachment_empty", "Attachment file cannot be empty.");

        if (maxSizeBytes <= 0)
            maxSizeBytes = DefaultMaxSizeBytes;

        if (content.LongLength > maxSizeBytes)
        {
            var maxMb = Math.Round(maxSizeBytes / (1024d * 1024d), 2);
            throw new DomainValidationException("attachment_too_large", $"Attachment exceeds maximum allowed size of {maxMb} MB.");
        }

        if (string.IsNullOrWhiteSpace(declaredContentType) || !IsAllowedContentType(declaredContentType))
        {
            throw new DomainValidationException(
                "attachment_invalid_type",
                "Only JPEG, PNG, WebP images and PDF documents are allowed.");
        }

        var canonicalType = declaredContentType.Trim().ToLowerInvariant();
        if (!MatchesMagicBytes(content, canonicalType))
        {
            throw new DomainValidationException(
                "attachment_magic_bytes_mismatch",
                "File content does not match its declared MIME type.");
        }

        return ComputeSha256Hex(content);
    }

    public static bool MatchesMagicBytes(ReadOnlySpan<byte> bytes, string contentType) =>
        contentType.Trim().ToLowerInvariant() switch
        {
            "image/png" => bytes.StartsWith(PngSignature),
            "image/jpeg" => bytes.StartsWith(JpegSignature),
            "application/pdf" => bytes.StartsWith(PdfSignature),
            "image/webp" => bytes.Length >= 12
                            && bytes[..4].SequenceEqual(RiffSignature)
                            && bytes.Slice(8, 4).SequenceEqual(WebpSignature),
            _ => false
        };

    public static string ComputeSha256Hex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string SanitizeFileName(string? rawFileName, string canonicalContentType)
    {
        var fallback = $"document{ExtensionForContentType(canonicalContentType)}";
        if (string.IsNullOrWhiteSpace(rawFileName))
            return fallback;

        // Strip any Unix or Windows path segments before normalizing characters.
        var lastSep = rawFileName.LastIndexOfAny(['/', '\\']);
        var nameOnly = lastSep >= 0 ? rawFileName[(lastSep + 1)..] : rawFileName;

        var sb = new StringBuilder(Math.Min(nameOnly.Length, DocumentAttachment.MaxFileNameLength));
        foreach (var ch in nameOnly)
        {
            if (char.IsControl(ch) || ch is '"' or '<' or '>' or '|' or ':' or '*' or '?')
                continue;
            sb.Append(ch);
        }

        var cleaned = TrimBoundaryWhitespaceAndDots(sb.ToString());
        if (string.IsNullOrWhiteSpace(cleaned))
            return fallback;

        if (cleaned.Length > DocumentAttachment.MaxFileNameLength)
        {
            var ext = ExtensionForContentType(canonicalContentType);
            var maxBase = Math.Max(1, DocumentAttachment.MaxFileNameLength - ext.Length);
            if (maxBase < cleaned.Length && char.IsHighSurrogate(cleaned[maxBase - 1]))
            {
                maxBase = Math.Max(1, maxBase - 1);
            }
            var basePart = TrimBoundaryWhitespaceAndDots(cleaned[..maxBase]);
            cleaned = string.IsNullOrWhiteSpace(basePart) ? fallback : basePart + ext;
        }

        return cleaned;
    }

    private static string TrimBoundaryWhitespaceAndDots(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && (char.IsWhiteSpace(value[start]) || value[start] == '.'))
            start++;
        while (end > start && (char.IsWhiteSpace(value[end - 1]) || value[end - 1] == '.'))
            end--;
        return start == 0 && end == value.Length ? value : value[start..end];
    }

    public static string ExtensionForContentType(string canonicalContentType) =>
        canonicalContentType.Trim().ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "application/pdf" => ".pdf",
            _ => ".bin"
        };
}
