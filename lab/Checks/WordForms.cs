using System.Globalization;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>
/// The warnings for a language whose inflected terms can't be recognised (#114): vocabula has no stemmer for it, so a
/// term counts only in the form the termbase has.  Without them, a correct translation into such a language looks as if
/// it didn't use its terms.
/// </summary>
public static class WordForms
{
    /// <summary>
    /// Languages without a stemmer that need none: Chinese, Japanese, Korean, Thai and Lao are found anywhere in a
    /// segment, and Vietnamese and Khmer words have no other forms.
    /// </summary>
    private static readonly HashSet<string> NeedNone = new(StringComparer.OrdinalIgnoreCase) { "zh", "ja", "ko", "th", "lo", "vi", "km" };

    /// <summary>The warning for the language a text's source terms are looked for in; null when it needs none.</summary>
    internal static string? InSource(TermIndex index) => Recognised(index) ? null
        : $"Inflected terms aren't recognised in {index.Name}, the source language.  A term in another form than the termbase's isn't found, so entries and places can be missing.";

    /// <summary>The warning for the language the terms of a translation are looked for in, beside its source; null when it needs none.</summary>
    internal static string? InTarget(TermIndex index) => Recognised(index) ? null
        : $"Inflected terms aren't recognised in {index.Name}, the target language.  A correct term in another form than the termbase's counts as not used, and a forbidden one isn't found.  So the shares can be too low, and a translation that inflects its terms can look worse than one that doesn't.";

    /// <summary>The warning for a translation checked without its source; null when its language needs none.</summary>
    internal static string? Alone(TermIndex index) => Recognised(index) ? null
        : $"Inflected terms aren't recognised in {index.Name}.  A term in another form than the termbase's isn't found, whether it is preferred, admitted or forbidden, so the counts can be too low.";

    /// <summary>The warnings there are, in order.</summary>
    internal static IReadOnlyList<string> Of(params string?[] warnings) => warnings.OfType<string>().ToList();

    private static bool Recognised(TermIndex index) => Recognised(index.Locale);

    /// <summary>Whether terms in other forms than the termbase's are recognised in the language of this code, or it needs none.</summary>
    internal static bool Recognised(string locale)
    {
        var culture = DocumentCheck.CultureOf(locale) ?? CultureInfo.InvariantCulture;
        return Stemmers.For(culture) is not null || NeedNone.Contains(culture.TwoLetterISOLanguageName);
    }
}
