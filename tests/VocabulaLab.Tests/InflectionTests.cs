using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The condition 'inflected' (#98): the file with the examples, what is sent, its way through the tools, and how often a term is in another form, against values worked out by hand.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class InflectionTests : IDisposable
{
    private const string Two = "Clean the glass plate.\nReinigen Sie die Glasplatte.\n\nThe colour of the glass plates\ndie Farbe der Glasplatten";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _source;
    private readonly int _printer, _lid, _tray, _plate;

    private static readonly string[] Sources = ["The printer is ready.", "The cable of the printer is new.", "Close the lids.", "Open the paper tray."];

    public InflectionTests()
    {
        Directory.CreateDirectory(_folder);
        DocumentTools.ReportFolder = _folder;
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        (string Name, string Locale)[] languages = [("English", "EN-GB"), ("German", "DE-DE"), ("Polish", "PL-PL")];
        foreach (var (name, locale) in languages) def.Languages.Add(new IndexDefinition(name, locale));
        using var tb = TtbTermbase.Create(_termbase, def);
        int Add(params string[] terms)
        {
            var e = Entry.New();
            foreach (var ((name, locale), term) in languages.Zip(terms)) e.AddLanguage(name, locale).AddTerm(term);
            return tb.AddEntry(e, "test");
        }
        _printer = Add("printer", "Drucker", "drukarka");
        _lid = Add("lid", "Klappe", "pokrywa");
        _tray = Add("paper tray", "Papierfach", "podajnik papieru");
        _plate = Add("glass plate", "Glasplatte", "płyta szklana"); // Not in the text.
        _source = TestFiles.Sdlxliff(_folder, "guide.sdlxliff", "en-GB", "de-DE", [.. Sources.Select(s => (s, (string?)null))]);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        TranslateTools.Handler = null;
        TranslateTools.KeySource = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Examples(string text, Encoding? encoding = null)
    {
        var path = Path.Combine(_folder, "examples.txt");
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    private PreparedRun Prepare(string? examples, params Condition[] conditions) =>
        TranslationRun.Prepare(_source, _termbase, null, null,
            new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, 2, 1, null)
            { Conditions = conditions.Length > 0 ? conditions : [Condition.With, Condition.Inflected], Examples = examples }, _ => null);

    [Fact]
    public void The_examples_are_read_as_they_are_and_counted_by_the_blank_lines_between_them()
    {
        // The line ends, the blank lines round the text and the byte order mark aren't part of the examples; a line with spaces only is blank.
        var path = Examples("\r\n" + Two.Replace("\n\n", "\n \t\n\n").Replace("\n", "\r\n") + "\r\n\r\n", new UTF8Encoding(true));
        var read = InflectionExamples.Read($" \"{path}\" ");
        Assert.Equal((path, 2, Two.Replace("\n\n", "\n \t\n\n")), (read.File, read.Count, read.Text));
        Assert.Equal(1, InflectionExamples.Read(Examples("  glass plate: der Glasplatte  ")).Count);

        // The most characters, in the letters that take the most room.
        Assert.Equal(4000, InflectionExamples.Read(Examples(new string('語', 4000), new UTF8Encoding(true))).Text.Length);
    }

    [Fact]
    public void A_file_that_cannot_be_sent_is_refused()
    {
        string Refused(string path) => Assert.Throws<CheckException>(() => Prepare(path)).Message;
        var missing = Path.Combine(_folder, "missing.txt");
        Assert.Equal($"There is no file with examples at {missing}.", Refused(missing));
        foreach (var empty in new[] { "", " \r\n\r\n\t" })
            Assert.Equal("examples.txt is empty: it needs a few examples of terms fitted into sentences, separated by blank lines.", Refused(Examples(empty)));
        const string NotText = "examples.txt isn't a plain text file in UTF-8.  Save the examples as a .txt file with the encoding UTF-8.";
        Assert.Equal(NotText, Refused(Examples("Öffnen Sie die Klappe.", Encoding.Latin1)));
        Assert.Equal(NotText, Refused(Examples("Clean it.", Encoding.Unicode)));
        Assert.Equal(NotText, Refused(Examples("Clean it.", new UnicodeEncoding(false, byteOrderMark: false))));
        Assert.Equal("examples.txt is too long (4001 characters): the examples can have at most 4000 characters, as they are sent with every request.  Keep a few.", Refused(Examples(new string('a', 4001))));
        Assert.Equal("examples.txt is too long: the examples can have at most 4000 characters, as they are sent with every request.  Keep a few.", Refused(Examples(new string('a', 20000))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void The_condition_needs_the_examples_and_the_examples_need_the_condition(string? none)
    {
        Assert.Equal("The condition 'inflected' needs examples of terms fitted into sentences: give the full path of a text file with a few (examples).  Someone who knows the target language writes them, so ask the person for the file.",
            Assert.Throws<CheckException>(() => Prepare(none)).Message);
        Assert.Null(Prepare(none, Condition.Without, Condition.With).Examples);
        Assert.Equal("The examples are only sent in the condition 'inflected', which this run doesn't have: name it in conditions beside 'with', or leave the examples out.",
            Assert.Throws<CheckException>(() => Prepare(Examples(Two), Condition.Without, Condition.With)).Message);
    }

    [Fact]
    public void Only_the_sentence_about_the_examples_and_the_examples_are_added()
    {
        var run = Prepare(Examples(Two));
        string System(Condition condition, string? instructions = null, InflectionExamples? examples = null) => Prompt.System("English", "German", condition, instructions, examples);
        Assert.Equal("with", Condition.Inflected.ComparedWith);
        Assert.StartsWith(Condition.With.Paragraph + "  The examples between <examples> and </examples> show ", Condition.Inflected.Paragraph, StringComparison.Ordinal);
        Assert.Equal(System(Condition.With) + Condition.Inflected.Paragraph![Condition.With.Paragraph!.Length..] + $"\n<examples>\n{Two}\n</examples>", System(Condition.Inflected, examples: run.Examples));
        Assert.EndsWith("\n</examples>\nBe brief.", System(Condition.Inflected, "Be brief.", run.Examples));
        // The other conditions' prompts are the same in a run with examples, and the segments and terms are those of 'with'.
        foreach (var other in new[] { Condition.Without, Condition.With, Condition.Definitions })
            Assert.Equal(System(other, "Be brief."), System(other, "Be brief.", run.Examples));
        Assert.Equal(Prompt.User(run.Units, Condition.With), Prompt.User(run.Units, Condition.Inflected));
    }

    [Theory]
    [InlineData(Two)]
    [InlineData("Close the lid.\nSchließen Sie die Klappe.", "lid")]
    // An inflected form, in either language.
    [InlineData("Two printers and a glass plate", "printer")]
    [InlineData("die Teile des Druckers", "printer")]
    [InlineData("Leeren Sie die Papierfächer und die Klappen.", "lid", "paper tray")]
    public void An_entry_of_the_text_that_is_also_in_the_examples_is_named(string examples, params string[] expected)
    {
        var found = Prepare(Examples(examples)).Examples!.InText;
        Assert.Equal(expected, found.Select(e => e.Source));
        Assert.DoesNotContain(found, e => e.Entry == _plate);
    }

    private static async Task<(string Answer, string Id)> Started(string source, string termbase, string examples, StandIn service, string? target = null)
    {
        TranslateTools.Handler = service;
        TranslateTools.KeySource = _ => "test-key-not-a-real-one";
        var answer = TranslateTools.RunTranslations(source, termbase, "anthropic", "test-model", runs: 2, batchSize: 2, targetLanguage: target, conditions: ["without", "with", "inflected"], examples: examples);
        var id = answer.Split(' ')[2].TrimEnd(':');
        await TranslationJobs.Wait(TranslationJobs.Find(id)!);
        return (answer, id);
    }

    [Fact]
    public async Task The_examples_go_through_the_tools()
    {
        var service = new StandIn();
        var path = Examples(Two);
        var (answer, id) = await Started(_source, _termbase, path, service);
        Assert.Contains($"Inflection examples: 2, {Two.Length} characters in each of the 4 requests of 'inflected'.  The service gets them as they are in examples.txt.  None of the entries in the text is in them.", answer);
        Assert.DoesNotContain("can't count how often a term is in another form", answer);

        var conditions = JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.RunsFolder, id, TranslationRun.RecordName)))!["conditions"]!.AsArray();
        Assert.Null(conditions[1]!["examples"]);
        var sent = conditions[2]!["examples"]!;
        Assert.Equal((path, 2, Two, 0), (sent["file"]!.GetValue<string>(), sent["count"]!.GetValue<int>(), sent["text"]!.GetValue<string>(), sent["inText"]!.AsArray().Count));
        Assert.Equal("with", conditions[2]!["comparedWith"]!.GetValue<string>());
        // Only its own requests have them, two in each run.
        var prompt = conditions[2]!["systemPrompt"]!.GetValue<string>();
        Assert.Equal(12, service.Systems.Count);
        var with = service.Systems.Where(s => s.Contains("Glasplatte", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, with.Count);
        Assert.All(with, s => Assert.Equal(prompt, s));

        // The stand-in ignores the examples, and its "Klappes" for "lids" is another form: one place of four on both sides.
        var compared = CompareTools.CompareRuns(id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Matches(@"\n- Preferred term in another form than the termbase's, where both translations have it: 'with' 25\.0%[^\n]+, 'inflected' 25\.0%[^\n]+; change 0\.0 points", compared);
        Assert.Contains("No entry's share of the inflected term changed, so there is nothing to test.", compared);

        (answer, _) = await Started(_source, _termbase, Examples("Close the lid.\nSchließen Sie die Klappe."), new StandIn());
        Assert.Contains("  1 of the 3 entries in the text is also in them (lid), so for it the run partly tests the examples themselves.  Examples with other terms avoid that.", answer);
        (answer, _) = await Started(_source, _termbase, Examples("the printer's paper tray"), new StandIn());
        Assert.Contains("Inflection examples: 1, ", answer);
        Assert.Contains("  2 of the 3 entries in the text are also in them (printer, paper tray), so for those the run partly tests", answer);
        Assert.Contains("needs examples of terms fitted into sentences", Assert.Throws<McpException>(() =>
            TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model", conditions: ["with", "inflected"])).Message);
    }

    [Fact]
    public async Task In_a_language_whose_inflected_terms_cannot_be_recognised_there_is_no_share()
    {
        var source = TestFiles.Sdlxliff(_folder, "polish.sdlxliff", "en-GB", "pl-PL", ("The printer is ready.", null), ("Close the lid.", null));
        var (answer, id) = await Started(source, _termbase, Examples("the glass plate\npłytę szklaną"), new StandIn());
        const string Blind = "  compare_runs can't count how often a term is in another form in this target language, so only the blind review can show a difference.";
        Assert.Contains("None of the entries in the text is in them." + Blind, answer);

        var cancel = TestContext.Current.CancellationToken;
        const string None = "\n- How often the preferred term is in another form than the termbase's isn't counted, as inflected terms aren't recognised in this target language.\n- ";
        Assert.Contains(None + "'inflected' was sent 1 example of terms fitted into sentences; 'with' was not.", CompareTools.CompareRuns(id, cancellationToken: cancel));
        var brief = Report.ShortAnswer(RunsCheck.Run(TranslateTools.FolderOf(id), cancel: cancel), null);
        Assert.Contains(None + "**These figures can't show whether the terms are in the right form.  The blind review does.**\n", brief);
        Assert.DoesNotContain("where both translations have it", brief);
    }

    /// <summary>Two runs of 'without', 'with' and 'inflected'; a change is a segment's number and its text.</summary>
    private string TwoRuns(Func<int, string, (int Segment, string Text)[]> changes)
    {
        var folder = Path.Combine(_folder, "runs", "two");
        Directory.CreateDirectory(folder);
        string[] plain = ["Der Drucker ist bereit.", "Das Kabel des Druckers ist neu.", "Schließen Sie die Klappen.", "Öffnen Sie das Papierfach."];
        string[] names = ["without", "with", "inflected"];
        foreach (var run in new[] { 1, 2 })
            foreach (var name in names)
            {
                var texts = plain.ToArray();
                foreach (var (segment, text) in changes(run, name)) texts[segment - 1] = text;
                TmxWriter.Write(Path.Combine(folder, TranslationRun.FileName(run, name)), "en-GB", "de-DE",
                    Sources.Select((s, i) => new SourceUnit(i + 1, $"place {i + 1}", s, [])).ToList(),
                    texts.Index().Where(t => t.Item.Length > 0).ToDictionary(t => t.Index + 1, t => t.Item), "test", "1");
            }

        JsonObject Named(string name, string? partner) => new() { ["name"] = name, ["comparedWith"] = partner, ["systemPrompt"] = "" };
        var condition = Named("inflected", "with");
        condition["examples"] = new JsonObject { ["file"] = "examples.txt", ["count"] = 3, ["text"] = "", ["inText"] = new JsonArray() };
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), new JsonObject
        {
            ["state"] = "done", ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = 2, ["source"] = "guide.txt",
            ["termbase"] = _termbase, ["termbaseSha256"] = TranslationRun.Sha256(_termbase),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
            ["conditions"] = new JsonArray(Named("without", null), Named("with", "without"), condition),
            ["files"] = new JsonArray([.. from run in new[] { 1, 2 } from name in names
                select (JsonNode)new JsonObject { ["file"] = TranslationRun.FileName(run, name), ["translated"] = 4, ["modelsReturned"] = new JsonObject { ["model-a"] = 1 } }]),
        }.ToJsonString());
        return folder;
    }

    /// <summary>In 'with', the printer's second place is in the termbase's form, and the tray is another word in run 2; 'inflected' inflects both, and leaves the printer out of a place in run 2.</summary>
    private string Changed() => TwoRuns((run, name) => (run, name) switch
    {
        (_, "without") => [(1, "Das Gerät ist bereit."), (2, "Das Kabel des Geräts ist neu.")],
        (1, "with") => [(2, "Das Kabel vom Drucker ist neu."), (3, "Schließen Sie jede Klappe.")],
        (2, "with") => [(2, "Das Kabel vom Drucker ist neu."), (4, "Öffnen Sie die Kassette.")],
        (2, "inflected") => [(1, "Das Gerät ist bereit.")],
        _ => [],
    });

    private static void Same(double first, double second, double change, FigureAcrossRuns figure)
    {
        Assert.Equal(first, figure.First!.Mean, 10);
        Assert.Equal(second, figure.Second!.Mean, 10);
        Assert.Equal(change, figure.Change!.Mean, 10);
    }

    [Fact]
    public void How_often_a_term_is_in_another_form_matches_values_worked_out_by_hand()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = Changed();
        var comparisons = RunsCheck.Run(folder, cancel: cancel).Comparisons;
        Assert.Equal(["with", "inflected"], comparisons.Select(c => c.Condition));
        Assert.Null(comparisons[0].Inflection);
        var f = comparisons[1].Inflection!;
        // Run 1 has all four places, inflected in none and in two; run 2 the cable and the lids, inflected in one and in both.
        Assert.Equal(("inflected", 3, 3.0, true), (f.Condition, f.Examples, f.Places.Mean, f.Counted));
        Same(0.25, 0.75, 0.5, f.OtherForm);
        Assert.Equal([(_printer, 3, 2), (_lid, 2, 1), (_tray, 1, 0)], f.ByEntry.Entries.Select(e => (e.Entry, e.Pairs, e.Net)));
        Assert.Equal(50, f.ByEntry.Change!.Value, 10);
        Assert.Equal(0.5, f.ByEntry.P!.Value, 10); // Two entries changed, both the same way: 2 of the 4 sign patterns.
        // An inflected term counts as used, so the preferred term's share shows only the place that went and the one that came.
        Same(0.875, 0.875, 0, comparisons[1].Figures[0]);

        // The other way round, and against 'without', which has the lids and the tray only.
        f = RunsCheck.Run(folder, baseline: "inflected", cancel: cancel).Comparisons.Single(c => c.Condition == "with").Inflection!;
        Assert.Equal("inflected", f.Condition);
        Same(0.75, 0.25, -0.5, f.OtherForm);
        f = RunsCheck.Run(folder, baseline: "without", cancel: cancel).Comparisons.Single(c => c.Condition == "inflected").Inflection!;
        Same(0.5, 0.5, 0, f.OtherForm);
        Assert.Equal([(_lid, 2, 0), (_tray, 2, 0)], f.ByEntry.Entries.Select(e => (e.Entry, e.Pairs, e.Net)));
    }

    [Fact]
    public void The_answer_and_the_report_tell_what_the_share_cannot_show()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = Changed();
        var answer = CompareTools.CompareRuns(folder, cancellationToken: cancel);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "runs_two_*.md")));
        foreach (var text in new[] { answer, report })
        {
            Assert.Matches(@"\n- Preferred term in another form than the termbase's, where both translations have it: 'with' 25\.0% \(0\.0 to 50\.0; [^)]+\), 'inflected' 75\.0% \(50\.0 to 100\.0; [^)]+\); change \+50\.0 points \([^)]+\)\n", text);
            Assert.Matches(@"\n- The change in that share, by entry: Entries: 3; with a change in their share: 2 \(higher 2, lower 0\)\.  Change: \+50\.0 points; [^\n]+  This is a test of its own: it isn't corrected for other comparisons\.\n", text);
            Assert.Contains("'inflected' was sent 3 examples of terms fitted into sentences; 'with' was not.  In a run, both have the preferred term in 3 places.  The share shows whether the forms changed, not whether they are right: the blind review shows that.\n", text);
        }
        Assert.Equal(2, report.Split("\n### The forms of the preferred terms\n").Length);
        Assert.Contains("; 'without' was sent no terms at all.  ", CompareTools.CompareRuns(folder, baseline: "without", cancellationToken: cancel));

        const string Blind = "\n- **These figures can't show whether the terms are in the right form.  The blind review does.**\n";
        var brief = Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null);
        Assert.Contains("\n- Preferred term in another form than the termbase's, where both translations have it: 'with' 25.0%, 'inflected' 75.0%.  By entry: 2 changed, too few to tell." + Blind, brief);
        Assert.Equal(2, brief.Split(Blind).Length);
    }

    [Fact]
    public void Without_a_place_with_the_preferred_term_on_both_sides_there_is_no_share()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns((_, name) => name == "with" ? [(1, "Das Gerät ist bereit."), (2, "Das Kabel ist neu."), (3, "Schließen Sie die Deckel."), (4, "")] : []);
        const string None = "\n- In no place do both translations have the preferred term, so its forms can't be compared.\n";
        Assert.Contains(None, CompareTools.CompareRuns(folder, cancellationToken: cancel));
        Assert.Contains(None + "- **These figures can't show whether ", Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null));
    }

    /// <summary>A service that puts each term it is sent into the source as it is, and keeps the system prompts it gets.</summary>
    private sealed class StandIn : HttpMessageHandler
    {
        public List<string> Systems { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            Systems.Add(body["system"]!.GetValue<string>());
            var reply = new JsonObject();
            foreach (var s in JsonNode.Parse(body["messages"]![0]!["content"]!.GetValue<string>())!["segments"]!.AsArray())
            {
                var text = s!["text"]!.GetValue<string>();
                foreach (var t in s["terms"]?.AsArray() ?? [])
                    text = text.Replace(t!["source"]!.GetValue<string>(), t["preferred"]![0]!.GetValue<string>(), StringComparison.Ordinal);
                reply[s["id"]!.GetValue<string>()] = text;
            }
            var answer = new JsonObject
            {
                ["model"] = "test-model",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = reply.ToJsonString() }),
                ["stop_reason"] = "end_turn",
                ["usage"] = new JsonObject { ["input_tokens"] = 100, ["output_tokens"] = 50 },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }
}
