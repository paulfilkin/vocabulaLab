using System.Text;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>The entries with a definition or a note in a comparison over the runs (<see cref="DefinitionUse"/>), in its summary and its Markdown, each figure with the name of the condition it is of.</summary>
public static partial class Report
{
    private static void DefinitionSummary(StringBuilder sb, RunsComparison r)
    {
        if (r.Definitions is not { } sent) return;
        sb.Append("\nEntries that have a definition or a note, the share of their places (mean; lowest to highest; 95% confidence interval):\n");
        foreach (var line in DefinitionLines(sent, r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append("- ").Append(DefinitionNote(sent, r)).Append('\n');
    }

    private static void DefinitionMarkdown(StringBuilder sb, RunsComparison r, string level)
    {
        if (r.Definitions is not { } sent) return;
        sb.Append(Invariant, $"{level} Entries with a definition or a note\n\nEach share is the mean, the lowest and highest run, and the mean's 95% confidence interval.\n\n");
        foreach (var line in DefinitionLines(sent, r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append('\n').Append(DefinitionNote(sent, r)).Append("\n\n");
    }

    private static IEnumerable<string> DefinitionLines(DefinitionUse d, RunsComparison r)
    {
        yield return $"Entries that have a definition or a note, with the preferred term: {SideBySide((r.Baseline, r.Condition), ShareText(d.Preferred.First), ShareText(d.Preferred.Second))}; change {PointsText(d.Preferred.Change)}";
        if (d.ByEntry.Entries.Count > 0)
            yield return $"The change in their share, by entry: {string.Join("  ", EntryLines(d.ByEntry))}  This is a test of its own: it isn't corrected for other comparisons.";
    }

    private static string DefinitionNote(DefinitionUse d, RunsComparison r)
    {
        var other = d.Condition == r.Condition ? r.Baseline : r.Condition;
        return string.Create(Invariant, $"'{d.Condition}' was sent the definitions or notes of {d.Entries} entr{(d.Entries == 1 ? "y" : "ies")}, in {d.Places.Mean:0.#} places; '{other}' was {(other == Condition.Without.Name ? "sent no terms at all" : "not")}.  ")
            + $"'{d.Condition}' may leave out an entry where they show another sense, so a lower share isn't necessarily worse: the blind review shows whether the sense is right."
            + (d.SharingSource == 0 ? "" : string.Create(Invariant, $"  {d.SharingSource} entries in the text share a source term with another one: where only one of them fits, the others count as without their preferred term."));
    }

    /// <summary>For the short answer, when entries share a source term: without it, the most that is possible looks like a low share.</summary>
    private static string SharingNote(DefinitionUse d) => string.Create(Invariant,
        $"**{d.SharingSource} entries in the text share a source term with another one.  Usually only one of them fits, so these shares can't reach 100%, and they don't show whether the sense is right.  The blind review does.**");

    /// <summary>For the short answer, when an entry has its preferred term less often with its definition or note.</summary>
    private static string LowerNote(DefinitionUse d) =>
        $"**A lower share for an entry isn't necessarily worse: '{d.Condition}' may leave it out where its definition or note shows another sense.  The blind review shows whether that was right.**";
}
