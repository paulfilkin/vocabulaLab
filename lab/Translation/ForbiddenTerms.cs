namespace VocabulaLab.Translation;

/// <summary>
/// The forbidden terms that the condition <c>noforbidden</c> leaves out (#96), for the answer and <c>run.json</c>: how many
/// entries are in the text and in how many places, a place being a segment and an entry found in it, and which of those
/// entries have a forbidden (deprecated or superseded) target term, and in how many places they are.
/// </summary>
public sealed record ForbiddenTerms(int InText, int InTextPlaces, IReadOnlyList<int> Entries, int Places)
{
    internal static ForbiddenTerms Of(IEnumerable<SourceUnit> units)
    {
        var all = units.SelectMany(u => u.Terms).ToList();
        var forbidden = all.Where(t => t.DoNotUse.Count > 0).ToList();
        return new(all.DistinctBy(t => t.Entry).Count(), all.Count, forbidden.Select(t => t.Entry).Distinct().Order().ToList(), forbidden.Count);
    }
}
