using System.Security;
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
    private readonly int _printer, _cable, _led, _paper, _toner;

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

    /// <summary>An SDLXLIFF file with one segment per pair; a null target leaves the segment empty.</summary>
    private string Sdlxliff(string name, string source, string target, params (string Source, string? Target)[] pairs)
    {
        var units = string.Concat(pairs.Select((p, i) =>
            $"""
            <trans-unit id="u{i + 1}">
              <source>{SecurityElement.Escape(p.Source)}</source>
              <seg-source><mrk mtype="seg" mid="{i + 1}">{SecurityElement.Escape(p.Source)}</mrk></seg-source>
              <target><mrk mtype="seg" mid="{i + 1}">{SecurityElement.Escape(p.Target ?? "")}</mrk></target>
              <sdl:seg-defs><sdl:seg id="{i + 1}" conf="{(p.Target is null ? "Draft" : "Translated")}"/></sdl:seg-defs>
            </trans-unit>
            """));
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <xliff version="1.2" xmlns="urn:oasis:names:tc:xliff:document:1.2" xmlns:sdl="http://sdl.com/FileTypes/SdlXliff/1.0">
              <file original="test.docx" source-language="{source}" target-language="{target}" datatype="x-sdlfilterframework2">
                <body>{units}</body>
              </file>
            </xliff>
            """);
        return path;
    }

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
    public void An_entry_rendered_by_two_target_terms_is_inconsistent()
    {
        var r = Run(Manual());

        var led = r.Entries.Single(e => e.Entry == _led);
        Assert.True(led.Inconsistent);
        Assert.Equal(["LED", "Leuchtdiode"], led.Renderings.Select(x => x.Term).Order());
        Assert.False(r.Entries.Single(e => e.Entry == _printer).Inconsistent);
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
        var manual = Manual();
        Assert.Contains("needs the target language", Assert.Throws<CheckException>(() => Run(manual, target: null)).Message);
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
        Assert.Contains("## Inconsistent entries", text);
        Assert.Contains("no target term marked preferred", text);
    }

    [Fact]
    public void The_tool_returns_the_after_summary()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var cancel = TestContext.Current.CancellationToken;
        var text = DocumentTools.CheckDocument(Manual(), _termbase, "en", "de", "after", cancel);

        Assert.Contains("Mode: after translation", text);
        Assert.Contains("untranslated (left out): 1", text);
        Assert.Contains("The full report: " + DocumentTools.ReportFolder, text);
        Assert.Throws<McpException>(() => DocumentTools.CheckDocument(Manual(), _termbase, "en", null, "after", cancel));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
