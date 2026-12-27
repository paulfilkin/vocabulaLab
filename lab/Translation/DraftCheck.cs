using System.Globalization;
using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>A segment sent again to be corrected: its number, and the entries whose preferred term its translation doesn't have.</summary>
public sealed record SentAgain(int Segment, IReadOnlyList<int> Missing);

/// <summary>
/// Which segments of a run's translation without the termbase <see cref="Condition.Repair"/> sends again (#99): those
/// where the after check finds an entry without its preferred term, so also where only an admitted one is there.
/// </summary>
internal static class DraftCheck
{
    /// <summary>The segments in the text's order.  The file has every segment, and its locations are their numbers (<see cref="TmxWriter"/>).</summary>
    public static IReadOnlyList<SentAgain> Failing(string file, PreparedRun run, CancellationToken cancel)
    {
        // With the languages as compare_runs gives them, so that its figures are of the same places.
        var check = AfterCheck.Run(file, run.Termbase, RunsCheck.IndexName(run.SourceLanguage), RunsCheck.IndexName(run.TargetLanguage), cancel);
        var missing = check.Findings.Where(f => f.Outcome is TermOutcome.Admitted or TermOutcome.NotUsed)
            .Select(f => (int.Parse(f.Location, CultureInfo.InvariantCulture), f.Entry)).ToHashSet();
        return run.Units.Select(u => new SentAgain(u.Number, u.Terms.Where(t => missing.Contains((u.Number, t.Entry))).Select(t => t.Entry).ToList()))
            .Where(s => s.Missing.Count > 0).ToList();
    }
}
