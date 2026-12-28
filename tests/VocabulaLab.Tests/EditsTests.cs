using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>
/// What editors did with the terms of a machine translation (#136), with outcomes worked out by hand: two edited versions
/// of one translation, the segments that count, the reference, and what the answer, the report and the workbook have.
/// </summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class EditsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _machine, _anna, _ben;
    private readonly int _cable, _tray, _fan;

    public EditsTests()
    {
        Directory.CreateDirectory(_folder);
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Polish", "PL-PL"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using (var tb = TtbTermbase.Create(_termbase, def))
        {
            _cable = Add(tb, "power cable", ["Netzkabel", "Stromkabel:admitted", "Kabel:deprecated"]);
            _tray = Add(tb, "paper tray", ["Papierfach"], "podajnik");
            _fan = Add(tb, "fan", ["Lüfter:admitted"]);
        }

        // Machine translation, Anna's version and Ben's.
        (string Source, string Machine, string? Anna, string? Ben)[] segments =
        [
            ("Connect the power cable.", "Schließen Sie das Netzkabel an.", "Das Netzkabel anschließen.", "Schließen Sie das Stromkabel an."),      // kept; changed, from the preferred term
            ("Open the paper tray.", "Öffnen Sie die Ablage.", "Öffnen Sie das Papierfach.", "Öffnen Sie die Ablage."),                              // corrected; not corrected, left as it was
            ("Check the power cable.", "Prüfen Sie das Stromkabel.", "Prüfen Sie das Netzkabel.", "Prüfen Sie das Kabel."),                          // changed, to the preferred term; made worse, by the forbidden one
            ("The paper trays are empty.", "Die Papierfächer sind leer.", "Die Fächer sind leer.", "Alle Papierfächer sind leer."),                  // made worse; kept, inflected in both
            ("Replace the power cable.", "Ersetzen Sie das Netzkabel (Kabel).", "Ersetzen Sie das Kabel.", "Ersetzen Sie das Netzkabel."),           // not corrected, but changed; corrected, by taking the forbidden term out
            ("Unplug the power cable.", "Ziehen Sie das Netzkabel ab.", "Das Ende des Netzkabels abziehen.", "Ziehen Sie das Netzkabel ab."),        // kept, inflected; kept
            ("Turn off the fan.", "Schalten Sie den Lüfter aus.", "Schalten Sie den Lüfter aus.", "Schalten Sie den Lüfter aus."),                   // can't be checked
            ("Store the power cable.", "Lagern Sie das Netzkabel.", "Lagern Sie das Kabel.", null),                                                  // a draft; untranslated
        ];
        _machine = File("mt.sdlxliff", [.. segments.Select(s => (s.Source, (string?)s.Machine)), ("Only here.", "Nur hier.")]);
        _anna = File("anna.sdlxliff", [.. segments.Select(s => (s.Source, s.Anna)), ("Only in hers.", "Nur bei ihr.")]);
        SetStatus(_anna, 8, "Draft");
        _ben = File("ben.sdlxliff", [.. segments.Select(s => (s.Source, s.Ben)), ("Only here.", "Nur hier.")]);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>An entry; a term is preferred unless a status follows it after a colon.</summary>
    private static int Add(TtbTermbase tb, string english, string[] german, string? polish = null)
    {
        var e = Entry.New();
        foreach (var (language, locale, terms) in new[] { ("English", "EN-GB", new[] { english }), ("German", "DE-DE", german), ("Polish", "PL-PL", polish is null ? [] : [polish]) })
        {
            if (terms.Length == 0) continue;
            var group = e.AddLanguage(language, locale);
            foreach (var term in terms.Select(t => t.Split(':'))) group.AddTerm(term[0]).AddField("Status", term.Length > 1 ? term[1] : "preferred");
        }
        return tb.AddEntry(e, "test");
    }

    private string File(string name, params (string, string?)[] pairs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_folder, name))!);
        return TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", pairs);
    }

    /// <summary>Gives a segment another status in Studio, and locks it when asked.</summary>
    private static void SetStatus(string path, int segment, string status, bool locked = false)
    {
        var text = System.IO.File.ReadAllText(path);
        var changed = text.Replace($"<sdl:seg id=\"{segment}\" conf=\"Translated\"/>", $"<sdl:seg id=\"{segment}\" conf=\"{status}\"{(locked ? " locked=\"true\"" : "")}/>");
        Assert.NotEqual(text, changed);
        System.IO.File.WriteAllText(path, changed);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private EditsResult Run(string[] edited, string[]? labels = null, string? reference = null, string? machine = null, string target = "German") =>
        EditsCheck.Run(machine ?? _machine, edited, _termbase, "English", target, labels, reference, Cancel);

    [Fact]
    public void Each_place_gets_its_outcome_in_each_version()
    {
        var r = Run([_anna, _ben]);

        Assert.Equal(
        [
            (_cable, EditOutcome.Kept, EditOutcome.ChangedWithoutNeed),
            (_tray, EditOutcome.Corrected, EditOutcome.NotCorrected),
            (_cable, EditOutcome.ChangedWithoutNeed, EditOutcome.MadeWorse),
            (_tray, EditOutcome.MadeWorse, EditOutcome.Kept),
            (_cable, EditOutcome.NotCorrected, EditOutcome.Corrected),
            (_cable, EditOutcome.Kept, EditOutcome.Kept),
        ], r.Places.Select(p => (p.Entry, p.Versions[0]!.Outcome, p.Versions[1]!.Outcome)));
        Assert.Equal([false, true, false, false, false, true], r.Places.Select(p => p.Versions[1]!.Untouched));

        var (anna, ben) = (r.Counts(0), r.Counts(1));
        Assert.Equal((6, 4, 2), (anna.Places, anna.MachineApproved, anna.MachineNotApproved));
        Assert.Equal((0.5, 0.25, 0.25, 0.5, 0.5), (anna.Share(EditOutcome.Kept), anna.Share(EditOutcome.MadeWorse), anna.Share(EditOutcome.ChangedWithoutNeed), anna.Share(EditOutcome.Corrected), anna.Share(EditOutcome.NotCorrected)));
        Assert.Equal((1, 0, 0), (anna.ToPreferred, anna.FromPreferred, anna.Untouched));
        Assert.Equal((0, 1, 1), (ben.ToPreferred, ben.FromPreferred, ben.Untouched));
        Assert.Equal((4, 4), r.WithPreferred(0));
        Assert.Equal((4, 3), r.WithPreferred(1));
        Assert.Equal([_fan], r.Unchecked.Select(e => e.Entry));
    }

    [Fact]
    public void Segments_without_a_finished_translation_are_left_out_and_counted()
    {
        var r = Run([_anna, _ben]);

        var (anna, ben) = (r.Versions[0], r.Versions[1]);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], anna.Counted);
        Assert.Equal((0, 0, 1), (anna.NoMachine, anna.Untranslated, anna.Unfinished));
        Assert.Equal((1, 1), (anna.OnlyInMachine.Count, anna.OnlyInEdited.Count));
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 8], ben.Counted);
        Assert.Equal((0, 1, 0), (ben.NoMachine, ben.Untranslated, ben.Unfinished));
        Assert.True(r.FinishedDiffers);
        Assert.False(Run([_ben]).FinishedDiffers);
    }

    [Theory]
    [InlineData("ApprovedTranslation", false, true)]
    [InlineData("ApprovedSignOff", false, true)]
    [InlineData("Draft", false, false)]
    [InlineData("RejectedTranslation", false, false)]
    [InlineData("RejectedSignOff", false, false)]
    [InlineData("Draft", true, true)]
    public void A_segment_counts_when_it_is_finished_or_locked(string status, bool locked, bool counts)
    {
        var machine = File("one.sdlxliff", ("Open the paper tray.", "Öffnen Sie die Ablage."), ("Check the paper tray.", "Prüfen Sie die Ablage."));
        var edited = File("done.sdlxliff", ("Open the paper tray.", "Öffnen Sie das Papierfach."), ("Check the paper tray.", "Prüfen Sie das Papierfach."));
        SetStatus(edited, 2, status, locked);

        Assert.Equal(counts ? 2 : 1, Run([edited], machine: machine).Counts(0).Of(EditOutcome.Corrected));
    }

    [Fact]
    public void A_draft_in_the_machine_translation_counts()
    {
        SetStatus(_machine, 1, "Draft");
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], Run([_anna]).Versions[0].Counted);
    }

    [Fact]
    public void The_preferred_term_has_the_totals_of_compare_translations()
    {
        // Every segment counts here.
        var pairs = new (string Source, string Machine, string Edited)[]
        {
            ("Connect the power cable.", "Schließen Sie das Netzkabel an.", "Schließen Sie das Stromkabel an."),
            ("Open the paper tray.", "Öffnen Sie die Ablage.", "Öffnen Sie das Papierfach."),
            ("Connect the power cable.", "Kabel und Netzkabel anschließen.", "Netzkabel anschließen."),
            ("Check the paper trays.", "Prüfen Sie die Papierfächer.", "Prüfen Sie die Papierfächer."),
        };
        var machine = File("m.sdlxliff", [.. pairs.Select(p => (p.Source, (string?)p.Machine))]);
        var edited = File("e.sdlxliff", [.. pairs.Select(p => (p.Source, (string?)p.Edited))]);

        var compared = CompareCheck.Run(machine, edited, _termbase, "English", "German", cancel: Cancel);
        var (before, after) = Run([edited], machine: machine).WithPreferred(0);

        Assert.Equal((3, 3), (before, after));
        Assert.Equal(compared.FirstTotals.Used + compared.FirstTotals.Inflected, before);
        Assert.Equal(compared.SecondTotals.Used + compared.SecondTotals.Inflected, after);
    }

    private string Reference() => File("final.sdlxliff",
        ("Connect the power cable.", "Netzkabel anschließen."), ("Open the paper tray.", "Papierfach öffnen."), ("Check the power cable.", "Stromkabel prüfen."),
        ("The paper trays are empty.", "Die Fächer sind leer."), ("Unplug the power cable.", null));

    [Fact]
    public void The_reference_shows_where_it_has_an_approved_term_too()
    {
        var c = Run([_anna], reference: Reference()).Counts(0);

        // The fifth segment isn't in the reference, and the sixth is untranslated in it.
        Assert.Equal((2, 1, 1), Of(EditOutcome.Kept));
        Assert.Equal((1, 1, 0), Of(EditOutcome.MadeWorse));
        Assert.Equal((1, 1, 1), Of(EditOutcome.ChangedWithoutNeed));
        Assert.Equal((1, 1, 1), Of(EditOutcome.Corrected));
        Assert.Equal((1, 0, 0), Of(EditOutcome.NotCorrected));
        (int, int, int) Of(EditOutcome o) => (c.Outcomes[o].Places, c.Outcomes[o].InReference, c.Outcomes[o].ReferenceApproved);
    }

    [Fact]
    public void The_short_answer_has_the_figures_the_warnings_and_the_paths()
    {
        Assert.Equal("""
            **What the editing did with the terms of 'mt.sdlxliff'** (2 edited versions)

            **'anna.sdlxliff'** (7 segments)
            - Approved in the machine translation (4 places): kept 2 (50.0%), made worse 1 (25.0%), changed without need 1 (25.0%).
            - Of those changed without need: 1 from an admitted term to the preferred one, 0 the other way.
            - Not approved in the machine translation (2 places): corrected 1 (50.0%), not corrected 1 (50.0%), 0 of them in a segment left as it was.
            - Preferred term: 66.7% in the machine translation, 66.7% in the edited version.
            - Approved in the reference: kept 1 of 1, made worse 0 of 1, changed without need 1 of 1, corrected 1 of 1.

            **'ben.sdlxliff'** (8 segments)
            - Approved in the machine translation (4 places): kept 2 (50.0%), made worse 1 (25.0%), changed without need 1 (25.0%).
            - Of those changed without need: 0 from an admitted term to the preferred one, 1 the other way.
            - Not approved in the machine translation (2 places): corrected 1 (50.0%), not corrected 1 (50.0%), 1 of them in a segment left as it was.
            - Preferred term: 66.7% in the machine translation, 50.0% in the edited version.
            - Approved in the reference: kept 0 of 1, made worse 1 of 1, changed without need 1 of 1, not corrected 1 of 1.

            **Entries with the most places** (all the versions together)
            - Made worse: power cable (expected: Netzkabel), 1 place; paper tray (expected: Papierfach), 1 place.
            - Changed without need: power cable (expected: Netzkabel), 2 places.
            - Corrected: power cable (expected: Netzkabel), 1 place; paper tray (expected: Papierfach), 1 place.
            - Not corrected: power cable (expected: Netzkabel), 1 place; paper tray (expected: Papierfach), 1 place.

            Approved is a preferred or an admitted term, in the termbase's form or in another one, without a forbidden term in the segment.  The outcomes are counted against the termbase and don't judge the translation: an editor can have a good reason to change or leave a term, such as a pronoun, a synonym or another sense.

            **Warnings**
            - The edited versions aren't finished in the same segments (7 in 'anna.sdlxliff', 8 in 'ben.sdlxliff'), so their shares are of different places.
            - Segments of 'anna.sdlxliff' left out: 1 not finished (draft or rejected).
            - Segments of 'anna.sdlxliff' not compared, as their source text is in one of the files only: 1 in the machine translation, 1 in the edited version.  The report lists them.
            - Segments of 'ben.sdlxliff' left out: 1 untranslated in the edited version.
            - Entries that can't be checked, as they have no preferred target term: 1.  The report lists them.

            The workbook, with a row for every place that wasn't kept: C:\r\edits.xlsx

            The full report: C:\r\edits.md

            """.ReplaceLineEndings("\n"), Report.ShortAnswer(Run([_anna, _ben], reference: Reference()), @"C:\r\edits.md", @"C:\r\edits.xlsx"));
    }

    [Fact]
    public void A_version_without_places_or_without_one_of_the_groups_is_explained()
    {
        var machine = File("m.sdlxliff", ("Open the paper tray.", "Öffnen Sie das Papierfach."), ("Hello.", "Hallo."));
        var edited = File("e.sdlxliff", ("Open the paper tray.", "Öffnen Sie das Papierfach."), ("Hello.", "Guten Tag."));
        Assert.StartsWith("**What the editing did with the terms of 'm.sdlxliff'** (1 edited version)\n\n**'e.sdlxliff'** (2 segments)\n- Approved in the machine translation (1 place): kept 1 (100.0%), made worse 0 (0.0%), changed without need 0 (0.0%).\n- Not approved in the machine translation: no place.\n- Preferred term: 100.0% in the machine translation, 100.0% in the edited version.\n\nApproved is ",
            Report.ShortAnswer(Run([edited], machine: machine), null));
        Assert.Contains("- Approved in the machine translation: no place.\n- Not approved in the machine translation (1 place): corrected 1 (100.0%), not corrected 0 (0.0%).\n- Preferred term",
            Report.ShortAnswer(Run([edited], machine: File("n.sdlxliff", ("Open the paper tray.", "Ablage öffnen."))), null));

        var plain = Run([File("e2.sdlxliff", ("Hello.", "Guten Tag."))], machine: File("m2.sdlxliff", ("Hello.", "Hallo.")));
        Assert.Contains("**'e2.sdlxliff'** (1 segment)\n- No entry of the termbase is in these segments.\n\nApproved is ", Report.ShortAnswer(plain, null));
        Assert.Contains("## Entries\n\nNo entry of the termbase is in the segments counted.\n\n## Places that weren't kept\n\nNone.\n", Report.Markdown(plain));
    }

    [Fact]
    public void The_summary_and_the_report_have_the_entries_and_the_places()
    {
        var r = Run([_anna, _ben], ["Anna", "Ben"], Reference());

        var summary = Report.Summary(r, null);
        Assert.Contains($"\nEntries with the most places changed without need (of 1, all the versions together):\n- entry {_cable}: power cable (expected: Netzkabel), 2 places; first in segment 1\n", summary);
        Assert.Contains("\nWarnings:\n- The edited versions aren't finished in the same segments", summary);

        var report = Report.Markdown(r);
        Assert.Contains("| Anna | 7 | 6 | 4 | 2 (50.0%) | 1 (25.0%) | 1 (25.0%) | 2 | 1 (50.0%) | 1 (50.0%) |\n", report);
        Assert.Contains("| Ben | 4 (66.7%) | 3 (50.0%) | 0 | 1 | 1 |\n", report);
        Assert.Contains("| Anna | 1 of 1 | 0 of 1 | 1 of 1 | 1 of 1 | 0 of 0 |\n", report);
        Assert.Contains($"| {_cable} | power cable | Netzkabel | kept 2, changed without need 1, not corrected 1 | kept 1, made worse 1, changed without need 1, corrected 1 |\n", report);
        Assert.Contains($"| 3 | {_cable} | power cable | admitted: Stromkabel | changed without need: used: Netzkabel | made worse: not used; forbidden: Kabel | admitted: Stromkabel | Check the power cable. |\n", report);
        Assert.DoesNotContain("| Unplug the power cable. |", report);
        Assert.Contains("- In the machine translation, not in Anna: 9\n- Only in Anna: 9\n", report);
        Assert.Contains($"## Entries that can't be checked\n\n- Entry {_fan} (fan): ", report);
    }

    [Fact]
    public void The_workbook_has_a_row_for_every_place_not_kept_and_for_every_entry()
    {
        var path = EditsWorkbook.Write(Run([_anna, _ben], ["Anna", "Ben"], Reference()), Path.Combine(_folder, "edits.xlsx"));

        using var doc = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(doc, Cancel).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        List<List<string>> Rows(string name)
        {
            var sheet = doc.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == name);
            return ((WorksheetPart)doc.WorkbookPart.GetPartById(sheet.Id!)).Worksheet.Descendants<Row>().Select(r => r.Elements<Cell>().Select(c => c.InnerText).ToList()).ToList();
        }
        var places = Rows(EditsWorkbook.PlacesSheet);
        Assert.Equal([.. EditsWorkbook.Columns, "Anna: outcome", "Anna: term", "Anna", "Ben: outcome", "Ben: term", "Ben", "Reference: term", "Reference"], places[0]);
        Assert.Equal(["1", "2", "3", "4", "5"], places.Skip(1).Select(r => r[1]));
        Assert.Equal([$"{_cable}", "power cable", "Netzkabel", "Stromkabel", "Kabel", "Check the power cable.", "admitted: Stromkabel", "Prüfen Sie das Stromkabel.",
            "Changed without need", "used: Netzkabel", "Prüfen Sie das Netzkabel.", "Made worse", "not used; forbidden: Kabel", "Prüfen Sie das Kabel.", "admitted: Stromkabel", "Stromkabel prüfen."], places[3].Skip(2));
        var entries = Rows(EditsWorkbook.EntriesSheet);
        Assert.Equal([.. EditsWorkbook.EntryColumns, "Anna: kept", "Anna: made worse", "Anna: changed without need", "Anna: corrected", "Anna: not corrected",
            "Ben: kept", "Ben: made worse", "Ben: changed without need", "Ben: corrected", "Ben: not corrected"], entries[0]);
        Assert.Equal([$"{_cable}", "power cable", "Netzkabel", "4", "2", "0", "1", "0", "1", "1", "1", "1", "1", "0"], entries[1]);
        Assert.Equal(3, entries.Count);
        Assert.Contains(Rows(EditsWorkbook.AboutSheet), r => r[0] == "Anna" && r[1] == $"{_anna}  (7 segments counted)");
    }

    [Fact]
    public void Versions_are_named_by_their_labels_or_files_with_the_folder_where_names_are_the_same()
    {
        Assert.Equal(["anna.sdlxliff", "ben.sdlxliff"], EditsCheck.Labels([_anna, _ben], null));
        Assert.Equal(["Student 1", "Student 2"], EditsCheck.Labels([_anna, _ben], [" Student 1 ", "Student 2"]));
        Assert.Equal([@"s1\text.sdlxliff", @"s2\text.sdlxliff", "other.sdlxliff"], EditsCheck.Labels([@"C:\c\s1\text.sdlxliff", @"C:\c\s2\text.sdlxliff", @"C:\c\s3\other.sdlxliff"], []));
        Assert.Equal([@"C:\a\s\text.sdlxliff", @"C:\b\s\text.sdlxliff"], EditsCheck.Labels([@"C:\a\s\text.sdlxliff", @"C:\b\s\text.sdlxliff"], null));
        foreach (var labels in new string[][] { ["one"], ["same", "Same"], ["one", " "] })
            Assert.StartsWith("Give one label for each edited version", Assert.Throws<CheckException>(() => EditsCheck.Labels([_anna, _ben], labels)).Message);
    }

    [Fact]
    public void What_cannot_be_compared_is_refused_with_what_to_do()
    {
        string Refusal(string[] edited, string? reference = null) => Assert.Throws<CheckException>(() => Run(edited, reference: reference)).Message;

        Assert.StartsWith("Give at least one edited version", Refusal([" "]));
        Assert.Contains("Studio replaces the machine translation in the file that is edited, so it has to be saved before the editing starts.", Refusal([_machine]));
        Assert.StartsWith("anna.sdlxliff is given twice.", Refusal([_anna, _anna.ToUpperInvariant()], null).Replace("ANNA.SDLXLIFF", "anna.sdlxliff"));
        Assert.StartsWith("anna.sdlxliff is one of the translations compared.", Refusal([_anna], _anna));
        Assert.StartsWith("No segment of the edited version 'x.sdlxliff' has the source text", Refusal([File("x.sdlxliff", ("Something else.", "Etwas anderes."))]));
        Assert.StartsWith("No segment of the machine translation is translated in y.sdlxliff", Refusal([_anna], File("y.sdlxliff", ("Something else.", "Etwas anderes."))));
        Assert.StartsWith("The edited version 'none.sdlxliff' can't be used.  ", Refusal([Path.Combine(_folder, "none.sdlxliff")]));

        var drafts = File("drafts.sdlxliff", ("Connect the power cable.", "Netzkabel anschließen."), ("Open the paper tray.", "Papierfach öffnen."));
        SetStatus(drafts, 1, "Draft");
        SetStatus(drafts, 2, "RejectedTranslation");
        Assert.Equal("The edited version 'drafts.sdlxliff' has no finished segment that the machine translation has too: 2 not finished (draft or rejected).  Segments count when they are translated, approved or signed off in Studio, or locked, so confirm the edited ones and try again, or leave this version out.",
            Refusal([drafts]));
    }

    [Fact]
    public void A_language_whose_inflected_terms_cannot_be_recognised_has_a_warning()
    {
        var machine = TestFiles.Sdlxliff(_folder, "pl.sdlxliff", "en-GB", "pl-PL", ("Open the paper tray.", "Otwórz podajnik."));
        var edited = TestFiles.Sdlxliff(_folder, "pl2.sdlxliff", "en-GB", "pl-PL", ("Open the paper tray.", "Otwórz pokrywę podajnika."));

        var r = Run([edited], machine: machine, target: "Polish");

        Assert.Equal(1, r.Counts(0).Of(EditOutcome.MadeWorse));
        Assert.Contains("\n**Warnings**\n- Inflected terms aren't recognised in Polish, the target language.", Report.ShortAnswer(r, null));
    }

    /// <summary>A Studio project from en-GB to de-DE with its files in it; one given null is listed but isn't there.</summary>
    private string Project(string name, params (string File, (string, string?)[]? Pairs)[] files)
    {
        var folder = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.Combine(folder, "de-DE"));
        var listed = string.Concat(files.Select(f => $"""<ProjectFile Role="Translatable" Name="{f.File}"><LanguageFiles><LanguageFile LanguageCode="de-DE"><FileVersions><FileVersion VersionNumber="1" FileName="{f.File}.sdlxliff" PhysicalPath="de-DE\{f.File}.sdlxliff"/></FileVersions></LanguageFile></LanguageFiles></ProjectFile>"""));
        System.IO.File.WriteAllText(Path.Combine(folder, name + ".sdlproj"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Project><LanguageDirections><LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="de-DE"/></LanguageDirections><ProjectFiles>{listed}</ProjectFiles></Project>
            """);
        foreach (var (file, pairs) in files)
            if (pairs is not null) TestFiles.Sdlxliff(Path.Combine(folder, "de-DE"), file + ".sdlxliff", "en-GB", "de-DE", pairs);
        return Path.Combine(folder, name + ".sdlproj");
    }

    [Fact]
    public void A_return_package_with_some_of_the_files_is_paired_within_each()
    {
        // The same sentence is in both files.  By source text alone, b's would be compared with a's.
        const string source = "Connect the power cable.";
        var machine = Project("Machine", ("a.docx", [(source, "Schließen Sie das Netzkabel an.")]), ("b.docx", [(source, "Schließen Sie das Kabel an.")]), ("c.docx", null));
        Project("Edited", ("b.docx", [(source, "Schließen Sie das Netzkabel an.")]));
        var package = Path.Combine(_folder, "Edited.sdlrpx");
        ZipFile.CreateFromDirectory(Path.Combine(_folder, "Edited"), package);

        var r = Run([package], machine: machine, reference: Project("Final", ("b.docx", [(source, "Netzkabel anschließen.")])));

        var place = Assert.Single(r.Places);
        Assert.Equal(EditOutcome.Corrected, place.Versions[0]!.Outcome);
        Assert.Equal("Netzkabel anschließen.", place.Reference!.Target);
        Assert.Contains("a.docx", Assert.Single(r.Versions[0].OnlyInMachine));
        Assert.Contains("- Files of the machine translation that aren't on this computer: c.docx", Report.ShortAnswer(r, null));
        Assert.Contains("| b.docx", Report.Markdown(r));
    }

    [Fact]
    public void The_tool_gives_the_short_answer_for_the_person_and_the_full_text()
    {
        var result = EditTools.CheckEditsForPerson(_machine, [_anna], _termbase, "English", "German", ["Anna"], cancellationToken: Cancel);

        var (forPerson, full) = ((TextContentBlock)result.Content[0], (TextContentBlock)result.Content[1]);
        Assert.Equal([Role.User, Role.Assistant], forPerson.Annotations!.Audience!);
        Assert.StartsWith("**What the editing did with the terms of 'mt.sdlxliff'** (1 edited version)\n\n**'Anna'** (7 segments)\n- Approved in the machine translation (4 places): ", forPerson.Text);
        Assert.Contains($"Edited version: Anna ({_anna})\n", full.Text);
        Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder!, "edits_mt_*.md"));
        Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder!, "edits_mt_*.xlsx"));
        Assert.Throws<McpException>(() => EditTools.CheckEdits(_machine, [], _termbase, "English", "German", cancellationToken: Cancel));
    }
}
