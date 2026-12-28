using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Translation;

namespace VocabulaLab.Tools;

/// <summary>The translation tools (#48).  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class TranslateTools
{
    /// <summary>A stand-in for the services, for tests; null for the real ones.</summary>
    internal static HttpMessageHandler? Handler { get; set; }

    /// <summary>The wait between retries, for tests; null for <see cref="ModelClient.Backoff"/>.</summary>
    internal static Func<int, TimeSpan?, TimeSpan>? Delay { get; set; }

    /// <summary>The environment the key is read from, for tests; null for the process's own.</summary>
    internal static Func<string, string?>? KeySource { get; set; }

    /// <summary>Where runs are written: a runs folder beside the reports.</summary>
    internal static string RunsFolder => Path.Combine(DocumentTools.ReportFolder ?? Report.DefaultFolder, "runs");

    /// <summary>A run's folder from its ID or its full path.</summary>
    internal static string FolderOf(string run)
    {
        var text = run.Trim().Trim('"');
        return Path.IsPathFullyQualified(text) ? text : Path.Combine(RunsFolder, text);
    }

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [McpServerTool(Name = "run_translations", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = true)]
    [Description("Translates a source document with an LLM, with and without the termbase, for an experiment on what the termbase does to the translation.  It calls the service over the internet, which costs money: say so, and give the number of segments and requests, before running a large job.  Providers: 'anthropic' (the Messages API), 'openai' (Chat Completions) and 'openai_compatible' (a service that takes OpenAI's requests at its own address, such as Mistral, Ollama or LM Studio).  The model must be named; there is no default.  Each run translates every segment once in each condition.  Unless conditions names others, that is twice: without the termbase, and with it, where each segment is sent with the termbase entries whose source term is in it (preferred, admitted and do-not-use target terms).  The prompt is otherwise the same.  The other conditions are made only when they are named, and each is compared with 'with': name 'without' and 'with' beside them, as a comparison needs its conditions in one run.  'unrelated' is a control: the prompt of 'with' and as many entries for each segment, but ones that have nothing to do with it, drawn at random from the termbase.  It shows whether a gain comes from the right terms or from having any glossary in the prompt, and costs about as much as 'with'.  Pass on how many entries are missing when the answer gives it.  'whole': every entry of the termbase once with each request and none by segment, as when a person pastes a glossary into a chat.  It shows whether it matters that each segment's terms are picked for it.  It costs much more than 'with' when the termbase is large.  Pass on how many entries it sends and how many of them aren't in the text: with few of those, the run can't show whether they get in the way.  'wrong10', 'wrong25' and 'wrong50' show how much harm mistakes in a termbase do: the prompt of 'with', where 10%, 25% or 50% of the entries in the text have the target terms of another entry, another set of entries in each run.  The termbase file isn't changed.  Each costs about as much as 'with', so name only the shares the person wants: compare_runs with the baseline 'without' then shows whether a termbase with that many wrong entries is still better than none.  Whenever you tell the person that such a run has started, give with it, also in a short answer, how many entries are wrong in each run, of how many in the text, and how many different ones over the runs.  With one run, or few entries in the text, too few are wrong to show anything.  'noforbidden': the same as 'with', but without the forbidden (deprecated and superseded) terms and without the instruction not to use them.  It costs about as much, and shows whether the model has to be told which terms not to use.  Whenever you tell the person that such a run has started, give with it, also in a short answer, how many of the entries in the text have a forbidden term, and in how many places.  A text without such an entry is refused.  'definitions': the same as 'with', and each entry also has its definition and notes from the termbase, with a sentence that lets the model leave out an entry whose sense doesn't fit the segment.  It costs more by the length of those texts, and shows whether they help the model to choose the right sense.  The definitions and notes go to the service, and notes can be internal comments: tell the person before starting such a run.  Whenever you tell the person that such a run has started, give with it, also in a short answer, how many of the entries in the text have a definition or a note, and how many share a source term with another entry.  A text without an entry that has either is refused.  'inflected': the same as 'with', and the prompt also has a few examples of terms fitted into sentences, from a text file that the person gives (examples).  It costs more by the length of the examples in every request, and shows whether they change the forms the model gives the terms, which matters most in a language with many forms.  Someone who knows the target language writes the examples: ask for the file's full path, and never write, change or suggest examples yourself.  They go to the service as they are.  Whenever you tell the person that such a run has started, give with it, also in a short answer, how many examples it sends and which entries of the text are also in them.  'cleaned': the prompt of 'with', and the terms of a second termbase (cleanedTermbase), such as the same one after a clean-up.  It costs about as much as 'with', and shows whether the clean-up changes the translations.  Whenever you tell the person that such a run has started, give with it, also in a short answer, how many of the entries in the text differ between the two termbases.  A text without such an entry is refused.  'repair' needs 'without' in the same run: it checks that run's translation without the termbase and sends again only the segments where an entry's preferred term is missing, each with its terms and that translation, to be corrected once with as few changes as possible.  The other segments stay as they are.  It costs less than 'with' when few segments need it, and shows whether correcting a translation leaves more of it alone than translating with the terms.  How many segments it sends isn't known before the run: compare_runs gives it.  The conditions take turns at going first, but 'repair' is always made after 'without'.  Segments go in batches of numbered segments; a reply without one translation per segment is retried, then segment by segment, and a segment that still fails is left untranslated and listed.  The key is read from an environment variable set in the Lab's MCP server entry in vocabula (ANTHROPIC_API_KEY, OPENAI_API_KEY, or the one named); never ask for a key or put one in a parameter.  The work runs in the background: this returns a run ID at once, and translation_status reports progress.  When the answer has a line that starts with 'Warning', always pass it on.  Each run and condition is written as a TMX file (run1-without.tmx, run1-with.tmx) in the run's folder, with run.json recording the settings, each condition's exact system prompt, the entries drawn for 'unrelated' and their seed, the terms sent for 'whole', the wrong entries of each run and whose terms they had, the entries whose forbidden terms 'noforbidden' leaves out, the definitions and notes sent for 'definitions', the examples sent for 'inflected', the segments sent again for 'repair' and the entries missing in them, the second termbase of 'cleaned' and the entries that differ, the model name each response gave, the source's and termbase's SHA-256, tokens and failures.  Compare all the runs with compare_runs, and one run's two files with compare_translations, the 'without' file first.  Ask the person for the source's and termbase's full paths, the provider and the model when they haven't given them.")]
    public static string RunTranslations(
        [Description("Full path of the source: a document (.docx, .xlsx, .pptx, .txt, HTML, XML), an .sdlxliff or .tmx file (its source text is used), or a Studio project or package.")] string source,
        [Description("Full path of the .ttb termbase.")] string termbase,
        [Description("'anthropic', 'openai' or 'openai_compatible'.")] string provider,
        [Description("The model, as the service names it, such as claude-opus-5-5 or gpt-5.")] string model,
        [Description("The source language: the termbase's language name (English), its locale (EN-GB) or a language code (en).  A Studio project, package or .sdlxliff gives its own when this is left out.")] string? sourceLanguage = null,
        [Description("The target language, named the same ways.  A Studio project, package or .sdlxliff with one target language gives it when this is left out.")] string? targetLanguage = null,
        [Description("How many runs, each in every condition (default 1, at most 50).  Several runs show how much the model's translations vary.")] int runs = 1,
        [Description("Segments per request (default 10, at most 50).")] int batchSize = 10,
        [Description("Optional temperature, from 0 to 2, sent only when given; the Anthropic API takes none, and some OpenAI models refuse one.")] double? temperature = null,
        [Description("Optional seed, sent only when given; not for Anthropic.")] int? seed = null,
        [Description("Optional instructions added to the prompt in every condition, such as the audience or a style.")] string? instructions = null,
        [Description("The service's address: required for 'openai_compatible' (such as http://localhost:11434/v1/ for Ollama); the provider's own otherwise.")] string? address = null,
        [Description("Optional name of the environment variable holding the key, when it isn't ANTHROPIC_API_KEY or OPENAI_API_KEY.  An 'openai_compatible' service without one is sent no key.")] string? keyVariable = null,
        [Description("Optional names of the conditions, in the order the first run makes them: 'without' (the source only), 'with' (each segment with its terms), 'unrelated' (as many entries that aren't in the segments of the request), 'whole' (every entry of the termbase with each request), 'wrong10', 'wrong25' and 'wrong50' (that share of the entries in the text with another entry's target terms), 'noforbidden' ('with' without the deprecated and superseded terms), 'definitions' ('with' and each entry's definition and notes), 'inflected' ('with' and the person's examples of inflected terms), 'cleaned' (the terms of cleanedTermbase) and 'repair' (the translation of 'without' corrected where a preferred term is missing).  'without' and 'with' when left out.  'without' alone makes the translations plan_experiment needs, at half the cost.")] string[]? conditions = null,
        [Description("Optional seed, only for the conditions 'unrelated', 'wrong10', 'wrong25' and 'wrong50', to draw the same entries again, such as for another model.  Leave it out otherwise: a random one is used and recorded.")] int? drawSeed = null,
        [Description("Optional, only for the condition 'whole': the most entries it may send with each request (default 500).  A termbase with more is refused, with the number of entries and requests.  Raise it only when the person has agreed to the cost.")] int? maxEntries = null,
        [Description("Only for the condition 'inflected', which needs it: full path of a plain text file (UTF-8, at most 4,000 characters) with a few examples of terms fitted into sentences, separated by blank lines.  The person gives it; it is sent as it is.")] string? examples = null,
        [Description("Only for the condition 'cleaned', which needs it: full path of the cleaned .ttb termbase; termbase is then the original one.")] string? cleanedTermbase = null)
    {
        if (Providers.Parse(provider) is not { } p)
            throw new McpException($"Unknown provider '{provider}': use anthropic, openai or openai_compatible.");
        try
        {
            var settings = new RunSettings(p, model?.Trim() ?? "", TranslationRun.Address(p, address),
                string.IsNullOrWhiteSpace(keyVariable) ? Providers.DefaultKeyVariable(p) : keyVariable.Trim(),
                temperature, seed, batchSize, runs, instructions) { Conditions = Condition.Named(conditions), DrawSeed = drawSeed, MaxEntries = maxEntries ?? WholeTermbase.DefaultLimit, Examples = examples, CleanedTermbase = cleanedTermbase };
            var run = TranslationRun.Prepare(source, termbase, sourceLanguage, targetLanguage, settings, KeySource);
            var id = $"{DateTime.Now.ToString("yyyyMMdd-HHmmss", Invariant)}_{Safe(settings.Model)}";
            for (var n = 2; TranslationJobs.Find(id) is not null || Directory.Exists(Path.Combine(RunsFolder, id)); n++)
                id = $"{DateTime.Now.ToString("yyyyMMdd-HHmmss", Invariant)}_{Safe(settings.Model)}-{n}";
            var folder = Path.Combine(RunsFolder, id);
            var client = ModelClient.For(p, settings.Model, settings.Address, run.Key, temperature, seed, Handler, Delay);
            var job = TranslationJobs.Start(id, folder, run, client);

            var names = settings.Conditions.Select(c => c.Name).ToList();
            var (each, next) = names switch
            {
                ["without", "with"] => ("each without and with the termbase",
                    "Then use compare_runs for the figures over the runs, and compare_translations on one run's files, the 'without' file first, for its blind review workbook."),
                ["without"] => ("each in one condition (without)",
                    "Then give its files to plan_experiment, to show how many entries have room to improve."),
                [var one] => ($"each in one condition ({one})", "compare_runs needs a second condition, so it can't compare this run."),
                _ => ($"each in {names.Count} conditions ({string.Join(", ", names)})",
                    "Then use compare_runs for the figures over the runs, and compare_translations on two files of one run, the baseline first, for a blind review workbook."),
            };
            var repairs = settings.Conditions.Any(c => c.Repairs);
            var sb = new StringBuilder();
            sb.AppendLine($"Started run {job.Id}: {Providers.Name(p)} {settings.Model}, {run.SourceLanguage} to {run.TargetLanguage}.");
            sb.AppendLine($"Segments: {run.Units.Count}, {run.WithTerms} with a termbase term.  Runs: {settings.Runs}, {each}: {(repairs ? "at most " : "")}{run.MostSent} segment translations in about {run.Requests} requests.");
            if (run.FormWarnings.Source is { } inSource) sb.AppendLine($"Warning: {inSource}  The model isn't sent the terms of such a place.");
            if (run.FormWarnings.Target is { } inTarget) sb.AppendLine($"Warning for the comparison of this run: {inTarget}");
            if (repairs && run.FormWarnings.Target is not null)
                sb.AppendLine($"Warning for '{Condition.Repair.Name}': a segment whose term is right but inflected counts as without it, so it is sent again too.  That costs requests, and the model may change a term that was right.");
            if (run.Drawn is { } drawn)
            {
                sb.Append(Invariant, $"Unrelated entries: {drawn.Drawn} drawn for {Count(drawn.Segments.Count, "segment")}, the same in every run, with seed {drawn.Seed}.");
                if (drawn.Missing > 0)
                    sb.Append(Invariant, $"  {drawn.Missing} of the {drawn.Needed} needed {(drawn.Missing == 1 ? "is" : "are")} missing, in {Count(drawn.SegmentsShort, "segment")}: the termbase has too few entries that have nothing to do with the request.{(batchSize > 1 ? "  A smaller batch size leaves more to draw from." : "")}");
                sb.AppendLine();
            }
            if (run.Whole is { } whole)
            {
                var (sent, others) = (whole.Entries.Count, whole.Entries.Count - whole.InText);
                sb.Append(Invariant, $"Whole termbase: {sent} entr{(sent == 1 ? "y" : "ies")} with each of the {settings.RequestsFor(run.Units.Count)} requests of '{Condition.Whole.Name}': {whole.InText} in the text, {others} not in it.");
                if (others == 0) sb.Append("  So the run can't show whether entries that aren't in the text get in the way.");
                sb.AppendLine();
            }
            if (run.Wrong is { } wrong)
            {
                var shares = settings.Conditions.Where(c => c.WrongShare is not null).Select(c => (c.Name, Record: wrong.Record(c.WrongShare!.Value))).ToList();
                sb.Append(Invariant, $"Wrong entries, of the {wrong.InText} in the text: ").AppendJoin(", ", shares.Select(s => string.Create(Invariant, $"{s.Record.Wrong} in ")
                    + (runs == 1 ? $"'{s.Name}'" : string.Create(Invariant, $"each run of '{s.Name}' ({s.Record.Given.Count} different over the {runs} runs)"))));
                sb.Append(Invariant, $".  Each has the target terms of another entry, {(runs == 1 ? "" : "every run has another set, ")}drawn with seed {wrong.Seed}.");
                foreach (var s in shares.Where(s => s.Record.Missing > 0))
                    sb.Append(Invariant, $"  '{s.Name}' is {s.Record.Missing} short of its share, as the others have no entry to take terms from.");
                sb.AppendLine();
            }
            if (run.Forbidden is { } forbidden)
            {
                var some = forbidden.Entries.Count;
                sb.Append(Invariant, $"Forbidden terms: {some} of the {Entries(forbidden.InText)} in the text {(some == 1 ? "has" : "have")} one, in {forbidden.Places} of the {forbidden.InTextPlaces} places (a segment with an entry).  '{Condition.NoForbidden.Name}' isn't sent them.");
                if (some < EntryEffect.FewestToTell) sb.Append(Invariant, $"  With fewer than {EntryEffect.FewestToTell} such entries, the test by entry can't show a difference in how often they are used.");
                sb.AppendLine();
            }
            if (run.Definitions is { } texts)
            {
                var some = texts.WithEither;
                sb.Append(Invariant, $"Definitions and notes: {some} of the {Entries(texts.InText)} in the text {(some == 1 ? "has" : "have")} one ({texts.WithDefinition} a definition, {texts.WithNotes} a note), in {texts.Places} of the {texts.InTextPlaces} places (a segment with an entry).  They add {Count(texts.Characters, "character")} to the requests of each run of '{Condition.Definitions.Name}', and the service gets them as they are in the termbase.");
                sb.Append(texts.SharingSource == 0
                    ? "  No entry in the text shares its source term with another one, so the run can't show whether definitions help the model to choose between entries."
                    : string.Create(Invariant, $"  {texts.SharingSource} entries in the text share a source term with another one."));
                if (some < EntryEffect.FewestToTell) sb.Append(Invariant, $"  With fewer than {EntryEffect.FewestToTell} entries that have one, the test by entry can't show a difference in how often their preferred terms are used.");
                sb.AppendLine();
            }
            if (run.Examples is { } sentences)
            {
                var also = sentences.InText;
                var inText = run.Units.SelectMany(u => u.Terms).DistinctBy(t => t.Entry).Count();
                sb.Append(Invariant, $"Inflection examples: {sentences.Count}, {Count(sentences.Text.Length, "character")} in each of the {settings.RequestsFor(run.Units.Count)} requests of '{Condition.Inflected.Name}'.  The service gets them as they are in {Path.GetFileName(sentences.File)}.");
                sb.Append(also.Count == 0
                    ? "  None of the entries in the text is in them."
                    : string.Create(Invariant, $"  {also.Count} of the {Entries(inText)} in the text {(also.Count == 1 ? "is" : "are")} also in them ({string.Join(", ", also.Select(e => e.Source))}), so for {(also.Count == 1 ? "it" : "those")} the run partly tests the examples themselves.  Examples with other terms avoid that."));
                if (Stemmers.For(CultureInfo.GetCultureInfo(run.TargetLocale)) is null)
                    sb.Append("  compare_runs can't count how often a term is in another form in this target language, so only the blind review can show a difference.");
                sb.AppendLine();
            }
            if (run.Cleaned is { } cleaned)
            {
                var differing = cleaned.Changed.Count + cleaned.OnlyOriginal.Count + cleaned.OnlyCleaned.Count;
                sb.Append(Invariant, $"Cleaned termbase: {differing} of the {Entries(cleaned.InText)} in the text {(differing == 1 ? "differs" : "differ")} between the two termbases: {cleaned.Changed.Count} changed, {cleaned.OnlyOriginal.Count} only in the original, {cleaned.OnlyCleaned.Count} only in the cleaned one.  '{Condition.Cleaned.Name}' is sent the terms of {Path.GetFileName(cleaned.Termbase)}.");
                if (cleaned.Changed.Count + cleaned.OnlyCleaned.Count < EntryEffect.FewestToTell) sb.Append(Invariant, $"  With fewer than {EntryEffect.FewestToTell} such entries in the cleaned one, the test by entry can't show a difference in how often their preferred terms are used.");
                sb.AppendLine();
                if (cleaned.NothingInCommon.Count > 0)
                    sb.AppendLine(Invariant, $"Warning: {Entries(cleaned.NothingInCommon.Count)} in the text {(cleaned.NothingInCommon.Count == 1 ? "has" : "have")} the same number in both termbases and no term in common (entry {string.Join(", ", cleaned.NothingInCommon)}).  {(cleaned.NothingInCommon.Count == 1 ? "It counts as an entry that differs, but it may be two different entries" : "They count as entries that differ, but each may be two different entries")}.");
            }
            if (repairs)
                sb.AppendLine(Invariant, $"Repair: '{Condition.Repair.Name}' sends again only the segments of '{Condition.Without.Name}' where a preferred term is missing, at most the {run.WithTerms} with a termbase term in each run, so it may need fewer requests.  Each is corrected once, and compare_runs gives how many there were.");
            sb.AppendLine($"Folder: {folder}");
            sb.AppendLine($"It works in the background: call translation_status with the run ID for progress.  {next}");
            return sb.ToString();
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"The source can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }

    [McpServerTool(Name = "translation_status", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Reports a translation run that run_translations started: running, done, failed or stopped, the segments done, each file written with its translated and failed segments and the model names the responses gave, and the run's folder and run.json.  Without a run ID, lists the runs this server has started.")]
    public static string TranslationStatus(
        [Description("The run ID run_translations returned.  Leave out to list the runs.")] string? runId = null)
    {
        if (string.IsNullOrWhiteSpace(runId))
        {
            var all = TranslationJobs.All;
            if (all.Count == 0) return $"This server hasn't started a run.  Earlier runs are in {RunsFolder}.";
            return string.Join("\n", all.Select(j => $"{j.Id}: {State(j, Read(j.Folder))}, {j.Done} of {j.Run.Total} segments."));
        }
        var job = TranslationJobs.Find(runId);
        var folder = job?.Folder ?? Path.Combine(RunsFolder, runId.Trim());
        var record = Read(folder);
        if (job is null && record is null) throw new McpException($"There is no run {runId}.  The runs are in {RunsFolder}.");

        var sb = new StringBuilder();
        var state = job is null ? Interrupted(record!) : State(job, record);
        sb.AppendLine($"Run {runId.Trim()}: {state}.");
        if (job is not null) sb.AppendLine($"Segments done: {job.Done} of {job.Run.Total}.");
        if (record?["error"]?.GetValue<string>() is { } error) sb.AppendLine($"Error: {error}");
        if (job?.Error is { } crash) sb.AppendLine($"Error: {crash}");
        foreach (var f in record?["files"]?.AsArray() ?? [])
        {
            if (f is null) continue;
            var models = f["modelsReturned"]?.AsObject().Select(m => $"{m.Key} ({m.Value})") ?? [];
            var again = f["sentAgain"] is JsonArray sent ? $" ({sent.Count} sent again, the others as in '{Condition.Without.Name}')" : "";
            var returned = f["requests"]?.GetValue<int>() == 0 ? "none, as nothing was sent" : string.Join(", ", models);
            sb.AppendLine($"- {f["file"]}: {f["translated"]} translated{again}, {f["failed"]} failed, {f["requests"]} requests, {f["inputTokens"]} input and {f["outputTokens"]} output tokens; model returned: {returned}.");
        }
        sb.AppendLine($"Folder: {folder}");
        sb.AppendLine($"Record: {Path.Combine(folder, TranslationRun.RecordName)}");
        return sb.ToString();
    }

    private static string Count(int n, string what) => string.Create(Invariant, $"{n} {what}{(n == 1 ? "" : "s")}");

    private static string Entries(int n) => string.Create(Invariant, $"{n} entr{(n == 1 ? "y" : "ies")}");

    private static string State(TranslationJob job, JsonNode? record) =>
        job.Error is not null ? "failed" : record?["state"]?.GetValue<string>() ?? "running";

    /// <summary>A run this server didn't start: one whose record still says running was stopped with an earlier server.</summary>
    private static string Interrupted(JsonNode record) => record["state"]?.GetValue<string>() is "running" or null
        ? "stopped when the server that ran it stopped; the files listed are complete"
        : record["state"]!.GetValue<string>();

    private static JsonNode? Read(string folder)
    {
        var path = Path.Combine(folder, TranslationRun.RecordName);
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonNode.Parse(stream);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { return null; }
    }

    /// <summary>A model name as it can go in a folder name.</summary>
    private static string Safe(string text)
    {
        var bad = Path.GetInvalidFileNameChars();
        var safe = new string(text.Select(c => bad.Contains(c) || char.IsWhiteSpace(c) ? '-' : c).ToArray());
        return safe.Length > 40 ? safe[..40] : safe;
    }
}
