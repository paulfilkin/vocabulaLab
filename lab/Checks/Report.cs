using System.Globalization;
using System.Text;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>
/// A document check in words: <see cref="Summary"/> for the tool's answer, <see cref="Markdown"/> for the report file,
/// and <see cref="Write"/> to save it.  English only: the reader is the model or the researcher.
/// </summary>
public static class Report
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
        if (r.Entries.Count > 0)
        {
            sb.Append(Invariant, $"\nMost used entries (of {r.Entries.Count}):\n");
            foreach (var e in r.Entries.Take(top)) sb.Append("- ").Append(EntryLine(e)).Append('\n');
        }
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole check as Markdown.</summary>
    public static string Markdown(DocumentCheckResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Document check: {Path.GetFileName(r.Document)}\n\n");
        Heading(sb, r, markdown: true);
        sb.Append(Invariant, $"Entries used: {r.Entries.Count} of {r.EntriesInTermbase}.\n\n");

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
    public static string Write(DocumentCheckResult r, string? folder = null, DateTime? now = null)
    {
        folder ??= DefaultFolder;
        Directory.CreateDirectory(folder);
        var stamp = (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss", Invariant);
        var path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(r.Document)}_{stamp}.md");
        File.WriteAllText(path, Markdown(r), new UTF8Encoding(false));
        return path;
    }

    private static void Heading(StringBuilder sb, DocumentCheckResult r, bool markdown = false)
    {
        var end = markdown ? "  \n" : "\n";
        sb.Append(Invariant, $"Mode: before translation{end}");
        sb.Append(Invariant, $"Document: {r.Document}{end}");
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}{end}");
        if (r.TargetLanguage is not null) sb.Append(Invariant, $"Target language: {r.TargetLanguage}{end}");
        sb.Append(Invariant, $"Segments read: {r.SegmentsRead}; with at least one termbase term: {r.SegmentsWithTerms} ({r.Coverage * 100:0.0}%).\n");
        if (markdown) sb.Append('\n');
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
