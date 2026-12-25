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

/// <summary>The blind comparison workbook compare_translations writes, filled in here as a person would in Excel, and summarise_review on it.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class CompareReviewTests : IDisposable
{
    private const string WrongTerm = "Terminology: wrong term", Awkward = "Style: awkward style",
        Grammar = "Linguistic conventions: grammar", Omission = "Accuracy: omission", Clean = ReviewWorkbook.NotAnError;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;

    public CompareReviewTests()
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

    /// <summary>Without the termbase: segment 2 the same as with it, 5 untranslated in the other.  15 source words in segments 1 to 4.</summary>
    private string Without() => TestFiles.Sdlxliff(_folder, "without.sdlxliff", "en-GB", "de-DE",
        ("The printer is ready.", "Der Printer ist bereit."),
        ("Open the paper tray.", "Öffnen Sie das Papierfach."),
        ("Connect the power cable.", "Schließen Sie das Stromkabel an."),
        ("Close the cover.", "Schließen Sie die Abdeckung."),
        ("The paper tray is empty.", "Das Papierfach ist leer."));

    private string With() => TestFiles.Sdlxliff(_folder, "with.sdlxliff", "en-GB", "de-DE",
        ("The printer is ready.", "Der Drucker ist bereit."),
        ("Open the paper tray.", "Öffnen Sie das Papierfach."),
        ("Connect the power cable.", "Schließen Sie das Netzkabel an."),
        ("Close the cover.", "Schließen Sie Abdeckung."),
        ("The paper tray is empty.", null));

    private CompareResult Compare() =>
        CompareCheck.Run(Without(), With(), _termbase, "en", "de", "without termbase", "with termbase", TestContext.Current.CancellationToken);

    private string Workbook(int seed = 7, string name = "compare.xlsx") => CompareWorkbook.Write(Compare(), Path.Combine(_folder, name), seed);

    private static Worksheet Sheet(SpreadsheetDocument doc, string name)
    {
        var book = doc.WorkbookPart!;
        var sheet = book.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == name);
        return ((WorksheetPart)book.GetPartById(sheet.Id!)).Worksheet;
    }

    private static string Text(Cell c) => c.InnerText;

    /// <summary>A sheet's rows as text, by one-based row and the cells in order.</summary>
    internal static List<(uint Row, string[] Cells)> Rows(string path, string sheet)
    {
        using var doc = SpreadsheetDocument.Open(path, false);
        return Sheet(doc, sheet).Descendants<Row>().Select(r => (r.RowIndex!.Value, r.Elements<Cell>().Select(Text).ToArray())).ToList();
    }

    /// <summary>The Key's A for a segment: first, second or same.</summary>
    private static string KeyOf(string path, string segment) =>
        Rows(path, CompareWorkbook.KeySheet).SkipWhile(r => r.Cells[0] != "Segment").Skip(1).Single(r => r.Cells[0] == segment).Cells[1];

    /// <summary>The Review row of one translation's version of a segment.</summary>
    private static uint RowOf(string path, string segment, bool first)
    {
        var a = KeyOf(path, segment);
        var version = a == CompareWorkbook.ASame ? CompareWorkbook.Same : (a == CompareWorkbook.AFirst) == first ? "A" : "B";
        return Rows(path, ReviewWorkbook.ReviewSheet).Single(r => r.Row > 1 && r.Cells[0] == segment && r.Cells[3] == version).Row;
    }

    /// <summary>Sets a cell as Excel saves it, through the shared strings.</summary>
    internal static void Set(string path, string sheet, string reference, string value)
    {
        using var doc = SpreadsheetDocument.Open(path, true);
        var ws = Sheet(doc, sheet);
        var rowIndex = uint.Parse(new string(reference.SkipWhile(char.IsLetter).ToArray()));
        var row = ws.Descendants<Row>().Single(r => r.RowIndex?.Value == rowIndex);
        var cell = row.Elements<Cell>().FirstOrDefault(c => c.CellReference == reference);
        if (cell is null) row.Append(cell = new Cell { CellReference = reference });
        cell.RemoveAllChildren();
        var book = doc.WorkbookPart!;
        var shared = book.SharedStringTablePart ?? book.AddNewPart<SharedStringTablePart>();
        shared.SharedStringTable ??= new SharedStringTable();
        shared.SharedStringTable.Append(new SharedStringItem(new DocumentFormat.OpenXml.Spreadsheet.Text(value)));
        cell.DataType = CellValues.SharedString;
        cell.CellValue = new CellValue(shared.SharedStringTable.Elements<SharedStringItem>().Count() - 1);
    }

    /// <summary>Fills one translation's version of a segment: category and severity pairs into the slots.</summary>
    internal static void Classify(string path, string segment, bool first, params (string Category, string? Severity)[] errors)
    {
        var row = RowOf(path, segment, first);
        string[] slots = ["F", "H", "J"];
        for (var i = 0; i < errors.Length; i++)
        {
            Set(path, ReviewWorkbook.ReviewSheet, $"{slots[i]}{row}", errors[i].Category);
            if (errors[i].Severity is { } s) Set(path, ReviewWorkbook.ReviewSheet, $"{(char)(slots[i][0] + 1)}{row}", s);
        }
    }

    /// <summary>
    /// Segment 1: wrong term (major) without, clean with; 2 the same in both, awkward (minor); 3 clean without, grammar
    /// (minor) and omission (major) with; 4 clean in both.  Penalties 6 and 7 over 15 words; differences −5, 0, +6, 0.
    /// </summary>
    private string Filled(int seed = 7)
    {
        var path = Workbook(seed);
        Classify(path, "1", true, (WrongTerm, "Major"));
        Classify(path, "1", false, (Clean, null));
        Classify(path, "2", true, (Awkward, "Minor"));
        Classify(path, "3", true, (Clean, null));
        Classify(path, "3", false, (Grammar, "Minor"), (Omission, "Major"));
        Classify(path, "4", true, (Clean, null));
        Classify(path, "4", false, (Clean, null));
        return path;
    }

    [Fact]
    public void Writes_each_version_once_called_A_or_B_with_the_key_very_hidden()
    {
        var r = Compare();
        var path = Workbook();

        var review = Rows(path, ReviewWorkbook.ReviewSheet);
        Assert.Equal(CompareWorkbook.Columns, review[0].Cells);
        Assert.Equal(7, review.Count - 1);
        Assert.Equal(CompareWorkbook.Same, Assert.Single(review, x => x.Cells[0] == "2").Cells[3]);
        Assert.DoesNotContain(review, x => x.Cells[0] == "5");
        Assert.Contains("printer → Drucker", review.First(x => x.Cells[0] == "1").Cells[2]);

        // Each A and B is the translation the key says.
        foreach (var segment in new[] { "1", "3", "4" })
        {
            var pair = CompareWorkbook.ToReview(r)[int.Parse(segment) - 1];
            Assert.Equal(pair.FirstTarget, review.Single(x => x.Row == RowOf(path, segment, true)).Cells[4]);
            Assert.Equal(pair.SecondTarget, review.Single(x => x.Row == RowOf(path, segment, false)).Cells[4]);
        }

        using var doc = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(doc, TestContext.Current.CancellationToken).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        var key = doc.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == CompareWorkbook.KeySheet);
        Assert.Equal(SheetStateValues.VeryHidden, key.State!.Value);
        Assert.Equal(2, Sheet(doc, ReviewWorkbook.ReviewSheet).Descendants<DataValidation>().Count());
    }

    [Fact]
    public void The_same_seed_gives_the_same_workbook()
    {
        string Letters(string path) => string.Join(",", new[] { "1", "3", "4" }.Select(s => KeyOf(path, s)));
        Assert.Equal(Letters(Workbook(3, "a.xlsx")), Letters(Workbook(3, "b.xlsx")));
        Assert.Equal("3", Rows(Workbook(3, "c.xlsx"), CompareWorkbook.KeySheet)[0].Cells[1]);
    }

    [Fact]
    public void Scores_each_translation_and_the_difference()
    {
        var r = CompareReview.Run(Filled());

        Assert.Equal((4, 4, 15), (r.Segments, r.Scored, r.Words));
        Assert.Equal(("without termbase", "with termbase"), (r.First.Label, r.Second.Label));
        Assert.Equal((2, 3), (r.First.Errors, r.Second.Errors));
        Assert.Equal((6.0, 7.0), (r.First.Penalty, r.Second.Penalty));
        Assert.Equal(60, r.Score(r.First)!.Value, 6);
        Assert.Equal(100 * (1 - 7.0 / 15), r.Score(r.Second)!.Value, 6);
        Assert.Equal((1, 1, 2), (r.Better, r.Worse, r.Same));
        Assert.Equal(0.25, r.MeanDifference!.Value, 6);
        Assert.Equal(1.0, r.SignTest);
        var (low, high) = r.Interval!.Value;
        Assert.True(low >= -5 && low <= 0.25 && high >= 0.25 && high <= 6, $"{low} to {high}");
        Assert.Equal((3, 1, 3), (r.TermPairs, r.PreferredFirst, r.PreferredSecond));
        Assert.Equal(["Terminology", "Accuracy", "Linguistic conventions", "Style"], r.Dimensions.Select(d => d.Dimension));
        Assert.Equal(new DimensionChange("Accuracy", 0, 1, 0, 5), r.Dimensions[1]);
        Assert.Equal(new DimensionChange("Style", 1, 1, 1, 1), r.Dimensions[3]);
    }

    [Fact]
    public void The_blinding_doesnt_change_the_score()
    {
        var a = CompareReview.Run(Filled(1));
        var b = CompareReview.Run(Filled(2));
        Assert.Equal((a.First.Penalty, a.Second.Penalty, a.MeanDifference), (b.First.Penalty, b.Second.Penalty, b.MeanDifference));
    }

    [Fact]
    public void Segments_not_fully_classified_are_left_out()
    {
        var path = Workbook();
        Classify(path, "1", true, (WrongTerm, "Major"));
        Classify(path, "1", false, (Clean, null));
        Classify(path, "2", true, (Awkward, null));
        Classify(path, "3", true, (Clean, null));
        Classify(path, "3", false, (Clean, null));
        Classify(path, "4", true, (Clean, null));

        var r = CompareReview.Run(path);
        Assert.Equal((2, 8), (r.Scored, r.Words));
        Assert.Equal(["segment 2 (row " + RowOf(path, "2", true) + ")", "segment 4 (row " + RowOf(path, "4", false) + ")"], r.Unclassified);
        Assert.Equal((5.0, 0.0), (r.First.Penalty, r.Second.Penalty));
    }

    [Fact]
    public void The_statistics_match_values_worked_out_by_hand()
    {
        Assert.Null(CompareReview.SignTest(0, 0));
        Assert.Equal(2.0 / 1024, CompareReview.SignTest(0, 10)!.Value, 12);
        Assert.Equal(2 * 176.0 / 1024, CompareReview.SignTest(3, 7)!.Value, 12);
        Assert.Equal(1.0, CompareReview.SignTest(5, 5));
        Assert.InRange(CompareReview.SignTest(500, 600)!.Value, 0.001, 0.01);

        Assert.Null(CompareReview.Bootstrap([]));
        Assert.Equal((2.0, 2.0), CompareReview.Bootstrap([2, 2, 2]));
        double[] values = [-5, 0, 6, 0, 1, -1, 3];
        Assert.Equal(CompareReview.Bootstrap(values), CompareReview.Bootstrap(values));
    }

    [Fact]
    public void Refuses_a_category_not_in_the_list()
    {
        var path = Workbook();
        Classify(path, "1", true, ("Spelling", "Minor"));
        Assert.Contains($"Row {RowOf(path, "1", true)} of the Review sheet has the category 'Spelling'",
            Assert.Throws<CheckException>(() => CompareReview.Run(path)).Message);
    }

    [Fact]
    public void The_report_gives_both_translations_and_the_difference()
    {
        var r = CompareReview.Run(Filled(), 99);
        var text = File.ReadAllText(Report.Write(r, Path.Combine(_folder, "reports"), new DateTime(2026, 12, 4, 20, 0, 0)));

        Assert.Contains("# Blind comparison review: without termbase and with termbase", text);
        Assert.Contains("Errors: 2 / 3; minor 1 / 2; major 1 / 1; critical 0 / 0.", text);
        Assert.Contains("Quality score (MQM raw, 100 × (1 − penalty / words)): 60 / 53.33 (-6.67 points); threshold 99: fail / fail.", text);
        Assert.Contains("Segments where with termbase is better: 1; worse: 1; the same: 2.", text);
        Assert.Contains("Mean penalty difference per segment (with termbase minus without termbase): +0.25; 95% confidence interval", text);
        Assert.Contains("Sign test, better against worse: p = 1.", text);
        Assert.Contains("Preferred term, from the term check over every compared segment: 33.3% / 100.0% (3 segment and entry pairs).", text);
        Assert.Contains("| Accuracy | 0 | 1 | 0 | 5 |", text);
        Assert.Contains("| " + Omission + " | Major | 1 | 5 |", text);
    }

    [Fact]
    public void The_tools_write_and_summarise_the_workbook()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var text = CompareTools.CompareTranslations(Without(), With(), _termbase, "en", "de", "without termbase", "with termbase", TestContext.Current.CancellationToken);

        var workbook = Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "*.xlsx"));
        Assert.Equal(Path.ChangeExtension(Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "*.md")), ".xlsx"), workbook);
        Assert.Contains("The blind review workbook (4 segments translated in both", text);
        Assert.Contains(workbook, text);
        Assert.True(ReviewSummary.IsComparison(workbook));

        Classify(workbook, "1", true, (WrongTerm, "Major"));
        var summary = ReviewTools.SummariseReview(workbook);
        Assert.Contains("Segments: 4; scored: 0; still to classify: 4.", summary);
        Assert.Contains("Sign test: no segment differs.", summary);
        Assert.Contains("The full report: " + DocumentTools.ReportFolder, summary);
        Assert.Throws<McpException>(() => ReviewTools.SummariseReview(Path.Combine(_folder, "none.xlsx")));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
