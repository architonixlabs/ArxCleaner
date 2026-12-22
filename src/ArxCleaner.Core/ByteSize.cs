using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace ArxCleaner.Core;

/// <summary>Parses and formats sizes. All arithmetic elsewhere uses exact bytes.</summary>
public static class ByteSize
{
    public const long KiB = 1024;
    public const long MiB = KiB * 1024;
    public const long GiB = MiB * 1024;
    public const long TiB = GiB * 1024;

    private static readonly (string Suffix, long Factor)[] Units =
    [
        ("TIB", TiB), ("GIB", GiB), ("MIB", MiB), ("KIB", KiB),
        ("TB", 1_000_000_000_000), ("GB", 1_000_000_000), ("MB", 1_000_000), ("KB", 1_000),
        ("B", 1),
    ];

    /// <summary>Accepts "20GiB", "1.5 TiB", "500MB" or a plain byte count. GB is decimal, GiB is binary.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var value = text.Trim().ToUpperInvariant();
        long factor = 1;
        foreach (var (suffix, unit) in Units)
        {
            if (!value.EndsWith(suffix, StringComparison.Ordinal)) continue;
            value = value[..^suffix.Length].TrimEnd();
            factor = unit;
            break;
        }

        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return false;
        if (number > long.MaxValue / (decimal)factor) return false;
        bytes = (long)(number * factor);
        return true;
    }

    /// <summary>
    /// Formats using binary units with at most two decimals. Values are truncated, never rounded up,
    /// so a displayed estimate cannot exceed the exact one.
    /// </summary>
    public static string Format(long bytes)
    {
        if (bytes < 0) return bytes == long.MinValue ? "-8388608 TiB" : "-" + Format(-bytes);
        var (unit, factor) = bytes switch
        {
            >= TiB => ("TiB", TiB),
            >= GiB => ("GiB", GiB),
            >= MiB => ("MiB", MiB),
            >= KiB => ("KiB", KiB),
            _ => ("B", 1L),
        };
        var truncated = Math.Floor(bytes / (decimal)factor * 100) / 100;
        return truncated.ToString("0.##", CultureInfo.InvariantCulture) + " " + unit;
    }

    public static string FormatDelta(long bytes) => bytes > 0 ? "+" + Format(bytes) : Format(bytes);
}
