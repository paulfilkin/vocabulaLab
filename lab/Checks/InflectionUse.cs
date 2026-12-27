using System.Text.Json.Nodes;
using Vocabula.Terminology.Search.Stemming;

namespace VocabulaLab.Checks;

/// <summary>
/// What sending examples of inflected terms did (#98), over the runs: in the places where both translations have the
/// entry's preferred term, how often it is in another form than the termbase's, and the change in that by entry, the runs
/// added together.  A term in another form already counts as used, so the preferred term's share can't show it.  It shows
/// whether the forms changed, not whether they are right.  A segment with the term in both forms counts as having the
/// termbase's.
/// </summary>
/// <param name="Condition">The condition that was sent the examples.</param>
/// <param name="Examples">How many it was sent.</param>
/// <param name="Places">In a run, the places where both have the preferred term.</param>
public sealed record InflectionUse(string Condition, int Examples, Spread Places, FigureAcrossRuns OtherForm, EntryEffect ByEntry)
{
    /// <summary>Whether other forms are recognised in the target language (<see cref="WordForms"/>); without that there is no figure.</summary>
    public required bool Counted { get; init; }

    /// <summary>From a condition in <c>run.json</c>: how many examples it was sent; null for one that was sent none.</summary>
    internal static int? Sent(JsonNode? condition) => condition?["examples"]?["count"]?.GetValue<int>();

    internal static InflectionUse Of(string condition, int examples, IReadOnlyList<CompareResult> results)
    {
        var runs = results.Select(r => r.TranslatedOnBoth().Where(f => f.First.Rank == 3 && f.Second.Rank == 3).ToList()).ToList();
        static bool Other(CompareSide side) => side.Outcome == TermOutcome.Inflected;
        double? Share(List<CompareFinding> places, Func<CompareFinding, CompareSide> side) =>
            places.Count == 0 ? null : (double)places.Count(f => Other(side(f))) / places.Count;
        var figure = new FigureAcrossRuns("Preferred term in another form", Spread.Of(runs.Select(r => Share(r, f => f.First))), Spread.Of(runs.Select(r => Share(r, f => f.Second))),
            Spread.Of(runs.Select(r => Share(r, f => f.Second) - Share(r, f => f.First))));
        var terms = results.SelectMany(r => r.Entries).GroupBy(e => e.Entry).ToDictionary(g => g.Key, g => g.First().SourceTerms);
        // In entry order, so the same translations give the same resamples.
        var byEntry = EntryEffect.Of(runs.SelectMany(r => r).GroupBy(f => f.Entry).OrderBy(g => g.Key)
            .Select(g => new EntryChange(g.Key, terms[g.Key], g.Count(), g.Count(f => Other(f.Second)) - g.Count(f => Other(f.First)))).ToList(), results.Count);
        return new InflectionUse(condition, examples, Spread.Of(runs.Select(r => (double?)r.Count))!, figure, byEntry)
        {
            Counted = Stemmers.For(results[0].TargetCulture) is not null,
        };
    }
}
