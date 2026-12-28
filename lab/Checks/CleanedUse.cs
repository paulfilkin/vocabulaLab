using System.Text.Json.Nodes;

namespace VocabulaLab.Checks;

/// <summary>
/// The second termbase a condition was sent the terms of, as its record has it: its path and checksum, its names for the
/// two languages, and the entries in the text that differ from the run's own termbase.
/// </summary>
internal sealed record SecondTermbase(string Condition, string Termbase, string? Sha256, string SourceLanguage, string TargetLanguage,
    IReadOnlyList<int> Changed, IReadOnlyList<int> OnlyOriginal, IReadOnlyList<int> OnlyCleaned)
{
    /// <summary>From a condition in <c>run.json</c>; null for one that was sent the run's own termbase, and for one whose record has lost it.</summary>
    public static SecondTermbase? Of(string name, JsonNode? condition)
    {
        if (condition?["cleaned"] is not JsonObject cleaned) return null;
        string? Text(string field) => cleaned[field]?.GetValue<string>();
        IReadOnlyList<int> Entries(string field) => cleaned[field]?.AsArray().Select(e => e!.GetValue<int>()).ToList() ?? [];
        return Text("termbase") is { } termbase && Text("sourceLanguage") is { } source && Text("targetLanguage") is { } target
            ? new(name, termbase, Text("sha256"), RunsCheck.IndexName(source), RunsCheck.IndexName(target), Entries("changed"), Entries("onlyOriginal"), Entries("onlyCleaned"))
            : null;
    }

    /// <summary>Whether a comparison with this condition is made: with another method too, the difference couldn't be put down to the termbase.</summary>
    public static bool Comparable(string other) => other == Translation.Condition.With.Name || other == Translation.Condition.Without.Name;
}

/// <summary>
/// What sending the terms of a cleaned termbase did (#125), over the runs.  The comparison's own figures are against the
/// cleaned termbase, as that is what the person now takes to be right.  Beside them are, for the entries that differ
/// between the two termbases, the share of their places with the preferred term (<paramref name="Preferred"/>) and the
/// change in it by entry, the runs added together; and against the original termbase the shares of all the entries
/// (<paramref name="Original"/>) and of those that differ (<paramref name="PreferredInOriginal"/>), without a test.  An
/// entry that is in one of the two only has figures only against that one.
/// </summary>
/// <param name="Condition">The condition that was sent the cleaned termbase's terms.</param>
/// <param name="Changed">The entries that are sent from both and not the same, by their number.</param>
/// <param name="Places">In a run, the places of the entries that differ that are translated on both sides, against the cleaned termbase.</param>
public sealed record CleanedUse(string Condition, IReadOnlyList<int> Changed, IReadOnlyList<int> OnlyOriginal, IReadOnlyList<int> OnlyCleaned,
    Spread Places, FigureAcrossRuns Preferred, EntryEffect ByEntry, IReadOnlyList<FigureAcrossRuns> Original, FigureAcrossRuns PreferredInOriginal)
{
    public int Differing => Changed.Count + OnlyOriginal.Count + OnlyCleaned.Count;

    /// <summary>From the runs' results against the cleaned termbase and against the original one, in the same order.</summary>
    internal static CleanedUse Of(SecondTermbase cleaned, IReadOnlyList<CompareResult> results, IReadOnlyList<CompareResult> originals)
    {
        var differing = cleaned.Changed.Concat(cleaned.OnlyOriginal).Concat(cleaned.OnlyCleaned).ToHashSet();
        List<List<CompareFinding>> Among(IReadOnlyList<CompareResult> of) => of.Select(r => r.TranslatedOnBoth().Where(f => differing.Contains(f.Entry)).ToList()).ToList();
        static FigureAcrossRuns Preferred(List<List<CompareFinding>> runs)
        {
            static double? Share(List<CompareFinding> places, Func<CompareFinding, CompareSide> side) =>
                places.Count == 0 ? null : (double)places.Count(f => side(f).Rank == 3) / places.Count;
            return new("Preferred term", Spread.Of(runs.Select(r => Share(r, f => f.First))), Spread.Of(runs.Select(r => Share(r, f => f.Second))),
                Spread.Of(runs.Select(r => Share(r, f => f.Second) - Share(r, f => f.First))));
        }

        var runs = Among(results);
        return new CleanedUse(cleaned.Condition, cleaned.Changed, cleaned.OnlyOriginal, cleaned.OnlyCleaned, Spread.Of(runs.Select(r => (double?)r.Count))!,
            Preferred(runs), EntryEffect.Of(results, differing), RunsCheck.Shares(originals.Select(r => r.Effect).ToList()), Preferred(Among(originals)));
    }
}
