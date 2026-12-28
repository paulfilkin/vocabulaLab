using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// The workbook beside the report on planted errors (#142): a row for every place with what each participant wrote there,
/// and a row for every planted entry.  It has no participant's file name or path.
/// </summary>
public static class PlantedCheckWorkbook
{
    public const string PlacesSheet = "Places";
    public const string EntriesSheet = "Planted entries";
    public const string AboutSheet = "About";

    /// <summary>The first columns of the places.  The machine translation follows, and then each participant.</summary>
    public static readonly string[] Columns = ["File", "Segment", "Entry", "Source term", "Planted term", "Right terms", "Source"];

    /// <summary>The first columns of the entries.  Each participant's result follows.</summary>
    public static readonly string[] EntryColumns = ["Entry", "Source terms", "Planted term", "Right terms", "Places"];

    /// <summary>What follows a name in the columns of its outcomes and of the words found; its text has the name by itself.</summary>
    public const string OutcomeColumn = ": outcome", WordsColumn = ": words found";

    private const string Machine = "Machine translation";

    /// <summary>Writes the workbook to a path; returns the path.</summary>
    public static string Write(PlantedCheckResult r, string path)
    {
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        var errors = r.Key.Errors.ToDictionary(e => e.Entry);
        var names = (r.Machine is null ? [] : new[] { Machine }).Concat(r.Participants.Select(p => p.Label)).ToList();
        var entries = Report.ByAccepted(r);
        TermbaseWorkbook.Finish(book,
        [
            TermbaseWorkbook.List(book, PlacesSheet, [.. Columns, .. names.SelectMany(n => new[] { n + OutcomeColumn, n + WordsColumn, n })], [24, 12, 8, 24, 30, 30, 60, .. names.SelectMany(_ => new[] { 16, 30, 60 })],
                frozen: 4, r.Places.Count, r.Places.Select(p => Cells(p, errors[p.Entry], r.Machine is not null))),
            TermbaseWorkbook.List(book, EntriesSheet, [.. EntryColumns, .. r.Participants.Select(p => p.Label)], [8, 40, 30, 40, 10, .. r.Participants.Select(_ => 16)],
                frozen: 2, entries.Count, entries.Select(x => (IEnumerable<Cell>)
                [
                    ReviewWorkbook.Number(x.Error.Entry), Text(string.Join("; ", x.Error.SourceTerms)), Text(x.Error.Wrong), Text(Right(x.Error)),
                    ReviewWorkbook.Number(r.Places.Count(p => p.Entry == x.Error.Entry)), .. x.Each.Select(e => Text(e?.ToString() ?? "Left out")),
                ])),
        ], AboutSheet, About(r));
        return path;
    }

    private static IEnumerable<Cell> Cells(PlantedPlace p, PlantedError e, bool machine) =>
    [
        Text(p.File), Text(p.Location), ReviewWorkbook.Number(p.Entry), Text(p.SourceTerm), Text(e.Wrong), Text(Right(e)), Text(p.Source),
        .. (machine ? [p.Machine] : Array.Empty<PlantedFound?>()).Concat(p.Participants).SelectMany(f => new[] { Text(f?.Outcome.ToString() ?? "Left out"), Text(string.Join("; ", f?.Words ?? [])), Text(f?.Target) }),
    ];

    private static Cell Text(string? text) => TermbaseWorkbook.Cut(text ?? "");

    private static string Right(PlantedError e) => string.Join("; ", e.Preferred.Concat(e.Admitted));

    /// <summary>What was checked, and what the columns mean.</summary>
    private static IEnumerable<(string Name, string Text)> About(PlantedCheckResult r) =>
    [
        ("Key", r.KeyPath),
        ("Termbase copy", r.Termbase),
        ("Languages", $"{r.Key.SourceLanguage} to {r.Key.TargetLanguage}"),
        (PlacesSheet, "A row for every segment and planted entry whose source term is in it.  Places that can't be told apart from another entry's aren't here; the report gives how many."),
        ("Accepted", "The translation has the planted term, and no right one."),
        ("Caught", Report.CaughtNote),
        ("Both", "The translation has the planted term and a right one, for example where the source term occurs twice.  Read it."),
        ("Neither", "The translation has another wording.  Read it."),
        ("Words found", "The words that the planted and the right terms were found as.  One can be another word with the same stem, such as \"drucken\" (to print) for \"Drucker\"."),
        ("Mixed", "The entry has different outcomes in its places."),
        ("Left out", "The segment isn't in the translation, or is untranslated, a draft or rejected there."),
    ];
}
