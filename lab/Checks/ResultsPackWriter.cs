using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VocabulaLab.Checks;

/// <summary>
/// Writes a results pack (<see cref="ResultsPack"/>) into a new folder: Results.md to read, settings.json, and the figures
/// as CSV files with commas, points for decimals and shares from 0 to 1, as statistics programs read them.
/// </summary>
public static class ResultsPackWriter
{
    public const string ResultsName = "Results.md", SettingsName = "settings.json";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Writes the pack to packs\results_pack_ and the time, under the reports; returns the folder's path.  An existing folder is never used.</summary>
    public static string Write(ResultsPackResult r, string? folder = null, DateTime? now = null)
    {
        // Everything is made before the folder is, so a mistake doesn't leave half a pack.
        var files = Files(r);
        var packs = Path.Combine(folder ?? Report.DefaultFolder, "packs");
        var name = $"results_pack_{(now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss", Invariant)}";
        var path = Path.Combine(packs, name);
        for (var n = 2; Directory.Exists(path); n++) path = Path.Combine(packs, string.Create(Invariant, $"{name}-{n}"));
        Directory.CreateDirectory(path);
        foreach (var (file, text) in files)
        {
            // CreateNew, so two calls at the same moment can't write into one pack.
            using var writer = new StreamWriter(new FileStream(Path.Combine(path, file), FileMode.CreateNew), new UTF8Encoding(false));
            writer.Write(text);
        }
        return path;
    }

    /// <summary>The pack's files by name, Results.md first.  The review files are there only with reviews.</summary>
    public static IReadOnlyList<(string Name, string Text)> Files(ResultsPackResult r)
    {
        var files = new List<(string, string)>
        {
            (ResultsName, Report.Markdown(r)), (SettingsName, Settings(r)), ("figures.csv", Figures(r)), ("runs.csv", Runs(r)), ("tests.csv", Tests(r)), ("entries.csv", Entries(r)),
        };
        if (r.Reviews.Count > 0) files.AddRange([("reviews.csv", Reviews(r)), ("agreement.csv", Agreements(r)), ("review_errors.csv", Errors(r))]);
        return files;
    }

    private static string Settings(ResultsPackResult r) => JsonSerializer.Serialize(new
    {
        madeWith = new { vocabulaLab = r.Lab, vocabulaLabCommit = r.LabCommit, vocabulaCommit = r.VocabulaCommit },
        runSets = r.Runs.Select(s => new
        {
            name = s.Name, state = s.State, started = s.Started, finished = s.Finished,
            vocabulaLab = s.Lab, vocabulaLabCommit = s.LabCommit, vocabulaCommit = s.VocabulaCommit,
            provider = s.Provider, address = s.Address, model = s.Model, modelNameReplaced = s.ModelRenamed,
            temperature = s.Temperature, seed = s.Seed, batchSize = s.BatchSize, runs = s.Runs,
            instructionsCharacters = s.InstructionsLength, instructions = s.Instructions,
            sourceLanguage = s.SourceLanguage, targetLanguage = s.TargetLanguage, segments = s.Segments, segmentsWithTerms = s.SegmentsWithTerms,
            sha256 = new { source = s.SourceSha256, termbase = s.TermbaseSha256, cleanedTermbase = s.CleanedSha256, reference = s.ReferenceSha256 },
            conditions = s.Conditions.Select(c => new { name = c.Name, comparedWith = c.ComparedWith, systemPrompt = c.Prompt, counts = c.Counts.ToDictionary(x => x.Name, x => x.Value) }),
            translations = s.Files.Select(f => new
            {
                run = f.Run, condition = f.Condition, translated = f.Translated, failed = f.Failed, sentAgain = f.SentAgain, requests = f.Requests,
                inputTokens = f.InputTokens, outputTokens = f.OutputTokens, seconds = f.Seconds, modelsReturned = f.Models, stopReasons = f.StopReasons,
                fingerprints = f.Fingerprints, sha256 = f.Sha256,
            }),
            notes = s.Notes,
        }),
    }, Json).ReplaceLineEndings("\n");

    private static string Figures(ResultsPackResult r) => Csv(["run_set", "baseline", "condition", "group", "figure", "unit", "of", "runs", "mean", "low", "high", "ci95_low", "ci95_high"],
        from s in r.Runs from c in s.Comparisons from f in c.Figures from v in f.Values
        let ranged = v.Value.Interval is not null
        select new[]
        {
            s.Name, c.Baseline, c.Condition, f.Group, f.Name, f.Unit, v.Of, Number(v.Value.Count), Number(v.Value.Mean), Number(ranged ? v.Value.Low : null), Number(ranged ? v.Value.High : null),
            Number(Kept(f, v.Of, v.Value.Interval?.Low)), Number(Kept(f, v.Of, v.Value.Interval?.High)),
        });

    /// <summary>A share's interval is kept to what a share can be, as in the report; a change's isn't one.</summary>
    private static double? Kept(PackedFigure f, string of, double? limit) => f.Unit == ResultsPack.Share && of != ResultsPack.OfChange && limit is { } x ? Math.Clamp(x, 0, 1) : limit;

    private static string Runs(ResultsPackResult r) => Csv(["run_set", "baseline", "condition", "run", "segments", "untranslated_baseline", "untranslated_condition", "pairs",
            "preferred_baseline", "preferred_condition", "preferred_or_admitted_baseline", "preferred_or_admitted_condition", "forbidden_baseline", "forbidden_condition",
            "consistent_baseline", "consistent_condition", "mixed_baseline", "mixed_condition", "gained", "lost", "p"],
        from s in r.Runs from c in s.Comparisons from x in c.Runs
        let a = x.Effect.First let b = x.Effect.Second
        select new[]
        {
            s.Name, c.Baseline, c.Condition, Number(x.Run), Number(x.Segments), Number(x.UntranslatedFirst), Number(x.UntranslatedSecond), Number(x.Effect.Compared),
            Number(a.Preferred), Number(b.Preferred), Number(a.Accepted), Number(b.Accepted), Number(a.Forbidden), Number(b.Forbidden),
            Number(a.Consistent), Number(b.Consistent), Number(a.Mixed), Number(b.Mixed), Number(x.Gained), Number(x.Lost), Number(x.P),
        });

    private static string Tests(ResultsPackResult r) => Csv(["run_set", "baseline", "condition", "group", "measure", "entries", "entries_changed", "pairs", "change_points", "ci95_low", "ci95_high", "p", "comparisons", "corrected_p"],
        from s in r.Runs from c in s.Comparisons from t in c.Tests
        select new[]
        {
            s.Name, c.Baseline, c.Condition, t.Group, t.Measure, Number(t.Entries.Count), Number(t.Changed), Number(t.Pairs), Number(t.Change), Number(t.Interval?.Low), Number(t.Interval?.High),
            Number(t.P), Number(t.Comparisons), Number(t.CorrectedP),
        });

    private static string Entries(ResultsPackResult r) => Csv(["run_set", "baseline", "condition", "group", "measure", "entry", "pairs", "net_change", "points"],
        from s in r.Runs from c in s.Comparisons from t in c.Tests from e in t.Entries
        select new[] { s.Name, c.Baseline, c.Condition, t.Group, t.Measure, Number(e.Number), Number(e.Pairs), Number(e.Net), Number(e.Points) });

    private static string Reviews(ResultsPackResult r) => Csv(["baseline", "condition", "of", "errors", "segments", "words", "penalty_baseline", "penalty_condition", "mean_difference", "ci95_low", "ci95_high", "better", "worse", "same", "p"],
        from v in r.Reviews from f in v.Figures from x in new[] { (Errors: "all", Figure: f.All), (Errors: "without terminology", Figure: f.WithoutTerminology) }
        select new[]
        {
            v.Baseline, v.Condition, f.Name, x.Errors, Number(x.Figure.Segments), Number(x.Figure.Words), Number(x.Figure.FirstPenalty), Number(x.Figure.SecondPenalty), Number(x.Figure.Mean),
            Number(x.Figure.Interval?.Low), Number(x.Figure.Interval?.High), Number(x.Figure.Better), Number(x.Figure.Worse), Number(x.Figure.Same), Number(x.Figure.P),
        });

    private static string Agreements(ResultsPackResult r) => Csv(["baseline", "condition", "of", "reviewer_1", "reviewer_2", "segments", "same_verdict", "kappa", "both_saw_a_difference", "same_direction", "identical_translations"],
        from v in r.Reviews from a in v.Agreements
        select new[]
        {
            v.Baseline, v.Condition, a.Comparison, a.First, a.Second, Number(a.Segments), Number(a.SameVerdict), Number(a.Kappa), Number(a.BothDiffer), Number(a.SameDirection), Number(a.Identical),
        });

    private static string Errors(ResultsPackResult r) => Csv(["baseline", "condition", "of", "reviewer", "translation", "category", "severity", "errors", "penalty"],
        from v in r.Reviews from e in v.Errors
        select new[] { v.Baseline, v.Condition, e.Comparison, e.Reviewer, e.Translation, e.Category, e.Severity, Number(e.Errors), Number(e.Penalty) });

    private static string Number(double? value) => value is { } x ? Math.Round(x, 6).ToString("0.######", Invariant) : "";

    private static string Csv(IReadOnlyList<string> header, IEnumerable<string[]> rows)
    {
        static string Field(string text) => text.AsSpan().ContainsAny(',', '"', '\n') ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
        var sb = new StringBuilder().AppendJoin(',', header).Append('\n');
        foreach (var row in rows) sb.AppendJoin(',', row.Select(Field)).Append('\n');
        return sb.ToString();
    }
}
