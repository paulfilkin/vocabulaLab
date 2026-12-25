using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>check_document on a translation without its source, on termbases and documents made here.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class TargetOnlyCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private readonly int _printer, _cable, _tray, _toner, _whitepaper;

    public TargetOnlyCheckTests()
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
        _tray = Add(tb, [], ("Papierfach", "preferred"));
        _toner = Add(tb, ["toner"], ("Toner", null), ("Tonerpulver", "preferred"));
        _whitepaper = Add(tb, ["crypto-asset white paper"], ("Kryptowerte-Whitepaper", "preferred"), ("Kryptowert-Whitepaper", "deprecated"));
    }

    private static int Add(TtbTermbase tb, string[] en, params (string Term, string? Status)[] de)
    {
        var e = Entry.New();
        if (en.Length > 0)
        {
            var english = e.AddLanguage("English", "EN-GB");
            foreach (var t in en) english.AddTerm(t);
        }
        var german = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in de)
        {
            var tg = german.AddTerm(term);
            if (status is not null) tg.AddField("Status", status);
        }
        return tb.AddEntry(e, "test");
    }

    private string Document(string name, params string[] lines)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private string Translation() => Document("handbuch.txt",
        "Der Drucker ist bereit.",
        "Beide Drucker und der Printer sind bereit.",
        "Schließen Sie das Stromkabel an.",
        "Die Länge des Netzkabels ist gut.",
        "Öffnen Sie das Papierfach.",
        "Füllen Sie Toner nach.",
        "Hier ist kein Begriff.");

    private TargetOnlyResult Run(string document, string? language = "de", string? termbase = null) =>
        TargetOnlyCheck.Run(document, termbase ?? _termbase, language, TestContext.Current.CancellationToken);

    private static TargetTermHit Term(TargetOnlyResult r, int entry, string term) =>
        r.Entries.Single(e => e.Entry == entry).Terms.Single(t => t.Term == term);

    [Fact]
    public void Counts_each_status_and_inflected_forms()
    {
        var r = Run(Translation());

        Assert.Equal("German (DE-DE)", r.Language);
        Assert.Equal(7, r.SegmentsRead);
        Assert.Equal(6, r.SegmentsWithTerms);
        Assert.Equal((TermStatus.Preferred, 2), (Term(r, _printer, "Drucker").Status, Term(r, _printer, "Drucker").Segments));
        Assert.Equal(TermStatus.Forbidden, Term(r, _printer, "Printer").Status);
        Assert.Equal(TermStatus.Admitted, Term(r, _cable, "Stromkabel").Status);
        var netz = Term(r, _cable, "Netzkabel");
        Assert.Equal((TermStatus.Preferred, 0, 1), (netz.Status, netz.Exact, netz.Inflected));
        Assert.Equal((4, 2, 1), (r.Count(TermStatus.Preferred), r.Count(TermStatus.Admitted), r.Count(TermStatus.Forbidden)));
    }

    [Fact]
    public void A_term_without_a_status_is_admitted_and_an_entry_without_a_source_term_counts()
    {
        var r = Run(Translation());

        Assert.Equal(TermStatus.Admitted, Term(r, _toner, "Toner").Status);
        Assert.Equal(TermStatus.Preferred, Term(r, _tray, "Papierfach").Status);
    }

    [Fact]
    public void Without_a_status_field_the_first_term_is_preferred()
    {
        var path = Path.Combine(_folder, "Plain.ttb");
        var def = new TermbaseDefinition { Name = "Plain" };
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        int id;
        using (var tb = TtbTermbase.Create(path, def))
        {
            var e = Entry.New();
            var german = e.AddLanguage("German", "DE-DE");
            german.AddTerm("Drucker");
            german.AddTerm("Druckgerät");
            id = tb.AddEntry(e, "test");
        }

        var r = Run(Document("plain.txt", "Der Drucker.", "Das Druckgerät."), termbase: path);

        Assert.Equal(TermStatus.Preferred, Term(r, id, "Drucker").Status);
        Assert.Equal(TermStatus.Admitted, Term(r, id, "Druckgerät").Status);
    }

    [Fact]
    public void Lists_forbidden_terms_and_entries_with_mixed_terms()
    {
        var r = Run(Translation());

        var f = Assert.Single(r.Forbidden);
        Assert.Equal(("2", _printer, "Printer"), (f.Location, f.Entry, f.Term));
        var printer = r.Entries.Single(e => e.Entry == _printer);
        Assert.True(printer.Inconsistent);
        Assert.Equal(1, printer.ForbiddenSegments);
        Assert.True(r.Entries.Single(e => e.Entry == _cable).Inconsistent);
        Assert.False(r.Entries.Single(e => e.Entry == _tray).Inconsistent);
    }

    [Fact]
    public void A_forbidden_compound_isnt_found_in_one_whose_first_part_differs()
    {
        var r = Run(Document("offer.txt",
            "Das Kryptowerte-Whitepaper ist fertig.",
            "Der Inhalt des Kryptowerte-Whitepapers ist klar."));

        Assert.Empty(r.Forbidden);
        var term = Assert.Single(Assert.Single(r.Entries).Terms);
        Assert.Equal(("Kryptowerte-Whitepaper", TermStatus.Preferred, 1, 1), (term.Term, term.Status, term.Exact, term.Inflected));

        var other = Assert.Single(Run(Document("other.txt", "Lesen Sie das Kryptowert-Whitepaper.")).Forbidden);
        Assert.Equal((_whitepaper, "Kryptowert-Whitepaper"), (other.Entry, other.Term));
    }

    [Fact]
    public void Reads_an_sdlxliff_files_targets_and_a_tmx_files_language()
    {
        var sdlxliff = TestFiles.Sdlxliff(_folder, "manual.sdlxliff", "en-GB", "de-DE", ("The printer.", "Der Printer."), ("Empty.", null));
        var r = Run(sdlxliff);
        Assert.Equal((1, 1), (r.SegmentsRead, r.Untranslated));
        Assert.Equal("1", Assert.Single(r.Forbidden).Location);

        var tmx = Path.Combine(_folder, "memory.tmx");
        File.WriteAllText(tmx, """
            <?xml version="1.0" encoding="UTF-8"?>
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body>
              <tu><tuv xml:lang="en-GB"><seg>The printer.</seg></tuv><tuv xml:lang="de-DE"><seg>Der Drucker.</seg></tuv></tu>
            </body></tmx>
            """);
        Assert.Equal(TermStatus.Preferred, Term(Run(tmx), _printer, "Drucker").Status);
    }

    [Fact]
    public void Refuses_what_it_cant_check()
    {
        Assert.Contains("needs the translation's language", Assert.Throws<CheckException>(() => Run(Translation(), language: null)).Message);
        Assert.Throws<CheckException>(() => Run(Document("a.pdf", "x")));
        var french = TestFiles.Sdlxliff(_folder, "fr.sdlxliff", "en-GB", "fr-FR", ("The printer.", "L'imprimante."));
        Assert.Contains("not into DE-DE", Assert.Throws<CheckException>(() => Run(french)).Message);
        var empty = TestFiles.Sdlxliff(_folder, "empty.sdlxliff", "en-GB", "de-DE", ("The printer.", null));
        Assert.Contains("has no translated text", Assert.Throws<CheckException>(() => Run(empty)).Message);
    }

    [Fact]
    public void The_report_says_what_it_cant_count()
    {
        var r = Run(Translation());
        var text = File.ReadAllText(Report.Write(r, Path.Combine(_folder, "reports"), new DateTime(2026, 12, 2, 17, 0, 0)));

        Assert.Contains("Mode: target only", text);
        Assert.Contains("Without the source, terms the translation should have used and didn't can't be counted.", text);
        Assert.Contains("Drucker (preferred, 2); Printer (forbidden, 1)", text);
        Assert.Contains("Netzkabel (preferred, 0 as it is, 1 inflected)", text);
        Assert.Contains("| 2 | " + _printer + " | Printer | Beide Drucker und der Printer sind bereit. |", text);
        Assert.Contains("## Inconsistent entries", text);
    }

    [Fact]
    public void The_tool_needs_no_source_language_for_target_only()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var cancel = TestContext.Current.CancellationToken;
        var text = DocumentTools.CheckDocument(Translation(), _termbase, targetLanguage: "de", mode: "target_only", cancellationToken: cancel);

        Assert.Contains("Mode: target only", text);
        Assert.Contains("The full report: " + DocumentTools.ReportFolder, text);
        Assert.Throws<McpException>(() => DocumentTools.CheckDocument(Translation(), _termbase, null, "de", "before", cancellationToken: cancel));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
