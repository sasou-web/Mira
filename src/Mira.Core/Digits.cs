using System.Globalization;

namespace Mira.Core;

/// <summary>
/// The digits of every script written 0-9 (« １２ », « ١٢ »): a regular expression's « \d » takes them all, int.Parse only
/// these, so that one name written so stopped the reading of a whole list (2026-12-31).
/// </summary>
public static class Digits
{
    /// <summary>The same text, one character for one: places in it do not move.</summary>
    public static string Ascii(string text)
    {
        if (text.All(c => c < 128 || !char.IsDigit(c))) return text;
        return string.Concat(text.Select(c => c >= 128 && char.IsDigit(c) ? (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)) : c));
    }
}
