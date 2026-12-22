using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.OpeningBalances;

namespace Muhaasib.Application.OpeningBalances;

/// <summary>
/// Minimal, zero-dependency OOXML (.xlsx) reader and writer with strict zip-bomb, DTD/XXE,
/// macro, and formula-injection guards.
/// </summary>
public static class OpeningBalanceXlsxCodec
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const int MaxZipEntries = 100;
    private const long MaxSingleEntryBytes = 8 * 1024 * 1024;
    private const long MaxTotalUncompressedBytes = 20 * 1024 * 1024;
    private const int MaxSheetColumns = 100;

    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace ContentTypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    public sealed record SheetSpec(
        string Name,
        IReadOnlyList<string> Headers,
        IReadOnlyList<IReadOnlyList<string>> Rows);

    public sealed record CellSpec(string? Text, decimal? Number, long? Integer, bool IsNumeric)
    {
        public static CellSpec FromText(string? value) => new(value ?? string.Empty, null, null, false);
        public static CellSpec FromDecimal(decimal value) => new(null, value, null, true);
        public static CellSpec FromInt(long value) => new(null, null, value, true);
    }

    public sealed record TypedSheetSpec(
        string Name,
        IReadOnlyList<string> Headers,
        IReadOnlyList<IReadOnlyList<CellSpec>> Rows);

    public static byte[] WriteWorkbook(IReadOnlyList<SheetSpec> sheets)
    {
        if (sheets is null || sheets.Count == 0)
            throw new DomainValidationException("invalid_opening_balance_file", "Workbook must contain at least one sheet.");

        var typed = sheets.Select(s => new TypedSheetSpec(
            s.Name,
            s.Headers,
            s.Rows.Select(r => (IReadOnlyList<CellSpec>)r.Select(CellSpec.FromText).ToList()).ToList())).ToList();

        return WriteWorkbookTyped(typed);
    }

    public static byte[] WriteWorkbookTyped(IReadOnlyList<TypedSheetSpec> sheets)
    {
        if (sheets is null || sheets.Count == 0)
            throw new DomainValidationException("invalid_opening_balance_file", "Workbook must contain at least one sheet.");

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var sheetInfos = new List<(int Index, string SafeName, string Path, string RelId)>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < sheets.Count; i++)
            {
                var safeName = SanitizeSheetName(sheets[i].Name, usedNames);
                sheetInfos.Add((i + 1, safeName, $"xl/worksheets/sheet{i + 1}.xml", $"rId{i + 1}"));
            }

            WriteXmlEntry(zip, "[Content_Types].xml", BuildContentTypes(sheetInfos));
            WriteXmlEntry(zip, "_rels/.rels", BuildRootRels());
            WriteXmlEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheetInfos));
            WriteXmlEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRels(sheetInfos));

            for (var i = 0; i < sheets.Count; i++)
            {
                WriteXmlEntry(zip, sheetInfos[i].Path, BuildSheetXml(sheets[i]));
            }
        }

        return ms.ToArray();
    }

    public static OpeningBalanceCsvCodec.ParsedTable ReadSheet(byte[] data, string? preferredSheetName = null)
    {
        if (data is null || data.Length == 0)
            throw new DomainValidationException("opening_balance_file_empty", "Uploaded Excel file is empty.");
        if (data.Length > OpeningBalanceLimits.MaxFileSizeBytes)
            throw new DomainValidationException("opening_balance_file_too_large", $"File size exceeds {OpeningBalanceLimits.MaxFileSizeBytes / (1024 * 1024)} MB limit.");

        using var ms = new MemoryStream(data, writable: false);
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        }
        catch (InvalidDataException)
        {
            throw new DomainValidationException("invalid_opening_balance_file", "Uploaded file is not a valid .xlsx workbook.");
        }

        using (zip)
        {
            if (zip.Entries.Count == 0 || zip.Entries.Count > MaxZipEntries)
                throw new DomainValidationException("invalid_opening_balance_file", "Excel workbook structure exceeds allowed limits.");

            long totalRead = 0;
            var entriesByPath = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                var normalizedPath = NormalizeZipPath(entry.FullName);
                if (normalizedPath.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase))
                    throw new DomainValidationException("invalid_opening_balance_file", "Macro-enabled Excel files are not allowed.");
                entriesByPath[normalizedPath] = entry;
            }

            if (!entriesByPath.TryGetValue("xl/workbook.xml", out var workbookEntry))
                throw new DomainValidationException("invalid_opening_balance_file", "Excel workbook is missing xl/workbook.xml.");

            var workbookDoc = LoadSafeXml(workbookEntry, ref totalRead);
            var relTargets = ReadWorkbookRelationships(entriesByPath, ref totalRead);
            var targetSheetPath = ResolveTargetSheetPath(workbookDoc, relTargets, preferredSheetName);

            if (!entriesByPath.TryGetValue(targetSheetPath, out var sheetEntry))
                throw new DomainValidationException("invalid_opening_balance_file", $"Worksheet '{targetSheetPath}' was not found inside the workbook.");

            var sharedStrings = ReadSharedStrings(entriesByPath, ref totalRead);
            var sheetDoc = LoadSafeXml(sheetEntry, ref totalRead);

            return ParseWorksheet(sheetDoc, sharedStrings);
        }
    }

    private static OpeningBalanceCsvCodec.ParsedTable ParseWorksheet(XDocument sheetDoc, IReadOnlyList<string> sharedStrings)
    {
        var sheetData = sheetDoc.Root?.Element(MainNs + "sheetData");
        if (sheetData is null)
            throw new DomainValidationException("opening_balance_file_empty", "Excel worksheet contains no data.");

        var rowElements = sheetData.Elements(MainNs + "row").ToList();
        if (rowElements.Count == 0)
            throw new DomainValidationException("opening_balance_file_empty", "Excel worksheet does not contain a header row.");

        var headerMap = ExtractRowCells(rowElements[0], sharedStrings);
        if (headerMap.Count == 0)
            throw new DomainValidationException("opening_balance_file_empty", "Excel worksheet header row is empty.");

        var maxCol = headerMap.Keys.Max();
        if (maxCol >= MaxSheetColumns)
            throw new DomainValidationException("invalid_opening_balance_file", $"Excel worksheet exceeds maximum of {MaxSheetColumns} columns.");

        var headers = new List<string>();
        var colIndexes = new List<int>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kv in headerMap.OrderBy(k => k.Key))
        {
            if (string.IsNullOrWhiteSpace(kv.Value))
                continue;
            var normalized = OpeningBalanceCsvCodec.NormalizeHeader(kv.Value);
            if (string.IsNullOrWhiteSpace(normalized))
                throw new DomainValidationException("invalid_opening_balance_file", $"Worksheet header at column {kv.Key + 1} is invalid.");
            if (!seen.Add(normalized))
                throw new DomainValidationException("invalid_opening_balance_file", $"Worksheet contains duplicate header column '{normalized}'.");
            headers.Add(normalized);
            colIndexes.Add(kv.Key);
        }

        if (headers.Count == 0)
            throw new DomainValidationException("opening_balance_file_empty", "Excel worksheet header row is empty.");

        var rows = new List<OpeningBalanceCsvCodec.ParsedRow>();
        for (var i = 1; i < rowElements.Count; i++)
        {
            var rowEl = rowElements[i];
            var rowNum = int.TryParse(rowEl.Attribute("r")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRow)
                ? parsedRow
                : i + 1;

            var cells = ExtractRowCells(rowEl, sharedStrings);
            if (cells.Values.All(string.IsNullOrWhiteSpace))
                continue;

            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headers.Count; c++)
            {
                var raw = cells.TryGetValue(colIndexes[c], out var val) ? val.Trim() : string.Empty;
                // Strip leading single quote added when Excel exports text-forced values
                if (raw.Length >= 2 && raw[0] == '\'' && raw[1] is '=' or '+' or '-' or '@')
                    raw = raw[1..];
                dict[headers[c]] = raw;
            }

            rows.Add(new OpeningBalanceCsvCodec.ParsedRow(rowNum, dict));
            if (rows.Count > OpeningBalanceLimits.MaxRowsPerBatch)
            {
                throw new DomainValidationException(
                    "opening_balance_too_many_rows",
                    $"Excel import exceeds maximum of {OpeningBalanceLimits.MaxRowsPerBatch} rows per batch.");
            }
        }

        return new OpeningBalanceCsvCodec.ParsedTable(headers, rows);
    }

    private static Dictionary<int, string> ExtractRowCells(XElement rowEl, IReadOnlyList<string> sharedStrings)
    {
        var cells = new Dictionary<int, string>();
        var sequentialCol = 0;

        foreach (var cell in rowEl.Elements(MainNs + "c"))
        {
            var cellRef = cell.Attribute("r")?.Value;
            var colIdx = string.IsNullOrWhiteSpace(cellRef) ? sequentialCol : ParseColumnIndex(cellRef);
            sequentialCol = colIdx + 1;

            var value = ReadCellValue(cell, sharedStrings);
            if (OpeningBalanceText.ContainsInvalidCharacters(value))
                throw new DomainValidationException("invalid_opening_balance_file", "Excel cell contains invalid NUL or surrogate characters.");

            cells[colIdx] = value;
        }

        return cells;
    }

    private static string ReadCellValue(XElement cell, IReadOnlyList<string> sharedStrings)
    {
        var type = cell.Attribute("t")?.Value;
        if (string.Equals(type, "inlineStr", StringComparison.Ordinal))
        {
            var isEl = cell.Element(MainNs + "is");
            return isEl is null ? string.Empty : string.Concat(isEl.Descendants(MainNs + "t").Select(t => t.Value));
        }

        var vEl = cell.Element(MainNs + "v");
        if (vEl is null) return string.Empty;
        var raw = vEl.Value;

        if (string.Equals(type, "s", StringComparison.Ordinal))
        {
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx)
                && idx >= 0 && idx < sharedStrings.Count)
            {
                return sharedStrings[idx];
            }
            throw new DomainValidationException("invalid_opening_balance_file", "Excel shared string index is out of range.");
        }

        if (string.Equals(type, "b", StringComparison.Ordinal))
            return raw == "1" ? "true" : "false";

        return raw;
    }

    private static int ParseColumnIndex(string cellRef)
    {
        var col = 0;
        var hasLetters = false;
        foreach (var ch in cellRef)
        {
            if (ch is >= 'A' and <= 'Z')
            {
                hasLetters = true;
                col = col * 26 + (ch - 'A' + 1);
            }
            else if (ch is >= 'a' and <= 'z')
            {
                hasLetters = true;
                col = col * 26 + (ch - 'a' + 1);
            }
            else
            {
                break;
            }
        }

        if (!hasLetters || col <= 0)
            throw new DomainValidationException("invalid_opening_balance_file", $"Invalid Excel cell reference '{cellRef}'.");

        return col - 1;
    }

    private static Dictionary<string, string> ReadWorkbookRelationships(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries,
        ref long totalRead)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!entries.TryGetValue("xl/_rels/workbook.xml.rels", out var relsEntry))
            return map;

        var relsDoc = LoadSafeXml(relsEntry, ref totalRead);
        foreach (var rel in relsDoc.Root?.Elements(PkgRelNs + "Relationship") ?? Enumerable.Empty<XElement>())
        {
            var id = rel.Attribute("Id")?.Value;
            var target = rel.Attribute("Target")?.Value;
            var mode = rel.Attribute("TargetMode")?.Value;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(target))
                continue;
            if (string.Equals(mode, "External", StringComparison.OrdinalIgnoreCase))
                continue;

            var normalized = target.StartsWith("/", StringComparison.Ordinal)
                ? NormalizeZipPath(target)
                : NormalizeZipPath($"xl/{target}");
            map[id] = normalized;
        }

        return map;
    }

    private static string ResolveTargetSheetPath(
        XDocument workbookDoc,
        IReadOnlyDictionary<string, string> relTargets,
        string? preferredSheetName)
    {
        var sheets = workbookDoc.Root?
            .Element(MainNs + "sheets")?
            .Elements(MainNs + "sheet")
            .ToList() ?? new List<XElement>();

        if (sheets.Count == 0)
            throw new DomainValidationException("opening_balance_file_empty", "Excel workbook does not contain any worksheets.");

        XElement? selected = null;
        if (!string.IsNullOrWhiteSpace(preferredSheetName))
        {
            selected = sheets.FirstOrDefault(s =>
                string.Equals(s.Attribute("name")?.Value?.Trim(), preferredSheetName.Trim(), StringComparison.OrdinalIgnoreCase));

            if (selected is null && sheets.Count > 1)
            {
                // Also allow matching ignoring spaces/underscores
                var normalizedPref = OpeningBalanceCsvCodec.NormalizeHeader(preferredSheetName);
                selected = sheets.FirstOrDefault(s =>
                    OpeningBalanceCsvCodec.NormalizeHeader(s.Attribute("name")?.Value ?? string.Empty) == normalizedPref);
            }
        }

        var dataSheets = sheets
            .Where(s => !string.Equals(s.Attribute("name")?.Value?.Trim(), "README", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (selected is null)
        {
            if (!string.IsNullOrWhiteSpace(preferredSheetName) && dataSheets.Count > 1)
            {
                throw new DomainValidationException(
                    "invalid_opening_balance_file",
                    $"Excel workbook has multiple sheets but none matches category '{preferredSheetName}'.");
            }

            // Fall back to first non-README sheet only for single-sheet category uploads.
            selected = dataSheets.FirstOrDefault() ?? sheets[0];
        }

        var relId = selected.Attribute(RelNs + "id")?.Value;
        if (relId is not null && relTargets.TryGetValue(relId, out var path))
            return path;

        var sheetId = selected.Attribute("sheetId")?.Value;
        return $"xl/worksheets/sheet{sheetId ?? "1"}.xml";
    }

    private static List<string> ReadSharedStrings(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries,
        ref long totalRead)
    {
        var strings = new List<string>();
        if (!entries.TryGetValue("xl/sharedStrings.xml", out var ssEntry))
            return strings;

        var doc = LoadSafeXml(ssEntry, ref totalRead);
        foreach (var si in doc.Root?.Elements(MainNs + "si") ?? Enumerable.Empty<XElement>())
        {
            var text = string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value));
            strings.Add(text);
        }

        return strings;
    }

    private static XDocument LoadSafeXml(ZipArchiveEntry entry, ref long totalRead)
    {
        if (entry.Length > MaxSingleEntryBytes)
            throw new DomainValidationException("opening_balance_file_too_large", "An internal Excel part exceeds allowed size.");

        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            totalRead += read;
            if (buffer.Length + read > MaxSingleEntryBytes || totalRead > MaxTotalUncompressedBytes)
                throw new DomainValidationException("opening_balance_file_too_large", "Excel workbook expands beyond safe limits.");
            buffer.Write(chunk, 0, read);
        }

        buffer.Position = 0;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = 1024,
            MaxCharactersInDocument = 16 * 1024 * 1024
        };

        try
        {
            using var reader = XmlReader.Create(buffer, settings);
            return XDocument.Load(reader);
        }
        catch (XmlException)
        {
            throw new DomainValidationException("invalid_opening_balance_file", $"Malformed XML inside Excel part '{entry.FullName}'.");
        }
    }

    private static string NormalizeZipPath(string path)
        => path.Replace('\\', '/').TrimStart('/');

    private static void WriteXmlEntry(ZipArchive zip, string path, XDocument doc)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = false
        };
        using var writer = XmlWriter.Create(stream, settings);
        doc.Save(writer);
    }

    private static XDocument BuildContentTypes(IReadOnlyList<(int Index, string SafeName, string Path, string RelId)> sheets)
    {
        var root = new XElement(ContentTypesNs + "Types",
            new XElement(ContentTypesNs + "Default",
                new XAttribute("Extension", "rels"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(ContentTypesNs + "Default",
                new XAttribute("Extension", "xml"),
                new XAttribute("ContentType", "application/xml")),
            new XElement(ContentTypesNs + "Override",
                new XAttribute("PartName", "/xl/workbook.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")));

        foreach (var s in sheets)
        {
            root.Add(new XElement(ContentTypesNs + "Override",
                new XAttribute("PartName", $"/{s.Path}"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
    }

    private static XDocument BuildRootRels()
    {
        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(PkgRelNs + "Relationships",
                new XElement(PkgRelNs + "Relationship",
                    new XAttribute("Id", "rId1"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                    new XAttribute("Target", "xl/workbook.xml"))));
    }

    private static XDocument BuildWorkbookXml(IReadOnlyList<(int Index, string SafeName, string Path, string RelId)> sheets)
    {
        var sheetsEl = new XElement(MainNs + "sheets");
        foreach (var s in sheets)
        {
            sheetsEl.Add(new XElement(MainNs + "sheet",
                new XAttribute("name", s.SafeName),
                new XAttribute("sheetId", s.Index),
                new XAttribute(RelNs + "id", s.RelId)));
        }

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", RelNs.NamespaceName),
                sheetsEl));
    }

    private static XDocument BuildWorkbookRels(IReadOnlyList<(int Index, string SafeName, string Path, string RelId)> sheets)
    {
        var rels = new XElement(PkgRelNs + "Relationships");
        foreach (var s in sheets)
        {
            rels.Add(new XElement(PkgRelNs + "Relationship",
                new XAttribute("Id", s.RelId),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                new XAttribute("Target", $"worksheets/sheet{s.Index}.xml")));
        }

        return new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), rels);
    }

    private static XDocument BuildSheetXml(TypedSheetSpec spec)
    {
        var sheetData = new XElement(MainNs + "sheetData");

        var headerRow = new XElement(MainNs + "row", new XAttribute("r", 1));
        for (var c = 0; c < spec.Headers.Count; c++)
        {
            headerRow.Add(CreateInlineStringCell(c, 1, spec.Headers[c]));
        }
        sheetData.Add(headerRow);

        for (var r = 0; r < spec.Rows.Count; r++)
        {
            var rowNumber = r + 2;
            var rowEl = new XElement(MainNs + "row", new XAttribute("r", rowNumber));
            var values = spec.Rows[r];
            for (var c = 0; c < spec.Headers.Count; c++)
            {
                if (c >= values.Count) continue;
                var cell = values[c];
                if (cell.IsNumeric)
                {
                    var numericText = cell.Integer.HasValue
                        ? cell.Integer.Value.ToString(CultureInfo.InvariantCulture)
                        : (cell.Number ?? 0m).ToString("0.00", CultureInfo.InvariantCulture);
                    rowEl.Add(CreateNumericCell(c, rowNumber, numericText));
                }
                else
                {
                    var raw = cell.Text ?? string.Empty;
                    if (raw.Length == 0) continue;
                    rowEl.Add(CreateInlineStringCell(c, rowNumber, OpeningBalanceCsvCodec.NeutralizeFormulaInjection(raw)));
                }
            }
            sheetData.Add(rowEl);
        }

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "worksheet", sheetData));
    }

    private static XElement CreateNumericCell(int zeroBasedCol, int oneBasedRow, string invariantNumber)
    {
        var cellRef = $"{ColumnLetters(zeroBasedCol)}{oneBasedRow}";
        return new XElement(MainNs + "c",
            new XAttribute("r", cellRef),
            new XElement(MainNs + "v", invariantNumber));
    }

    private static XElement CreateInlineStringCell(int zeroBasedCol, int oneBasedRow, string text)
    {
        var cellRef = $"{ColumnLetters(zeroBasedCol)}{oneBasedRow}";
        return new XElement(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("t", "inlineStr"),
            new XElement(MainNs + "is",
                new XElement(MainNs + "t", text)));
    }

    private static string ColumnLetters(int zeroBasedCol)
    {
        var col = zeroBasedCol + 1;
        var chars = new Stack<char>();
        while (col > 0)
        {
            col--;
            chars.Push((char)('A' + (col % 26)));
            col /= 26;
        }
        return new string(chars.ToArray());
    }

    private static string SanitizeSheetName(string name, ISet<string> usedNames)
    {
        var invalid = new[] { '\\', '/', '?', '*', '[', ']', ':' };
        var cleaned = new string((name ?? "Sheet").Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        if (cleaned.Length == 0) cleaned = "Sheet";
        if (cleaned.Length > 31) cleaned = cleaned[..31];

        var candidate = cleaned;
        var suffix = 2;
        while (!usedNames.Add(candidate))
        {
            var tag = $"_{suffix++}";
            candidate = $"{cleaned[..Math.Min(cleaned.Length, 31 - tag.Length)]}{tag}";
        }
        return candidate;
    }
}
