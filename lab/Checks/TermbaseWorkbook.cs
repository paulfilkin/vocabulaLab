using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace VocabulaLab.Checks;

/// <summary>
/// The workbook beside a termbase check's report (#122): a row for every entry with a term in the language, those never
/// found too, to sort and filter in Excel.  Its rows are written one at a time, as a termbase can have tens of thousands
/// of entries.
/// </summary>
public static class TermbaseWorkbook
{
    public const string EntriesSheet = "Entries";
    public const string AboutSheet = "About";

    public static readonly string[] Columns =
    [
        "Entry", "Terms", "Occurrences", "As in the termbase", "In another form", "Segments", "Texts", "Found", "Terms found", "Only by a forbidden term", "Forbidden terms found",
        "First text", "First segment", "Words in the shortest term", "Number of terms", "Part of speech", "Subject field", "Term type",
    ];

    /// <summary>The most characters Excel takes in a cell.</summary>
    private const int LongestCell = 32767;

    /// <summary>Writes the workbook to a path; returns the path.</summary>
    public static string Write(TermbaseCheckResult r, string path)
    {
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        book.Workbook = new Workbook();
        book.AddNewPart<WorkbookStylesPart>().Stylesheet = ReviewWorkbook.Styles();

        var range = $"A1:{ReviewWorkbook.ColumnName(Columns.Length - 1)}{Math.Max(2, r.Entries.Count + 1).ToString(CultureInfo.InvariantCulture)}";
        var entries = book.AddNewPart<WorksheetPart>();
        using (var writer = OpenXmlWriter.Create(entries))
        {
            writer.WriteStartElement(new Worksheet());
            writer.WriteElement(new SheetViews(new SheetView(new Pane { HorizontalSplit = 2, VerticalSplit = 1, TopLeftCell = "C2", ActivePane = PaneValues.BottomRight, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 }));
            writer.WriteElement(new Columns(ReviewWorkbook.Widths([8, 40, 12, 18, 15, 10, 8, 18, 40, 23, 30, 30, 14, 26, 17, 18, 30, 18])));
            writer.WriteStartElement(new SheetData());
            writer.WriteElement(ReviewWorkbook.Row(1, Columns.Select(c => ReviewWorkbook.Text(c, ReviewWorkbook.Bold))));
            uint n = 2;
            foreach (var e in r.Entries.OrderByDescending(e => e.Occurrences).ThenBy(e => e.Entry)) writer.WriteElement(ReviewWorkbook.Row(n++, Cells(e)));
            writer.WriteEndElement();
            writer.WriteElement(new AutoFilter { Reference = range });
            writer.WriteEndElement();
        }

        var about = book.AddNewPart<WorksheetPart>();
        about.Worksheet = new Worksheet(new Columns(ReviewWorkbook.Widths([28, 110])),
            new SheetData(About(r).Select((row, i) => ReviewWorkbook.Row((uint)i + 1, [ReviewWorkbook.Text(row.Name, ReviewWorkbook.Bold), Cut(row.Text, ReviewWorkbook.Wrap)]))));

        book.Workbook.Append(
            new Sheets(
                new Sheet { Name = EntriesSheet, SheetId = 1, Id = book.GetIdOfPart(entries) },
                new Sheet { Name = AboutSheet, SheetId = 2, Id = book.GetIdOfPart(about) }),
            new DefinedNames(new DefinedName($"{EntriesSheet}!{Absolute(range)}") { Name = "_xlnm._FilterDatabase", LocalSheetId = 0, Hidden = true }));
        book.Workbook.Save();
        return path;
    }

    private static IEnumerable<Cell> Cells(EntryCount e) =>
    [
        ReviewWorkbook.Number(e.Entry), Cut(string.Join("; ", e.Terms.Select(Report.SpellingsText))),
        ReviewWorkbook.Number(e.Occurrences), ReviewWorkbook.Number(e.AsItIs), ReviewWorkbook.Number(e.OtherForm), ReviewWorkbook.Number(e.Segments), ReviewWorkbook.Number(e.Texts),
        Cut(TermbaseCheckResult.FrequencyOf(e.Occurrences)), Cut(Report.FoundTerms(e)), Cut(e.OnlyForbidden ? "yes" : ""),
        Cut(string.Join("; ", e.Terms.Where(t => t.Status == TermStatus.Forbidden && t.Occurrences > 0).Select(Report.SpellingsText))),
        Cut(e.First?.Text ?? ""), Cut(e.First?.Location ?? ""), ReviewWorkbook.Number(e.ShortestWords), ReviewWorkbook.Number(e.Terms.Count),
        Cut(string.Join("; ", e.PartsOfSpeech)), Cut(string.Join("; ", e.SubjectFields)), Cut(string.Join("; ", e.TermTypes)),
    ];

    /// <summary>What was checked, and what the columns mean.</summary>
    private static IEnumerable<(string Name, string Text)> About(TermbaseCheckResult r) =>
    [
        ("Termbase", r.Termbase),
        ("Language", r.Language),
        ("Texts given", string.Join("; ", r.Given)),
        ("Texts read", r.Texts.Count.ToString("N0", CultureInfo.InvariantCulture)),
        ("Segments", r.Segments.ToString("N0", CultureInfo.InvariantCulture)),
        ("Words", r.WordsCounted ? r.Words.ToString("N0", CultureInfo.InvariantCulture) : "not counted, as the language is written without spaces between words"),
        ("Entries", $"The {EntriesSheet} sheet has a row for every entry with a term in the language, the most frequent first."),
        ("Terms", "The entry's terms in the language.  Spellings of one term that differ only in case, a space or a hyphen are together, with a slash between them."),
        ("Occurrences", "How often the texts have any of the entry's terms.  A term inside a longer one of the same entry counts as the longer one."),
        ("As in the termbase", "The occurrences in the termbase's own form.  A capital letter makes no difference, except in an abbreviation such as IT or AIDS."),
        ("In another form", "The occurrences in another form of the term, such as its plural.  It is a word with the same stem, which can be another word: regulator for regulation."),
        ("Found", "The entries by how often they are found."),
        ("Only by a forbidden term", "yes: the texts have the entry only by a term that is deprecated or superseded."),
        ("First text, First segment", "Where the entry is first."),
        ("Not found", "An entry that isn't found isn't a bad entry: it can be rare or new, or be there to steer writers, and the texts can be too few or the wrong ones for it."),
    ];

    /// <summary>A text cell, cut where Excel would refuse the file, and never between the two halves of a character.</summary>
    private static Cell Cut(string text, uint style = 0) => ReviewWorkbook.Text(text.Length <= LongestCell ? text
        : string.Concat(text.AsSpan(0, char.IsHighSurrogate(text[LongestCell - 2]) ? LongestCell - 2 : LongestCell - 1), "…"), style);

    private static string Absolute(string range) => string.Join(':', range.Split(':').Select(c => $"${c.TrimEnd("0123456789".ToCharArray())}${c.TrimStart("ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray())}"));
}
