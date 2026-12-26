using System.Text;

namespace VocabulaLab.Checks;

/// <summary>The preferred terms used where the source doesn't have them (<see cref="AddedTerms"/>), as part of a comparison's and of the runs' summary and Markdown.</summary>
public static partial class Report
{
    private const string AddedMeans = "Added: the target has a preferred term, and the source segment has none of its source terms.  Extra: the target has the term more often than the source has its source terms.  Each term counts once in a segment.";

    private const string AddedNote = "These are places to look at, not errors: another word of the source can have the same translation, a term can stand for a pronoun of the source, and an inflected form can belong to another word.  So go by the change, not the number.";

    private static void AddedSummary(StringBuilder sb, CompareResult r, int top = 5)
    {
        var (first, second) = (r.AddedIn(first: true), r.AddedIn(first: false));
        sb.Append(Invariant, $"\nAdded and extra terms ({r.FirstLabel} / {r.SecondLabel}), over the {Segments(r.Pairs.Count(p => p.Translated))} translated on both sides:\n");
        var beside = r.Beside();
        foreach (var (i, (name, x, y)) in AddedRows(first, second).Index()) sb.Append(Invariant, $"- {name}: {x} / {y} ({y - x:+0;-0;0}){ReferenceHas(beside, i)}\n");
        var only = OnlyInSecond(r);
        if (only.Count > 0)
            sb.Append(Invariant, $"- Only in {r.SecondLabel} ({only.Count}{(only.Count > top ? $", the first {top}" : "")}): ")
                .AppendJoin("; ", only.Take(top).Select(p => PlaceText(p, p.Second!.Found, p.Second.Inflected))).Append(".\n");
        sb.Append("- ").Append(AddedMeans).Append('\n');
        if (first.All + second.All > 0) sb.Append("- ").Append(AddedNote).Append('\n');
    }

    private static void AddedMarkdown(StringBuilder sb, CompareResult r)
    {
        var (first, second) = (r.AddedIn(first: true), r.AddedIn(first: false));
        sb.Append(Invariant, $"## Added and extra terms\n\nOver the {Segments(r.Pairs.Count(p => p.Translated))} translated on both sides.  {AddedMeans}  A term that belongs to another entry whose source term is in the segment isn't counted.\n\n");
        sb.Append(Invariant, $"| | {Cell(r.FirstLabel)} | {Cell(r.SecondLabel)} | Change |\n|---|---|---|---|\n");
        foreach (var (name, x, y) in AddedRows(first, second)) sb.Append(Invariant, $"| {name} | {x} | {y} | {y - x:+0;-0;0} |\n");
        sb.Append('\n');
        if (first.All + second.All == 0) return;
        sb.Append(AddedNote).Append("\n\n");
        sb.Append(Invariant, $"### Only in {Cell(r.SecondLabel)}\n\n");
        var only = OnlyInSecond(r);
        if (only.Count == 0) { sb.Append("None.\n\n"); return; }
        sb.Append(Invariant, $"| Term | Entry | Source terms | Segment | Kind | Found | Source | {Cell(r.SecondLabel)} target |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var p in only)
            sb.Append(Invariant, $"| {TermCells(p.Term)} | {Cell(p.Pair.SecondLocation)} | {KindText(p, p.Second!.InTarget)} | {Cell(FoundText(p.Second.Found, p.Second.Inflected))} | {Cell(p.Pair.Source)} | {Cell(p.Pair.SecondTarget ?? "")} |\n");
        sb.Append('\n');
    }

    private static void AddedSummary(StringBuilder sb, RunsComparison r, Sides sides, (string First, string Second)? names, int top = 5)
    {
        var added = r.Added;
        sb.Append(Invariant, $"\nAdded and extra terms, {sides.Both}, the places in a run (mean; lowest to highest), and the change:\n");
        foreach (var (i, f) in added.Figures.Index()) sb.Append(Invariant, $"- {f.Name}: {SideBySide(names, PlacesText(f.First), PlacesText(f.Second))}; change {f.Change.Mean:+0.0;-0.0;0.0}{ReferenceHas(r.Reference, i)}\n");
        if (r.Unrelated is { } unrelated) sb.Append("- ").Append(UnrelatedText(unrelated, r)).Append("\n- ").Append(UnrelatedNote(unrelated, r)).Append('\n');
        sb.Append("- ").Append(OnlyText(added.Only, sides)).Append('\n');
        var more = added.Places.Where(p => p.Second > p.First).ToList();
        if (more.Count > 0)
            sb.Append(Invariant, $"- In more runs {sides.Second} than {sides.First} ({more.Count}{(more.Count > top ? $", the first {top}" : "")}): ")
                .AppendJoin("; ", more.Take(top).Select(p => string.Create(Invariant, $"{PlaceText(p.Place, p.Found, p.Inflected)}, {p.Second} run{(p.Second == 1 ? "" : "s")} against {p.First}"))).Append(".\n");
        sb.Append("- ").Append(AddedMeans).Append('\n');
        if (added.Places.Count > 0) sb.Append("- ").Append(AddedNote).Append('\n');
    }

    private static void AddedMarkdown(StringBuilder sb, RunsComparison r, Sides sides, string level)
    {
        var added = r.Added;
        sb.Append(Invariant, $"{level} Added and extra terms\n\nThe places in a run: the mean, and the lowest and highest run.  {AddedMeans}  A term that belongs to another entry whose source term is in the segment isn't counted.\n\n");
        sb.Append(Invariant, $"| | {Cell(Upper(sides.First))} | {Cell(Upper(sides.Second))} | Change |\n|---|---|---|---|\n");
        foreach (var f in added.Figures) sb.Append(Invariant, $"| {f.Name} | {PlacesText(f.First)} | {PlacesText(f.Second)} | {f.Change.Mean:+0.0;-0.0;0.0} |\n");
        if (r.Unrelated is { } unrelated) sb.Append('\n').Append(UnrelatedText(unrelated, r)).Append(".  ").Append(UnrelatedNote(unrelated, r)).Append('\n');
        sb.Append('\n').Append(OnlyText(added.Only, sides)).Append("\n\n");
        if (added.Places.Count == 0) return;
        sb.Append(AddedNote).Append("\n\n");
        sb.Append(Invariant, $"Every place, with the number of the {r.Runs.Count} runs that have it.  The target is that of one of them.\n\n");
        sb.Append(Invariant, $"| Term | Entry | Source terms | Segment | Kind | Runs {Cell(sides.First)} | Runs {Cell(sides.Second)} | Found | Source | Target |\n|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var p in added.Places)
        {
            var (side, target) = p.Place.Second is { } second ? (second, p.Place.Pair.SecondTarget) : (p.Place.First!, p.Place.Pair.FirstTarget);
            sb.Append(Invariant, $"| {TermCells(p.Place.Term)} | {Cell(p.Place.Pair.FirstLocation)} | {KindText(p.Place, side.InTarget)} | {p.First} | {p.Second} | {Cell(FoundText(p.Found, p.Inflected))} | {Cell(p.Place.Pair.Source)} | {Cell(target ?? "")} |\n");
        }
        sb.Append('\n');
    }

    /// <summary>The places that only the second translation has, by term: the terms in the most segments first.</summary>
    private static List<ComparedPlace> OnlyInSecond(CompareResult r) => r.Added.Where(p => p.First is null).GroupBy(p => p.Term.Key)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.First().Term.Entries[0]).SelectMany(g => g).ToList();

    private static IEnumerable<(string, int, int)> AddedRows(AddedCounts first, AddedCounts second) => [("Added", first.Added, second.Added), ("Extra", first.Extra, second.Extra)];

    /// <summary>
    /// The reference's count to end the line of the added (0) or the extra terms (1) with; empty without a reference.  It
    /// is there as well as beside the reference, as the model left it out when it was only there.
    /// </summary>
    private static string ReferenceHas(BesideReference? r, int figure) => r is null ? ""
        : string.Create(Invariant, $"; the reference has {r.Added[figure].Reference:0.#}") + (r.Segments < r.Compared ? string.Create(Invariant, $", in {r.Segments} of the {r.Compared} segments") : "");

    /// <summary>How many of the unrelated terms each side has, ending with how many were sent, as the model left that out when it came first.</summary>
    private static string UnrelatedText(UnrelatedUse u, RunsComparison r) => string.Create(Invariant,
        $"Unrelated terms used: {SideBySide((r.Baseline, r.Condition), PlacesText(u.First), PlacesText(u.Second))}; '{u.Condition}' was sent {u.Sent.Mean:0.#} in a run");

    private static string UnrelatedNote(UnrelatedUse u, RunsComparison r) =>
        $"'{(u.Condition == r.Condition ? r.Baseline : r.Condition)}' wasn't sent the unrelated terms: its figure is how many turn up by themselves.";

    private static string OnlyText(AddedOnly o, Sides sides)
    {
        var text = string.Create(Invariant, $"Places that only one of the two has, in the same run: {sides.Second} {o.Second:0.0}, {sides.First} {o.First:0.0}.");
        return o is { WithinFirst: { } first, WithinSecond: { } second }
            ? text + string.Create(Invariant, $"  That only one of two runs of the same condition has: {sides.Second} {second:0.0}, {sides.First} {first:0.0}.") : text;
    }

    private static string PlacesText(Spread s) => string.Create(Invariant, $"{s.Mean:0.0}") + (s.Count > 1 ? string.Create(Invariant, $" ({s.Low:0} to {s.High:0})") : "");

    /// <summary>A place in a sentence: the term, its source terms, the segment and, where it isn't the term as it is, the form found.</summary>
    private static string PlaceText(ComparedPlace p, IReadOnlyList<string> found, bool inflected) =>
        $"{p.Term.Term} ({string.Join("; ", p.Term.SourceTerms)}), segment {p.Pair.FirstLocation}, {(p.Extra ? "extra" : "added")}{(inflected ? $", found as {string.Join("; ", found)}" : "")}";

    private static string TermCells(AddedTerm t) => $"{Cell(t.Term)} | {string.Join(", ", t.Entries)} | {Cell(string.Join("; ", t.SourceTerms))}";

    private static string KindText(ComparedPlace p, int inTarget) => p.Extra ? string.Create(Invariant, $"Extra: {inTarget} for {p.InSource}") : "Added";

    private static string FoundText(IReadOnlyList<string> found, bool inflected) => string.Join("; ", found) + (inflected ? " (inflected)" : "");
}
