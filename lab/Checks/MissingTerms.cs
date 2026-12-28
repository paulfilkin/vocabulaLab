using System.Globalization;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Search;

namespace VocabulaLab.Checks;

/// <summary>Which of the terms the termbase lacks are looked for in a collection of texts (#124).</summary>
public enum MissingTermsWanted
{
    /// <summary>None, so that the texts don't have to be in memory together.</summary>
    None,
    /// <summary>Those that occur at least twice.</summary>
    Frequent,
    /// <summary>Those, and apart from them the ones that occur once.</summary>
    Once,
}

/// <summary>A translation suggested for a missing term, in its most frequent form, and how many translated segments have both.</summary>
public sealed record SuggestedTranslation(string Text, int Segments);

/// <summary>
/// The terms a collection of texts has and no entry covers (#124): how many candidates occur at least twice, how many of
/// them an entry covers, and the others, the most frequent first.  Those that occur once are apart, null when they
/// weren't asked for.
/// </summary>
public sealed record MissingTermsResult(int Found, int Known, IReadOnlyList<MissingTerm> Missing, IReadOnlyList<MissingTerm>? Once)
{
    public IReadOnlyList<MissingTerm> OneWord => Missing.Where(m => m.Words == 1).ToList();
    public IReadOnlyList<MissingTerm> Longer => Missing.Where(m => m.Words > 1).ToList();
}

/// <summary>
/// Finds the terms that texts have and a termbase lacks, by vocabula's extraction (<see cref="CandidateExtractor"/>):
/// for one document in <see cref="DocumentCheck"/>, and for a collection of texts in <see cref="TermbaseCheck"/>, which
/// also has translations suggested by vocabula's pairing (<see cref="TermPairing"/>).  Both are statistics: nothing here
/// judges whether a candidate is a term or a suggestion its translation.
/// <para>
/// Extraction counts over all the texts, so a collection's segments are kept until they have all been read.
/// </para>
/// </summary>
internal sealed class MissingTerms
{
    /// <summary>
    /// The most words of a term that occurs once.  Sequences of up to five words are searched all the same: one that is
    /// always inside a longer one is left out, and most of those that occur once are parts of a longer one.
    /// </summary>
    public const int MostWordsOnce = 3;

    private readonly List<SourceSegment> _segments = [];
    private readonly List<string> _texts = [];

    /// <summary>Adds a text.  Its segments have its number for a document, as two folders can each have a file of one name.</summary>
    public void Add(ReadText text)
    {
        var number = _texts.Count.ToString(CultureInfo.InvariantCulture);
        _texts.Add(text.Name);
        _segments.AddRange(text.Segments.Select(s => new SourceSegment(number, s.Location, s.Text, s.Translation, SegmentStatus.NoStatus, false)));
    }

    /// <summary>
    /// The missing terms of the texts added, with up to three suggested translations each when there is a target language.
    /// Those that occur once have none: pairing needs two segments with both.
    /// </summary>
    public MissingTermsResult Result(SearchIndex terms, CultureInfo culture, CultureInfo? target, bool once, CancellationToken cancel)
    {
        var (found, missing) = Find(_segments, terms, culture, new CandidateOptions(), cancel);
        var listed = target is null || missing.Count == 0 ? missing.Select(c => Term(c, null)).ToList()
            : TermPairing.Pair(_segments, missing, target, cancel: cancel).Select(p => Term(p.Candidate, p)).ToList();
        var rare = !once ? null : Find(_segments, terms, culture, new CandidateOptions { MinFrequency = 1 }, cancel).Missing
            .Where(c => c.Frequency == 1 && c.Words <= MostWordsOnce)
            .OrderBy(c => c.Words).ThenBy(c => c.Text, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Text, StringComparer.Ordinal)
            .Select(c => Term(c, null)).ToList();
        return new MissingTermsResult(found, found - missing.Count, listed, rare);
    }

    private MissingTerm Term(TermCandidate candidate, CandidatePairing? pairing) =>
        Of(candidate, _segments, document => _texts[int.Parse(document, CultureInfo.InvariantCulture)]) with
        {
            Translated = pairing?.PairedSegments.Count ?? 0,
            Suggested = pairing?.Suggestions.Select(s => new SuggestedTranslation(s.Text, s.Cooccurrences)).ToList() ?? [],
        };

    /// <summary>
    /// The candidates in the segments that no term of the index covers (<see cref="CandidateExtractor.MarkKnown"/>: the
    /// candidate folded, or its words in another form in the same order), most occurrences first, then segments, then
    /// C-value; and how many candidates there are with those that are covered.
    /// </summary>
    public static (int Found, List<TermCandidate> Missing) Find(IReadOnlyList<SourceSegment> segments, SearchIndex terms, CultureInfo culture,
        CandidateOptions options, CancellationToken cancel)
    {
        var found = CandidateExtractor.Extract(segments, culture, options, cancel);
        CandidateExtractor.MarkKnown(found, terms);
        return (found.Count, found.Where(c => c.Known is null)
            .OrderByDescending(c => c.Frequency).ThenByDescending(c => c.Segments).ThenByDescending(c => c.CValue).ThenBy(c => c.Text, StringComparer.Ordinal).ToList());
    }

    /// <summary>A candidate as the results have it, with its first segment.</summary>
    public static MissingTerm Of(TermCandidate candidate, IReadOnlyList<SourceSegment> segments, Func<string, string> text)
    {
        var sample = segments[candidate.Occurrences.Min(o => o.Segment)];
        return new MissingTerm(candidate.Text, candidate.Forms.Select(f => f.Form).ToList(), candidate.Frequency, candidate.Segments, candidate.Documents,
            text(sample.Document), sample.Location, sample.Source) { Words = candidate.Words, SampleTranslation = sample.Target };
    }
}
