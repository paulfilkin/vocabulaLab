using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace VocabulaLab.Checks;

/// <summary>Reviewed findings of one category and severity (the severity empty for Not an error without one).</summary>
public sealed record ReviewCount(string Category, string Severity, int Findings, double Penalty);

/// <summary>
/// A filled-in review workbook scored the MQM way: the penalty total (each finding's severity weight; Not an error
/// scores nothing), per 1,000 words, and the raw quality score 100 × (1 − penalty / evaluation word count).
/// </summary>
public sealed record ReviewResult(
    string Workbook,
    string Document,
    string Termbase,
    string SourceLanguage,
    string TargetLanguage,
    int Words,
    int Findings,
    IReadOnlyList<string> Unclassified,
    IReadOnlyList<ReviewCount> Counts,
    IReadOnlyList<(string Name, double Weight)> Severities,
    double? PassThreshold)
{
    public int Classified => Counts.Sum(c => c.Findings);
    public double Penalty => Counts.Sum(c => c.Penalty);
    public double? PerThousand => Words > 0 ? Penalty * 1000 / Words : null;
    public double? Score => Words > 0 ? 100 * (1 - Penalty / Words) : null;
    public int Count(string severity) => Counts.Where(c => c.Category != ReviewWorkbook.NotAnError && string.Equals(c.Severity, severity, StringComparison.OrdinalIgnoreCase)).Sum(c => c.Findings);

    /// <summary>Null without a threshold or a score.</summary>
    public bool? Passed => PassThreshold is { } t && Score is { } s ? s >= t : null;
}

/// <summary>Reads a review workbook (<see cref="ReviewWorkbook"/>) a person has filled in and scores it.</summary>
public static class ReviewSummary
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static ReviewResult Run(string workbook, double? passThreshold = null)
    {
        Check(workbook, passThreshold);
        return Open(workbook, book => Read(workbook, book, passThreshold));
    }

    /// <summary>Whether the file is the blind comparison workbook compare_translations writes (<see cref="CompareWorkbook"/>).</summary>
    public static bool IsComparison(string workbook) => MarkerOf(workbook) == CompareWorkbook.Marker;

    /// <summary>What the Settings sheet names the file as; null without a file or a Settings sheet.</summary>
    internal static string? MarkerOf(string workbook) =>
        File.Exists(workbook) ? Open(workbook, book => Sheet(book, ReviewWorkbook.SettingsSheet)?.Get(1, 0)) : null;

    /// <summary>Refuses a missing file and a threshold outside 0 to 100.</summary>
    internal static void Check(string workbook, double? passThreshold)
    {
        if (!File.Exists(workbook)) throw new CheckException($"The workbook {workbook} isn't there: give the full path of the .xlsx the after check, compare_translations or sample_term_check wrote.");
        if (passThreshold is < 0 or > 100) throw new CheckException("The pass threshold is a quality score from 0 to 100, such as 99.");
    }

    /// <summary>Opens a workbook shared, as Excel keeps a file it has open locked for writing only, and reads it.</summary>
    internal static T Open<T>(string workbook, Func<WorkbookPart, T> read)
    {
        try
        {
            using var stream = new FileStream(workbook, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = SpreadsheetDocument.Open(stream, false);
            return read(doc.WorkbookPart ?? throw NotReview(workbook));
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FileFormatException)
        {
            throw new CheckException($"{Path.GetFileName(workbook)} can't be read as an Excel workbook (.xlsx): {ex.Message}");
        }
    }

    /// <summary>The Settings sheet's categories and severity weights.</summary>
    internal static (List<string> Categories, List<(string Name, double Weight)> Severities) Lists(Grid settings, string workbook)
    {
        var categories = List(settings, ReviewWorkbook.CategoriesLabel).Select(r => settings.Get(r, 0)).ToList();
        var severities = new List<(string Name, double Weight)>();
        foreach (var r in List(settings, ReviewWorkbook.SeveritiesLabel))
        {
            if (!double.TryParse(settings.Get(r, 1), NumberStyles.Float, Invariant, out var weight))
                throw new CheckException($"Row {r} of the {ReviewWorkbook.SettingsSheet} sheet has no number for the weight of '{settings.Get(r, 0)}'.");
            severities.Add((settings.Get(r, 0), weight));
        }
        if (categories.Count == 0 || severities.Count == 0)
            throw new CheckException($"The {ReviewWorkbook.SettingsSheet} sheet of {Path.GetFileName(workbook)} has lost its list of categories or severities: use the workbook as it was written.");
        return (categories, severities);
    }

    private static ReviewResult Read(string workbook, WorkbookPart book, double? passThreshold)
    {
        var settings = Sheet(book, ReviewWorkbook.SettingsSheet) ?? throw NotReview(workbook);
        if (!string.Equals(settings.Get(1, 0), ReviewWorkbook.Marker, StringComparison.Ordinal)) throw NotReview(workbook);
        var review = Sheet(book, ReviewWorkbook.ReviewSheet)
            ?? throw new CheckException($"{Path.GetFileName(workbook)} has no {ReviewWorkbook.ReviewSheet} sheet: use the workbook as the after check wrote it.");

        var words = settings.Find(ReviewWorkbook.WordsLabel) is { } w && double.TryParse(settings.Get(w, 1), NumberStyles.Float, Invariant, out var n) && n >= 0
            ? (int)Math.Round(n)
            : throw new CheckException($"The {ReviewWorkbook.SettingsSheet} sheet has no number beside '{ReviewWorkbook.WordsLabel}'.");
        var (categories, severities) = Lists(settings, workbook);

        int Column(string name) => review.Header(name)
            ?? throw new CheckException($"The {ReviewWorkbook.ReviewSheet} sheet has no '{name}' column: use the workbook as the after check wrote it.");
        var (segment, entry, category, severity) = (Column("Segment"), Column("Entry"), Column("MQM category"), Column("Severity"));
        var file = review.Header("File"); // not in workbooks written before Studio projects were read

        var findings = 0;
        var unclassified = new List<string>();
        var counts = new Dictionary<(string, string), (int Findings, double Penalty)>();
        foreach (var r in review.Rows.Where(r => r > 1).Order())
        {
            var where = review.Get(r, segment);
            if (where.Length == 0 && review.Get(r, entry).Length == 0) continue;
            findings++;
            var c = Match(review.Get(r, category), categories, r, "category", ReviewWorkbook.CategoriesLabel);
            var s = Match(review.Get(r, severity), severities.Select(x => x.Name).ToList(), r, "severity", ReviewWorkbook.SeveritiesLabel);
            var notAnError = string.Equals(c, ReviewWorkbook.NotAnError, StringComparison.OrdinalIgnoreCase);
            if (c is null || (s is null && !notAnError))
            {
                var inFile = file is { } fc && review.Get(r, fc) is { Length: > 0 } name ? $" of {name}" : "";
                unclassified.Add($"row {r} (segment {where}{inFile})");
                continue;
            }
            var penalty = notAnError ? 0 : severities.First(x => x.Name == s).Weight;
            var key = (c, s ?? "");
            var (f, p) = counts.GetValueOrDefault(key);
            counts[key] = (f + 1, p + penalty);
        }

        string Setting(string label) => settings.Find(label) is { } row ? settings.Get(row, 1) : "";
        var list = counts
            .OrderBy(x => categories.FindIndex(c => c == x.Key.Item1))
            .ThenBy(x => severities.FindIndex(s => s.Name == x.Key.Item2))
            .Select(x => new ReviewCount(x.Key.Item1, x.Key.Item2, x.Value.Findings, x.Value.Penalty)).ToList();
        return new ReviewResult(workbook, Setting("Document"), Setting("Termbase"), Setting("Source language"), Setting("Target language"),
            words, findings, unclassified, list, severities, passThreshold);
    }

    /// <summary>The list's spelling of a value (any case); null when empty; refuses a value not in the list.</summary>
    internal static string? Match(string value, List<string> known, int row, string what, string label)
    {
        if (value.Length == 0) return null;
        return known.FirstOrDefault(k => string.Equals(k, value, StringComparison.OrdinalIgnoreCase))
            ?? throw new CheckException($"Row {row} of the {ReviewWorkbook.ReviewSheet} sheet has the {what} '{value}', which isn't in the {ReviewWorkbook.SettingsSheet} sheet's {label} list: pick one from the list.");
    }

    /// <summary>The rows under a label in column A, down to the first empty one.</summary>
    internal static IEnumerable<int> List(Grid g, string label)
    {
        if (g.Find(label) is not { } start) yield break;
        for (var r = start + 1; g.Get(r, 0).Length > 0; r++) yield return r;
    }

    internal static CheckException NotReview(string workbook) =>
        new($"{Path.GetFileName(workbook)} isn't a vocabulaLab review workbook: give the .xlsx that check_document's after mode, compare_translations or sample_term_check wrote.");

    internal static Grid? Sheet(WorkbookPart book, string name)
    {
        var sheet = book.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault(s => string.Equals(s.Name?.Value, name, StringComparison.OrdinalIgnoreCase));
        if (sheet?.Id?.Value is not { } id || book.GetPartById(id) is not WorksheetPart part) return null;
        var shared = book.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        var grid = new Grid();
        var rowIndex = 0;
        foreach (var row in part.Worksheet.Descendants<Row>())
        {
            rowIndex = row.RowIndex?.Value is { } ri ? (int)ri : rowIndex + 1;
            var column = -1;
            foreach (var cell in row.Elements<Cell>())
            {
                column = cell.CellReference?.Value is { } reference ? ColumnOf(reference) : column + 1;
                var text = Text(cell, shared).Trim();
                if (text.Length > 0) grid.Cells[(rowIndex, column)] = text;
            }
        }
        return grid;
    }

    private static string Text(Cell cell, List<string> shared)
    {
        if (cell.DataType?.Value == CellValues.InlineString) return cell.InlineString?.InnerText ?? "";
        var value = cell.CellValue?.Text ?? "";
        if (cell.DataType?.Value == CellValues.SharedString)
            return int.TryParse(value, NumberStyles.Integer, Invariant, out var i) && i >= 0 && i < shared.Count ? shared[i] : "";
        if (cell.DataType?.Value == CellValues.Boolean) return value == "1" ? "TRUE" : "FALSE";
        return value;
    }

    /// <summary>The zero-based column of a reference such as AB12.</summary>
    internal static int ColumnOf(string reference)
    {
        var column = 0;
        foreach (var ch in reference.TakeWhile(char.IsLetter)) column = column * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        return column - 1;
    }

    /// <summary>A sheet's non-empty cells by one-based row and zero-based column.</summary>
    internal sealed class Grid
    {
        public Dictionary<(int Row, int Column), string> Cells { get; } = [];
        public IEnumerable<int> Rows => Cells.Keys.Select(k => k.Row).Distinct();
        public string Get(int row, int column) => Cells.GetValueOrDefault((row, column), "");

        /// <summary>The first row whose column A is the label.</summary>
        public int? Find(string label) => Cells.Where(c => c.Key.Column == 0 && string.Equals(c.Value, label, StringComparison.OrdinalIgnoreCase))
            .Select(c => (int?)c.Key.Row).Min();

        public int? Header(string name) => Cells.Where(c => c.Key.Row == 1 && string.Equals(c.Value, name, StringComparison.OrdinalIgnoreCase))
            .Select(c => (int?)c.Key.Column).Min();
    }
}
