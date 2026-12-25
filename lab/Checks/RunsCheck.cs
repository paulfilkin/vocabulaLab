using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Terminology.Extraction;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// One run's pair of files compared (<see cref="CompareCheck"/>, without the termbase first): its segments, those
/// untranslated in each file, the terminology effect, and the segment and entry pairs that gained or lost the preferred
/// term with the termbase.
/// </summary>
public sealed record RunFigures(int Run, int Segments, int UntranslatedWithout, int UntranslatedWith, TermEffect Effect, int Gained, int Lost)
{
    /// <summary>The exact sign test on the pairs that gained and lost the preferred term (McNemar's test, exact); null when none did.</summary>
    public double? P => CompareReview.SignTest(Gained, Lost);
}

/// <summary>A rate over the runs, 0 to 1: without the termbase, with it, and the change; each null when no run has it.</summary>
public sealed record FigureAcrossRuns(string Name, Spread? Without, Spread? With, Spread? Change);

/// <summary>
/// How much translations of the same text differ, averaged over the comparisons made: the share of segments whose text
/// differs, and the share of segment and entry pairs whose term outcome differs.  Null when there is nothing to compare.
/// </summary>
public sealed record Variation(int Comparisons, double? Text, double? Terms);

/// <summary>
/// All the runs of a translation run (<see cref="TranslationRun"/>), each compared and taken together, the change by
/// entry with the runs added together and, when one was given, a person's translation beside them.
/// </summary>
public sealed record RunsResult(
    string Folder,
    string Provider,
    string Model,
    string Source,
    string Termbase,
    string SourceLanguage,
    string TargetLanguage,
    int RunsAsked,
    IReadOnlyList<RunFigures> Runs,
    IReadOnlyList<FigureAcrossRuns> Figures,
    EntryEffect ByEntry,
    Variation WithoutToWithout,
    Variation WithToWith,
    Variation Between,
    IReadOnlyDictionary<string, IReadOnlyList<string>> ModelsReturned,
    IReadOnlyList<string> Warnings)
{
    /// <summary>The runs beside a person's translation; null when no reference was given.</summary>
    public BesideReference? Reference { get; init; }

    /// <summary>The runs whose share with the preferred term was higher, lower and the same with the termbase.</summary>
    public (int Higher, int Lower, int Same) Direction
    {
        get
        {
            var changes = Runs.Select(r => r.Effect.Second.Preferred - r.Effect.First.Preferred).OfType<double>().ToList();
            return (changes.Count(c => c > 0), changes.Count(c => c < 0), changes.Count(c => c == 0));
        }
    }
}

/// <summary>
/// The figures across the runs <c>run_translations</c> made (#52): each run's two files compared against the termbase,
/// the figures over the runs, and how much runs of one condition differ from each other beside how much the conditions
/// differ, so the termbase's effect can be told from the model's own variation.
/// </summary>
public static class RunsCheck
{
    public static RunsResult Run(string folder, string? termbasePath = null, string? referencePath = null, CancellationToken cancel = default)
    {
        var record = Read(folder);
        string Text(string name) => record[name]?.GetValue<string>() ?? throw Lost(folder, name);
        var termbase = string.IsNullOrWhiteSpace(termbasePath) ? Text("termbase") : termbasePath.Trim();
        if (!File.Exists(termbase))
            throw new CheckException($"There is no termbase at {termbase}, where the run had it.  Give its path now.");
        var (source, target) = (IndexName(Text("sourceLanguage")), IndexName(Text("targetLanguage")));
        var asked = record["runs"]?.GetValue<int>() ?? throw Lost(folder, "runs");

        var warnings = new List<string>();
        Unfinished(folder, record, warnings);
        if (!string.Equals(TranslationRun.Sha256(termbase), record["termbaseSha256"]?.GetValue<string>(), StringComparison.OrdinalIgnoreCase))
            warnings.Add("The termbase has changed since the translations were made: the figures are against the termbase as it is now, not the terms the model was given.");

        var models = Models(record, warnings);

        var reference = ReferenceTranslation.At(referencePath, termbase, source, target);
        var compared = new List<(int Run, CompareResult Result)>();
        foreach (var (run, first, second) in Whole(folder, record, asked, warnings))
        {
            cancel.ThrowIfCancellationRequested();
            compared.Add((run, CompareCheck.Run(first, second, termbase, source, target, TranslationRun.Without, TranslationRun.With, reference, cancel)));
        }
        if (compared.Count == 0)
            throw new CheckException($"No run in {folder} has both of its files translated, so there is nothing to compare.  {string.Join("  ", warnings)}");

        var runs = compared.Select(c =>
        {
            var both = c.Result.Findings.Where(f => f.First.Outcome is not null && f.Second.Outcome is not null).ToList();
            return new RunFigures(c.Run, c.Result.Pairs.Count,
                c.Result.Pairs.Count(p => string.IsNullOrWhiteSpace(p.FirstTarget)), c.Result.Pairs.Count(p => string.IsNullOrWhiteSpace(p.SecondTarget)),
                c.Result.Effect, both.Count(f => f.First.Rank < 3 && f.Second.Rank == 3), both.Count(f => f.First.Rank == 3 && f.Second.Rank < 3));
        }).ToList();
        foreach (var r in runs.Where(r => r.UntranslatedWithout + r.UntranslatedWith > 0))
            warnings.Add($"Run {r.Run} has untranslated segments (without the termbase {r.UntranslatedWithout}, with it {r.UntranslatedWith}, of {r.Segments}): its figures leave out the terms in them.");

        FigureAcrossRuns Figure(string name, Func<SideRates, double?> rate) => new(name,
            Spread.Of(runs.Select(r => rate(r.Effect.First))), Spread.Of(runs.Select(r => rate(r.Effect.Second))),
            Spread.Of(runs.Select(r => rate(r.Effect.Second) - rate(r.Effect.First))));
        var figures = SideRates.All.Select(s => Figure(s.Name, s.Rate)).ToList();
        var results = compared.Select(c => c.Result).ToList();

        var without = compared.Select(c => Version.Of(c.Result, first: true)).ToList();
        var with = compared.Select(c => Version.Of(c.Result, first: false)).ToList();
        return new RunsResult(folder, Text("provider"), Text("model"), Text("source"), termbase, compared[0].Result.SourceLanguage,
            compared[0].Result.TargetLanguage, asked, runs, figures, EntryEffect.Of(results), Within(without), Within(with),
            Differences(without.Zip(with)), models.ToDictionary(m => m.Key, m => (IReadOnlyList<string>)m.Value), warnings)
        {
            Reference = BesideReference.Of(results),
        };
    }

    /// <summary>A warning when the run's record isn't of a finished run.</summary>
    private static void Unfinished(string folder, JsonNode record, List<string> warnings)
    {
        var state = record["state"]?.GetValue<string>() ?? throw Lost(folder, "state");
        if (state != "done")
            warnings.Add($"The run isn't finished ({(state == "running" ? "still running, or stopped with the server" : state)}): only the runs with both files are counted.");
    }

    /// <summary>The model names the responses gave, each with the files it was given for; a warning when there is more than one.</summary>
    private static SortedDictionary<string, List<string>> Models(JsonNode record, List<string> warnings)
    {
        var models = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var f in record["files"]?.AsArray() ?? [])
        {
            if (f?["file"]?.GetValue<string>() is not { } name) continue;
            foreach (var (model, _) in f["modelsReturned"]?.AsObject() ?? [])
            {
                if (!models.TryGetValue(model, out var files)) models[model] = files = [];
                files.Add(name);
            }
        }
        if (models.Count > 1)
            warnings.Add($"The service returned more than one model name, so the model may have changed during the experiment: {string.Join("; ", models.Select(m => $"{m.Key} ({string.Join(", ", m.Value)})"))}.");
        return models;
    }

    /// <summary>
    /// A run's pairs of files, for another check: its name, the locales of its files (the record has the termbase's,
    /// which can be another region), and as warnings an unfinished run, a changed model and the runs left out.
    /// </summary>
    internal sealed record RunPairs(string Name, IReadOnlyList<ScoreCheck.Input> Pairs, string SourceLocale, string TargetLocale, string FirstLabel, string SecondLabel, IReadOnlyList<string> Warnings);

    internal static RunPairs Files(string folder)
    {
        var record = Read(folder);
        var warnings = new List<string>();
        Unfinished(folder, record, warnings);
        Models(record, warnings);
        var pairs = Whole(folder, record, record["runs"]?.GetValue<int>() ?? throw Lost(folder, "runs"), warnings).Select(p => new ScoreCheck.Input($"Run {p.Run}", p.First, p.Second)).ToList();
        if (pairs.Count == 0) throw new CheckException($"No run in {folder} has both of its files translated, so there is nothing to score.  {string.Join("  ", warnings)}");
        if (TmxReader.Languages(pairs[0].First) is not [var source, var target, ..])
            throw new CheckException($"{pairs[0].First} has no translation: use the run's files as run_translations wrote them.");
        return new RunPairs(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), pairs, source, target, TranslationRun.Without, TranslationRun.With, warnings);
    }

    /// <summary>The runs with both files finished and translated, by their paths; a warning for each one that isn't.</summary>
    private static List<(int Run, string First, string Second)> Whole(string folder, JsonNode record, int asked, List<string> warnings)
    {
        var translated = (record["files"]?.AsArray() ?? []).Where(f => f?["file"] is not null)
            .ToDictionary(f => f!["file"]!.GetValue<string>(), f => f!["translated"]?.GetValue<int>() ?? 0, StringComparer.OrdinalIgnoreCase);
        var whole = new List<(int, string, string)>();
        for (var run = 1; run <= asked; run++)
        {
            var names = new[] { TranslationRun.FileName(run, withTermbase: false), TranslationRun.FileName(run, withTermbase: true) };
            var missing = names.Where(n => !translated.ContainsKey(n) || !File.Exists(Path.Combine(folder, n))).ToList();
            // A file whose every segment failed has nothing to check; the other runs still count.
            var none = names.Except(missing).Where(n => translated[n] == 0).ToList();
            if (missing.Count > 0) warnings.Add($"Run {run} is left out: there is no {string.Join(" or ", missing)}.");
            else if (none.Count > 0) warnings.Add($"Run {run} is left out: no segment was translated in {string.Join(" or ", none)}.");
            else whole.Add((run, Path.Combine(folder, names[0]), Path.Combine(folder, names[1])));
        }
        return whole;
    }

    /// <summary>One translation: each segment's text and each segment and entry's term outcome, by where the segment is.  Untranslated segments aren't in it.</summary>
    private sealed record Version(Dictionary<string, string> Texts, Dictionary<(string, int), (int Rank, bool Forbidden)> Terms)
    {
        public static Version Of(CompareResult r, bool first) => new(
            r.Pairs.Where(p => !string.IsNullOrWhiteSpace(first ? p.FirstTarget : p.SecondTarget))
                .ToDictionary(p => p.FirstLocation, p => (first ? p.FirstTarget : p.SecondTarget)!, StringComparer.Ordinal),
            r.Findings.Select(f => (f, Side: first ? f.First : f.Second)).Where(x => x.Side.Outcome is not null)
                .ToDictionary(x => (x.f.FirstLocation, x.f.Entry), x => (x.Side.Rank, x.Side.Forbidden.Count > 0)));
    }

    /// <summary>Every two runs of one condition.</summary>
    private static Variation Within(List<Version> runs) =>
        Differences(runs.SelectMany((a, i) => runs.Skip(i + 1).Select(b => (a, b))));

    private static Variation Differences(IEnumerable<(Version A, Version B)> pairs)
    {
        var list = pairs.ToList();
        static double? Share<TKey, TValue>(Dictionary<TKey, TValue> a, Dictionary<TKey, TValue> b) where TKey : notnull
        {
            var common = a.Keys.Where(b.ContainsKey).ToList();
            return common.Count == 0 ? null : (double)common.Count(k => !EqualityComparer<TValue>.Default.Equals(a[k], b[k])) / common.Count;
        }
        return new Variation(list.Count, Spread.Of(list.Select(p => Share(p.A.Texts, p.B.Texts)))?.Mean, Spread.Of(list.Select(p => Share(p.A.Terms, p.B.Terms)))?.Mean);
    }

    private static JsonNode Read(string folder)
    {
        var path = Path.Combine(folder, TranslationRun.RecordName);
        if (!File.Exists(path)) throw new CheckException($"There is no {TranslationRun.RecordName} in {folder}: give the ID or the folder of a run that run_translations made.");
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonNode.Parse(stream) as JsonObject ?? throw new JsonException();
        }
        catch (JsonException) { throw new CheckException($"{path} can't be read as a run's record."); }
    }

    /// <summary>A language's index name from the record's "English (EN-GB)".</summary>
    private static string IndexName(string language) => language.LastIndexOf(" (", StringComparison.Ordinal) is var i and > 0 ? language[..i] : language;

    private static CheckException Lost(string folder, string what) =>
        new($"The record in {folder} has lost its '{what}': use {TranslationRun.RecordName} as run_translations wrote it.");
}
