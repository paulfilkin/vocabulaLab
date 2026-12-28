using System.Globalization;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>
/// The second termbase of the condition <c>cleaned</c> (#125), for the answer and <c>run.json</c>: its path, checksum and
/// languages, which it can name differently from the first one; how many entries of either termbase are in the text; and
/// the numbers of those that differ: changed, sent from the original termbase only, and sent from the cleaned one only.
/// <para>
/// Entries are matched by their number.  One has changed when what is sent for it differs in at least one segment, so a
/// definition or a note doesn't count.  One without a preferred target term is never sent.
/// </para>
/// </summary>
public sealed record CleanedTermbase(string Termbase, string Sha256, string SourceLanguage, string TargetLanguage, int InText,
    IReadOnlyList<int> Changed, IReadOnlyList<int> OnlyOriginal, IReadOnlyList<int> OnlyCleaned)
{
    /// <summary>The entries in the text whose number is in both termbases without a term in common: they may be different entries.</summary>
    public IReadOnlyList<int> NothingInCommon { get; init; } = [];

    /// <summary>
    /// Finds the cleaned termbase's entries in the text as the original's are, and returns them for each segment and how they
    /// differ from the <paramref name="original"/>'s, which are those found in the text by their number.
    /// </summary>
    internal static (CleanedTermbase Cleaned, IReadOnlyList<IReadOnlyList<SegmentTerm>> Terms) Read(string path, string sha256, string originalPath,
        TtbTermbase originalTermbase, TermIndex source, TermIndex target, CultureInfo sourceCulture, IReadOnlyList<string> sources,
        IReadOnlyDictionary<int, TranslationRun.FoundEntry> original, CancellationToken cancel)
    {
        var (name, originalName) = (Path.GetFileName(path), Path.GetFileName(originalPath));
        using var termbase = TtbTermbase.Open(path, readOnly: true);
        // By the locale first, as a language's name can differ.
        TermIndex? Language(TermIndex index) => DocumentCheck.TryLanguage(termbase, index.Locale) ?? DocumentCheck.TryLanguage(termbase, index.Name);
        if (Language(source) is not { } from || Language(target) is not { } to)
            throw new CheckException($"The cleaned termbase {name} doesn't have both languages of the run, {DocumentCheck.Name(source)} and {DocumentCheck.Name(target)}.  Its languages: {string.Join(", ", termbase.Indexes.Select(DocumentCheck.Name))}.");

        var terms = sources.Select(_ => new List<SegmentTerm>()).ToList();
        var found = new Dictionary<int, TranslationRun.FoundEntry>();
        foreach (var entry in TranslationRun.Entries(termbase, from, to, sources, sourceCulture, cancel).Where(e => e.Segments.Count > 0))
        {
            found[entry.Id] = entry;
            foreach (var (i, term) in entry.Segments) terms[i].Add(entry.Sent(term));
        }

        // The entries in the text whose number is in both termbases, and those of them that share no term.
        var (inBoth, nothing) = (0, new List<int>());
        foreach (var id in original.Keys.Union(found.Keys).Order())
        {
            if (originalTermbase.GetEntry(id) is not { } a || termbase.GetEntry(id) is not { } b) continue;
            inBoth++;
            if (!TermsOf(a, source, target).Overlaps(TermsOf(b, from, to))) nothing.Add(id);
        }
        if (nothing.Count > 0 && nothing.Count * 2 >= inBoth)
            throw new CheckException(string.Create(CultureInfo.InvariantCulture, $"{nothing.Count} of the {inBoth} entries in the text whose number is in both {originalName} and {name} have no term in common, so the numbers aren't those of the same entries.  vocabula gives an entry a new number when it adds it to a termbase, such as from an export.  Clean up a copy of the original .ttb file in vocabula, or import the cleaned entries into such a copy with \"Match entries with the same entry number\"."));

        var changed = original.Keys.Where(e => found.TryGetValue(e, out var other) && !Same(original[e], other)).Order().ToList();
        var cleaned = new CleanedTermbase(path, sha256, DocumentCheck.Name(from), DocumentCheck.Name(to), original.Keys.Union(found.Keys).Count(),
            changed, original.Keys.Except(found.Keys).Order().ToList(), found.Keys.Except(original.Keys).Order().ToList()) { NothingInCommon = nothing };
        return (cleaned, terms);
    }

    /// <summary>
    /// Whether an entry is sent the same from both: for the same segments, with the same source and target terms.  The order
    /// of the terms doesn't count: a segment that has two of its source terms can have been sent either, when both termbases
    /// have both.
    /// </summary>
    private static bool Same(TranslationRun.FoundEntry a, TranslationRun.FoundEntry b)
    {
        static bool Terms(IReadOnlyList<string> x, IReadOnlyList<string> y) => x.ToHashSet(StringComparer.Ordinal).SetEquals(y);
        return Terms(a.Item.Preferred, b.Item.Preferred) && Terms(a.Item.Admitted, b.Item.Admitted) && Terms(a.Item.Forbidden, b.Item.Forbidden)
            && a.Segments.Count == b.Segments.Count
            && a.Segments.All(s => b.Segments.TryGetValue(s.Key, out var term)
                && (term == s.Value || (b.Sources.Contains(s.Value) && a.Sources.Contains(term))));
    }

    /// <summary>An entry's terms in the two languages, whatever their status and case.</summary>
    private static HashSet<string> TermsOf(Entry entry, TermIndex source, TermIndex target) =>
        new[] { source, target }.SelectMany(l => entry.Language(l.Name)?.Terms ?? []).Select(t => t.Text.Trim()).Where(t => t.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
