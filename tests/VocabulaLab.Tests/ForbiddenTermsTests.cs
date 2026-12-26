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

/// <summary>The condition 'noforbidden' (#96): what it sends, and what leaving out the forbidden terms does to the translations, against values worked out by hand; its way through the tools is in <see cref="TranslationTests"/>.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class ForbiddenTermsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _source;
    private readonly int _printer, _cable, _tray, _lid;

    private static readonly string[] Sources =
        ["The printer is ready.", "Connect the power cable to the printer.", "Close the lid.", "Press start.", "Open the paper tray."];

    public ForbiddenTermsTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated", "superseded"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(_termbase, def);
        _printer = Add(tb, "printer", ("Drucker", "preferred"), ("Printer", "deprecated"));
        _cable = Add(tb, "power cable", ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
        _tray = Add(tb, "paper tray", ("Papierfach", "preferred"), ("Papierschublade", "deprecated"));
        _lid = Add(tb, "lid", ("Deckel", "preferred"), ("Klappe", "superseded"));
        Add(tb, "toner", ("Toner", "preferred"), ("Farbpulver", "deprecated")); // Not in the text.
        _source = Guide("guide.sdlxliff", Sources);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static int Add(TtbTermbase tb, string en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(en);
        var german = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        return tb.AddEntry(e, "test");
    }

    private string Guide(string name, params string[] sources) =>
        TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", sources.Select(s => (s, (string?)null)).ToArray());

    private PreparedRun Prepare(string? source = null, params Condition[] conditions) =>
        TranslationRun.Prepare(source ?? _source, _termbase, null, null,
            new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, 2, 1, null)
            { Conditions = conditions.Length > 0 ? conditions : [Condition.With, Condition.NoForbidden] }, _ => null);

    [Fact]
    public void Only_the_forbidden_terms_and_the_sentence_about_them_are_missing()
    {
        Assert.Equal(Condition.With.Paragraph, Condition.NoForbidden.Paragraph + "  Never use a term listed under \"doNotUse\".");
        Assert.Equal("with", Condition.NoForbidden.ComparedWith);

        var units = Prepare().Units;
        var with = JsonNode.Parse(Prompt.User(units, Condition.With))!;
        var removed = new List<string>();
        foreach (var term in with["segments"]!.AsArray().SelectMany(s => s!["terms"]?.AsArray() ?? []))
            if (term!["doNotUse"] is JsonArray terms)
            {
                removed.AddRange(terms.Select(t => t!.GetValue<string>()));
                term.AsObject().Remove("doNotUse");
            }
        Assert.Equal(["Printer", "Printer", "Klappe", "Papierschublade"], removed);
        Assert.True(JsonNode.DeepEquals(with, JsonNode.Parse(Prompt.User(units, Condition.NoForbidden))));
    }

    [Fact]
    public void The_entries_with_a_forbidden_term_are_counted()
    {
        var forbidden = Prepare().Forbidden!;
        // The printer is in two segments, the second with the cable, which has no forbidden term.
        Assert.Equal((4, 5, 4), (forbidden.InText, forbidden.InTextPlaces, forbidden.Places));
        Assert.Equal(new[] { _printer, _tray, _lid }.Order(), forbidden.Entries);
        Assert.Null(Prepare(conditions: [Condition.Without, Condition.With]).Forbidden);
    }

    [Theory]
    [InlineData("Connect the power cable.")]
    [InlineData("Press start.")]
    public void A_text_without_a_forbidden_term_is_refused(string text) =>
        Assert.Equal("No entry found in none.sdlxliff has a deprecated or superseded target term, so the condition 'noforbidden' would be the same as 'with': leave it out.",
            Assert.Throws<CheckException>(() => Prepare(Guide("none.sdlxliff", text))).Message);

    /// <summary>Two runs of 'without', 'with' and 'noforbidden'.  A null leaves the segment untranslated.</summary>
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
        foreach (var run in new[] { 1, 2 }) Write(run, "without", (1, "Der Printer ist bereit."));
        Write(1, "with");
        // Three of the four places have a forbidden term, one of them inflected.
        Write(1, "noforbidden", (1, "Der Printer ist bereit."), (3, "Schließen Sie die Klappe."), (5, "Öffnen Sie eine der Papierschubladen."));
        Write(2, "with", (3, "Schließen Sie die Klappe."));
        // The printer's second place is untranslated, and the tray has both its terms.
        Write(2, "noforbidden", (1, "Der Printer ist bereit."), (2, null), (5, "Öffnen Sie das Papierfach, eine der Papierschubladen."));

        JsonObject Named(string name, string? partner) => new() { ["name"] = name, ["comparedWith"] = partner, ["systemPrompt"] = "" };
        var condition = Named("noforbidden", "with");
        condition["forbidden"] = new JsonObject { ["inText"] = 4, ["inTextPlaces"] = 5, ["entries"] = new JsonArray(_printer, _tray, _lid), ["places"] = 4 };
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), new JsonObject
        {
            ["state"] = "done", ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = 2, ["source"] = "guide.txt",
            ["termbase"] = _termbase, ["termbaseSha256"] = TranslationRun.Sha256(_termbase),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
            ["conditions"] = new JsonArray(Named("without", null), Named("with", "without"), condition),
            ["files"] = new JsonArray([.. from run in new[] { 1, 2 } from name in new[] { "without", "with", "noforbidden" }
                select (JsonNode)new JsonObject { ["file"] = TranslationRun.FileName(run, name), ["translated"] = (run, name) == (2, "noforbidden") ? 4 : 5, ["modelsReturned"] = new JsonObject { ["model-a"] = 1 } }]),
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
    public void The_figures_of_the_entries_with_a_forbidden_term_match_values_worked_out_by_hand()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var comparisons = RunsCheck.Run(folder, cancel: cancel).Comparisons;
        Assert.Equal(["with", "noforbidden"], comparisons.Select(c => c.Condition));
        Assert.Null(comparisons[0].Forbidden);
        var f = comparisons[1].Forbidden!;
        // Four places in run 1, and three translated on both sides in run 2.
        Assert.Equal(("noforbidden", 3, 3.5), (f.Condition, f.Entries, f.Places.Mean));
        Same(1 / 6.0, (3 / 4.0 + 2 / 3.0) / 2, (3 / 4.0 + 1 / 3.0) / 2, f.Forbidden);
        Same((1 + 2 / 3.0) / 2, (1 / 4.0 + 2 / 3.0) / 2, -3 / 8.0, f.Preferred);
        // The printer in two places more and the tray in two; the lid in one place on each side, in different runs.
        Assert.Equal([(_printer, 3, 2), (_tray, 2, 2), (_lid, 2, 0)], f.ByEntry.Entries.Select(e => (e.Entry, e.Pairs, e.Net)));
        Assert.Equal(400 / 7.0, f.ByEntry.Change!.Value, 10);
        Assert.Equal(0.5, f.ByEntry.P!.Value, 10); // 2 of the 4 sign patterns.
        Assert.Equal(1, f.ByEntry.Comparisons);
        Assert.Equal([(_printer, "1", 0, 2, "Printer", false), (_tray, "5", 0, 2, "Papierschubladen", true), (_lid, "3", 1, 1, "Klappe", false)],
            f.Found.Select(p => (p.Entry, p.Location, p.First, p.Second, p.Found.Single(), p.Inflected)));

        // The other way round, and against 'without', which has the printer's forbidden term in one of four places, and three in run 2.
        comparisons = RunsCheck.Run(folder, baseline: "noforbidden", cancel: cancel).Comparisons;
        Same((3 / 4.0 + 2 / 3.0) / 2, 1 / 6.0, -(3 / 4.0 + 1 / 3.0) / 2, comparisons.Single(c => c.Condition == "with").Forbidden!.Forbidden);
        f = RunsCheck.Run(folder, baseline: "without", cancel: cancel).Comparisons.Single(c => c.Condition == "noforbidden").Forbidden!;
        Same((1 / 4.0 + 1 / 3.0) / 2, (3 / 4.0 + 2 / 3.0) / 2, (1 / 2.0 + 1 / 3.0) / 2, f.Forbidden);
    }

    [Fact]
    public void The_answer_and_the_report_name_the_condition_beside_each_figure()
    {
        DocumentTools.ReportFolder = _folder;
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var answer = CompareTools.CompareRuns(folder, cancellationToken: cancel);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "runs_two_*.md")));
        foreach (var text in new[] { answer, report })
        {
            Assert.Matches(@"\n- Entries that have a forbidden term, with that term: 'with' 16\.7% \(0\.0 to 33\.3; [^)]+\), 'noforbidden' 70\.8% \(66\.7 to 75\.0; [^)]+\); change \+54\.2 points \(\+33\.3 to \+75\.0; [^)]+\); found only as another form in 1 of 3 places, which can be another word: Papierschubladen\n", text);
            Assert.Matches(@"\n- Entries that have a forbidden term, with the preferred term: 'with' 83\.3% \([^)]+\), 'noforbidden' 45\.8% \([^)]+\); change -37\.5 points \([^)]+\)\n", text);
            Assert.Matches(@"\n- The change in the share with the forbidden term, by entry: Entries: 3; with a change in their share: 2 \(higher 2, lower 0\)\.  Change: \+57\.1 points; 95% interval [^;]+ points; exact sign-flip test p = 0\.5\.  Too few entries to tell: 2 changed, and with fewer than 6 the test can't reach p = 0\.05\.  This is a test of its own: it isn't corrected for other comparisons\.\n", text);
            Assert.Contains("'noforbidden' wasn't sent the forbidden terms of 3 entries, in 3.5 places; 'with' was, as terms not to use.\n", text);
        }
        Assert.Contains("\n- Places with a forbidden term (3): printer, segment 1, found as Printer, in 0 runs of 'with' and 2 of 'noforbidden'; paper tray, segment 5, found as Papierschubladen, in 0 runs of 'with' and 2 of 'noforbidden'; lid, segment 3, found as Klappe, in 1 run of 'with' and 1 of 'noforbidden'.\n", answer);
        // The list of comparisons at the top has the preferred term's share only.
        Assert.Matches(@"\n- 'noforbidden' against 'with': 'with' [^\n]+: too few entries to tell\n", answer);
        var brief = Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null);
        Assert.Contains("\n- Entries with a forbidden term (3), with that term: 'with' 16.7%, 'noforbidden' 70.8%; found only as another form in 1 of 3 places, which can be another word: Papierschubladen.  By entry: 2 changed, too few to tell.\n"
            + "- The same entries with the preferred term: 'with' 83.3%, 'noforbidden' 45.8%.\n", brief);
        // The share over all the places is for the comparison without such entries of its own.
        Assert.Equal(2, brief.Split("\n- Forbidden term: ").Length);
        Assert.Contains($"\n| {_tray} | paper tray | 5 | 0 | 2 | Papierschubladen (inflected) | Open the paper tray. | Öffnen Sie eine der Papierschubladen. |\n| {_lid} | lid | 3 | 1 | 1 | Klappe | Close the lid. | Schließen Sie die Klappe. |\n", report);
        Assert.Equal(2, report.Split("\n### Entries with a forbidden term\n").Length);

        answer = CompareTools.CompareRuns(folder, baseline: "without", cancellationToken: cancel);
        Assert.Contains("in 3.5 places; 'without' was sent no terms at all.\n", answer);
    }

    [Fact]
    public void The_line_tells_when_leaving_the_terms_out_cant_help()
    {
        DocumentTools.ReportFolder = _folder;
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        const string Note = "has none, so this run can't show whether leaving them out helps", InShort = "\n- **This run can't show whether leaving the forbidden terms out helps, as 'with' used none.**\n";
        // 'with' has a forbidden term in one of its runs.
        Assert.DoesNotContain(Note, CompareTools.CompareRuns(folder, cancellationToken: cancel));
        Assert.DoesNotContain(InShort, Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null));

        // Now neither 'with' nor 'without' has one in any run.
        foreach (var file in new[] { "run2-with.tmx", "run1-without.tmx", "run2-without.tmx" })
            File.Copy(Path.Combine(folder, "run1-with.tmx"), Path.Combine(folder, file), overwrite: true);
        Assert.Matches(@"\n- Entries that have a forbidden term, with that term: 'with' 0\.0% [^\n]+: Papierschubladen; 'with' " + Note + @"\n", CompareTools.CompareRuns(folder, cancellationToken: cancel));
        Assert.Contains(InShort, Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null));
        Assert.Contains(InShort, Report.ShortAnswer(RunsCheck.Run(folder, baseline: "noforbidden", cancel: cancel), null));
        // 'without' wasn't sent any forbidden terms, so there were none to leave out.
        var answer = CompareTools.CompareRuns(folder, baseline: "without", cancellationToken: cancel);
        Assert.Contains("\n- Entries that have a forbidden term, with that term: 'without' 0.0%", answer);
        Assert.DoesNotContain(Note, answer);
        Assert.DoesNotContain(InShort, Report.ShortAnswer(RunsCheck.Run(folder, baseline: "without", cancel: cancel), null));
    }
}
