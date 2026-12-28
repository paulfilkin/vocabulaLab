using System.Text.Json;
using System.Text.Json.Nodes;
using Vocabula.Terminology.Extraction;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// One run's files of two conditions compared (<see cref="CompareCheck"/>, the baseline first): its segments, those
/// untranslated in each file, the terminology effect, and the segment and entry pairs that gained or lost the preferred
/// term against the baseline.
/// </summary>
public sealed record RunFigures(int Run, int Segments, int UntranslatedFirst, int UntranslatedSecond, TermEffect Effect)
{
    public int Gained => Effect.Gained;
    public int Lost => Effect.Lost;

    /// <summary>The exact sign test on the pairs that gained and lost the preferred term (McNemar's test, exact); null when none did.</summary>
    public double? P => CompareReview.SignTest(Gained, Lost);
}

/// <summary>A figure over the runs, such as a rate from 0 to 1: the baseline's, the other condition's, and the change; each null when no run has it.</summary>
public sealed record FigureAcrossRuns(string Name, Spread? First, Spread? Second, Spread? Change);

/// <summary>
/// How much translations of the same text differ, averaged over the comparisons made: the share of segments whose text
/// differs, and the share of segment and entry pairs whose term outcome differs.  Null when there is nothing to compare.
/// </summary>
public sealed record Variation(int Comparisons, double? Text, double? Terms);

/// <summary>
/// A condition against its baseline over the runs that have both: each run compared, the figures over them, the change by
/// entry with the runs added together, and how much two runs of the baseline, two of the condition, and the two
/// conditions in one run differ.
/// </summary>
public sealed record RunsComparison(
    string Baseline,
    string Condition,
    IReadOnlyList<RunFigures> Runs,
    IReadOnlyList<FigureAcrossRuns> Figures,
    EntryEffect ByEntry,
    Variation WithinBaseline,
    Variation WithinCondition,
    Variation Between)
{
    /// <summary>The runs beside a person's translation; null when no reference was given.</summary>
    public BesideReference? Reference { get; init; }

    /// <summary>The preferred terms used where the source doesn't have them (<see cref="AddedTerms"/>), over the runs.</summary>
    public required AddedOverRuns Added { get; init; }

    /// <summary>The unrelated terms used, when one of the two conditions was sent some; null otherwise.</summary>
    public UnrelatedUse? Unrelated { get; init; }

    /// <summary>What the wrong entries did, when one of the two conditions has some, those of the larger share when both have; null otherwise.</summary>
    public WrongUse? Wrong { get; init; }

    /// <summary>What leaving out the forbidden terms did, when one of the two conditions does; null otherwise.</summary>
    public ForbiddenUse? Forbidden { get; init; }

    /// <summary>What sending the definitions and notes did, when one of the two conditions was sent them; null otherwise.</summary>
    public DefinitionUse? Definitions { get; init; }

    /// <summary>What sending examples of inflected terms did, when one of the two conditions was sent some; null otherwise.</summary>
    public InflectionUse? Inflection { get; init; }

    /// <summary>What correcting the translation without the termbase did to it, when one of the two conditions does that; null otherwise.</summary>
    public RepairUse? Repair { get; init; }

    /// <summary>What sending a cleaned termbase's terms did, when one of the two conditions was sent them: the comparison is then checked against that termbase.  Null otherwise.</summary>
    public CleanedUse? Cleaned { get; init; }

    /// <summary>The runs whose share with the preferred term was higher, lower and the same in the condition as in its baseline.</summary>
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
/// A translation run (<see cref="TranslationRun"/>) with its conditions compared: one comparison for a run without and
/// with the termbase, more for one with more conditions, whose tests by entry are corrected for one another.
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
    IReadOnlyList<RunsComparison> Comparisons,
    IReadOnlyDictionary<string, IReadOnlyList<string>> ModelsReturned,
    IReadOnlyList<string> Warnings)
{
    /// <summary>The cleaned termbase, which the comparisons with <see cref="RunsComparison.Cleaned"/> are checked against; null when there is none of them.</summary>
    public string? CleanedTermbase { get; init; }
}

/// <summary>
/// The figures across the runs <c>run_translations</c> made (#52): each run's files of two conditions compared against
/// the termbase, the figures over the runs, and how much runs of one condition differ from each other beside how much the
/// conditions differ, so a condition's effect can be told from the model's own variation.  Each condition is compared
/// with the one its record names, or all of them with one baseline (#91).  A comparison with a condition that was sent the
/// terms of a cleaned termbase is checked against that one, and also against the original (<see cref="CleanedUse"/>).
/// </summary>
public static class RunsCheck
{
    public static RunsResult Run(string folder, string? termbasePath = null, string? referencePath = null, string? baseline = null, string? cleanedPath = null,
        CancellationToken cancel = default)
    {
        var record = Read(folder);
        string Text(string name) => record[name]?.GetValue<string>() ?? throw Lost(folder, name);
        var termbase = string.IsNullOrWhiteSpace(termbasePath) ? Text("termbase") : termbasePath.Trim();
        if (!File.Exists(termbase))
            throw new CheckException($"There is no termbase at {termbase}, where the run had it.  Give its path now.");
        var (source, target) = (IndexName(Text("sourceLanguage")), IndexName(Text("targetLanguage")));
        var asked = record["runs"]?.GetValue<int>() ?? throw Lost(folder, "runs");
        var second = SecondTermbase.Of(Condition.Cleaned.Name, Recorded(record, Condition.Cleaned.Name));
        if (Recorded(record, Condition.Cleaned.Name) is null && !string.IsNullOrWhiteSpace(cleanedPath))
            throw new CheckException($"The run in {folder} has no condition '{Condition.Cleaned.Name}', so it has no second termbase: leave cleanedTermbase out.");

        var warnings = new List<string>();
        Unfinished(folder, record, warnings);
        if (!string.Equals(TranslationRun.Sha256(termbase), record["termbaseSha256"]?.GetValue<string>(), StringComparison.OrdinalIgnoreCase))
            warnings.Add(second is null
                ? "The termbase has changed since the translations were made: the figures are against the termbase as it is now, not the terms the model was given."
                : Changed("original"));

        var models = Models(record, warnings);
        var pairs = Pairs(folder, record, baseline, warnings);

        // Only for a comparison that needs it, so a run whose cleaned termbase is gone can still be compared without it.
        if (!pairs.Any(p => p.Has(Condition.Cleaned.Name))) second = null;
        else if (second is null) throw Lost(folder, "cleaned");
        else
        {
            if (!string.IsNullOrWhiteSpace(cleanedPath)) second = second with { Termbase = cleanedPath.Trim() };
            if (!File.Exists(second.Termbase))
                throw new CheckException($"There is no termbase at {second.Termbase}, where the run had the cleaned one.  Give its path now (cleanedTermbase).");
            if (!string.Equals(TranslationRun.Sha256(second.Termbase), second.Sha256, StringComparison.OrdinalIgnoreCase)) warnings.Add(Changed("cleaned"));
        }

        var reference = ReferenceTranslation.At(referencePath, termbase, source, target);
        // The reference is checked against the termbase of the comparison it is beside.
        var ofCleaned = second is null ? null : ReferenceTranslation.At(referencePath, second.Termbase, second.SourceLanguage, second.TargetLanguage);
        var compared = new List<(Pair Pair, List<(int Run, CompareResult Result)> Results)>();
        var originals = new Dictionary<Pair, List<CompareResult>>();
        foreach (var pair in pairs)
        {
            var results = new List<(int, CompareResult)>();
            var against = new List<CompareResult>();
            var cleaned = pair.Has(Condition.Cleaned.Name) ? second : null;
            foreach (var (run, one, other) in Whole(folder, record, asked, pair, warnings))
            {
                cancel.ThrowIfCancellationRequested();
                CompareResult Against(string path, string from, string to, ReferenceTranslation? beside) =>
                    CompareCheck.Run(one, other, path, from, to, pair.Baseline, pair.Condition, beside, cancel);
                var original = Against(termbase, source, target, cleaned is null ? reference : null);
                results.Add((run, cleaned is null ? original : Against(cleaned.Termbase, cleaned.SourceLanguage, cleaned.TargetLanguage, ofCleaned)));
                against.Add(original);
            }
            if (results.Count > 0) compared.Add((pair, results));
            if (cleaned is not null) originals[pair] = against;
        }
        if (compared.Count == 0)
            throw new CheckException($"No run in {folder} has both of its files translated, so there is nothing to compare.  {string.Join("  ", warnings)}");

        // A draft is checked once for all the comparisons, and only when one of them has the condition that corrects it.
        var drafts = new Dictionary<string, AfterCheckResult>(StringComparer.Ordinal);
        AfterCheckResult Draft(string file) => drafts.TryGetValue(file, out var known) ? known
            : drafts[file] = AfterCheck.Run(Path.Combine(folder, file), termbase, source, target, cancel);
        var comparisons = compared.Select(c => Compared(c.Pair, c.Results, record, warnings) with
        {
            Repair = Repaired(c.Pair, c.Results, record, Draft),
            Cleaned = originals.TryGetValue(c.Pair, out var against) ? CleanedUse.Of(second!, c.Results.Select(r => r.Result).ToList(), against) : null,
        }).ToList();
        var corrected = Statistics.Holm(comparisons.Select(c => c.ByEntry.P).ToList());
        comparisons = comparisons.Select((c, i) => c with { ByEntry = c.ByEntry with { Comparisons = comparisons.Count, CorrectedP = corrected[i] } }).ToList();
        var any = compared[0].Results[0].Result;
        // First, as it is about every figure.
        warnings.InsertRange(0, any.FormWarnings);
        return new RunsResult(folder, Text("provider"), Text("model"), Text("source"), termbase, any.SourceLanguage, any.TargetLanguage, asked,
            comparisons, models.ToDictionary(m => m.Key, m => (IReadOnlyList<string>)m.Value), warnings)
        {
            CleanedTermbase = comparisons.Any(c => c.Cleaned is not null) ? second?.Termbase : null,
        };
    }

    /// <summary>The warning for one of a run's two termbases.</summary>
    private static string Changed(string which) =>
        $"The {which} termbase has changed since the translations were made: the figures against it are against the termbase as it is now, not the terms the model was given.";

    /// <summary>A condition to compare and its baseline, and whether there are others beside it, when a warning has to name them.</summary>
    private sealed record Pair(string Baseline, string Condition, bool Several)
    {
        public bool Has(string condition) => Baseline == condition || Condition == condition;

        public string Warning(string text) => Several ? $"'{Condition}' against '{Baseline}': {char.ToLowerInvariant(text[0])}{text[1..]}" : text;
    }

    /// <summary>
    /// The comparisons of a run: each condition with the one its record names, or every other condition with the
    /// baseline when one is asked for.  A warning for a condition whose partner the run doesn't have, and for those that
    /// aren't compared as both the termbase and the method differ (<see cref="SecondTermbase.Comparable"/>).
    /// </summary>
    private static List<Pair> Pairs(string folder, JsonNode record, string? baseline, List<string> warnings)
    {
        // A record without them is from before the conditions had names, and has the two every run had.
        var conditions = record["conditions"] is JsonArray list
            ? list.Select(c => (Name: c?["name"]?.GetValue<string>() ?? throw Lost(folder, "conditions"), ComparedWith: c!["comparedWith"]?.GetValue<string>())).ToList()
            : Condition.Default.Select(c => (c.Name, c.ComparedWith)).ToList();
        var names = string.Join(", ", conditions.Select(c => c.Name));
        if (conditions.Count < 2)
            throw new CheckException($"The run in {folder} has one condition only ({names}), so there is nothing to compare.{(names == Condition.Without.Name ? "  Its files are for plan_experiment." : "")}");

        var pairs = new List<(string Baseline, string Condition)>();
        if (!string.IsNullOrWhiteSpace(baseline))
        {
            var asked = conditions.Select(c => c.Name).FirstOrDefault(n => string.Equals(n, baseline.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new CheckException($"The run in {folder} has no condition '{baseline.Trim()}' to compare the others with.  It has: {names}.");
            var others = conditions.Select(c => c.Name).Where(n => n != asked)
                .ToLookup(n => asked == Condition.Cleaned.Name ? SecondTermbase.Comparable(n) : n != Condition.Cleaned.Name || SecondTermbase.Comparable(asked));
            if (others[false].Any())
                warnings.Add($"Not compared with '{asked}': {string.Join(", ", others[false].Select(n => $"'{n}'"))}.  Both the termbase and the method differ, so a difference couldn't be put down to either.  '{Condition.Cleaned.Name}' is compared only with '{Condition.With.Name}' and '{Condition.Without.Name}'.");
            if (!others[true].Any()) throw new CheckException($"The run in {folder} has nothing to compare with '{asked}'.  {warnings[^1]}");
            pairs.AddRange(others[true].Select(n => (asked, n)));
        }
        else
            foreach (var (name, partner) in conditions)
                if (partner is null) continue;
                else if (conditions.Any(c => c.Name == partner)) pairs.Add((partner, name));
                else warnings.Add($"'{name}' isn't compared: the run doesn't have '{partner}', which it is compared with.  Name another baseline to compare it.");
        if (pairs.Count == 0)
            throw new CheckException($"No condition of the run in {folder} has the one it is compared with beside it.  Name the baseline to compare the others with: {names}.");
        return pairs.Select(p => new Pair(p.Baseline, p.Condition, pairs.Count > 1)).ToList();
    }

    /// <summary>One comparison from its runs' results, with a warning for each run that has untranslated segments.</summary>
    private static RunsComparison Compared(Pair pair, List<(int Run, CompareResult Result)> compared, JsonNode record, List<string> warnings)
    {
        var runs = compared.Select(c => new RunFigures(c.Run, c.Result.Pairs.Count,
            c.Result.Pairs.Count(p => string.IsNullOrWhiteSpace(p.FirstTarget)), c.Result.Pairs.Count(p => string.IsNullOrWhiteSpace(p.SecondTarget)),
            c.Result.Effect)).ToList();
        var (one, other) = (pair.Baseline, pair.Condition) == (Condition.Without.Name, Condition.With.Name) ? ("without the termbase", "with it") : ($"'{pair.Baseline}'", $"'{pair.Condition}'");
        foreach (var r in runs.Where(r => r.UntranslatedFirst + r.UntranslatedSecond > 0))
            warnings.Add(pair.Warning($"Run {r.Run} has untranslated segments ({one} {r.UntranslatedFirst}, {other} {r.UntranslatedSecond}, of {r.Segments}): its figures leave out the terms in them."));

        var figures = Shares(runs.Select(r => r.Effect).ToList());
        var results = compared.Select(c => c.Result).ToList();
        // In a run, the entries of the smaller share are among those of the larger one.
        var wrong = new[] { pair.Condition, pair.Baseline }.Select(name => WrongEntries.Of(name, Recorded(record, name))).OfType<WrongEntries>().OrderByDescending(w => w.Share).ToList();

        var first = compared.Select(c => Version.Of(c.Result, first: true)).ToList();
        var second = compared.Select(c => Version.Of(c.Result, first: false)).ToList();
        return new RunsComparison(pair.Baseline, pair.Condition, runs, figures, EntryEffect.Of(results), Within(first), Within(second), Differences(first.Zip(second)))
        {
            Reference = BesideReference.Of(results),
            Added = AddedOverRuns.Of(results),
            Unrelated = new[] { pair.Condition, pair.Baseline }.Select(name => Drawn(record, name) is { } drawn ? UnrelatedUse.Of(name, drawn, results) : null).FirstOrDefault(u => u is not null),
            Wrong = wrong is [var most, ..] ? WrongUse.Of(most, compared, baseline: most.Condition == pair.Baseline) with { InBoth = wrong.Count > 1 } : null,
            Forbidden = new[] { pair.Condition, pair.Baseline }.Select(name => ForbiddenEntries.Of(name, Recorded(record, name))).FirstOrDefault(f => f is not null) is { } left ? ForbiddenUse.Of(left, results) : null,
            Definitions = new[] { pair.Condition, pair.Baseline }.Select(name => DescribedEntries.Of(name, Recorded(record, name))).FirstOrDefault(d => d is not null) is { } sent ? DefinitionUse.Of(sent, results, baseline: sent.Condition == pair.Baseline) : null,
            Inflection = new[] { pair.Condition, pair.Baseline }.Select(name => InflectionUse.Sent(Recorded(record, name)) is { } examples ? InflectionUse.Of(name, examples, results) : null).FirstOrDefault(u => u is not null),
        };
    }

    /// <summary>The five shares (<see cref="SideRates.All"/>) over the runs.</summary>
    internal static IReadOnlyList<FigureAcrossRuns> Shares(IReadOnlyList<TermEffect> runs) => SideRates.All.Select(s => new FigureAcrossRuns(s.Name,
        Spread.Of(runs.Select(r => s.Rate(r.First))), Spread.Of(runs.Select(r => s.Rate(r.Second))),
        Spread.Of(runs.Select(r => s.Rate(r.Second) - s.Rate(r.First))))).ToList();

    /// <summary>What the condition that corrects did to its draft, when the pair has it; the runs are those compared, which have its file and so the draft's.</summary>
    private static RepairUse? Repaired(Pair pair, List<(int Run, CompareResult Result)> compared, JsonNode record, Func<string, AfterCheckResult> draft)
    {
        foreach (var name in new[] { pair.Condition, pair.Baseline })
            if (RepairUse.DraftOf(Recorded(record, name)) is { } corrected)
                return RepairUse.Of(name, corrected, (pair.Baseline, pair.Condition), compared.Select(c =>
                {
                    var file = TranslationRun.FileName(c.Run, name);
                    var recorded = record["files"]?.AsArray().FirstOrDefault(f => f?["file"]?.GetValue<string>() == file);
                    return new RepairUse.Run(draft(TranslationRun.FileName(c.Run, corrected)), RepairUse.SentIn(recorded), c.Result);
                }).ToList());
        return null;
    }

    /// <summary>The entries a condition's record has as drawn, by the segment's number; null for one that drew none.</summary>
    private static Dictionary<int, IReadOnlySet<int>>? Drawn(JsonNode record, string condition) =>
        Recorded(record, condition)?["drawn"]?["segments"]?.AsArray()
            .ToDictionary(s => s!["segment"]!.GetValue<int>(), s => (IReadOnlySet<int>)s!["entries"]!.AsArray().Select(e => e!.GetValue<int>()).ToHashSet());

    private static JsonNode? Recorded(JsonNode record, string condition) =>
        record["conditions"]?.AsArray().FirstOrDefault(c => c?["name"]?.GetValue<string>() == condition);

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
    /// A run's files, for another check: its name, its comparisons, the locales of its files (the record has the
    /// termbase's, which can be another region), and as warnings an unfinished run, a changed model and the runs left out.
    /// </summary>
    internal sealed record RunFiles(string Name, IReadOnlyList<RunPairs> Comparisons, string SourceLocale, string TargetLocale, IReadOnlyList<string> Warnings);

    /// <summary>A condition's files beside its baseline's, a pair for each run that has both.</summary>
    internal sealed record RunPairs(string Baseline, string Condition, IReadOnlyList<ScoreCheck.Input> Pairs);

    internal static RunFiles Files(string folder, string? baseline = null)
    {
        var record = Read(folder);
        var warnings = new List<string>();
        Unfinished(folder, record, warnings);
        Models(record, warnings);
        var asked = record["runs"]?.GetValue<int>() ?? throw Lost(folder, "runs");
        var comparisons = Pairs(folder, record, baseline, warnings).Select(pair => new RunPairs(pair.Baseline, pair.Condition,
            Whole(folder, record, asked, pair, warnings).Select(p => new ScoreCheck.Input($"Run {p.Run}", p.First, p.Second)).ToList())).Where(c => c.Pairs.Count > 0).ToList();
        if (comparisons.Count == 0) throw new CheckException($"No run in {folder} has both of its files translated, so there is nothing to score.  {string.Join("  ", warnings)}");
        var any = comparisons[0].Pairs[0].First;
        if (TmxReader.Languages(any) is not [var source, var target, ..])
            throw new CheckException($"{any} has no translation: use the run's files as run_translations wrote them.");
        return new RunFiles(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), comparisons, source, target, warnings);
    }

    /// <summary>The runs with both conditions' files finished and translated, by their paths; a warning for each one that isn't.</summary>
    private static List<(int Run, string First, string Second)> Whole(string folder, JsonNode record, int asked, Pair pair, List<string> warnings)
    {
        var translated = (record["files"]?.AsArray() ?? []).Where(f => f?["file"] is not null)
            .ToDictionary(f => f!["file"]!.GetValue<string>(), f => f!["translated"]?.GetValue<int>() ?? 0, StringComparer.OrdinalIgnoreCase);
        var whole = new List<(int, string, string)>();
        for (var run = 1; run <= asked; run++)
        {
            var names = new[] { TranslationRun.FileName(run, pair.Baseline), TranslationRun.FileName(run, pair.Condition) };
            var missing = names.Where(n => !translated.ContainsKey(n) || !File.Exists(Path.Combine(folder, n))).ToList();
            // A file whose every segment failed has nothing to check; the other runs still count.
            var none = names.Except(missing).Where(n => translated[n] == 0).ToList();
            if (missing.Count > 0) warnings.Add(pair.Warning($"Run {run} is left out: there is no {string.Join(" or ", missing)}."));
            else if (none.Count > 0) warnings.Add(pair.Warning($"Run {run} is left out: no segment was translated in {string.Join(" or ", none)}."));
            else whole.Add((run, Path.Combine(folder, names[0]), Path.Combine(folder, names[1])));
        }
        if (whole.Count == 0 && pair.Several) warnings.Add(pair.Warning("Not compared, as no run has both files translated."));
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

    internal static JsonNode Read(string folder)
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
    internal static string IndexName(string language) => language.LastIndexOf(" (", StringComparison.Ordinal) is var i and > 0 ? language[..i] : language;

    internal static CheckException Lost(string folder, string what) =>
        new($"The record in {folder} has lost its '{what}': use {TranslationRun.RecordName} as run_translations wrote it.");
}
