using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The sample of the term check's own results, the workbook filled in here as a person would in Excel, and its error rates.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class SampleTests : IDisposable
{
    private const CheckOutcome Used = CheckOutcome.Used, Inflected = CheckOutcome.Inflected, Admitted = CheckOutcome.Admitted, NotUsed = CheckOutcome.NotUsed, Forbidden = CheckOutcome.Forbidden;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;

    public SampleTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(_termbase, def);
        Add(tb, "printer", ("Drucker", "preferred"), ("Printer", "deprecated"));
        Add(tb, "power cable", ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
        Add(tb, "paper tray", ("Papierfach", "preferred"));
    }

    private static void Add(TtbTermbase tb, string en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(en);
        var german = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        tb.AddEntry(e, "test");
    }

    /// <summary>15 places: 6 Used, 3 Inflected, 2 Admitted, 2 Not used, and 2 with a forbidden term, one of which has the preferred term too.</summary>
    private string Translation() => TestFiles.Sdlxliff(_folder, "manual.sdlxliff", "en-GB", "de-DE",
    [
        .. Enumerable.Range(1, 6).Select(i => ($"Printer {i} is ready.", (string?)$"Drucker {i} ist bereit.")),
        .. Enumerable.Range(1, 3).Select(i => ($"The cover of printer {i} is open.", (string?)$"Die Abdeckung des Druckers {i} ist offen.")),
        .. Enumerable.Range(1, 2).Select(i => ($"Connect power cable {i}.", (string?)$"Schließen Sie Stromkabel {i} an.")),
        .. Enumerable.Range(1, 2).Select(i => ($"Open paper tray {i}.", (string?)$"Öffnen Sie Fach {i}.")),
        ("Switch the printer off.", "Schalten Sie den Printer aus."),
        ("The printer stops.", "Der Drucker, ein Printer, hält an."),
        ("The printer is empty.", null),
    ]);

    private AfterCheckResult Check() => AfterCheck.Run(Translation(), _termbase, "en", "de", TestContext.Current.CancellationToken);

    private string Workbook(int perOutcome = 2, int seed = 7) => SampleWorkbook.Write(CheckSample.Draw(Check(), perOutcome, seed), Path.Combine(_folder, $"sample{perOutcome}-{seed}.xlsx"));

    private static Worksheet Sheet(SpreadsheetDocument doc, string name)
    {
        var book = doc.WorkbookPart!;
        return ((WorksheetPart)book.GetPartById(book.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == name).Id!)).Worksheet;
    }

    /// <summary>Changes a sheet's rows and saves it.</summary>
    private static void Edit(string path, string sheet, Action<List<Row>> change)
    {
        using var doc = SpreadsheetDocument.Open(path, true);
        change(Sheet(doc, sheet).Descendants<Row>().ToList());
    }

    /// <summary>Sets a cell as Excel saves it, or takes it out.</summary>
    private static void Set(Row row, string column, string? value)
    {
        var reference = $"{column}{row.RowIndex!.Value}";
        row.Elements<Cell>().FirstOrDefault(c => c.CellReference == reference)?.Remove();
        if (value is null) return;
        var after = row.Elements<Cell>().LastOrDefault(c => string.CompareOrdinal(c.CellReference!.Value, reference) < 0);
        row.InsertAfter(new Cell(new CellValue(value)) { CellReference = reference, DataType = CellValues.String }, after);
    }

    /// <summary>Answers the rows of each outcome in turn; the outcomes come from the draw, as the sheet doesn't show them.</summary>
    private string Answered(string path, int perOutcome, params (CheckOutcome Outcome, TermAnswer?[] Answers)[] answers)
    {
        var next = answers.ToDictionary(a => a.Outcome, a => new Queue<TermAnswer?>(a.Answers));
        var drawn = CheckSample.Draw(Check(), perOutcome, 7);
        Edit(path, ReviewWorkbook.ReviewSheet, rows =>
        {
            foreach (var p in drawn.Places)
                if (next.TryGetValue(p.Outcome, out var queue) && queue.TryDequeue(out var answer) && answer is { } a) Set(rows[p.Number], "J", SampleWorkbook.Text(a));
        });
        return path;
    }

    /// <summary>Two rows of each outcome, all answered.</summary>
    private string Filled() => Answered(Workbook(), 2,
        (Used, [TermAnswer.Preferred, TermAnswer.Wrong]), (Inflected, [TermAnswer.Preferred, TermAnswer.WrongForm]),
        (Admitted, [TermAnswer.Admitted, TermAnswer.Preferred]), (NotUsed, [TermAnswer.OtherWording, TermAnswer.Wrong]),
        (Forbidden, [TermAnswer.Deprecated, TermAnswer.Preferred]));

    [Fact]
    public void Draws_from_each_outcome_and_all_of_them_when_there_are_fewer()
    {
        var check = Check();
        var s = CheckSample.Draw(check, 3, 1);

        Assert.Equal([(Used, 6, 1, 3), (Inflected, 3, 1, 3), (Admitted, 2, 1, 2), (NotUsed, 2, 1, 2), (Forbidden, 2, 1, 2)],
            s.Outcomes.Select(o => (o.Outcome, o.Places, o.Entries, o.Drawn)));
        Assert.Equal(Enumerable.Range(1, 12), s.Places.Select(p => p.Number));
        Assert.Equal(12, s.Places.Select(p => (p.Finding.Segment, p.Finding.Entry)).Distinct().Count());
        // A place with a forbidden term counts only there, also when the preferred term is in it.
        Assert.Equal([TermOutcome.Used, TermOutcome.NotUsed], s.Places.Where(p => p.Outcome == Forbidden).Select(p => p.Finding.Outcome).Order());
        Assert.All(s.Places.Where(p => p.Outcome != Forbidden), p => Assert.Empty(p.Finding.Forbidden));
        Assert.Equal(15, CheckSample.Draw(check, 1000).Places.Count);
        // The outcomes are mixed, so the order doesn't show them.
        Assert.NotEqual(s.Places.Select(p => p.Outcome).Order(), s.Places.Select(p => p.Outcome));
    }

    [Fact]
    public void The_same_seed_draws_the_same_sample_and_every_place_is_as_likely()
    {
        var check = Check();
        static List<(int, int)> Rows(CheckSample s) => s.Places.Select(p => (p.Finding.Segment, p.Finding.Entry)).ToList();

        Assert.Equal(Rows(CheckSample.Draw(check, 2, 5)), Rows(CheckSample.Draw(check, 2, 5)));
        Assert.Equal(5, CheckSample.Draw(check, 2, 5).Seed);
        Assert.NotEqual(Rows(CheckSample.Draw(check, 2, 5)), Rows(CheckSample.Draw(check, 2, 6)));
        var random = CheckSample.Draw(check, 2);
        Assert.Equal(Rows(random), Rows(CheckSample.Draw(check, 2, random.Seed)));

        // Two of the six Used places in each of 600 samples: 200 times each, give or take.
        var times = Enumerable.Range(1, 600).SelectMany(i => CheckSample.Draw(check, 2, i).Places).Where(p => p.Outcome == Used).CountBy(p => p.Finding.Segment).ToDictionary();
        Assert.Equal(6, times.Count);
        Assert.All(times.Values, n => Assert.InRange(n, 150, 250));
    }

    [Fact]
    public void Counts_how_often_the_source_has_the_term()
    {
        var file = TestFiles.Sdlxliff(_folder, "twice.sdlxliff", "en-GB", "de-DE",
            ("The microprinter is no printer.", "Der Mikrodrucker ist kein Drucker."), ("Two printers, one printer.", "Zwei Drucker, ein Drucker."),
            ("The printerless office has no printer.", "Das druckerlose Büro hat keinen Drucker."));
        var s = CheckSample.Draw(AfterCheck.Run(file, _termbase, "en", "de", TestContext.Current.CancellationToken));

        Assert.Equal([1, 2, 1], s.Places.OrderBy(p => p.Finding.Segment).Select(p => p.Times));
    }

    [Fact]
    public void Refuses_an_empty_sample()
    {
        Assert.Contains("at least 1 place", Assert.Throws<CheckException>(() => CheckSample.Draw(Check(), 0)).Message);
        var other = TestFiles.Sdlxliff(_folder, "other.sdlxliff", "en-GB", "de-DE", ("Good morning.", "Guten Morgen."));
        var nothing = AfterCheck.Run(other, _termbase, "en", "de", TestContext.Current.CancellationToken);
        Assert.Contains("nothing to sample", Assert.Throws<CheckException>(() => CheckSample.Draw(nothing)).Message);
    }

    [Fact]
    public void The_workbook_shows_the_terms_and_not_the_result()
    {
        var path = Workbook();

        using var doc = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(doc, TestContext.Current.CancellationToken).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        var review = Sheet(doc, ReviewWorkbook.ReviewSheet);
        var rows = review.Descendants<Row>().Select(r => r.Elements<Cell>().Select(c => c.InnerText).ToList()).ToList();
        Assert.Equal(SampleWorkbook.Columns, rows[0]);
        Assert.Equal(11, rows.Count);
        var cable = rows.First(r => r[3] == "power cable");
        Assert.Equal(["manual.sdlxliff", "Netzkabel", "Stromkabel", ""], [cable[1], cable[6], cable[7], cable[8]]);
        Assert.Equal("Printer", rows.First(r => r[3] == "printer")[8]);
        // Nine cells in each row: none for the answer, and nothing that shows the result.
        Assert.All(rows.Skip(1), r => Assert.Equal(9, r.Count));
        foreach (var outcome in Enum.GetValues<CheckOutcome>()) Assert.DoesNotContain(rows.Skip(1).SelectMany(r => r), c => c == CheckSample.Name(outcome));

        var sheets = doc.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>().ToDictionary(s => s.Name!.Value!, s => s.State?.Value);
        Assert.Equal((null, null, SheetStateValues.VeryHidden), (sheets["Review"], sheets["Settings"], sheets["Key"]));
        var settings = Sheet(doc, "Settings");
        Assert.DoesNotContain("Forbidden term found", settings.InnerText);
        var list = Assert.Single(review.Descendants<DataValidation>());
        Assert.Equal(("J2:J11", "TermAnswers"), (list.SequenceOfReferences!.InnerText, list.Formula1!.Text));
        var name = doc.WorkbookPart.Workbook.DefinedNames!.Elements<DefinedName>().Single(n => n.Name == "TermAnswers").Text;
        Assert.Equal("Settings!$A$8:$A$16", name);
        Assert.Equal(SampleWorkbook.Answers.Select(a => a.Text), settings.Descendants<Row>().Where(r => r.RowIndex!.Value is >= 8 and <= 16).Select(r => r.Elements<Cell>().First().InnerText));
    }

    /// <summary>
    /// What each answer means for each result: e a matching error, m a miss, a a false alarm.  The answers are in the
    /// list's order: preferred, wrong form, admitted, deprecated, other wording, pronoun, left out, wrong, doesn't apply.
    /// </summary>
    [Theory]
    [InlineData(Used, "- - e em e e e em e")]
    [InlineData(Inflected, "- - e em e e e em e")]
    [InlineData(Admitted, "e e - em e e e em e")]
    [InlineData(NotUsed, "ea ea ea e a a a - ea")]
    [InlineData(Forbidden, "ea ea ea - ea ea ea e ea")]
    public void Each_answer_is_right_or_wrong_for_each_result(CheckOutcome outcome, string expected)
    {
        var actual = SampleWorkbook.Answers.Select(a => new AnsweredPlace(1, outcome, 1, "", "", 1, "", "", "", "", "", a.Answer, ""))
            .Select(p => (p.MatchingError ? "e" : "") + (p.Miss ? "m" : "") + (p.FalseAlarm ? "a" : "")).Select(x => x.Length == 0 ? "-" : x);

        Assert.Equal(expected, string.Join(' ', actual));
        var open = new AnsweredPlace(1, outcome, 1, "", "", 1, "", "", "", "", "", null, "");
        Assert.Equal((false, false, false), (open.MatchingError, open.Miss, open.FalseAlarm));
    }

    [Fact]
    public void Works_out_the_rates_weighted_by_each_outcomes_size()
    {
        var r = SampleReview.Run(Filled());

        Assert.Equal((15, 11, 4, 10, 3, 7), (r.Places, r.Passed, r.Flagged, r.Answered, r.Entries, r.Seed));
        Assert.Equal([(Used, 2, 1), (Inflected, 2, 0), (Admitted, 2, 1), (NotUsed, 2, 0), (Forbidden, 2, 1)], r.Outcomes.Select(o => (o.Outcome, o.Answered, o.Wrong)));
        // Half of 6 Used, 2 Admitted and 2 Forbidden places, of 15.
        Assert.Equal(5.0 / 15, r.MatchingErrors!.Share, 9);
        // Worked out separately: only Used (1 of 2 of 6) and Inflected (0 of 2 of 3) widen it, as the others are answered in
        // full.  The lower limit would be 0.1777, but 3 of the 15 places are already known to be wrong.
        Assert.Equal((0.2, 0.5173), (Math.Round(r.MatchingErrors.Low, 9), Math.Round(r.MatchingErrors.High, 4)));
        // By the check 6 Used, 3 Inflected and the forbidden place that has the preferred term too; by the person 3, 3, 1 of the Admitted and 1 of the Forbidden.
        Assert.Equal(10.0 / 15, r.PreferredByCheck, 9);
        Assert.Equal(8.0 / 15, r.Preferred!.Share, 9);
        Assert.Equal(3.0 / 11, r.Misses!.Share, 9);
        Assert.Equal(new Estimate(0.5, 0.5, 0.5), r.FalseAlarms);
        Assert.Equal(1.5 / 15, r.WrongForm!.Share, 9);
    }

    [Fact]
    public void Rows_still_to_answer_are_left_out_and_listed()
    {
        var path = Answered(Workbook(), 2, (Used, [TermAnswer.Preferred, null]), (Inflected, [TermAnswer.Preferred, TermAnswer.Preferred]),
            (Admitted, [TermAnswer.Admitted, TermAnswer.Admitted]), (NotUsed, [TermAnswer.LeftOut, TermAnswer.LeftOut]));
        var r = SampleReview.Run(path);

        Assert.Equal((7, 3), (r.Answered, r.Rows.Count(x => x.Answer is null)));
        // The misses need only the outcomes the check passes; what needs the forbidden places has no figure yet.
        Assert.Equal(0, r.Misses!.Share);
        Assert.True(r.Misses.High > 0);
        Assert.Null(r.MatchingErrors);
        Assert.Null(r.FalseAlarms);
        Assert.Null(r.Outcomes.Single(o => o.Outcome == Forbidden).Rate);
        var open = r.Rows.Where(x => x.Answer is null).Select(x => x.Number);
        foreach (var output in new[] { Report.Summary(r, null), Report.Markdown(r) })
        {
            Assert.Contains($"number {string.Join(", ", open)}.", output);
            Assert.Contains("Matching errors: can't be worked out until every result it needs has an answered row.", output);
        }

        var none = SampleReview.Run(Workbook(2, 8));
        Assert.Equal(0, none.Answered);
        foreach (var output in new[] { Report.Summary(none, null), Report.Markdown(none) })
        {
            Assert.Contains("No row has an answer yet, so there are no figures", output);
            Assert.DoesNotContain("Matching errors", output);
        }
    }

    [Fact]
    public void Reads_rows_the_person_sorted_deleted_or_typed_an_answer_in()
    {
        var path = Filled();
        var before = SampleReview.Run(path);
        // Two rows change places, as when the person sorts the sheet, and one answer is typed in capitals.
        Edit(path, ReviewWorkbook.ReviewSheet, rows =>
        {
            var (a, b) = (rows[1].Elements<Cell>().Select(c => c.InnerText).ToList(), rows[2].Elements<Cell>().Select(c => c.InnerText).ToList());
            for (var i = 0; i < 10; i++)
            {
                Set(rows[1], ((char)('A' + i)).ToString(), b[i]);
                Set(rows[2], ((char)('A' + i)).ToString(), i == 9 ? a[i].ToUpperInvariant() : a[i]);
            }
        });
        var sorted = SampleReview.Run(path);
        Assert.Equal(before.MatchingErrors, sorted.MatchingErrors);
        Assert.Equal(before.Rows, sorted.Rows);

        Edit(path, ReviewWorkbook.ReviewSheet, rows => rows[^1].Remove());
        var deleted = SampleReview.Run(path);
        Assert.Equal((10, 9), (deleted.Rows.Count, deleted.Answered));
    }

    [Fact]
    public void Refuses_a_workbook_it_cant_read()
    {
        var n = 20;
        string Changed(string sheet, Action<List<Row>> change)
        {
            var path = Workbook(2, n++);
            Edit(path, sheet, change);
            return Assert.Throws<CheckException>(() => SampleReview.Run(path)).Message;
        }

        Assert.Contains("Row 2 of the Review sheet has the answer 'Fine', which isn't in the Settings sheet's list", Changed("Review", rows => Set(rows[1], "J", "Fine")));
        Assert.Contains("has no 'Answer' column", Changed("Review", rows => Set(rows[0], "J", "Mine")));
        Assert.Contains("has number 1 twice", Changed("Review", rows => Set(rows[2], "A", "1")));
        Assert.Contains("isn't in the sample (99)", Changed("Review", rows => Set(rows[2], "A", "99")));
        Assert.Contains("without its number", Changed("Review", rows => { Set(rows[2], "A", null); Set(rows[2], "J", "Preferred term"); }));
        Assert.Contains("hidden sheet that can't be read", Changed("Key", rows => Set(rows[5], "B", "many")));

        var lost = Workbook(2, n++);
        using (var doc = SpreadsheetDocument.Open(lost, true)) doc.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == "Key").Remove();
        Assert.Contains("lost its hidden sheet", Assert.Throws<CheckException>(() => SampleReview.Run(lost)).Message);
        Assert.Contains("isn't there", Assert.Throws<CheckException>(() => SampleReview.Run(Path.Combine(_folder, "none.xlsx"))).Message);
        var review = ReviewWorkbook.Write(Check(), Path.Combine(_folder, "review.xlsx"));
        Assert.False(SampleReview.IsSample(review));
        Assert.Contains("isn't a vocabulaLab review workbook", Assert.Throws<CheckException>(() => SampleReview.Run(review)).Message);
        Assert.Contains("isn't a vocabulaLab review workbook", Assert.Throws<CheckException>(() => ReviewSummary.Run(Workbook())).Message);
        Assert.Contains("isn't a blind comparison workbook", Assert.Throws<CheckException>(() => CombinedReview.Run([Workbook(2, n)])).Message);
    }

    [Fact]
    public void The_report_and_summary_give_the_rates_and_every_error()
    {
        var r = SampleReview.Run(Filled());
        var (text, summary) = (Report.Markdown(r), Report.Summary(r, "report.md"));

        foreach (var output in new[] { text, summary })
        {
            Assert.Contains("- Matching errors: 33.3% (95% interval 20.0% to 51.7%) of the 15 places.", output);
            Assert.Contains("- The preferred term's share: 66.7% by the check; 53.3% (95% interval ", output);
            Assert.Contains("- Misses: 27.3% (95% interval ", output);
            Assert.Contains("of the 11 places the check passes (Used, Inflected or Admitted) have a deprecated, wrong or missing term.", output);
            Assert.Contains("- False alarms: 50.0% (every place answered) of the 4 places the check flags (Not used, or a forbidden term found) have nothing wrong.", output);
            Assert.Contains("- The preferred term in a wrong form: 10.0% (95% interval ", output);
            Assert.Contains("Rows in the sample: 10, of 3 entries; answered: 10; still to answer: 0.  Seed: 7.", output);
        }
        Assert.Contains("- Used: 1 of 2, of 6: 50.0% (95% interval 16.7% to 83.3%)", summary);
        Assert.Contains("- Not used: Other wording, acceptable 1; Wrong or missing 1", summary);
        Assert.Contains("The full report: report.md", summary);
        Assert.Contains("| Used | 6 | 1 | 2 | 2 | 1 | 50.0% (95% interval 16.7% to 83.3%) |", text);
        Assert.Contains("| Wrong or missing | 1 | 0 | 0 | 1 | 0 |", text);
        Assert.Contains("| matching error, miss | Used (Drucker) | Wrong or missing |", text);
        Assert.Contains("| matching error, false alarm | Forbidden term found (Printer) | Preferred term |", text);
        Assert.Contains("| false alarm | Not used | Other wording, acceptable |", text);
        Assert.DoesNotContain("Still to answer\n", text);
    }

    [Fact]
    public void The_report_names_errors_where_the_source_has_the_term_more_than_once()
    {
        static SampleReviewResult Result(params (int Times, TermAnswer Answer)[] rows) => new("s.xlsx", "d", "t", "en", "de", 1, 1, rows.Length,
            [new OutcomeReview(Used, rows.Length, 1, rows.Length, rows.Length, 0, null, [])],
            rows.Select((r, i) => new AnsweredPlace(i + 1, Used, 1, "", "", r.Times, "", "", "guard", "", "", r.Answer, "")).ToList());

        Assert.Contains("The one matching error in a place the check passes is in a segment that has the source term more than once", Report.Summary(Result((2, TermAnswer.Wrong), (2, TermAnswer.Preferred)), null));
        Assert.Contains("Of the 3 matching errors in places the check passes, 2 are in a segment", Report.Summary(Result((2, TermAnswer.Wrong), (3, TermAnswer.LeftOut), (1, TermAnswer.Wrong)), null));
        Assert.DoesNotContain("more than once", Report.Summary(Result((1, TermAnswer.Wrong), (2, TermAnswer.Preferred)), null));
    }

    [Fact]
    public void The_tools_write_the_sample_and_read_it_back()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        var cancel = TestContext.Current.CancellationToken;
        var answer = ReviewTools.SampleTermCheck(Translation(), _termbase, perOutcome: 2, seed: 7, cancellationToken: cancel);

        Assert.Contains("Rows to answer: 10, from 15 places", answer);
        Assert.Contains("- Forbidden term found: 2 of 2", answer);
        Assert.Contains("Seed: 7.", answer);
        var workbook = Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder));
        Assert.StartsWith("sample_manual_", Path.GetFileName(workbook), StringComparison.Ordinal);
        Assert.Contains(workbook, answer);

        Answered(workbook, 2, (Used, [TermAnswer.Preferred, TermAnswer.Preferred]), (Inflected, [TermAnswer.Preferred, TermAnswer.Preferred]), (Admitted, [TermAnswer.Admitted, TermAnswer.Admitted]));
        var review = ReviewTools.SummariseReview(workbook, 99);
        Assert.Contains("- Misses: 0.0% (95% interval 0.0% to ", review);
        Assert.Contains("The pass threshold isn't used", review);
        Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "review_sample_manual_*.md"));
        Assert.DoesNotContain("pass threshold", ReviewTools.SummariseReview(workbook));

        // Two samples in the same second get a file each.
        var sample = CheckSample.Draw(Check(), 2, 7);
        var now = new DateTime(2026, 12, 25, 12, 0, 0);
        Assert.Equal(["sample_manual_20261225-120000.xlsx", "sample_manual_20261225-120000-2.xlsx"],
            new[] { Report.Write(sample, _folder, now), Report.Write(sample, _folder, now) }.Select(Path.GetFileName));

        Assert.Contains("nothing to sample", Assert.Throws<McpException>(() => ReviewTools.SampleTermCheck(
            TestFiles.Sdlxliff(_folder, "other.sdlxliff", "en-GB", "de-DE", ("Good morning.", "Guten Morgen.")), _termbase, cancellationToken: cancel)).Message);
    }

    /// <summary>Wilson's intervals in Newcombe 1998 (Statistics in Medicine 17, table I), for a group so large that its size doesn't matter.</summary>
    [Theory]
    [InlineData(81, 263, 0.2553, 0.3662)]
    [InlineData(15, 148, 0.0624, 0.1605)]
    [InlineData(0, 20, 0.0000, 0.1611)]
    [InlineData(1, 29, 0.0061, 0.1718)]
    public void The_interval_of_one_large_group_is_Wilsons(int found, int lookedAt, double low, double high)
    {
        var e = Statistics.Combine([(found, lookedAt, 1_000_000_000)])!;

        Assert.Equal((double)found / lookedAt, e.Share, 12);
        Assert.Equal((low, high), (Math.Round(e.Low, 4), Math.Round(e.High, 4)));
    }

    [Fact]
    public void The_interval_allows_for_the_groups_size_and_for_groups_without_errors()
    {
        // 3 of 30 from 113, and 0 of 30 from 158, worked out separately.
        var a = Statistics.Combine([(3, 30, 113)])!;
        var b = Statistics.Combine([(0, 30, 158)])!;
        Assert.Equal((0.0398, 0.2295), (Math.Round(a.Low, 4), Math.Round(a.High, 4)));
        Assert.Equal((0.0, 0.0945), (b.Low, Math.Round(b.High, 4)));

        // Together: the shares by size, and the distances to the limits as the root of their weighted squares.
        var both = Statistics.Combine([(3, 30, 113), (0, 30, 158)])!;
        Assert.Equal(113 * 0.1 / 271, both.Share, 9);
        Assert.Equal(both.Share - 113 * (0.1 - a.Low) / 271, both.Low, 9);
        Assert.Equal(both.Share + Math.Sqrt(Math.Pow(113 * (a.High - 0.1) / 271, 2) + Math.Pow(158 * b.High / 271, 2)), both.High, 9);

        // All looked at: no interval.  Nearly all: never beyond what is already known.
        Assert.Equal(new Estimate(0.25, 0.25, 0.25), Statistics.Combine([(1, 4, 4)]));
        var nearly = Statistics.Combine([(1, 30, 33)])!;
        Assert.True(nearly.Low >= 1.0 / 33 - 1e-12 && nearly.High <= 4.0 / 33 + 1e-12);

        // One wrong place in each group, both in the sample: the true share is the least it can be, and stays inside.
        Assert.Equal(2.0 / 122, Statistics.Combine([(1, 30, 76), (1, 30, 46)])!.Low, 12);

        Assert.Equal(a, Statistics.Combine([(3, 30, 113), (0, 0, 0)]));
        Assert.Null(Statistics.Combine([(3, 30, 113), (0, 0, 5)]));
        Assert.Null(Statistics.Combine([]));
    }

    [Fact]
    public void Every_count_a_sample_can_have_gives_an_interval_round_its_share()
    {
        for (var a = 0; a <= 30; a++)
            for (var b = 0; b <= 30; b++)
                for (var c = 0; c <= 14; c++)
                {
                    var e = Statistics.Combine([(a, 30, 33), (b, 30, 88), (c, 14, 14)])!;
                    Assert.True(e.Low >= 0 && e.Low <= e.Share && e.Share <= e.High && e.High <= 1 + 1e-12, $"{a}, {b}, {c}: {e}");
                }
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, true); }
        catch (IOException) { } // a file still open elsewhere: the temp folder is cleaned later
    }
}
