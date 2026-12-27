using System.Text.RegularExpressions;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;

namespace VocabulaLab.Translation;

/// <summary>
/// What an entry has that shows its sense, as <see cref="Condition.Definitions"/> sends it (#97): one definition, null
/// for none, and its notes, one on a term with that term before it.  Each is one line.
/// </summary>
public sealed partial record EntryText(string? Definition, IReadOnlyList<string> Notes)
{
    internal int Characters => (Definition?.Length ?? 0) + Notes.Sum(n => n.Length);

    /// <summary>
    /// The definition is the source language's, otherwise the entry's own, otherwise the target language's, and a
    /// language's can be on one of its terms, the sent ones first.  The notes are those of the entry, the two languages and
    /// the terms sent.  Fields are recognised by their names, as vocabula does.  Null for an entry with neither.
    /// </summary>
    internal static EntryText? Of(Entry entry, string source, string target, SegmentTerm sent)
    {
        IReadOnlySet<string> targets = sent.Preferred.Concat(sent.Admitted).Concat(sent.DoNotUse).ToHashSet(StringComparer.Ordinal);
        var (from, to) = (Language(entry, source, new HashSet<string>(StringComparer.Ordinal) { sent.Source }), Language(entry, target, targets));

        var definition = from.Definitions.Concat(Values(entry.Fields, DataCategories.Definition)).Concat(to.Definitions).FirstOrDefault();
        var notes = Values(entry.Fields, DataCategories.Note).Concat(from.Notes).Concat(to.Notes).Distinct(StringComparer.Ordinal).ToList();
        return definition is null && notes.Count == 0 ? null : new(definition, notes);
    }

    /// <summary>A language's definitions, its own before those on its terms, and its notes, with those on the terms sent.</summary>
    private static (IEnumerable<string> Definitions, IEnumerable<string> Notes) Language(Entry entry, string index, IReadOnlySet<string> sent)
    {
        if (entry.Language(index) is not { } language) return ([], []);
        var terms = language.Terms.Select(t => (Text: t.Text.Trim(), t.Fields)).OrderBy(t => sent.Contains(t.Text) ? 0 : 1).ToList();
        return (Values(language.Fields, DataCategories.Definition).Concat(terms.SelectMany(t => Values(t.Fields, DataCategories.Definition))),
            Values(language.Fields, DataCategories.Note).Concat(terms.Where(t => sent.Contains(t.Text)).SelectMany(t => Values(t.Fields, DataCategories.Note).Select(n => $"{t.Text}: {n}"))));
    }

    private static IEnumerable<string> Values(IEnumerable<Field> fields, DataCategory category) =>
        fields.Where(f => DataCategories.OfField(f.Type) == category).Select(f => Space().Replace(f.Value, " ").Trim()).Where(v => v.Length > 0);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}

/// <summary>The text sent for an entry, with the source term it was found by.</summary>
public sealed record SentText(int Entry, string Source, string? Definition, IReadOnlyList<string> Notes);

/// <summary>
/// The definitions and notes that the condition <c>definitions</c> sends (#97), for the answer and <c>run.json</c>: how many
/// entries are in the text and in how many places, a place being a segment and an entry found in it; how many of them have
/// a definition, have notes, or have either, and in how many places those are; how many share a source term with another
/// entry in the text; and how many characters the texts add to the requests of one run.
/// </summary>
public sealed record EntryTexts(int InText, int InTextPlaces, int WithDefinition, int WithNotes, int WithEither, int Places,
    int SharingSource, int Characters, IReadOnlyList<SentText> Entries)
{
    internal static EntryTexts Of(IEnumerable<SourceUnit> units, int sharingSource)
    {
        var all = units.SelectMany(u => u.Terms).ToList();
        var texts = all.Where(t => t.Text is not null).ToList();
        int Entries(IEnumerable<SegmentTerm> terms) => terms.DistinctBy(t => t.Entry).Count();
        return new(Entries(all), all.Count, Entries(texts.Where(t => t.Text!.Definition is not null)), Entries(texts.Where(t => t.Text!.Notes.Count > 0)),
            Entries(texts), texts.Count, sharingSource, texts.Sum(t => t.Text!.Characters),
            texts.DistinctBy(t => (t.Entry, t.Source)).OrderBy(t => t.Entry).Select(t => new SentText(t.Entry, t.Source, t.Text!.Definition, t.Text.Notes)).ToList());
    }
}
