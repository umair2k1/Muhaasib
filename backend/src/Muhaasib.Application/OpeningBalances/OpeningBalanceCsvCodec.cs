using System.Text;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.OpeningBalances;

namespace Muhaasib.Application.OpeningBalances;

/// <summary>
/// RFC 4180 CSV reader/writer with UTF-8 BOM tolerance and spreadsheet formula-injection neutralization.
/// </summary>
public static class OpeningBalanceCsvCodec
{
    public sealed record ParsedTable(
        IReadOnlyList<string> Headers,
        IReadOnlyList<ParsedRow> Rows);

    public sealed record ParsedRow(
        int LineNumber,
        IReadOnlyDictionary<string, string> Cells);

    public static byte[] WriteUtf8(IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(EscapeCell)));
        foreach (var row in rows)
        {
            var cells = new string[headers.Count];
            for (var i = 0; i < headers.Count; i++)
            {
                cells[i] = i < row.Count ? EscapeCell(row[i] ?? string.Empty) : string.Empty;
            }
            sb.AppendLine(string.Join(",", cells));
        }

        // Emit UTF-8 without BOM for clean cross-platform parsing while preserving Unicode text.
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(sb.ToString());
    }

    public static ParsedTable ReadUtf8(byte[] data)
    {
        if (data is null || data.Length == 0)
            throw new DomainValidationException("opening_balance_file_empty", "Uploaded CSV file is empty.");
        if (data.Length > OpeningBalanceLimits.MaxFileSizeBytes)
            throw new DomainValidationException("opening_balance_file_too_large", $"File size exceeds {OpeningBalanceLimits.MaxFileSizeBytes / (1024 * 1024)} MB limit.");

        string content;
        try
        {
            var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            var offset = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF ? 3 : 0;
            content = encoding.GetString(data, offset, data.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            throw new DomainValidationException("invalid_opening_balance_file", "CSV file must be valid UTF-8 text.");
        }

        if (OpeningBalanceText.ContainsInvalidCharacters(content))
            throw new DomainValidationException("invalid_opening_balance_file", "CSV file contains invalid NUL or surrogate characters.");

        var rawRows = ParseRecords(content);
        if (rawRows.Count == 0)
            throw new DomainValidationException("opening_balance_file_empty", "CSV file does not contain a header row.");

        var headerRecord = rawRows[0];
        var headers = NormalizeHeaders(headerRecord.Fields);

        var rows = new List<ParsedRow>();
        for (var i = 1; i < rawRows.Count; i++)
        {
            var record = rawRows[i];
            if (record.Fields.All(string.IsNullOrWhiteSpace))
                continue;

            if (record.Fields.Count > headers.Count)
            {
                throw new DomainValidationException(
                    "invalid_opening_balance_file",
                    $"CSV line {record.StartLine} has {record.Fields.Count} fields, expected at most {headers.Count}. Quote values containing commas.");
            }

            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headers.Count; c++)
            {
                var value = c < record.Fields.Count ? record.Fields[c].Trim() : string.Empty;
                dict[headers[c]] = value;
            }

            rows.Add(new ParsedRow(record.StartLine, dict));
            if (rows.Count > OpeningBalanceLimits.MaxRowsPerBatch)
            {
                throw new DomainValidationException(
                    "opening_balance_too_many_rows",
                    $"CSV import exceeds maximum of {OpeningBalanceLimits.MaxRowsPerBatch} rows per batch.");
            }
        }

        return new ParsedTable(headers, rows);
    }

    public static string NormalizeHeader(string header)
    {
        var trimmed = (header ?? string.Empty).Trim();
        var sb = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToLowerInvariant(ch));
            else if (ch is '_' or '-' or ' ')
                sb.Append('_');
        }

        // Collapse repeated underscores
        var raw = sb.ToString();
        while (raw.Contains("__", StringComparison.Ordinal))
            raw = raw.Replace("__", "_", StringComparison.Ordinal);

        return raw.Trim('_');
    }

    public static string NeutralizeFormulaInjection(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        var first = value[0];
        if (first is '=' or '+' or '-' or '@' or '\t' or '\r')
            return "'" + value;
        return value;
    }

    private static string EscapeCell(string raw)
    {
        var safe = NeutralizeFormulaInjection(raw);
        var needsQuote = safe.Contains(',') || safe.Contains('"') || safe.Contains('\r') || safe.Contains('\n');
        return needsQuote ? $"\"{safe.Replace("\"", "\"\"")}\"" : safe;
    }

    private static List<string> NormalizeHeaders(IReadOnlyList<string> rawHeaders)
    {
        var headers = new List<string>(rawHeaders.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < rawHeaders.Count; i++)
        {
            var normalized = NormalizeHeader(rawHeaders[i]);
            if (string.IsNullOrWhiteSpace(normalized))
                throw new DomainValidationException("invalid_opening_balance_file", $"CSV header at column {i + 1} is blank.");
            if (!seen.Add(normalized))
                throw new DomainValidationException("invalid_opening_balance_file", $"CSV contains duplicate header column '{normalized}'.");
            headers.Add(normalized);
        }

        return headers;
    }

    private static List<(int StartLine, List<string> Fields)> ParseRecords(string content)
    {
        var result = new List<(int, List<string>)>();
        var currentFields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var justClosedQuote = false;
        var line = 1;
        var recordStartLine = 1;

        for (var i = 0; i < content.Length; i++)
        {
            var ch = content[i];

            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                        justClosedQuote = true;
                    }
                }
                else
                {
                    if (ch == '\r')
                    {
                        field.Append('\n');
                        if (i + 1 < content.Length && content[i + 1] == '\n') i++;
                        line++;
                    }
                    else if (ch == '\n')
                    {
                        field.Append('\n');
                        line++;
                    }
                    else
                    {
                        field.Append(ch);
                    }
                }
                continue;
            }

            if (justClosedQuote)
            {
                if (ch == ',')
                {
                    currentFields.Add(field.ToString());
                    field.Clear();
                    justClosedQuote = false;
                }
                else if (ch is '\r' or '\n')
                {
                    currentFields.Add(field.ToString());
                    field.Clear();
                    justClosedQuote = false;
                    result.Add((recordStartLine, currentFields));
                    currentFields = new List<string>();
                    if (ch == '\r' && i + 1 < content.Length && content[i + 1] == '\n') i++;
                    line++;
                    recordStartLine = line;
                }
                else
                {
                    throw new DomainValidationException(
                        "invalid_opening_balance_file",
                        $"Unexpected character '{ch}' after closing quote on CSV line {line}.");
                }
                continue;
            }

            if (ch == '"')
            {
                if (field.Length != 0)
                    throw new DomainValidationException("invalid_opening_balance_file", $"Malformed quote on CSV line {line}.");
                inQuotes = true;
            }
            else if (ch == ',')
            {
                currentFields.Add(field.ToString());
                field.Clear();
            }
            else if (ch is '\r' or '\n')
            {
                currentFields.Add(field.ToString());
                field.Clear();
                result.Add((recordStartLine, currentFields));
                currentFields = new List<string>();
                if (ch == '\r' && i + 1 < content.Length && content[i + 1] == '\n') i++;
                line++;
                recordStartLine = line;
            }
            else
            {
                field.Append(ch);
            }
        }

        if (inQuotes)
            throw new DomainValidationException("invalid_opening_balance_file", $"Unclosed quoted field starting on CSV line {recordStartLine}.");

        if (field.Length > 0 || currentFields.Count > 0)
        {
            currentFields.Add(field.ToString());
            result.Add((recordStartLine, currentFields));
        }

        return result;
    }
}
