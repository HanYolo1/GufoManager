using System.Globalization;
using System.Text;

namespace GufoManager.Core.Mcp;

/// <summary>
/// Manage review M-L1: text an agent or another device sent (a name, an argument, a path), made safe to show in Activity,
/// Recent requests or a refusal: control and format characters (bidi overrides, zero-width) and line and paragraph
/// separators become \uXXXX, and it's cut to a length.
/// </summary>
public static class SafeText
{
    public const int MaxShown = 100;

    /// <summary>Whether a character must not appear in a name: control, format, or a line or paragraph separator.</summary>
    public static bool IsHidden(char c) => char.IsControl(c)
        || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    public static bool HasHidden(string? s) => s is not null && s.Any(IsHidden);

    /// <summary>One line, hidden characters escaped, at most <paramref name="max"/> characters (then "…").</summary>
    public static string Line(string? s, int max = MaxShown)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var b = new StringBuilder(Math.Min(s.Length, max) + 8);
        foreach (var c in s)
        {
            if (b.Length >= max) { b.Append('…'); break; }
            if (c is '\r' or '\n' or '\t') b.Append(' ');
            else if (IsHidden(c)) b.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            else b.Append(c);
        }
        return b.ToString();
    }
}
