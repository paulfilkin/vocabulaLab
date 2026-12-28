using System.Globalization;
using System.Text;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>
/// A document check in words: <see cref="Summary"/> for the tool's answer, <see cref="Markdown"/> for the report file,
/// and <see cref="Write"/> to save it.  English only: the reader is the model or the researcher.
/// </summary>
public static partial class Report
{
    /// <summary>Where reports go unless the tool is told otherwise.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "vocabulaLab", "reports");

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>The headline figures, and the most used entries.</summary>
    public static string Summary(DocumentCheckResult r, string? reportPath, int top = 15)
    {
        var sb = new StringBuilder();
        Heading(sb, r);
        sb.Append(Invariant, $"Entries used: {r.Entries.Count} of {r.EntriesInTermbase}.\n");
        if (r.TargetLanguage is not null)
            sb.Append(Invariant, $"Entries used without a preferred {r.TargetLanguage} term: {r.Entries.Count(e => e.TargetNote is not null)}.\n");
        if (r.Readiness is { } ready) sb.Append(Invariant, $"Readiness findings for the entries used: {ready.Findings.Count}.\n");
        if (r.Project is not null && r.Files is { } files)
        {
            sb.Append("\nFiles:\n");
            foreach (var f in files) sb.Append(Invariant, $"- {f.File}: {Segments(f.Segments)}, {f.WithTerms} with a termbase term ({f.Coverage * 100:0.0}%)\n");
        }
        if (r.Entries.Count > 0)
        {
            sb.Append(Invariant, $"\nMost used entries (of {r.Entries.Count}):\n");
            foreach (var e in r.Entries.Take(top)) sb.Append("- ").Append(EntryLine(e)).Append('\n');
        }
        if (r.Missing is { } missing)
        {
            sb.Append('\n').Append(CandidateCounts(r)).Append('\n');
            if (missing.Count > 0)
            {
                sb.Append(Invariant, $"Terms not in the termbase, most frequent first (of {missing.Count} listed):\n");
                foreach (var m in missing.Take(top))
                    sb.Append(Invariant, $"- {m.Term}: {m.Occurrences} occurrences in {Segments(m.Segments)}{(r.Project is null ? "" : $" of {m.Files} file{(m.Files == 1 ? "" : "s")}")}\n");
            }
            sb.Append(CandidateNote).Append('\n');
        }
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    private const string CandidateNote = "Candidates are found by frequency (word sequences that recur), not judged: some won't be terms.";

    private static string CandidateCounts(DocumentCheckResult r) =>
        $"Candidate terms in the document: {r.CandidatesFound.ToString(Invariant)}; already in the termbase: {r.CandidatesKnown.ToString(Invariant)}; not in it: {(r.CandidatesFound - r.CandidatesKnown).ToString(Invariant)}.";

    /// <summary>The whole check as Markdown.</summary>
    public static string Markdown(DocumentCheckResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Document check: {Path.GetFileName(r.Document)}\n\n");
        Heading(sb, r, markdown: true);
        sb.Append(Invariant, $"Entries used: {r.Entries.Count} of {r.EntriesInTermbase}.\n\n");

        if (r.Project is not null && r.Files is { } files)
        {
            sb.Append("## Files\n\n| File | Segments | With a termbase term | Coverage |\n|---|---|---|---|\n");
            foreach (var f in files) sb.Append(Invariant, $"| {Cell(f.File)} | {f.Segments} | {f.WithTerms} | {f.Coverage * 100:0.0}% |\n");
            sb.Append('\n');
        }

        sb.Append("## Entries used\n\n");
        if (r.Entries.Count == 0) sb.Append("None of the termbase's source terms is in the document.\n\n");
        else
        {
            sb.Append(r.TargetLanguage is null ? "| Entry | Segments | Terms found |\n|---|---|---|\n"
                : "| Entry | Segments | Terms found | Preferred target |\n|---|---|---|---|\n");
            foreach (var e in r.Entries)
            {
                sb.Append(Invariant, $"| {e.Entry} | {e.Segments} | {Cell(string.Join("; ", e.Terms.Select(TermText)))} |");
                if (r.TargetLanguage is not null) sb.Append(' ').Append(Cell(e.TargetNote is null ? string.Join("; ", e.Preferred) : $"({e.TargetNote})")).Append(" |");
                sb.Append('\n');
            }
            sb.Append('\n');
        }

        if (r.Missing is { } missing)
        {
            sb.Append("## Terms not in the termbase\n\n").Append(CandidateCounts(r)).Append("  \n").Append(CandidateNote).Append("\n\n");
            if (missing.Count == 0) sb.Append("None: every candidate is in the termbase.\n\n");
            else
            {
                var project = r.Project is not null;
                sb.Append("| Term | Forms | Occurrences | Segments |").Append(project ? " Files |" : "").Append(" First segment |\n")
                    .Append("|---|---|---|---|").Append(project ? "---|" : "").Append("---|\n");
                foreach (var m in missing)
                {
                    var where = project ? $"{m.SampleFile} {m.SampleLocation}" : m.SampleLocation;
                    sb.Append(Invariant, $"| {Cell(m.Term)} | {Cell(string.Join("; ", m.Forms))} | {m.Occurrences} | {m.Segments} |")
                        .Append(project ? $" {m.Files.ToString(Invariant)} |" : "")
                        .Append(Invariant, $" {Cell(where)}: {Cell(m.Sample)} |\n");
                }
                sb.Append('\n');
            }
        }

        if (r.Readiness is { } ready)
        {
            sb.Append("## Readiness of the entries used\n\n");
            if (ready.Findings.Count == 0) sb.Append("No findings.\n");
            foreach (var f in ready.Findings) sb.Append("- ").Append(Cell(Describe(f))).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Saves the Markdown report in a folder, named by the document and the time; returns its path.</summary>
    public static string Write(DocumentCheckResult r, string? folder = null, DateTime? now = null) => Save(r.Document, Markdown(r), folder, now);

    /// <inheritdoc cref="Write(DocumentCheckResult, string?, DateTime?)"/>
    public static string Write(AfterCheckResult r, string? folder = null, DateTime? now = null) => Save(r.Document, Markdown(r), folder, now);

    /// <summary>Never replaces a report: when the name is taken, -2, -3 and so on follow the time.</summary>
    private static string Save(string document, string markdown, string? folder, DateTime? now)
    {
        var (file, path) = Reserve(document, ".md", folder, now);
        using var writer = new StreamWriter(file, new UTF8Encoding(false));
        writer.Write(markdown);
        return path;
    }

    /// <summary>Creates the file under the first name that is free, and leaves it open.</summary>
    private static (FileStream File, string Path) Reserve(string document, string extension, string? folder, DateTime? now)
    {
        folder ??= DefaultFolder;
        Directory.CreateDirectory(folder);
        var stamp = (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss", Invariant);
        var name = $"{Path.GetFileNameWithoutExtension(document)}_{stamp}";
        var path = Path.Combine(folder, name + extension);
        for (var n = 2; ; n++)
        {
            if (Create(path) is { } file) return (file, path);
            path = Path.Combine(folder, string.Create(Invariant, $"{name}-{n}{extension}"));
        }

        // Creating the file is what takes the name: a client can call tools at the same moment, and two calls that
        // only looked for a free name could both find the same one.
        static FileStream? Create(string path)
        {
            try { return new FileStream(path, FileMode.CreateNew, FileAccess.Write); }
            catch (IOException) when (File.Exists(path)) { return null; }
        }
    }

    /// <summary>The after check's headline figures, and the entries with the most findings to review.</summary>
    public static string Summary(AfterCheckResult r, string? reportPath, int top = 15, string? workbookPath = null)
    {
        var sb = new StringBuilder();
        AfterHeading(sb, r);
        Outcomes(sb, r, "\n");
        if (r.Project is not null)
        {
            sb.Append("\nFiles:\n");
            foreach (var f in r.Files)
                sb.Append(Invariant, $"- {f.File}: {Segments(f.Segments)} ({f.Untranslated} untranslated), {f.WithTerms} with a term; used {f.Used}, inflected {f.Inflected}, admitted {f.Admitted}, not used {f.NotUsed}; forbidden in {f.Forbidden}\n");
        }
        var review = ToReview(r).ToList();
        if (review.Count > 0)
        {
            sb.Append(Invariant, $"\nEntries to review (of {review.Count}):\n");
            foreach (var e in review.Take(top)) sb.Append("- ").Append(AfterEntryLine(e)).Append('\n');
        }
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        if (workbookPath is not null)
            sb.Append(Invariant, $"The review workbook ({r.Findings.Count(ReviewWorkbook.ToReview)} findings; a person fills in the MQM category and severity in Excel, then summarise_review scores it): {workbookPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole after check as Markdown: every entry, the findings to review, the mixed entries, readiness.</summary>
    public static string Markdown(AfterCheckResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Document check: {Path.GetFileName(r.Document)}\n\n");
        AfterHeading(sb, r, markdown: true);
        Outcomes(sb, r, "  \n");
        sb.Append('\n');

        var project = r.Project is not null;
        if (project)
        {
            sb.Append("## Files\n\n| File | Segments | Untranslated | With a term | Used | Inflected | Admitted | Not used | Forbidden |\n|---|---|---|---|---|---|---|---|---|\n");
            foreach (var f in r.Files)
                sb.Append(Invariant, $"| {Cell(f.File)} | {f.Segments} | {f.Untranslated} | {f.WithTerms} | {f.Used} | {f.Inflected} | {f.Admitted} | {f.NotUsed} | {f.Forbidden} |\n");
            sb.Append('\n');
        }

        sb.Append("## Entries used\n\n");
        if (r.Entries.Count == 0) sb.Append("None of the termbase's source terms is in the translated segments.\n\n");
        else
        {
            sb.Append("| Entry | Source terms | Preferred target | Segments | Used | Inflected | Admitted | Not used | Forbidden | Rendered by |\n");
            sb.Append("|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var e in r.Entries)
            {
                var terms = Cell(string.Join("; ", e.SourceTerms));
                if (e.Unchecked is not null)
                    sb.Append(Invariant, $"| {e.Entry} | {terms} | ({Cell(e.Unchecked)}) | {e.Segments} | | | | | | |\n");
                else
                    sb.Append(Invariant, $"| {e.Entry} | {terms} | {Cell(string.Join("; ", e.Preferred))} | {e.Segments} | {e.Used} | {e.Inflected} | {e.Admitted} | {e.NotUsed} | {e.ForbiddenSegments} | {Cell(Renderings(e))} |\n");
            }
            sb.Append('\n');
        }

        sb.Append("## Findings to review\n\n");
        var findings = r.Findings.Where(ReviewWorkbook.ToReview).ToList();
        if (findings.Count == 0) sb.Append("None: every entry found was translated by a preferred term, with no forbidden term.\n\n");
        else
        {
            sb.Append(project ? "| File " : "").Append("| Segment | Entry | Outcome | Expected | Found | Forbidden | Source | Target |\n")
                .Append(project ? "|---" : "").Append("|---|---|---|---|---|---|---|---|\n");
            foreach (var f in findings)
                sb.Append(project ? $"| {Cell(f.File)} " : "").Append(Invariant, $"| {Cell(f.Location)} | {f.Entry} | {OutcomeText(f.Outcome)} | {Cell(string.Join("; ", f.Expected))} | {Cell(f.Found ?? "")} | {Cell(string.Join("; ", f.Forbidden))} | {Cell(f.Source)} | {Cell(f.Target)} |\n");
            sb.Append('\n');
        }

        var mixed = r.Entries.Where(e => e.Mixed).ToList();
        if (mixed.Count > 0)
        {
            sb.Append("## Mixed entries\n\n").Append(MixedNote).Append("  ").Append(IndexNote).Append("\n\n");
            sb.Append("| Entry | Source terms | Segments | Rendered by | Index |\n|---|---|---|---|---|\n");
            foreach (var e in mixed)
                sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.SourceTerms))} | {e.Segments} | {Cell(Renderings(e.Consistency!))} | {e.Consistency!.Index:0.00} |\n");
            sb.Append('\n');
        }

        if (r.Readiness is { } ready)
        {
            sb.Append("## Readiness of the entries used\n\n");
            if (ready.Findings.Count == 0) sb.Append("No findings.\n");
            foreach (var f in ready.Findings) sb.Append("- ").Append(Cell(Describe(f))).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private const string MixedNote = "None found can be a pronoun or a term left out on purpose, so a mixed entry is something to look at, not an error.";

    private const string IndexNote = "The index is the sum of the renderings' squared shares: 1 when every segment has the same rendering, lower the more evenly they are split.  None found counts as one rendering, whatever the wording, so the index can be too high.";

    private static void AfterHeading(StringBuilder sb, AfterCheckResult r, bool markdown = false)
    {
        var end = markdown ? "  \n" : "\n";
        sb.Append(Invariant, $"Mode: after translation{end}");
        sb.Append(Invariant, $"Document: {r.Document}{end}");
        ProjectLines(sb, r.Project, end);
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}{end}");
        sb.Append(Invariant, $"Target language: {r.TargetLanguage}{end}");
        if (r.Regions is not null) sb.Append(r.Regions).Append(end);
        WordFormLines(sb, r.FormWarnings, end);
        sb.Append(Invariant, $"Segments read: {r.SegmentsRead}; translated: {r.Translated}; untranslated (left out): {r.Untranslated}.{end}");
        sb.Append(Invariant, $"Translated segments with at least one termbase term: {r.SegmentsWithTerms} ({r.Coverage * 100:0.0}%).{end}");
    }

    private static void Outcomes(StringBuilder sb, AfterCheckResult r, string end)
    {
        var cannotCheck = r.Entries.Count(e => e.Unchecked is not null);
        sb.Append(Invariant, $"Entries used: {r.Entries.Count} of {r.EntriesInTermbase}; can't be checked (no preferred {r.TargetLanguage} term): {cannotCheck}.{end}");
        sb.Append(Invariant, $"Entries in segments: used {r.Count(TermOutcome.Used)}, inflected {r.Count(TermOutcome.Inflected)}, admitted {r.Count(TermOutcome.Admitted)}, not used {r.Count(TermOutcome.NotUsed)}.{end}");
        sb.Append(Invariant, $"Segments with a forbidden term: {r.Findings.Where(f => f.Forbidden.Count > 0).Select(f => f.Location).Distinct().Count()}.{end}");
        var repeated = r.Entries.Select(e => e.Consistency).OfType<EntryConsistency>().Where(c => c.Repeated).ToList();
        sb.Append(Invariant, $"Entries in two or more translated segments: {repeated.Count}; consistent (one preferred or admitted term throughout) {repeated.Count(c => c.Consistent)}, mixed (two or more, or one in some segments and none in others) {repeated.Count(c => c.Mixed)}, none in any segment {repeated.Count(c => c.Never)}.{end}");
        if (r.Readiness is { } ready) sb.Append(Invariant, $"Readiness findings for the entries used: {ready.Findings.Count}.{end}");
    }

    /// <summary>Entries with something to review, the most first: not used, admitted, forbidden, mixed.</summary>
    private static IEnumerable<AfterEntry> ToReview(AfterCheckResult r) => r.Entries
        .Where(e => e.Unchecked is null && (e.NotUsed + e.Admitted + e.ForbiddenSegments > 0 || e.Mixed))
        .OrderByDescending(e => e.NotUsed + e.Admitted + e.ForbiddenSegments).ThenByDescending(e => e.Segments).ThenBy(e => e.Entry);

    private static string AfterEntryLine(AfterEntry e)
    {
        var parts = new List<string>();
        if (e.NotUsed > 0) parts.Add($"not used {e.NotUsed}");
        if (e.Admitted > 0) parts.Add($"admitted {e.Admitted}");
        if (e.ForbiddenSegments > 0) parts.Add($"forbidden in {e.ForbiddenSegments}");
        if (e.Mixed) parts.Add($"mixed: {Renderings(e.Consistency!)}");
        return $"entry {e.Entry}, {e.Segments} segment{(e.Segments == 1 ? "" : "s")}: {string.Join("; ", e.SourceTerms)} → {string.Join("; ", e.Preferred)}: {string.Join(", ", parts)}";
    }

    private static string Renderings(AfterEntry e) => string.Join(", ", e.Renderings.Select(x => $"{x.Term} ({x.Segments})"));

    /// <summary>Every rendering with its segments, the forbidden ones marked, and the segments where no term was found.</summary>
    private static string Renderings(EntryConsistency c) => string.Join(", ", c.Renderings.Select(x =>
        $"{(x.Term is null ? "none found" : x.Approved ? x.Term : $"forbidden: {x.Term}")} ({x.Segments})"));

    private static string OutcomeText(TermOutcome o) => o switch
    {
        TermOutcome.Used => "used",
        TermOutcome.Inflected => "inflected",
        TermOutcome.Admitted => "admitted",
        _ => "not used",
    };

    private const string NoSourceNote = "Without the source, terms the translation should have used and didn't can't be counted.";

    /// <inheritdoc cref="Write(DocumentCheckResult, string?, DateTime?)"/>
    public static string Write(TargetOnlyResult r, string? folder = null, DateTime? now = null) => Save(r.Document, Markdown(r), folder, now);

    /// <summary>The target-only check's headline figures, and the entries with a forbidden term or more than one term.</summary>
    public static string Summary(TargetOnlyResult r, string? reportPath, int top = 15)
    {
        var sb = new StringBuilder();
        TargetHeading(sb, r, "\n");
        if (r.Project is not null && r.Files is { } files)
        {
            sb.Append("\nFiles:\n");
            foreach (var f in files)
                sb.Append(Invariant, $"- {f.File}: {Segments(f.Segments)} ({f.Untranslated} without a translation), {f.WithTerms} with a term; preferred {f.Preferred}, admitted {f.Admitted}, forbidden {f.Forbidden} (in {Segments(f.ForbiddenSegments)})\n");
        }
        var review = r.Entries.Where(e => e.ForbiddenSegments > 0 || e.Inconsistent)
            .OrderByDescending(e => e.ForbiddenSegments).ThenByDescending(e => e.Segments).ThenBy(e => e.Entry).ToList();
        if (review.Count > 0)
        {
            sb.Append(Invariant, $"\nEntries to review (of {review.Count}):\n");
            foreach (var e in review.Take(top))
                sb.Append(Invariant, $"- entry {e.Entry}, {e.Segments} segment{(e.Segments == 1 ? "" : "s")}: {string.Join("; ", e.Terms.Select(TargetTermText))}\n");
        }
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole target-only check as Markdown: every entry, the forbidden terms found, the inconsistent entries, readiness.</summary>
    public static string Markdown(TargetOnlyResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Document check: {Path.GetFileName(r.Document)}\n\n");
        TargetHeading(sb, r, "  \n");
        sb.Append('\n');

        var project = r.Project is not null && r.Files is not null;
        if (project)
        {
            sb.Append("## Files\n\n| File | Segments | Without a translation | With a term | Preferred | Admitted | Forbidden | Segments with a forbidden term |\n|---|---|---|---|---|---|---|---|\n");
            foreach (var f in r.Files!)
                sb.Append(Invariant, $"| {Cell(f.File)} | {f.Segments} | {f.Untranslated} | {f.WithTerms} | {f.Preferred} | {f.Admitted} | {f.Forbidden} | {f.ForbiddenSegments} |\n");
            sb.Append('\n');
        }

        sb.Append("## Entries used\n\n");
        if (r.Entries.Count == 0) sb.Append(Invariant, $"None of the termbase's {r.Language} terms is in the document.\n\n");
        else
        {
            sb.Append("| Entry | Segments | Terms found |\n|---|---|---|\n");
            foreach (var e in r.Entries)
                sb.Append(Invariant, $"| {e.Entry} | {e.Segments} | {Cell(string.Join("; ", e.Terms.Select(TargetTermText)))} |\n");
            sb.Append('\n');
        }

        sb.Append("## Forbidden terms found\n\n");
        if (r.Forbidden.Count == 0) sb.Append("None.\n\n");
        else
        {
            sb.Append(project ? "| File " : "").Append("| Segment | Entry | Term | Text |\n").Append(project ? "|---" : "").Append("|---|---|---|---|\n");
            foreach (var f in r.Forbidden)
                sb.Append(project ? $"| {Cell(f.File)} " : "").Append(Invariant, $"| {Cell(f.Location)} | {f.Entry} | {Cell(f.Term)} | {Cell(f.Text)} |\n");
            sb.Append('\n');
        }

        var inconsistent = r.Entries.Where(e => e.Inconsistent).ToList();
        if (inconsistent.Count > 0)
        {
            sb.Append("## Inconsistent entries\n\n");
            foreach (var e in inconsistent) sb.Append(Invariant, $"- Entry {e.Entry}: {Cell(string.Join("; ", e.Terms.Select(TargetTermText)))}.\n");
            sb.Append('\n');
        }

        if (r.Readiness is { } ready)
        {
            sb.Append("## Readiness of the entries used\n\n");
            if (ready.Findings.Count == 0) sb.Append("No findings.\n");
            foreach (var f in ready.Findings) sb.Append("- ").Append(Cell(Describe(f))).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static void TargetHeading(StringBuilder sb, TargetOnlyResult r, string end)
    {
        sb.Append(Invariant, $"Mode: target only (the translation without its source){end}");
        sb.Append(Invariant, $"Document: {r.Document}{end}");
        ProjectLines(sb, r.Project, end);
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Language: {r.Language}{end}");
        if (r.Regions is not null) sb.Append(r.Regions).Append(end);
        WordFormLines(sb, r.FormWarnings, end);
        var left = r.Untranslated > 0 ? $"; without a translation (left out): {r.Untranslated}" : "";
        sb.Append(Invariant, $"Segments read: {r.SegmentsRead}{left}; with at least one termbase term: {r.SegmentsWithTerms} ({r.Coverage * 100:0.0}%).{end}");
        sb.Append(Invariant, $"Entries used: {r.Entries.Count} of {r.EntriesInTermbase}.{end}");
        sb.Append(Invariant, $"Terms found, in segments: preferred {r.Count(TermStatus.Preferred)}, admitted {r.Count(TermStatus.Admitted)}, forbidden {r.Count(TermStatus.Forbidden)}.{end}");
        sb.Append(Invariant, $"Segments with a forbidden term: {r.Forbidden.Select(f => f.Location).Distinct().Count()}.{end}");
        sb.Append(Invariant, $"Inconsistent entries (found with more than one of their terms): {r.Entries.Count(e => e.Inconsistent)}.{end}");
        if (r.Readiness is { } ready) sb.Append(Invariant, $"Readiness findings for the entries used: {ready.Findings.Count}.{end}");
        sb.Append(NoSourceNote).Append(end);
    }

    private static string TargetTermText(TargetTermHit t)
    {
        var name = string.Join(" / ", t.Spellings);
        var status = t.Status.ToString().ToLowerInvariant();
        return t.Inflected == 0 ? $"{name} ({status}, {t.Exact})" : $"{name} ({status}, {t.Exact} as it is, {t.Inflected} inflected)";
    }

    private const string CloserNote = "Closer to the termbase and the terminology effect are counted from the term statuses (preferred, admitted, none, forbidden), not a judgement of the translation.";

    /// <summary>Saves a comparison's Markdown report, named compare_ and the first file's name and the time; returns its path.</summary>
    public static string Write(CompareResult r, string? folder = null, DateTime? now = null) =>
        Save("compare_" + Path.GetFileName(r.First), Markdown(r), folder, now);

    /// <summary>The comparison's effect and totals side by side, the entries that differ most and the mixed entries.</summary>
    public static string Summary(CompareResult r, string? reportPath, int top = 15, string? workbookPath = null)
    {
        var sb = new StringBuilder();
        CompareHeading(sb, r, "\n");
        var effect = r.Effect;
        sb.Append(Invariant, $"\n{EffectHeading(r, effect)}:\n");
        foreach (var (name, x, y) in EffectRows(effect)) sb.Append(Invariant, $"- {name}: {Rate(x)} / {Rate(y)} ({Change(x, y)})\n");
        sb.Append(Invariant, $"- {EffectPairs(effect)}\n");
        sb.Append(Invariant, $"- {EffectGained(r, effect)}\n");
        sb.Append(Invariant, $"- {EffectEntries(effect)}\n");
        ByEntrySummary(sb, r.ByEntry());
        AddedSummary(sb, r);
        ReferenceSummary(sb, r.Beside(), r.FirstLabel, r.SecondLabel);
        var (a, b, mixed) = (r.FirstTotals, r.SecondTotals, r.Mixed());
        sb.Append(Invariant, $"\nTotals over the paired segments ({r.FirstLabel} / {r.SecondLabel}):\n");
        foreach (var (name, x, y) in TotalRows(a, b, mixed)) sb.Append(Invariant, $"- {name}: {x} / {y}\n");
        var differing = r.Entries.Where(e => e.Differing > 0).ToList();
        if (differing.Count > 0)
        {
            sb.Append(Invariant, $"\nEntries that differ (of {differing.Count}):\n");
            foreach (var e in differing.Take(top))
                sb.Append(Invariant, $"- entry {e.Entry}: {string.Join("; ", e.SourceTerms)} → {string.Join("; ", e.Preferred)}: {e.Differing} of {e.Segments} segment{(e.Segments == 1 ? "" : "s")} differ; closer: {r.FirstLabel} {e.FirstCloser}, {r.SecondLabel} {e.SecondCloser}\n");
        }
        if (mixed.Count > 0)
        {
            var terms = r.Entries.ToDictionary(e => e.Entry, e => e.SourceTerms);
            sb.Append(Invariant, $"\nMixed entries (of {mixed.Count}):\n");
            foreach (var (x, y) in mixed.Take(top))
                sb.Append(Invariant, $"- entry {x.Entry}, {x.Segments} segments: {string.Join("; ", terms[x.Entry])}: {r.FirstLabel} {Renderings(x)}; {r.SecondLabel} {Renderings(y)}\n");
            sb.Append(MixedNote).Append('\n');
        }
        sb.Append('\n').Append(CloserNote).Append('\n');
        if (workbookPath is not null)
        {
            var segments = CompareWorkbook.ToReview(r).Count;
            sb.Append(Invariant, $"\nThe blind review workbook ({segments} segment{(segments == 1 ? "" : "s")} translated in both, each version called A or B at random; a person sets the MQM category and severity of every error in Excel, without opening this report, which names the translations; then summarise_review unblinds and scores it): {workbookPath}\n");
        }
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole comparison as Markdown: totals, every entry, the mixed entries, the differing segments, the unpaired segments, readiness.</summary>
    public static string Markdown(CompareResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Translation comparison: {Cell(r.FirstLabel)} and {Cell(r.SecondLabel)}\n\n");
        CompareHeading(sb, r, "  \n");
        sb.Append('\n').Append(CloserNote).Append("\n\n");

        var effect = r.Effect;
        sb.Append("## Terminology effect\n\n").Append(EffectHeading(r, effect)).Append(".\n\n");
        sb.Append(Invariant, $"| | {Cell(r.FirstLabel)} | {Cell(r.SecondLabel)} | Change |\n|---|---|---|---|\n");
        foreach (var (name, x, y) in EffectRows(effect)) sb.Append(Invariant, $"| {name} | {Rate(x)} | {Rate(y)} | {Change(x, y)} |\n");
        sb.Append('\n').Append(EffectPairs(effect)).Append("\n\n").Append(EffectGained(r, effect)).Append("\n\n").Append(EffectEntries(effect)).Append("\n\n");
        ByEntryMarkdown(sb, r.ByEntry(), "###");
        AddedMarkdown(sb, r);
        ReferenceMarkdown(sb, r.Beside(), r.FirstLabel, r.SecondLabel);

        var (a, b, mixed) = (r.FirstTotals, r.SecondTotals, r.Mixed());
        sb.Append("## Totals over the paired segments\n\n");
        sb.Append(Invariant, $"| | {Cell(r.FirstLabel)} | {Cell(r.SecondLabel)} |\n|---|---|---|\n");
        foreach (var (name, x, y) in TotalRows(a, b, mixed)) sb.Append(Invariant, $"| {name} | {x} | {y} |\n");
        sb.Append('\n');

        sb.Append("## Entries\n\n");
        if (r.Entries.Count == 0) sb.Append("None of the termbase's source terms is in the paired segments.\n\n");
        else
        {
            sb.Append(Invariant, $"| Entry | Source terms | Preferred target | Segments | {Cell(r.FirstLabel)} | {Cell(r.SecondLabel)} | Differ | Closer: {Cell(r.FirstLabel)} | Closer: {Cell(r.SecondLabel)} |\n");
            sb.Append("|---|---|---|---|---|---|---|---|---|\n");
            foreach (var e in r.Entries)
                sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.SourceTerms))} | {Cell(string.Join("; ", e.Preferred))} | {e.Segments} | {Counts(e.First)} | {Counts(e.Second)} | {e.Differing} | {e.FirstCloser} | {e.SecondCloser} |\n");
            sb.Append('\n');
        }

        if (mixed.Count > 0)
        {
            var terms = r.Entries.ToDictionary(e => e.Entry, e => e.SourceTerms);
            static string Index(EntryConsistency c) => c.Mixed ? c.Index.ToString("0.00", Invariant) : "";
            sb.Append("## Mixed entries\n\n").Append(MixedNote).Append("  ").Append(IndexNote).Append("\n\n");
            sb.Append(Invariant, $"| Entry | Source terms | Segments | {Cell(r.FirstLabel)} | Index | {Cell(r.SecondLabel)} | Index |\n|---|---|---|---|---|---|---|\n");
            foreach (var (x, y) in mixed)
                sb.Append(Invariant, $"| {x.Entry} | {Cell(string.Join("; ", terms[x.Entry]))} | {x.Segments} | {Cell(Renderings(x))} | {Index(x)} | {Cell(Renderings(y))} | {Index(y)} |\n");
            sb.Append('\n');
        }

        sb.Append("## Segments that differ\n\n");
        var differing = r.Findings.Where(f => f.Differs).ToList();
        if (differing.Count == 0) sb.Append("None.\n\n");
        else
        {
            sb.Append(Invariant, $"| Segment | Entry | {Cell(r.FirstLabel)} | {Cell(r.SecondLabel)} | Closer | Source | {Cell(r.FirstLabel)} target | {Cell(r.SecondLabel)} target |\n");
            sb.Append("|---|---|---|---|---|---|---|---|\n");
            foreach (var f in differing)
            {
                var segment = f.FirstLocation == f.SecondLocation ? f.FirstLocation : $"{f.FirstLocation} / {f.SecondLocation}";
                sb.Append(Invariant, $"| {Cell(segment)} | {f.Entry} | {Cell(SideText(f.First))} | {Cell(SideText(f.Second))} | {Cell(f.Closer == 1 ? r.FirstLabel : r.SecondLabel)} | {Cell(f.Source)} | {Cell(f.First.Target ?? "")} | {Cell(f.Second.Target ?? "")} |\n");
            }
            sb.Append('\n');
        }

        if (r.OnlyInFirst.Count + r.OnlyInSecond.Count > 0)
        {
            sb.Append("## Segments without a partner (not compared)\n\n");
            if (r.OnlyInFirst.Count > 0) sb.Append(Invariant, $"- Only in {Cell(r.FirstLabel)}: {Cell(string.Join(", ", r.OnlyInFirst))}\n");
            if (r.OnlyInSecond.Count > 0) sb.Append(Invariant, $"- Only in {Cell(r.SecondLabel)}: {Cell(string.Join(", ", r.OnlyInSecond))}\n");
            sb.Append('\n');
        }

        if (r.Unchecked.Count > 0)
        {
            sb.Append("## Entries that can't be checked\n\n");
            foreach (var e in r.Unchecked) sb.Append(Invariant, $"- Entry {e.Entry} ({Cell(string.Join("; ", e.SourceTerms))}): {Cell(e.Unchecked ?? "")}.\n");
            sb.Append('\n');
        }

        if (r.Readiness is { } ready)
        {
            sb.Append("## Readiness of the entries used\n\n");
            if (ready.Findings.Count == 0) sb.Append("No findings.\n");
            foreach (var f in ready.Findings) sb.Append("- ").Append(Cell(Describe(f))).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static void CompareHeading(StringBuilder sb, CompareResult r, string end)
    {
        sb.Append(Invariant, $"Comparison of two translations against the termbase{end}");
        sb.Append(Invariant, $"First: {r.FirstLabel} ({r.First}){end}");
        sb.Append(Invariant, $"Second: {r.SecondLabel} ({r.Second}){end}");
        if (r.Reference is { } reference) sb.Append(Invariant, $"Reference: {reference.Path}{end}");
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
        WordFormLines(sb, r.FormWarnings, end);
        sb.Append(Invariant, $"Segments paired by source text: {r.Paired}; only in {r.FirstLabel}: {r.OnlyInFirst.Count}; only in {r.SecondLabel}: {r.OnlyInSecond.Count}.{end}");
        var differing = r.Findings.Count(f => f.Differs);
        sb.Append(Invariant, $"Segment and entry pairs: {r.Findings.Count}; differing: {differing} (closer to the termbase: {r.FirstLabel} {r.Findings.Count(f => f.Closer == 1)}, {r.SecondLabel} {r.Findings.Count(f => f.Closer == 2)}).{end}");
        if (r.Unchecked.Count > 0) sb.Append(Invariant, $"Entries that can't be checked (no preferred target term): {r.Unchecked.Count}.{end}");
    }

    /// <summary>What the effect figures compare and over which pairs.</summary>
    private static string EffectHeading(CompareResult r, TermEffect e) => string.Create(Invariant,
        $"Terminology effect, {r.SecondLabel} against {r.FirstLabel} ({r.FirstLabel} / {r.SecondLabel}), over the {e.Compared} segment and entry pair{(e.Compared == 1 ? "" : "s")} translated on both sides; left out as untranslated: {r.FirstLabel} {e.UntranslatedFirst}, {r.SecondLabel} {e.UntranslatedSecond}");

    private static IEnumerable<(string, double?, double?)> EffectRows(TermEffect e) =>
        SideRates.All.Select(s => (s.Name, s.Rate(e.First), s.Rate(e.Second)));

    private const string ConsistentNote = "Consistent entries have the same one preferred or admitted term in every segment; mixed entries have two or more, or one in some segments and none in others.";

    /// <summary>Which entries the consistent and mixed shares are of, and what the two are.</summary>
    private static string EffectEntries(TermEffect e) => string.Create(Invariant,
        $"Consistent and mixed entries are shares of the {e.Repeated} {(e.Repeated == 1 ? "entry" : "entries")} in two or more of those segments.  {ConsistentNote}");

    private const string ByEntryNote = "The test decides, and the interval shows the size: when few entries changed, the interval can leave out 0 although the test shows nothing.  A segment can hold several entries, so the entries aren't fully separate from each other either.";

    /// <summary>The change by entry in sentences: the entries, the change with its interval and test, and what the test shows.  <paramref name="term"/> is the kind of term whose share it is of.</summary>
    internal static IEnumerable<string> EntryLines(EntryEffect e, string term = "preferred")
    {
        yield return string.Create(Invariant, $"Entries: {e.Entries.Count}; with a change in their share: {e.Changed.Count} (higher {e.Changed.Count(c => c.Net > 0)}, lower {e.Changed.Count(c => c.Net < 0)}).");
        if (e.P is not { } p)
        {
            yield return $"No entry's share of the {term} term changed, so there is nothing to test.";
            yield break;
        }
        var interval = e.Interval is { } i ? string.Create(Invariant, $"95% interval {i.Low:+0.0;-0.0;0.0} to {i.High:+0.0;-0.0;0.0} points") : "no interval, as there is only one entry";
        yield return string.Create(Invariant, $"Change: {e.Change:+0.0;-0.0;0.0} points; {interval}; exact sign-flip test p {(p < 0.0001 ? "" : "= ")}{PValue(p)}{CorrectedText(e.Comparisons, e.CorrectedP)}.");
        var which = e.Comparisons > 1 ? "the corrected p" : "p";
        yield return e.TooFew ? string.Create(Invariant, $"Too few entries to tell: {e.Changed.Count} changed, and with fewer than {EntryEffect.FewestToTell} the test can't reach p = 0.05.")
            : e.Shown ? $"The change is shown by entry: {which} is below 0.05."
            : e.P < 0.05 ? string.Create(Invariant, $"The change isn't shown by entry: p is below 0.05 by itself, but not once corrected for the {e.Comparisons} comparisons.")
            : $"The change isn't shown by entry: {which} isn't below 0.05.  That doesn't show that there is none.";
    }

    /// <summary>The corrected p, to follow the test's own, where there are several comparisons.</summary>
    private static string CorrectedText(int comparisons, double? p) => comparisons > 1 && p is { } x
        ? string.Create(Invariant, $", corrected for the {comparisons} comparisons {(x < 0.0001 ? "" : "= ")}{PValue(x)}") : "";

    /// <summary>What the figures by entry are of, for one comparison or for several runs.</summary>
    private static string ByEntryHeading(EntryEffect e) => "The change in the preferred term's share by entry, each entry one piece of evidence however many segments it is in"
        + (e.Runs > 1 ? string.Create(Invariant, $", the {e.Runs} runs added together") : "");

    private static void ByEntrySummary(StringBuilder sb, EntryEffect e, int top = 3)
    {
        if (e.Entries.Count == 0) return;
        sb.Append(Invariant, $"\n{ByEntryHeading(e)}:\n");
        foreach (var line in EntryLines(e)) sb.Append("- ").Append(line).Append('\n');
        if (e.Changed.Count == 0) return;
        sb.Append("- Largest parts of the change: ").AppendJoin("; ", e.Changed.Take(top).Select(c => string.Create(Invariant,
            $"entry {c.Entry} ({string.Join("; ", c.SourceTerms)}) {e.Part(c):+0.0;-0.0;0.0} points, net {c.Net:+0;-0} of {c.Pairs} pair{(c.Pairs == 1 ? "" : "s")}"))).Append(".\n");
        sb.Append("- ").Append(ByEntryNote).Append('\n');
    }

    private static void ByEntryMarkdown(StringBuilder sb, EntryEffect e, string level, string? note = null)
    {
        if (e.Entries.Count == 0) return;
        sb.Append(Invariant, $"{level} By entry\n\n{ByEntryHeading(e)}.\n\n");
        foreach (var line in EntryLines(e)) sb.Append("- ").Append(line).Append('\n');
        sb.Append('\n');
        if (e.Changed.Count == 0) return;
        sb.Append(ByEntryNote);
        if (note is not null) sb.Append("  ").Append(note);
        sb.Append(Invariant, $"\n\n| Entry | Source terms | Pairs{(e.Runs > 1 ? ", all runs" : "")} | Net change in pairs | Part of the change |\n|---|---|---|---|---|\n");
        foreach (var c in e.Changed)
            sb.Append(Invariant, $"| {c.Entry} | {Cell(string.Join("; ", c.SourceTerms))} | {c.Pairs} | {c.Net:+0;-0} | {e.Part(c):+0.0;-0.0;0.0} points |\n");
        sb.Append('\n');
    }

    private static string EffectPairs(TermEffect e) => string.Create(Invariant,
        $"Pairs improved: {e.Improved}; worse: {e.Worse}; the same: {e.Same}; net {e.Net:+0;-0;0}.");

    private static string EffectGained(CompareResult r, TermEffect e) => string.Create(Invariant,
        $"Pairs with the preferred term only in {r.SecondLabel} (gained): {e.Gained}; only in {r.FirstLabel} (lost): {e.Lost}.");

    private static string Rate(double? rate) => rate is { } x ? string.Create(Invariant, $"{x * 100:0.0}%") : "n/a";

    private static string Change(double? first, double? second) =>
        TermEffect.Points(first, second) is { } p ? string.Create(Invariant, $"{p:+0.0;-0.0;0.0} points") : "n/a";

    private static IEnumerable<(string, int, int)> TotalRows(SideCounts a, SideCounts b, IReadOnlyList<(EntryConsistency First, EntryConsistency Second)> mixed) =>
    [
        ("Used", a.Used, b.Used),
        ("Inflected", a.Inflected, b.Inflected),
        ("Admitted", a.Admitted, b.Admitted),
        ("Not used", a.NotUsed, b.NotUsed),
        ("Untranslated", a.Untranslated, b.Untranslated),
        ("With a forbidden term", a.Forbidden, b.Forbidden),
        ("Mixed entries (segments translated on both sides)", mixed.Count(e => e.First.Mixed), mixed.Count(e => e.Second.Mixed)),
    ];

    private static string Counts(SideCounts c)
    {
        var parts = new List<string>();
        if (c.Used > 0) parts.Add($"used {c.Used}");
        if (c.Inflected > 0) parts.Add($"inflected {c.Inflected}");
        if (c.Admitted > 0) parts.Add($"admitted {c.Admitted}");
        if (c.NotUsed > 0) parts.Add($"not used {c.NotUsed}");
        if (c.Untranslated > 0) parts.Add($"untranslated {c.Untranslated}");
        if (c.Forbidden > 0) parts.Add($"forbidden {c.Forbidden}");
        return string.Join(", ", parts);
    }

    internal static string SideText(CompareSide s)
    {
        var text = s.Outcome is not { } o ? "untranslated" : s.Found is null ? OutcomeText(o) : $"{OutcomeText(o)}: {s.Found}";
        return s.Forbidden.Count == 0 ? text : $"{text}; forbidden: {string.Join(", ", s.Forbidden)}";
    }

    private const string ScoreNote = "The score covers the terminology findings the after check listed for review, classified by a person; it isn't a score of the whole translation.";

    /// <summary>Saves a review summary's Markdown report, named review_ and the workbook's name and the time; returns its path.</summary>
    public static string Write(ReviewResult r, string? folder = null, DateTime? now = null) =>
        Save("review_" + Path.GetFileName(r.Workbook), Markdown(r), folder, now);

    /// <summary>The review's score, counts by severity and the rows still to classify.</summary>
    public static string Summary(ReviewResult r, string? reportPath, int top = 15)
    {
        var sb = new StringBuilder();
        ReviewHeading(sb, r, "\n");
        if (r.Counts.Count > 0)
        {
            sb.Append("\nBy category and severity:\n");
            foreach (var c in r.Counts) sb.Append("- ").Append(CountLine(c)).Append('\n');
        }
        if (r.Unclassified.Count > 0)
        {
            sb.Append(Invariant, $"\nStill to classify (of {r.Unclassified.Count}): {string.Join(", ", r.Unclassified.Take(top))}{(r.Unclassified.Count > top ? ", ..." : "")}\n");
        }
        sb.Append('\n').Append(ScoreNote).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole review as Markdown: the score, the counts, the weights and the rows still to classify.</summary>
    public static string Markdown(ReviewResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Terminology review: {Cell(Path.GetFileName(r.Workbook))}\n\n");
        ReviewHeading(sb, r, "  \n");
        sb.Append('\n').Append(ScoreNote).Append("\n\n");

        sb.Append("## By category and severity\n\n");
        if (r.Counts.Count == 0) sb.Append("No finding is classified yet.\n\n");
        else
        {
            sb.Append("| Category | Severity | Findings | Penalty |\n|---|---|---|---|\n");
            foreach (var c in r.Counts) sb.Append(Invariant, $"| {Cell(c.Category)} | {Cell(c.Severity)} | {c.Findings} | {c.Penalty:0.##} |\n");
            sb.Append('\n');
        }

        sb.Append("## Severity weights\n\n| Severity | Weight |\n|---|---|\n");
        foreach (var (name, weight) in r.Severities) sb.Append(Invariant, $"| {Cell(name)} | {weight:0.##} |\n");
        sb.Append('\n');

        if (r.Unclassified.Count > 0)
        {
            sb.Append("## Still to classify\n\n");
            foreach (var u in r.Unclassified) sb.Append("- ").Append(Cell(u)).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static void ReviewHeading(StringBuilder sb, ReviewResult r, string end)
    {
        sb.Append(Invariant, $"Review workbook: {r.Workbook}{end}");
        sb.Append(Invariant, $"Document: {r.Document}{end}");
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
        sb.Append(Invariant, $"Evaluation word count (source words of the translated segments): {r.Words}{end}");
        sb.Append(Invariant, $"Findings: {r.Findings}; classified: {r.Classified}; still to classify: {r.Unclassified.Count}.{end}");
        var severities = string.Join(", ", r.Severities.Where(s => s.Weight > 0).Select(s => $"{s.Name.ToLowerInvariant()} {r.Count(s.Name)}"));
        sb.Append(Invariant, $"Errors by severity: {severities}.{end}");
        sb.Append(Invariant, $"Penalty total: {r.Penalty:0.##}");
        if (r.PerThousand is { } per) sb.Append(Invariant, $"; per 1,000 words: {per:0.##}");
        sb.Append('.').Append(end);
        if (r.Score is { } score)
        {
            sb.Append(Invariant, $"Quality score (MQM raw, 100 × (1 − penalty / words)): {score:0.##}");
            if (r.PassThreshold is { } t) sb.Append(Invariant, $"; threshold {t:0.##}: {(r.Passed == true ? "pass" : "fail")}");
            sb.Append('.').Append(end);
        }
        else sb.Append("No quality score: the evaluation word count is 0.").Append(end);
        if (r.Unclassified.Count > 0) sb.Append("The score leaves out the findings still to classify.").Append(end);
    }

    private const string CompareScoreNote = "The scores are a person's review of whole segments, blind to which translation is which.  The difference is the second translation's penalty minus the first's per segment: below 0, the second has fewer or lighter errors.  When the confidence interval includes 0, the review doesn't show a difference.";

    /// <summary>Saves a comparison review's Markdown report, named review_ and the workbook's name and the time; returns its path.</summary>
    public static string Write(CompareReviewResult r, string? folder = null, DateTime? now = null) =>
        Save("review_" + Path.GetFileName(r.Workbook), Markdown(r), folder, now);

    /// <summary>The comparison review's figures for both translations, the difference, the dimensions and the rows still to classify.</summary>
    public static string Summary(CompareReviewResult r, string? reportPath, int top = 15)
    {
        var sb = new StringBuilder();
        CompareReviewHeading(sb, r, "\n");
        if (r.Dimensions.Count > 0)
        {
            sb.Append(Invariant, $"\nBy dimension ({r.First.Label} / {r.Second.Label}):\n");
            foreach (var d in r.Dimensions)
                sb.Append(Invariant, $"- {d.Dimension}: errors {d.FirstErrors} / {d.SecondErrors}, penalty {d.FirstPenalty:0.##} / {d.SecondPenalty:0.##}\n");
        }
        DependenceSummary(sb, DependenceOf(r), DependenceNotes(r));
        if (r.Unclassified.Count > 0)
            sb.Append(Invariant, $"\nStill to classify (of {r.Unclassified.Count}): {string.Join(", ", r.Unclassified.Take(top))}{(r.Unclassified.Count > top ? ", ..." : "")}\n");
        sb.Append('\n').Append(CompareScoreNote).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The comparison review as Markdown: the figures side by side, the dimensions, the counts, the weights and the rows still to classify.</summary>
    public static string Markdown(CompareReviewResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Blind comparison review: {Cell(r.First.Label)} and {Cell(r.Second.Label)}\n\n");
        CompareReviewHeading(sb, r, "  \n");
        sb.Append('\n').Append(CompareScoreNote).Append("\n\n");

        sb.Append("## By dimension\n\n");
        if (r.Dimensions.Count == 0) sb.Append("No errors in the scored segments.\n\n");
        else
        {
            sb.Append(Invariant, $"| Dimension | Errors: {Cell(r.First.Label)} | Errors: {Cell(r.Second.Label)} | Penalty: {Cell(r.First.Label)} | Penalty: {Cell(r.Second.Label)} |\n|---|---|---|---|---|\n");
            foreach (var d in r.Dimensions) sb.Append(Invariant, $"| {Cell(d.Dimension)} | {d.FirstErrors} | {d.SecondErrors} | {d.FirstPenalty:0.##} | {d.SecondPenalty:0.##} |\n");
            sb.Append('\n');
        }

        DependenceMarkdown(sb, DependenceOf(r), DependenceNotes(r));

        foreach (var side in new[] { r.First, r.Second })
        {
            sb.Append(Invariant, $"## {Cell(side.Label)}: by category and severity\n\n");
            if (side.Counts.Count == 0) sb.Append("No errors.\n\n");
            else
            {
                sb.Append("| Category | Severity | Errors | Penalty |\n|---|---|---|---|\n");
                foreach (var c in side.Counts) sb.Append(Invariant, $"| {Cell(c.Category)} | {Cell(c.Severity)} | {c.Findings} | {c.Penalty:0.##} |\n");
                sb.Append('\n');
            }
        }

        sb.Append("## Severity weights\n\n| Severity | Weight |\n|---|---|\n");
        foreach (var (name, weight) in r.Severities) sb.Append(Invariant, $"| {Cell(name)} | {weight:0.##} |\n");
        sb.Append('\n');

        if (r.Unclassified.Count > 0)
        {
            sb.Append("## Still to classify\n\n");
            foreach (var u in r.Unclassified) sb.Append("- ").Append(Cell(u)).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static void CompareReviewHeading(StringBuilder sb, CompareReviewResult r, string end)
    {
        string Score(ReviewSide s) => r.Score(s) is { } x ? x.ToString("0.##", Invariant) : "n/a";
        string PerThousand(ReviewSide s) => r.PerThousand(s) is { } x ? x.ToString("0.##", Invariant) : "n/a";
        sb.Append(Invariant, $"Review workbook: {r.Workbook}{end}");
        sb.Append(Invariant, $"First: {r.First.Label} ({r.First.File}){end}");
        sb.Append(Invariant, $"Second: {r.Second.Label} ({r.Second.File}){end}");
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
        sb.Append(Invariant, $"Segments: {r.Segments}; scored: {r.Scored}; still to classify: {r.Unclassified.Count}.{end}");
        sb.Append(Invariant, $"Evaluation word count (source words of the scored segments): {r.Words}{end}");
        sb.Append(Invariant, $"Figures below: {r.First.Label} / {r.Second.Label}.{end}");
        sb.Append(Invariant, $"Errors: {r.First.Errors} / {r.Second.Errors}");
        foreach (var (name, weight) in r.Severities.Where(s => s.Weight > 0))
            sb.Append(Invariant, $"; {name.ToLowerInvariant()} {r.First.Count(name)} / {r.Second.Count(name)}");
        sb.Append('.').Append(end);
        sb.Append(Invariant, $"Penalty total: {r.First.Penalty:0.##} / {r.Second.Penalty:0.##}; per 1,000 words: {PerThousand(r.First)} / {PerThousand(r.Second)}.{end}");
        sb.Append(Invariant, $"Quality score (MQM raw, 100 × (1 − penalty / words)): {Score(r.First)} / {Score(r.Second)}");
        if (r.Score(r.First) is { } a && r.Score(r.Second) is { } b) sb.Append(Invariant, $" ({b - a:+0.##;-0.##;0} points)");
        if (r.PassThreshold is { } t)
            sb.Append(Invariant, $"; threshold {t:0.##}: {(r.Passed(r.First) == true ? "pass" : "fail")} / {(r.Passed(r.Second) == true ? "pass" : "fail")}");
        sb.Append('.').Append(end);
        sb.Append(Invariant, $"Segments where {r.Second.Label} is better: {r.Better}; worse: {r.Worse}; the same: {r.Same}.{end}");
        if (r.MeanDifference is { } mean && r.Interval is { } ci)
            sb.Append(Invariant, $"Mean penalty difference per segment ({r.Second.Label} minus {r.First.Label}): {mean:+0.###;-0.###;0}; 95% confidence interval {ci.Low:+0.###;-0.###;0} to {ci.High:+0.###;-0.###;0} (bootstrap, {CompareReview.Resamples:N0} resamples).{end}");
        sb.Append(r.SignTest is { } p
            ? string.Create(Invariant, $"Sign test, better against worse: p = {p:0.####}.{end}")
            : $"Sign test: no segment differs.{end}");
        sb.Append(r.PreferredShare(true) is { } pa && r.PreferredShare(false) is { } pb
            ? string.Create(Invariant, $"Preferred term, from the term check over every compared segment: {pa * 100:0.0}% / {pb * 100:0.0}% ({r.TermPairs} segment and entry pairs).{end}")
            : $"Preferred term: no termbase terms in the compared segments.{end}");
        if (r.Unclassified.Count > 0) sb.Append("The scores leave out the segments still to classify.").Append(end);
    }

    private static readonly string DependenceNote = string.Create(Invariant, $"An entry stands out when fewer than 1 in 100 of {EntryDependence.Sets:N0} random sets of as many segments, from the same text, move the difference as far when they are left out: its segments differ from the others.  Up to 1 in 100 entries stand out by chance.  Leaving out an entry's segments also leaves out every other error in them, and entries that share segments can't be fully told apart.  Two entries together can carry a result when neither does alone.");

    private static IReadOnlyList<(string Name, EntryDependence Figure)> DependenceOf(CompareReviewResult r) => r.ByEntry() is { } e ? [("", e)] : [];

    private static IReadOnlyList<string> DependenceNotes(CompareReviewResult r) =>
        r.EntriesDiffer.Count > 0 ? ["No figures: " + CompareWorkbook.EntriesUnread(r.EntriesDiffer)]
        : r.EntriesFromTerms && r.Scored > 0 ? [$"The workbook is from an earlier version, so its entries are read from the {CompareWorkbook.TermsColumn} column, which a reviewer may have changed."]
        : [];

    /// <summary>The blind review's difference without each entry's segments: how many entries stand out, those to name, and the note.</summary>
    private static void DependenceSummary(StringBuilder sb, IReadOnlyList<(string Name, EntryDependence Figure)> figures, IReadOnlyList<string> notes)
    {
        if (figures.Count + notes.Count == 0) return;
        sb.Append("\nThe mean difference per segment without each termbase entry's segments in turn, to show whether one entry carries the result:\n");
        foreach (var (name, d) in figures)
        {
            sb.Append("- ").Append(DependenceHeading(name, d)).Append('\n');
            foreach (var e in d.Named())
                sb.Append(Invariant, $"  - {EntryName(d, e.Entry)}, {Segments(e.Segments)}: {Signed(e.Mean!.Value)} without {(e.Segments == 1 ? "it" : "them")}, 95% interval {RangeText(e.Interval)}, {Segments(e.Left)} left; {AsFar(e)} random sets move it as far.{Marks(d, e)}\n");
            if (NothingLeft(d) is { } none) sb.Append("  - ").Append(none).Append('\n');
        }
        foreach (var n in notes) sb.Append("- ").Append(n).Append('\n');
        if (figures.Any(f => f.Figure.Entries.Count > 0)) sb.Append("- ").Append(DependenceNote).Append('\n');
    }

    /// <summary>The same with every entry in a table.</summary>
    private static void DependenceMarkdown(StringBuilder sb, IReadOnlyList<(string Name, EntryDependence Figure)> figures, IReadOnlyList<string> notes)
    {
        if (figures.Count + notes.Count == 0) return;
        sb.Append("## By termbase entry\n\nThe mean difference per segment, over all errors, worked out again without each entry's segments in turn.\n\n");
        foreach (var n in notes) sb.Append(Cell(n)).Append("\n\n");
        if (figures.Any(f => f.Figure.Entries.Count > 0)) sb.Append(DependenceNote).Append("\n\n");
        foreach (var (name, d) in figures)
        {
            if (name.Length > 0) sb.Append(Invariant, $"### {name}\n\n");
            sb.Append(Cell(DependenceHeading("", d))).Append("\n\n");
            if (d.Entries.Count == 0) continue;
            sb.Append("| Entry | Segments | Segments left | Mean difference without them | 95% interval | Random sets that move it as far | |\n|---|---|---|---|---|---|---|\n");
            foreach (var e in d.Entries)
                sb.Append(Invariant, $"| {Cell(EntryName(d, e.Entry))} | {e.Segments} | {e.Left} | {(e.Mean is { } m ? Signed(m) : "n/a")} | {RangeText(e.Interval)} | {(e.AsFar is null ? "n/a" : AsFar(e))} | {(e.Left == 0 ? "Nothing is left without it." : Marks(d, e).Trim())} |\n");
            sb.Append('\n');
        }
    }

    private static string DependenceHeading(string name, EntryDependence d)
    {
        var lead = name.Length == 0 ? "" : $"{name}: ";
        if (d.Entries.Count == 0) return $"{lead}No termbase terms in the scored segments.";
        var (all, standOut) = (d.Entries.Count, d.Entries.Count(d.StandsOut));
        return string.Create(Invariant, $"{lead}{Signed(d.Mean)}, 95% interval {RangeText(d.Interval)}, with all {Segments(d.Segments)}.  {(standOut > 0 ? $"{standOut} of {all} entries {(standOut == 1 ? "stands" : "stand")} out" : all == 1 ? "The only entry doesn't stand out" : $"None of the {all} entries stands out")}.");
    }

    /// <summary>An entry's number and terms, with its termbase where there are several.</summary>
    private static string EntryName(EntryDependence d, ReviewedEntry e)
    {
        var number = e.Number is { } n ? string.Create(Invariant, $"entry {n} ({e.Terms})") : e.Terms;
        return d.SeveralTermbases ? $"{number} in {e.Termbase.Replace('\\', '/').Split('/')[^1]}" : number;
    }

    private static string AsFar(WithoutEntry e) => string.Create(Invariant, $"{e.AsFar:N0} of {EntryDependence.Sets:N0}");

    private static string Marks(EntryDependence d, WithoutEntry e) =>
        (d.StandsOut(e) ? $"  It stands out: the difference is {(Math.Abs(e.Mean!.Value) < Math.Abs(d.Mean) ? "smaller" : "larger")} without it." : "")
        + (!d.ChangesZero(e) ? "" : EntryDependence.IncludesZero(d.Interval) ? "  The interval no longer includes 0." : "  The interval then includes 0.");

    private static string? NothingLeft(EntryDependence d) => d.Entries.Where(e => e.Left == 0).Select(e => EntryName(d, e.Entry)).ToList() is { Count: > 0 } every
        ? $"In every scored segment, so nothing is left without it: {string.Join("; ", every)}." : null;

    private static string CountLine(ReviewCount c) =>
        $"{c.Category}{(c.Severity.Length > 0 ? $", {c.Severity.ToLowerInvariant()}" : "")}: {c.Findings} (penalty {c.Penalty.ToString("0.##", Invariant)})";

    private static void Heading(StringBuilder sb, DocumentCheckResult r, bool markdown = false)
    {
        var end = markdown ? "  \n" : "\n";
        sb.Append(Invariant, $"Mode: before translation{end}");
        sb.Append(Invariant, $"Document: {r.Document}{end}");
        ProjectLines(sb, r.Project, end);
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}{end}");
        if (r.TargetLanguage is not null) sb.Append(Invariant, $"Target language: {r.TargetLanguage}{end}");
        if (r.Regions is not null) sb.Append(r.Regions).Append(end);
        WordFormLines(sb, r.FormWarnings, end);
        sb.Append(Invariant, $"Segments read: {r.SegmentsRead}; with at least one termbase term: {r.SegmentsWithTerms} ({r.Coverage * 100:0.0}%).\n");
        if (markdown) sb.Append('\n');
    }

    /// <summary>The warnings for a language whose inflected terms can't be recognised, each on a line.</summary>
    private static void WordFormLines(StringBuilder sb, IReadOnlyList<string> warnings, string end)
    {
        foreach (var w in warnings) sb.Append("Warning: ").Append(w).Append(end);
    }

    private static string Segments(int n) => n == 1 ? "1 segment" : $"{n.ToString(Invariant)} segments";

    /// <summary>A Studio project's name, languages, the files read and those missing.</summary>
    private static void ProjectLines(StringBuilder sb, ProjectInput? p, string end)
    {
        if (p is null) return;
        sb.Append(Invariant, $"Studio project: {p.Name} ({p.Languages}); {p.Language} files read: {p.Files.Count}.{end}");
        if (p.Missing.Count > 0) sb.Append(Invariant, $"Files the project lists that aren't on this computer (left out): {string.Join(", ", p.Missing)}.{end}");
    }

    private static string EntryLine(EntryUse e)
    {
        var line = $"entry {e.Entry}, {e.Segments} segment{(e.Segments == 1 ? "" : "s")}: {string.Join("; ", e.Terms.Select(TermText))}";
        if (e.TargetNote is not null) return $"{line} ({e.TargetNote})";
        return e.Preferred.Count > 0 ? $"{line} → {string.Join("; ", e.Preferred)}" : line;
    }

    private static string TermText(TermHit t)
    {
        var name = string.Join(" / ", t.Spellings);
        return t.Inflected == 0 ? $"{name} ({t.Exact})" : $"{name} ({t.Exact} as it is, {t.Inflected} inflected)";
    }

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    /// <summary>A readiness finding in a sentence (vocabula words them from its resources; this is the lab's English).</summary>
    public static string Describe(ReadinessFinding f)
    {
        var term = f.Term is null ? "" : $"'{f.Term}' ";
        var language = f.Language is null ? "" : $"({f.Language}) ";
        var entries = f.Entries.Count == 0 ? "" : $" Entries: {string.Join(", ", f.Entries)}.";
        var values = f.Values.Length == 0 ? "" : string.Join(", ", f.Values);
        var what = f.Kind switch
        {
            ReadinessKind.LanguageNoRegion => $"Language {f.Language} has the code {values}, without a country or region.",
            ReadinessKind.NoStatusField => "The termbase has no status field, so nothing marks preferred, admitted or forbidden terms.",
            ReadinessKind.NoDefinitionField => "The termbase has no definition field.",
            ReadinessKind.NoStatus => $"Term {term}{language}has no status.",
            ReadinessKind.StatusNotInPicklist => $"Term {term}{language}has a status outside the picklist: {values}.",
            ReadinessKind.StatusNotRecognised => $"Term {term}{language}has a status that means none of preferred, admitted, deprecated or superseded: {values}.",
            ReadinessKind.ApprovedNoDefinition => $"Preferred term {term}{language}has no definition.",
            ReadinessKind.SameTermNothingApart => $"Term {term}{language}is in several entries with nothing to tell them apart.",
            ReadinessKind.VariantsNotMarked => $"Language {f.Language} has several terms whose statuses don't say which to use.",
            ReadinessKind.InflectedForm => $"Term {term}{language}may be an inflected form of {values}.",
            _ => $"{f.Kind}: {term}{language}{values}",
        };
        return what + entries;
    }
}
