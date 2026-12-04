using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Vocabula.Terminology.Search;

namespace VocabulaLab.Checks;

/// <summary>
/// The review workbook the after check writes (Open XML SDK): a Review sheet with one row per finding to review (Not
/// used, Admitted, or a forbidden term) and MQM category, severity and note columns for a person to fill in, and a
/// Settings sheet with the check's details, the evaluation word count, the categories and the severities with their
/// weights, which <see cref="ReviewSummary"/> reads back.
/// </summary>
public static class ReviewWorkbook
{
    /// <summary>Settings!A1: what names the file as a review workbook; B1 its version.</summary>
    public const string Marker = "vocabulaLab review workbook";
    public const int Version = 1;

    public const string ReviewSheet = "Review";
    public const string SettingsSheet = "Settings";
    public const string NotAnError = "Not an error";

    /// <summary>The MQM Core terminology types, and two for findings that aren't terminology errors.</summary>
    public static readonly string[] Categories =
    [
        "Terminology: inconsistent with terminology resource",
        "Terminology: inconsistent use of terminology",
        "Terminology: wrong term",
        NotAnError,
        "Other (not terminology)",
    ];

    /// <summary>The MQM scoring model's sample severities and penalty weights.</summary>
    public static readonly (string Name, int Weight)[] Severities = [("Neutral", 0), ("Minor", 1), ("Major", 5), ("Critical", 25)];

    public static readonly string[] Columns =
        ["File", "Segment", "Entry", "Source term", "Source", "Target", "Expected", "Found", "Outcome", "Forbidden", "MQM category", "Severity", "Note"];

    /// <summary>Settings sheet labels in column A, their values in B.</summary>
    public const string WordsLabel = "Evaluation word count";
    public const string CategoriesLabel = "MQM categories";
    public const string SeveritiesLabel = "Severity";

    internal const uint Bold = 1, Wrap = 2;

    private static string CategoryColumn => ColumnName(Array.IndexOf(Columns, "MQM category"));
    private static string SeverityColumn => ColumnName(Array.IndexOf(Columns, "Severity"));
    private static string LastColumn => ColumnName(Columns.Length - 1);

    /// <summary>The findings a person reviews: not used, admitted, or with a forbidden term.</summary>
    public static bool ToReview(AfterFinding f) => f.Outcome is TermOutcome.NotUsed or TermOutcome.Admitted || f.Forbidden.Count > 0;

    /// <summary>The source words of the translated segments: the evaluation word count.</summary>
    public static int Words(AfterCheckResult r) => r.Pairs.Where(p => p.Translated).Sum(p => TermKey.Words(p.Source).Count);

    /// <summary>Writes the workbook to a path; returns the path.</summary>
    public static string Write(AfterCheckResult r, string path)
    {
        var findings = r.Findings.Where(ToReview).ToList();
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        book.Workbook = new Workbook();
        book.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();

        // Review: the findings, then the person's columns.
        var reviewPart = book.AddNewPart<WorksheetPart>();
        var data = new SheetData(Row(1, Columns.Select(c => Text(c, Bold))));
        uint n = 2;
        foreach (var f in findings)
            data.Append(Row(n++,
            [
                Text(f.File), Text(f.Location), Number(f.Entry), Text(f.SourceTerm), Text(f.Source, Wrap), Text(f.Target, Wrap),
                Text(string.Join("; ", f.Expected)), Text(f.Found ?? ""), Text(Outcome(f.Outcome)), Text(string.Join("; ", f.Forbidden)),
            ]));
        var last = Math.Max(2, n - 1);
        var review = new Worksheet(
            new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 }),
            new Columns(Widths([24, 10, 7, 22, 50, 50, 22, 22, 12, 18, 40, 12, 40])),
            data,
            new AutoFilter { Reference = $"A1:{LastColumn}{last}" },
            new DataValidations(
                ListOf($"{CategoryColumn}2:{CategoryColumn}{last}", "MqmCategories"),
                ListOf($"{SeverityColumn}2:{SeverityColumn}{last}", "MqmSeverities")) { Count = 2 });
        reviewPart.Worksheet = review;

        // Settings: the check, the word count, the lists and the weights.
        var settingsPart = book.AddNewPart<WorksheetPart>();
        var rows = new List<Row>
        {
            Row(1, [Text(Marker, Bold), Number(Version)]),
            Row(2, [Text("Document"), Text(r.Document)]),
            Row(3, [Text("Termbase"), Text(r.Termbase)]),
            Row(4, [Text("Source language"), Text(r.SourceLanguage)]),
            Row(5, [Text("Target language"), Text(r.TargetLanguage)]),
            Row(6, [Text(WordsLabel), Number(Words(r))]),
            Row(8, [Text(CategoriesLabel, Bold)]),
        };
        uint at = 9;
        var firstCategory = at;
        foreach (var c in Categories) rows.Add(Row(at++, [Text(c)]));
        var lastCategory = at - 1;
        at++;
        rows.Add(Row(at++, [Text(SeveritiesLabel, Bold), Text("Weight", Bold)]));
        var firstSeverity = at;
        foreach (var (name, weight) in Severities) rows.Add(Row(at++, [Text(name), Number(weight)]));
        var lastSeverity = at - 1;
        settingsPart.Worksheet = new Worksheet(new Columns(Widths([45, 60])), new SheetData(rows));

        book.Workbook.Append(
            new Sheets(
                new Sheet { Name = ReviewSheet, SheetId = 1, Id = book.GetIdOfPart(reviewPart) },
                new Sheet { Name = SettingsSheet, SheetId = 2, Id = book.GetIdOfPart(settingsPart) }),
            new DefinedNames(
                new DefinedName($"{SettingsSheet}!$A${firstCategory}:$A${lastCategory}") { Name = "MqmCategories" },
                new DefinedName($"{SettingsSheet}!$A${firstSeverity}:$A${lastSeverity}") { Name = "MqmSeverities" },
                new DefinedName($"{ReviewSheet}!$A$1:${LastColumn}${last}") { Name = "_xlnm._FilterDatabase", LocalSheetId = 0, Hidden = true }));
        book.Workbook.Save();
        return path;
    }

    internal static string Outcome(TermOutcome o) => o switch
    {
        TermOutcome.Used => "used",
        TermOutcome.Inflected => "inflected",
        TermOutcome.Admitted => "admitted",
        _ => "not used",
    };

    internal static DataValidation ListOf(string range, string name) => new()
    {
        Type = DataValidationValues.List,
        AllowBlank = true,
        ShowErrorMessage = true,
        SequenceOfReferences = new ListValue<StringValue> { InnerText = range },
        Formula1 = new Formula1(name),
    };

    internal static IEnumerable<Column> Widths(int[] widths) =>
        widths.Select((w, i) => new Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = w, CustomWidth = true });

    internal static Row Row(uint index, IEnumerable<Cell> cells)
    {
        var row = new Row { RowIndex = index };
        var column = 0;
        foreach (var cell in cells)
        {
            cell.CellReference = $"{ColumnName(column++)}{index}";
            row.Append(cell);
        }
        return row;
    }

    internal static string ColumnName(int index)
    {
        var name = "";
        for (index++; index > 0; index = (index - 1) / 26) name = (char)('A' + (index - 1) % 26) + name;
        return name;
    }

    internal static Cell Text(string text, uint style = 0) =>
        new(new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve })) { DataType = CellValues.InlineString, StyleIndex = style };

    internal static Cell Number(int value) => new(new CellValue(value)) { DataType = CellValues.Number };

    /// <summary>Default, bold, and wrapped at the top.</summary>
    internal static Stylesheet Styles() => new(
        new Fonts(new Font(), new Font(new Bold())) { Count = 2 },
        new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
        new Borders(new Border()) { Count = 1 },
        new CellStyleFormats(new CellFormat()) { Count = 1 },
        new CellFormats(
            new CellFormat(),
            new CellFormat { FontId = 1, ApplyFont = true },
            new CellFormat(new Alignment { WrapText = true, Vertical = VerticalAlignmentValues.Top }) { ApplyAlignment = true }) { Count = 3 });
}
