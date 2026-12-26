using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>
/// One way of translating the source in a run (#91): its name, which its files have too; the condition it is compared
/// with unless another is asked for, null for one that is only a baseline; its paragraph of the system prompt, null for
/// none; and the terms it sends with a segment.  Everything else in the prompt is the same for every condition.
/// </summary>
public sealed record Condition(string Name, string? ComparedWith, string? Paragraph, Func<SourceUnit, IReadOnlyList<SegmentTerm>> Terms)
{
    public static Condition Without { get; } = new("without", null, null, _ => []);

    public static Condition With { get; } = new("with", Without.Name,
        """
        Some segments have approved terminology from the client's termbase under "terms".  For each, use one of its "preferred" target terms, inflected as the sentence needs.  Use an "admitted" term only where no preferred term fits.  Never use a term listed under "doNotUse".
        """, unit => unit.Terms);

    /// <summary>
    /// A control for <see cref="With"/> (#93): the same prompt and as many entries for each segment, but ones that have
    /// nothing to do with it (<see cref="UnrelatedTerms"/>), so it shows whether a gain comes from the right terms.
    /// </summary>
    public static Condition Unrelated { get; } = new("unrelated", With.Name, With.Paragraph, unit => unit.Unrelated);

    /// <summary>What a run has when no condition is named.</summary>
    public static IReadOnlyList<Condition> Default { get; } = [Without, With];

    /// <summary>More conditions, for tests; empty otherwise.</summary>
    internal static IReadOnlyList<Condition> Added { get; set; } = [];

    /// <summary>The conditions of these names, in the order given; the default ones when none is named.</summary>
    public static IReadOnlyList<Condition> Named(IReadOnlyList<string>? names)
    {
        var asked = (names ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
        if (asked.Count == 0) return Default;
        IReadOnlyList<Condition> known = [.. Default, Unrelated, .. Added];
        var found = asked.Select(n => known.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase))
            ?? throw new CheckException($"There is no condition '{n}'.  The conditions are: {string.Join(", ", known.Select(c => c.Name))}.")).ToList();
        if (found.GroupBy(c => c.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new CheckException($"The condition '{twice.Key}' is named twice: name each one once.");
        return found;
    }
}
