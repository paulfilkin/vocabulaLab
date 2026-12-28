using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace VocabulaLab.Checks;

/// <summary>
/// The workbook beside a termbase check's report (#122): a row for every entry with a term in the language, those never
/// found too, to sort and filter in Excel.  Its rows are written one at a time, as a termbase can have tens of thousands
/// of entries.  With a target language (#123), more columns have what the translations have for each entry.  The terms no
/// entry covers (#124) have a sheet of their own, and so do those of them that occur once.
/// </summary>
public static class TermbaseWorkbook
{
    public const string EntriesSheet = "Entries";
    public const string MissingSheet = "Missing terms";
    public const string OnceSheet = "Found once";
    public const string AboutSheet = "About";

    public static readonly string[] Columns =
    [
        "Entry", "Terms", "Occurrences", "As in the termbase", "In another form", "Segments", "Texts", "Found", "Terms found", "Only by a forbidden term", "Forbidden terms found",
        "First text", "First segment", "Words in the shortest term", "Number of terms", "Part of speech", "Subject field", "Term type",
    ];

    /// <summary>The columns that follow those when there is a target language.</summary>
    public static readonly string[] TranslationColumns =
    [
        "Preferred target terms", "Translated segments", "With the preferred term", "Share (%)", "Preferred term in another form", "With an admitted term", "With only a forbidden term",
        "With none", "Forbidden beside another", "To review", "Not checked", "Source in another form", "Same source term as entry",
        "First text without it", "First segment without it", "Its source", "Its translation",
    ];

    /// <summary>The columns of the missing terms, and those that follow when there is a target language.</summary>
    public static readonly string[] MissingColumns = ["Term", "Words", "Occurrences", "Segments", "Texts", "Forms", "First text", "First segment", "Its text"];
    public static readonly string[] SuggestedColumns =
        ["Its translation", "Translated segments", "Suggested translation 1", "Segments with both 1", "Suggested translation 2", "Segments with both 2", "Suggested translation 3", "Segments with both 3"];

    /// <summary>The columns of the missing terms that occur once, and the one that follows when there is a target language.</summary>
    public static readonly string[] OnceColumns = ["Term", "Words", "Text", "Segment", "Its text"];
    public const string OnceTranslation = "Its translation";

    /// <summary>The most characters Excel takes in a cell.</summary>
    private const int LongestCell = 32767;

    /// <summary>Writes the workbook to a path; returns the path.</summary>
    public static string Write(TermbaseCheckResult r, string path)
    {
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        var translations = r.TargetLanguage is not null;
        var sheets = new List<(string Name, WorksheetPart Part, string? Range)>
        {
            List(book, EntriesSheet, translations ? [.. Columns, .. TranslationColumns] : Columns,
                [8, 40, 12, 18, 15, 10, 8, 18, 40, 23, 30, 30, 14, 26, 17, 18, 30, 18, .. translations ? new[] { 40, 20, 23, 11, 30, 22, 27, 11, 24, 11, 30, 23, 26, 30, 24, 60, 60 } : []],
                frozen: 2, r.Entries.Count, r.Entries.OrderByDescending(e => e.Occurrences).ThenBy(e => e.Entry).Select(e => e.Translations is { } t ? Cells(e).Concat(Cells(t)) : Cells(e))),
        };
        if (r.Missing is { } missing)
        {
            sheets.Add(List(book, MissingSheet, translations ? [.. MissingColumns, .. SuggestedColumns] : MissingColumns,
                [40, 8, 13, 11, 8, 40, 30, 14, 60, .. translations ? new[] { 60, 20, 40, 20, 40, 20, 40, 20 } : []],
                frozen: 1, missing.Missing.Count, missing.Missing.Select(m => MissingCells(m, translations))));
            if (missing.Once is { } once)
                sheets.Add(List(book, OnceSheet, translations ? [.. OnceColumns, OnceTranslation] : OnceColumns, [40, 8, 30, 14, 60, .. translations ? new[] { 60 } : []],
                    frozen: 1, once.Count, once.Select(m => OnceCells(m, translations))));
        }

        Finish(book, sheets, AboutSheet, About(r));
        return path;
    }

    /// <summary>Writes the sheet that explains the others and the workbook itself, once the lists are there.</summary>
    internal static void Finish(WorkbookPart book, List<(string Name, WorksheetPart Part, string? Range)> sheets, string aboutSheet, IEnumerable<(string Name, string Text)> rows)
    {
        book.Workbook = new Workbook();
        book.AddNewPart<WorkbookStylesPart>().Stylesheet = ReviewWorkbook.Styles();
        var about = book.AddNewPart<WorksheetPart>();
        about.Worksheet = new Worksheet(new Columns(ReviewWorkbook.Widths([28, 110])),
            new SheetData(rows.Select((row, i) => ReviewWorkbook.Row((uint)i + 1, [ReviewWorkbook.Text(row.Name, ReviewWorkbook.Bold), Cut(row.Text, ReviewWorkbook.Wrap)]))));
        sheets.Add((aboutSheet, about, null));

        book.Workbook.Append(
            new Sheets(sheets.Select((s, i) => new Sheet { Name = s.Name, SheetId = (uint)i + 1, Id = book.GetIdOfPart(s.Part) })),
            new DefinedNames(sheets.Select((s, i) => (s.Name, s.Range, Index: (uint)i)).Where(s => s.Range is not null)
                .Select(s => new DefinedName($"'{s.Name}'!{Absolute(s.Range!)}") { Name = "_xlnm._FilterDatabase", LocalSheetId = s.Index, Hidden = true })));
        book.Workbook.Save();
    }

    /// <summary>A sheet with a row for each item under its column names, which stay in view with the first columns, and a filter on them all.</summary>
    internal static (string Name, WorksheetPart Part, string? Range) List(WorkbookPart book, string name, string[] columns, int[] widths, int frozen, int count, IEnumerable<IEnumerable<Cell>> rows)
    {
        var range = $"A1:{ReviewWorkbook.ColumnName(columns.Length - 1)}{Math.Max(2, count + 1).ToString(CultureInfo.InvariantCulture)}";
        var part = book.AddNewPart<WorksheetPart>();
        using var writer = OpenXmlWriter.Create(part);
        writer.WriteStartElement(new Worksheet());
        writer.WriteElement(new SheetViews(new SheetView(new Pane { HorizontalSplit = frozen, VerticalSplit = 1, TopLeftCell = $"{ReviewWorkbook.ColumnName(frozen)}2", ActivePane = PaneValues.BottomRight, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 }));
        writer.WriteElement(new Columns(ReviewWorkbook.Widths(widths)));
        writer.WriteStartElement(new SheetData());
        writer.WriteElement(ReviewWorkbook.Row(1, columns.Select(c => ReviewWorkbook.Text(c, ReviewWorkbook.Bold))));
        uint n = 2;
        foreach (var row in rows) writer.WriteElement(ReviewWorkbook.Row(n++, row));
        writer.WriteEndElement();
        writer.WriteElement(new AutoFilter { Reference = range });
        writer.WriteEndElement();
        return (name, part, range);
    }

    private static IEnumerable<Cell> MissingCells(MissingTerm m, bool translations)
    {
        Cell[] cells =
        [
            Cut(m.Term), ReviewWorkbook.Number(m.Words), ReviewWorkbook.Number(m.Occurrences), ReviewWorkbook.Number(m.Segments), ReviewWorkbook.Number(m.Files),
            Cut(string.Join("; ", m.Forms)), Cut(m.SampleFile), Cut(m.SampleLocation), Cut(m.Sample),
        ];
        if (!translations) return cells;
        // Three pairs of columns: those without a suggestion are empty.
        return cells.Append(Cut(m.SampleTranslation ?? "")).Append(ReviewWorkbook.Number(m.Translated))
            .Concat(Enumerable.Range(0, 3).SelectMany(i => i < m.Suggested.Count ? new[] { Cut(m.Suggested[i].Text), ReviewWorkbook.Number(m.Suggested[i].Segments) } : [Cut(""), Cut("")]));
    }

    private static IEnumerable<Cell> OnceCells(MissingTerm m, bool translations)
    {
        Cell[] cells = [Cut(m.Term), ReviewWorkbook.Number(m.Words), Cut(m.SampleFile), Cut(m.SampleLocation), Cut(m.Sample)];
        return translations ? cells.Append(Cut(m.SampleTranslation ?? "")) : cells;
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

    /// <summary>What the translations have for an entry.  An entry that isn't in them, or can't be checked, has no counts, so that a filter on them doesn't find it.</summary>
    private static IEnumerable<Cell> Cells(EntryTranslations t)
    {
        Cell Count(int n) => t.Share is null ? Cut("") : ReviewWorkbook.Number(n);
        return
        [
            Cut(string.Join("; ", t.Preferred)), ReviewWorkbook.Number(t.Segments), Count(t.WithPreferred),
            t.Share is { } share ? new Cell(new CellValue(Math.Round(100 * share, 1))) { DataType = CellValues.Number } : Cut(""),
            Count(t.Inflected), Count(t.Admitted), Count(t.OnlyForbidden), Count(t.None), Count(t.ForbiddenBeside),
            Cut(t.ToReview ? "yes" : ""), Cut(t.Unchecked ?? ""), ReviewWorkbook.Number(t.SourceInOtherForm),
            Cut(string.Join(", ", t.SameTerm.Select(e => e.ToString(CultureInfo.InvariantCulture)))),
            Cut(t.Missed.Count == 0 ? "" : t.Missed[0].Text), Cut(t.Missed.Count == 0 ? "" : t.Missed[0].Location),
            Cut(t.Missed.Count == 0 ? "" : t.Missed[0].Segment), Cut(t.Missed.Count == 0 ? "" : t.Missed[0].Translation),
        ];
    }

    /// <summary>What was checked, and what the columns mean.</summary>
    private static IEnumerable<(string Name, string Text)> About(TermbaseCheckResult r) => AboutTexts(r).Concat(r.TargetLanguage is null ? [] : AboutTranslations(r)).Concat(r.Missing is null ? [] : AboutMissing(r));

    private static IEnumerable<(string Name, string Text)> AboutMissing(TermbaseCheckResult r)
    {
        yield return ($"{MissingSheet} sheet", "The terms that occur at least twice in the texts and that no entry covers, the most frequent first.  They are found by how often their words recur, not judged: some won't be terms.  Filter the words to look at the longer ones, which are terms more often.");
        yield return ("Words of a missing term", "How many it has, or how many characters in Chinese.");
        yield return ("Forms of a missing term", "Every form of it in the texts, the most frequent first.  They are counted together.");
        if (r.TargetLanguage is not null)
            yield return ("Suggested translations", "Up to three for each term, found by the translated segments that have both, the best first.  The number beside one is of those segments, out of the term's translated segments.  They aren't judged either: some will be wrong.");
        if (r.Missing!.Once is not null)
            yield return ($"{OnceSheet} sheet", $"The terms that occur once, of one to {MissingTerms.MostWordsOnce} words, the shortest first.  A term that is inside a longer sequence of words is not among them.  Many won't be terms.{(r.TargetLanguage is null ? "" : "  They have no suggested translations, as that takes two segments with both.")}");
    }

    private static IEnumerable<(string Name, string Text)> AboutTranslations(TermbaseCheckResult r) =>
    [
        ("Target language", r.TargetLanguage!),
        ("Preferred target terms", "The terms the translations are expected to have for the entry."),
        ("Translated segments", "The translated segments whose source has the entry, each counted once.  Drafts and rejected segments of a Studio file aren't counted, unless they are locked."),
        ("With the preferred term", "Those whose translation has a preferred term, in the termbase's form or in another one.  The share is of all the translated segments with the entry."),
        ("With an admitted term, with only a forbidden term, with none", "The other translated segments with the entry.  With those that have the preferred term, they add up to all of them."),
        ("Forbidden beside another", "The segments with a forbidden term beside a preferred or admitted one.  They are counted with that one too."),
        ("To review", $"yes: the preferred term is in fewer than 50% of at least {EntryTranslations.FewestSegments} translated segments.  Filter the share and the segments for other limits.  A low share isn't proof against the entry: the translation can have a pronoun, a shorter form or a right synonym."),
        ("Not checked", "Why the entry can't be checked."),
        ("Source in another form", "The translated segments whose source has the entry only in another form, which can be another word."),
        ("Same source term as entry", "The other entries with one of this entry's terms.  Where the text means one of those, this entry's target term isn't expected."),
        ("First text without it", "Where the first translated segment without the preferred term is, with its source and its translation."),
    ];

    private static IEnumerable<(string Name, string Text)> AboutTexts(TermbaseCheckResult r) =>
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
    internal static Cell Cut(string text, uint style = 0) => ReviewWorkbook.Text(text.Length <= LongestCell ? text
        : string.Concat(text.AsSpan(0, char.IsHighSurrogate(text[LongestCell - 2]) ? LongestCell - 2 : LongestCell - 1), "…"), style);

    private static string Absolute(string range) => string.Join(':', range.Split(':').Select(c => $"${c.TrimEnd("0123456789".ToCharArray())}${c.TrimStart("ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray())}"));
}
