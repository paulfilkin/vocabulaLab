using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// A condition as the pack has it: its name, the one it is compared with, its prompt in the Lab's own wording, null when
/// the recorded one is another, and how many entries, places and characters its record counts.
/// </summary>
public sealed record PackedCondition(string Name, string? ComparedWith, string? Prompt, IReadOnlyList<(string Name, long Value)> Counts);

/// <summary>One run in one condition: the counts of its record and the checksum of its translation as the file is now; null when it is gone.</summary>
public sealed record PackedFile(int Run, string Condition, int Translated, int Failed, int Requests, long InputTokens, long OutputTokens, double Seconds,
    int? SentAgain, IReadOnlyDictionary<string, int> Models, IReadOnlyList<string> StopReasons, IReadOnlyList<string> Fingerprints, string? Sha256);

/// <summary>A figure over the runs: what it is of, its name, its unit, and its value on each side (<see cref="ResultsPack.OfBaseline"/> and the others).</summary>
public sealed record PackedFigure(string Group, string Name, string Unit, IReadOnlyList<(string Of, Spread Value)> Values)
{
    public Spread? Value(string of) => Values.FirstOrDefault(v => v.Of == of).Value;
}

/// <summary>An entry by its number: its pairs over the runs, in how many more of them the condition has the term than the baseline, and its part of the change in points.</summary>
public sealed record PackedEntry(int Number, int Pairs, int Net, double Points);

/// <summary>A test by entry (<see cref="EntryEffect"/>): what it is of, what is counted, the change with its interval and p, and every entry.</summary>
public sealed record PackedTest(string Group, string Measure, int Pairs, double? Change, (double Low, double High)? Interval, double? P, int Comparisons,
    double? CorrectedP, IReadOnlyList<PackedEntry> Entries)
{
    public int Changed => Entries.Count(e => e.Net != 0);
}

/// <summary>A condition against its baseline: the figures of compare_runs, without terms and segments.</summary>
public sealed record PackedComparison(string Baseline, string Condition, bool AgainstCleaned, IReadOnlyList<RunFigures> Runs,
    IReadOnlyList<PackedFigure> Figures, IReadOnlyList<PackedTest> Tests);

/// <summary>A translation run as the pack has it.  Every value is one of the Lab's own words, a number, a date, a checksum, or a name made fit to publish.</summary>
public sealed record PackedRun(string Name)
{
    public required string? Lab { get; init; }
    public required string? LabCommit { get; init; }
    public required string? VocabulaCommit { get; init; }
    public required DateTime? Started { get; init; }
    public required DateTime? Finished { get; init; }
    public required string State { get; init; }
    public required string Provider { get; init; }
    public required string Address { get; init; }
    public required string Model { get; init; }
    public required bool ModelRenamed { get; init; }
    public required double? Temperature { get; init; }
    public required int? Seed { get; init; }
    public required int BatchSize { get; init; }
    public required int Runs { get; init; }
    public required int InstructionsLength { get; init; }
    /// <summary>Only when the person asked for them.</summary>
    public required string? Instructions { get; init; }
    public required string SourceLanguage { get; init; }
    public required string TargetLanguage { get; init; }
    public required int Segments { get; init; }
    public required int SegmentsWithTerms { get; init; }
    public required string? SourceSha256 { get; init; }
    public required string? TermbaseSha256 { get; init; }
    public required string? CleanedSha256 { get; init; }
    public required string? ReferenceSha256 { get; init; }
    public required IReadOnlyList<PackedCondition> Conditions { get; init; }
    public required IReadOnlyList<PackedFile> Files { get; init; }
    public required IReadOnlyList<PackedComparison> Comparisons { get; init; }
    /// <summary>What a reader has to know about this run, in the Lab's own words.</summary>
    public required IReadOnlyList<string> Notes { get; init; }
}

/// <summary>A row of the review figures: all the errors, and without the terminology errors.</summary>
public sealed record PackedPenalty(string Name, PenaltyFigure All, PenaltyFigure WithoutTerminology);

/// <summary>The errors one reviewer marked in one translation, of one category and severity.</summary>
public sealed record PackedErrors(string Comparison, string Reviewer, string Translation, string Category, string Severity, int Errors, double Penalty);

/// <summary>One comparison's reviews: how many reviewers, its segments, and those that every reviewer classified.</summary>
public sealed record PackedReviewed(string Name, int Reviewers, int Segments, int Scored);

/// <summary>The review difference without one entry's segments (<see cref="WithoutEntry"/>).</summary>
public sealed record PackedWithout(string Entry, int Segments, double? Mean, (double Low, double High)? Interval, int? AsFar);

/// <summary>The blind reviews of one pair of conditions and languages, put together as combine_reviews does.</summary>
public sealed record PackedReview(string Baseline, string Condition, string SourceLanguage, string TargetLanguage, IReadOnlyList<PackedReviewed> Comparisons,
    IReadOnlyList<PackedPenalty> Figures, IReadOnlyList<Agreement> Agreements, IReadOnlyList<PackedErrors> Errors,
    IReadOnlyList<(string Name, IReadOnlyList<PackedWithout> Entries)> WithoutEntries, bool EntriesWithoutNumbers, IReadOnlyList<(string Name, double Weight)> Severities);

/// <summary>What <c>write_results_pack</c> writes.</summary>
public sealed record ResultsPackResult(string Lab, string? LabCommit, string? VocabulaCommit, IReadOnlyList<PackedRun> Runs, IReadOnlyList<PackedReview> Reviews);

/// <summary>
/// Translation runs and their blind reviews made fit to publish when the text and the termbase are confidential (#138).
/// The records above are the list of what goes in: nothing is copied from <c>run.json</c>, a report or a workbook that they
/// don't have, so a field added there later stays out.  Names a person gave (languages, labels, files, categories) are
/// replaced, and a prompt is made again from the Lab's own wording and only goes in when it is the recorded one.
/// </summary>
public static partial class ResultsPack
{
    public const string OfBaseline = "baseline", OfCondition = "condition", OfChange = "change", OfReference = "reference", OfBetween = "between";
    public const string Share = "share", Places = "places in a run", SegmentCount = "segments in a run", Likeness = "chrF, 0 to 100";
    public const string AllEntries = "All entries";
    public const string AnotherServer = "another server (address left out)", ThisComputer = "this computer", AnotherName = "another name (left out)";
    public const string UnknownLanguage = "a language whose code isn't known";

    /// <summary>What stands in a prompt for the person's own instructions and examples.</summary>
    public const string InstructionsLeftOut = "[the person's own instructions, left out]", ExamplesLeftOut = "[the examples, left out]";

    private static readonly string[] States = ["done", "running", "failed", "stopped"];

    /// <summary>The reasons for stopping that the services document; any other is <c>other</c>, as a server of one's own can send anything.</summary>
    private static readonly string[] Stops =
        ["stop", "length", "content_filter", "tool_calls", "function_call", "end_turn", "max_tokens", "stop_sequence", "tool_use", "pause_turn", "refusal", "model_context_window_exceeded"];

    /// <summary>
    /// The pack of these runs.  <paramref name="references"/>, <paramref name="modelNames"/>, <paramref name="termbases"/>
    /// and <paramref name="cleanedTermbases"/> are null or have one for each run, empty for none.
    /// </summary>
    public static ResultsPackResult Run(IReadOnlyList<string> folders, IReadOnlyList<string>? workbooks = null, IReadOnlyList<string>? references = null,
        IReadOnlyList<string>? modelNames = null, bool includeInstructions = false, IReadOnlyList<string>? termbases = null,
        IReadOnlyList<string>? cleanedTermbases = null, string? baseline = null, CancellationToken cancel = default)
    {
        if (folders.Count == 0) throw new CheckException("Give the ID or the folder of at least one run that run_translations made.");
        var paths = folders.Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f))).ToList();
        if (paths.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new CheckException($"The run in {twice.Key} is given twice: give each run once.");
        string? Of(IReadOnlyList<string>? list, string what, int i)
        {
            if (list is null or []) return null;
            if (list.Count != folders.Count)
                throw new CheckException($"There are {folders.Count} runs and {list.Count} {what}: give one for each run, in the same order, and an empty one for a run without.");
            return string.IsNullOrWhiteSpace(list[i]) ? null : list[i].Trim();
        }

        // Every name first, so the person is asked once and nothing is worked out for a pack that isn't written.
        var records = paths.Select(p => (JsonObject)RunsCheck.Read(p)).ToList();
        var names = records.Select((r, i) => ModelNames.Of(r, paths[i], Of(modelNames, "model names", i))).ToList();
        if (names.Select((n, i) => (n.Question, Run: Path.GetFileName(paths[i]))).Where(q => q.Question is not null).ToList() is { Count: > 0 } open)
            throw new CheckException($"No pack was written, as a model's name can identify a client.  {string.Join("  ", open.Select(q => $"Run {q.Run}: {q.Question}"))}  "
                + "Ask the person under which name each of them is to be published: its own, or another one such as 'a model trained on client data'.  Then give the names (modelNames), one for each run.");

        var runs = new List<PackedRun>();
        for (var i = 0; i < paths.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var figures = RunsCheck.Run(paths[i], Of(termbases, "termbases", i), Of(references, "references", i), baseline, Of(cleanedTermbases, "cleaned termbases", i), cancel);
            runs.Add(Packed($"Run set {i + 1}", paths[i], records[i], names[i], figures, includeInstructions));
        }
        return new ResultsPackResult(TranslationRun.LabVersion, TranslationRun.LabCommit, TranslationRun.VocabulaCommit, runs, Reviews(paths, runs, workbooks ?? []));
    }

    private static PackedRun Packed(string name, string folder, JsonObject record, ModelNames names, RunsResult figures, bool includeInstructions)
    {
        string? Text(string field) => record[field]?.GetValue<string>();
        int Number(string field) => record[field]?.GetValue<int>() ?? 0;
        var instructions = Text("instructions");
        var (source, target) = (Language(Text("sourceLanguage")), Language(Text("targetLanguage")));
        var state = Text("state") is { } s && States.Contains(s) ? s : "unknown";
        var conditions = Conditions(record, source, target).ToList();
        var files = (record["files"]?.AsArray() ?? []).OfType<JsonObject>().Select(f => File(folder, f, names)).ToList();
        var comparisons = figures.Comparisons.Select(Compared).ToList();

        var notes = new List<string>();
        if (state != "done") notes.Add("The run isn't finished: only the runs with both files are counted.");
        if (!Same(TranslationRun.Sha256(figures.Termbase), Text("termbaseSha256")))
            notes.Add("The termbase has changed since the translations were made: the figures are against the termbase as it is now.");
        var cleaned = record["conditions"]?.AsArray().Select(c => c?["cleaned"]?["sha256"]?.GetValue<string>()).FirstOrDefault(x => x is not null);
        if (figures.CleanedTermbase is { } second && !Same(TranslationRun.Sha256(second), cleaned))
            notes.Add("The cleaned termbase has changed since the translations were made: the figures against it are against the termbase as it is now.");
        foreach (var c in comparisons.Where(c => c.Runs.Count < figures.RunsAsked))
            notes.Add($"'{c.Condition}' against '{c.Baseline}' has {c.Runs.Count} of the {figures.RunsAsked} runs: the others have no translation in one of the two.");
        if (comparisons.Any(c => c.Runs.Any(r => r.UntranslatedFirst + r.UntranslatedSecond > 0)))
            notes.Add("Some segments weren't translated: the figures leave out the terms in them.");
        if (conditions.Select(c => c.Name).Where(n => !comparisons.Any(c => c.Baseline == n || c.Condition == n)).ToList() is { Count: > 0 } alone)
            notes.Add($"Not compared with another condition: {string.Join(", ", alone.Select(n => $"'{n}'"))}.");
        if (files.SelectMany(f => f.Models.Keys).Distinct().Count() > 1)
            notes.Add("The service returned more than one model name, so the model may have changed during the run.");
        if (conditions.Any(c => c.Prompt is null))
            notes.Add("A prompt that isn't in this version's own wording is left out, as it can't be told what else is in it.");
        if (!WordForms.Recognised(Code(Text("sourceLanguage"))))
            notes.Add("Inflected terms aren't recognised in the source language, so entries and places can be missing.");
        if (!WordForms.Recognised(Code(Text("targetLanguage"))))
            notes.Add("Inflected terms aren't recognised in the target language: a correct term in another form counts as not used, so the shares can be too low.");
        if (new[] { figures.Source, figures.Comparisons[0].Reference?.Path }.Any(p => p is not null && Path.GetExtension(p).Equals(".sdlproj", StringComparison.OrdinalIgnoreCase)))
            notes.Add("A Studio project's checksum is that of its project file, not of its documents.");

        return new PackedRun(name)
        {
            Lab = Text("lab") is { } lab && Version().IsMatch(lab) ? lab : null, LabCommit = Hex(Text("labCommit"), 40), VocabulaCommit = Hex(Text("vocabulaCommit"), 40),
            Started = record["started"]?.GetValue<DateTime>(), Finished = record["finished"]?.GetValue<DateTime>(), State = state,
            Provider = names.Provider, Address = names.Address, Model = names.Asked, ModelRenamed = names.Renamed,
            Temperature = record["temperature"]?.GetValue<double>(), Seed = record["seed"]?.GetValue<int>(), BatchSize = Number("batchSize"), Runs = figures.RunsAsked,
            InstructionsLength = instructions?.Length ?? 0, Instructions = includeInstructions ? instructions : null,
            SourceLanguage = source, TargetLanguage = target, Segments = Number("segments"), SegmentsWithTerms = Number("segmentsWithTerms"),
            SourceSha256 = Hex(Text("sourceSha256"), 64), TermbaseSha256 = Hex(Text("termbaseSha256"), 64), CleanedSha256 = Hex(cleaned, 64),
            ReferenceSha256 = figures.Comparisons.Select(c => c.Reference?.Path).FirstOrDefault(p => p is not null) is { } reference ? TranslationRun.Sha256(reference) : null,
            Conditions = conditions, Files = files, Comparisons = comparisons, Notes = notes,
        };
    }

    private static bool Same(string sha, string? recorded) => string.Equals(sha, recorded, StringComparison.OrdinalIgnoreCase);

    /// <summary>The model's names to publish for a run, or what to ask when they can't be published unseen, and the provider and kind of address that decides it.</summary>
    private sealed record ModelNames(string Provider, string Address, string Name, string Asked, bool Renamed, bool OwnAddress, Regex? Standard, string? Question)
    {
        public static ModelNames Of(JsonObject record, string folder, string? given)
        {
            var provider = Providers.Parse(record["provider"]?.GetValue<string>() ?? "") is { } p ? Providers.Name(p) : throw RunsCheck.Lost(folder, "provider");
            var name = record["model"]?.GetValue<string>() ?? throw RunsCheck.Lost(folder, "model");
            if (!Uri.TryCreate(record["address"]?.GetValue<string>(), UriKind.Absolute, out var uri)) throw RunsCheck.Lost(folder, "address");
            // The address decides, as every provider can be used with another one.
            var standard = uri == OpenAiClient.DefaultAddress ? OpenAiModel() : uri == AnthropicClient.DefaultAddress ? AnthropicModel() : null;
            var address = standard is not null ? uri.ToString() : uri.IsLoopback ? ThisComputer : AnotherServer;
            var known = standard?.IsMatch(name) == true;
            var question = given is not null || known ? null
                : $"the model is '{name}', {(standard is not null ? "which isn't one of the service's standard models" : uri.IsLoopback ? "on this computer" : "on a server of its own")}.";
            return new(provider, address, name, given ?? name, given is not null && given != name, standard is not null, standard, question);
        }

        public string Returned(string name) => name == Name ? Asked : Standard?.IsMatch(name) == true ? name : AnotherName;
    }

    [GeneratedRegex(@"^(gpt-|chatgpt-|o\d)[A-Za-z0-9.\-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex OpenAiModel();

    [GeneratedRegex(@"^claude-[A-Za-z0-9.\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex AnthropicModel();

    [GeneratedRegex(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex Version();

    [GeneratedRegex(@"^fp_[0-9a-f]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Fingerprint();

    /// <summary>A checksum or commit of this length; null for anything else.</summary>
    private static string? Hex(string? text, int length) => text?.Length == length && text.All(char.IsAsciiHexDigit) ? text.ToLowerInvariant() : null;

    /// <summary>The code in the record's "English (EN-GB)".</summary>
    private static string Code(string? language) => language?.LastIndexOf('(') is { } i and >= 0 ? language[(i + 1)..].TrimEnd(')').Trim() : "";

    /// <summary>A language's standard name from its code, as the termbase's own name for it can be anything: English (United Kingdom).</summary>
    private static string Language(string? recorded) =>
        Code(recorded) is { Length: > 0 } code && DocumentCheck.CultureOf(code) is { } c && Known(c) ? c.EnglishName : UnknownLanguage;

    /// <summary>Whether Windows knows the culture itself, and doesn't only repeat a well-formed code that a person made up.</summary>
    private static bool Known(CultureInfo culture) => culture.Name.Length > 0 && !culture.CultureTypes.HasFlag(CultureTypes.UserCustomCulture)
        && !culture.EnglishName.Contains("Unknown", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<PackedCondition> Conditions(JsonObject record, string source, string target)
    {
        var (from, to) = (record["sourceLanguage"]?.GetValue<string>() ?? "", record["targetLanguage"]?.GetValue<string>() ?? "");
        var instructions = record["instructions"]?.GetValue<string>();
        // A record without them is from before the conditions had names (#91).
        var recorded = record["conditions"] is JsonArray list
            ? list.OfType<JsonObject>().Select(c => (Name: c["name"]?.GetValue<string>() ?? "", Prompt: c["systemPrompt"]?.GetValue<string>(), Record: c)).ToList()
            : Condition.Default.Select(c => (c.Name, Prompt: record[c == Condition.With ? "systemPromptWith" : "systemPromptWithout"]?.GetValue<string>(), Record: new JsonObject())).ToList();
        foreach (var (name, prompt, c) in recorded)
        {
            var condition = Condition.Named([name])[0];
            var examples = c["examples"] is JsonObject e ? new InflectionExamples("", e["count"]?.GetValue<int>() ?? 0, e["text"]?.GetValue<string>() ?? "") : null;
            // Made again and compared: what goes in is the Lab's own text, never the recorded one.
            var own = prompt is not null && prompt.ReplaceLineEndings("\n") == Prompt.System(from, to, condition, instructions, examples).ReplaceLineEndings("\n")
                ? Prompt.System(source, target, condition, string.IsNullOrWhiteSpace(instructions) ? null : InstructionsLeftOut,
                    examples is null ? null : examples with { Text = ExamplesLeftOut }).ReplaceLineEndings("\n")
                : null;
            yield return new PackedCondition(condition.Name, condition.ComparedWith, own, Counts(c));
        }
    }

    /// <summary>The numbers in a condition's record, by name: how many entries, and never which.</summary>
    private static List<(string, long)> Counts(JsonObject condition)
    {
        var counts = new List<(string, long)>();
        void Add(string part, params (string Field, string Name)[] fields)
        {
            if (condition[part] is not JsonObject o) return;
            foreach (var (field, name) in fields)
                if (o[field] is JsonArray list) counts.Add((name, list.Count));
                else if (o[field] is JsonValue v && v.TryGetValue<long>(out var n)) counts.Add((name, n));
        }
        Add("drawn", ("seed", "Seed of the draw"), ("needed", "Unrelated entries needed"), ("missing", "Of those, missing"), ("segmentsShort", "Segments with too few"));
        Add("whole", ("entries", "Entries sent with each request"), ("inText", "Of those, in the text"));
        Add("wrong", ("seed", "Seed of the draw"), ("share", "Share of wrong entries in per cent"), ("inText", "Entries in the text"), ("wrong", "Wrong entries in each run"), ("missing", "Fewer than the share asks for by"));
        Add("forbidden", ("inText", "Entries in the text"), ("inTextPlaces", "Places of those"), ("entries", "Entries with a forbidden term"), ("places", "Places of those with a forbidden term"));
        Add("definitions", ("inText", "Entries in the text"), ("inTextPlaces", "Places of those"), ("withDefinition", "Entries with a definition"), ("withNotes", "Entries with notes"),
            ("withEither", "Entries with either"), ("places", "Places of those with either"), ("sharingSource", "Entries that share a source term"), ("characters", "Characters the texts add to a run"));
        Add("examples", ("count", "Examples sent"));
        if (condition["examples"]?["text"]?.GetValue<string>() is { } text) counts.Add(("Characters of the examples", text.Length));
        Add("cleaned", ("inText", "Entries in the text"), ("changed", "Changed in the cleaned termbase"), ("onlyOriginal", "Only in the original termbase"), ("onlyCleaned", "Only in the cleaned termbase"));
        return counts;
    }

    private static PackedFile File(string folder, JsonObject f, ModelNames names)
    {
        int Number(string field) => f[field]?.GetValue<int>() ?? 0;
        IEnumerable<string> List(string field) => (f[field]?.AsArray() ?? []).Select(x => x!.GetValue<string>());
        var condition = Condition.Named([f["condition"]?.GetValue<string>() ?? throw RunsCheck.Lost(folder, "files")])[0].Name;
        var run = Number("run");
        var path = Path.Combine(folder, TranslationRun.FileName(run, condition));
        return new PackedFile(run, condition, Number("translated"), Number("failed"), Number("requests"), f["inputTokens"]?.GetValue<long>() ?? 0,
            f["outputTokens"]?.GetValue<long>() ?? 0, f["seconds"]?.GetValue<double>() ?? 0, f["sentAgain"]?.AsArray().Count,
            (f["modelsReturned"]?.AsObject() ?? []).GroupBy(m => names.Returned(m.Key)).ToDictionary(g => g.Key, g => g.Sum(m => m.Value!.GetValue<int>())),
            List("stopReasons").Select(x => Stops.Contains(x) ? x : "other").Distinct().ToList(),
            names.OwnAddress ? List("fingerprints").Where(x => Fingerprint().IsMatch(x)).ToList() : [],
            global::System.IO.File.Exists(path) ? TranslationRun.Sha256(path) : null);
    }

    private static PackedComparison Compared(RunsComparison c)
    {
        var figures = new List<PackedFigure>();
        var tests = new List<PackedTest>();
        void Add(string group, string name, string unit, params (string Of, Spread? Value)[] values) =>
            figures.Add(new PackedFigure(group, name, unit, values.Where(v => v.Value is not null).Select(v => (v.Of, v.Value!)).ToList()));
        void Over(string group, FigureAcrossRuns f, string? name = null) => Add(group, name ?? f.Name, Share, (OfBaseline, f.First), (OfCondition, f.Second), (OfChange, f.Change));
        void Test(string group, string measure, EntryEffect e) => tests.Add(new PackedTest(group, measure, e.Pairs, e.Change, e.Interval, e.P, e.Comparisons, e.CorrectedP,
            e.Entries.Select(x => new PackedEntry(x.Entry, x.Pairs, x.Net, e.Part(x))).ToList()));

        foreach (var f in c.Figures) Over(AllEntries, f);
        Test(AllEntries, "Preferred term", c.ByEntry);
        // A mean over the comparisons, without a range.
        Spread? Mean(Variation v, double? share) => share is { } x ? new Spread(v.Comparisons, x, x, x, null) : null;
        foreach (var (name, of) in new (string, Func<Variation, double?>)[] { ("Segments whose text differs", v => v.Text), ("Pairs whose term outcome differs", v => v.Terms) })
            Add("Run to run", name, Share, (OfBaseline, Mean(c.WithinBaseline, of(c.WithinBaseline))), (OfCondition, Mean(c.WithinCondition, of(c.WithinCondition))), (OfBetween, Mean(c.Between, of(c.Between))));
        foreach (var f in c.Added.Figures)
            Add("Preferred terms the source doesn't have", f.Name, Places, (OfBaseline, f.First), (OfCondition, f.Second), (OfChange, f.Change));
        if (c.Unrelated is { } unrelated)
        {
            Add("Unrelated entries", "Sent", Places, (unrelated.Condition == c.Condition ? OfCondition : OfBaseline, unrelated.Sent));
            Add("Unrelated entries", "Preferred term used", Places, (OfBaseline, unrelated.First), (OfCondition, unrelated.Second));
        }
        if (c.Wrong is { } wrong)
        {
            Over("Wrong entries", wrong.Right, "The entry's own preferred term");
            Over("Wrong entries", wrong.Wrong, "The wrong term that was sent");
            Over("Entries that aren't wrong", wrong.Others, "Preferred term");
        }
        if (c.Forbidden is { } forbidden)
        {
            Over("Entries with a forbidden term", forbidden.Forbidden);
            Over("Entries with a forbidden term", forbidden.Preferred);
            Test("Entries with a forbidden term", "Forbidden term", forbidden.ByEntry);
        }
        if (c.Definitions is { } definitions)
        {
            Over("Entries with a definition or a note", definitions.Preferred);
            Test("Entries with a definition or a note", "Preferred term", definitions.ByEntry);
        }
        if (c.Inflection is { Counted: true } inflection)
        {
            Over("Places where both have the preferred term", inflection.OtherForm);
            Test("Places where both have the preferred term", "Preferred term in another form", inflection.ByEntry);
        }
        if (c.Repair is { } repair)
        {
            string Of(RepairSide s) => s.Condition == c.Condition ? OfCondition : OfBaseline;
            const string Group = "Against the translation that was corrected";
            Add(Group, "Segments sent again", SegmentCount, (repair.Condition == c.Condition ? OfCondition : OfBaseline, repair.Sent));
            void Sides(string name, string unit, Func<RepairSide, Spread?> value) => Add(Group, name, unit, repair.Sides.Select(s => (Of(s), value(s))).ToArray());
            Sides("Preferred term gained", Places, s => s.Gained);
            Sides("Preferred term still missing", Places, s => s.Still);
            Sides("Preferred term lost", Places, s => s.Lost);
            Sides("Segments whose text differs", SegmentCount, s => s.Changed);
            Sides("Likeness of the segments sent again", Likeness, s => s.Likeness);
        }
        if (c.Cleaned is { } cleaned)
        {
            Over("Entries that differ between the termbases", cleaned.Preferred);
            Test("Entries that differ between the termbases", "Preferred term", cleaned.ByEntry);
            foreach (var f in cleaned.Original) Over("All entries, against the original termbase", f);
            Over("Entries that differ, against the original termbase", cleaned.PreferredInOriginal);
        }
        if (c.Reference is { } beside)
        {
            Spread? One(double? value) => value is { } x ? new Spread(beside.Runs, x, x, x, null) : null;
            foreach (var f in beside.Figures) Add("Beside the reference", f.Name, Share, (OfBaseline, f.First), (OfCondition, f.Second), (OfReference, One(f.Reference)));
            foreach (var f in beside.Added) Add("Beside the reference, preferred terms the source doesn't have", f.Name, Places, (OfBaseline, f.First), (OfCondition, f.Second), (OfReference, One(f.Reference)));
        }
        return new PackedComparison(c.Baseline, c.Condition, c.Cleaned is not null, c.Runs, figures, tests);
    }

    /// <summary>The reviews by the pair of conditions they compare and their languages, as one figure over several of those would be of neither.</summary>
    private static List<PackedReview> Reviews(IReadOnlyList<string> folders, IReadOnlyList<PackedRun> runs, IReadOnlyList<string> workbooks)
    {
        if (workbooks.Count == 0) return [];
        var paths = workbooks.Select(Path.GetFullPath).ToList();
        if (paths.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new CheckException($"{twice.Key} is given twice: give each workbook once.");
        var masks = new Masks();
        var books = paths.Select(p =>
        {
            var name = Path.GetFileName(p);
            if (global::System.IO.File.Exists(p) && !ReviewSummary.IsComparison(p))
                throw new CheckException($"{name} isn't a blind comparison workbook: give the .xlsx files compare_translations wrote for the runs, filled in.");
            var review = CompareReview.Run(p);
            var place = Locate(folders, runs, review) ?? throw new CheckException($"{name} isn't a review of one of the runs in this pack: it compares {review.First.File} and {review.Second.File}.  Give its run too, or leave it out.");
            return (Path: p, Review: review, Place: place);
        }).ToList();
        return books.GroupBy(b => (b.Place.Baseline, b.Place.Condition, runs[b.Place.Set].SourceLanguage, runs[b.Place.Set].TargetLanguage)).Select(g => Reviewed(g.ToList(), runs, masks)).ToList();
    }

    /// <summary>The run set, by its index, the run and the two conditions a workbook is of.</summary>
    private sealed record Place(int Set, int Run, string Baseline, string Condition)
    {
        public string Name(IReadOnlyList<PackedRun> runs) => $"{runs[Set].Name}, run {Run}";
    }

    /// <summary>Where a review belongs, by the two files it names: in a run's folder, or in one of the same name when the folder has moved.</summary>
    private static Place? Locate(IReadOnlyList<string> folders, IReadOnlyList<PackedRun> runs, CompareReviewResult review)
    {
        static string FolderOf(string file) => Path.TrimEndingDirectorySeparator(Path.GetDirectoryName(Path.GetFullPath(file)) ?? "");
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        if (review.First.File.Length == 0 || review.Second.File.Length == 0) return null;
        var (one, other) = (FolderOf(review.First.File), FolderOf(review.Second.File));
        if (!Same(one, other)) return null;
        var set = folders.ToList().FindIndex(f => Same(f, one));
        if (set < 0) set = folders.ToList().FindIndex(f => Same(Path.GetFileName(f), Path.GetFileName(one)));
        if (set < 0) return null;
        PackedFile? File(string path) => runs[set].Files.FirstOrDefault(f => Same(TranslationRun.FileName(f.Run, f.Condition), Path.GetFileName(path)));
        return (File(review.First.File), File(review.Second.File)) is ({ } first, { } second) && first.Run == second.Run ? new Place(set, first.Run, first.Condition, second.Condition) : null;
    }

    private static PackedReview Reviewed(IReadOnlyList<(string Path, CompareReviewResult Review, Place Place)> books, IReadOnlyList<PackedRun> runs, Masks masks)
    {
        var r = CombinedReview.Run(books.Select(b => b.Path).ToList());
        // The combined review names its rows by its own texts and by the reviewers' files.  A row that isn't here would be
        // a mistake, and stops the pack.
        var names = new Dictionary<string, string>(StringComparer.Ordinal) { ["Overall"] = "Overall" };
        var comparisons = new List<PackedReviewed>();
        var errors = new List<PackedErrors>();
        foreach (var text in r.Texts)
        {
            var sets = new List<string>();
            foreach (var run in text.Runs)
            {
                var mine = run.Reviewers.Select(v => books.First(b => b.Path == v || Path.GetFileName(b.Path) == v)).ToList();
                var name = mine[0].Place.Name(runs);
                sets.Add(runs[mine[0].Place.Set].Name);
                if (text.Runs.Count > 1) names[run.Name] = name;
                comparisons.Add(new PackedReviewed(name, run.Reviewers.Count, run.Segments, run.Scored));
                for (var i = 0; i < mine.Count; i++)
                {
                    names[$"{run.Name}, {run.Reviewers[i]}"] = $"{name}, {Reviewer(i)}";
                    foreach (var (of, side) in new[] { (OfBaseline, mine[i].Review.First), (OfCondition, mine[i].Review.Second) })
                        errors.AddRange(side.Counts.Select(c => new PackedErrors(name, Reviewer(i), of, masks.Category(c.Category), masks.Severity(c.Severity), c.Findings, c.Penalty)));
                }
            }
            // A text with one run has that run's name, so its reviewers' rows are under it.
            names[text.Name] = text.Runs.Count == 1 ? comparisons[^1].Name : $"{string.Join(" and ", sets.Distinct())}, all runs reviewed";
        }
        var agreements = r.Texts.SelectMany(t => t.Runs).SelectMany(run => r.Agreements.Where(a => a.Comparison == run.Name).Select(a => a with
        {
            Comparison = names[$"{run.Name}, {a.First}"][..names[$"{run.Name}, {a.First}"].LastIndexOf(", ", StringComparison.Ordinal)],
            First = Reviewer(run.Reviewers.ToList().IndexOf(a.First)), Second = Reviewer(run.Reviewers.ToList().IndexOf(a.Second)),
        })).ToList();

        // With several termbases, an entry's number needs the run sets whose termbase it is in.
        var several = books.Select(b => b.Review.Termbase).Distinct().Count() > 1;
        string Entry(ReviewedEntry e) => $"Entry {e.Number!.Value.ToString(CultureInfo.InvariantCulture)}"
            + (several ? $" ({string.Join(" and ", books.Where(b => b.Review.Termbase == e.Termbase).Select(b => b.Place.Set).Distinct().Order().Select(set => runs[set].Name))})" : "");
        var without = r.ByEntry.Select(f => (names[f.Name], (IReadOnlyList<PackedWithout>)f.Figure.Named().Where(e => e.Entry.Number is not null)
            .Select(e => new PackedWithout(Entry(e.Entry), e.Segments, e.Mean, e.Interval, e.AsFar)).ToList())).Where(f => f.Item2.Count > 0).ToList();
        var head = books[0].Place;
        return new PackedReview(head.Baseline, head.Condition, runs[head.Set].SourceLanguage, runs[head.Set].TargetLanguage, comparisons,
            r.Figures.Select(f => new PackedPenalty(names[f.Name], f.All, f.WithoutTerminology)).ToList(), agreements, errors, without,
            r.EntryNotes.Count > 0, r.Severities.Select(s => (masks.Severity(s.Name), s.Weight)).ToList());
    }

    private static string Reviewer(int index) => $"Reviewer {(index + 1).ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The names for the categories and severities a person added to a workbook, the same in the whole pack; the Lab's own keep theirs.</summary>
    private sealed class Masks
    {
        private readonly List<string> _categories = [], _severities = [];

        public string Category(string name) => CompareWorkbook.Categories.Contains(name) ? name : Own("Own category", name, _categories);

        public string Severity(string name) => ReviewWorkbook.Severities.Any(s => s.Name == name) ? name : Own("Own severity", name, _severities);

        private static string Own(string what, string name, List<string> known)
        {
            if (!known.Contains(name)) known.Add(name);
            return $"{what} {(known.IndexOf(name) + 1).ToString(CultureInfo.InvariantCulture)}";
        }
    }
}
