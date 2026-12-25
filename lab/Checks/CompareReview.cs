using System.Globalization;
using DocumentFormat.OpenXml.Packaging;

namespace VocabulaLab.Checks;

/// <summary>One translation's reviewed errors over the scored segments, by category and severity ("Not an error" left out).</summary>
public sealed record ReviewSide(string Label, string File, IReadOnlyList<ReviewCount> Counts)
{
    public int Errors => Counts.Sum(c => c.Findings);
    public double Penalty => Counts.Sum(c => c.Penalty);
    public int Count(string severity) => Counts.Where(c => string.Equals(c.Severity, severity, StringComparison.OrdinalIgnoreCase)).Sum(c => c.Findings);
}

/// <summary>A dimension's errors and penalty on each side (the dimension is a category's text before its colon).</summary>
public sealed record DimensionChange(string Dimension, int FirstErrors, int SecondErrors, double FirstPenalty, double SecondPenalty);

/// <summary>An error a reviewer marked in one version of a segment, with its severity's weight.</summary>
public sealed record ReviewedError(string Category, string Severity, double Weight);

/// <summary>
/// A segment of a blind comparison workbook, unblinded: its number, texts and source words, whether both translations
/// are the same, and each translation's errors; not scored (and without errors) while a row is still to classify.
/// </summary>
public sealed record ReviewedSegment(string Segment, string Source, string FirstTarget, string SecondTarget, int Words, bool Identical, bool Scored,
    IReadOnlyList<ReviewedError> First, IReadOnlyList<ReviewedError> Second)
{
    /// <summary>The termbase entries in the segment; none when the workbook's can't be read (<see cref="CompareReviewResult.EntriesDiffer"/>).</summary>
    public IReadOnlyList<ReviewedEntry> Entries { get; init; } = [];

    public double Difference => Second.Sum(e => e.Weight) - First.Sum(e => e.Weight);
}

/// <summary>
/// A filled-in blind comparison workbook, unblinded and scored the MQM way for each translation over the segments whose
/// rows are all classified, with the paired difference (second minus first) per segment: segments better, worse and the
/// same for the second, the mean penalty difference with a 95% bootstrap confidence interval, and an exact sign test.
/// </summary>
public sealed record CompareReviewResult(
    string Workbook,
    string Termbase,
    string SourceLanguage,
    string TargetLanguage,
    int Segments,
    int Scored,
    int Words,
    ReviewSide First,
    ReviewSide Second,
    int Better,
    int Worse,
    int Same,
    double? MeanDifference,
    (double Low, double High)? Interval,
    double? SignTest,
    IReadOnlyList<DimensionChange> Dimensions,
    IReadOnlyList<string> Unclassified,
    int TermPairs,
    int PreferredFirst,
    int PreferredSecond,
    IReadOnlyList<(string Name, double Weight)> Severities,
    double? PassThreshold)
{
    /// <summary>Every segment of the workbook, in its order: what <see cref="CombinedReview"/> puts together.</summary>
    public IReadOnlyList<ReviewedSegment> Reviewed { get; init; } = [];

    /// <summary>The entries come from the Review sheet's terms, as the workbook was written before its Key sheet had them (#78).</summary>
    public bool EntriesFromTerms { get; init; }

    /// <summary>The scored segments whose terms on the Review sheet aren't as many as the Key sheet counts, or not the same for A and B: with any, no entries are read.</summary>
    public IReadOnlyList<string> EntriesDiffer { get; init; } = [];

    private EntryDependence? _byEntry;

    /// <summary>The difference without each entry's segments, worked out when first asked for; null with nothing scored, or when the entries can't be read.</summary>
    public EntryDependence? ByEntry() => EntriesDiffer.Count > 0 ? null
        : _byEntry ??= EntryDependence.Of([Reviewed.Where(s => s.Scored).Select(s => (s.Difference, s.Entries)).ToList()]);

    public double? PerThousand(ReviewSide side) => Words > 0 ? side.Penalty * 1000 / Words : null;
    public double? Score(ReviewSide side) => Words > 0 ? 100 * (1 - side.Penalty / Words) : null;

    /// <summary>Null without a threshold or a score.</summary>
    public bool? Passed(ReviewSide side) => PassThreshold is { } t && Score(side) is { } s ? s >= t : null;

    /// <summary>Each side's share of term pairs with the preferred term, over every compared segment; null without terms.</summary>
    public double? PreferredShare(bool first) => TermPairs == 0 ? null : (double)(first ? PreferredFirst : PreferredSecond) / TermPairs;
}

/// <summary>Reads the blind comparison workbook (<see cref="CompareWorkbook"/>) a person has filled in, unblinds it with its Key sheet and scores it.</summary>
public static class CompareReview
{
    public const int Resamples = 10_000, BootstrapSeed = 1;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static CompareReviewResult Run(string workbook, double? passThreshold = null)
    {
        ReviewSummary.Check(workbook, passThreshold);
        return ReviewSummary.Open(workbook, book => Read(workbook, book, passThreshold));
    }

    /// <summary>A reviewed row: its segment and version, and its errors, or why it is still to classify.</summary>
    private sealed record ReviewedRow(int Row, string Segment, string Version, string Source, string Target, string Terms, List<(string Category, string Severity, double Weight)> Errors, bool Classified);

    private static CompareReviewResult Read(string workbook, WorkbookPart book, double? passThreshold)
    {
        var settings = ReviewSummary.Sheet(book, ReviewWorkbook.SettingsSheet);
        if (settings is null || settings.Get(1, 0) != CompareWorkbook.Marker) throw ReviewSummary.NotReview(workbook);
        var review = ReviewSummary.Sheet(book, ReviewWorkbook.ReviewSheet) ?? throw Lost(workbook, $"its {ReviewWorkbook.ReviewSheet} sheet");
        var key = ReviewSummary.Sheet(book, CompareWorkbook.KeySheet) ?? throw Lost(workbook, $"its {CompareWorkbook.KeySheet} sheet");
        var (categories, severities) = ReviewSummary.Lists(settings, workbook);

        // The key: which translation is A in each segment, its words and term outcomes.
        string Label(string label, int column) => key.Find(label) is { } r ? key.Get(r, column) : "";
        var header = key.Find("Segment") ?? throw Lost(workbook, "the table on its Key sheet");
        var keys = new Dictionary<string, (string A, int Words, int Terms, int PreferredFirst, int PreferredSecond)>(StringComparer.Ordinal);
        var entriesColumn = Array.IndexOf(CompareWorkbook.KeyColumns, CompareWorkbook.EntriesColumn);
        var entryNumbers = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var r = header + 1; key.Get(r, 0).Length > 0; r++)
        {
            keys[key.Get(r, 0)] = (key.Get(r, 1), Int(key.Get(r, 4)), Int(key.Get(r, 5)), Int(key.Get(r, 6)), Int(key.Get(r, 7)));
            entryNumbers[key.Get(r, 0)] = key.Get(r, entriesColumn);
        }

        // The entries in each segment: by number from the key, or in a workbook written before the key had them, by the
        // terms on the Review sheet, when both versions still have the same ones and as many as the key counts.
        string Setting(string label) => settings.Find(label) is { } row ? settings.Get(row, 1) : "";
        var termbase = Setting("Termbase");
        var fromTerms = key.Get(header, entriesColumn) != CompareWorkbook.EntriesColumn;
        var entryTerms = ReviewSummary.List(key, CompareWorkbook.EntryLabel).ToDictionary(r => key.Get(r, 0), r => key.Get(r, 1));
        static string[] Split(string cell) => cell.Split(CompareWorkbook.Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<ReviewedEntry> Entries(string segment, string terms) => fromTerms
            ? Split(terms).Select(t => new ReviewedEntry(termbase, null, t)).ToList()
            : Split(entryNumbers[segment]).Select(n => new ReviewedEntry(termbase, Int(n), entryTerms.GetValueOrDefault(n, ""))).ToList();
        var differ = new List<string>();

        int Column(string name) => review.Header(name) ?? throw Lost(workbook, $"the '{name}' column on its {ReviewWorkbook.ReviewSheet} sheet");
        var (segmentColumn, versionColumn) = (Column("Segment"), Column("Version"));
        var slots = Enumerable.Range(1, CompareWorkbook.Slots).Select(i => (Column($"Category {i}"), Column($"Severity {i}"))).ToList();

        // Only combining several workbooks needs the texts, so a workbook without them is still scored.
        var (sourceColumn, targetColumn, termsColumn) = (review.Header("Source"), review.Header("Target"), review.Header(CompareWorkbook.TermsColumn));
        string TextOf(int row, int? column) => column is { } c ? review.Get(row, c) : "";

        var rows = new List<ReviewedRow>();
        foreach (var r in review.Rows.Where(r => r > 1).Order())
        {
            var segment = review.Get(r, segmentColumn);
            if (segment.Length == 0) continue;
            var errors = new List<(string, string, double)>();
            var any = false;
            var complete = true;
            foreach (var (categoryColumn, severityColumn) in slots)
            {
                var c = ReviewSummary.Match(review.Get(r, categoryColumn), categories, r, "category", ReviewWorkbook.CategoriesLabel);
                var s = ReviewSummary.Match(review.Get(r, severityColumn), severities.Select(x => x.Name).ToList(), r, "severity", ReviewWorkbook.SeveritiesLabel);
                if (c is null && s is null) continue;
                any = true;
                if (string.Equals(c, ReviewWorkbook.NotAnError, StringComparison.OrdinalIgnoreCase)) continue;
                if (c is null || s is null) { complete = false; continue; }
                errors.Add((c, s, severities.First(x => x.Name == s).Weight));
            }
            rows.Add(new ReviewedRow(r, segment, review.Get(r, versionColumn), TextOf(r, sourceColumn), TextOf(r, targetColumn), TextOf(r, termsColumn), errors, any && complete));
        }

        // A segment is scored when every row it should have is there and classified.
        var first = new List<(string Category, string Severity, double Weight)>();
        var second = new List<(string Category, string Severity, double Weight)>();
        var differences = new List<double>();
        var unclassified = new List<string>();
        var reviewed = new List<ReviewedSegment>();
        var words = 0;
        foreach (var (segment, k) in keys.OrderBy(k => Int(k.Key)))
        {
            var mine = rows.Where(x => x.Segment == segment).ToList();
            var a = mine.FirstOrDefault(x => x.Version is "A" || x.Version == CompareWorkbook.Same);
            var b = k.A == CompareWorkbook.ASame ? a : mine.FirstOrDefault(x => x.Version == "B");
            var (f, s) = k.A == CompareWorkbook.ASecond ? (b, a) : (a, b);
            var scored = a is { Classified: true } && b is { Classified: true };
            reviewed.Add(new ReviewedSegment(segment, (a ?? b)?.Source ?? "", f?.Target ?? "", s?.Target ?? "", k.Words, k.A == CompareWorkbook.ASame, scored,
                scored ? Errors(f!) : [], scored ? Errors(s!) : []) { Entries = Entries(segment, (a ?? b)?.Terms ?? "") });
            if (scored && fromTerms && (a!.Terms != b!.Terms || Split(a.Terms).Length != k.Terms)) differ.Add(segment);
            if (!scored)
            {
                var open = mine.Where(x => !x.Classified).Select(x => $"row {x.Row}").ToList();
                unclassified.Add($"segment {segment} ({(open.Count > 0 ? string.Join(", ", open) : "a row is missing")})");
                continue;
            }
            first.AddRange(f!.Errors);
            second.AddRange(s!.Errors);
            differences.Add(s.Errors.Sum(e => e.Weight) - f.Errors.Sum(e => e.Weight));
            words += k.Words;
        }
        static List<ReviewedError> Errors(ReviewedRow row) => row.Errors.Select(e => new ReviewedError(e.Category, e.Severity, e.Weight)).ToList();

        ReviewSide Side(string label, List<(string Category, string Severity, double Weight)> errors) => new(Label(label, 1), Label(label, 2),
            errors.GroupBy(e => (e.Category, e.Severity))
                .OrderBy(g => categories.FindIndex(c => c == g.Key.Category)).ThenBy(g => severities.FindIndex(x => x.Name == g.Key.Severity))
                .Select(g => new ReviewCount(g.Key.Category, g.Key.Severity, g.Count(), g.Sum(e => e.Weight))).ToList());
        var firstSide = Side(CompareWorkbook.FirstLabel, first);
        var secondSide = Side(CompareWorkbook.SecondLabel, second);

        var dimensions = first.Concat(second).Select(e => Dimension(e.Category)).Distinct()
            .OrderBy(d => categories.FindIndex(c => Dimension(c) == d))
            .Select(d => new DimensionChange(d, first.Count(e => Dimension(e.Category) == d), second.Count(e => Dimension(e.Category) == d),
                first.Where(e => Dimension(e.Category) == d).Sum(e => e.Weight), second.Where(e => Dimension(e.Category) == d).Sum(e => e.Weight)))
            .ToList();

        var (better, worse) = (differences.Count(d => d < 0), differences.Count(d => d > 0));
        return new CompareReviewResult(workbook, termbase, Setting("Source language"), Setting("Target language"),
            keys.Count, differences.Count, words, firstSide, secondSide, better, worse, differences.Count - better - worse,
            differences.Count == 0 ? null : differences.Average(), Bootstrap(differences), SignTest(better, worse),
            dimensions, unclassified, keys.Values.Sum(k => k.Terms), keys.Values.Sum(k => k.PreferredFirst), keys.Values.Sum(k => k.PreferredSecond),
            severities, passThreshold)
        {
            Reviewed = differ.Count == 0 ? reviewed : reviewed.Select(s => s with { Entries = [] }).ToList(),
            EntriesFromTerms = fromTerms,
            EntriesDiffer = differ,
        };
    }

    /// <summary>A category's dimension: the text before its colon, or the whole category.</summary>
    public static string Dimension(string category) => category.IndexOf(':') is var i and > 0 ? category[..i].Trim() : category;

    /// <summary>
    /// The 95% percentile bootstrap confidence interval of the mean: <see cref="Resamples"/> resamples with replacement,
    /// a fixed seed so the same review gives the same interval.  Null without values.
    /// </summary>
    public static (double Low, double High)? Bootstrap(IReadOnlyList<double> values, int resamples = Resamples, int seed = BootstrapSeed) =>
        BootstrapWithin([values], resamples, seed);

    /// <summary>
    /// <see cref="Bootstrap"/> for the mean over several groups of values, each resampled within itself, so every
    /// resample has as many values of each group as there are.  Null without values.
    /// </summary>
    public static (double Low, double High)? BootstrapWithin(IReadOnlyList<IReadOnlyList<double>> groups, int resamples = Resamples, int seed = BootstrapSeed)
    {
        var count = groups.Sum(g => g.Count);
        if (count == 0) return null;
        var random = new Random(seed);
        var means = new double[resamples];
        for (var i = 0; i < resamples; i++)
        {
            double sum = 0;
            foreach (var values in groups)
                for (var j = 0; j < values.Count; j++) sum += values[random.Next(values.Count)];
            means[i] = sum / count;
        }
        Array.Sort(means);
        return (means[(int)Math.Floor(0.025 * (resamples - 1))], means[(int)Math.Ceiling(0.975 * (resamples - 1))]);
    }

    /// <summary>
    /// The exact two-sided sign test: the chance of a split at least as uneven as better against worse if each were
    /// equally likely (ties left out).  Null when no segment differs.
    /// </summary>
    public static double? SignTest(int better, int worse)
    {
        var n = better + worse;
        if (n == 0) return null;
        var k = Math.Min(better, worse);
        // P(X ≤ k) for X ~ Binomial(n, ½), summed in logs so a large n doesn't underflow.
        double log = n * Math.Log(0.5), sum = Math.Exp(log);
        for (var i = 1; i <= k; i++)
        {
            log += Math.Log((double)(n - i + 1) / i);
            sum += Math.Exp(log);
        }
        return Math.Min(1, 2 * sum);
    }

    private static int Int(string text) => int.TryParse(text, NumberStyles.Integer, Invariant, out var n) ? n : 0;

    private static CheckException Lost(string workbook, string what) =>
        new($"{Path.GetFileName(workbook)} has lost {what}: use the workbook as compare_translations wrote it.");
}
