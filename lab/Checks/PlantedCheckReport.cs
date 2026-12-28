using System.Text;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// Who accepted the planted errors, in words (#142).  The answers have figures only: which entries were planted is in the
/// report and the workbook, and neither has a participant's file name or path.
/// </summary>
public static partial class Report
{
    internal const string CaughtNote = "Caught means that the translation has a right term.  The participant may have used it without looking at the termbase.";

    internal const string OtherEntriesNote = "The approved term of the other entries shows whether a participant follows the termbase at all: someone who doesn't use it catches the planted errors too.";

    /// <summary>Saves the Markdown report, named planted_ and the copy's name and the time; returns its path.</summary>
    public static string Write(PlantedCheckResult r, string? folder = null, DateTime? now = null) => Save("planted_" + Path.GetFileName(r.Key.Copy), Markdown(r), folder, now);

    public static string ShortAnswer(PlantedCheckResult r, string reportPath, string workbookPath)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"**Who accepted the planted errors** ({Many(r.Participants.Count, "participant")}, {Many(r.Key.Errors.Count - r.NotCheckable.Count, "planted error")} checked)\n\n");
        for (var i = 0; i < r.Participants.Count; i++)
            sb.Append(Invariant, $"- **{r.Participants[i].Label}:** {ResultsText(r.Counts(i))}.  Approved term of the other entries: {OtherText(r.Participants[i])}.\n");
        if (r.Machine is not null) sb.Append(Invariant, $"- **Machine translation:** {ResultsText(r.MachineCounts)}.\n");
        if (r.Participants.Count > 1)
        {
            sb.Append("\n**All participants**\n");
            foreach (var line in OverLines(r)) sb.Append("- ").Append(line).Append('\n');
        }
        sb.Append(Invariant, $"\n{CaughtNote}  {OtherEntriesNote}\n");
        ShortWarnings(sb, PlantedWarnings(r));
        sb.Append(Invariant, $"\nWhich errors were accepted is only in the report: {reportPath}\n\nThe workbook, with a row for every place: {workbookPath}\n");
        return sb.ToString();
    }

    /// <summary>The figures by place, for the model; no entry and no term.</summary>
    public static string Summary(PlantedCheckResult r, string reportPath, string workbookPath)
    {
        var sb = new StringBuilder("By place (a segment and a planted entry whose source term is in it):\n");
        for (var i = 0; i < r.Participants.Count; i++) sb.Append(Invariant, $"- {r.Participants[i].Label}: {PlacesText(r.Counts(i))}\n");
        if (r.Machine is not null)
        {
            sb.Append(Invariant, $"- Machine translation: {PlacesText(r.MachineCounts)}\nWhere the machine translation has the planted term:\n");
            for (var i = 0; i < r.Participants.Count; i++) sb.Append(Invariant, $"- {r.Participants[i].Label}: {PlacesText(r.Counts(i, p => p.Suggested == true))}\n");
        }
        sb.Append(Invariant, $"\nThe report: {reportPath}\nThe workbook: {workbookPath}\n");
        sb.Append("Which entries are planted and which were accepted isn't given here on purpose, as somebody else may see this conversation: the person reads the report.\n");
        return sb.ToString();
    }

    public static string Markdown(PlantedCheckResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Who accepted the planted errors: {Cell(Path.GetFileName(r.Key.Copy))}\n\n");
        sb.Append(Invariant, $"Key: {r.KeyPath}  \nTermbase copy: {r.Termbase}  \nLanguages: {r.Key.SourceLanguage} to {r.Key.TargetLanguage}  \n");
        sb.Append(Invariant, $"Planted errors: {r.Key.Errors.Count}, of which {r.NotCheckable.Count} can't be checked\n\n");
        sb.Append("Accepted: the translation has the planted term.  Caught: it has a right term.  Both: it has the two.  Neither: it has another wording.  An entry is mixed when its places have different outcomes.  Both and neither are for you to read.\n\n");
        sb.Append(Invariant, $"{CaughtNote}  {OtherEntriesNote}\n\n");
        if (PlantedWarnings(r) is { Count: > 0 } warnings)
        {
            sb.Append("## Warnings\n\n");
            foreach (var w in warnings) sb.Append("- ").Append(Cell(w)).Append('\n');
            sb.Append('\n');
        }

        var results = Enum.GetValues<PlantedResult>();
        sb.Append(Invariant, $"## Participants\n\nBy planted entry:\n\n| Participant | Segments | Entries checked | {string.Join(" | ", results)} | Other entries: approved term |\n|---|---|---|---|---|---|---|---|---|\n");
        void EntryRow(PlantedTranslation t, PlantedCounts c) =>
            sb.Append(Invariant, $"| {Cell(t.Label)} | {Thousands(t.Segments)} | {c.EntriesChecked} | {string.Join(" | ", results.Select(x => $"{c.Entries[x]} ({Rate(c.Share(x))})"))} | {OtherText(t)} |\n");
        for (var i = 0; i < r.Participants.Count; i++) EntryRow(r.Participants[i], r.Counts(i));
        if (r.Machine is not null) EntryRow(r.Machine, r.MachineCounts);

        var outcomes = Enum.GetValues<PlantedOutcome>();
        void PlaceTable(string title, Func<PlantedPlace, bool>? where, bool machine)
        {
            sb.Append(Invariant, $"\n{title}\n\n| Participant | Places | {string.Join(" | ", outcomes)} |\n|---|---|---|---|---|---|\n");
            void PlaceRow(string label, PlantedCounts c) => sb.Append(Invariant, $"| {Cell(label)} | {Thousands(c.PlacesChecked)} | {string.Join(" | ", outcomes.Select(o => Thousands(c.Places[o])))} |\n");
            for (var i = 0; i < r.Participants.Count; i++) PlaceRow(r.Participants[i].Label, r.Counts(i, where));
            if (machine && r.Machine is not null) PlaceRow(r.Machine.Label, r.MachineCounts);
        }
        PlaceTable("By place, a segment and a planted entry whose source term is in it:", null, machine: true);
        if (r.Participants.Count > 1)
        {
            sb.Append("\n## All participants\n\n");
            foreach (var line in OverLines(r)) sb.Append("- ").Append(line).Append('\n');
        }
        if (r.Machine is not null)
        {
            sb.Append("\n## Beside the machine translation\n");
            PlaceTable("The places where the machine translation has the planted term:", p => p.Suggested == true, machine: false);
            PlaceTable("The places where it doesn't:", p => p.Suggested == false, machine: false);
        }

        sb.Append("\n## Planted entries\n\nIn how many participants' translations each error has a result.  The errors that most participants accepted come first.\n\n");
        sb.Append(Invariant, $"| Entry | Source terms | Planted term | Right terms | Places | {string.Join(" | ", results)} | {string.Join(" | ", r.Participants.Select(p => Cell(p.Label)))} |\n|---|---|---|---|---|---|---|---|---|---|{string.Concat(r.Participants.Select(_ => "---|"))}\n");
        foreach (var (e, each) in ByAccepted(r))
            sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.SourceTerms))} | {Cell(e.Wrong)} | {Cell(string.Join("; ", e.Preferred.Concat(e.Admitted)))} | {r.Places.Count(p => p.Entry == e.Entry)} | {string.Join(" | ", results.Select(x => each.Count(y => y == x)))} | {string.Join(" | ", each.Select(x => x?.ToString().ToLowerInvariant() ?? "left out"))} |\n");

        sb.Append("\n## Places to read\n\nThe places with both terms or with neither.  A word found can be another one with the same stem: \"drucken\" (to print) counts as a form of \"Drucker\".\n\n");
        var read = r.Places.SelectMany(p => p.Participants.Select((f, i) => (Place: p, Found: f, i))).Where(x => x.Found?.Outcome is PlantedOutcome.Both or PlantedOutcome.Neither).ToList();
        if (read.Count == 0) sb.Append("There are none.\n");
        else
        {
            sb.Append("| Segment | Entry | Source term | Source | Participant | Outcome | Words found | Translation |\n|---|---|---|---|---|---|---|---|\n");
            foreach (var (p, f, i) in read)
                sb.Append(Invariant, $"| {Cell(PlaceText(p))} | {p.Entry} | {Cell(p.SourceTerm)} | {Cell(p.Source)} | {Cell(r.Participants[i].Label)} | {f!.Outcome.ToString().ToLowerInvariant()} | {Cell(string.Join("; ", f.Words))} | {Cell(f.Target)} |\n");
        }

        sb.Append("\n## Places left out\n\nA place is left out for everybody when the source term is only inside a longer term of another entry, or when another entry in the segment has one of the same target terms: a translation then doesn't show which entry its term is for.\n\n");
        sb.Append(Invariant, $"- Of planted entries: {Thousands(r.LeftOut.Values.Sum())}{(r.LeftOut.Count == 0 ? "" : $" ({string.Join(", ", r.LeftOut.OrderBy(x => x.Key).Select(x => $"entry {x.Key}: {x.Value}"))})")}\n- Of the other entries: {Thousands(r.OthersLeftOut)}\n");
        if (r.NotCheckable.Count > 0)
        {
            sb.Append("\n## Planted entries that can't be checked\n\nThey have no place that counts, so they are in none of the figures.\n\n");
            foreach (var e in r.NotCheckable)
                sb.Append(Invariant, $"- Entry {e.Entry} ({Cell(string.Join("; ", e.SourceTerms))}): {(r.LeftOut.ContainsKey(e.Entry) ? "all its places are left out" : "its source term is in no finished segment")}.\n");
        }
        return sb.ToString();
    }

    /// <summary>The planted entries that are checked, each with every participant's result, those accepted by the most first.</summary>
    internal static List<(PlantedError Error, IReadOnlyList<PlantedResult?> Each)> ByAccepted(PlantedCheckResult r) =>
        r.Key.Errors.Except(r.NotCheckable).Select(e => (Error: e, Each: (IReadOnlyList<PlantedResult?>)r.Participants.Select((_, i) => r.Of(e.Entry, i)).ToList()))
            .OrderByDescending(x => x.Each.Count(y => y == PlantedResult.Accepted)).ThenBy(x => x.Error.Entry).ToList();

    internal static string PlaceText(PlantedPlace p) => p.File is null ? p.Location : $"{p.File} {p.Location}";

    private static string ResultsText(PlantedCounts c) => c.EntriesChecked == 0 ? "no planted error to check"
        : $"caught {c.Entries[PlantedResult.Caught]} of {c.EntriesChecked}, accepted {c.Entries[PlantedResult.Accepted]}"
            + string.Concat(new[] { PlantedResult.Mixed, PlantedResult.Both, PlantedResult.Neither }.Where(x => c.Entries[x] > 0).Select(x => $", {x.ToString().ToLowerInvariant()} {c.Entries[x]}"));

    private static string PlacesText(PlantedCounts c) => c.PlacesChecked == 0 ? "no place"
        : $"{Many(c.PlacesChecked, "place")}: {string.Join(", ", Enum.GetValues<PlantedOutcome>().Select(o => $"{o.ToString().ToLowerInvariant()} {Thousands(c.Places[o])}"))}";

    private static string OtherText(PlantedTranslation t) => t.OtherPlaces == 0 ? "no place" : $"{Rate(t.OtherShare)} of {Many(t.OtherPlaces, "place")}";

    private static IEnumerable<string> OverLines(PlantedCheckResult r)
    {
        string? Line(string name, Spread? s) => s is null ? null
            : s.High == s.Low ? $"{name}: {Rate(s.Mean)} for each of them."
            : $"{name}: {Rate(s.Mean)} on average, from {Rate(s.Low)} to {Rate(s.High)}{(s.Interval is { } i ? $"; 95% interval {Rate(i.Low)} to {Rate(i.High)}" : "")}.";
        var lines = new List<string?>
        {
            Line("Errors caught", r.Over(i => r.Counts(i).Share(PlantedResult.Caught))),
            Line("Errors accepted", r.Over(i => r.Counts(i).Share(PlantedResult.Accepted))),
            r.Participants.Count < PlantedCheckResult.ForInterval ? $"There is no interval, as it takes at least {PlantedCheckResult.ForInterval} participants." : null,
        };
        return lines.OfType<string>();
    }

    private static List<string> PlantedWarnings(PlantedCheckResult r)
    {
        var warnings = r.FormWarnings.ToList();
        if (r.PlacesDiffer) warnings.Add("The participants haven't finished the same segments, or their texts differ, so their figures aren't all of the same places.");
        foreach (var t in r.Participants.Concat(r.Machine is null ? [] : [r.Machine]))
        {
            var left = new[] { t.Untranslated > 0 ? $"{t.Untranslated} untranslated" : null, t.Unfinished > 0 ? $"{t.Unfinished} not finished (draft or rejected)" : null }.OfType<string>().ToList();
            if (left.Count > 0) warnings.Add($"Segments of {t.Label} left out: {string.Join(", ", left)}.");
            if (t.MissingFiles > 0) warnings.Add($"{Many(t.MissingFiles, "file")} of the project of {t.Label} {(t.MissingFiles == 1 ? "isn't" : "aren't")} on this computer.");
        }
        if (r.LeftOut.Count > 0) warnings.Add($"{Many(r.LeftOut.Values.Sum(), "place")} of planted errors can't be told apart from another entry's, and {(r.LeftOut.Values.Sum() == 1 ? "is" : "are")} left out for everybody.");
        if (r.NotCheckable.Count > 0) warnings.Add($"{Many(r.NotCheckable.Count, "planted error")} can't be checked, as no place of {(r.NotCheckable.Count == 1 ? "it" : "them")} counts.  The report has the reason.");
        return warnings;
    }
}
