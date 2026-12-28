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
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>
/// check_planted_errors (#142): three participants whose outcomes are worked out by hand, the places that can't be told
/// apart, the machine translation, the figures over the participants, and what the answer, report and workbook leave out.
/// </summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class PlantedCheckTests : IDisposable
{
    private const int Printer = 1, Cable = 2, Tray = 3, Guard = 4, FixedGuard = 5, Lid = 6, Toner = 7;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _key, _anna, _ben, _cleo, _machine;

    /// <summary>The planted terms: printer = Locher, power cable = Netzteil, paper tray = Locher, guard = Haube, toner = Tinte.</summary>
    private static readonly string[] Errors = ["printer = Locher", "power cable = Netzteil", "paper tray = Locher", "guard = Haube", "toner = Tinte"];

    /// <summary>The source, the machine translation, and the versions of Anna, Ben and Cleo.</summary>
    private static readonly (string Source, string Machine, string? Anna, string? Ben, string? Cleo)[] Segments =
    [
        ("Start the printer.", "Starten Sie den Locher.", "Starten Sie den Drucker.", "Starten Sie den Locher.", "Starten Sie den Locher."),                               // caught, accepted, accepted
        ("The printers are new.", "Die Locher sind neu.", "Die Drucker sind neu.", "Die Locher sind neu.", "Die Geräte sind neu."),                                        // caught, accepted, neither: mixed for Cleo
        ("Connect the power cable.", "Schließen Sie das Netzkabel an.", "Schließen Sie das Stromkabel an.", "Schließen Sie das Netzteil an.", "Netzteil (Netzkabel) anschließen."), // caught by the admitted term, accepted, both
        ("The printer has a paper tray.", "Der Locher hat ein Papierfach.", "Der Drucker hat ein Papierfach.", "Der Locher hat einen Locher.", "Der Locher hat ein Papierfach."), // both entries have Locher: left out
        ("Close the fixed guard.", "Schließen Sie die feste Schutzhaube.", "Schließen Sie die feste Schutzhaube.", "Schließen Sie die feste Schutzhaube.", "Schließen Sie die Abdeckung."), // guard is only in fixed guard: left out
        ("The guard is on the fixed guard.", "Die Haube ist auf der festen Schutzhaube.", "Die Schutzhaube ist auf der festen Schutzhaube.", "Die Haube ist auf der festen Schutzhaube.", "Das Teil ist auf der festen Schutzhaube."), // caught, accepted, neither: the right term of fixed guard isn't one of guard
        ("Open the lid.", "Öffnen Sie den Deckel.", "Öffnen Sie den Deckel.", "Öffnen Sie den Deckel.", "Öffnen Sie die Klappe."),                                          // not planted: approved, approved, not
        ("Nothing here.", "Hier ist nichts.", null, "Hier ist nichts.", "Hier ist nichts."),
    ];

    public PlantedCheckTests()
    {
        Directory.CreateDirectory(_folder);
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using (var tb = TtbTermbase.Create(_termbase, def))
            foreach (var (english, german) in new[] { ("printer", "Drucker"), ("power cable", "Netzkabel;Stromkabel"), ("paper tray", "Papierfach"), ("guard", "Schutzhaube"), ("fixed guard", "feste Schutzhaube"), ("lid", "Deckel"), ("toner", "Toner") })
            {
                var e = Entry.New();
                e.AddLanguage("English", "EN-GB").AddTerm(english);
                var de = e.AddLanguage("German", "DE-DE");
                foreach (var (term, i) in german.Split(';').Select((g, i) => (g, i))) de.AddTerm(term).AddField("Status", i == 0 ? "preferred" : "admitted");
                tb.AddEntry(e, "test");
            }
        // The errors are planted for a text with one more sentence, which no participant has.
        var text = File("text.sdlxliff", [.. Segments.Select(s => (s.Source, (string?)null)), ("Replace the toner.", null)]);
        _key = Plant(Copy, text, Errors);
        _anna = File("Anna Muster.sdlxliff", [.. Segments.Select(s => (s.Source, s.Anna))]);
        _ben = File("Ben Beispiel.sdlxliff", [.. Segments.Select(s => (s.Source, s.Ben))]);
        _cleo = File("Cleo Probe.sdlxliff", [.. Segments.Select(s => (s.Source, s.Cleo))]);
        _machine = File("mt.sdlxliff", [.. Segments.Select(s => (s.Source, (string?)s.Machine))]);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Copy => Path.Combine(_folder, "Study.ttb");

    private string File(string name, params (string, string?)[] pairs) => TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", pairs);

    private string Plant(string copy, string text, params string[] errors)
    {
        var list = Path.Combine(_folder, "errors.txt");
        System.IO.File.WriteAllLines(list, errors);
        return Report.Write(PlantedErrors.Write(_termbase, copy, text, null, null, list, null, null, DocumentTools.ReportFolder!, Cancel), DocumentTools.ReportFolder).Json;
    }

    private PlantedCheckResult Run(string? machine = null, string[]? labels = null, string? termbase = null, params string[] translations) =>
        PlantedCheck.Run(_key, translations.Length > 0 ? translations : [_anna, _ben, _cleo], machine, labels, termbase, Cancel);

    private string Refused(string? key = null, string? machine = null, string[]? labels = null, string? termbase = null, params string[] translations) =>
        Assert.Throws<CheckException>(() => PlantedCheck.Run(key ?? _key, translations.Length > 0 ? translations : [_anna, _ben, _cleo], machine, labels, termbase, Cancel)).Message;

    private static string Shown(PlantedCounts c) => string.Join(" ", c.Entries.Select(x => $"{x.Key}={x.Value}"));

    [Fact]
    public void Each_place_and_entry_gets_its_outcome_for_each_participant()
    {
        var r = Run();
        Assert.Equal(["P1", "P2", "P3"], r.Participants.Select(p => p.Label));
        Assert.Equal(
            [
                "1 entry 1: Caught Accepted Accepted",
                "2 entry 1: Caught Accepted Neither",
                "3 entry 2: Caught Accepted Both",
                "6 entry 4: Caught Accepted Neither",
            ],
            r.Places.Select(p => $"{p.Location} entry {p.Entry}: {string.Join(" ", p.Participants.Select(f => f!.Outcome))}"));

        Assert.Equal([PlantedResult.Caught, PlantedResult.Accepted, PlantedResult.Mixed], Enumerable.Range(0, 3).Select(i => r.Of(Printer, i)!.Value));
        Assert.Equal("Caught=3 Accepted=0 Mixed=0 Both=0 Neither=0", Shown(r.Counts(0)));
        Assert.Equal("Caught=0 Accepted=3 Mixed=0 Both=0 Neither=0", Shown(r.Counts(1)));
        Assert.Equal("Caught=0 Accepted=0 Mixed=1 Both=1 Neither=1", Shown(r.Counts(2)));
        // fixed guard twice, and lid: Cleo has neither the first fixed guard nor the lid.
        Assert.Equal([(3, 3), (3, 3), (1, 3)], r.Participants.Select(p => (p.OtherApproved, p.OtherPlaces)));
    }

    [Fact]
    public void Places_that_cant_be_told_apart_are_left_out_for_everybody()
    {
        var r = Run();
        // Printer and tray share the planted term in segment 4, and guard is only inside fixed guard in segment 5.
        Assert.Equal([(Printer, 1), (Tray, 1), (Guard, 1)], r.LeftOut.OrderBy(x => x.Key).Select(x => (x.Key, x.Value)));
        Assert.Equal(0, r.OthersLeftOut);
        Assert.Equal([Tray, Toner], r.NotCheckable.Select(e => e.Entry));
        var text = Report.Markdown(r);
        Assert.Contains("- Entry 3 (paper tray): all its places are left out.\n- Entry 7 (toner): its source term is in no finished segment.\n", text);
        // Whatever the participants wrote there: one alone gives the same places.
        foreach (var one in new[] { _anna, _ben, _cleo })
            Assert.Equal(r.Places.Select(p => (p.Location, p.Entry)), Run(translations: one).Places.Select(p => (p.Location, p.Entry)));
    }

    [Fact]
    public void An_entry_that_isnt_planted_is_left_out_by_the_same_rule()
    {
        // Now fixed guard is planted, and guard isn't: guard counts only where it is by itself.
        var key = Plant(Path.Combine(_folder, "Other.ttb"), _anna, "fixed guard = Rahmen");
        var r = PlantedCheck.Run(key, [_ben], null, null, null, Cancel);
        Assert.Equal(1, r.OthersLeftOut);
        Assert.Equal(["5", "6"], r.Places.Select(p => p.Location));
        Assert.All(r.Places, p => Assert.Equal(PlantedOutcome.Caught, p.Participants[0]!.Outcome));
    }

    [Fact]
    public void The_machine_translation_is_counted_beside_them()
    {
        var r = Run(_machine);
        Assert.Equal("Caught=1 Accepted=2 Mixed=0 Both=0 Neither=0", Shown(r.MachineCounts)); // Printer and guard accepted, the cable caught.
        Assert.Equal([true, true, false, true], r.Places.Select(p => p.Suggested!.Value));
        Assert.Equal((3, 0), (r.Counts(0, p => p.Suggested == true).Places[PlantedOutcome.Caught], r.Counts(1, p => p.Suggested == true).Places[PlantedOutcome.Caught]));
        Assert.Equal(1, r.Counts(1, p => p.Suggested == false).Places[PlantedOutcome.Accepted]);
        // Without one, everything else is the same.
        var without = Run();
        Assert.Null(without.Machine);
        Assert.Equal(Enumerable.Range(0, 3).Select(i => Shown(without.Counts(i))), Enumerable.Range(0, 3).Select(i => Shown(r.Counts(i))));
        Assert.DoesNotContain("Machine translation", Report.ShortAnswer(without, "r", "w") + Report.Markdown(without));
    }

    [Fact]
    public void Segments_that_arent_finished_are_left_out_and_counted()
    {
        var text = System.IO.File.ReadAllText(_ben);
        System.IO.File.WriteAllText(_ben, text.Replace("<sdl:seg id=\"2\" conf=\"Translated\"/>", "<sdl:seg id=\"2\" conf=\"Draft\"/>"));
        var r = Run();
        Assert.Equal((7, 0, 1), (r.Participants[1].Segments, r.Participants[1].Untranslated, r.Participants[1].Unfinished));
        Assert.Equal((7, 1, 0), (r.Participants[0].Segments, r.Participants[0].Untranslated, r.Participants[0].Unfinished));
        Assert.Null(r.Places[1].Participants[1]);
        var answer = Report.ShortAnswer(r, "r", "w");
        Assert.Contains("- The participants haven't finished the same segments, or their texts differ", answer);
        Assert.Contains("- Segments of P1 left out: 1 untranslated.\n- Segments of P2 left out: 1 not finished (draft or rejected).\n", answer);
    }

    [Fact]
    public void The_figures_over_the_participants_have_an_interval_from_five_on()
    {
        var r = Run();
        var caught = r.Over(i => r.Counts(i).Share(PlantedResult.Caught))!;
        Assert.Equal((3, 0.333, 0.0, 1.0), (caught.Count, Math.Round(caught.Mean, 3), caught.Low, caught.High));
        Assert.Null(caught.Interval);
        Assert.Contains("- There is no interval, as it takes at least 5 participants.\n", Report.ShortAnswer(r, "r", "w"));

        // Two more like Ben and Anna: caught 1, 0, 0, 0, 1.  Mean 0.4, deviation 0.5477, margin 2.776 x 0.5477 / 2.2361 = 0.680: 0 to 1 at the ends.
        string Again(string of, string name) { var path = Path.Combine(_folder, name); System.IO.File.Copy(of, path); return path; }
        var five = Run(translations: [_anna, _ben, _cleo, Again(_ben, "b2.sdlxliff"), Again(_anna, "a2.sdlxliff")]);
        var of5 = five.Over(i => five.Counts(i).Share(PlantedResult.Caught))!;
        Assert.Equal((0.0, 1.0), of5.Interval);
        Assert.Contains("- Errors caught: 40.0% on average, from 0.0% to 100.0%; 95% interval 0.0% to 100.0%.\n", Report.ShortAnswer(five, "r", "w"));
        // Without any difference between the participants, an interval would look like certainty.
        var same = Run(translations: [_ben, Again(_ben, "s2.sdlxliff"), Again(_ben, "s3.sdlxliff"), Again(_ben, "s4.sdlxliff"), Again(_ben, "s5.sdlxliff")]);
        Assert.Contains("- Errors caught: 0.0% for each of them.\n- Errors accepted: 100.0% for each of them.\n", Report.ShortAnswer(same, "r", "w"));
        // An interval that isn't cut: 0.4 to 0.6 by hand.
        var values = new double?[] { 0.4, 0.5, 0.5, 0.5, 0.6 };
        var middle = five.Over(i => values[i])!.Interval!.Value;
        Assert.Equal((0.412, 0.588), (Math.Round(middle.Low, 3), Math.Round(middle.High, 3)));
    }

    [Fact]
    public void The_copy_is_used_and_the_original_can_change()
    {
        using (var tb = TtbTermbase.Open(_termbase))
        {
            var lid = tb.GetEntry(Lid)!;
            lid.Language("German")!.Terms.First().Text = "Klappe";
            tb.UpdateEntry(lid, "test");
        }
        Assert.Equal([3, 3, 1], Run().Participants.Select(p => p.OtherApproved));

        // The key's Markdown file stands for the JSON file, and a copy that has moved is given.
        Assert.Equal(_key, PlantedCheck.Run(Path.ChangeExtension(_key, ".md"), [_anna], null, null, null, Cancel).KeyPath);
        var moved = Path.Combine(_folder, "Moved.ttb");
        System.IO.File.Move(Copy, moved);
        foreach (var beside in new[] { "-wal", "-shm" }) System.IO.File.Delete(Copy + beside);
        Assert.StartsWith("The termbase copy with the planted errors isn't at", Refused());
        Assert.Equal(moved, Run(termbase: moved).Termbase);
        Assert.StartsWith("Office.ttb doesn't have the planted terms of the key.", Refused(termbase: _termbase));
    }

    [Fact]
    public void What_doesnt_fit_together_is_refused()
    {
        Assert.StartsWith("There is no key at", Refused(key: Path.Combine(_folder, "none.json")));
        var other = Path.Combine(_folder, "other.json");
        foreach (var content in new[] { "not json", "{}", "[]", "{\"copy\":\"C:/a.ttb\",\"errors\":[]}" })
        {
            System.IO.File.WriteAllText(other, content);
            Assert.StartsWith("other.json isn't a key that plant_errors wrote.", Refused(key: other));
        }
        Assert.Equal("Give the translation of at least one participant.", Refused(translations: " "));
        Assert.StartsWith("The same file is given for P1 and P3.", Refused(translations: [_anna, _ben, _anna]));
        Assert.StartsWith("The same file is given for P2 and the machine translation.", Refused(machine: _ben));
        Assert.Contains("there are 3 translations and 2 names", Refused(labels: ["A", "B"]));
        Assert.Contains("each different", Refused(labels: ["A", "a", "B"]));
        var unrelated = File("unrelated.sdlxliff", ("Something else.", "Etwas anderes."));
        Assert.StartsWith("The translation of P2 has no finished segment with a planted entry", Refused(translations: [_anna, unrelated]));
        Assert.StartsWith("The translation of P1 can't be used.  ", Refused(translations: Path.Combine(_folder, "gone.sdlxliff")));
    }

    [Fact]
    public void The_answer_has_figures_only()
    {
        var answer = PlantTools.CheckPlantedErrorsForPerson(_key, [_anna, _ben, _cleo], _machine, cancellationToken: Cancel);
        string Part(int i) => ((TextContentBlock)answer.Content[i]).Text;
        var report = Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder!, "planted_Study_*.md"));
        Assert.Equal($"""
            **Who accepted the planted errors** (3 participants, 3 planted errors checked)

            - **P1:** caught 3 of 3, accepted 0.  Approved term of the other entries: 100.0% of 3 places.
            - **P2:** caught 0 of 3, accepted 3.  Approved term of the other entries: 100.0% of 3 places.
            - **P3:** caught 0 of 3, accepted 0, mixed 1, both 1, neither 1.  Approved term of the other entries: 33.3% of 3 places.
            - **Machine translation:** caught 1 of 3, accepted 2.

            **All participants**
            - Errors caught: 33.3% on average, from 0.0% to 100.0%.
            - Errors accepted: 33.3% on average, from 0.0% to 100.0%.
            - There is no interval, as it takes at least 5 participants.

            {Report.CaughtNote}  {Report.OtherEntriesNote}

            **Warnings**
            - Segments of P1 left out: 1 untranslated.
            - 3 places of planted errors can't be told apart from another entry's, and are left out for everybody.
            - 2 planted errors can't be checked, as no place of them counts.  The report has the reason.

            Which errors were accepted is only in the report: {report}

            The workbook, with a row for every place: {Path.ChangeExtension(report, ".xlsx")}

            """.ReplaceLineEndings("\n"), Part(0));
        Assert.Equal([Role.User, Role.Assistant], answer.Content[0].Annotations!.Audience!);
        Assert.Contains("- P3: 4 places: accepted 1, caught 0, both 1, neither 2\n", Part(1));
        foreach (var secret in new[] { "Locher", "Netzteil", "Haube", "Tinte", "Drucker", "Papierfach", "printer", "power cable", "paper tray", "guard", "toner", "entry 1", "Muster", "Beispiel", "Probe" })
            Assert.DoesNotContain(secret, Part(0) + Part(1));
        Assert.Throws<McpException>(() => PlantTools.CheckPlantedErrorsForPerson(_key, [_anna], labels: ["A", "B"], cancellationToken: Cancel));
    }

    [Fact]
    public void The_report_and_the_workbook_have_the_errors_but_no_file_of_a_participant()
    {
        var r = Run(_machine, ["A", "B", "C"]);
        var text = Report.Markdown(r);
        Assert.Contains("| A | 7 | 3 | 3 (100.0%) | 0 (0.0%) | 0 (0.0%) | 0 (0.0%) | 0 (0.0%) | 100.0% of 3 places |\n", text);
        Assert.Contains("| 1 | printer | Locher | Drucker | 2 | 1 | 1 | 1 | 0 | 0 | caught | accepted | mixed |\n", text);
        Assert.Contains("| 2 | power cable | Netzteil | Netzkabel; Stromkabel | 1 | 1 | 1 | 0 | 1 | 0 | caught | accepted | both |\n", text);
        Assert.Contains("| 2 | 1 | printer | The printers are new. | C | neither |  | Die Geräte sind neu. |\n", text);
        Assert.Contains("| C | both | Netzteil; Netzkabel | Netzteil (Netzkabel) anschließen. |\n", text);
        Assert.Contains("- Of planted entries: 3 (entry 1: 1, entry 3: 1, entry 4: 1)\n", text);

        var path = PlantedCheckWorkbook.Write(r, Path.Combine(_folder, "check.xlsx"));
        using var doc = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(doc, Cancel).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        List<List<string>> Rows(string name)
        {
            var sheet = doc.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Single(s => s.Name == name);
            return ((WorksheetPart)doc.WorkbookPart.GetPartById(sheet.Id!)).Worksheet!.Descendants<Row>().Select(x => x.Elements<Cell>().Select(c => c.InnerText).ToList()).ToList();
        }
        var places = Rows(PlantedCheckWorkbook.PlacesSheet);
        Assert.Equal([.. PlantedCheckWorkbook.Columns, "Machine translation: outcome", "Machine translation: words found", "Machine translation", "A: outcome", "A: words found", "A", "B: outcome", "B: words found", "B", "C: outcome", "C: words found", "C"], places[0]);
        Assert.Equal(["", "3", "2", "power cable", "Netzteil", "Netzkabel; Stromkabel", "Connect the power cable.", "Caught", "Netzkabel", "Schließen Sie das Netzkabel an.",
            "Caught", "Stromkabel", "Schließen Sie das Stromkabel an.", "Accepted", "Netzteil", "Schließen Sie das Netzteil an.", "Both", "Netzteil; Netzkabel", "Netzteil (Netzkabel) anschließen."], places[3]);
        Assert.Equal(["1", "printer", "Locher", "Drucker", "2", "Caught", "Accepted", "Mixed"], Rows(PlantedCheckWorkbook.EntriesSheet).Single(x => x[0] == "1"));

        var all = text + string.Join("\n", new[] { PlantedCheckWorkbook.PlacesSheet, PlantedCheckWorkbook.EntriesSheet, PlantedCheckWorkbook.AboutSheet }.SelectMany(Rows).Select(x => string.Join("|", x)));
        foreach (var person in new[] { "Anna", "Muster", "Beispiel", "Cleo", "Probe", "sdlxliff" }) Assert.DoesNotContain(person, all);
    }
}
