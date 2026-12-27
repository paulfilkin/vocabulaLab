using System.Text;

namespace VocabulaLab.Checks;

/// <summary>What correcting the translation without the termbase did (<see cref="RepairUse"/>), in a comparison's summary, its Markdown and the short answer, each figure with the name of the condition it is of.</summary>
public static partial class Report
{
    private static void RepairSummary(StringBuilder sb, RunsComparison r)
    {
        if (r.Repair is not { } repair) return;
        sb.Append(Invariant, $"\n{RepairHeading(repair)}:\n");
        foreach (var line in RepairLines(repair)) sb.Append("- ").Append(line).Append('\n');
        sb.Append("- ").Append(RepairNote(repair, r)).Append('\n');
    }

    private static void RepairMarkdown(StringBuilder sb, RunsComparison r, string level)
    {
        if (r.Repair is not { } repair) return;
        sb.Append(Invariant, $"{level} The segments sent again\n\n{RepairHeading(repair)}.\n\n");
        foreach (var line in RepairLines(repair)) sb.Append("- ").Append(line).Append('\n');
        sb.Append('\n').Append(RepairNote(repair, r)).Append("\n\n");
    }

    private static string RepairHeading(RepairUse u) => $"What '{u.Condition}' did to the translation of '{u.Draft}', in a run (mean; lowest to highest)";

    private static IEnumerable<string> RepairLines(RepairUse u)
    {
        string Each(Func<RepairSide, string> figure) => string.Join(", ", u.Sides.Select(s => $"'{s.Condition}' {figure(s)}"));
        yield return string.Create(Invariant, $"Segments sent again: {PlacesText(u.Sent)}, of {u.Segments}");
        yield return $"Places without their preferred term in '{u.Draft}': {PlacesText(u.Missing)}.  Of those, with it now: {Each(s => PlacesText(s.Gained))}; still without it: {Each(s => PlacesText(s.Still))}";
        yield return $"Places that had their preferred term in '{u.Draft}' and lost it: {Each(s => PlacesText(s.Lost))}";
        yield return $"Segments whose text changed from '{u.Draft}': {Each(s => PlacesText(s.Changed))}";
        yield return $"How close the segments sent again stay to '{u.Draft}' (chrF, 100 is the same text): {Each(s => LikenessText(s.Likeness))}";
    }

    private static string LikenessText(Spread? s) => s is null ? "n/a"
        : string.Create(Invariant, $"{s.Mean:0.0}") + (s.Count > 1 ? string.Create(Invariant, $" ({s.Low:0.0} to {s.High:0.0})") : "");

    private static string RepairNote(RepairUse u, RunsComparison r) =>
        $"A place is a segment and an entry found in it.  Only the segments without a preferred term are sent again, so '{u.Condition}' can't change the others.  Fewer changes aren't necessarily better: the blind review shows which translation is."
        + (AgainstDraft(u, r) ? "  " + HeadStart(u) : "")
        + $"  To see each place, give compare_translations the files of '{u.Draft}' and '{u.Condition}' of one run.";

    /// <summary>Whether the comparison is with the translation that was corrected, where the figures can't tell the terms from another try.</summary>
    private static bool AgainstDraft(RepairUse u, RunsComparison r) => u.Draft == r.Baseline || u.Draft == r.Condition;

    private static string HeadStart(RepairUse u) =>
        $"Only the segments without a preferred term got a second try, so part of the change from '{u.Draft}' to '{u.Condition}' can be the model's own variation, not the terms.";

    private static IEnumerable<string> ShortRepair(RepairUse u, RunsComparison r)
    {
        string Each(Func<RepairSide, string> figure) => string.Join(", ", u.Sides.Select(s => $"'{s.Condition}' {figure(s)}"));
        yield return string.Create(Invariant, $"Sent again, in a run: {Places(u.Sent)} of the {u.Segments} segments.");
        yield return $"Of the {Places(u.Missing)} places without their preferred term in '{u.Draft}', with it now: {Each(s => Places(s.Gained))}.  Places that lost it: {Each(s => Places(s.Lost))}.";
        yield return $"Segments whose text changed from '{u.Draft}': {Each(s => Places(s.Changed))}.  How close those sent again stay to it (chrF, 100 is the same text): {Each(s => s.Likeness is { } x ? Places(x) : "n/a")}.";
        yield return AgainstDraft(u, r) ? $"**{HeadStart(u)}**" : "**Fewer changes aren't necessarily better.  The blind review shows which translation is.**";
    }
}
