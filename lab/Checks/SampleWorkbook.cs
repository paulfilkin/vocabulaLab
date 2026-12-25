using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using static VocabulaLab.Checks.ReviewWorkbook;

namespace VocabulaLab.Checks;

/// <summary>What a person finds in the translation for a sampled source term.</summary>
public enum TermAnswer { Preferred, WrongForm, Admitted, Deprecated, OtherWording, Pronoun, LeftOut, Wrong, DoesNotApply }

/// <summary>
/// The workbook <c>sample_term_check</c> writes (Open XML SDK).  The Review sheet has a sampled place in each row, in
/// random order, with the entry's terms and a list for a person to pick from, but not the check's result.  The Settings
/// sheet explains the answers.  The Key sheet, very hidden, has the check's result for each row, the size of each
/// outcome in the whole document and the random seed.  <see cref="SampleReview"/> reads it back.
/// </summary>
public static class SampleWorkbook
{
    /// <summary>Settings!A1: what names the file as a term check sample; B1 its version.</summary>
    public const string Marker = "vocabulaLab term check sample";
    public const int Version = 1;

    public const string NumberColumn = "No.", FileColumn = "File", SegmentColumn = "Segment", TermColumn = "Source term", SourceColumn = "Source",
        TargetColumn = "Target", AnswerColumn = "Answer", NoteColumn = "Note";

    /// <summary>The Review sheet's columns.</summary>
    public static readonly string[] Columns =
        [NumberColumn, FileColumn, SegmentColumn, TermColumn, SourceColumn, TargetColumn, "Preferred", "Admitted", "Deprecated", AnswerColumn, NoteColumn];

    /// <summary>Key labels in column A.</summary>
    public const string SeedLabel = "Seed", FoundLabel = "Places with the preferred term found", EntriesLabel = "Entries", OutcomeLabel = "Outcome";

    /// <summary>The Key sheet's two tables: the outcomes in the whole document, then the sampled rows.</summary>
    public static readonly string[] OutcomeColumns = [OutcomeLabel, "Places", "Entries", "Sampled"];
    public static readonly string[] KeyColumns = [NumberColumn, OutcomeLabel, "Entry", "Found", "Forbidden", "Times in the source"];

    /// <summary>The answers as the list has them, with what each means.</summary>
    public static readonly (TermAnswer Answer, string Text, string Meaning)[] Answers =
    [
        (TermAnswer.Preferred, "Preferred term", "In any grammatical form, also in a compound or with other words in between."),
        (TermAnswer.WrongForm, "Preferred term in a wrong form", "The right term with a grammar error, such as a wrong ending."),
        (TermAnswer.Admitted, "Admitted term", "One of the entry's admitted terms, in any grammatical form."),
        (TermAnswer.Deprecated, "Deprecated term", "One of the entry's deprecated terms, in any grammatical form."),
        (TermAnswer.OtherWording, "Other wording, acceptable", "None of the entry's terms, but right here."),
        (TermAnswer.Pronoun, "Pronoun or shorter form", "The translation refers to it without the full term, and it is clear what is meant."),
        (TermAnswer.LeftOut, "Left out, nothing missing", "The translation doesn't mention it, and its meaning is complete."),
        (TermAnswer.Wrong, "Wrong or missing", "A wrong term, or left out although the meaning needs it."),
        (TermAnswer.DoesNotApply, "The entry doesn't apply here", "The source uses the word for something else than the entry's concept."),
    ];

    /// <summary>What the person has to know, on the Settings sheet.</summary>
    public static readonly string[] Rules =
    [
        "Pick an answer for every row of the Review sheet: what does the translation have for the source term?",
        "Judge the source term only, not the rest of the translation.",
        "If the source has the term more than once and the translations of it differ, judge the worst one.",
        "If the source term is part of a longer term, judge that part.",
        "The rows are in random order. What the Lab found isn't shown, so that it doesn't influence you: don't look at a report on this translation first.",
    ];

    private static Cell TopNumber(int value)
    {
        var cell = Number(value);
        cell.StyleIndex = Wrap;
        return cell;
    }

    public static string Text(TermAnswer answer) => Answers.Single(a => a.Answer == answer).Text;

    /// <summary>Writes the workbook to a path; returns the path.</summary>
    public static string Write(CheckSample sample, string path)
    {
        var r = sample.Check;
        var entries = r.Entries.ToDictionary(e => e.Entry);
        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        book.Workbook = new Workbook();
        book.AddNewPart<WorkbookStylesPart>().Stylesheet = Styles();

        var review = new SheetData(Row(1, Columns.Select(c => ReviewWorkbook.Text(c, ReviewWorkbook.Bold))));
        uint row = 2;
        foreach (var p in sample.Places)
        {
            var (f, entry) = (p.Finding, entries[p.Finding.Entry]);
            review.Append(Row(row++,
            [
                TopNumber(p.Number), ReviewWorkbook.Text(f.File, Wrap), ReviewWorkbook.Text(f.Location, Wrap), ReviewWorkbook.Text(f.SourceTerm, Wrap),
                ReviewWorkbook.Text(f.Source, Wrap), ReviewWorkbook.Text(f.Target, Wrap), ReviewWorkbook.Text(string.Join("; ", entry.Preferred), Wrap),
                ReviewWorkbook.Text(string.Join("; ", entry.AdmittedTerms), Wrap), ReviewWorkbook.Text(string.Join("; ", entry.DeprecatedTerms), Wrap),
            ]));
        }
        var last = row - 1;
        var (lastColumn, answer) = (ColumnName(Columns.Length - 1), ColumnName(Array.IndexOf(Columns, AnswerColumn)));
        var list = ListOf($"{answer}2:{answer}{last}", "TermAnswers");
        list.ShowInputMessage = true;
        list.PromptTitle = "What does it have?";
        list.Prompt = "What the translation has for the source term. If the term is there more than once, judge the worst one. The Settings sheet explains the answers.";
        // The columns have the style too, so that an answer and a note stand at the top of their row like the rest.
        var columns = Widths([6, 20, 10, 22, 50, 50, 26, 22, 22, 32, 40]).ToList();
        foreach (var c in columns) c.Style = Wrap;
        var reviewPart = book.AddNewPart<WorksheetPart>();
        reviewPart.Worksheet = new Worksheet(
            new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 }),
            new Columns(columns),
            review,
            new AutoFilter { Reference = $"A1:{lastColumn}{last}" },
            new DataValidations(list) { Count = 1 });

        var rows = new List<Row>
        {
            Row(1, [ReviewWorkbook.Text(Marker, ReviewWorkbook.Bold), Number(Version)]),
            Row(2, [ReviewWorkbook.Text("Document"), ReviewWorkbook.Text(r.Document)]),
            Row(3, [ReviewWorkbook.Text("Termbase"), ReviewWorkbook.Text(r.Termbase)]),
            Row(4, [ReviewWorkbook.Text("Source language"), ReviewWorkbook.Text(r.SourceLanguage)]),
            Row(5, [ReviewWorkbook.Text("Target language"), ReviewWorkbook.Text(r.TargetLanguage)]),
            Row(7, [ReviewWorkbook.Text("Answers", ReviewWorkbook.Bold), ReviewWorkbook.Text("Meaning", ReviewWorkbook.Bold)]),
        };
        uint at = 8;
        var firstAnswer = at;
        foreach (var (_, text, meaning) in Answers) rows.Add(Row(at++, [ReviewWorkbook.Text(text), ReviewWorkbook.Text(meaning, Wrap)]));
        var lastAnswer = at - 1;
        at++;
        for (var i = 0; i < Rules.Length; i++)
            rows.Add(Row(at++, [ReviewWorkbook.Text(i == 0 ? "How to fill it in" : "", ReviewWorkbook.Bold), ReviewWorkbook.Text(Rules[i], Wrap)]));
        var settingsPart = book.AddNewPart<WorksheetPart>();
        settingsPart.Worksheet = new Worksheet(new Columns(Widths([34, 100])), new SheetData(rows));

        var key = new List<Row>
        {
            Row(1, [ReviewWorkbook.Text(SeedLabel, ReviewWorkbook.Bold), Number(sample.Seed)]),
            Row(2, [ReviewWorkbook.Text(FoundLabel), Number(r.Count(TermOutcome.Used) + r.Count(TermOutcome.Inflected))]),
            Row(3, [ReviewWorkbook.Text(EntriesLabel), Number(r.Findings.Select(f => f.Entry).Distinct().Count())]),
            Row(5, OutcomeColumns.Select(c => ReviewWorkbook.Text(c, ReviewWorkbook.Bold))),
        };
        at = 6;
        foreach (var o in sample.Outcomes) key.Add(Row(at++, [ReviewWorkbook.Text(CheckSample.Name(o.Outcome)), Number(o.Places), Number(o.Entries), Number(o.Drawn)]));
        at++;
        key.Add(Row(at++, KeyColumns.Select(c => ReviewWorkbook.Text(c, ReviewWorkbook.Bold))));
        foreach (var p in sample.Places)
            key.Add(Row(at++,
            [
                Number(p.Number), ReviewWorkbook.Text(CheckSample.Name(p.Outcome)), Number(p.Finding.Entry), ReviewWorkbook.Text(p.Finding.Found ?? ""),
                ReviewWorkbook.Text(string.Join("; ", p.Finding.Forbidden)), Number(p.Times),
            ]));
        var keyPart = book.AddNewPart<WorksheetPart>();
        keyPart.Worksheet = new Worksheet(new Columns(Widths([36, 22, 10, 30, 30, 20])), new SheetData(key));

        book.Workbook.Append(
            new Sheets(
                new Sheet { Name = ReviewSheet, SheetId = 1, Id = book.GetIdOfPart(reviewPart) },
                new Sheet { Name = SettingsSheet, SheetId = 2, Id = book.GetIdOfPart(settingsPart) },
                new Sheet { Name = CompareWorkbook.KeySheet, SheetId = 3, Id = book.GetIdOfPart(keyPart), State = SheetStateValues.VeryHidden }),
            new DefinedNames(
                new DefinedName($"{SettingsSheet}!$A${firstAnswer}:$A${lastAnswer}") { Name = "TermAnswers" },
                new DefinedName($"{ReviewSheet}!$A$1:${lastColumn}${last}") { Name = "_xlnm._FilterDatabase", LocalSheetId = 0, Hidden = true }));
        book.Workbook.Save();
        return path;
    }
}
