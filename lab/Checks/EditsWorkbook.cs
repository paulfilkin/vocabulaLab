using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace VocabulaLab.Checks;

/// <summary>
/// The workbook beside the report on edited versions (#136): a row for every place that wasn't kept in one of them, with
/// the source and all the versions, and a row for every entry, to sort and filter in Excel.
/// </summary>
public static class EditsWorkbook
{
    public const string PlacesSheet = "Places not kept";
    public const string EntriesSheet = "Entries";
    public const string AboutSheet = "About";

    /// <summary>The first columns of the places.  Each version follows with its own, and then the reference.</summary>
    public static readonly string[] Columns =
        ["File", "Segment", "Entry", "Source term", "Preferred target terms", "Admitted target terms", "Forbidden target terms", "Source", "Machine translation: term", "Machine translation"];

    /// <summary>What follows a version's name in the names of its columns; its text has the name by itself.</summary>
    public const string OutcomeColumn = ": outcome", TermColumn = ": term";

    /// <summary>The first columns of the entries.  Each version follows with a column for each outcome.</summary>
    public static readonly string[] EntryColumns = ["Entry", "Source terms", "Preferred target terms", "Places"];

    /// <summary>Writes the workbook to a path; returns the path.</summary>
    public static string Write(EditsResult r, string path)
    {
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        var terms = r.Entries.ToDictionary(e => e.Entry);
        var places = r.Places.Where(p => p.NotKept).ToList();
        var outcomes = Enum.GetValues<EditOutcome>();
        TermbaseWorkbook.Finish(book,
        [
            TermbaseWorkbook.List(book, PlacesSheet,
                [.. Columns, .. r.Versions.SelectMany(v => new[] { v.Label + OutcomeColumn, v.Label + TermColumn, v.Label }), .. r.Reference is null ? [] : new[] { "Reference" + TermColumn, "Reference" }],
                [24, 12, 8, 24, 30, 30, 30, 60, 34, 60, .. r.Versions.SelectMany(_ => new[] { 24, 34, 60 }), .. r.Reference is null ? [] : new[] { 34, 60 }],
                frozen: 4, places.Count, places.Select(p => Cells(p, terms[p.Entry], r.Reference is not null))),
            TermbaseWorkbook.List(book, EntriesSheet,
                [.. EntryColumns, .. r.Versions.SelectMany(v => outcomes.Select(o => $"{v.Label}: {Lower(o)}"))],
                [8, 40, 40, 10, .. r.Versions.SelectMany(_ => outcomes.Select(_ => 24))],
                frozen: 2, r.Entries.Count, r.ByEntry().Select(x => Cells(x.Entry, x.Places, r.Versions.Count))),
        ], AboutSheet, About(r));
        return path;
    }

    private static IEnumerable<Cell> Cells(EditPlace p, EditEntry e, bool reference)
    {
        static Cell Text(string? text) => TermbaseWorkbook.Cut(text ?? "");
        static Cell Terms(IReadOnlyList<string> terms) => Text(string.Join("; ", terms));
        return
        [
            Text(p.File), Text(p.Location), ReviewWorkbook.Number(p.Entry), Text(p.SourceTerm), Terms(e.Preferred), Terms(e.Admitted), Terms(e.Forbidden), Text(p.Source),
            Text(Report.SideText(p.Machine)), Text(p.Machine.Target),
            .. p.Versions.SelectMany(v => v is null ? [Text("Left out"), Text(""), Text("")] : new[] { Text(Report.EditName(v.Outcome)), Text(Report.SideText(v.Edited)), Text(v.Edited.Target) }),
            .. reference ? new[] { Text(p.Reference is null ? "not in it" : Report.SideText(p.Reference)), Text(p.Reference?.Target) } : [],
        ];
    }

    private static IEnumerable<Cell> Cells(EditEntry e, IReadOnlyList<EditPlace> places, int versions) =>
    [
        ReviewWorkbook.Number(e.Entry), TermbaseWorkbook.Cut(string.Join("; ", e.SourceTerms)), TermbaseWorkbook.Cut(string.Join("; ", e.Preferred)), ReviewWorkbook.Number(places.Count),
        .. Enumerable.Range(0, versions).Select(v => EditCounts.Of(places, v)).SelectMany(c => Enum.GetValues<EditOutcome>().Select(o => ReviewWorkbook.Number(c.Of(o)))),
    ];

    private static string Lower(EditOutcome o) => Report.EditName(o).ToLowerInvariant();

    /// <summary>What was checked, and what the columns mean.</summary>
    private static IEnumerable<(string Name, string Text)> About(EditsResult r) =>
    [
        ("Machine translation", r.Machine),
        .. r.Versions.Select(v => (v.Label, $"{v.Path}  ({v.Counted.Count.ToString("N0", CultureInfo.InvariantCulture)} segments counted)")),
        .. r.Reference is null ? [] : new[] { ("Reference", r.Reference) },
        ("Termbase", r.Termbase),
        ("Languages", $"{r.SourceLanguage} to {r.TargetLanguage}"),
        (PlacesSheet, "A row for every place that isn't kept in at least one version.  A place is a segment and an entry whose source term is in it, so a segment with two entries can have two rows."),
        ("Approved", Report.ApprovedNote),
        ("Kept", "The machine translation is approved, and the version has the same term."),
        ("Made worse", "The machine translation is approved, and the version isn't."),
        ("Changed without need", "Both are approved, with different terms.  From an admitted term to the preferred one counts here too, as the admitted one was allowed."),
        ("Corrected", "The version is approved, and the machine translation isn't."),
        ("Not corrected", "Neither is approved, whether the editor changed the segment or not."),
        ("Left out", "The segment isn't in the version, or is untranslated, a draft or rejected there."),
        ("Outcomes", Report.EditsNote),
    ];
}
