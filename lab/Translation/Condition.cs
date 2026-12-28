using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>
/// One way of translating the source in a run (#91): its name, which its files have too; the condition it is compared
/// with unless another is asked for, null for one that is only a baseline; its paragraph of the system prompt, null for
/// none; and the terms it sends with a segment.  Everything else in the prompt is the same for every condition.
/// </summary>
public sealed record Condition(string Name, string? ComparedWith, string? Paragraph, Func<SourceUnit, IReadOnlyList<SegmentTerm>> Terms)
{
    /// <summary>Whether it sends every entry of the termbase once with each request (<see cref="WholeTermbase"/>).</summary>
    public bool SendsWhole { get; init; }

    /// <summary>The share of the entries in the text, in per cent, that it sends with another entry's target terms (<see cref="WrongTerms"/>); null for a condition that sends them as they are.</summary>
    public int? WrongShare { get; init; }

    /// <summary>Whether it leaves out the forbidden (deprecated and superseded) terms, so that it needs entries that have some (<see cref="ForbiddenTerms"/>).</summary>
    public bool LeavesOutForbidden { get; init; }

    /// <summary>Whether it sends the entries' definitions and notes, so that it needs entries that have some (<see cref="EntryText"/>).</summary>
    public bool SendsDefinitions { get; init; }

    /// <summary>Whether it sends a person's examples of terms fitted into sentences, which the run then needs (<see cref="InflectionExamples"/>).</summary>
    public bool SendsExamples { get; init; }

    /// <summary>Whether it corrects the translation of <see cref="Without"/> in the same run, sending only the segments that need it (<see cref="DraftCheck"/>).</summary>
    public bool Repairs { get; init; }

    /// <summary>Whether it sends the terms of a second termbase, which the run then needs (<see cref="CleanedTermbase"/>).</summary>
    public bool SendsCleaned { get; init; }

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

    /// <summary>
    /// The termbase as a person pastes a glossary into a chat (#94): every entry once with each request, and none by
    /// segment, so it shows whether it matters that <see cref="With"/> has each segment's terms picked for it.  Its
    /// paragraph is that of <see cref="With"/> but for where the terms are.
    /// </summary>
    public static Condition Whole { get; } = new("whole", With.Name,
        """
        The approved terminology from the client's termbase is under "terms", once for all the segments.  Where a segment has a "source" term, use one of its "preferred" target terms, inflected as the sentence needs.  Use an "admitted" term only where no preferred term fits.  Never use a term listed under "doNotUse".
        """, _ => []) { SendsWhole = true };

    /// <summary>
    /// A termbase with mistakes in it (#95): the prompt of <see cref="With"/>, where a share of the entries in the text has
    /// another entry's target terms, so it shows how much harm wrong entries do.
    /// </summary>
    public static IReadOnlyList<Condition> Wrong { get; } =
        [.. new[] { 10, 25, 50 }.Select(share => new Condition($"wrong{share}", With.Name, With.Paragraph, With.Terms) { WrongShare = share })];

    /// <summary>
    /// <see cref="With"/> without the forbidden terms and the sentence about them (#96), so it shows whether naming a term
    /// keeps the model from using it.
    /// </summary>
    public static Condition NoForbidden { get; } = new("noforbidden", With.Name,
        """
        Some segments have approved terminology from the client's termbase under "terms".  For each, use one of its "preferred" target terms, inflected as the sentence needs.  Use an "admitted" term only where no preferred term fits.
        """, unit => unit.Terms.Select(t => t with { DoNotUse = [] }).ToList()) { LeavesOutForbidden = true };

    /// <summary>
    /// <see cref="With"/> and each entry's definition and notes, with a sentence on what they are for (#97), so it shows
    /// whether they help the model to choose the right sense.  That sentence lets it leave out an entry that has another
    /// sense, which <see cref="With"/> doesn't.
    /// </summary>
    public static Condition Definitions { get; } = new("definitions", With.Name,
        With.Paragraph + "  Where one has a \"definition\" or \"notes\", they show the sense it is meant in: don't use its terms where the segment has the word in another sense.",
        With.Terms) { SendsDefinitions = true };

    /// <summary>
    /// <see cref="With"/> and a person's examples of terms fitted into sentences, after this paragraph (#98), so it shows
    /// whether they change the forms the model gives the terms.  <see cref="With"/> already asks for terms inflected as the
    /// sentence needs.
    /// </summary>
    public static Condition Inflected { get; } = new("inflected", With.Name,
        With.Paragraph + "  The examples between <examples> and </examples> show how terms are fitted into sentences: give each term the form its sentence needs, as they do.  Don't translate the examples, and don't use their terms unless a segment's own \"terms\" have them.",
        With.Terms) { SendsExamples = true };

    /// <summary>
    /// The translation of <see cref="Without"/> corrected (#99): only the segments where an entry's preferred term is missing
    /// are sent, each with all its terms and that translation, so it shows whether correcting changes less than translating
    /// with the terms.  It is compared with <see cref="With"/>, as a second try at the failures alone does better than
    /// <see cref="Without"/> even without any terms.
    /// </summary>
    public static Condition Repair { get; } = new("repair", With.Name,
        """
        Each segment already has a "translation", which lacks some of the approved terminology from the client's termbase under "terms".  Correct it: for each term, use one of its "preferred" target terms, inflected as the sentence needs.  Use an "admitted" term only where no preferred term fits.  Never use a term listed under "doNotUse".  Change only what the terms need, such as the articles and endings around them, and keep the rest of the translation as it is.
        """, With.Terms) { Repairs = true };

    /// <summary>
    /// <see cref="With"/> and the terms of a second termbase (#125), the same one after a clean-up: the same prompt, so it
    /// shows whether the clean-up changes the translations.
    /// </summary>
    public static Condition Cleaned { get; } = new("cleaned", With.Name, With.Paragraph, unit => unit.Cleaned) { SendsCleaned = true };

    /// <summary>What a run has when no condition is named.</summary>
    public static IReadOnlyList<Condition> Default { get; } = [Without, With];

    /// <summary>More conditions, for tests; empty otherwise.</summary>
    internal static IReadOnlyList<Condition> Added { get; set; } = [];

    /// <summary>The conditions of these names, in the order given; the default ones when none is named.</summary>
    public static IReadOnlyList<Condition> Named(IReadOnlyList<string>? names)
    {
        var asked = (names ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
        if (asked.Count == 0) return Default;
        IReadOnlyList<Condition> known = [.. Default, Unrelated, Whole, .. Wrong, NoForbidden, Definitions, Inflected, Repair, Cleaned, .. Added];
        var found = asked.Select(n => known.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase))
            ?? throw new CheckException($"There is no condition '{n}'.  The conditions are: {string.Join(", ", known.Select(c => c.Name))}.")).ToList();
        if (found.GroupBy(c => c.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new CheckException($"The condition '{twice.Key}' is named twice: name each one once.");
        return found;
    }
}
