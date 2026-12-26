using System.Globalization;
using System.Text.Json.Nodes;
using Vocabula.Terminology.Search.Stemming;

namespace VocabulaLab.Checks;

/// <summary>The entries whose forbidden terms a condition wasn't sent, as its record has them.</summary>
internal sealed record ForbiddenEntries(string Condition, IReadOnlySet<int> Entries)
{
    /// <summary>From a condition in <c>run.json</c>; null for one that leaves none out.</summary>
    public static ForbiddenEntries? Of(string name, JsonNode? condition) => condition?["forbidden"]?["entries"] is not JsonArray entries ? null
        : new(name, entries.Select(e => e!.GetValue<int>()).ToHashSet());
}

/// <summary>
/// A place with a forbidden term: the entry, its source terms, the segment, in how many runs the baseline and the
/// condition have one there, the forms found, whether each is an inflected one, which can be another word that has the
/// same stem, the source, and the target of one of the runs, of the condition where it has one.
/// </summary>
public sealed record ForbiddenPlace(int Entry, IReadOnlyList<string> SourceTerms, string Location, int First, int Second,
    IReadOnlyList<string> Found, bool Inflected, string Source, string Target);

/// <summary>
/// What leaving out the forbidden terms did (#96), over the runs and for the entries that have some: how many entries and,
/// in a run, how many places translated on both sides; the share of those places with a forbidden term of the entry
/// (<paramref name="Forbidden"/>) and with its preferred term (<paramref name="Preferred"/>); and the change in the share
/// with a forbidden term by entry, the runs added together, where a net change above 0 is more forbidden terms.
/// </summary>
public sealed record ForbiddenUse(string Condition, int Entries, Spread Places, FigureAcrossRuns Forbidden, FigureAcrossRuns Preferred, EntryEffect ByEntry)
{
    /// <summary>The places with a forbidden term, those with the largest difference between the two sides first.</summary>
    public required IReadOnlyList<ForbiddenPlace> Found { get; init; }

    internal static ForbiddenUse Of(ForbiddenEntries left, IReadOnlyList<CompareResult> results)
    {
        var runs = results.Select(r => r.TranslatedOnBoth().Where(f => left.Entries.Contains(f.Entry)).ToList()).ToList();
        FigureAcrossRuns Figure(string name, Func<CompareSide, bool> has)
        {
            double? Share(List<CompareFinding> places, Func<CompareFinding, CompareSide> side) =>
                places.Count == 0 ? null : (double)places.Count(f => has(side(f))) / places.Count;
            return new(name, Spread.Of(runs.Select(r => Share(r, f => f.First))), Spread.Of(runs.Select(r => Share(r, f => f.Second))),
                Spread.Of(runs.Select(r => Share(r, f => f.Second) - Share(r, f => f.First))));
        }

        var terms = results.SelectMany(r => r.Entries).GroupBy(e => e.Entry).ToDictionary(g => g.Key, g => g.First().SourceTerms);
        // In entry order, so the same translations give the same resamples.
        var byEntry = EntryEffect.Of(runs.SelectMany(r => r).GroupBy(f => f.Entry).OrderBy(g => g.Key)
            .Select(g => new EntryChange(g.Key, terms[g.Key], g.Count(), g.Count(f => Has(f.Second)) - g.Count(f => Has(f.First)))).ToList(), results.Count);
        return new ForbiddenUse(left.Condition, left.Entries.Count, Spread.Of(runs.Select(r => (double?)r.Count))!,
            Figure("Forbidden term", Has), Figure("Preferred term", s => s.Rank == 3), byEntry) { Found = PlacesOf(runs, results, terms) };
    }

    private static bool Has(CompareSide side) => side.Forbidden.Count > 0;

    private static List<ForbiddenPlace> PlacesOf(List<List<CompareFinding>> runs, IReadOnlyList<CompareResult> results, Dictionary<int, IReadOnlyList<string>> terms)
    {
        var culture = results[0].TargetCulture;
        var stemmer = Stemmers.For(culture);
        var order = results[0].Pairs.Index().ToDictionary(p => p.Item.FirstLocation, p => p.Index);
        return runs.SelectMany(r => r).Where(f => Has(f.First) || Has(f.Second)).GroupBy(f => (f.FirstLocation, f.Entry)).Select(g =>
        {
            var sides = g.Select(f => f.Second).Concat(g.Select(f => f.First)).Where(Has).ToList();
            var found = sides.SelectMany(s => s.Forbidden.Select(t => (Term: t, Form: DocumentCheck.FormOf(t, s.Target!, culture, stemmer) ?? t))).ToList();
            return new ForbiddenPlace(g.Key.Entry, terms[g.Key.Entry], g.Key.FirstLocation, g.Count(f => Has(f.First)), g.Count(f => Has(f.Second)),
                found.Select(x => x.Form).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), found.All(x => IsAnotherForm(x.Term, x.Form, culture)), g.First().Source, sides[0].Target!);
        })
        .OrderByDescending(p => Math.Abs(p.Second - p.First)).ThenByDescending(p => p.First + p.Second).ThenBy(p => order[p.Location]).ThenBy(p => p.Entry).ToList();
    }

    private static bool IsAnotherForm(string term, string form, CultureInfo culture) => DocumentCheck.WordsKey(term, culture) != DocumentCheck.WordsKey(form, culture);
}
