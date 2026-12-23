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
    public const string RedactedEmailValue = "[EMAIL_REDACTED]";
    public const string RedactedPhoneValue = "[PHONE_REDACTED]";
    public const string RedactedAadhaarValue = "[AADHAAR_REDACTED]";
    public const string RedactedPanValue = "[PAN_REDACTED]";
    public const string RedactedGstinValue = "[GSTIN_REDACTED]";
    public const string RedactedUpiValue = "[UPI_REDACTED]";

    private static readonly string[] SensitiveKeySubstrings =
    [
        "password",
        "passwd",
        "pwd",
        "passphrase",
        "secret",
        "token",
        "jwt",
        "bearer",
        "authorization",
        "cookie",
        "api_key",
        "apikey",
        "access_key",
        "accesskey",
        "signing_key",
        "signingkey",
        "encryption_key",
        "encryptionkey",
        "master_key",
        "masterkey",
        "recovery_key",
        "recoverykey",
        "recovery_code",
        "recoverycode",
        "backup_key",
        "backupkey",
        "wrapped_key",
        "wrappedkey",
        "wrapped_dek",
        "wrappeddek",
        "payload_dek",
        "payloaddek",
        "tenant_kek",
        "tenantkek",
        "recovery_kek",
        "recoverykek",
        "key_material",
        "keymaterial",
        "private_key",
        "privatekey",
        "connection_string",
        "connectionstring",
        "mnemonic",
        "seed_phrase",
        "seedphrase",
        "card_number",
        "cardnumber",
        "cvv",
        "cvc",
        "pin"
    ];

    public static readonly string[] PiiKeyNormalizedNames =
    [
        "phone",
        "phonenumber",
        "mobile",
        "mobilenumber",
        "contactnumber",
        "email",
        "emailaddress",
        "address",
        "street",
        "streetaddress",
        "pincode",
        "postalcode",
        "customername",
        "customerphone",
        "customeremail",
        "customeraddress",
        "fullname",
        "pan",
        "pannumber",
        "aadhaar",
        "aadhaarnumber",
        "aadhar",
        "aadharnumber",
        "gstin",
        "upiid",
        "vpa",
        "bankaccount",
        "bankaccountnumber",
        "accountnumber",
        "ifsc",
        "ifsccode"
    ];

    private static readonly HashSet<string> PiiKeySet = new(PiiKeyNormalizedNames, StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"(?i)\b(Bearer|Basic)\s+[A-Za-z0-9\-._~+/=]{6,}")]
    private static partial Regex AuthSchemePattern();

    [GeneratedRegex(@"(?i)(?<![A-Za-z0-9.\-_])[A-Za-z0-9.\-_]{2,}@(?:upi|ybl|okaxis|okhdfcbank|okicici|oksbi|paytm|ibl|axl|apl|fbl|icici|sbi|hdfcbank|kotak|axisbank)(?![A-Za-z0-9.\-_])")]
    private static partial Regex UpiVpaPattern();

    [GeneratedRegex(@"(?i)(?<![A-Za-z0-9._%+-])[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}(?![A-Za-z0-9._%+-])")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])\d{2}[A-Z]{5}\d{4}[A-Z][1-9A-Z]Z[0-9A-Z](?![A-Za-z0-9])")]
    private static partial Regex GstinPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z]{5}\d{4}[A-Z](?![A-Za-z0-9])")]
    private static partial Regex PanPattern();

    [GeneratedRegex(@"(?<![A-Za-z0-9\-.])\d{4}[\s-]\d{4}[\s-]\d{4}(?![A-Za-z0-9\-.])")]
    private static partial Regex AadhaarPattern();

    // Matches Indian/international phone numbers (+91 98765 43210, 98765-43210, 9876543210)
    // while avoiding UUIDs, ISO timestamps, and decimal monetary values.
    [GeneratedRegex(@"(?<![A-Za-z0-9_\-.])(?:\+\d{1,3}[\s-]?)?(?:\d{5}[\s-]\d{5}|\d{3}[\s-]\d{3}[\s-]\d{4}|\d{10,12})(?![A-Za-z0-9_\-.])")]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"(?i)\b(passphrase|recovery_passphrase|recoveryPassphrase|replacement_recovery_passphrase|replacementRecoveryPassphrase|seed_phrase|seedPhrase|mnemonic)(?>\s*)([=:])(?>\s*)(?!""|'|\[REDACTED\])(?>\)+(?=[^\s,;}\]\)\r\n])|[^\s,;}\]\)\r\n])+(?:(?>\s+)(?![{\[\(<""']|[A-Za-z0-9_.-]+(?>\s*)[=:])(?>\)+(?=[^\s,;}\]\)\r\n])|[^\s,;}\]\)\r\n])+)*")]
    private static partial Regex UnquotedMultiwordSecretPattern();

    [GeneratedRegex(@"(?i)\b(password|passwd|pwd|passphrase|recovery_passphrase|recoveryPassphrase|replacement_recovery_passphrase|replacementRecoveryPassphrase|secret|token|refresh_token|refreshToken|access_token|accessToken|api_key|apiKey|access_key|accessKey|signing_key|signingKey|encryption_key|encryptionKey|master_key|masterKey|recovery_key|recoveryKey|recovery_code|recoveryCode|backup_key|backupKey|wrapped_key|wrappedKey|wrapped_dek|wrappedDek|payload_dek|payloadDek|tenant_kek|tenantKek|recovery_kek|recoveryKek|key_material|keyMaterial|private_key|privateKey|connection_string|connectionString|mnemonic|seed_phrase|seedPhrase|card_number|cardNumber|cvv|cvc|jwt|bearer|authorization|cookie|pin)([""']?)\s*([=:])\s*(?:""(?:\\.|[^""\\])*(?:""|$)|'(?:\\.|[^'\\])*(?:'|$)|\[REDACTED\]|[^\s,;}\]]+)")]
    private static partial Regex KeyValueSecretPattern();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}")]
    private static partial Regex JwtTokenPattern();

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----(?:(?!(?:-----BEGIN |-----END ))[\s\S])*-----END [A-Z0-9 ]*PRIVATE KEY-----")]
    private static partial Regex PemPrivateKeyPattern();

    [GeneratedRegex(@"(?i)\b(postgres(?:ql)?://[^:\s/@]+:)[^@\s/]+(@)")]
    private static partial Regex DbUriPasswordPattern();

    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        if (string.Equals(key, "dek", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "kek", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var needle in SensitiveKeySubstrings)
        {
            if (key.Contains(needle, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsPiiKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return false;

        var normalized = key.Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Trim();

        return PiiKeySet.Contains(normalized);
    }

    public static string RedactText(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var cleaned = input.Replace("\0", string.Empty, StringComparison.Ordinal);
        var sanitized = PemPrivateKeyPattern().Replace(cleaned, RedactedValue);
        sanitized = DbUriPasswordPattern().Replace(sanitized, "$1" + RedactedValue + "$2");
        sanitized = AuthSchemePattern().Replace(sanitized, "$1 " + RedactedValue);
        sanitized = JwtTokenPattern().Replace(sanitized, RedactedValue);
        sanitized = UnquotedMultiwordSecretPattern().Replace(sanitized, m => $"{m.Groups[1].Value}{m.Groups[2].Value}{RedactedValue}");
        sanitized = KeyValueSecretPattern().Replace(sanitized, m =>
            m.Groups[2].Length > 0
                ? $"{m.Groups[1].Value}{m.Groups[2].Value}{m.Groups[3].Value}{m.Groups[2].Value}{RedactedValue}{m.Groups[2].Value}"
                : $"{m.Groups[1].Value}{m.Groups[3].Value}{RedactedValue}");
        return sanitized;
    }

    public static string MaskPiiText(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var sanitized = GstinPattern().Replace(input, RedactedGstinValue);
        sanitized = PanPattern().Replace(sanitized, RedactedPanValue);
        sanitized = UpiVpaPattern().Replace(sanitized, RedactedUpiValue);
        sanitized = EmailPattern().Replace(sanitized, RedactedEmailValue);
        sanitized = AadhaarPattern().Replace(sanitized, RedactedAadhaarValue);
        sanitized = PhonePattern().Replace(sanitized, RedactedPhoneValue);
        return sanitized;
    }

    public static string RedactDiagnosticsText(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        return MaskPiiText(RedactText(input));
    }

    public static string? RedactDiagnosticsNullableText(string? input, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var redacted = RedactDiagnosticsText(input.Trim());
        return redacted.Length <= maxLength ? redacted : redacted[..maxLength];
    }

    public static string? RedactNullableText(string? input, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var redacted = RedactText(input.Trim());
        return redacted.Length <= maxLength ? redacted : redacted[..maxLength];
    }

    public static string? RedactJson(string? rawJson) => RedactJsonInternal(rawJson, redactPii: false);

    public static string? RedactDiagnosticsJson(string? rawJson) => RedactJsonInternal(rawJson, redactPii: true);

    private static string? RedactJsonInternal(string? rawJson, bool redactPii)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteRedactedElement(writer, doc.RootElement, redactPii);
            }
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static void WriteRedactedElement(Utf8JsonWriter writer, JsonElement element, bool redactPii)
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
                    if (IsSensitiveKey(prop.Name) || (redactPii && IsPiiKey(prop.Name)))
                    {
                        writer.WriteStringValue(RedactedValue);
                    }
                    else
                    {
                        WriteRedactedElement(writer, prop.Value, redactPii);
                    }
                }
                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteRedactedElement(writer, item, redactPii);
                }
                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                var str = (element.GetString() ?? string.Empty).Replace("\0", string.Empty, StringComparison.Ordinal);
                writer.WriteStringValue(redactPii ? RedactDiagnosticsText(str) : RedactText(str));
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }
}
