using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The review workbook the after check writes, filled in here as a person would in Excel, and summarise_review.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class ReviewTests : IDisposable
{
    private const string Resource = "Terminology: inconsistent with terminology resource";
    private const string WrongTerm = "Terminology: wrong term";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;

    public ReviewTests()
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

    /// <summary>Segment 2 admitted, 3 not used with a forbidden term, 4 not used; 1 used; 5 untranslated.  18 source words translated.</summary>
    private string Translation() => TestFiles.Sdlxliff(_folder, "manual.sdlxliff", "en-GB", "de-DE",
        ("The printer is ready.", "Der Drucker ist bereit."),
        ("Connect the power cable.", "Schließen Sie das Stromkabel an."),
        ("The printer needs a power cable.", "Der Printer braucht ein Netzkabel."),
        ("Open the paper tray.", "Öffnen Sie das Fach."),
        ("The paper tray is empty.", null));

    private string Workbook()
    {
        var r = AfterCheck.Run(Translation(), _termbase, "en", "de", TestContext.Current.CancellationToken);
        return ReviewWorkbook.Write(r, Path.Combine(_folder, "manual.xlsx"));
    }

    private static Worksheet Sheet(SpreadsheetDocument doc, string name)
    {
        var book = doc.WorkbookPart!;
        var sheet = book.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == name);
        return ((WorksheetPart)book.GetPartById(sheet.Id!)).Worksheet;
    }

    /// <summary>Sets a cell as Excel saves it: text through the shared strings, or a number.</summary>
    private static void Set(string path, string sheet, string reference, string value, bool number = false)
    {
        using var doc = SpreadsheetDocument.Open(path, true);
        var ws = Sheet(doc, sheet);
        var rowIndex = uint.Parse(new string(reference.SkipWhile(char.IsLetter).ToArray()));
        var row = ws.Descendants<Row>().Single(r => r.RowIndex?.Value == rowIndex);
        var cell = row.Elements<Cell>().FirstOrDefault(c => c.CellReference == reference);
        if (cell is null) row.Append(cell = new Cell { CellReference = reference });
        cell.RemoveAllChildren();
        if (number)
        {
            cell.DataType = CellValues.Number;
            cell.CellValue = new CellValue(value);
            return;
        }
        var book = doc.WorkbookPart!;
        var shared = book.SharedStringTablePart ?? book.AddNewPart<SharedStringTablePart>();
        shared.SharedStringTable ??= new SharedStringTable();
        shared.SharedStringTable.Append(new SharedStringItem(new Text(value)));
        cell.DataType = CellValues.SharedString;
        cell.CellValue = new CellValue(shared.SharedStringTable.Elements<SharedStringItem>().Count() - 1);
    }

    /// <summary>The Review sheet row of a segment.</summary>
    private static int RowOf(string path, string segment)
    {
        using var doc = SpreadsheetDocument.Open(path, false);
        return (int)Sheet(doc, ReviewWorkbook.ReviewSheet).Descendants<Row>()
            .Single(r => r.Elements<Cell>().ElementAt(1).InnerText == segment).RowIndex!.Value;
    }

    private static void Classify(string path, string segment, string category, string? severity)
    {
        var row = RowOf(path, segment);
        Set(path, ReviewWorkbook.ReviewSheet, $"K{row}", category);
        if (severity is not null) Set(path, ReviewWorkbook.ReviewSheet, $"L{row}", severity);
    }

    private static ReviewResult Summarise(string path, double? threshold = null) => ReviewSummary.Run(path, threshold);

    [Fact]
    public void Writes_one_row_per_finding_to_review_with_lists_to_pick_from()
    {
        var path = Workbook();

        using var doc = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(doc, TestContext.Current.CancellationToken).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        var review = Sheet(doc, ReviewWorkbook.ReviewSheet);
        var rows = review.Descendants<Row>().ToList();
        Assert.Equal(ReviewWorkbook.Columns, rows[0].Elements<Cell>().Select(c => c.InnerText));
        Assert.Equal(["2", "3", "4"], rows.Skip(1).Select(r => r.Elements<Cell>().ElementAt(1).InnerText));
        Assert.All(rows.Skip(1), r => Assert.Equal("manual.sdlxliff", r.Elements<Cell>().First().InnerText));
        Assert.Contains("Printer", rows[2].InnerText);
        var lists = review.Descendants<DataValidation>().Select(v => (v.SequenceOfReferences!.InnerText, v.Formula1!.Text)).ToList();
        Assert.Equal([("K2:K4", "MqmCategories"), ("L2:L4", "MqmSeverities")], lists);
        var names = doc.WorkbookPart!.Workbook.DefinedNames!.Elements<DefinedName>().ToDictionary(n => n.Name!.Value!, n => n.Text);
        Assert.Equal("Settings!$A$9:$A$13", names["MqmCategories"]);
        Assert.Equal("Settings!$A$16:$A$19", names["MqmSeverities"]);

        var r = Summarise(path);
        Assert.Equal((18, 3, 0), (r.Words, r.Findings, r.Classified));
        Assert.Equal(3, r.Unclassified.Count);
        Assert.EndsWith("manual.sdlxliff", r.Document);
    }

    [Fact]
    public void Scores_a_filled_in_workbook()
    {
        var path = Workbook();
        Classify(path, "2", Resource, "Minor");
        Classify(path, "3", WrongTerm, "major"); // any case
        Classify(path, "4", ReviewWorkbook.NotAnError, null);

        var r = Summarise(path, 99);
        Assert.Equal((3, 3), (r.Findings, r.Classified));
        Assert.Empty(r.Unclassified);
        Assert.Equal(6, r.Penalty);
        Assert.Equal(1000.0 / 3, r.PerThousand!.Value, 6);
        Assert.Equal(100 * (1 - 6.0 / 18), r.Score!.Value, 6);
        Assert.False(r.Passed);
        Assert.Equal((1, 1, 0), (r.Count("Minor"), r.Count("Major"), r.Count("Critical")));
        Assert.Equal([(Resource, "Minor", 1), (WrongTerm, "Major", 1), (ReviewWorkbook.NotAnError, "", 1)],
            r.Counts.Select(c => (c.Category, c.Severity, c.Findings)));
        Assert.True(Summarise(path, 60).Passed);
        Assert.Null(Summarise(path).Passed);
    }

    [Fact]
    public void Rows_without_a_category_or_severity_are_still_to_classify()
    {
        var path = Workbook();
        Classify(path, "2", Resource, null);
        Classify(path, "3", WrongTerm, "Critical");

        var r = Summarise(path);
        Assert.Equal(1, r.Classified);
        Assert.Equal(["row 2 (segment 2 of manual.sdlxliff)", "row 4 (segment 4 of manual.sdlxliff)"], r.Unclassified);
        Assert.Equal(25, r.Penalty);

        // A workbook from before the File column reads as well.
        Set(path, ReviewWorkbook.ReviewSheet, "A1", "Notes");
        Assert.Equal(["row 2 (segment 2)", "row 4 (segment 4)"], Summarise(path).Unclassified);
    }

    [Fact]
    public void Uses_the_weights_on_the_settings_sheet()
    {
        var path = Workbook();
        Classify(path, "3", WrongTerm, "Major");
        Set(path, ReviewWorkbook.SettingsSheet, "B18", "10", number: true);

        Assert.Equal(10, Summarise(path).Penalty);
    }

    [Fact]
    public void Refuses_what_it_cant_score()
    {
        var path = Workbook();
        Classify(path, "2", "Spelling", "Minor");
        Assert.Contains("Row 2 of the Review sheet has the category 'Spelling'", Assert.Throws<CheckException>(() => Summarise(path)).Message);

        var notXlsx = Path.Combine(_folder, "notes.xlsx");
        File.WriteAllText(notXlsx, "not a workbook");
        Assert.Contains("can't be read as an Excel workbook", Assert.Throws<CheckException>(() => Summarise(notXlsx)).Message);

        var other = Workbook();
        Set(other, ReviewWorkbook.SettingsSheet, "A1", "Something else");
        Assert.Contains("isn't a vocabulaLab review workbook", Assert.Throws<CheckException>(() => Summarise(other)).Message);

        Assert.Contains("isn't there", Assert.Throws<CheckException>(() => Summarise(Path.Combine(_folder, "none.xlsx"))).Message);
        Assert.Contains("from 0 to 100", Assert.Throws<CheckException>(() => Summarise(path, 990)).Message);
    }

    [Fact]
    public void The_report_gives_the_score_and_the_counts()
    {
        var path = Workbook();
        Classify(path, "2", Resource, "Minor");
        Classify(path, "3", WrongTerm, "Major");
        var report = Report.Write(Summarise(path, 99), Path.Combine(_folder, "reports"), new DateTime(2026, 12, 2, 20, 0, 0));

        Assert.Equal("review_manual_20261202-200000.md", Path.GetFileName(report));
        var text = File.ReadAllText(report);
        Assert.Contains("Penalty total: 6; per 1,000 words: 333.33.", text);
        Assert.Contains("Quality score (MQM raw, 100 × (1 − penalty / words)): 66.67; threshold 99: fail.", text);
        Assert.Contains("| " + WrongTerm + " | Major | 1 | 5 |", text);
        Assert.Contains("- row 4 (segment 4 of manual.sdlxliff)", text);
        Assert.Contains("isn't a score of the whole translation", text);
    }

    [Fact]
    public void The_tools_write_and_summarise_the_workbook()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var cancel = TestContext.Current.CancellationToken;
        var text = DocumentTools.CheckDocument(Translation(), _termbase, "en", "de", "after", cancellationToken: cancel);

        var workbook = Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "*.xlsx"));
        Assert.Equal(Path.ChangeExtension(Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "*.md")), ".xlsx"), workbook);
        Assert.Contains("The review workbook (3 findings;", text);
        Assert.Contains(workbook, text);

        Classify(workbook, "3", WrongTerm, "Minor");
        var summary = ReviewTools.SummariseReview(workbook, 99);
        Assert.Contains("Findings: 3; classified: 1; still to classify: 2.", summary);
        Assert.Contains("Errors by severity: minor 1, major 0, critical 0.", summary);
        Assert.Contains("The full report: " + DocumentTools.ReportFolder, summary);
        Assert.Throws<McpException>(() => ReviewTools.SummariseReview(Path.Combine(_folder, "none.xlsx")));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
