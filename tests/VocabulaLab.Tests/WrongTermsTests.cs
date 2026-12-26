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

/// <summary>The entries that are wrong in the conditions 'wrong10', 'wrong25' and 'wrong50' (#95), and what they do to the translations, against values worked out by hand; their way through the tools is in <see cref="TranslationTests"/>.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class WrongTermsTests : IDisposable
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    private static readonly Condition Wrong10 = Condition.Wrong[0], Wrong50 = Condition.Wrong[2];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _source;
    private readonly int _printer, _cable, _tray, _lid, _cover, _network, _toner, _fuse, _button;

    private static readonly string[] Sources =
        ["The printer is ready.", "Connect the power cable to the printer.", "Close the lid.", "Press start.", "Open the paper tray."];

    public WrongTermsTests()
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
        Add(tb, "lever"); // No target term, so there are none to take from it.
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

    private PreparedRun Prepare(int? seed, int runs = 2, string? termbase = null, string? source = null, params Condition[] conditions) =>
        TranslationRun.Prepare(source ?? _source, termbase ?? _termbase, null, null,
            new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, 2, runs, null)
            { Conditions = conditions.Length > 0 ? conditions : [Condition.With, .. Condition.Wrong], DrawSeed = seed }, _ => null);

    /// <summary>Entries with nothing in common, the first of them each in a segment of its own and the rest in none.</summary>
    private static List<UnrelatedTerms.Candidate> Entries(int inText, int others) => Enumerable.Range(0, inText + others)
        .Select(e => new UnrelatedTerms.Candidate(new SegmentTerm(e, $"source {e}", [$"Wort{e}"], [], []), e < inText ? new HashSet<int> { e } : [])).ToList();

    [Theory]
    [InlineData(46, 5, 12, 23, 25, 46)] // 4.6, 11.5 and 23
    [InlineData(29, 3, 7, 15, 15, 29)] // 2.9, 7.25 and 14.5
    [InlineData(27, 3, 7, 14, 15, 27)] // 2.7, 6.75 and 13.5
    [InlineData(4, 1, 1, 2, 4, 4)] // 0.4, 1 and 2
    [InlineData(1, 1, 1, 1, 1, 1)]
    public void Each_share_has_its_number_of_entries_and_the_smaller_are_inside_the_larger(int inText, int ten, int twentyFive, int fifty, int tenOverRuns, int twentyFiveOverRuns)
    {
        for (var seed = 1; seed <= 20; seed++)
        {
            var wrong = WrongTerms.Draw(Entries(inText, 3), 5, seed, German, null, TestContext.Current.CancellationToken);
            var (a, b, c) = (wrong.Record(10), wrong.Record(25), wrong.Record(50));
            Assert.All([a, b, c], r => Assert.Equal((seed, inText, 0, 5), (r.Seed, r.InText, r.Missing, r.Runs.Count)));
            Assert.Equal((10, 25, 50, ten, twentyFive, fifty), (a.Share, b.Share, c.Share, a.Wrong, b.Wrong, c.Wrong));
            foreach (var (record, each) in new[] { (a, ten), (b, twentyFive), (c, fifty) })
                Assert.All(record.Runs, r => Assert.Equal(each, r.Entries.Distinct().Count(e => e < inText)));
            for (var run = 0; run < 5; run++)
            {
                Assert.Subset(b.Runs[run].Entries.ToHashSet(), a.Runs[run].Entries.ToHashSet());
                Assert.Subset(c.Runs[run].Entries.ToHashSet(), b.Runs[run].Entries.ToHashSet());
            }
            // Spread over the runs, and an entry has the same terms, another entry's, in every run and share.
            Assert.Equal((tenOverRuns, twentyFiveOverRuns, inText), (a.Given.Count, b.Given.Count, c.Given.Count));
            Assert.Subset(c.Given.ToHashSet(), a.Given.ToHashSet());
            Assert.All(c.Given, g => Assert.NotEqual(g.Entry, g.From));
        }
    }

    [Fact]
    public void Each_entry_is_as_likely_to_be_wrong_and_the_terms_to_be_anothers()
    {
        var records = Enumerable.Range(1, 1000).Select(seed => WrongTerms.Draw(Entries(5, 1), 1, seed, German, null, default).Record(10)).ToList();
        // 200 each on average, with a deviation of 13.
        var wrong = records.CountBy(r => r.Runs[0].Entries.Single()).ToDictionary();
        Assert.Equal([0, 1, 2, 3, 4], wrong.Keys.Order());
        Assert.All(wrong.Values, n => Assert.InRange(n, 150, 250));
        // The one not in the text is taken from as well as the others: 167 each, with a deviation of 12.
        var from = records.CountBy(r => r.Given.Single().From).ToDictionary();
        Assert.Equal([0, 1, 2, 3, 4, 5], from.Keys.Order());
    }

    [Fact]
    public void The_terms_are_those_of_an_entry_that_has_nothing_to_do_with_it()
    {
        // The cable is in a segment with the printer, whose term is inside the network device's; the cover has the lid's as one not to use.
        var free = new Dictionary<int, int[]>
        {
            [_printer] = [_tray, _lid, _cover, _toner, _fuse, _button],
            [_cable] = [_tray, _lid, _cover, _network, _toner, _fuse, _button],
            [_tray] = [_printer, _cable, _lid, _cover, _network, _toner, _fuse, _button],
            [_lid] = [_printer, _cable, _tray, _network, _toner, _fuse, _button],
        };
        var seen = free.Keys.ToDictionary(e => e, _ => new HashSet<int>());
        for (var seed = 1; seed <= 200; seed++)
        {
            // Over two runs, half of the four entries at a time.
            var given = Prepare(seed).Wrong!.Record(50).Given;
            Assert.Equal(free.Keys.Order(), given.Select(g => g.Entry));
            Assert.Equal(4, given.Select(g => g.From).Distinct().Count());
            foreach (var g in given) seen[g.Entry].Add(g.From);
        }
        // Over the seeds each of the others is taken from, and no other one.
        Assert.All(free, x => Assert.Equal(x.Value.Order(), seen[x.Key].Order()));

        // The other way round: the network device's term has the printer's inside it.
        var network = Guide("network.sdlxliff", "Connect the network device.");
        var from = Enumerable.Range(1, 200).Select(seed => Prepare(seed, source: network).Wrong!.Record(10).Given.Single().From).ToHashSet();
        Assert.Equal(new[] { _cable, _tray, _lid, _cover, _toner, _fuse, _button }.Order(), from.Order());
    }

    [Fact]
    public void Only_the_target_terms_of_the_wrong_entries_differ_from_with()
    {
        var run = Prepare(3);
        var terms = Prepare(3, conditions: [Condition.Whole]).Whole!.Entries.ToDictionary(e => e.Term.Entry, e => e.Term);
        Assert.Equal((4, 4), (run.Wrong!.InText, run.Wrong.CanBeWrong));
        foreach (var number in new[] { 1, 2 })
        {
            Assert.Same(run.Units, run.UnitsFor(Condition.With, number));
            foreach (var condition in Condition.Wrong)
            {
                var record = run.Wrong.Record(condition.WrongShare!.Value);
                var from = record.Given.ToDictionary(g => g.Entry, g => g.From);
                var wrong = record.Runs[number - 1].Entries;
                var units = run.UnitsFor(condition, number);
                var changed = 0;
                foreach (var (sent, plain) in units.Zip(run.Units))
                {
                    Assert.Equal((plain.Number, plain.Source), (sent.Number, sent.Source));
                    Assert.Equal(plain.Terms.Select(t => (t.Entry, t.Source)), sent.Terms.Select(t => (t.Entry, t.Source)));
                    foreach (var (s, p) in sent.Terms.Zip(plain.Terms))
                    {
                        var expected = wrong.Contains(p.Entry) ? terms[from[p.Entry]] : p;
                        Assert.Equal([expected.Preferred, expected.Admitted, expected.DoNotUse], new[] { s.Preferred, s.Admitted, s.DoNotUse });
                        if (!s.Preferred.SequenceEqual(p.Preferred)) changed++;
                    }
                }
                // The printer is in two segments, and wrong in both or in neither.
                Assert.Equal(wrong.Sum(e => e == _printer ? 2 : 1), changed);
                Assert.Equal(Prompt.System("English", "German", Condition.With, null), Prompt.System("English", "German", condition, null));
            }
        }
    }

    [Fact]
    public void The_same_seed_makes_the_same_entries_wrong()
    {
        static string Text(PreparedRun r) => string.Join("\n", Condition.Wrong.Select(c => string.Join("|", Enumerable.Range(1, 2).Select(n => Prompt.User(r.UnitsFor(c, n), c)))));
        var run = Prepare(7);
        Assert.Equal(Text(run), Text(Prepare(7)));
        Assert.Contains(Enumerable.Range(8, 5), seed => Text(Prepare(seed)) != Text(run));
        // Without a seed the one used is given, and it is that of the unrelated entries too.
        var random = Prepare(null, conditions: [Condition.Unrelated, Wrong10]);
        Assert.Equal(random.Drawn!.Seed, random.Wrong!.Seed);
        Assert.Equal(Text(random), Text(Prepare(random.Wrong.Seed)));
        // The unrelated entries are the same beside the wrong ones, and a run without either has none.
        Assert.Equal(Prompt.User(random.Units, Condition.Unrelated), Prompt.User(Prepare(random.Drawn.Seed, conditions: [Condition.Unrelated]).Units, Condition.Unrelated));
        Assert.Null(Prepare(7, conditions: [Condition.Without, Condition.With]).Wrong);
    }

    [Fact]
    public void A_text_without_an_entry_that_can_be_wrong_is_refused()
    {
        string Refused(string source, params Condition[] conditions) => Assert.Throws<CheckException>(() => Prepare(1, source: source, conditions: conditions)).Message;
        var none = Guide("none.sdlxliff", "Press start.");
        Assert.Equal("No segment of none.sdlxliff has a termbase term, so there is no entry to make wrong for 'wrong10': leave it out.", Refused(none, Condition.With, Wrong10));
        Assert.EndsWith("for 'wrong10', 'wrong25', 'wrong50': leave them out.", Refused(none));

        var small = Path.Combine(_folder, "Small.ttb");
        using (var tb = Create(small))
        {
            Add(tb, "printer", ("Drucker", "preferred"));
            Add(tb, "power cable", ("Netzkabel", "preferred"));
            Add(tb, "network device", ("Netzwerk-Drucker", "preferred"));
        }
        // The cable is in the same segment, and the network device has the printer's term in its own.
        var one = Guide("one.sdlxliff", "The printer is ready.");
        Assert.Equal(1, Prepare(1, termbase: small, source: one).Wrong!.CanBeWrong);
        var two = Guide("two.sdlxliff", "Connect the power cable and the printer to the network device.");
        Assert.Equal("No entry can be made wrong for 'wrong10', 'wrong50': each other entry is in one of the same segments, or one of the two has a target term that is, or has inside it, one of the other's.  Use a termbase with more entries, or leave them out.",
            Assert.Throws<CheckException>(() => Prepare(1, termbase: small, source: two, conditions: [Wrong10, Wrong50])).Message);
    }

    /// <summary>Two runs of 'without', 'with', 'wrong10' and 'wrong50'.  A null leaves the segment untranslated.</summary>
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
        foreach (var run in new[] { 1, 2 }) Write(run, "without", (3, "Schließen Sie die Klappe."));
        foreach (var run in new[] { 1, 2 }) Write(run, "wrong10");
        Write(1, "with");
        // The printer is wrong, with the toner's term, and so is the lid, with the fuse's.  Of their three places one has the
        // wrong term, one the right one and one neither.  The tray, which isn't wrong, loses its term.
        Write(1, "wrong50", (1, "Der Toner ist bereit."), (3, "Schließen Sie die Klappe."), (5, "Öffnen Sie das Fach."));
        // The lid's term is in the tray's segment without having been sent there.
        Write(2, "with", (5, "Öffnen Sie das Papierfach am Deckel."));
        // The cable is wrong, with the button's term, and the tray, with the lid's: one place has the wrong term and one both.
        Write(2, "wrong50", (1, null), (2, "Schließen Sie die Taste an den Drucker an."), (5, "Öffnen Sie das Papierfach mit dem Deckel."));

        JsonObject Named(string name, string? partner) => new() { ["name"] = name, ["comparedWith"] = partner, ["systemPrompt"] = "" };
        JsonObject WithWrong(int share, (int Entry, int From)[] given, params int[][] runs)
        {
            var condition = Named($"wrong{share}", "with");
            condition["wrong"] = new JsonObject
            {
                ["seed"] = 7, ["share"] = share, ["inText"] = 4, ["wrong"] = runs[0].Length, ["missing"] = 0,
                ["given"] = new JsonArray([.. given.Select(g => (JsonNode)new JsonObject { ["entry"] = g.Entry, ["from"] = g.From })]),
                ["runs"] = new JsonArray([.. runs.Index().Select(r => (JsonNode)new JsonObject { ["run"] = r.Index + 1, ["entries"] = new JsonArray([.. r.Item.Select(e => (JsonNode)e)]) })]),
            };
            return condition;
        }
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), new JsonObject
        {
            ["state"] = "done", ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = 2, ["source"] = "guide.txt",
            ["termbase"] = _termbase, ["termbaseSha256"] = TranslationRun.Sha256(_termbase),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
            ["conditions"] = new JsonArray(Named("without", null), Named("with", "without"),
                WithWrong(10, [(_printer, _toner), (_cable, _button)], [_printer], [_cable]),
                WithWrong(50, [(_printer, _toner), (_cable, _button), (_tray, _lid), (_lid, _fuse)], [_printer, _lid], [_cable, _tray])),
            ["files"] = new JsonArray([.. from run in new[] { 1, 2 } from name in new[] { "without", "with", "wrong10", "wrong50" }
                select (JsonNode)new JsonObject { ["file"] = TranslationRun.FileName(run, name), ["translated"] = (run, name) == (2, "wrong50") ? 4 : 5, ["modelsReturned"] = new JsonObject { ["model-a"] = 1 } }]),
        }.ToJsonString());
        return folder;
    }

    private static void Same(double first, double second, double change, FigureAcrossRuns figure)
    {
        Assert.Equal(first, figure.First!.Mean, 10);
        Assert.Equal(second, figure.Second!.Mean, 10);
        Assert.Equal(change, figure.Change!.Mean, 10);
    }

    [Fact]
    public void The_figures_of_wrong_and_right_entries_match_values_worked_out_by_hand()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var comparisons = RunsCheck.Run(folder, cancel: cancel).Comparisons;
        Assert.Equal(["with", "wrong10", "wrong50"], comparisons.Select(c => c.Condition));
        Assert.Null(comparisons[0].Wrong);
        var w = comparisons[2].Wrong!;
        // Three places in run 1; two in run 2.
        Assert.Equal(("wrong50", 2, 4, 2.5, false), (w.Condition, w.InRun, w.Entries, w.Places.Mean, w.InBoth));
        Same(1, (1 / 3.0 + 1 / 2.0) / 2, -(2 / 3.0 + 1 / 2.0) / 2, w.Right);
        Same(1 / 4.0, (1 / 3.0 + 1) / 2, (1 / 3.0 + 1 / 2.0) / 2, w.Wrong);
        // The cable and the tray in run 1; the printer, in the one segment translated on both sides, and the lid in run 2.
        Same(1, (1 / 2.0 + 1) / 2, -1 / 4.0, w.Others);
        Assert.Equal((4, 1), (w.OtherEntries, w.OthersChanged));
        // The printer in run 1 and the cable in run 2, with the right terms in both conditions.
        var small = comparisons[1].Wrong!;
        Assert.Equal(("wrong10", 1, 2, 1.5), (small.Condition, small.InRun, small.Entries, small.Places.Mean));
        Same(1, 1, 0, small.Right);

        // Against 'without', which hasn't the lid's term: the tray lost its term in run 1, and the lid gained one in run 2.
        comparisons = RunsCheck.Run(folder, baseline: "without", cancel: cancel).Comparisons;
        w = comparisons.Single(c => c.Condition == "wrong50").Wrong!;
        Same((2 / 3.0 + 1) / 2, (1 / 3.0 + 1 / 2.0) / 2, -(1 / 3.0 + 1 / 2.0) / 2, w.Right);
        Same(0, (1 / 3.0 + 1) / 2, (1 / 3.0 + 1) / 2, w.Wrong);
        Same((1 + 1 / 2.0) / 2, (1 / 2.0 + 1) / 2, 0, w.Others);
        Assert.Equal((4, 2), (w.OtherEntries, w.OthersChanged));

        // Of two with wrong entries, those of the larger share count, whichever is the baseline.
        var pairs = new[] { "wrong10", "wrong50" }.Select(b => RunsCheck.Run(folder, baseline: b, cancel: cancel).Comparisons.Single(c => c.Condition.StartsWith("wrong", StringComparison.Ordinal)).Wrong!).ToList();
        Assert.All(pairs, p => Assert.Equal(("wrong50", true, 2.5), (p.Condition, p.InBoth, p.Places.Mean)));
        Assert.Equal((pairs[0].Right.First!.Mean, pairs[0].Right.Second!.Mean), (pairs[1].Right.Second!.Mean, pairs[1].Right.First!.Mean));
    }

    [Fact]
    public void The_places_with_the_right_term_have_the_word_it_was_found_as()
    {
        DocumentTools.ReportFolder = _folder;
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        // The printer's segment has the toner, and "Drucken", printing, has the stem of "Drucker".
        var file = Path.Combine(folder, TranslationRun.FileName(1, "wrong50"));
        var text = File.ReadAllText(file);
        Assert.Contains("Der Toner ist bereit.", text);
        File.WriteAllText(file, text.Replace("Der Toner ist bereit.", "Der Toner ist zum Drucken bereit.", StringComparison.Ordinal));

        foreach (var baseline in new[] { "with", "wrong50" })
        {
            var w = RunsCheck.Run(folder, baseline: baseline, cancel: cancel).Comparisons.Single(c => (c.Baseline, c.Condition) is ("with", "wrong50") or ("wrong50", "with")).Wrong!;
            // It counts as the right term, so it comes first.  The others are the printer in run 1 and the tray in run 2.
            Assert.Equal((2 / 3.0 + 1 / 2.0) / 2, (baseline == "with" ? w.Right.Second : w.Right.First)!.Mean, 10);
            Assert.Equal([(_printer, "1", 1, "Drucken", true), (_printer, "2", 1, "Drucker", false), (_tray, "5", 1, "Papierfach", false)],
                w.StillRight.Select(p => (p.Entry, p.Location, p.Runs, p.Found.Single(), p.Inflected)));
        }

        var answer = CompareTools.CompareRuns(folder, cancellationToken: cancel);
        Assert.Contains("\n- Places where 'wrong50' still has the right term of a wrong entry (3): printer, segment 1, found as Drucken, 1 run; printer, segment 2, 1 run; paper tray, segment 5, 1 run.  "
            + "A form found can be another word with the same stem, and then the right term isn't there: those found only as another form come first.\n", answer);
        // The line of the share has it too, and only where there is such a form.
        Assert.Matches(@"\n- Wrong entries, with the right term: 'with' [^\n]+ points \([^)]+\); in 'wrong50' found only as another form in 1 of 3 places, which can be another word: Drucken\n", answer);
        Assert.Matches(@"\n- Wrong entries, with the right term: 'with' [^\n]+'wrong10' [^\n]+ points \([^)]+\)\n", answer);
        Assert.Contains("\n- Wrong entries (2 in a run) with the right term: 'with' 100.0%, 'wrong50' 58.3%; in 'wrong50' found only as another form in 1 of 3 places, which can be another word: Drucken.\n",
            Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null));
        // The printer in run 1, in two segments, and the cable in run 2.
        Assert.Contains("\n- Places where 'wrong10' still has the right term of a wrong entry (3): printer, segment 1, 1 run; printer, segment 2, 1 run; power cable, segment 2, 1 run.\n", answer);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "runs_two_*.md")));
        Assert.Contains($"\n| {_printer} | printer | 1 | 1 | Drucken (inflected) | The printer is ready. | Der Toner ist zum Drucken bereit. |\n| {_printer} | printer | 2 | 1 | Drucker | ", report);
    }

    [Fact]
    public void The_answer_and_the_report_name_the_condition_beside_each_figure()
    {
        DocumentTools.ReportFolder = _folder;
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var answer = CompareTools.CompareRuns(folder, cancellationToken: cancel);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "runs_two_*.md")));
        const string note = "'with' wasn't sent the wrong terms: its share with them is how often they turn up by themselves.  Every run has another set of wrong entries, so two runs of 'wrong50' differ by them as well as by the model.  A place can have both terms, or neither.  The added terms below include the wrong ones that were used.\n";
        foreach (var text in new[] { answer, report })
        {
            Assert.Matches(@"\n- Wrong entries, with the right term: 'with' 100\.0% \([^)]+\), 'wrong50' 41\.7% \(33\.3 to 50\.0; CI 0\.0 to 100\.0\); change -58\.3 points \(-66\.7 to -50\.0; [^)]+\)\n", text);
            Assert.Matches(@"\n- Wrong entries, with the wrong term: 'with' 25\.0% \(0\.0 to 50\.0; [^)]+\), 'wrong50' 66\.7% \(33\.3 to 100\.0; [^)]+\); change \+41\.7 points \(\+33\.3 to \+50\.0; [^)]+\)\n", text);
            Assert.Matches(@"\n- Other entries, with the preferred term: 'with' 100\.0% \([^)]+\), 'wrong50' 75\.0% \([^)]+\); change -25\.0 points \([^)]+\); 1 of 4 entries changed\n", text);
            Assert.Contains("\n- 'wrong50' has 2 wrong entries in a run, in 2.5 places, and 4 different ones over the runs\n", text);
            Assert.Contains("\n- 'wrong10' has 1 wrong entry in a run, in 1.5 places, and 2 different ones over the runs\n", text);
            Assert.Contains(note, text);
        }
        Assert.Equal(3, report.Split("\n### Wrong entries\n").Length);
        var brief = Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null);
        Assert.Contains("\n- Wrong entries (2 in a run) with the right term: 'with' 100.0%, 'wrong50' 41.7%.\n- Wrong entries with the wrong term: 'with' 25.0%, 'wrong50' 66.7%.\n"
            + "- Other entries with the preferred term: 'with' 100.0%, 'wrong50' 75.0%.\n", brief);
        Assert.Contains("\n- Wrong entries (1 in a run) with the right term: 'with' 100.0%, 'wrong10' 100.0%.\n", brief);
        Assert.Equal(3, brief.Split("\n- Wrong entries (").Length);

        answer = CompareTools.CompareRuns(folder, baseline: "wrong10", cancellationToken: cancel);
        Assert.Contains("\n- 'wrong10' was sent the wrong terms of some of these entries too.  Every run has another set", answer);
        Assert.Contains("\n- 'with' wasn't sent the wrong terms:", answer);
    }
}
