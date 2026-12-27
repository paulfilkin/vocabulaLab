using System.Text;

namespace VocabulaLab.Checks;

/// <summary>The plan of an experiment (<see cref="PlanCheck"/>) as a summary and as Markdown.</summary>
public static partial class Report
{
    private const string RoomNote = "Room to improve is the most there can be: a place without the preferred term can have a pronoun or a shorter form that is right, or the entry can be wrong for this text.  Look at what the translation has instead.";

    private const string PlanNote = "This covers the preferred term's share only.  Whether the translation gets better takes the blind review.  The Lab can't tell which model made a translation, or whether it had the terms.  Make the experiment's own runs new: a text chosen because one translation did badly on it looks a little better the next time.";

    /// <summary>Saves the plan's Markdown report, named plan_ and the source and the time; returns its path.</summary>
    public static string Write(ExperimentPlan r, string? folder = null, DateTime? now = null) => Save("plan_" + Path.GetFileName(r.Source), Markdown(r), folder, now);

    /// <summary>The result first, then the text's figures, the translations' and the entries with the most room.</summary>
    public static string Summary(ExperimentPlan r, string? reportPath, int top = 15)
    {
        var sb = new StringBuilder();
        PlanHeading(sb, r, "\n");
        sb.Append(Invariant, $"\nResult: {PlanResultText(r)}\n");
        sb.Append("\nThe text and the termbase:\n");
        foreach (var line in TextLines(r)) sb.Append("- ").Append(line).Append('\n');
        if (r.Baseline is { } b)
        {
            sb.Append(Invariant, $"\n{BaselineHeading(b)}:\n");
            foreach (var line in BaselineLines(r, b, top)) sb.Append("- ").Append(line).Append('\n');
            if (b.WithRoom.Count > 0)
            {
                sb.Append(Invariant, $"\nEntries with room to improve, the most first (of {b.WithRoom.Count}), with what is there instead:\n");
                foreach (var e in b.WithRoom.Take(top))
                    sb.Append(Invariant, $"- entry {e.Entry.Entry} ({string.Join("; ", e.Entry.SourceTerms)} → {string.Join("; ", e.Entry.Preferred)}), {e.Room} of {PlacesText(e.Places)}: {Renderings(e.Instead!)}\n");
                sb.Append(RoomNote).Append('\n');
            }
        }
        sb.Append('\n').Append(PlanNote).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole plan as Markdown: the result, the text, the translations, every entry and those that can't be checked.</summary>
    public static string Markdown(ExperimentPlan r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Experiment plan: {Cell(Path.GetFileName(r.Source))}\n\n");
        PlanHeading(sb, r, "  \n");
        sb.Append(Invariant, $"\n## Result\n\n{PlanResultText(r)}\n\n{PlanNote}\n\n## The text and the termbase\n\n");
        foreach (var line in TextLines(r)) sb.Append("- ").Append(Cell(line)).Append('\n');
        sb.Append('\n');

        if (r.Baseline is { } b)
        {
            sb.Append(Invariant, $"## {BaselineHeading(b)}\n\n");
            foreach (var line in BaselineLines(r, b, int.MaxValue)) sb.Append("- ").Append(Cell(line)).Append('\n');
            sb.Append("\n| Translation | Not in it | Untranslated | Places checked | Without the preferred term | Entries with room |\n|---|---|---|---|---|---|\n");
            foreach (var t in b.Translations)
                sb.Append(Invariant, $"| {Cell(t.Path)} | {Segments(t.Absent)} | {Segments(t.Untranslated)} | {t.Places} | {t.Room} | {t.EntriesWithRoom} |\n");
            sb.Append('\n');
            if (b.WithRoom.Count > 0)
            {
                sb.Append(Invariant, $"### Entries with room to improve\n\n{RoomNote}\n\n");
                sb.Append("| Entry | Source terms | Preferred target | Places | Without the preferred term | There instead | Segments |\n|---|---|---|---|---|---|---|\n");
                foreach (var e in b.WithRoom)
                    sb.Append(Invariant, $"| {e.Entry.Entry} | {Cell(string.Join("; ", e.Entry.SourceTerms))} | {Cell(string.Join("; ", e.Entry.Preferred))} | {e.Places} | {e.Room} | {Cell(Renderings(e.Instead!))} | {Cell(string.Join(", ", e.Segments))} |\n");
                sb.Append('\n');
            }
        }

        if (r.Entries.Count > 0)
        {
            sb.Append("## Entries in the text\n\n| Entry | Source terms | Preferred target | Segments |\n|---|---|---|---|\n");
            foreach (var e in r.Entries)
                sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.SourceTerms))} | {Cell(string.Join("; ", e.Preferred))} | {e.Places} |\n");
            sb.Append('\n');
        }
        if (r.Unchecked.Count > 0)
        {
            sb.Append("## Entries that can't be checked\n\n| Entry | Source terms | Segments | Why |\n|---|---|---|---|\n");
            foreach (var e in r.Unchecked)
                sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.Terms.Select(t => t.Term)))} | {e.Segments} | {Cell(e.TargetNote!)} |\n");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static void PlanHeading(StringBuilder sb, ExperimentPlan r, string end)
    {
        sb.Append(Invariant, $"Plan of an experiment, without and with the termbase{end}");
        if (r.Comparisons > 1)
            sb.Append(Invariant, $"Comparisons: {r.Comparisons}, corrected for one another, so the one with the smallest p needs {r.Fewest} entries that change and not {EntryEffect.FewestToTell}.  Translations made without the termbase show the room for the comparison with 'without' only.{end}");
        sb.Append(Invariant, $"Source: {r.Source}{end}");
        ProjectLines(sb, r.Project, end);
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
        if (r.Regions is not null) sb.Append(r.Regions).Append(end);
        WordFormLines(sb, r.FormWarnings, end);
        sb.Append(r.Baseline is { } b
            ? string.Create(Invariant, $"Translations made without the termbase: {string.Join("; ", b.Translations.Select(t => t.Path))}{end}")
            : $"Translations made without the termbase: none given{end}");
    }

    /// <summary>Whether the experiment can show an effect, and what it would take, in sentences.</summary>
    internal static string PlanResultText(ExperimentPlan r)
    {
        var fewest = r.Fewest;
        var room = r.Baseline?.WithRoom.Count ?? 0;
        var one = r.Baseline?.Translations.Count == 1;
        var runs = one ? "one run" : string.Create(Invariant, $"{r.Baseline?.Translations.Count} runs");
        const string more = "  Several runs usually have more entries with room than one, as the model's wording varies: a few more translations made without the termbase, given here together, show how many.";
        return r.Result switch
        {
            PlanResult.TextTooSmall => string.Create(Invariant,
                $"Too few entries in the text: {r.Entries.Count} can be checked, and the test by entry needs at least {fewest} that change.  No number of runs can show an effect.  Take a text with more different terms, or add entries."),
            PlanResult.NotKnown => string.Create(Invariant,
                $"Not known yet: the text has {r.Entries.Count} entries that can be checked, and the test by entry needs at least {fewest} that change.  Only a translation made without the termbase, by the model to be tested, shows how many it already gets right."),
            PlanResult.NothingToImprove => $"Nothing to improve: every place checked has the preferred term already, so {runs} can't show an effect.{(one ? more : "")}",
            PlanResult.TooFew => string.Create(Invariant,
                $"Too few entries with room to improve: {room}, and the test by entry needs at least {fewest} that change, so {runs} can't show an effect.{(one ? more : "")}"),
            PlanResult.OnlyJust => string.Create(Invariant,
                $"Only just enough entries with room to improve: {room}.  At least {fewest} have to improve and none get worse.{(one ? more : "")}"),
            _ => string.Create(Invariant,
                $"Enough entries with room to improve, if the model follows the termbase: {room}.  At least {fewest} have to improve when none gets worse, and more when one does."),
        };
    }

    private static IEnumerable<string> TextLines(ExperimentPlan r)
    {
        yield return string.Create(Invariant, $"Segments: {r.Segments}; without a termbase term: {r.WithoutTerm}.  Only those can show whether giving the terms changes sentences that have none.");
        yield return string.Create(Invariant, $"Entries that can be checked: {r.Entries.Count}; in two or more segments: {r.Repeated}.{(r.Unchecked.Count > 0 ? string.Create(Invariant, $"  Without a preferred target term, so left out: {r.Unchecked.Count}.") : "")}");
        if (r.Places == 0) yield break;
        var most = r.Entries.OrderByDescending(e => e.Places).ThenBy(e => e.Entry).Take(3).ToList();
        yield return string.Create(Invariant, $"Places (a segment and an entry in it): {r.Places}{(r.Entries.Count > 3 ? string.Create(Invariant, $"; the three most frequent entries ({string.Join(", ", most.Select(e => e.SourceTerms[0]))}) have {Rate((double)most.Sum(e => e.Places) / r.Places)} of them") : "")}.");
        if (r.Baseline is null) yield return SmallestText(r, "one run");
    }

    private static string BaselineHeading(PlanBaseline b) => b.Translations.Count == 1 ? "The translation made without the termbase"
        : string.Create(Invariant, $"The {b.Translations.Count} translations made without the termbase, added together");

    private static IEnumerable<string> BaselineLines(ExperimentPlan r, PlanBaseline b, int top)
    {
        yield return string.Create(Invariant, $"Preferred term already there: {Rate(b.Preferred)}, {b.Places - b.Room} of {PlacesText(b.Places)}.");
        var unknown = r.Entries.Count - b.Entries.Count;
        yield return string.Create(Invariant, $"Entries right everywhere: {b.Entries.Count - b.WithRoom.Count}; with room to improve: {b.WithRoom.Count}{(unknown > 0 ? string.Create(Invariant, $"; in no translated segment: {unknown}") : "")}.");
        if (b.Translations.Count > 1)
            yield return string.Create(Invariant, $"Entries with room in each translation on its own: {string.Join(", ", b.Translations.Select(t => t.EntriesWithRoom))}.");
        if (b.Room > 0)
        {
            yield return string.Create(Invariant, $"The most the share can rise: {b.MostRise:+0.0} points, in {b.RoomSegments} of the text's {r.Segments} segments.");
            if (b.WithRoom.Count > 3)
                yield return string.Create(Invariant, $"The three entries with the most room have {Rate((double)b.WithRoom.Take(3).Sum(e => e.Room) / b.Room)} of it.");
        }
        if (b.Places > 0) yield return SmallestText(r, b.Translations.Count == 1 ? "one run" : string.Create(Invariant, $"{b.Translations.Count} runs"));
        foreach (var t in b.Translations.Where(t => t.Absent + t.Untranslated > 0).Take(top))
            yield return string.Create(Invariant, $"{Path.GetFileName(t.Path)} lacks part of the text, which is left out: {Segments(t.Absent)} not in it, {Segments(t.Untranslated)} untranslated.");
    }

    private static string SmallestText(ExperimentPlan r, string runs) => string.Create(Invariant,
        $"The smallest change {runs} can show: {r.SmallestChange:+0.0#} points, {r.Fewest} entries better in one place each and none worse.");

    private static string PlacesText(int n) => n == 1 ? "1 place" : string.Create(Invariant, $"{n} places");
}
