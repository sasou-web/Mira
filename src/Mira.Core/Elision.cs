using System.Globalization;
using System.Text;

namespace Mira.Core;

/// <summary>
/// French words that lose their vowel before a name that starts with one: « Code d’Alex », « Plus d’Uma Thurman », « En
/// attente qu’Emma l’ouvre », but « de Sam », « de Yann », « de Hugo ». Written as they are, « Code de Alex » read as a
/// machine's. Only for the French half of <see cref="Lang.L"/>; the iPhone has its own copy.
/// </summary>
public static class Elision
{
    /// <summary>« d’Alex », « de Sam »; « D’Alex » at the start of a line.</summary>
    public static string De(string name, bool start = false) => (start ? "D" : "d") + (Vowel(name) ? "’" : "e ") + name;
    /// <summary>« qu’Alex », « que Sam ».</summary>
    public static string Que(string name) => (Vowel(name) ? "qu’" : "que ") + name;

    /// <summary>
    /// The name starts with a vowel heard as one: accents left aside, « Yves » and « Yvonne » too (a y before a consonant), never
    /// « Yann » nor an h (« d’Hélène » but « de Hamza »: nothing in the letters tells them apart, « de » is never wrong to read).
    /// </summary>
    public static bool Vowel(string name)
    {
        var letters = name.TrimStart().Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).Take(2).Select(char.ToLowerInvariant).ToArray();
        return letters.Length > 0 && (letters[0] is 'a' or 'e' or 'i' or 'o' or 'u' or 'œ' or 'æ'
            || letters[0] == 'y' && letters.Length > 1 && char.IsLetter(letters[1]) && letters[1] is not ('a' or 'e' or 'i' or 'o' or 'u' or 'y'));
    }
}
