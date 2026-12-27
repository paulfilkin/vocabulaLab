using System.Text;

namespace VocabulaLab.Checks;

/// <summary>The term check sample (<see cref="CheckSample"/>) and its review (<see cref="SampleReviewResult"/>), as summaries and Markdown.</summary>
public static partial class Report
{
    private const string SampleNote = "The figures apply to this translation and termbase.  The intervals cover looking at a sample instead of every place, not another text or another person's answers.  Source terms the check didn't find at all aren't in the sample.";

    private const string MatchingNote = "A matching error is a place where the check's result isn't what the person found, or where the entry doesn't apply, so the source was matched wrongly.  \"Not used\" is right when none of the entry's terms is there, whether or not the translation is good.";

    private const string NothingAnswered = "No row has an answer yet, so there are no figures: a person who reads both languages fills in the workbook first.";

    /// <summary>Writes the sample's workbook to the report folder, under a name that is free; returns its path.</summary>
    public static string Write(CheckSample sample, string? folder = null, DateTime? now = null)
    {
        var (file, path) = Reserve("sample_" + Path.GetFileName(sample.Check.Document), ".xlsx", folder, now);
        file.Dispose();
        return SampleWorkbook.Write(sample, path);
    }

    /// <summary>The sample drawn: each outcome's places and rows, and what the person does next.</summary>
    public static string Summary(CheckSample s, string workbookPath)
    {
        var r = s.Check;
        var sb = new StringBuilder();
        sb.Append(Invariant, $"Sample of the term check's results, for a person to judge\nDocument: {r.Document}\nTermbase: {r.Termbase}\nSource language: {r.SourceLanguage}; target language: {r.TargetLanguage}\n");
        if (r.Regions is { } regions) sb.Append(regions).Append('\n');
        WordFormLines(sb, r.FormWarnings, "\n");
        sb.Append(Invariant, $"Rows to answer: {s.Places.Count}, from {r.Findings.Count} places (a segment and an entry whose source term is in it).  Seed: {s.Seed}.\n\n");
        foreach (var o in s.Outcomes) sb.Append(Invariant, $"- {CheckSample.Name(o.Outcome)}: {o.Drawn} of {o.Places}\n");
        sb.Append(Invariant, $"\nEntries in the sample: {s.Places.Select(p => p.Finding.Entry).Distinct().Count()} of {r.Findings.Select(f => f.Entry).Distinct().Count()}.\n");
        sb.Append(Invariant, $"\nThe workbook: {workbookPath}\n");
        sb.Append("A person who reads both languages picks an answer in each row, from the list in the Answer column.  The Settings sheet explains the answers.  The rows don't show what the check found, so the person shouldn't look at a report on this translation first.  Then summarise_review works out how often the check was wrong.\n");
        return sb.ToString();
    }

    /// <summary>Writes the sample review's Markdown report and returns its path.</summary>
    public static string Write(SampleReviewResult r, string? folder = null, DateTime? now = null) =>
        Save("review_" + Path.GetFileName(r.Workbook), Markdown(r), folder, now);

    /// <summary>How often the check was wrong, by outcome and over the document, the entries it was wrong for, and the rows still to answer.</summary>
    public static string Summary(SampleReviewResult r, string? reportPath, int top = 5)
    {
        var sb = new StringBuilder();
        SampleHeading(sb, r, "\n");
        if (r.Answered == 0)
        {
            sb.Append('\n').Append(NothingAnswered).Append('\n');
            if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
            return sb.ToString();
        }
        sb.Append("\nMatching errors by the check's result (wrong of answered, of the places in the document):\n");
        foreach (var o in r.Outcomes.Where(o => o.Places > 0))
            sb.Append(Invariant, $"- {CheckSample.Name(o.Outcome)}: {o.Wrong} of {o.Answered}, of {o.Places}{(o.Rate is { } rate ? $": {ShareText(rate)}" : "; no row answered yet")}\n");
        sb.Append("\nOver the whole document, each result weighted by how often it occurs:\n");
        foreach (var line in DocumentLines(r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append("\nThe person's answers:\n");
        foreach (var o in r.Outcomes.Where(o => o.Answered > 0)) sb.Append(Invariant, $"- {CheckSample.Name(o.Outcome)}: {string.Join("; ", o.Answers.Select(a => $"{SampleWorkbook.Text(a.Answer)} {a.Count}"))}\n");
        var entries = ErrorsByEntry(r);
        if (entries.Count > 0)
            sb.Append(Invariant, $"\nEntries with a matching error in the sample{(entries.Count > top ? $", the {top} with the most of {entries.Count}" : "")}: ")
                .AppendJoin("; ", entries.Take(top).Select(e => $"entry {e.Entry} ({e.Term}) {e.Wrong} of {e.Answered}")).Append(".\n");
        if (RepeatedLine(r) is { } repeated) sb.Append(repeated).Append('\n');
        if (Unanswered(r) is { Count: > 0 } open) sb.Append(Invariant, $"\nStill to answer ({open.Count}): number {Some(open)}.  The figures assume that these rows are like the others.\n");
        sb.Append('\n').Append(MatchingNote).Append("  ").Append(SampleNote).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole sample review as Markdown: the figures, the answers for each result, and every place that counts as an error.</summary>
    public static string Markdown(SampleReviewResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# How often the term check is wrong: {Cell(Path.GetFileName(r.Workbook))}\n\n");
        SampleHeading(sb, r, "  \n");
        if (r.Answered == 0) return sb.Append('\n').Append(NothingAnswered).Append('\n').ToString();
        sb.Append('\n').Append(SampleNote).Append("\n\n## Over the whole document\n\nEach result is weighted by how often it occurs in the document.\n\n");
        foreach (var line in DocumentLines(r)) sb.Append("- ").Append(Cell(line)).Append('\n');

        sb.Append("\n## By the check's result\n\n").Append(MatchingNote).Append("\n\n| The check's result | Places | Entries | Sampled | Answered | Matching errors | Share, 95% interval |\n|---|---|---|---|---|---|---|\n");
        foreach (var o in r.Outcomes)
            sb.Append(Invariant, $"| {CheckSample.Name(o.Outcome)} | {o.Places} | {o.Entries} | {o.Sampled} | {o.Answered} | {o.Wrong} | {(o.Rate is { } rate ? ShareText(rate) : "n/a")} |\n");
        sb.Append(Invariant, $"\n## The person's answers\n\n| Answer | {string.Join(" | ", r.Outcomes.Select(o => CheckSample.Name(o.Outcome)))} |\n|---|{string.Concat(r.Outcomes.Select(_ => "---|"))}\n");
        foreach (var (answer, text, _) in SampleWorkbook.Answers)
            sb.Append(Invariant, $"| {text} | {string.Join(" | ", r.Outcomes.Select(o => o.Answers.FirstOrDefault(a => a.Answer == answer).Count))} |\n");
        sb.Append('\n');

        var errors = r.Rows.Where(x => x.MatchingError || x.Miss || x.FalseAlarm).ToList();
        if (errors.Count > 0)
        {
            sb.Append("## Every place that counts as an error\n\n");
            if (RepeatedLine(r) is { } repeated) sb.Append(repeated).Append("\n\n");
            sb.Append("| No. | Counts as | The check's result | The person's answer | Entry | Source term | Segment | Source | Target | Note |\n|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var x in errors)
            {
                var kinds = string.Join(", ", new[] { x.MatchingError ? "matching error" : null, x.Miss ? "miss" : null, x.FalseAlarm ? "false alarm" : null }.OfType<string>());
                var found = x.Outcome == CheckOutcome.Forbidden ? x.Forbidden : x.Found;
                sb.Append(Invariant, $"| {x.Number} | {kinds} | {CheckSample.Name(x.Outcome)}{(found.Length > 0 ? $" ({Cell(found)})" : "")} | {SampleWorkbook.Text(x.Answer!.Value)} | {x.Entry} | {Cell(x.SourceTerm)} | {Cell(x.Segment)} | {Cell(x.Source)} | {Cell(x.Target)} | {Cell(x.Note)} |\n");
            }
            sb.Append('\n');
        }
        var entries = ErrorsByEntry(r);
        if (entries.Count > 0)
        {
            sb.Append("## Matching errors by entry\n\n| Entry | Source term | Matching errors | Rows answered |\n|---|---|---|---|\n");
            foreach (var e in entries) sb.Append(Invariant, $"| {e.Entry} | {Cell(e.Term)} | {e.Wrong} | {e.Answered} |\n");
            sb.Append('\n');
        }
        if (Unanswered(r) is { Count: > 0 } open) sb.Append(Invariant, $"## Still to answer\n\nThe figures assume that these rows are like the others: number {string.Join(", ", open)}.\n");
        return sb.ToString();
    }

    private static void SampleHeading(StringBuilder sb, SampleReviewResult r, string end)
    {
        sb.Append(Invariant, $"Term check sample: {r.Workbook}{end}");
        sb.Append(Invariant, $"Document: {r.Document}{end}");
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
        sb.Append(Invariant, $"Places checked in the document (a segment and an entry whose source term is in it): {r.Places}, of {r.Entries} entries.{end}");
        sb.Append(Invariant, $"Rows in the sample: {r.Rows.Count}, of {r.Rows.Select(x => x.Entry).Distinct().Count()} entries; answered: {r.Answered}; still to answer: {r.Rows.Count - r.Answered}.  Seed: {r.Seed}.{end}");
    }

    /// <summary>The figures over the document, in sentences, or what has to be answered first.</summary>
    private static IEnumerable<string> DocumentLines(SampleReviewResult r)
    {
        const string first = "can't be worked out until every result it needs has an answered row";
        yield return r.MatchingErrors is { } matching ? $"Matching errors: {ShareText(matching)} of the {r.Places.ToString(Invariant)} places." : $"Matching errors: {first}.";
        yield return $"The preferred term's share: {Rate(r.PreferredByCheck)} by the check" + (r.Preferred is { } preferred ? $"; {ShareText(preferred)} by the person's answers." : $"; by the person's answers it {first}.");
        yield return r.Passed == 0 ? "Misses: the check passed no place."
            : r.Misses is { } misses ? $"Misses: {ShareText(misses)} of the {r.Passed.ToString(Invariant)} places the check passes (Used, Inflected or Admitted) have a deprecated, wrong or missing term."
            : $"Misses: {first}.";
        yield return r.Flagged == 0 ? "False alarms: the check flagged no place."
            : r.FalseAlarms is { } alarms ? $"False alarms: {ShareText(alarms)} of the {r.Flagged.ToString(Invariant)} places the check flags (Not used, or a forbidden term found) have nothing wrong."
            : $"False alarms: {first}.";
        if (r.WrongForm is { Share: > 0 } form) yield return $"The preferred term in a wrong form: {ShareText(form)} of the places.  It counts as used, not as a miss.";
    }

    private static string ShareText(Estimate e) =>
        e.High - e.Low < 1e-12 ? $"{Rate(e.Share)} (every place answered)" : $"{Rate(e.Share)} (95% interval {Rate(e.Low)} to {Rate(e.High)})";

    private static IReadOnlyList<(int Entry, string Term, int Wrong, int Answered)> ErrorsByEntry(SampleReviewResult r) =>
        r.Rows.Where(x => x.Answer is not null).GroupBy(x => x.Entry)
            .Select(g => (g.Key, string.Join(", ", g.Select(x => x.SourceTerm).Distinct(StringComparer.Ordinal)), g.Count(x => x.MatchingError), g.Count()))
            .Where(e => e.Item3 > 0).OrderByDescending(e => e.Item3).ThenBy(e => e.Key).ToList();

    private static IReadOnlyList<string> Unanswered(SampleReviewResult r) => r.Rows.Where(x => x.Answer is null).Select(x => x.Number.ToString(Invariant)).ToList();

    /// <summary>How many of the errors in places the check passes can come from a repeated term: it passes when one of them is right, and the person judges the worst.</summary>
    private static string? RepeatedLine(SampleReviewResult r)
    {
        var passed = r.Rows.Where(x => x.MatchingError && CheckSample.Passes(x.Outcome)).ToList();
        var repeated = passed.Count(x => x.Times > 1);
        if (repeated == 0) return null;
        var which = passed.Count == 1 ? "The one matching error in a place the check passes is"
            : string.Create(Invariant, $"Of the {passed.Count} matching errors in places the check passes, {repeated} {(repeated == 1 ? "is" : "are")}");
        return $"{which} in a segment that has the source term more than once: the check passes it when one of them is right, and the person judges the worst one.";
    }
}
