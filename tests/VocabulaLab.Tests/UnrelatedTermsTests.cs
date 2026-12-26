using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The entries drawn for the condition 'unrelated', and how many of them the translations use, against values worked out by hand.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class UnrelatedTermsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _source;
    private readonly int _printer, _cable, _tray, _lid, _cover, _network, _toner, _fuse, _button;

    private static readonly string[] Sources =
        ["The printer is ready.", "Connect the power cable to the printer.", "Close the lid.", "Press start.", "Open the paper tray."];

    public UnrelatedTermsTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        using var tb = Create(_termbase);
        _printer = Add(tb, "printer", ("Drucker", "preferred"), ("Printer", "deprecated"));
        _cable = Add(tb, "power cable", ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
        _tray = Add(tb, "paper tray", ("Papierfach", "preferred"));
        _lid = Add(tb, "lid", ("Deckel", "preferred"));
        _cover = Add(tb, "cover", ("Abdeckung", "preferred"), ("Deckel", "deprecated"));
        _network = Add(tb, "network device", ("Netzwerk-Drucker", "preferred"));
        _toner = Add(tb, "toner", ("Toner", "preferred"));
        _fuse = Add(tb, "fuse", ("Sicherung", "preferred"));
        _button = Add(tb, "button", ("Taste", "preferred"));
        Add(tb, "lever"); // No target term, so it can't be sent.
        _source = Guide("guide.sdlxliff", Sources);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static TtbTermbase Create(string path)
    {
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        return TtbTermbase.Create(path, def);
    }

    private static int Add(TtbTermbase tb, string en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(en);
        if (de.Length > 0)
        {
            var german = e.AddLanguage("German", "DE-DE");
            foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        }
        return tb.AddEntry(e, "test");
    }

    private string Guide(string name, params string[] sources) =>
        TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", sources.Select(s => (s, (string?)null)).ToArray());

    private PreparedRun Prepare(int? seed, int batch = 2, string? termbase = null, string? source = null, params Condition[] conditions) =>
        TranslationRun.Prepare(source ?? _source, termbase ?? _termbase, null, null,
            new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, batch, 1, null)
            { Conditions = conditions.Length > 0 ? conditions : [Condition.Without, Condition.With, Condition.Unrelated], DrawSeed = seed }, _ => null);

    [Fact]
    public void Each_segment_gets_as_many_entries_as_with_and_none_that_has_to_do_with_its_request()
    {
        // Requests of two segments.  The first has the printer and the cable: the network device's term has the printer's
        // inside it.  The second has the lid, which the cover has as a term not to use.  The third has the tray.
        int[][] free =
        [
            [_tray, _lid, _cover, _toner, _fuse, _button], [_tray, _lid, _cover, _toner, _fuse, _button],
            [_printer, _cable, _tray, _network, _toner, _fuse, _button], [],
            [_printer, _cable, _lid, _cover, _network, _toner, _fuse, _button],
        ];
        var seen = free.Select(_ => new HashSet<int>()).ToList();
        for (var seed = 1; seed <= 100; seed++)
        {
            var run = Prepare(seed);
            Assert.Equal([1, 2, 1, 0, 1], run.Units.Select(u => u.Terms.Count));
            Assert.Equal([1, 2, 1, 0, 1], run.Units.Select(u => u.Unrelated.Count));
            Assert.All(run.Units, u => Assert.Equal(u.Unrelated.Select(t => t.Entry).Distinct().Order(), u.Unrelated.Select(t => t.Entry)));
            foreach (var u in run.Units) seen[u.Number - 1].UnionWith(u.Unrelated.Select(t => t.Entry));
            Assert.Equal((seed, 5, 0, 5), (run.Drawn!.Seed, run.Drawn.Needed, run.Drawn.Missing, run.Drawn.Drawn));
        }
        // Over the seeds each of the others is drawn, and no other one.
        Assert.All(free.Zip(seen), x => Assert.Equal(x.First.Order(), x.Second.Order()));
    }

    [Fact]
    public void The_same_seed_draws_the_same_entries_and_the_draw_has_what_is_sent()
    {
        static string Sent(PreparedRun r) => Prompt.User(r.Units, Condition.Unrelated);
        var run = Prepare(7);
        Assert.Equal(Sent(run), Sent(Prepare(7)));
        Assert.Contains(Enumerable.Range(8, 5), seed => Sent(Prepare(seed)) != Sent(run));
        // Without a seed the one used is given, and draws them again.
        var random = Prepare(null);
        Assert.Equal(Sent(random), Sent(Prepare(random.Drawn!.Seed)));

        Assert.Equal([1, 2, 3, 5], run.Drawn!.Segments.Select(s => s.Segment));
        Assert.All(run.Drawn.Segments, s => Assert.Equal(run.Units[s.Segment - 1].Unrelated.Select(t => t.Entry), s.Entries));
        // An entry goes with its source term and all its target terms, as in 'with', and without its number.
        var printer = Enumerable.Range(1, 50).SelectMany(seed => Prepare(seed).Units).SelectMany(u => u.Unrelated).First(t => t.Entry == _printer);
        Assert.Equal(("printer", "Drucker", "Printer"), (printer.Source, Assert.Single(printer.Preferred), Assert.Single(printer.DoNotUse)));
        Assert.DoesNotContain("entry", Sent(run), StringComparison.OrdinalIgnoreCase);

        // A run without the condition draws nothing, whatever the seed.
        Assert.Null(Prepare(7, conditions: [Condition.Without, Condition.With]).Drawn);
    }

    [Fact]
    public void Each_entry_is_as_likely_to_be_drawn_as_another()
    {
        var entries = Enumerable.Range(0, 6).Select(e => new UnrelatedTerms.Candidate(new SegmentTerm(e, $"source {e}", [$"Wort{e}"], [], []),
            e == 0 ? new HashSet<int> { 0 } : [])).ToList();
        var german = CultureInfo.GetCultureInfo("de-DE");
        var drawn = Enumerable.Range(1, 1000).Select(seed => UnrelatedTerms.Draw(entries, 1, 10, seed, german, null, default).Terms[0].Single().Entry)
            .CountBy(e => e).ToDictionary();
        // 200 each on average, with a deviation of 13.
        Assert.Equal([1, 2, 3, 4, 5], drawn.Keys.Order());
        Assert.All(drawn.Values, n => Assert.InRange(n, 150, 250));
    }

    [Fact]
    public void Too_few_entries_are_counted_and_none_is_refused()
    {
        var small = Path.Combine(_folder, "Small.ttb");
        using (var tb = Create(small))
        {
            Add(tb, "printer", ("Drucker", "preferred"));
            Add(tb, "power cable", ("Netzkabel", "preferred"));
            Add(tb, "paper tray", ("Papierfach", "preferred"));
        }
        // One segment to a request.  The second needs two and has only the tray to draw from.
        var run = Prepare(1, batch: 1, termbase: small);
        Assert.Equal([1, 1, 0, 0, 1], run.Units.Select(u => u.Unrelated.Count));
        Assert.Equal((4, 1, 1, 3), (run.Drawn!.Needed, run.Drawn.Missing, run.Drawn.SegmentsShort, run.Drawn.Drawn));

        // In one request every entry is found.
        string Refused(int batch, string source) => Assert.Throws<CheckException>(() => Prepare(1, batch, small, source)).Message;
        Assert.Equal("There is no entry to draw for the condition 'unrelated': each one is found in the segments of the same request, or has a target term of one that is.  "
            + "Use a termbase with more entries, or a smaller batch size, which leaves more to draw from, or leave the condition out.", Refused(5, _source));
        var all = Guide("all.sdlxliff", "Put the paper tray and the power cable in the printer.");
        Assert.EndsWith("Use a termbase with more entries, or leave the condition out.", Refused(1, all));
        Assert.StartsWith("No segment of none.sdlxliff has a termbase term, so the condition 'unrelated' has no number of entries to match", Refused(5, Guide("none.sdlxliff", "Press start.")));
    }

    /// <summary>Two runs of 'with' and 'unrelated'.  A null leaves the segment untranslated.</summary>
    private string TwoRuns()
    {
        var folder = Path.Combine(_folder, "runs", "two");
        Directory.CreateDirectory(folder);
        string?[] plain = ["Der Drucker ist bereit.", "Schließen Sie das Netzkabel an den Drucker an.", "Schließen Sie den Deckel.", "Drücken Sie auf Start.", "Öffnen Sie das Papierfach."];
        void Write(int run, string condition, params (int Segment, string? Text)[] changes)
        {
            var texts = plain.ToArray();
            foreach (var (segment, text) in changes) texts[segment - 1] = text;
            TmxWriter.Write(Path.Combine(folder, TranslationRun.FileName(run, condition)), "en-GB", "de-DE",
                Sources.Select((s, i) => new SourceUnit(i + 1, $"place {i + 1}", s, [])).ToList(),
                texts.Index().Where(t => t.Item is not null).ToDictionary(t => t.Index + 1, t => t.Item!), "test", "1");
        }
        Write(1, "with");
        // Four of the five that were sent.  The toner in segment 4 wasn't sent there.
        Write(1, "unrelated", (1, "Der Toner ist bereit."), (2, "Schließen Sie die Sicherung mit der Taste an den Drucker an."), (3, "Schließen Sie den Drucker."), (4, "Drücken Sie auf Toner."));
        // The printer in segment 3 without having been sent there.
        Write(2, "with", (3, "Schließen Sie den Deckel am Drucker."));
        // One of the four sent in the segments translated on both sides, inflected.
        Write(2, "unrelated", (1, null), (2, "Schließen Sie die Sicherungen an den Drucker an."));

        JsonObject Drawn(int segment, params int[] entries) => new() { ["segment"] = segment, ["entries"] = new JsonArray([.. entries.Select(e => (JsonNode)e)]) };
        JsonObject Named(string name, string partner) => new() { ["name"] = name, ["comparedWith"] = partner, ["systemPrompt"] = "" };
        var unrelated = Named("unrelated", "with");
        unrelated["drawn"] = new JsonObject
        {
            ["seed"] = 7, ["needed"] = 5, ["missing"] = 0,
            ["segments"] = new JsonArray(Drawn(1, _toner), Drawn(2, _fuse, _button), Drawn(3, _printer), Drawn(5, _toner)),
        };
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), new JsonObject
        {
            ["state"] = "done", ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = 2, ["source"] = "guide.txt",
            ["termbase"] = _termbase, ["termbaseSha256"] = TranslationRun.Sha256(_termbase),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
            ["conditions"] = new JsonArray(Named("without", "").With("comparedWith", null), Named("with", "without"), unrelated),
            ["files"] = new JsonArray([.. new[] { "run1-with", "run1-unrelated", "run2-with", "run2-unrelated" }
                .Select(f => (JsonNode)new JsonObject { ["file"] = f + ".tmx", ["translated"] = f == "run2-unrelated" ? 4 : 5, ["modelsReturned"] = new JsonObject { ["model-a"] = 1 } })]),
        }.ToJsonString());
        return folder;
    }

    [Fact]
    public void The_unrelated_terms_used_match_values_worked_out_by_hand()
    {
        var cancel = TestContext.Current.CancellationToken;
        var c = Assert.Single(RunsCheck.Run(TwoRuns(), cancel: cancel).Comparisons);
        Assert.Equal(("with", "unrelated"), (c.Baseline, c.Condition));
        var used = c.Unrelated!;
        Assert.Equal(("unrelated", 4.5, 4, 5), (used.Condition, used.Sent.Mean, used.Sent.Low, used.Sent.High));
        Assert.Equal((0.5, 0, 1), (used.First.Mean, used.First.Low, used.First.High));
        Assert.Equal((2.5, 1, 4), (used.Second.Mean, used.Second.Low, used.Second.High));

        DocumentTools.ReportFolder = _folder;
        const string text = "Unrelated terms used: 'with' 0.5 (0 to 1), 'unrelated' 2.5 (1 to 4); 'unrelated' was sent 4.5 in a run";
        const string note = "'with' wasn't sent the unrelated terms: its figure is how many turn up by themselves.\n";
        var answer = CompareTools.CompareRuns(TwoRuns(), cancellationToken: cancel);
        Assert.Contains($"- {text}\n- {note}", answer);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "runs_two_*.md")));
        Assert.Contains($"\n{text}.  {note}", report);

        Assert.EndsWith("\n- Unrelated terms used, in a run: 'with' 0.5, 'unrelated' 2.5, of the 4.5 that 'unrelated' was sent.\n",
            Report.ShortAnswer(RunsCheck.Run(TwoRuns(), cancel: cancel), null).Split("\n\n**Warnings**")[0] + "\n");

        // The other way round, the condition sent them is the baseline.
        c = Assert.Single(RunsCheck.Run(TwoRuns(), baseline: "unrelated", cancel: cancel).Comparisons, x => x.Condition == "with");
        Assert.Equal(("unrelated", 2.5, 0.5), (c.Unrelated!.Condition, c.Unrelated.First.Mean, c.Unrelated.Second.Mean));
        Assert.Contains("- Unrelated terms used: 'unrelated' 2.5 (1 to 4), 'with' 0.5 (0 to 1); 'unrelated' was sent 4.5 in a run\n- 'with' wasn't sent the unrelated terms",
            CompareTools.CompareRuns(TwoRuns(), baseline: "unrelated", cancellationToken: cancel));
    }
}

file static class JsonObjects
{
    public static JsonObject With(this JsonObject o, string name, JsonNode? value) { o[name] = value; return o; }
}
