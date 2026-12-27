using System.Text;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>The forms of the preferred terms in a comparison over the runs with examples of inflected terms (<see cref="InflectionUse"/>), in its summary, its Markdown and the short answer, each figure with the name of the condition it is of.</summary>
public static partial class Report
{
    private const string OtherFormText = "Preferred term in another form than the termbase's, where both translations have it";

    private static void InflectionSummary(StringBuilder sb, RunsComparison r)
    {
        if (r.Inflection is not { } forms) return;
        sb.Append("\nThe forms of the preferred terms, the share of the places (mean; lowest to highest; 95% confidence interval):\n");
        foreach (var line in InflectionLines(forms, r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append("- ").Append(InflectionNote(forms, r)).Append('\n');
    }

    private static void InflectionMarkdown(StringBuilder sb, RunsComparison r, string level)
    {
        if (r.Inflection is not { } forms) return;
        sb.Append(Invariant, $"{level} The forms of the preferred terms\n\nEach share is the mean, the lowest and highest run, and the mean's 95% confidence interval.\n\n");
        foreach (var line in InflectionLines(forms, r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append('\n').Append(InflectionNote(forms, r)).Append("\n\n");
    }

    private static IEnumerable<string> InflectionLines(InflectionUse f, RunsComparison r)
    {
        if (NoForms(f) is { } none)
        {
            yield return none;
            yield break;
        }
        yield return $"{OtherFormText}: {SideBySide((r.Baseline, r.Condition), ShareText(f.OtherForm.First), ShareText(f.OtherForm.Second))}; change {PointsText(f.OtherForm.Change)}";
        yield return $"The change in that share, by entry: {string.Join("  ", EntryLines(f.ByEntry, "inflected"))}  This is a test of its own: it isn't corrected for other comparisons.";
    }

    private static string InflectionNote(InflectionUse f, RunsComparison r)
    {
        var other = f.Condition == r.Condition ? r.Baseline : r.Condition;
        return string.Create(Invariant, $"'{f.Condition}' was sent {f.Examples} example{(f.Examples == 1 ? "" : "s")} of terms fitted into sentences; '{other}' was {(other == Condition.Without.Name ? "sent no terms at all" : "not")}.  In a run, both have the preferred term in {f.Places.Mean:0.#} places.")
            + "  The share shows whether the forms changed, not whether they are right: the blind review shows that.";
    }

    /// <summary>For the short answer: the share, its test and what it can't show, or why there is none.</summary>
    private static IEnumerable<string> ShortInflection(InflectionUse f, RunsComparison r)
    {
        if (NoForms(f) is { } none) yield return none;
        else yield return $"{OtherFormText}: {SideBySide((r.Baseline, r.Condition), Rate(f.OtherForm.First?.Mean), Rate(f.OtherForm.Second?.Mean))}.  {ShortTest(f.ByEntry)}";
        yield return "**These figures can't show whether the terms are in the right form.  The blind review does.**";
    }

    /// <summary>Why there is no share of terms in another form; null when there is one.</summary>
    private static string? NoForms(InflectionUse f) =>
        !f.Counted ? "How often the preferred term is in another form than the termbase's isn't counted, as inflected terms aren't recognised in this target language."
        : f.ByEntry.Entries.Count == 0 ? "In no place do both translations have the preferred term, so its forms can't be compared."
        : null;
}
