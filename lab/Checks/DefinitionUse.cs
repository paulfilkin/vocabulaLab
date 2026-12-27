using System.Text.Json.Nodes;

namespace VocabulaLab.Checks;

/// <summary>The entries whose definitions or notes a condition was sent, and how many entries in the text share a source term with another one, as its record has them.</summary>
internal sealed record DescribedEntries(string Condition, IReadOnlySet<int> Entries, int SharingSource)
{
    /// <summary>From a condition in <c>run.json</c>; null for one that sends none.</summary>
    public static DescribedEntries? Of(string name, JsonNode? condition) => condition?["definitions"] is not { } sent || sent["entries"] is not JsonArray entries ? null
        : new(name, entries.Select(e => e!["entry"]!.GetValue<int>()).ToHashSet(), sent["sharingSource"]?.GetValue<int>() ?? 0);
}

/// <summary>
/// What sending the definitions and notes did (#97), over the runs and for the entries that have some: how many entries
/// and, in a run, how many places translated on both sides; the share of those places with the entry's preferred term; and
/// the change in it by entry, the runs added together.  <paramref name="SharingSource"/> is how many entries in the text
/// share a source term with another one.
/// </summary>
public sealed record DefinitionUse(string Condition, int Entries, int SharingSource, Spread Places, FigureAcrossRuns Preferred, EntryEffect ByEntry)
{
    /// <summary>Whether an entry has its preferred term in fewer places with its definition or note than without, on whichever side <see cref="Condition"/> is.</summary>
    public required bool SomeLower { get; init; }

    internal static DefinitionUse Of(DescribedEntries sent, IReadOnlyList<CompareResult> results, bool baseline)
    {
        var runs = results.Select(r => r.TranslatedOnBoth().Where(f => sent.Entries.Contains(f.Entry)).ToList()).ToList();
        double? Share(List<CompareFinding> places, Func<CompareFinding, CompareSide> side) =>
            places.Count == 0 ? null : (double)places.Count(f => side(f).Rank == 3) / places.Count;
        var preferred = new FigureAcrossRuns("Preferred term", Spread.Of(runs.Select(r => Share(r, f => f.First))), Spread.Of(runs.Select(r => Share(r, f => f.Second))),
            Spread.Of(runs.Select(r => Share(r, f => f.Second) - Share(r, f => f.First))));
        var byEntry = EntryEffect.Of(results, sent.Entries);
        return new DefinitionUse(sent.Condition, sent.Entries.Count, sent.SharingSource, Spread.Of(runs.Select(r => (double?)r.Count))!, preferred, byEntry)
        {
            SomeLower = byEntry.Entries.Any(e => (baseline ? -e.Net : e.Net) < 0),
        };
    }
}
