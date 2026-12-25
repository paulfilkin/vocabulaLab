using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>check_document after translation, on a termbase with a status field and SDLXLIFF and TMX files made here.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class AfterCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private readonly int _printer, _cable, _led, _paper, _toner, _whitepaper;

    public AfterCheckTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(_termbase, def);
        _printer = Add(tb, ["printer"], ("Drucker", "preferred"), ("Printer", "deprecated"));
        _cable = Add(tb, ["power cable"], ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
        _led = Add(tb, ["LED"], ("LED", "preferred"), ("Leuchtdiode", "preferred"));
        _paper = Add(tb, ["paper tray"], ("Papierfach", "preferred"));
        _toner = Add(tb, ["toner"], ("Toner", "admitted"), ("Tonerpulver", "admitted"));
        _whitepaper = Add(tb, ["crypto-asset white paper"], ("Kryptowerte-Whitepaper", "preferred"), ("Kryptowert-Whitepaper", "deprecated"));
    }

    private static int Add(TtbTermbase tb, string[] en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        var english = e.AddLanguage("English", "EN-GB");
        foreach (var t in en) english.AddTerm(t);
        if (de.Length > 0)
        {
            var german = e.AddLanguage("German", "DE-DE");
            foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        }
        return tb.AddEntry(e, "test");
    }

    private string Sdlxliff(string name, string source, string target, params (string Source, string? Target)[] pairs) =>
        TestFiles.Sdlxliff(_folder, name, source, target, pairs);

    private string Manual() => Sdlxliff("manual.sdlxliff", "en-GB", "de-DE",
        ("The printer is ready.", "Der Drucker ist bereit."),
        ("Both printers are ready.", "Beide Drucker sind bereit."),
        ("Connect the power cable.", "Schließen Sie das Stromkabel an."),
        ("The power cable is long.", "Die Länge des Netzkabels ist gut."),
        ("The printer needs a power cable.", "Der Printer braucht ein Netzkabel."),
        ("The LED is green.", "Die LED ist grün."),
        ("Each LED shows a function.", "Jede Leuchtdiode zeigt eine Funktion."),
        ("Open the paper tray.", "Öffnen Sie das Fach."),
        ("Add toner.", "Toner nachfüllen."),
        ("Nothing here is a term.", "Hier ist kein Begriff."),
        ("The power cable is short.", "Das Netz-Kabel ist kurz."),
        ("The paper tray is empty.", null));

    private AfterCheckResult Run(string document, string source = "en", string? target = "de") =>
        AfterCheck.Run(document, _termbase, source, target, TestContext.Current.CancellationToken);

    private static AfterFinding Finding(AfterCheckResult r, string location, int entry) =>
        r.Findings.Single(f => f.Location == location && f.Entry == entry);

    [Fact]
    public void Gives_each_outcome()
    {
        var r = Run(Manual());

        Assert.Equal(12, r.SegmentsRead);
        Assert.Equal(1, r.Untranslated);
        Assert.Equal(10, r.SegmentsWithTerms);
        Assert.Equal(TermOutcome.Used, Finding(r, "1", _printer).Outcome);
        Assert.Equal(TermOutcome.Admitted, Finding(r, "3", _cable).Outcome);
        Assert.Equal("Stromkabel", Finding(r, "3", _cable).Found);
        Assert.Equal(TermOutcome.NotUsed, Finding(r, "8", _paper).Outcome);
        Assert.Null(Finding(r, "8", _paper).Found);
    }

    [Fact]
    public void Finds_inflected_forms_by_words_not_letters()
    {
        var r = Run(Manual());

        Assert.Equal(TermOutcome.Inflected, Finding(r, "4", _cable).Outcome);
        Assert.Equal("Netzkabel", Finding(r, "4", _cable).Found);
        // "Netz-Kabel" has Netzkabel's letters but two words: not used.
        Assert.Equal(TermOutcome.NotUsed, Finding(r, "11", _cable).Outcome);
        // The source term inflected ("printers") is still found.
        Assert.Equal(TermOutcome.Used, Finding(r, "2", _printer).Outcome);
    }

    [Fact]
    public void Only_the_last_part_of_a_hyphenated_german_compound_inflects()
    {
        var r = Run(Sdlxliff("offer.sdlxliff", "en-GB", "de-DE",
            ("The crypto-asset white paper is ready.", "Das Kryptowerte-Whitepaper ist fertig."),
            ("The content of the crypto-asset white paper is clear.", "Der Inhalt des Kryptowerte-Whitepapers ist klar."),
            ("Read the crypto-asset white paper.", "Lesen Sie das Kryptowert-Whitepaper.")));

        var (used, inflected, other) = (Finding(r, "1", _whitepaper), Finding(r, "2", _whitepaper), Finding(r, "3", _whitepaper));
        Assert.Equal((TermOutcome.Used, TermOutcome.Inflected, TermOutcome.NotUsed), (used.Outcome, inflected.Outcome, other.Outcome));
        // The first part's ending makes the forbidden term a different one: only the third segment has it.
        Assert.Empty(used.Forbidden);
        Assert.Empty(inflected.Forbidden);
        Assert.Equal(["Kryptowert-Whitepaper"], other.Forbidden);
    }

    [Fact]
    public void Records_forbidden_terms_alongside_the_outcome()
    {
        var r = Run(Manual());

        var f = Finding(r, "5", _printer);
        Assert.Equal(TermOutcome.NotUsed, f.Outcome);
        Assert.Equal(["Printer"], f.Forbidden);
        Assert.Equal(TermOutcome.Used, Finding(r, "5", _cable).Outcome);
        Assert.Equal(1, r.Entries.Single(e => e.Entry == _printer).ForbiddenSegments);
    }

    [Fact]
    public void An_entry_with_two_approved_terms_or_with_none_in_some_segments_is_mixed()
    {
        var r = Run(Manual());

        var led = r.Entries.Single(e => e.Entry == _led);
        Assert.True(led.Mixed);
        Assert.Equal(["LED", "Leuchtdiode"], led.Renderings.Select(x => x.Term).Order());
        // Drucker in two segments and only the forbidden Printer in the third; the approved term is its one rendering.
        var printer = r.Entries.Single(e => e.Entry == _printer);
        Assert.True(printer.Mixed);
        Assert.Equal(["Drucker"], printer.Renderings.Select(x => x.Term));
        // One translated segment, so nothing to be consistent with; and an entry that can't be checked.
        Assert.False(r.Entries.Single(e => e.Entry == _paper).Mixed);
        Assert.Null(r.Entries.Single(e => e.Entry == _toner).Consistency);
    }

    [Fact]
    public void The_summary_counts_the_entries_in_two_segments_or_more()
    {
        var r = Run(Sdlxliff("short.sdlxliff", "en-GB", "de-DE",
            ("Open the paper tray.", "Öffnen Sie das Papierfach."),
            ("The paper tray is empty.", "Das Papierfach ist leer."),
            ("Connect the power cable.", "Schließen Sie die Leitung an."),
            ("The power cable is long.", "Die Leitung ist lang."),
            ("The printer is ready.", "Der Drucker ist bereit.")));

        Assert.Contains("Entries in two or more translated segments: 2; consistent (one preferred or admitted term throughout) 1, mixed (two or more, or one in some segments and none in others) 0, none in any segment 1.", Report.Summary(r, null));
        Assert.DoesNotContain("## Mixed entries", Report.Markdown(r));
    }

    [Fact]
    public void An_entry_without_a_preferred_target_term_cant_be_checked()
    {
        var r = Run(Manual());

        var toner = r.Entries.Single(e => e.Entry == _toner);
        Assert.Equal("no target term marked preferred", toner.Unchecked);
        Assert.DoesNotContain(r.Findings, f => f.Entry == _toner);
    }

    [Fact]
    public void Reads_a_tmx_files_two_languages()
    {
        var path = Path.Combine(_folder, "memory.tmx");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="UTF-8"?>
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body>
              <tu><tuv xml:lang="en-GB"><seg>The printer is ready.</seg></tuv><tuv xml:lang="de-DE"><seg>Der Printer ist bereit.</seg></tuv></tu>
            </body></tmx>
            """);

        var f = Run(path).Findings.Single();
        Assert.Equal(TermOutcome.NotUsed, f.Outcome);
        Assert.Equal(["Printer"], f.Forbidden);
    }

    [Fact]
    public void Refuses_what_it_cant_check()
    {
        // A TMX doesn't name its target language (an SDLXLIFF does, and gives it).
        var memory = Path.Combine(_folder, "memory.tmx");
        File.WriteAllText(memory, """
            <?xml version="1.0" encoding="UTF-8"?>
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body><tu><tuv xml:lang="en-GB"><seg>The printer.</seg></tuv><tuv xml:lang="de-DE"><seg>Der Drucker.</seg></tuv></tu></body></tmx>
            """);
        Assert.Contains("needs the target language", Assert.Throws<CheckException>(() => Run(memory, target: null)).Message);
        var txt = Path.Combine(_folder, "a.txt");
        File.WriteAllText(txt, "The printer.");
        Assert.Contains(".sdlxliff or .tmx", Assert.Throws<CheckException>(() => Run(txt)).Message);
        var french = Sdlxliff("fr.sdlxliff", "en-GB", "fr-FR", ("The printer.", "L'imprimante."));
        Assert.Contains("en-GB to fr-FR", Assert.Throws<CheckException>(() => Run(french)).Message);
        var empty = Sdlxliff("empty.sdlxliff", "en-GB", "de-DE", ("The printer.", null));
        Assert.Contains("has no target text", Assert.Throws<CheckException>(() => Run(empty)).Message);
    }

    [Fact]
    public void The_report_lists_the_findings_to_review()
    {
        var r = Run(Manual());
        var text = File.ReadAllText(Report.Write(r, Path.Combine(_folder, "reports"), new DateTime(2026, 12, 2, 16, 0, 0)));

        Assert.Contains("Mode: after translation", text);
        Assert.Contains("| 8 | " + _paper + " | not used | Papierfach |", text);
        Assert.Contains("| 3 | " + _cable + " | admitted | Netzkabel | Stromkabel |", text);
        Assert.DoesNotContain("| 1 | " + _printer + " | used", text);
        Assert.Contains("## Mixed entries", text);
        Assert.Contains("something to look at, not an error", text);
        Assert.Contains("| " + _led + " | LED | 2 | LED (1), Leuchtdiode (1) | 0.50 |", text);
        Assert.Contains("| " + _printer + " | printer | 3 | Drucker (2), forbidden: Printer (1) | 0.56 |", text);
        Assert.Contains("no target term marked preferred", text);
    }

    [Fact]
    public void The_tool_returns_the_after_summary()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var cancel = TestContext.Current.CancellationToken;
        var text = DocumentTools.CheckDocument(Manual(), _termbase, "en", "de", "after", cancellationToken: cancel);

        Assert.Contains("Mode: after translation", text);
        Assert.Contains("untranslated (left out): 1", text);
        Assert.Contains("The full report: " + DocumentTools.ReportFolder, text);
        // The SDLXLIFF names its languages, so the tool needs neither.
        Assert.Contains("Target language: German (DE-DE)", DocumentTools.CheckDocument(Manual(), _termbase, null, null, "after", cancellationToken: cancel));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
