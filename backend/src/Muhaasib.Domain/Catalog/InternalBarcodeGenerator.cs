using System.Security.Cryptography;

namespace Muhaasib.Domain.Catalog;

/// <summary>
/// Pure-domain generator and encoder for internal retail barcodes (Code 128B and GS1 in-store EAN-13).
/// </summary>
public static class InternalBarcodeGenerator
{
    public const string DefaultPrefix = "MHB";

    private static readonly int[][] Code128Patterns =
    {
        new[] { 2, 1, 2, 2, 2, 2 }, new[] { 2, 2, 2, 1, 2, 2 }, new[] { 2, 2, 2, 2, 2, 1 },
        new[] { 1, 2, 1, 2, 2, 3 }, new[] { 1, 2, 1, 3, 2, 2 }, new[] { 1, 3, 1, 2, 2, 2 },
        new[] { 1, 2, 2, 2, 1, 3 }, new[] { 1, 2, 2, 3, 1, 2 }, new[] { 1, 3, 2, 2, 1, 2 },
        new[] { 2, 2, 1, 2, 1, 3 }, new[] { 2, 2, 1, 3, 1, 2 }, new[] { 2, 3, 1, 2, 1, 2 },
        new[] { 1, 1, 2, 2, 3, 2 }, new[] { 1, 2, 2, 1, 3, 2 }, new[] { 1, 2, 2, 2, 3, 1 },
        new[] { 1, 1, 3, 2, 2, 2 }, new[] { 1, 2, 3, 1, 2, 2 }, new[] { 1, 2, 3, 2, 2, 1 },
        new[] { 2, 2, 3, 2, 1, 1 }, new[] { 2, 2, 1, 1, 3, 2 }, new[] { 2, 2, 1, 2, 3, 1 },
        new[] { 2, 1, 3, 2, 1, 2 }, new[] { 2, 2, 3, 1, 1, 2 }, new[] { 3, 1, 2, 1, 3, 1 },
        new[] { 3, 1, 1, 2, 2, 2 }, new[] { 3, 2, 1, 1, 2, 2 }, new[] { 3, 2, 1, 2, 2, 1 },
        new[] { 3, 1, 2, 2, 1, 2 }, new[] { 3, 2, 2, 1, 1, 2 }, new[] { 3, 2, 2, 2, 1, 1 },
        new[] { 2, 1, 2, 1, 2, 3 }, new[] { 2, 1, 2, 3, 2, 1 }, new[] { 2, 3, 2, 1, 2, 1 },
        new[] { 1, 1, 1, 3, 2, 3 }, new[] { 1, 3, 1, 1, 2, 3 }, new[] { 1, 3, 1, 3, 2, 1 },
        new[] { 1, 1, 2, 3, 1, 3 }, new[] { 1, 3, 2, 1, 1, 3 }, new[] { 1, 3, 2, 3, 1, 1 },
        new[] { 2, 1, 1, 3, 1, 3 }, new[] { 2, 3, 1, 1, 1, 3 }, new[] { 2, 3, 1, 3, 1, 1 },
        new[] { 1, 1, 2, 1, 3, 3 }, new[] { 1, 1, 2, 3, 3, 1 }, new[] { 1, 3, 2, 1, 3, 1 },
        new[] { 1, 1, 3, 1, 2, 3 }, new[] { 1, 1, 3, 3, 2, 1 }, new[] { 1, 3, 3, 1, 2, 1 },
        new[] { 3, 1, 3, 1, 2, 1 }, new[] { 2, 1, 1, 3, 3, 1 }, new[] { 2, 3, 1, 1, 3, 1 },
        new[] { 2, 1, 3, 1, 1, 3 }, new[] { 2, 1, 3, 3, 1, 1 }, new[] { 2, 1, 3, 1, 3, 1 },
        new[] { 3, 1, 1, 1, 2, 3 }, new[] { 3, 1, 1, 3, 2, 1 }, new[] { 3, 3, 1, 1, 2, 1 },
        new[] { 3, 1, 2, 1, 1, 3 }, new[] { 3, 1, 2, 3, 1, 1 }, new[] { 3, 3, 2, 1, 1, 1 },
        new[] { 3, 1, 4, 1, 1, 1 }, new[] { 2, 2, 1, 4, 1, 1 }, new[] { 4, 3, 1, 1, 1, 1 },
        new[] { 1, 1, 1, 2, 2, 4 }, new[] { 1, 1, 1, 4, 2, 2 }, new[] { 1, 2, 1, 1, 2, 4 },
        new[] { 1, 2, 1, 4, 2, 1 }, new[] { 1, 4, 1, 1, 2, 2 }, new[] { 1, 4, 1, 2, 2, 1 },
        new[] { 1, 1, 2, 2, 1, 4 }, new[] { 1, 1, 2, 4, 1, 2 }, new[] { 1, 2, 2, 1, 1, 4 },
        new[] { 1, 2, 2, 4, 1, 1 }, new[] { 1, 4, 2, 1, 1, 2 }, new[] { 1, 4, 2, 2, 1, 1 },
        new[] { 2, 4, 1, 2, 1, 1 }, new[] { 2, 2, 1, 1, 1, 4 }, new[] { 4, 1, 3, 1, 1, 1 },
        new[] { 2, 4, 1, 1, 1, 2 }, new[] { 1, 3, 4, 1, 1, 1 }, new[] { 1, 1, 1, 2, 4, 2 },
        new[] { 1, 2, 1, 1, 4, 2 }, new[] { 1, 2, 1, 2, 4, 1 }, new[] { 1, 1, 4, 2, 1, 2 },
        new[] { 1, 2, 4, 1, 1, 2 }, new[] { 1, 2, 4, 2, 1, 1 }, new[] { 4, 1, 1, 2, 1, 2 },
        new[] { 4, 2, 1, 1, 1, 2 }, new[] { 4, 2, 1, 2, 1, 1 }, new[] { 2, 1, 2, 1, 4, 1 },
        new[] { 2, 1, 4, 1, 2, 1 }, new[] { 4, 1, 2, 1, 2, 1 }, new[] { 1, 1, 1, 1, 4, 3 },
        new[] { 1, 1, 1, 3, 4, 1 }, new[] { 1, 3, 1, 1, 4, 1 }, new[] { 1, 1, 4, 1, 1, 3 },
        new[] { 1, 1, 4, 3, 1, 1 }, new[] { 4, 1, 1, 1, 1, 3 }, new[] { 4, 1, 1, 3, 1, 1 },
        new[] { 1, 1, 3, 1, 4, 1 }, new[] { 1, 1, 4, 1, 3, 1 }, new[] { 3, 1, 1, 1, 4, 1 },
        new[] { 4, 1, 1, 1, 3, 1 },
        new[] { 2, 1, 1, 4, 1, 2 }, // 103: Start A
        new[] { 2, 1, 1, 2, 1, 4 }, // 104: Start B
        new[] { 2, 1, 1, 2, 3, 2 }, // 105: Start C
    };

    private static readonly int[] Code128StopPattern = { 2, 3, 3, 1, 1, 1, 2 };

    public static string GenerateCode128(string? prefix = null)
    {
        var cleanPrefix = SanitizePrefix(prefix);
        Span<byte> bytes = stackalloc byte[4];
        RandomNumberGenerator.Fill(bytes);
        var hex = Convert.ToHexString(bytes);
        return $"{cleanPrefix}-{hex}";
    }

    public static string GenerateEan13()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        var num = BitConverter.ToUInt64(bytes) % 1_000_000_000UL;
        var body12 = $"200{num:D9}";
        var check = ComputeEan13CheckDigit(body12);
        return $"{body12}{check}";
    }

    public static int ComputeEan13CheckDigit(string twelveDigits)
    {
        if (twelveDigits.Length != 12 || !twelveDigits.All(char.IsAsciiDigit))
            throw new ArgumentException("EAN-13 body must be exactly 12 ASCII digits.", nameof(twelveDigits));

        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = twelveDigits[i] - '0';
            sum += (i % 2 == 0) ? digit : digit * 3;
        }

        return (10 - (sum % 10)) % 10;
    }

    public static bool IsValidEan13(string code)
    {
        if (string.IsNullOrEmpty(code) || code.Length != 13 || !code.All(char.IsAsciiDigit))
            return false;

        var expected = ComputeEan13CheckDigit(code[..12]);
        return (code[12] - '0') == expected;
    }

    /// <summary>
    /// Encodes a printable ASCII string using Code 128B into a sequence of bar/space module booleans
    /// (true = black bar, false = white space), including Start B, checksum, and Stop pattern.
    /// </summary>
    public static bool[] EncodeCode128B(string data)
    {
        var codes = new List<int> { 104 }; // Start Code B
        var checksum = 104;
        var position = 1;

        foreach (var ch in data)
        {
            var value = ch - 32;
            if (value < 0 || value > 94)
            {
                value = '?' - 32;
            }

            codes.Add(value);
            checksum += value * position;
            position++;
        }

        codes.Add(checksum % 103);

        var modules = new List<bool>();
        foreach (var code in codes)
        {
            AppendPattern(modules, Code128Patterns[code]);
        }

        AppendPattern(modules, Code128StopPattern);
        return modules.ToArray();
    }

    private static void AppendPattern(List<bool> modules, int[] widths)
    {
        var isBar = true;
        foreach (var w in widths)
        {
            for (var i = 0; i < w; i++)
            {
                modules.Add(isBar);
            }
            isBar = !isBar;
        }
    }

    public static string SanitizePrefix(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            return DefaultPrefix;

        var chars = prefix.Trim().ToUpperInvariant()
            .Where(char.IsAsciiLetterOrDigit)
            .Take(8)
            .ToArray();

        return chars.Length >= 2 ? new string(chars) : DefaultPrefix;
    }
}
