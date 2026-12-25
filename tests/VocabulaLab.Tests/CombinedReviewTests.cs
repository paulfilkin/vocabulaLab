using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>combine_reviews on blind comparison workbooks made and filled in here: reviewers, runs and texts put together.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class CombinedReviewTests : IDisposable
{
    private const string WrongTerm = "Terminology: wrong term", Awkward = "Style: awkward style",
        Grammar = "Linguistic conventions: grammar", Omission = "Accuracy: omission";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;

    /// <summary>A text's segments: the source, and the translations without and with the termbase.</summary>
    private static readonly (string Source, string First, string? Second)[] Printer =
    [
        ("The printer is ready.", "Der Printer ist bereit.", "Der Drucker ist bereit."),
        ("Open the paper tray.", "Öffnen Sie das Papierfach.", "Öffnen Sie das Papierfach."),
        ("Connect the power cable.", "Schließen Sie das Stromkabel an.", "Schließen Sie das Netzkabel an."),
        ("Close the cover.", "Schließen Sie die Abdeckung.", "Schließen Sie Abdeckung."),
    ];

    /// <summary>Another run of the same text: other translations, and segment 4 not translated in one file.</summary>
    private static readonly (string Source, string First, string? Second)[] SecondRun =
    [
        ("The printer is ready.", "Der Printer ist fertig.", "Der Drucker ist fertig."),
        ("Open the paper tray.", "Das Papierfach öffnen.", "Das Papierfach öffnen."),
        ("Connect the power cable.", "Das Stromkabel anschließen.", "Das Netzkabel anschließen."),
        ("Close the cover.", "Die Abdeckung schließen.", null),
    ];

    private static readonly (string Source, string First, string? Second)[] OtherText =
    [
        ("Wash your hands.", "Waschen Sie die Hände.", "Waschen Sie sich die Hände."),
        ("Dry the plate.", "Trocknen Sie den Teller.", "Trocknen Sie den Teller ab."),
    ];

    public CombinedReviewTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        using var tb = TtbTermbase.Create(_termbase, def);
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("printer");
        e.AddLanguage("German", "DE-DE").AddTerm("Drucker");
        tb.AddEntry(e, "test");
    }

    /// <summary>A blind workbook of a text's two translations, not filled in; the translations are named after the comparison.</summary>
    private string Book(string comparison, (string Source, string First, string? Second)[] text, string? file = null, string firstLabel = "without", bool reversed = false)
    {
        var first = TestFiles.Sdlxliff(_folder, comparison + "-without.sdlxliff", "en-GB", "de-DE", text.Select(s => (s.Source, (string?)s.First)).ToArray());
        var second = TestFiles.Sdlxliff(_folder, comparison + "-with.sdlxliff", "en-GB", "de-DE", text.Select(s => (s.Source, s.Second)).ToArray());
        if (reversed) (first, second) = (second, first);
        var path = Path.Combine(_folder, file ?? comparison + ".xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return CompareWorkbook.Write(CompareCheck.Run(first, second, _termbase, "en", "de", firstLabel, "with", TestContext.Current.CancellationToken), path, 7);
    }

    private static readonly (string, string?)[] Clean = [(ReviewWorkbook.NotAnError, null)];

    private static (string, string?)[] One(string category, string severity) => [(category, severity)];

    /// <summary>Fills in segments from 1 on: each one's errors without and with the termbase; a segment the same in both takes the first.</summary>
    private static string Fill(string path, params ((string, string?)[] First, (string, string?)[] Second)?[] segments)
    {
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i] is not { } s) continue;
            CompareReviewTests.Classify(path, $"{i + 1}", true, s.First);
            if (s.First != s.Second) CompareReviewTests.Classify(path, $"{i + 1}", false, s.Second);
        }
        return path;
    }

    private static readonly (string, string?)[] Both = One(Awkward, "Minor");

    /// <summary>Differences −5 (a term), 0 (awkward in both), +1 (grammar), 0.</summary>
    private string Anna(string file = "anna.xlsx") =>
        Fill(Book("run1", Printer, file), (One(WrongTerm, "Major"), Clean), (Both, Both), (Clean, One(Grammar, "Minor")), (Clean, [.. Clean]));

    /// <summary>The same comparison by another reviewer: −1 (a term), 0, −1 (grammar), +1 (an omission).</summary>
    private string Ben(string file = "ben.xlsx") =>
        Fill(Book("run1", Printer, file), (One(WrongTerm, "Minor"), Clean), (Clean, Clean), (One(Grammar, "Minor"), Clean), (Clean, One(Omission, "Minor")));

    /// <summary>Another run of the text, with three segments: +1, 0, +1.</summary>
    private string AnnaAgain() =>
        Fill(Book("run2", SecondRun), (Clean, One(Awkward, "Minor")), (Clean, Clean), (Clean, One(Grammar, "Minor")));

    /// <summary>Another text: +1, 0.</summary>
    private string Other() => Fill(Book("other", OtherText), (Clean, One(Awkward, "Minor")), (Clean, [.. Clean]));

    private static CombinedFigure Figure(CombinedReviewResult r, string name) => r.Figures.Single(f => f.Name == name);

    [Fact]
    public void Two_reviewers_are_averaged_and_their_agreement_given()
    {
        var r = CombinedReview.Run([Anna(), Ben()]);

        // The means of the reviewers: −3, 0, 0, +0.5; without the terminology errors 0, 0, 0, +0.5.
        var all = r.Figures[0].All;
        Assert.Equal(("Overall", 4, 15), (r.Figures[0].Name, all.Segments, all.Words));
        Assert.Equal((4.0, 1.5), (all.FirstPenalty, all.SecondPenalty));
        Assert.Equal(-0.625, all.Mean, 9);
        Assert.Equal((1, 1, 2, 1.0), (all.Better, all.Worse, all.Same, all.P));
        var rest = r.Figures[0].WithoutTerminology;
        Assert.Equal(0.125, rest.Mean, 9);
        Assert.Equal((0, 1, 3), (rest.Better, rest.Worse, rest.Same));

        Assert.Equal(["Overall", "The text, anna.xlsx", "The text, ben.xlsx"], r.Figures.Select(f => f.Name));
        Assert.Equal(-1, Figure(r, "The text, anna.xlsx").All.Mean, 9);
        Assert.Equal(-0.25, Figure(r, "The text, ben.xlsx").All.Mean, 9);

        // Verdicts better, same, worse, same against better, same, better, worse: 2 of 4 the same, chance 5 in 16.
        var a = Assert.Single(r.Agreements);
        Assert.Equal(("anna.xlsx", "ben.xlsx", 4, 2, 2, 1, 1), (a.First, a.Second, a.Segments, a.SameVerdict, a.BothDiffer, a.SameDirection, a.Identical));
        Assert.Equal(3.0 / 11, a.Kappa!.Value, 9);
    }

    [Fact]
    public void Two_runs_of_a_text_are_averaged_by_segment()
    {
        var r = CombinedReview.Run([Anna(), AnnaAgain()]);

        var text = Assert.Single(r.Texts);
        Assert.Equal(["The text, run 1", "The text, run 2"], text.Runs.Select(c => c.Name));
        Assert.Equal("The printer is ready.", text.Begins);
        // −5 and +1, 0 and 0, +1 and +1, and segment 4 in the first run only: −2, 0, +1, 0.
        var all = r.Figures[0].All;
        Assert.Equal((4, 1, 1, 2), (all.Segments, all.Better, all.Worse, all.Same));
        Assert.Equal(-0.25, all.Mean, 9);
        Assert.Equal((4, 3), (Figure(r, "The text, run 1").All.Segments, Figure(r, "The text, run 2").All.Segments));
        Assert.Equal(2.0 / 3, Figure(r, "The text, run 2").All.Mean, 9);
        Assert.Empty(r.Agreements);
    }

    [Fact]
    public void Two_texts_are_pooled_and_given_apart()
    {
        var r = CombinedReview.Run([Anna(), Other()]);

        Assert.Equal(["Overall", "Text 1", "Text 2"], r.Figures.Select(f => f.Name));
        Assert.Equal(["The printer is ready.", "Wash your hands."], r.Texts.Select(t => t.Begins));
        // −5, 0, +1, 0 and +1, 0.
        Assert.Equal(-0.5, r.Figures[0].All.Mean, 9);
        Assert.Equal((6, 1, 2, 3), (r.Figures[0].All.Segments, r.Figures[0].All.Better, r.Figures[0].All.Worse, r.Figures[0].All.Same));
        Assert.Equal((-1.0, 0.5), (Figure(r, "Text 1").All.Mean, Figure(r, "Text 2").All.Mean));
    }

    [Fact]
    public void The_interval_resamples_within_each_group()
    {
        // Every resample has two of the first group's 2 and three of the second's −1, so the mean never changes.
        var (low, high) = CompareReview.BootstrapWithin([[2, 2], [-1, -1, -1]])!.Value;
        Assert.Equal((0.2, 0.2), (low, high));
        Assert.Null(CompareReview.BootstrapWithin([[], []]));
        double[] values = [-5, 0, 6, 0, 1];
        Assert.Equal(CompareReview.Bootstrap(values), CompareReview.BootstrapWithin([values]));
    }

    [Fact]
    public void One_workbook_gives_the_figures_of_summarise_review()
    {
        var path = Anna();
        var one = CompareReview.Run(path);
        var all = Assert.Single(CombinedReview.Run([path]).Figures).All;

        Assert.Equal((one.Scored, one.Words, one.First.Penalty, one.Second.Penalty), (all.Segments, all.Words, all.FirstPenalty, all.SecondPenalty));
        Assert.Equal((one.MeanDifference, one.Interval, one.Better, one.Worse, one.Same, one.SignTest), (all.Mean, all.Interval, all.Better, all.Worse, all.Same, all.P));
    }

    [Fact]
    public void A_segment_one_reviewer_hasnt_classified_is_left_out_for_both()
    {
        var ben = Fill(Book("run1", Printer, "ben.xlsx"), (One(WrongTerm, "Minor"), Clean), (Clean, Clean), null, (Clean, One(Omission, "Minor")));

        var r = CombinedReview.Run([Anna(), ben]);

        // Without segment 3: −3, 0, +0.5; the first reviewer alone −5, 0, 0.
        Assert.Equal(3, r.Figures[0].All.Segments);
        Assert.Equal(-2.5 / 3, r.Figures[0].All.Mean, 9);
        Assert.Equal(-5.0 / 3, Figure(r, "The text, anna.xlsx").All.Mean, 9);
        Assert.Equal(3, Assert.Single(r.Agreements).Segments);
        Assert.StartsWith("ben.xlsx: segment 3 (", Assert.Single(r.LeftOut));
        Assert.Equal((4, 3), (r.Texts[0].Runs[0].Segments, r.Texts[0].Runs[0].Scored));
    }

    [Fact]
    public void Kappa_matches_values_worked_out_by_hand()
    {
        Assert.Null(CombinedReview.Kappa([]));
        Assert.Null(CombinedReview.Kappa([(0, 0), (0, 0)]));
        Assert.Equal(1, CombinedReview.Kappa([(-1, -1), (0, 0), (1, 1)])!.Value, 9);
        // Half the verdicts the same, as chance alone would give.
        Assert.Equal(0, CombinedReview.Kappa([(-1, -1), (-1, 0), (0, -1), (0, 0)])!.Value, 9);
        Assert.Equal(-1, CombinedReview.Kappa([(-1, 0), (0, -1)])!.Value, 9);
    }

    [Fact]
    public void Refuses_workbooks_that_cant_be_put_together()
    {
        string Refusal(params string[] paths) => Assert.Throws<CheckException>(() => CombinedReview.Run(paths)).Message;
        var anna = Anna();

        Assert.Contains("Give the full paths", Refusal());
        Assert.Contains("is given twice", Refusal(anna, anna.ToUpperInvariant()));
        Assert.Contains("isn't there", Refusal(anna, Path.Combine(_folder, "none.xlsx")));
        Assert.Contains("empty.xlsx has no segment fully classified", Refusal(anna, Book("run1", Printer, "empty.xlsx")));

        var languages = Ben("languages.xlsx");
        CompareReviewTests.Set(languages, ReviewWorkbook.SettingsSheet, "B6", "French (FR-FR)");
        Assert.Contains("combine reviews of the same languages", Refusal(anna, languages));

        var weights = Ben("weights.xlsx");
        var major = CompareReviewTests.Rows(weights, ReviewWorkbook.SettingsSheet).Single(x => x.Cells[0] == "Major").Row;
        CompareReviewTests.Set(weights, ReviewWorkbook.SettingsSheet, $"B{major}", "10");
        Assert.Contains("different severity weights", Refusal(anna, weights));

        var changed = Ben("changed.xlsx");
        CompareReviewTests.Set(changed, ReviewWorkbook.ReviewSheet, "B2", "The printer is on.");
        Assert.Contains("differ in segment 1", Refusal(anna, changed));

        var lost = Ben("lost.xlsx");
        foreach (var (row, _) in CompareReviewTests.Rows(lost, ReviewWorkbook.ReviewSheet).Skip(1)) CompareReviewTests.Set(lost, ReviewWorkbook.ReviewSheet, $"B{row}", "");
        Assert.Contains("lost.xlsx has lost its source texts", Refusal(anna, lost));

        var half = Fill(Book("run1", Printer, "half1.xlsx"), (Clean, [.. Clean]));
        var rest = Fill(Book("run1", Printer, "half2.xlsx"), null, (Clean, Clean));
        Assert.Contains("No segment is classified in all of half1.xlsx, half2.xlsx", Refusal(half, rest));

        var reversed = Fill(Book("run1", Printer, "reversed.xlsx", reversed: true), (Clean, [.. Clean]));
        Assert.Contains("the other way round", Refusal(anna, reversed));
    }

    [Fact]
    public void Refuses_the_after_checks_workbook()
    {
        var document = TestFiles.Sdlxliff(_folder, "manual.sdlxliff", "en-GB", "de-DE", ("The printer is ready.", "Der Printer ist bereit."));
        var after = AfterCheck.Run(document, _termbase, "en", "de", TestContext.Current.CancellationToken);
        var path = ReviewWorkbook.Write(after, Path.Combine(_folder, "after.xlsx"));
        Assert.Contains("isn't a blind comparison workbook", Assert.Throws<CheckException>(() => CombinedReview.Run([path])).Message);
    }

    [Fact]
    public void Another_region_other_labels_and_the_same_file_name_are_accepted()
    {
        var anna = Anna(Path.Combine("anna", "review.xlsx"));
        var ben = Ben(Path.Combine("ben", "review.xlsx"));
        CompareReviewTests.Set(ben, ReviewWorkbook.SettingsSheet, "B6", "German (DE-AT)");
        var other = Fill(Book("other", OtherText, firstLabel: "baseline"), (Clean, One(Awkward, "Minor")), (Clean, [.. Clean]));

        var r = CombinedReview.Run([anna, ben, other]);

        Assert.Equal([anna, ben], r.Texts[0].Runs[0].Reviewers);
        Assert.Equal(("first", "second"), (r.FirstLabel, r.SecondLabel));
        Assert.Contains("don't all call their translations the same", Assert.Single(r.Warnings));
    }

    [Fact]
    public void The_report_gives_the_grouping_the_figures_and_the_agreement()
    {
        var r = CombinedReview.Run([Anna(), Ben()]);
        var text = File.ReadAllText(Report.Write(r, Path.Combine(_folder, "reports"), new DateTime(2026, 12, 25, 9, 0, 0)));

        Assert.Contains("# Combined blind reviews: without and with", text);
        Assert.Contains("Review workbooks: 2; comparisons: 1; texts: 1.", text);
        Assert.Contains("reviewed in anna.xlsx, ben.xlsx; 4 of 4 segments classified by every reviewer.", text);
        Assert.Contains("| Overall | 4 | 15 | 4 | 1.5 | -0.625 | ", text);
        Assert.Contains("| Overall | 4 | 15 | 1 | 1.5 | +0.125 | ", text);
        Assert.Contains("| The text | anna.xlsx, ben.xlsx | 4 | 2 (50.0%) | 0.27 | 2 | 1 | 1 |", text);
        Assert.Contains("| Major | 5 |", text);
    }

    [Fact]
    public void The_tool_combines_and_refuses()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var text = ReviewTools.CombineReviews([Anna(), Ben()]);

        Assert.Contains("- Overall, 4 segments: mean -0.625, 95% interval ", text);
        Assert.Contains("the same verdict on 2 of 4 segments (50.0%), kappa 0.27", text);
        Assert.Contains("The full report: " + Path.Combine(DocumentTools.ReportFolder, "combined_reviews_"), text);
        Assert.Throws<McpException>(() => ReviewTools.CombineReviews([]));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
