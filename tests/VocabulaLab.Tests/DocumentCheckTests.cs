using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>check_document before translation, on a termbase and documents made here.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class DocumentCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private readonly int _printer, _ink, _laser, _cable, _toner;

    public DocumentCheckTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        using var tb = TtbTermbase.Create(_termbase, def);
        _printer = Add(tb, ["printer"], ["Drucker"]);
        _ink = Add(tb, ["ink", "printing ink"], ["Tinte"]);
        _laser = Add(tb, ["laser printer"], ["Laserdrucker"]);
        _cable = Add(tb, ["cable"], []);
        _toner = Add(tb, ["toner cartridge"], ["Tonerkartusche"]);
    }

    private static int Add(TtbTermbase tb, string[] en, string[] de)
    {
        var e = Entry.New();
        foreach (var (name, code, terms) in new[] { ("English", "EN-GB", en), ("German", "DE-DE", de) })
        {
            if (terms.Length == 0) continue;
            var lg = e.AddLanguage(name, code);
            foreach (var t in terms) lg.AddTerm(t);
        }
        return tb.AddEntry(e, "test");
    }

    private string Document(string name, params string[] lines)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private static DocumentCheckResult Run(string document, string termbase, string source, string? target, CheckMode mode = CheckMode.Before) =>
        DocumentCheck.Run(document, termbase, source, target, mode, TestContext.Current.CancellationToken);

    private string Office() => Document("office.txt",
        "Switch the printer off before you open it.",
        "Both printers share one cable.",
        "Refill the ink and check the printing ink level.",
        "A laser printer needs no ink.",
        "Nothing here is a term.");

    [Fact]
    public void Finds_the_entries_the_document_uses_as_they_are_and_inflected()
    {
        var r = Run(Office(), _termbase, "English", null);

        Assert.Equal(5, r.SegmentsRead);
        Assert.Equal(4, r.SegmentsWithTerms);
        Assert.Equal(5, r.EntriesInTermbase);
        Assert.DoesNotContain(r.Entries, e => e.Entry == _toner);

        var printer = r.Entries.Single(e => e.Entry == _printer).Terms.Single();
        Assert.Equal(("printer", 3, 2, 1), (printer.Term, printer.Segments, printer.Exact, printer.Inflected));

        var ink = r.Entries.Single(e => e.Entry == _ink);
        Assert.Equal(2, ink.Segments);
        Assert.Equal(2, ink.Terms.Single(t => t.Term == "ink").Exact);
        Assert.Equal(1, ink.Terms.Single(t => t.Term == "printing ink").Exact);

        Assert.Equal(1, r.Entries.Single(e => e.Entry == _laser).Segments);
        Assert.Equal(1, r.Entries.Single(e => e.Entry == _cable).Segments);
        Assert.Equal(_printer, r.Entries[0].Entry);
    }

    [Fact]
    public void Gives_preferred_target_terms_or_says_why_there_are_none()
    {
        var r = Run(Office(), _termbase, "en", "de");

        Assert.Equal("German (DE-DE)", r.TargetLanguage);
        Assert.Equal(["Drucker"], r.Entries.Single(e => e.Entry == _printer).Preferred);
        var cable = r.Entries.Single(e => e.Entry == _cable);
        Assert.Empty(cable.Preferred);
        Assert.Equal("no target term", cable.TargetNote);
    }

    [Fact]
    public void Checks_readiness_for_the_entries_used_only()
    {
        var r = Run(Office(), _termbase, "EN-GB", null);

        Assert.NotNull(r.Readiness);
        Assert.Equal(4, r.Readiness!.Entries);
        Assert.Contains(r.Readiness.Findings, f => f.Kind == ReadinessKind.NoStatusField);
    }

    [Fact]
    public void No_entries_used_means_no_readiness_check()
    {
        var r = Run(Document("none.txt", "Nothing at all."), _termbase, "English", null);

        Assert.Empty(r.Entries);
        Assert.Equal(0, r.SegmentsWithTerms);
        Assert.Null(r.Readiness);
    }

    [Theory]
    [InlineData("English")]
    [InlineData("english")]
    [InlineData("EN-GB")]
    [InlineData("en")]
    public void Finds_the_language_by_name_locale_or_code(string language) =>
        Assert.Equal("English (EN-GB)", Run(Office(), _termbase, language, null).SourceLanguage);

    [Fact]
    public void An_unknown_language_names_the_termbases_languages()
    {
        var ex = Assert.Throws<CheckException>(() => Run(Office(), _termbase, "French", null));
        Assert.Contains("English (EN-GB), German (DE-DE)", ex.Message);
    }

    [Fact]
    public void Refuses_what_it_cant_check()
    {
        Assert.Throws<CheckException>(() => Run(Document("a.pdf", "x"), _termbase, "en", null));
        Assert.Throws<CheckException>(() => Run(Path.Combine(_folder, "missing.txt"), _termbase, "en", null));
        Assert.Throws<CheckException>(() => Run(Office(), Path.Combine(_folder, "Office.sdltb"), "en", null));
        Assert.Throws<CheckException>(() => Run(Office(), _termbase, "en", null, CheckMode.After));
    }

    [Fact]
    public void Reads_a_tmx_files_source_language()
    {
        var path = Path.Combine(_folder, "memory.tmx");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="UTF-8"?>
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body>
              <tu><tuv xml:lang="en-GB"><seg>The printer is out of ink.</seg></tuv><tuv xml:lang="de-DE"><seg>Der Drucker hat keine Tinte.</seg></tuv></tu>
              <tu><tuv xml:lang="en-GB"><seg>Unrelated text.</seg></tuv><tuv xml:lang="de-DE"><seg>Anderer Text.</seg></tuv></tu>
            </body></tmx>
            """);

        var r = Run(path, _termbase, "en", null);

        Assert.Equal(2, r.SegmentsRead);
        Assert.Equal(1, r.SegmentsWithTerms);
        Assert.Contains(r.Entries, e => e.Entry == _printer);
        Assert.Contains(r.Entries, e => e.Entry == _ink);
    }

    [Fact]
    public void The_report_lists_every_entry_and_the_findings()
    {
        var r = Run(Office(), _termbase, "en", "de");
        var path = Report.Write(r, Path.Combine(_folder, "reports"), new DateTime(2026, 12, 2, 10, 30, 0));

        Assert.Equal("office_20261202-103000.md", Path.GetFileName(path));
        var text = File.ReadAllText(path);
        Assert.Contains("# Document check: office.txt", text);
        Assert.Contains("| Entry | Segments | Terms found | Preferred target |", text);
        Assert.Contains("printer (2 as it is, 1 inflected)", text);
        Assert.Contains("(no target term)", text);
        Assert.Contains("no status field", text);
    }

    [Fact]
    public void Reports_with_the_same_name_and_time_have_their_own_files()
    {
        var folder = Path.Combine(_folder, "reports");
        var now = new DateTime(2026, 12, 25, 9, 15, 0);
        var first = Report.Write(Run(Document("guide.txt", "Switch the printer off."), _termbase, "en", "de"), folder, now);
        var second = Report.Write(Run(Document("guide.html", "<p>Refill the ink.</p>"), _termbase, "en", "de"), folder, now);

        Assert.Equal("guide_20261225-091500.md", Path.GetFileName(first));
        Assert.Equal("guide_20261225-091500-2.md", Path.GetFileName(second));
        Assert.Equal(2, Directory.GetFiles(folder).Length);
        Assert.Contains("# Document check: guide.txt", File.ReadAllText(first));
        Assert.Contains("# Document check: guide.html", File.ReadAllText(second));
    }

    [Fact]
    public async Task Reports_written_at_the_same_moment_have_their_own_files()
    {
        const int count = 32;
        var folder = Path.Combine(_folder, "reports");
        var now = new DateTime(2026, 12, 25, 9, 15, 0);
        var r = Run(Office(), _termbase, "en", "de");
        using var start = new Barrier(count);
        var cancel = TestContext.Current.CancellationToken;
        // A thread for each, let go together, so that they ask for the same name at once.
        var paths = await Task.WhenAll(Enumerable.Range(1, count).Select(n => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait(cancel);
            return Report.Write(r with { Document = Path.Combine($"copy {n}", "office.txt") }, folder, now);
        }, cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

        Assert.Equal(count, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(count, Directory.GetFiles(folder).Length);
        for (var n = 1; n <= count; n++)
            Assert.Contains($"Document: {Path.Combine($"copy {n}", "office.txt")}  \n", File.ReadAllText(paths[n - 1]));
    }

    [Fact]
    public void The_tool_returns_the_summary_and_the_reports_path()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var cancel = TestContext.Current.CancellationToken;
        var text = DocumentTools.CheckDocument(Office(), _termbase, "en", "de", cancellationToken: cancel);

        Assert.Contains("Entries used: 4 of 5.", text);
        Assert.Contains("(80.0%)", text);
        Assert.Contains("The full report: " + DocumentTools.ReportFolder, text);
        Assert.Throws<McpException>(() => DocumentTools.CheckDocument(Office(), _termbase, "fr", cancellationToken: cancel));
        Assert.Throws<McpException>(() => DocumentTools.CheckDocument(Office(), _termbase, "en", mode: "sideways", cancellationToken: cancel));
    }

    /// <summary>
    /// Candidates: power button (4 times) and paper tray (3) aren't in the termbase; printer and printers are (as it is
    /// and inflected), and so are toner cartridges (inflected, toner cartridge).
    /// </summary>
    private string Manual() => Document("manual.txt",
        "Open the paper tray before you switch the printer on.",
        "The paper tray holds 100 sheets.",
        "Close the paper tray and use the power button.",
        "Both printers have a power button.",
        "Press the power button for five seconds.",
        "The printer is quiet.",
        "The power button glows.",
        "Keep spare toner cartridges.",
        "Recycle old toner cartridges.");

    [Fact]
    public void Lists_the_terms_the_termbase_lacks_most_frequent_first()
    {
        var r = Run(Manual(), _termbase, "en", null);

        Assert.Equal(["power button", "paper tray"], r.Missing!.Select(m => m.Term));
        var button = r.Missing![0];
        Assert.Equal((4, 4, 1), (button.Occurrences, button.Segments, button.Files));
        Assert.Equal(("manual.txt", "3", "Close the paper tray and use the power button."), (button.SampleFile, button.SampleLocation, button.Sample));
        Assert.Equal(2, r.CandidatesKnown);
        Assert.Equal(r.CandidatesFound, r.CandidatesKnown + 2);
        Assert.DoesNotContain(r.Missing!, m => m.Forms.Any(f => f.Contains("printer", StringComparison.OrdinalIgnoreCase) || f.Contains("toner", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void The_cap_limits_the_missing_terms_and_0_leaves_them_out()
    {
        var cancel = TestContext.Current.CancellationToken;
        Assert.Equal(["power button"], DocumentCheck.Run(Manual(), _termbase, "en", null, cancel: cancel, candidates: 1).Missing!.Select(m => m.Term));
        var none = DocumentCheck.Run(Manual(), _termbase, "en", null, cancel: cancel, candidates: 0);
        Assert.Null(none.Missing);
        Assert.DoesNotContain("Terms not in the termbase", Report.Markdown(none));
        Assert.Contains("can't be negative", Assert.Throws<CheckException>(() => DocumentCheck.Run(Manual(), _termbase, "en", null, cancel: cancel, candidates: -1)).Message);
        Assert.Throws<McpException>(() => DocumentTools.CheckDocument(Manual(), _termbase, "en", candidates: -1, cancellationToken: cancel));
    }

    [Fact]
    public void The_report_lists_the_missing_terms()
    {
        var r = Run(Manual(), _termbase, "en", null);

        var text = Report.Markdown(r);
        Assert.Contains("## Terms not in the termbase", text);
        Assert.Contains("already in the termbase: 2; not in it: 2.", text);
        Assert.Contains("| power button | power button | 4 | 4 | 3: Close the paper tray and use the power button. |", text);
        Assert.Contains("not judged", text);
        var summary = Report.Summary(r, null);
        Assert.Contains("- power button: 4 occurrences in 4 segments", summary);
    }

    /// <summary>A termbase with spellings that differ in case or separator, and languages without a region (EN, DE).</summary>
    private (string Path, int MistJet, int PhotoPrinter) Variants()
    {
        var path = Path.Combine(_folder, "Variants.ttb");
        var def = new TermbaseDefinition { Name = "Variants" };
        def.Languages.Add(new IndexDefinition("English", "EN"));
        def.Languages.Add(new IndexDefinition("German", "DE"));
        using var tb = TtbTermbase.Create(path, def);
        int Add(params string[] en)
        {
            var e = Entry.New();
            var lg = e.AddLanguage("English", "EN");
            foreach (var t in en) lg.AddTerm(t);
            return tb.AddEntry(e, "test");
        }
        return (path, Add("MistJet", "Mistjet"), Add("photo printer", "photo-printer"));
    }

    [Fact]
    public void Spellings_that_differ_in_case_or_separator_are_one_term()
    {
        var (termbase, mistJet, photoPrinter) = Variants();
        var document = Document("variants.txt",
            "MistJet technology keeps the nozzles clean.",
            "This photo printer prints borderless.",
            "The photo-printer is quiet.",
            "Both photo printers are in stock.");

        var r = Run(document, termbase, "English", null);

        var jet = r.Entries.Single(e => e.Entry == mistJet).Terms.Single();
        Assert.Equal(["MistJet", "Mistjet"], jet.Spellings);
        Assert.Equal((1, 1, 0), (jet.Segments, jet.Exact, jet.Inflected));

        var photo = r.Entries.Single(e => e.Entry == photoPrinter).Terms.Single();
        Assert.Equal(["photo printer", "photo-printer"], photo.Spellings);
        Assert.Equal((3, 2, 1), (photo.Segments, photo.Exact, photo.Inflected));

        var text = Report.Markdown(r);
        Assert.Contains("MistJet / Mistjet (1)", text);
        Assert.Contains("photo printer / photo-printer (2 as it is, 1 inflected)", text);
    }

    [Fact]
    public void The_region_finding_names_the_languages_own_code()
    {
        var (termbase, _, _) = Variants();
        var r = Run(Document("jet.txt", "MistJet inside."), termbase, "English", null);

        var text = Report.Markdown(r);
        Assert.Contains("Language English has the code EN, without a country or region.", text);
        Assert.Contains("Language German has the code DE, without a country or region.", text);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
