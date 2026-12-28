using System.Text;

namespace VocabulaLab.Checks;

/// <summary>
/// What editors did with the terms of a machine translation, in words (#136): the short answer, the summary for the model
/// and the Markdown report.  The texts of the segments are only in the report and the workbook (<see cref="EditsWorkbook"/>).
/// </summary>
public static partial class Report
{
    /// <summary>The entries named for each outcome in the short answer, and those with the outcome listed in the summary.</summary>
    private const int EditEntriesNamed = 3, EditEntriesListed = 15;

    internal const string EditsNote = "The outcomes are counted against the termbase and don't judge the translation: an editor can have a good reason to change or leave a term, such as a pronoun, a synonym or another sense.";

    internal const string ApprovedNote = "Approved is a preferred or an admitted term, in the termbase's form or in another one, without a forbidden term in the segment.";

    /// <summary>Saves the Markdown report, named edits_ and the machine translation's name and the time; returns its path.</summary>
    public static string Write(EditsResult r, string? folder = null, DateTime? now = null) =>
        Save("edits_" + Path.GetFileName(r.Machine), Markdown(r), folder, now);

    public static string ShortAnswer(EditsResult r, string? reportPath, string? workbookPath = null)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"**What the editing did with the terms of '{Path.GetFileName(r.Machine)}'** ({Many(r.Versions.Count, "edited version")})\n");
        VersionBlocks(sb, r);
        var entries = NotKept.Select(o => (Outcome: o, Most: Most(r, o))).Where(x => x.Most.Count > 0).ToList();
        if (entries.Count > 0) sb.Append(Invariant, $"\n**Entries with the most places**{(r.Versions.Count > 1 ? " (all the versions together)" : "")}\n");
        foreach (var (o, most) in entries)
            sb.Append(Invariant, $"- {EditName(o)}: {string.Join("; ", most.Take(EditEntriesNamed).Select(e => $"{Expected(e.Entry)}, {Many(e.Places, "place")}"))}.\n");
        sb.Append(Invariant, $"\n{ApprovedNote}  {EditsNote}\n");
        ShortWarnings(sb, EditWarnings(r));
        if (workbookPath is not null) sb.Append(Invariant, $"\nThe workbook, with a row for every place that wasn't kept: {workbookPath}\n");
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The figures, and the entries with the most places in each outcome.</summary>
    public static string Summary(EditsResult r, string? reportPath, string? workbookPath = null)
    {
        var sb = new StringBuilder();
        EditsHeading(sb, r, "\n");
        VersionBlocks(sb, r);
        foreach (var o in NotKept)
        {
            if (Most(r, o) is not { Count: > 0 } most) continue;
            sb.Append(Invariant, $"\nEntries with the most places {EditText(o)} (of {Thousands(most.Count)}{(r.Versions.Count > 1 ? ", all the versions together" : "")}):\n");
            foreach (var e in most.Take(EditEntriesListed))
                sb.Append(Invariant, $"- entry {e.Entry.Entry}: {Expected(e.Entry)}, {Many(e.Places, "place")}; first in {(Inputs.IsProject(r.Machine) ? $"{e.First.File}, " : "")}segment {e.First.Location}\n");
        }
        if (EditWarnings(r) is { Count: > 0 } warnings)
        {
            sb.Append("\nWarnings:\n");
            foreach (var w in warnings) sb.Append("- ").Append(w).Append('\n');
        }
        sb.Append(Invariant, $"\n{ApprovedNote}  {EditsNote}\n");
        if (workbookPath is not null) sb.Append(Invariant, $"\nThe workbook, with a row for every place that wasn't kept, the source and all the versions: {workbookPath}\n");
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole check as Markdown.</summary>
    public static string Markdown(EditsResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# What the editing did with the terms: {Cell(Path.GetFileName(r.Machine))}\n\n");
        EditsHeading(sb, r, "  \n");
        sb.Append(Invariant, $"\n{ApprovedNote}  {EditsNote}\n\n");
        if (EditWarnings(r) is { Count: > 0 } warnings)
        {
            sb.Append("## Warnings\n\n");
            foreach (var w in warnings) sb.Append("- ").Append(Cell(w)).Append('\n');
            sb.Append('\n');
        }

        var outcomes = Enum.GetValues<EditOutcome>();
        var counts = r.Versions.Select((v, i) => (Version: v, Counts: r.Counts(i))).ToList();
        sb.Append("## Outcomes\n\n");
        sb.Append("Kept, made worse and changed without need are shares of the places where the machine translation is approved.  Corrected and not corrected are shares of those where it isn't.\n\n");
        sb.Append(Invariant, $"| Edited version | Segments | Places | Machine approved | {string.Join(" | ", outcomes.Take(3).Select(EditName))} | Machine not approved | {string.Join(" | ", outcomes.Skip(3).Select(EditName))} |\n|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var (v, c) in counts)
        {
            string Of(EditOutcome o) => $"{Thousands(c.Of(o))} ({Rate(c.Share(o))})";
            sb.Append(Invariant, $"| {Cell(v.Label)} | {Thousands(v.Counted.Count)} | {Thousands(c.Places)} | {Thousands(c.MachineApproved)} | {string.Join(" | ", outcomes.Take(3).Select(Of))} | {Thousands(c.MachineNotApproved)} | {string.Join(" | ", outcomes.Skip(3).Select(Of))} |\n");
        }
        sb.Append("\n| Edited version | Preferred term, machine | Preferred term, edited | Changed to the preferred term | Changed from it to an admitted one | Not corrected, segment left as it was |\n|---|---|---|---|---|---|\n");
        foreach (var ((v, c), i) in counts.Select((x, i) => (x, i)))
        {
            var (machine, edited) = r.WithPreferred(i);
            sb.Append(Invariant, $"| {Cell(v.Label)} | {Thousands(machine)} ({ShareOf(machine, c.Places)}) | {Thousands(edited)} ({ShareOf(edited, c.Places)}) | {Thousands(c.ToPreferred)} | {Thousands(c.FromPreferred)} | {Thousands(c.Untouched)} |\n");
        }
        sb.Append('\n');

        if (r.Reference is not null)
        {
            sb.Append("## Beside the reference\n\nIn how many of the places the reference has an approved term, of those whose segment is translated in it.  Where it has none either, a term that was made worse may have been changed for a good reason.\n\n");
            sb.Append(Invariant, $"| Edited version | {string.Join(" | ", outcomes.Select(EditName))} |\n|---|---|---|---|---|---|\n");
            foreach (var (v, c) in counts)
                sb.Append(Invariant, $"| {Cell(v.Label)} | {string.Join(" | ", outcomes.Select(o => $"{Thousands(c.Outcomes[o].ReferenceApproved)} of {Thousands(c.Outcomes[o].InReference)}"))} |\n");
            sb.Append('\n');
        }

        sb.Append("## Entries\n\n");
        if (r.Entries.Count == 0) sb.Append("No entry of the termbase is in the segments counted.\n\n");
        else
        {
            sb.Append(Invariant, $"The entries with the most places that weren't kept come first.\n\n| Entry | Source terms | Preferred target | {string.Join(" | ", r.Versions.Select(v => Cell(v.Label)))} |\n|---|---|---|{string.Concat(r.Versions.Select(_ => "---|"))}\n");
            foreach (var (e, places) in r.ByEntry())
                sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.SourceTerms))} | {Cell(string.Join("; ", e.Preferred))} | {string.Join(" | ", r.Versions.Select((_, i) => OutcomesText(EditCounts.Of(places, i))))} |\n");
            sb.Append('\n');
        }

        sb.Append("## Places that weren't kept\n\n");
        var notKept = r.Places.Where(p => p.NotKept).ToList();
        if (notKept.Count == 0) sb.Append("None.\n\n");
        else
        {
            sb.Append(Invariant, $"The workbook beside this report has them too, with the texts of all the versions.\n\n| Segment | Entry | Source term | Machine translation | {string.Join(" | ", r.Versions.Select(v => Cell(v.Label)))} |{(r.Reference is null ? "" : " Reference |")} Source |\n|---|---|---|---|{string.Concat(r.Versions.Select(_ => "---|"))}{(r.Reference is null ? "" : "---|")}---|\n");
            foreach (var p in notKept)
                sb.Append(Invariant, $"| {Cell(Where(r, p))} | {p.Entry} | {Cell(p.SourceTerm)} | {Cell(SideText(p.Machine))} | {string.Join(" | ", p.Versions.Select(v => v is null ? "left out" : Cell($"{EditText(v.Outcome)}: {SideText(v.Edited)}")))} |{(r.Reference is null ? "" : $" {Cell(p.Reference is null ? "not in it" : SideText(p.Reference))} |")} {Cell(p.Source)} |\n");
            sb.Append('\n');
        }

        if (r.Versions.Any(v => v.OnlyInMachine.Count + v.OnlyInEdited.Count > 0))
        {
            sb.Append("## Segments without a partner (not compared)\n\nA segment has no partner when its source text isn't in the other file, for example because it was merged or split in Studio.\n\n");
            foreach (var v in r.Versions)
            {
                if (v.OnlyInMachine.Count > 0) sb.Append(Invariant, $"- In the machine translation, not in {Cell(v.Label)}: {Cell(string.Join(", ", v.OnlyInMachine))}\n");
                if (v.OnlyInEdited.Count > 0) sb.Append(Invariant, $"- Only in {Cell(v.Label)}: {Cell(string.Join(", ", v.OnlyInEdited))}\n");
            }
            sb.Append('\n');
        }

        if (r.Unchecked.Count > 0)
        {
            sb.Append("## Entries that can't be checked\n\n");
            foreach (var e in r.Unchecked) sb.Append(Invariant, $"- Entry {e.Entry} ({Cell(string.Join("; ", e.SourceTerms))}): {Cell(e.Unchecked ?? "")}.\n");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static void EditsHeading(StringBuilder sb, EditsResult r, string end)
    {
        sb.Append(Invariant, $"What the editing did with the terms of a machine translation{end}");
        sb.Append(Invariant, $"Machine translation: {r.Machine}{end}");
        foreach (var v in r.Versions) sb.Append(Invariant, $"Edited version: {v.Label} ({v.Path}){end}");
        if (r.Reference is not null) sb.Append(Invariant, $"Reference: {r.Reference}{end}");
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
    }

    /// <summary>Each version under its name: the outcomes in the two groups the shares are of, the preferred term's share and, where there is one, the reference.</summary>
    private static void VersionBlocks(StringBuilder sb, EditsResult r)
    {
        for (var i = 0; i < r.Versions.Count; i++)
        {
            sb.Append(Invariant, $"\n**'{r.Versions[i].Label}'** ({Many(r.Versions[i].Counted.Count, "segment")})\n");
            foreach (var line in VersionLines(r, i)) sb.Append("- ").Append(line).Append('\n');
        }
    }

    private static IEnumerable<string> VersionLines(EditsResult r, int version)
    {
        var c = r.Counts(version);
        if (c.Places == 0) { yield return "No entry of the termbase is in these segments."; yield break; }
        string Of(EditOutcome o) => $"{EditText(o)} {Thousands(c.Of(o))} ({Rate(c.Share(o))})";
        yield return c.MachineApproved == 0 ? "Approved in the machine translation: no place."
            : $"Approved in the machine translation ({Many(c.MachineApproved, "place")}): {Of(EditOutcome.Kept)}, {Of(EditOutcome.MadeWorse)}, {Of(EditOutcome.ChangedWithoutNeed)}.";
        if (c.Of(EditOutcome.ChangedWithoutNeed) > 0)
            yield return $"Of those changed without need: {Thousands(c.ToPreferred)} from an admitted term to the preferred one, {Thousands(c.FromPreferred)} the other way.";
        yield return c.MachineNotApproved == 0 ? "Not approved in the machine translation: no place."
            : $"Not approved in the machine translation ({Many(c.MachineNotApproved, "place")}): {Of(EditOutcome.Corrected)}, {Of(EditOutcome.NotCorrected)}{(c.Of(EditOutcome.NotCorrected) == 0 ? "" : $", {Thousands(c.Untouched)} of them in a segment left as it was")}.";
        var (machine, edited) = r.WithPreferred(version);
        yield return $"Preferred term: {ShareOf(machine, c.Places)} in the machine translation, {ShareOf(edited, c.Places)} in the edited version.";
        if (r.Reference is null) yield break;
        var beside = Enum.GetValues<EditOutcome>().Where(o => c.Outcomes[o].InReference > 0).Select(o => $"{EditText(o)} {Thousands(c.Outcomes[o].ReferenceApproved)} of {Thousands(c.Outcomes[o].InReference)}").ToList();
        yield return $"Approved in the reference: {(beside.Count == 0 ? "none of these places is in it" : string.Join(", ", beside))}.";
    }

    /// <summary>The outcomes the lists are for.  The entries kept most often are those there are the most of.</summary>
    private static readonly EditOutcome[] NotKept = [EditOutcome.MadeWorse, EditOutcome.ChangedWithoutNeed, EditOutcome.Corrected, EditOutcome.NotCorrected];

    /// <summary>The entries with an outcome in any version, the most places first, and the first of the places.</summary>
    private static List<(EditEntry Entry, int Places, EditPlace First)> Most(EditsResult r, EditOutcome outcome) =>
        r.ByEntry().Select(x => (x.Entry, Places: x.Places.Sum(p => p.Versions.Count(v => v?.Outcome == outcome)), First: x.Places.FirstOrDefault(p => p.Versions.Any(v => v?.Outcome == outcome))))
            .Where(x => x.Places > 0).OrderByDescending(x => x.Places).ThenBy(x => x.Entry.Entry).Select(x => (x.Entry, x.Places, x.First!)).ToList();

    private static List<string> EditWarnings(EditsResult r)
    {
        var warnings = r.FormWarnings.ToList();
        if (r.FinishedDiffers)
            warnings.Add($"The edited versions aren't finished in the same segments ({string.Join(", ", r.Versions.Select(v => $"{Thousands(v.Counted.Count)} in '{v.Label}'"))}), so their shares are of different places.");
        if (r.Missing.Count > 0) warnings.Add($"Files of the machine translation that aren't on this computer: {string.Join(", ", r.Missing)}.");
        foreach (var v in r.Versions)
        {
            if (EditsCheck.Left(v.NoMachine, v.Untranslated, v.Unfinished) is { Length: > 0 } left) warnings.Add($"Segments of '{v.Label}' left out: {left}.");
            if (v.OnlyInMachine.Count + v.OnlyInEdited.Count > 0)
                warnings.Add($"Segments of '{v.Label}' not compared, as their source text is in one of the files only: {Thousands(v.OnlyInMachine.Count)} in the machine translation, {Thousands(v.OnlyInEdited.Count)} in the edited version.  The report lists them.");
            if (v.Missing.Count > 0) warnings.Add($"Files of '{v.Label}' that aren't on this computer: {string.Join(", ", v.Missing)}.");
        }
        if (r.Unchecked.Count > 0) warnings.Add($"Entries that can't be checked, as they have no preferred target term: {Thousands(r.Unchecked.Count)}.  The report lists them.");
        return warnings;
    }

    /// <summary>An entry by its source terms, with the preferred ones as what is expected: an arrow between them looked like the editor's change.</summary>
    private static string Expected(EditEntry e) => $"{string.Join(" / ", e.SourceTerms)} (expected: {string.Join(" / ", e.Preferred)})";

    private static string OutcomesText(EditCounts c) => c.Places == 0 ? "left out"
        : string.Join(", ", Enum.GetValues<EditOutcome>().Where(o => c.Of(o) > 0).Select(o => $"{EditText(o)} {Thousands(c.Of(o))}"));

    /// <summary>A place's segment, with its file when the machine translation is a project.</summary>
    private static string Where(EditsResult r, EditPlace p) => Inputs.IsProject(r.Machine) ? $"{p.File} {p.Location}" : p.Location;

    internal static string EditName(EditOutcome o) => o switch
    {
        EditOutcome.Kept => "Kept",
        EditOutcome.MadeWorse => "Made worse",
        EditOutcome.ChangedWithoutNeed => "Changed without need",
        EditOutcome.Corrected => "Corrected",
        _ => "Not corrected",
    };

    private static string EditText(EditOutcome o) => Lower(EditName(o));
}
