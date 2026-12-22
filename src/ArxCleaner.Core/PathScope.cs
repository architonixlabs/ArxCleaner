using System.Text;

namespace ArxCleaner.Core;

/// <summary>
/// Lexical path helpers for display, pins and overlap checks. These never authorize filesystem access:
/// containment during traversal is established from OS file identities.
/// </summary>
public static class PathScope
{
    public static char Separator(string path) =>
        path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]) ? '\\' : '/';

    public static string Join(string parent, string name)
    {
        var separator = Separator(parent);
        return parent.EndsWith(separator) ? parent + name : parent + separator + name;
    }

    public static string Name(string path)
    {
        var separator = Separator(path);
        var trimmed = path.TrimEnd(separator);
        var index = trimmed.LastIndexOf(separator);
        return index < 0 || index == trimmed.Length - 1 ? path : trimmed[(index + 1)..];
    }

    public static bool IsSameOrInside(string child, string parent, StringComparison comparison)
    {
        var separator = Separator(parent);
        var trimmed = parent.TrimEnd(separator);
        if (!child.StartsWith(trimmed, comparison)) return false;
        return child.Length == trimmed.Length || child[trimmed.Length] == separator;
    }

    /// <summary>
    /// Pins compare without case and after Unicode normalization on every platform. On a case-sensitive
    /// disk this can protect too much, which is the safe direction.
    /// </summary>
    public static bool PinCovers(string pinned, string candidate)
    {
        var pin = Normalize(pinned);
        var path = Normalize(candidate);
        return IsSameOrInside(path, pin, StringComparison.OrdinalIgnoreCase)
            || IsSameOrInside(pin, path, StringComparison.OrdinalIgnoreCase);
    }

    public static string Normalize(string path)
    {
        try { return path.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return path; }
    }
}
