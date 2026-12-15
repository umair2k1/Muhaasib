using System.Text.Json;
using System.Text.RegularExpressions;

namespace Muhaasib.Domain.Platform;

/// <summary>
/// Redacts secrets, credentials, tokens, encryption keys, and sensitive payment identifiers
/// from structured logs and persisted client diagnostic reports.
/// </summary>
public static partial class LogRedactor
{
    public const string RedactedValue = "[REDACTED]";

    private static readonly string[] SensitiveKeySubstrings =
    [
        "password",
        "passwd",
        "pwd",
        "secret",
        "token",
        "jwt",
        "bearer",
        "authorization",
        "cookie",
        "api_key",
        "apikey",
        "signing_key",
        "signingkey",
        "encryption_key",
        "encryptionkey",
        "private_key",
        "privatekey",
        "card_number",
        "cardnumber",
        "cvv",
        "cvc",
        "pin"
    ];

    [GeneratedRegex(@"(?i)\b(Bearer|Basic)\s+[A-Za-z0-9\-._~+/=]{6,}")]
    private static partial Regex AuthSchemePattern();

    [GeneratedRegex(@"(?i)\b(password|passwd|pwd|secret|token|refresh_token|refreshToken|access_token|accessToken|api_key|apiKey|signing_key|signingKey|encryption_key|encryptionKey|private_key|privateKey|card_number|cardNumber|cvv|cvc|jwt|bearer|authorization|cookie|pin)([""']?)\s*([=:])\s*(?:""(?:\\.|[^""\\])*(?:""|$)|'(?:\\.|[^'\\])*(?:'|$)|\[REDACTED\]|[^\s,;}\]]+)")]
    private static partial Regex KeyValueSecretPattern();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}")]
    private static partial Regex JwtTokenPattern();

    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        foreach (var needle in SensitiveKeySubstrings)
        {
            if (key.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static string RedactText(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var cleaned = input.Replace("\0", string.Empty, StringComparison.Ordinal);
        var sanitized = AuthSchemePattern().Replace(cleaned, "$1 " + RedactedValue);
        sanitized = JwtTokenPattern().Replace(sanitized, RedactedValue);
        sanitized = KeyValueSecretPattern().Replace(sanitized, m =>
            m.Groups[2].Length > 0
                ? $"{m.Groups[1].Value}{m.Groups[2].Value}{m.Groups[3].Value}{m.Groups[2].Value}{RedactedValue}{m.Groups[2].Value}"
                : $"{m.Groups[1].Value}{m.Groups[3].Value}{RedactedValue}");
        return sanitized;
    }

    public static string? RedactNullableText(string? input, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var redacted = RedactText(input.Trim());
        return redacted.Length <= maxLength ? redacted : redacted[..maxLength];
    }

    public static string? RedactJson(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteRedactedElement(writer, doc.RootElement);
            }
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static void WriteRedactedElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var prop in element.EnumerateObject())
                {
                    if (prop.Name.Contains('\0'))
                    {
                        continue;
                    }
                    writer.WritePropertyName(prop.Name);
                    if (IsSensitiveKey(prop.Name))
                    {
                        writer.WriteStringValue(RedactedValue);
                    }
                    else
                    {
                        WriteRedactedElement(writer, prop.Value);
                    }
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteRedactedElement(writer, item);
                }
                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                var str = element.GetString() ?? string.Empty;
                writer.WriteStringValue(RedactText(str.Replace("\0", string.Empty, StringComparison.Ordinal)));
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }
}
