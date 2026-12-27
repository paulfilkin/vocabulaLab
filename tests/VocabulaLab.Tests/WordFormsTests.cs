using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The warnings for a language whose inflected terms can't be recognised (#114): which languages have one, and each answer and report that has it.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class WordFormsTests : IDisposable
{
    private const string PolishTarget = "Inflected terms aren't recognised in Polish, the target language.  A correct term in another form than the termbase's counts as not used, and a forbidden one isn't found.  So the shares can be too low, and a translation that inflects its terms can look worse than one that doesn't.";
    private const string PolishSource = "Inflected terms aren't recognised in Polish, the source language.  A term in another form than the termbase's isn't found, so entries and places can be missing.";
    private const string CzechTarget = "Inflected terms aren't recognised in Czech, the target language.";
    private const string Any = "Inflected terms aren't recognised";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;

    public WordFormsTests()
    {
        Directory.CreateDirectory(_folder);
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        (string Name, string Locale)[] languages = [("English", "EN-GB"), ("German", "DE-DE"), ("Polish", "PL-PL"), ("Czech", "CS-CZ")];
        foreach (var (name, locale) in languages) def.Languages.Add(new IndexDefinition(name, locale));
        using var tb = TtbTermbase.Create(_termbase, def);
        foreach (var terms in new[] { new[] { "printer", "Drucker", "drukarka", "tiskárna" }, ["paper tray", "Papierfach", "podajnik papieru", "zásobník papíru"] })
        {
            var e = Entry.New();
            foreach (var ((name, locale), term) in languages.Zip(terms)) e.AddLanguage(name, locale).AddTerm(term);
            tb.AddEntry(e, "test");
        }
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        TranslateTools.Handler = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Polish(string name, params string[] targets) => TestFiles.Sdlxliff(_folder, name, "en-GB", "pl-PL",
        [.. new[] { "Switch off the printer.", "Open the paper tray." }.Zip(targets, (s, t) => (s, (string?)t))]);

    /// <summary>Both terms right, one of them inflected, which the check takes for not used.</summary>
    private string Inflected() => Polish("inflected.sdlxliff", "Wyłącz drukarkę.", "Otwórz podajnik papieru.");

    /// <summary>The same with the first term wrongly left in the termbase's form.</summary>
    private string AsItIs() => Polish("as-it-is.sdlxliff", "Wyłącz drukarka.", "Otwórz podajnik papieru.");

    private static void Once(string expected, string text) => Assert.Equal(2, text.Split(expected).Length);

    /// <summary>The Markdown report whose path an answer ends with.</summary>
    private static string ReportOf(string answer) => File.ReadAllText(answer.Split("The full report: ")[1].Split('\n')[0].Trim());

    [Theory]
    [InlineData("PL-PL", true)]
    [InlineData("CS-CZ", true)]
    [InlineData("HU-HU", true)]
    [InlineData("EN-GB", false)]
    [InlineData("DE-AT", false)]
    [InlineData("FI-FI", false)]
    [InlineData("RU-RU", false)]
    [InlineData("NB-NO", false)]
    [InlineData("PT-BR", false)]
    // Found anywhere in a segment, or without other forms.
    [InlineData("ZH-CN", false)]
    [InlineData("ZH-TW", false)]
    [InlineData("JA-JP", false)]
    [InlineData("KO-KR", false)]
    [InlineData("TH-TH", false)]
    [InlineData("VI-VN", false)]
    public void A_language_has_a_warning_when_its_inflected_terms_cannot_be_recognised(string locale, bool warned)
    {
        var path = Path.Combine(_folder, "one.ttb");
        var def = new TermbaseDefinition { Name = "One" };
        def.Languages.Add(new IndexDefinition("English", "EN-US"));
        def.Languages.Add(new IndexDefinition("The language", locale));
        using var tb = TtbTermbase.Create(path, def);
        var index = DocumentCheck.Language(tb, "The language");
        string?[] warnings = [WordForms.InSource(index), WordForms.InTarget(index), WordForms.Alone(index)];
        Assert.All(warnings, w => Assert.Equal(warned, w is not null));
        if (warned) Assert.All(warnings, w => Assert.StartsWith(Any + " in The language", w));
    }

    [Fact]
    public void The_check_of_a_translation_has_the_warning_and_counts_an_inflected_term_as_not_used()
    {
        var cancel = TestContext.Current.CancellationToken;
        var result = AfterCheck.Run(Inflected(), _termbase, null, null, cancel);
        Assert.Equal((1, 0, 1), (result.Count(TermOutcome.Used), result.Count(TermOutcome.Inflected), result.Count(TermOutcome.NotUsed)));
        var answer = DocumentTools.CheckDocument(Inflected(), _termbase, mode: "after", cancellationToken: cancel);
        Once($"Warning: {PolishTarget}\n", answer);
        Once(Any, answer);
        Once($"Warning: {PolishTarget}", ReportOf(answer));

        // German has a stemmer, so the same check has no warning.
        var german = TestFiles.Sdlxliff(_folder, "german.sdlxliff", "en-GB", "de-DE", ("Check the printer's cable.", "Prüfen Sie das Kabel des Druckers."));
        answer = DocumentTools.CheckDocument(german, _termbase, mode: "after", cancellationToken: cancel);
        Assert.DoesNotContain(Any, answer);
        Assert.DoesNotContain(Any, ReportOf(answer));
    }

    [Fact]
    public void A_source_and_a_target_without_a_stemmer_have_a_warning_each()
    {
        var cancel = TestContext.Current.CancellationToken;
        var file = TestFiles.Sdlxliff(_folder, "both.sdlxliff", "pl-PL", "cs-CZ", ("Drukarka jest gotowa.", "Tiskárna je připravena."), ("Wyłącz drukarkę.", "Vypněte tiskárnu."));
        var answer = DocumentTools.CheckDocument(file, _termbase, mode: "after", cancellationToken: cancel);
        Once($"Warning: {PolishSource}\nWarning: {CzechTarget}", answer);
        // The source's second place is missing, as the warning explains.
        Assert.Single(AfterCheck.Run(file, _termbase, null, null, cancel).Findings);

        // Before translation only the source's terms are looked for, and a target language given changes nothing.
        answer = DocumentTools.CheckDocument(file, _termbase, mode: "before", cancellationToken: cancel);
        Once(Any, answer);
        Once($"Warning: {PolishSource}", answer);
        Once($"Warning: {PolishSource}", ReportOf(answer));
        Assert.DoesNotContain(Any, DocumentTools.CheckDocument(Inflected(), _termbase, mode: "before", cancellationToken: cancel));

        // A translation on its own.
        answer = DocumentTools.CheckDocument(file, _termbase, mode: "target_only", cancellationToken: cancel);
        const string alone = "Warning: Inflected terms aren't recognised in Czech.  A term in another form than the termbase's isn't found, whether it is preferred, admitted or forbidden, so the counts can be too low.";
        Once(alone + "\n", answer);
        Once(alone, ReportOf(answer));
    }

    [Fact]
    public void Two_translations_compared_have_the_warning_in_the_short_answer_the_full_text_and_the_report()
    {
        var parts = CompareTools.CompareTranslationsForPerson(AsItIs(), Inflected(), _termbase, "EN-GB", "PL-PL",
            cancellationToken: TestContext.Current.CancellationToken).Content.OfType<TextContentBlock>().Select(t => t.Text).ToList();
        Assert.Equal(2, parts.Count);
        // The right translation looks worse, which is what the warning is for.
        Assert.Contains("- Preferred term: 'as-it-is' 100.0%, 'inflected' 50.0%", parts[0].Replace(".sdlxliff", "", StringComparison.Ordinal));
        Once($"\n**Warnings**\n- {PolishTarget}\n", parts[0]);
        Once($"Warning: {PolishTarget}\n", parts[1]);
        Once($"Warning: {PolishTarget}", ReportOf(parts[1]));
    }

    [Fact]
    public void A_plan_and_a_sample_have_the_warning()
    {
        var cancel = TestContext.Current.CancellationToken;
        // A plan has it without a translation too: it is about the experiment to come.
        var answer = PlanTools.PlanExperiment(Inflected(), _termbase, cancellationToken: cancel);
        Once($"Warning: {PolishTarget}\n", answer);
        Once($"Warning: {PolishTarget}", ReportOf(answer));
        Once(Any, PlanTools.PlanExperiment(Inflected(), _termbase, [AsItIs()], cancellationToken: cancel));
        Once($"Warning: {PolishTarget}\n", ReviewTools.SampleTermCheck(Inflected(), _termbase, cancellationToken: cancel));
    }

    [Fact]
    public async Task A_run_and_its_comparison_have_the_warning()
    {
        var cancel = TestContext.Current.CancellationToken;
        TranslateTools.Handler = new Translator();
        string Start(string source) => TranslateTools.RunTranslations(source, _termbase, "openai_compatible", "test-model", address: "http://localhost/v1/");
        async Task<string> Finished(string answer)
        {
            var id = answer.Split(' ')[2].TrimEnd(':');
            await TranslationJobs.Wait(TranslationJobs.Find(id)!);
            return id;
        }
        var answer = Start(Inflected());
        Once($"Warning for the comparison of this run: {PolishTarget}", answer);
        Once(Any, answer);

        var parts = CompareTools.CompareRunsForPerson(await Finished(answer), cancellationToken: cancel).Content.OfType<TextContentBlock>().Select(t => t.Text).ToList();
        Assert.Contains("- Preferred term: 'without' 100.0%, 'with' 50.0%", parts[0]);
        Once($"- {PolishTarget}\n", parts[0]);
        // Before the other warnings.
        Once($"\nWarnings:\n- {PolishTarget}\n", parts[1]);
        Once($"## Warnings\n\n- {PolishTarget}\n", ReportOf(parts[1]).ReplaceLineEndings("\n"));

        // From Polish, the entries of the places that aren't found aren't sent either.
        answer = Start(TestFiles.Sdlxliff(_folder, "from-polish.sdlxliff", "pl-PL", "de-DE", ("Drukarka jest gotowa.", null), ("Wyłącz drukarkę.", null)));
        Once($"Warning: {PolishSource}  The model isn't sent the terms of such a place.", answer);
        Once(Any, answer);
        Assert.Contains("Segments: 2, 1 with a termbase term.", answer);
        await Finished(answer);
    }

    /// <summary>A stand-in for a service, which inflects the term where it is sent and leaves it as it is where it isn't.</summary>
    private sealed class Translator : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            var reply = new JsonObject();
            foreach (var segment in JsonNode.Parse(body["messages"]![1]!["content"]!.GetValue<string>())!["segments"]!.AsArray())
                reply[segment!["id"]!.GetValue<string>()] = segment["text"]!.GetValue<string>().Contains("printer", StringComparison.Ordinal)
                    ? segment["terms"] is null ? "Wyłącz drukarka." : "Wyłącz drukarkę." : "Otwórz podajnik papieru.";
            var answer = new JsonObject
            {
                ["model"] = "test-model",
                ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = reply.ToJsonString() }, ["finish_reason"] = "stop" }),
                ["usage"] = new JsonObject { ["prompt_tokens"] = 1, ["completion_tokens"] = 1 },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }
}
