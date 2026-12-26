using System.Text.Json.Nodes;
using Vocabula.Terminology.Search.Stemming;

namespace VocabulaLab.Checks;

/// <summary>A condition's wrong entries as its record has them: its name, the share in per cent, the entry each one's terms are from, and the entries that are wrong in each run, by its number.</summary>
internal sealed record WrongEntries(string Condition, int Share, IReadOnlyDictionary<int, int> From, IReadOnlyDictionary<int, IReadOnlySet<int>> Runs)
{
    /// <summary>From a condition in <c>run.json</c>; null for one without wrong entries.</summary>
    public static WrongEntries? Of(string name, JsonNode? condition) => condition?["wrong"] is not { } wrong ? null : new(name, wrong["share"]!.GetValue<int>(),
        wrong["given"]!.AsArray().ToDictionary(g => g!["entry"]!.GetValue<int>(), g => g!["from"]!.GetValue<int>()),
        wrong["runs"]!.AsArray().ToDictionary(r => r!["run"]!.GetValue<int>(), r => (IReadOnlySet<int>)r!["entries"]!.AsArray().Select(e => e!.GetValue<int>()).ToHashSet()));
}

/// <summary>
/// A place where a wrong entry still has its right term, in the condition that was sent the wrong ones: the entry, its
/// source terms, the segment, in how many runs, the forms found, whether each is an inflected one, which can be another
/// word that has the same stem ("drucken" for "Drucker"), and the texts of one of the runs.
/// </summary>
public sealed record RightPlace(int Entry, IReadOnlyList<string> SourceTerms, string Location, int Runs, IReadOnlyList<string> Found, bool Inflected, string Source, string Target);

/// <summary>
/// What the wrong entries of a condition did (#95), over the runs: how many a run has and how many different ones there
/// are, how many places they have in a run, the segments they are in that are translated on both sides, and the share of
/// those with the entry's own preferred term (<paramref name="Right"/>) and with a preferred term of the entry whose terms
/// were sent (<paramref name="Wrong"/>); and for the entries that aren't wrong in a run the share with the preferred term
/// (<paramref name="Others"/>), how many entries that is, and how many of them changed.
/// <para>
/// The side that wasn't sent the wrong terms has those that turn up by themselves.  A place can have both terms, or neither.
/// </para>
/// </summary>
public sealed record WrongUse(string Condition, int InRun, int Entries, Spread Places, FigureAcrossRuns Right, FigureAcrossRuns Wrong,
    FigureAcrossRuns Others, int OtherEntries, int OthersChanged)
{
    /// <summary>Of two conditions with wrong entries, whether the other one has some of them wrong too.</summary>
    public bool InBoth { get; init; }

    /// <summary>The places where a wrong entry still has its right term, those found only inflected first, then those in the most runs.</summary>
    public IReadOnlyList<RightPlace> StillRight { get; init; } = [];

    /// <summary>From the runs compared; <paramref name="baseline"/> when the condition with the wrong entries is the first of the two.</summary>
    internal static WrongUse Of(WrongEntries wrong, IReadOnlyList<(int Run, CompareResult Result)> runs, bool baseline)
    {
        var each = runs.Select(r => new OneRun(wrong, wrong.Runs[r.Run], r.Result)).ToList();
        FigureAcrossRuns Figure(string name, Func<OneRun, bool, double?> share) => new(name, Spread.Of(each.Select(r => share(r, true))),
            Spread.Of(each.Select(r => share(r, false))), Spread.Of(each.Select(r => share(r, false) - share(r, true))));

        var others = each.SelectMany(r => r.Others).GroupBy(f => f.Entry).Select(g => g.Count(f => f.Second.Rank == 3) - g.Count(f => f.First.Rank == 3)).ToList();
        return new WrongUse(wrong.Condition, wrong.Runs[runs[0].Run].Count, runs.SelectMany(r => wrong.Runs[r.Run]).Distinct().Count(),
            Spread.Of(each.Select(r => (double?)r.Wrong.Count))!,
            Figure("Right term", (r, first) => r.Share(r.Wrong, first, r.HasPreferred)), Figure("Wrong term", (r, first) => r.Share(r.Wrong, first, r.HasGiven)),
            Figure("Other entries", (r, first) => r.Share(r.Others, first, r.HasPreferred)), others.Count, others.Count(net => net != 0))
        {
            StillRight = RightPlaces(each, baseline),
        };
    }

    private static List<RightPlace> RightPlaces(IReadOnlyList<OneRun> runs, bool baseline) => runs
        .SelectMany(r => r.Wrong.Where(f => r.HasPreferred(f, baseline)).Select(f => (Run: r, Finding: f, Side: baseline ? f.First : f.Second)))
        .GroupBy(x => (x.Finding.FirstLocation, x.Finding.Entry)).Select(g =>
        {
            var one = g.First();
            return (Segment: one.Run.Place(one.Finding), Place: new RightPlace(g.Key.Entry, one.Run.SourceTerms(g.Key.Entry), g.Key.FirstLocation, g.Count(),
                g.Select(x => x.Run.Form(x.Side)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), g.All(x => x.Side.Outcome == TermOutcome.Inflected),
                one.Finding.Source, one.Side.Target!));
        })
        .OrderByDescending(x => x.Place.Inflected).ThenByDescending(x => x.Place.Runs).ThenBy(x => x.Segment).ThenBy(x => x.Place.Entry).Select(x => x.Place).ToList();

    /// <summary>One run's places translated on both sides, those of its wrong entries and the others.</summary>
    private sealed class OneRun
    {
        private readonly WrongEntries _entries;
        private readonly CompareResult _result;
        private readonly HashSet<(string Location, int Entry)> _first, _second;

        public OneRun(WrongEntries entries, IReadOnlySet<int> wrong, CompareResult result)
        {
            (_entries, _result) = (entries, result);
            var both = result.TranslatedOnBoth().ToLookup(f => wrong.Contains(f.Entry));
            (Wrong, Others) = (both[true].ToList(), both[false].ToList());
            // The entry the terms are from isn't in the segment, so its term there is an added one, or an extra one of an entry that shares it.
            HashSet<(string, int)> Places(Func<ComparedPlace, AddedPlace?> side) =>
                result.Added.Where(p => side(p) is not null).SelectMany(p => p.Term.Entries.Select(e => (p.Pair.FirstLocation, e))).ToHashSet();
            (_first, _second) = (Places(p => p.First), Places(p => p.Second));
        }

        public List<CompareFinding> Wrong { get; }
        public List<CompareFinding> Others { get; }

        public double? Share(List<CompareFinding> places, bool first, Func<CompareFinding, bool, bool> has) =>
            places.Count == 0 ? null : (double)places.Count(f => has(f, first)) / places.Count;

        /// <summary>Where the segment of a place is in the text, to put them in order.</summary>
        public int Place(CompareFinding f) => _result.Pairs.Index().First(p => p.Item.FirstLocation == f.FirstLocation).Index;

        public IReadOnlyList<string> SourceTerms(int entry) => _result.Entries.First(e => e.Entry == entry).SourceTerms;

        /// <summary>The words of a side's target that its preferred term was found as.</summary>
        public string Form(CompareSide side) => DocumentCheck.FormOf(side.Found!, side.Target!, _result.TargetCulture, Stemmers.For(_result.TargetCulture)) ?? side.Found!;

        public bool HasPreferred(CompareFinding f, bool first) => (first ? f.First : f.Second).Rank == 3;
        public bool HasGiven(CompareFinding f, bool first) => (first ? _first : _second).Contains((f.FirstLocation, _entries.From[f.Entry]));
    }
}
