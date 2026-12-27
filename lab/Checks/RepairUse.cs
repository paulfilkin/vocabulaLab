using System.Globalization;
using System.Text.Json.Nodes;

namespace VocabulaLab.Checks;

/// <summary>
/// A condition against the draft, in a run: of the places without their preferred term in the draft, those that have it now
/// (<paramref name="Gained"/>) and those still without it; the places that had it and don't now (<paramref name="Lost"/>);
/// the segments whose text is another one; and, over the segments that were sent again, how close the text is to the
/// draft's (<see cref="ChrF"/>), null when none was.
/// </summary>
public sealed record RepairSide(string Condition, Spread Gained, Spread Still, Spread Lost, Spread Changed, Spread? Likeness);

/// <summary>
/// What correcting a translation did to it (#99), over the runs: how many of the segments were sent again, how many places
/// of the draft were without their preferred term, and each of the two conditions against the draft, but for the draft
/// itself.  The places and the changed segments are those of the segments translated in all of them.
/// </summary>
/// <param name="Condition">The condition that corrects.</param>
/// <param name="Draft">The condition whose translation it corrects.</param>
/// <param name="Segments">The segments of the text.</param>
/// <param name="Sent">In a run, the segments sent again.</param>
/// <param name="Missing">In a run, the places without their preferred term in the draft.</param>
public sealed record RepairUse(string Condition, string Draft, int Segments, Spread Sent, Spread Missing, IReadOnlyList<RepairSide> Sides)
{
    /// <summary>From a condition in <c>run.json</c>: the condition whose translation it corrects; null for one that translates.</summary>
    internal static string? DraftOf(JsonNode? condition) => condition?["corrects"]?.GetValue<string>();

    /// <summary>From a file in <c>run.json</c>: the numbers of the segments sent again.</summary>
    internal static IReadOnlyList<int> SentIn(JsonNode? file) => (file?["sentAgain"]?.AsArray() ?? []).Select(s => s!["segment"]!.GetValue<int>()).ToList();

    /// <summary>One run: the draft checked, the segments sent again, and the two conditions compared.</summary>
    internal sealed record Run(AfterCheckResult Draft, IReadOnlyList<int> Sent, CompareResult Result);

    internal static RepairUse Of(string condition, string draft, (string First, string Second) names, IReadOnlyList<Run> runs)
    {
        var sides = new List<RepairSide>();
        var missing = new List<double?>();
        foreach (var (name, first) in new[] { (names.First, true), (names.Second, false) }.Where(s => s.Item1 != draft))
        {
            var counts = runs.Select(r => Count(r, first)).ToList();
            missing = counts.Select(c => (double?)(c.Gained + c.Still)).ToList();
            Spread Over(Func<Counts, double?> figure) => Spread.Of(counts.Select(figure))!;
            sides.Add(new RepairSide(name, Over(c => c.Gained), Over(c => c.Still), Over(c => c.Lost), Over(c => c.Changed), Spread.Of(counts.Select(c => c.Likeness))));
        }
        return new RepairUse(condition, draft, runs[0].Result.Pairs.Count, Spread.Of(runs.Select(r => (double?)r.Sent.Count))!, Spread.Of(missing)!, sides);
    }

    private readonly record struct Counts(int Gained, int Still, int Lost, int Changed, double? Likeness);

    private static Counts Count(Run run, bool first)
    {
        // The files of a run have the same segments, so a segment has one location in all of them.
        var drafts = run.Draft.Pairs.Where(p => p.Translated).ToDictionary(p => p.Location, p => p.Target!, StringComparer.Ordinal);
        var right = run.Draft.Findings.Where(f => CompareCheck.Side(f).Rank == 3).Select(f => (f.Location, f.Entry)).ToHashSet();
        var (gained, still, lost) = (0, 0, 0);
        foreach (var f in run.Result.TranslatedOnBoth().Where(f => drafts.ContainsKey(f.FirstLocation)))
        {
            var has = (first ? f.First : f.Second).Rank == 3;
            if (right.Contains((f.FirstLocation, f.Entry))) lost += has ? 0 : 1;
            else if (has) gained++;
            else still++;
        }
        var texts = run.Result.Pairs.Where(p => p.Translated && drafts.ContainsKey(p.FirstLocation))
            .Select(p => (p.FirstLocation, Text: (first ? p.FirstTarget : p.SecondTarget)!, Draft: drafts[p.FirstLocation])).ToList();
        var sent = run.Sent.Select(n => n.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
        var again = texts.Where(t => sent.Contains(t.FirstLocation)).Select(t => (t.Text, t.Draft)).ToList();
        return new Counts(gained, still, lost, texts.Count(t => !string.Equals(t.Text, t.Draft, StringComparison.Ordinal)), again.Count == 0 ? null : ChrF.File(again));
    }
}
