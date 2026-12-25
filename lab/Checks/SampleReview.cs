using System.Globalization;
using DocumentFormat.OpenXml.Packaging;

namespace VocabulaLab.Checks;

/// <summary>
/// A sampled place with the person's answer (null when still to answer): what the check found there, and whether that
/// was wrong (<see cref="MatchingError"/>), passed a wrong term (<see cref="Miss"/>) or flagged nothing wrong
/// (<see cref="FalseAlarm"/>).
/// </summary>
public sealed record AnsweredPlace(int Number, CheckOutcome Outcome, int Entry, string Found, string Forbidden, int Times,
    string File, string Segment, string SourceTerm, string Source, string Target, TermAnswer? Answer, string Note)
{
    /// <summary>The preferred term is there, by the person's answer.</summary>
    public bool Preferred => Answer is TermAnswer.Preferred or TermAnswer.WrongForm;

    /// <summary>The translation has a term it shouldn't have, or lacks one it needs.</summary>
    public bool Wrong => Answer is TermAnswer.Deprecated or TermAnswer.Wrong;

    /// <summary>The check's result isn't what the person finds there, or the entry doesn't apply, so the source was matched wrongly.</summary>
    public bool MatchingError => Answer is { } a && (a == TermAnswer.DoesNotApply || !(Outcome switch
    {
        CheckOutcome.Used or CheckOutcome.Inflected => Preferred,
        CheckOutcome.Admitted => a == TermAnswer.Admitted,
        CheckOutcome.Forbidden => a == TermAnswer.Deprecated,
        _ => !Preferred && a is not (TermAnswer.Admitted or TermAnswer.Deprecated),
    }));

    public bool Miss => CheckSample.Passes(Outcome) && Wrong;
    public bool FalseAlarm => Answer is not null && !CheckSample.Passes(Outcome) && !Wrong;
}

/// <summary>An outcome's figures: its places and entries in the document, the places sampled and answered, and how often the check was wrong (null without an answer).</summary>
public sealed record OutcomeReview(CheckOutcome Outcome, int Places, int Entries, int Sampled, int Answered, int Wrong, Estimate? Rate,
    IReadOnlyList<(TermAnswer Answer, int Count)> Answers);

/// <summary>
/// A filled-in term check sample: how often the check was wrong for each outcome and, weighted by how often each
/// outcome occurs, over the document.  A figure over the document is null while an outcome it needs has no answer.
/// </summary>
public sealed record SampleReviewResult(string Workbook, string Document, string Termbase, string SourceLanguage, string TargetLanguage,
    int Seed, int Entries, int PreferredFound, IReadOnlyList<OutcomeReview> Outcomes, IReadOnlyList<AnsweredPlace> Rows)
{
    public int Places => Outcomes.Sum(o => o.Places);
    public int Passed => Outcomes.Where(o => CheckSample.Passes(o.Outcome)).Sum(o => o.Places);
    public int Flagged => Places - Passed;
    public int Answered => Rows.Count(r => r.Answer is not null);

    /// <summary>The preferred term's share by the check, over every place.</summary>
    public double PreferredByCheck => (double)PreferredFound / Places;

    public Estimate? MatchingErrors => Over(_ => true, r => r.MatchingError);
    /// <summary>The preferred term's share by the person's answers, over every place.</summary>
    public Estimate? Preferred => Over(_ => true, r => r.Preferred);
    public Estimate? WrongForm => Over(_ => true, r => r.Answer == TermAnswer.WrongForm);
    /// <summary>Of the places the check passes, those with a deprecated, wrong or missing term.</summary>
    public Estimate? Misses => Over(CheckSample.Passes, r => r.Miss);
    /// <summary>Of the places the check flags, those with nothing wrong.</summary>
    public Estimate? FalseAlarms => Over(o => !CheckSample.Passes(o), r => r.FalseAlarm);

    private Estimate? Over(Func<CheckOutcome, bool> among, Func<AnsweredPlace, bool> test) =>
        Statistics.Combine(Outcomes.Where(o => among(o.Outcome)).Select(o => (Rows.Count(r => r.Outcome == o.Outcome && test(r)), o.Answered, o.Places)).ToList());
}

/// <summary>Reads a term check sample (<see cref="SampleWorkbook"/>) a person has filled in.</summary>
public static class SampleReview
{
    /// <summary>Whether the file is the workbook sample_term_check writes.</summary>
    public static bool IsSample(string workbook) => ReviewSummary.MarkerOf(workbook) == SampleWorkbook.Marker;

    public static SampleReviewResult Run(string workbook)
    {
        ReviewSummary.Check(workbook, null);
        return ReviewSummary.Open(workbook, book => Read(workbook, book));
    }

    private static SampleReviewResult Read(string workbook, WorkbookPart book)
    {
        var name = Path.GetFileName(workbook);
        var settings = ReviewSummary.Sheet(book, ReviewWorkbook.SettingsSheet);
        if (settings is null || settings.Get(1, 0) != SampleWorkbook.Marker) throw ReviewSummary.NotReview(workbook);
        CheckException Changed(string what) => new($"{name} {what}: use the workbook as sample_term_check wrote it.");
        var review = ReviewSummary.Sheet(book, ReviewWorkbook.ReviewSheet) ?? throw Changed($"has no {ReviewWorkbook.ReviewSheet} sheet");
        var key = ReviewSummary.Sheet(book, CompareWorkbook.KeySheet) ?? throw Changed("has lost its hidden sheet with the check's results");

        int Number(ReviewSummary.Grid grid, int row, int column) =>
            int.TryParse(grid.Get(row, column), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw Changed("has a hidden sheet that can't be read");
        int Setting(string label) => Number(key, key.Find(label) ?? 0, 1);
        CheckOutcome Outcome(int row, int column) => Enum.GetValues<CheckOutcome>().Where(o => CheckSample.Name(o) == key.Get(row, column)).Cast<CheckOutcome?>().SingleOrDefault()
            ?? throw Changed("has a hidden sheet that can't be read");

        var totals = ReviewSummary.List(key, SampleWorkbook.OutcomeLabel)
            .Select(r => new OutcomePlaces(Outcome(r, 0), Number(key, r, 1), Number(key, r, 2), Number(key, r, 3))).ToList();
        var results = ReviewSummary.List(key, SampleWorkbook.NumberColumn).ToDictionary(r => Number(key, r, 0));
        if (totals.Count == 0 || results.Count == 0) throw Changed("has a hidden sheet that can't be read");

        int Column(string header) => review.Header(header) ?? throw Changed($"has no '{header}' column on the {ReviewWorkbook.ReviewSheet} sheet");
        var (number, file, segment, term, source, target, answer, note) = (Column(SampleWorkbook.NumberColumn), Column(SampleWorkbook.FileColumn),
            Column(SampleWorkbook.SegmentColumn), Column(SampleWorkbook.TermColumn), Column(SampleWorkbook.SourceColumn), Column(SampleWorkbook.TargetColumn),
            Column(SampleWorkbook.AnswerColumn), Column(SampleWorkbook.NoteColumn));
        var rows = new Dictionary<int, AnsweredPlace>();
        foreach (var r in review.Rows.Where(r => r > 1).Order())
        {
            var picked = AnswerOf(review.Get(r, answer), r);
            if (review.Get(r, number).Length == 0)
            {
                if (picked is null) continue; // a line of the person's own
                throw Changed($"has an answer in row {r} of the {ReviewWorkbook.ReviewSheet} sheet without its number");
            }
            if (!int.TryParse(review.Get(r, number), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || !results.TryGetValue(n, out var k))
                throw Changed($"has a number in row {r} of the {ReviewWorkbook.ReviewSheet} sheet that isn't in the sample ({review.Get(r, number)})");
            if (!rows.TryAdd(n, new AnsweredPlace(n, Outcome(k, 1), Number(key, k, 2), key.Get(k, 3), key.Get(k, 4), Number(key, k, 5),
                review.Get(r, file), review.Get(r, segment), review.Get(r, term), review.Get(r, source), review.Get(r, target), picked, review.Get(r, note))))
                throw Changed($"has number {n} twice on the {ReviewWorkbook.ReviewSheet} sheet");
        }
        // A row the person deleted is still to answer.
        foreach (var (n, k) in results.Where(x => !rows.ContainsKey(x.Key)))
            rows[n] = new AnsweredPlace(n, Outcome(k, 1), Number(key, k, 2), key.Get(k, 3), key.Get(k, 4), Number(key, k, 5), "", "", "", "", "", null, "");

        var outcomes = totals.Select(o =>
        {
            var answered = rows.Values.Where(r => r.Outcome == o.Outcome && r.Answer is not null).ToList();
            var wrong = answered.Count(r => r.MatchingError);
            return new OutcomeReview(o.Outcome, o.Places, o.Entries, o.Drawn, answered.Count, wrong, Statistics.Combine([(wrong, answered.Count, o.Places)]),
                SampleWorkbook.Answers.Select(a => (a.Answer, answered.Count(r => r.Answer == a.Answer))).Where(a => a.Item2 > 0).ToList());
        }).ToList();
        string Text(string label) => settings.Find(label) is { } row ? settings.Get(row, 1) : "";
        return new SampleReviewResult(workbook, Text("Document"), Text("Termbase"), Text("Source language"), Text("Target language"),
            Setting(SampleWorkbook.SeedLabel), Setting(SampleWorkbook.EntriesLabel), Setting(SampleWorkbook.FoundLabel), outcomes, rows.Values.OrderBy(r => r.Number).ToList());
    }

    /// <summary>The answer picked, in any case; null when empty; refuses one that isn't in the list.</summary>
    private static TermAnswer? AnswerOf(string value, int row)
    {
        if (value.Length == 0) return null;
        foreach (var (answer, text, _) in SampleWorkbook.Answers)
            if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase)) return answer;
        throw new CheckException($"Row {row} of the {ReviewWorkbook.ReviewSheet} sheet has the answer '{value}', which isn't in the {ReviewWorkbook.SettingsSheet} sheet's list: pick one from the list.");
    }
}
