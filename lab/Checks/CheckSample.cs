using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Search.Stemming;

namespace VocabulaLab.Checks;

/// <summary>
/// The after check's result for a segment and entry, each place in one group only: with a forbidden term found it is
/// <see cref="Forbidden"/>, whatever else is there; otherwise its <see cref="TermOutcome"/>.
/// </summary>
public enum CheckOutcome { Used, Inflected, Admitted, NotUsed, Forbidden }

/// <summary>A place drawn for the sample: its number in the workbook, the check's result, the finding and how often its source term is in the segment.</summary>
public sealed record SampledPlace(int Number, CheckOutcome Outcome, AfterFinding Finding, int Times);

/// <summary>An outcome's places and entries in the whole document, and how many of the places were drawn.</summary>
public sealed record OutcomePlaces(CheckOutcome Outcome, int Places, int Entries, int Drawn);

/// <summary>A random sample of the after check's results, the same number from each outcome, in random order.</summary>
public sealed record CheckSample(AfterCheckResult Check, int Seed, IReadOnlyList<OutcomePlaces> Outcomes, IReadOnlyList<SampledPlace> Places)
{
    public const int DefaultPerOutcome = 30;

    /// <summary>The outcomes the check passes; Not used and Forbidden are the ones it flags.</summary>
    public static bool Passes(CheckOutcome outcome) => outcome is CheckOutcome.Used or CheckOutcome.Inflected or CheckOutcome.Admitted;

    public static string Name(CheckOutcome outcome) => outcome switch
    {
        CheckOutcome.NotUsed => "Not used",
        CheckOutcome.Forbidden => "Forbidden term found",
        _ => outcome.ToString(),
    };

    public static CheckOutcome OutcomeOf(AfterFinding f) => f.Forbidden.Count > 0 ? CheckOutcome.Forbidden : f.Outcome switch
    {
        TermOutcome.Used => CheckOutcome.Used,
        TermOutcome.Inflected => CheckOutcome.Inflected,
        TermOutcome.Admitted => CheckOutcome.Admitted,
        _ => CheckOutcome.NotUsed,
    };

    /// <summary>
    /// Draws up to <paramref name="perOutcome"/> places from each outcome, each place equally likely, or all of them when
    /// there are fewer.  The same seed draws the same places in the same order; a random one otherwise.
    /// </summary>
    public static CheckSample Draw(AfterCheckResult check, int perOutcome = DefaultPerOutcome, int? seed = null)
    {
        if (perOutcome < 1) throw new CheckException("The sample needs at least 1 place from each outcome, such as 30.");
        if (check.Findings.Count == 0)
            throw new CheckException($"There is nothing to sample: no translated segment of {Path.GetFileName(check.Document)} has a source term whose entry can be checked.");
        var used = seed ?? Random.Shared.Next();
        var random = new Random(used);
        var outcomes = new List<OutcomePlaces>();
        var drawn = new List<AfterFinding>();
        foreach (var outcome in Enum.GetValues<CheckOutcome>())
        {
            var places = check.Findings.Where(f => OutcomeOf(f) == outcome).ToArray();
            var entries = places.Select(f => f.Entry).Distinct().Count();
            var take = Math.Min(perOutcome, places.Length);
            random.Shuffle(places);
            drawn.AddRange(places.Take(take));
            outcomes.Add(new OutcomePlaces(outcome, places.Length, entries, take));
        }
        // Mixed, so that the order doesn't show which outcome a row has.
        var order = drawn.ToArray();
        random.Shuffle(order);
        return new CheckSample(check, used, outcomes, order.Select((f, i) => new SampledPlace(i + 1, OutcomeOf(f), f, Times(f, check))).ToList());
    }

    /// <summary>How often the finding's source term is in its segment, in any form.</summary>
    private static int Times(AfterFinding f, AfterCheckResult check)
    {
        var culture = check.SourceCulture;
        var stemmer = Stemmers.For(culture) ?? DocumentCheck.AsItIs(f.SourceTerm, culture);
        var times = 0;
        var rest = f.Source;
        while (TranslationCheck.Contains(rest, f.SourceTerm, culture, stemmer) is { Length: > 0 } found)
        {
            times++;
            // Where a word starts, as the same letters can come earlier inside another word (guard in safeguard).
            var at = rest.IndexOf(found, StringComparison.Ordinal);
            while (stemmer is not null && at > 0 && char.IsLetterOrDigit(rest[at - 1]) && rest.IndexOf(found, at + 1, StringComparison.Ordinal) is var next and > 0) at = next;
            rest = rest[(at + found.Length)..];
        }
        return Math.Max(1, times);
    }
}
