using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// A penalty difference over segments: the segments and their source words, each translation's penalty (each segment's
/// the mean of its reviewers and runs), the mean difference per segment (second minus first) with its 95% bootstrap
/// interval, the segments better, worse and the same for the second, and the exact sign test.
/// </summary>
public sealed record PenaltyFigure(int Segments, int Words, double FirstPenalty, double SecondPenalty, double Mean, (double Low, double High)? Interval,
    int Better, int Worse, int Same, double? P);

/// <summary>A row of the combined review (overall, a text, a run or a reviewer): the figures over all errors, and without the terminology errors.</summary>
public sealed record CombinedFigure(string Name, PenaltyFigure All, PenaltyFigure WithoutTerminology);

/// <summary>
/// How far two reviewers of one comparison agree over the segments both classified: the segments with the same verdict
/// (better, worse or the same for the second translation), those where both saw a difference and those of them in the
/// same direction, Cohen's kappa of the verdicts (null when chance alone gives full agreement), and the segments whose
/// two translations are identical, where the verdicts can't differ.
/// </summary>
public sealed record Agreement(string Comparison, string First, string Second, int Segments, int SameVerdict, int BothDiffer, int SameDirection, double? Kappa, int Identical);

/// <summary>One comparison's reviewed workbooks: its translations, its reviewers (their files), its segments and those every reviewer classified.</summary>
public sealed record ReviewedComparison(string Name, string FirstLabel, string First, string SecondLabel, string Second, string Termbase,
    IReadOnlyList<string> Reviewers, int Segments, int Scored);

/// <summary>A text: the comparisons that share most of their source segments (its runs), and how it begins.</summary>
public sealed record ReviewedText(string Name, string Begins, IReadOnlyList<ReviewedComparison> Runs);

/// <summary>Several blind comparison workbooks put together.</summary>
public sealed record CombinedReviewResult(
    string SourceLanguage,
    string TargetLanguage,
    string FirstLabel,
    string SecondLabel,
    IReadOnlyList<ReviewedText> Texts,
    IReadOnlyList<CombinedFigure> Figures,
    IReadOnlyList<Agreement> Agreements,
    IReadOnlyList<string> LeftOut,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<(string Name, double Weight)> Severities)
{
    /// <summary>The difference over all errors without each termbase entry's segments: overall, and for each text where there are several (#78).</summary>
    public IReadOnlyList<(string Name, EntryDependence Figure)> ByEntry { get; init; } = [];

    /// <summary>Where the entries come from, for workbooks written before the Key sheet had them, and the comparisons whose entries can't be read.</summary>
    public IReadOnlyList<string> EntryNotes { get; init; } = [];
}

/// <summary>
/// Puts several filled-in blind comparison workbooks together (<see cref="CompareReview"/> reads each): workbooks of the
/// same two translations are reviewers of one comparison, and comparisons that share most of their source segments are
/// runs of one text.  A segment's figures are the mean of its reviewers and then of its runs, as neither is independent
/// of the others, and the interval resamples the segments within each text.
/// </summary>
public static class CombinedReview
{
    private const string Terminology = "Terminology";

    /// <summary>A segment's penalties in one comparison or text; the key tells a repeated source sentence's places apart.</summary>
    private sealed record Scores((string Source, int Occurrence) Key, int Words, double First, double Second, IReadOnlyList<ReviewedEntry> Entries)
    {
        public double Difference => Second - First;
    }

    /// <summary>One comparison: its workbooks, each with its reviewer's name, and the numbers of the segments all of them classified.</summary>
    private sealed record Comparison(List<(string Reviewer, CompareReviewResult Review)> Books, HashSet<string> Common, List<(string Segment, (string Source, int Occurrence) Key)> Keys)
    {
        public CompareReviewResult Head => Books[0].Review;

        /// <summary>The first workbook whose entries can be read: every reviewer's copy has the same.</summary>
        public CompareReviewResult? WithEntries => Books.Select(b => b.Review).FirstOrDefault(r => r.EntriesDiffer.Count == 0);
    }

    public static CombinedReviewResult Run(IReadOnlyList<string> workbooks)
    {
        if (workbooks.Count == 0) throw new CheckException("Give the full paths of the filled-in review workbooks compare_translations wrote.");
        var paths = workbooks.Select(Path.GetFullPath).ToList();
        if (paths.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new CheckException($"{twice.Key} is given twice: give each workbook once.");

        var names = paths.Select(Path.GetFileName).ToList();
        var books = paths.Select((p, i) => (Reviewer: names.Count(n => string.Equals(n, names[i], StringComparison.OrdinalIgnoreCase)) > 1 ? p : names[i]!, Review: Read(p))).ToList();
        var head = books[0];
        foreach (var b in books.Skip(1)) RefuseDifferent(head, b);

        var comparisons = Comparisons(books);
        RefuseOtherConditions(books);
        var texts = Texts(comparisons);
        var labels = (First: head.Review.First.Label, Second: head.Review.Second.Label);
        var warnings = new List<string>();
        if (books.Any(b => (b.Review.First.Label, b.Review.Second.Label) != labels))
        {
            warnings.Add("The workbooks don't all call their translations the same: check below that the first is the baseline in every comparison.");
            labels = ("first", "second");
        }

        var described = new List<ReviewedText>();
        var figures = new List<CombinedFigure>();
        var agreements = new List<Agreement>();
        for (var t = 0; t < texts.Count; t++)
        {
            var textName = texts.Count == 1 ? "The text" : $"Text {t + 1}";
            if (texts.Count > 1) figures.Add(Figure(textName, [texts[t]]));
            var runs = new List<ReviewedComparison>();
            for (var c = 0; c < texts[t].Count; c++)
            {
                var run = texts[t][c];
                var name = texts[t].Count == 1 ? textName : $"{textName}, run {c + 1}";
                if (texts[t].Count > 1) figures.Add(Figure(name, [[run]]));
                if (run.Books.Count > 1)
                    figures.AddRange(run.Books.Select(b => Figure($"{name}, {b.Reviewer}", [[run with { Books = [b] }]])));
                for (var i = 0; i < run.Books.Count; i++)
                    for (var j = i + 1; j < run.Books.Count; j++)
                        agreements.Add(Agree(name, run, run.Books[i], run.Books[j]));
                var r = run.Head;
                runs.Add(new ReviewedComparison(name, r.First.Label, r.First.File, r.Second.Label, r.Second.File, r.Termbase,
                    run.Books.Select(b => b.Reviewer).ToList(), run.Keys.Count, run.Common.Count));
            }
            described.Add(new ReviewedText(textName, texts[t][0].Keys[0].Key.Source, runs));
        }
        figures.Insert(0, Figure("Overall", texts));

        return new CombinedReviewResult(head.Review.SourceLanguage, head.Review.TargetLanguage, labels.First, labels.Second, described, figures, agreements,
            books.SelectMany(b => b.Review.Unclassified.Select(u => $"{b.Reviewer}: {u}")).ToList(), warnings, head.Review.Severities)
        {
            ByEntry = ByEntry(texts, described),
            EntryNotes = EntryNotes(texts, described),
        };
    }

    /// <summary>The figures without each entry, overall and for each of several texts; a text whose entries can't be read has none of its own.</summary>
    private static List<(string Name, EntryDependence Figure)> ByEntry(List<List<Comparison>> texts, List<ReviewedText> described)
    {
        static bool Known(List<Comparison> text) => text.Any(c => c.WithEntries is not null);
        static EntryDependence Of(IEnumerable<List<Comparison>> texts) => EntryDependence.Of(PerText(texts, terminology: true)
            .Select(t => (IReadOnlyList<(double, IReadOnlyList<ReviewedEntry>)>)t.Select(s => (s.Difference, s.Entries)).ToList()).ToList())!;
        var figures = new List<(string, EntryDependence)>();
        if (texts.Any(Known)) figures.Add(("Overall", Of(texts)));
        if (texts.Count > 1) figures.AddRange(texts.Zip(described).Where(t => Known(t.First)).Select(t => (t.Second.Name, Of([t.First]))));
        return figures;
    }

    private static List<string> EntryNotes(List<List<Comparison>> texts, List<ReviewedText> described)
    {
        var notes = new List<string>();
        var older = texts.SelectMany(t => t).SelectMany(c => c.Books).Where(b => b.Review.EntriesFromTerms && b.Review.EntriesDiffer.Count == 0).Select(b => b.Reviewer).ToList();
        if (older.Count > 0)
            notes.Add($"Workbooks from an earlier version, whose entries are read from the {CompareWorkbook.TermsColumn} column, which a reviewer may have changed: {string.Join(", ", older)}.");
        foreach (var (run, name) in texts.Zip(described).SelectMany(t => t.First.Zip(t.Second.Runs, (c, r) => (c, r.Name))).Where(r => r.c.WithEntries is null))
            notes.Add($"{name}: {CompareWorkbook.EntriesUnread(run.Head.EntriesDiffer)}  Its segments count as having no terms, except where another run has them.");
        return notes;
    }

    private static CompareReviewResult Read(string path)
    {
        var name = Path.GetFileName(path);
        if (File.Exists(path) && !ReviewSummary.IsComparison(path))
            throw new CheckException($"{name} isn't a blind comparison workbook: give the .xlsx files compare_translations wrote.  summarise_review takes the after check's and sample_term_check's, one at a time.");
        var r = CompareReview.Run(path);
        if (r.Scored == 0) throw new CheckException($"{name} has no segment fully classified: leave it out, or have it reviewed first.");
        if (r.Reviewed.Any(s => s.Scored && s.Source.Length == 0))
            throw new CheckException($"{name} has lost its source texts, which show which workbooks belong together: use the workbook as compare_translations wrote it.");
        return r;
    }

    private static void RefuseDifferent((string Reviewer, CompareReviewResult Review) a, (string Reviewer, CompareReviewResult Review) b)
    {
        if (!SameLanguage(a.Review.SourceLanguage, b.Review.SourceLanguage) || !SameLanguage(a.Review.TargetLanguage, b.Review.TargetLanguage))
            throw new CheckException($"{a.Reviewer} is {a.Review.SourceLanguage} to {a.Review.TargetLanguage} and {b.Reviewer} is {b.Review.SourceLanguage} to {b.Review.TargetLanguage}: combine reviews of the same languages.");
        if (!a.Review.Severities.OrderBy(s => s.Name, StringComparer.Ordinal).SequenceEqual(b.Review.Severities.OrderBy(s => s.Name, StringComparer.Ordinal)))
            throw new CheckException($"{a.Reviewer} and {b.Reviewer} have different severity weights on their {ReviewWorkbook.SettingsSheet} sheets: their penalties can't be put together.  Use the same weights in every workbook.");
    }

    /// <summary>
    /// Refuses reviews of different conditions of a translation run (#91), as one figure over them would be of neither.
    /// The run's file names show the conditions; a file with another name isn't known to differ.
    /// </summary>
    private static void RefuseOtherConditions(List<(string Reviewer, CompareReviewResult Review)> books)
    {
        var known = books.Select(b => (b.Reviewer, First: TranslationRun.ConditionOf(b.Review.First.File), Second: TranslationRun.ConditionOf(b.Review.Second.File)))
            .Where(b => b.First is not null && b.Second is not null).ToList();
        static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (known.FirstOrDefault(b => !Same(b.First, known[0].First) || !Same(b.Second, known[0].Second)) is { Reviewer: not null } other)
            throw new CheckException($"{known[0].Reviewer} compares '{known[0].Second}' with '{known[0].First}' and {other.Reviewer} compares '{other.Second}' with '{other.First}': combine reviews of the same two conditions, the same one first.");
    }

    /// <summary>Two languages as the workbook has them, German (DE-DE): the same language, whatever the region.</summary>
    private static bool SameLanguage(string a, string b)
    {
        static string Code(string s) => s.LastIndexOf('(') is var i and >= 0 ? s[(i + 1)..].TrimEnd(')') : s;
        return a == b || (DocumentCheck.CultureOf(Code(a)) is { } x && DocumentCheck.CultureOf(Code(b)) is { } y && DocumentCheck.SameLanguage(x, y));
    }

    /// <summary>The workbooks by the two translations they name, in the order given.</summary>
    private static List<Comparison> Comparisons(List<(string Reviewer, CompareReviewResult Review)> books)
    {
        static string File(ReviewSide s) => s.File.Replace('\\', '/').ToUpperInvariant();
        var groups = new List<List<(string Reviewer, CompareReviewResult Review)>>();
        foreach (var b in books)
        {
            if (books.FirstOrDefault(o => File(o.Review.First) == File(b.Review.Second) && File(o.Review.Second) == File(b.Review.First)
                    && File(o.Review.First) != File(o.Review.Second)) is { Review: not null } reversed)
                throw new CheckException($"{reversed.Reviewer} and {b.Reviewer} compare the same two translations the other way round: compare them again with the same one first.");
            var group = groups.FirstOrDefault(g => File(g[0].Review.First) == File(b.Review.First) && File(g[0].Review.Second) == File(b.Review.Second));
            if (group is null) { groups.Add([b]); continue; }
            if (Differs(group[0].Review, b.Review) is { } where)
                throw new CheckException($"{group[0].Reviewer} and {b.Reviewer} name the same two translations but differ in {where}: give each reviewer a copy of one workbook, and don't change its texts.");
            group.Add(b);
        }

        return groups.Select(g =>
        {
            var common = g[0].Review.Reviewed.Where(s => g.All(b => b.Review.Reviewed.Any(x => x.Segment == s.Segment && x.Scored))).Select(s => s.Segment).ToHashSet();
            if (common.Count == 0)
                throw new CheckException($"No segment is classified in all of {string.Join(", ", g.Select(b => b.Reviewer))}, the reviews of one comparison: leave one out, or have it finished.");
            // A row a person deleted has no text here: another reviewer's copy may have it.
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var keys = g[0].Review.Reviewed.Select(s =>
            {
                var source = g.Select(b => b.Review.Reviewed.First(x => x.Segment == s.Segment).Source).FirstOrDefault(x => x.Length > 0) ?? "";
                return (s.Segment, (source, seen[source] = seen.GetValueOrDefault(source) + 1));
            }).ToList();
            return new Comparison(g, common, keys);
        }).ToList();
    }

    /// <summary>Where two workbooks of one comparison differ in their texts, or null; a missing row isn't a difference.</summary>
    private static string? Differs(CompareReviewResult a, CompareReviewResult b)
    {
        if (!a.Reviewed.Select(s => s.Segment).SequenceEqual(b.Reviewed.Select(s => s.Segment))) return "their segments";
        static bool Same(string x, string y) => x.Length == 0 || y.Length == 0 || x == y;
        var at = a.Reviewed.Zip(b.Reviewed).FirstOrDefault(p => !Same(p.First.Source, p.Second.Source) || !Same(p.First.FirstTarget, p.Second.FirstTarget) || !Same(p.First.SecondTarget, p.Second.SecondTarget));
        return at.First is null ? null : $"segment {at.First.Segment}";
    }

    /// <summary>The comparisons by text: those sharing more than half of the source segments of the one with fewer are runs of one.</summary>
    private static List<List<Comparison>> Texts(List<Comparison> comparisons)
    {
        static HashSet<string> Sources(Comparison c) => c.Keys.Select(k => k.Key.Source).Where(s => s.Length > 0).ToHashSet(StringComparer.Ordinal);
        var texts = new List<List<Comparison>>();
        foreach (var c in comparisons)
        {
            var mine = Sources(c);
            var text = texts.FirstOrDefault(t => t.Any(o => Sources(o) is var other && 2 * other.Count(mine.Contains) > Math.Min(mine.Count, other.Count)));
            if (text is null) texts.Add([c]); else text.Add(c);
        }
        return texts;
    }

    private static CombinedFigure Figure(string name, IReadOnlyList<IReadOnlyList<Comparison>> texts) =>
        new(name, Penalty(texts, terminology: true), Penalty(texts, terminology: false));

    private static PenaltyFigure Penalty(IReadOnlyList<IReadOnlyList<Comparison>> texts, bool terminology)
    {
        var scores = PerText(texts, terminology);
        var all = scores.SelectMany(s => s).ToList();
        var (better, worse) = (all.Count(s => Verdict(s.Difference) < 0), all.Count(s => Verdict(s.Difference) > 0));
        return new PenaltyFigure(all.Count, all.Sum(s => s.Words), all.Sum(s => s.First), all.Sum(s => s.Second), all.Average(s => s.Difference),
            CompareReview.BootstrapWithin(scores.Select(s => (IReadOnlyList<double>)s.Select(x => x.Difference).ToList()).ToList()),
            better, worse, all.Count - better - worse, CompareReview.SignTest(better, worse));
    }

    /// <summary>Each text's segments once, averaged over the runs they are scored in, in the order they first come; a segment's entries are those of all its runs.</summary>
    private static List<List<Scores>> PerText(IEnumerable<IReadOnlyList<Comparison>> texts, bool terminology) =>
        texts.Select(runs => runs.SelectMany(r => PerSegment(r, terminology)).GroupBy(s => s.Key)
            .Select(g => new Scores(g.Key, g.First().Words, g.Average(s => s.First), g.Average(s => s.Second), g.SelectMany(s => s.Entries).ToList())).ToList()).ToList();

    /// <summary>A comparison's segments that all its reviewers classified, each with the mean of the reviewers' penalties.</summary>
    private static IEnumerable<Scores> PerSegment(Comparison c, bool terminology)
    {
        double Sum(IReadOnlyList<ReviewedError> errors) => errors.Where(e => terminology || CompareReview.Dimension(e.Category) != Terminology).Sum(e => e.Weight);
        foreach (var (segment, key) in c.Keys.Where(k => c.Common.Contains(k.Segment)))
        {
            var reviews = c.Books.Select(b => b.Review.Reviewed.First(s => s.Segment == segment)).ToList();
            yield return new Scores(key, reviews[0].Words, reviews.Average(r => Sum(r.First)), reviews.Average(r => Sum(r.Second)),
                c.WithEntries?.Reviewed.First(s => s.Segment == segment).Entries ?? []);
        }
    }

    /// <summary>−1 when the second translation is better, 1 when worse, 0 the same; a mean's rounding isn't a difference.</summary>
    private static int Verdict(double difference) => Math.Abs(difference) < 1e-9 ? 0 : Math.Sign(difference);

    private static Agreement Agree(string name, Comparison run, (string Reviewer, CompareReviewResult Review) a, (string Reviewer, CompareReviewResult Review) b)
    {
        List<int> Verdicts((string, CompareReviewResult) book) => PerSegment(run with { Books = [book] }, terminology: true).Select(s => Verdict(s.Difference)).ToList();
        var pairs = Verdicts(a).Zip(Verdicts(b)).ToList();
        var both = pairs.Where(p => p.First != 0 && p.Second != 0).ToList();
        return new Agreement(name, a.Reviewer, b.Reviewer, pairs.Count, pairs.Count(p => p.First == p.Second), both.Count, both.Count(p => p.First == p.Second),
            Kappa(pairs), a.Review.Reviewed.Count(s => s.Identical && run.Common.Contains(s.Segment)));
    }

    /// <summary>
    /// Cohen's kappa: the agreement beyond what the two reviewers' own shares of each verdict would give by chance, as a
    /// part of the most there could be.  1 is full agreement and 0 no more than chance; null without pairs, or when both
    /// gave every segment the same one verdict.
    /// </summary>
    public static double? Kappa(IReadOnlyList<(int First, int Second)> pairs)
    {
        if (pairs.Count == 0) return null;
        double n = pairs.Count;
        var observed = pairs.Count(p => p.First == p.Second) / n;
        var chance = pairs.Select(p => p.First).Distinct().Sum(v => pairs.Count(p => p.First == v) / n * (pairs.Count(p => p.Second == v) / n));
        return chance >= 1 ? null : (observed - chance) / (1 - chance);
    }
}
