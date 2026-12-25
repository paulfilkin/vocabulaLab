using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Vocabula.Terminology.Search;
using static VocabulaLab.Checks.ReviewWorkbook;

namespace VocabulaLab.Checks;

/// <summary>
/// The blind review workbook <c>compare_translations</c> writes (Open XML SDK).  The Review sheet has each segment
/// translated in both files, one row per version, the versions called A and B at random per segment, and three MQM
/// category and severity slots for a person to fill in; versions that are the same have one row.  The Key sheet, very
/// hidden, says which translation each A and B is, with each segment's words and term outcomes and the random seed.
/// The Settings sheet has the categories and the severity weights.  <see cref="CompareReview"/> reads it back.
/// </summary>
public static class CompareWorkbook
{
    /// <summary>Settings!A1: what names the file as a comparison review workbook; B1 its version.</summary>
    public const string Marker = "vocabulaLab comparison review workbook";
    public const int Version = 1;

    public const string KeySheet = "Key";
    public const string Same = "Same";
    public const int Slots = 3;

    /// <summary>Key labels in column A.</summary>
    public const string SeedLabel = "Seed", FirstLabel = "First", SecondLabel = "Second";

    /// <summary>MQM Core's dimensions and error types, and "Not an error" for a version without errors.</summary>
    public static readonly string[] Categories =
    [
        "Terminology: inconsistent with terminology resource",
        "Terminology: inconsistent use of terminology",
        "Terminology: wrong term",
        "Accuracy: mistranslation",
        "Accuracy: overtranslation",
        "Accuracy: undertranslation",
        "Accuracy: addition",
        "Accuracy: omission",
        "Accuracy: do not translate",
        "Accuracy: untranslated",
        "Linguistic conventions: grammar",
        "Linguistic conventions: punctuation",
        "Linguistic conventions: spelling",
        "Linguistic conventions: unintelligible",
        "Linguistic conventions: character encoding",
        "Linguistic conventions: textual conventions",
        "Style: organizational style",
        "Style: third-party style",
        "Style: inconsistent with external reference",
        "Style: language register",
        "Style: awkward style",
        "Style: unidiomatic style",
        "Style: inconsistent style",
        "Locale conventions: number format",
        "Locale conventions: currency format",
        "Locale conventions: measurement format",
        "Locale conventions: time format",
        "Locale conventions: date format",
        "Locale conventions: address format",
        "Locale conventions: telephone format",
        "Locale conventions: shortcut key",
        "Audience appropriateness: culture-specific reference",
        "Audience appropriateness: offensive",
        "Design and markup: layout",
        "Design and markup: markup tag",
        "Design and markup: truncation or text expansion",
        "Design and markup: missing text",
        "Design and markup: link or cross-reference",
        NotAnError,
    ];

    /// <summary>The Review sheet's columns.</summary>
    public static readonly string[] Columns =
    [
        "Segment", "Source", TermsColumn, "Version", "Target",
        .. Enumerable.Range(1, Slots).SelectMany(i => new[] { $"Category {i}", $"Severity {i}" }),
        "Note",
    ];

    /// <summary>What separates entries in the Review sheet's Termbase terms, and their numbers on the Key sheet.</summary>
    public const string Separator = "; ";

    /// <summary>The Review sheet's column with the terms of each entry in the segment.</summary>
    public const string TermsColumn = "Termbase terms";

    /// <summary>The Key sheet's last column: the numbers of the entries in the segment.  Not in workbooks written before #78.</summary>
    public const string EntriesColumn = "Entries";

    /// <summary>The Key sheet's table columns.</summary>
    public static readonly string[] KeyColumns =
        ["Segment", "A", "First location", "Second location", "Words", "Term pairs", "Preferred (first)", "Preferred (second)", EntriesColumn];

    /// <summary>The columns of the Key sheet's second table, under the segments: each entry's number, and its terms as on the Review sheet.</summary>
    public const string EntryLabel = "Entry", EntryTermsLabel = "Terms";

    /// <summary>Why a workbook from before #78 has no entries: its terms changed in these segments.</summary>
    internal static string EntriesUnread(IReadOnlyList<string> segments) =>
        $"the entries can't be read, as the {TermsColumn} column doesn't match the Key sheet's count, or isn't the same for A and B, in segment{(segments.Count == 1 ? "" : "s")} {string.Join(", ", segments)}.";

    /// <summary>The Key's A column: A is the first translation, the second, or both versions are the same.</summary>
    public const string AFirst = "first", ASecond = "second", ASame = "same";

    /// <summary>The segments a person reviews: those translated in both files.</summary>
    public static IReadOnlyList<ComparePair> ToReview(CompareResult r) => r.Pairs.Where(p => p.Translated).ToList();

    /// <summary>Writes the workbook to a path; returns the path.  The seed makes the A and B choice repeatable; a random one otherwise.</summary>
    public static string Write(CompareResult r, string path, int? seed = null)
    {
        var used = seed ?? Random.Shared.Next();
        var random = new Random(used);
        var pairs = ToReview(r);
        var entries = r.Entries.ToDictionary(e => e.Entry, e => $"{string.Join(" / ", e.SourceTerms)} → {string.Join(" / ", e.Preferred)}");
        var listed = new SortedSet<int>();
        var findings = r.Findings.ToLookup(f => (f.FirstLocation, f.SecondLocation));

        using var doc = SpreadsheetDocument.Create(path, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        book.Workbook = new Workbook();
        book.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();

        var review = new SheetData(Row(1, Columns.Select(c => Text(c, ReviewWorkbook.Bold))));
        var key = new List<Row>
        {
            Row(1, [Text(SeedLabel, ReviewWorkbook.Bold), Number(used)]),
            Row(2, [Text(FirstLabel), Text(r.FirstLabel), Text(r.First)]),
            Row(3, [Text(SecondLabel), Text(r.SecondLabel), Text(r.Second)]),
            Row(5, KeyColumns.Select(c => Text(c, ReviewWorkbook.Bold))),
        };
        uint row = 2, keyRow = 6;
        var words = 0;
        for (var i = 0; i < pairs.Count; i++)
        {
            var p = pairs[i];
            var segment = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var found = findings[(p.FirstLocation, p.SecondLocation)].ToList();
            var mine = found.Select(f => f.Entry).Distinct().Where(entries.ContainsKey).ToList();
            var terms = string.Join(Separator, mine.Select(e => entries[e]));
            listed.UnionWith(mine);
            var count = TermKey.Words(p.Source).Count;
            words += count;

            string a;
            if (string.Equals(p.FirstTarget, p.SecondTarget, StringComparison.Ordinal))
            {
                a = ASame;
                review.Append(Row(row++, [Text(segment), Text(p.Source, Wrap), Text(terms, Wrap), Text(Same), Text(p.FirstTarget!, Wrap)]));
            }
            else
            {
                var firstIsA = random.Next(2) == 0;
                a = firstIsA ? AFirst : ASecond;
                review.Append(Row(row++, [Text(segment), Text(p.Source, Wrap), Text(terms, Wrap), Text("A"), Text((firstIsA ? p.FirstTarget : p.SecondTarget)!, Wrap)]));
                review.Append(Row(row++, [Text(segment), Text(p.Source, Wrap), Text(terms, Wrap), Text("B"), Text((firstIsA ? p.SecondTarget : p.FirstTarget)!, Wrap)]));
            }
            key.Add(Row(keyRow++, [Text(segment), Text(a), Text(p.FirstLocation), Text(p.SecondLocation), Number(count), Number(found.Count),
                Number(found.Count(f => f.First.Rank == 3)), Number(found.Count(f => f.Second.Rank == 3)), Text(string.Join(Separator, mine))]));
        }
        // An empty row ends the segments, for an earlier version reading them too.
        keyRow++;
        key.Add(Row(keyRow++, [Text(EntryLabel, ReviewWorkbook.Bold), Text(EntryTermsLabel, ReviewWorkbook.Bold)]));
        foreach (var e in listed) key.Add(Row(keyRow++, [Number(e), Text(entries[e])]));

        var last = Math.Max(2, row - 1);
        var categoryRanges = string.Join(" ", Enumerable.Range(0, Slots).Select(s => Range(5 + 2 * s, last)));
        var severityRanges = string.Join(" ", Enumerable.Range(0, Slots).Select(s => Range(6 + 2 * s, last)));
        var lastColumn = ColumnName(Columns.Length - 1);
        var reviewPart = book.AddNewPart<WorksheetPart>();
        reviewPart.Worksheet = new Worksheet(
            new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 }),
            new Columns(Widths([9, 45, 30, 8, 45, 32, 10, 32, 10, 32, 10, 40])),
            review,
            new AutoFilter { Reference = $"A1:{lastColumn}{last}" },
            new DataValidations(ListOf(categoryRanges, "MqmCategories"), ListOf(severityRanges, "MqmSeverities")) { Count = 2 });

        var rows = new List<Row>
        {
            Row(1, [Text(Marker, ReviewWorkbook.Bold), Number(Version)]),
            Row(2, [Text("First translation"), Text($"{r.FirstLabel} ({r.First})")]),
            Row(3, [Text("Second translation"), Text($"{r.SecondLabel} ({r.Second})")]),
            Row(4, [Text("Termbase"), Text(r.Termbase)]),
            Row(5, [Text("Source language"), Text(r.SourceLanguage)]),
            Row(6, [Text("Target language"), Text(r.TargetLanguage)]),
            Row(7, [Text(WordsLabel), Number(words)]),
            Row(9, [Text(CategoriesLabel, ReviewWorkbook.Bold)]),
        };
        uint at = 10;
        var firstCategory = at;
        foreach (var c in Categories) rows.Add(Row(at++, [Text(c)]));
        var lastCategory = at - 1;
        at++;
        rows.Add(Row(at++, [Text(SeveritiesLabel, ReviewWorkbook.Bold), Text("Weight", ReviewWorkbook.Bold)]));
        var firstSeverity = at;
        foreach (var (name, weight) in Severities) rows.Add(Row(at++, [Text(name), Number(weight)]));
        var lastSeverity = at - 1;
        var settingsPart = book.AddNewPart<WorksheetPart>();
        settingsPart.Worksheet = new Worksheet(new Columns(Widths([50, 70])), new SheetData(rows));

        var keyPart = book.AddNewPart<WorksheetPart>();
        keyPart.Worksheet = new Worksheet(new Columns(Widths([12, 18, 40, 40, 8, 10, 16, 18, 20])), new SheetData(key));

        book.Workbook.Append(
            new Sheets(
                new Sheet { Name = ReviewSheet, SheetId = 1, Id = book.GetIdOfPart(reviewPart) },
                new Sheet { Name = SettingsSheet, SheetId = 2, Id = book.GetIdOfPart(settingsPart) },
                new Sheet { Name = KeySheet, SheetId = 3, Id = book.GetIdOfPart(keyPart), State = SheetStateValues.VeryHidden }),
            new DefinedNames(
                new DefinedName($"{SettingsSheet}!$A${firstCategory}:$A${lastCategory}") { Name = "MqmCategories" },
                new DefinedName($"{SettingsSheet}!$A${firstSeverity}:$A${lastSeverity}") { Name = "MqmSeverities" },
                new DefinedName($"{ReviewSheet}!$A$1:${lastColumn}${last}") { Name = "_xlnm._FilterDatabase", LocalSheetId = 0, Hidden = true }));
        book.Workbook.Save();
        return path;
    }

    private static string Range(int column, uint last) => $"{ColumnName(column)}2:{ColumnName(column)}{last}";
}
