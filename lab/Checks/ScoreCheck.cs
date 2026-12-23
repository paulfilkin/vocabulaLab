using System.Globalization;
using Vocabula.Terminology.Extraction;

namespace VocabulaLab.Checks;

/// <summary>
/// A segment translated in both files and in the reference, with its scores; COMET is null without a file or without a
/// score for it.  Its occurrence counts the segments before it with the same source text.
/// </summary>
public sealed record SegmentScore(string Location, int Occurrence, string Source, string Reference, string First, string Second,
    double ChrFFirst, double ChrFSecond, double? CometFirst, double? CometSecond);

/// <summary>
/// Two translations scored: the segments, and those left out because they have no reference, aren't translated in both
/// or are in one file only.  The file's chrF is over all its segments' text; its COMET is the mean, as comet-score gives.
/// </summary>
public sealed record PairScores(string Name, IReadOnlyList<SegmentScore> Segments, IReadOnlyList<string> NoReference,
    IReadOnlyList<string> Untranslated, IReadOnlyList<string> Unpaired)
{
    public double ChrFFirst { get; } = ChrF.File(Segments.Select(s => (s.First, s.Reference)));
    public double ChrFSecond { get; } = ChrF.File(Segments.Select(s => (s.Second, s.Reference)));
    public double? CometFirst { get; } = Mean(Segments, s => s.CometFirst);
    public double? CometSecond { get; } = Mean(Segments, s => s.CometSecond);

    private static double? Mean(IReadOnlyList<SegmentScore> segments, Func<SegmentScore, double?> score)
    {
        var both = segments.Where(s => s.CometFirst is not null && s.CometSecond is not null).ToList();
        return both.Count == 0 ? null : both.Average(s => score(s)!.Value);
    }
}

/// <summary>
/// One metric's paired difference over the segments, the second translation's score minus the first's (averaged over
/// the runs, when there are several): the means, the bootstrap 95% interval and the exact sign test.
/// </summary>
public sealed record MetricDifference(string Metric, int Segments, double First, double Second, double Mean, (double Low, double High)? Interval,
    int Better, int Worse, int Same)
{
    public double? P => CompareReview.SignTest(Better, Worse);

    internal static MetricDifference? Of(string metric, IReadOnlyList<(double First, double Second)> scores)
    {
        if (scores.Count == 0) return null;
        var differences = scores.Select(s => s.Second - s.First).ToList();
        int Count(Func<double, bool> test) => differences.Count(test);
        return new MetricDifference(metric, scores.Count, scores.Average(s => s.First), scores.Average(s => s.Second), differences.Average(),
            CompareReview.Bootstrap(differences), Count(d => d > Tie), Count(d => d < -Tie), Count(d => Math.Abs(d) <= Tie));
    }

    /// <summary>Scores closer than this are the same: it is only rounding.</summary>
    private const double Tie = 1e-9;
}

/// <summary>Translations scored against a reference: each pair, the paired differences and, for several runs, the files' scores over the runs.</summary>
public sealed record ScoreResult(string Name, string FirstLabel, string SecondLabel, string Reference, string? CometFile, IReadOnlyList<PairScores> Pairs,
    MetricDifference ChrF, MetricDifference? Comet, FigureAcrossRuns? ChrFRuns, FigureAcrossRuns? CometRuns, int WithoutComet, IReadOnlyList<string> Warnings);

/// <summary>
/// Automatic scores against a reference translation (#53): chrF, worked out here, and COMET, read from a file made
/// outside.  Segments are matched by source text, repeats in order.
/// </summary>
public static class ScoreCheck
{
    /// <summary>Two translations to score, by path.</summary>
    public sealed record Input(string Name, string First, string Second);

    public static ScoreResult Run(string name, IReadOnlyList<Input> inputs, string reference, string? sourceLanguage, string? targetLanguage,
        string firstLabel, string secondLabel, string? cometFile = null, IReadOnlyList<string>? warnings = null, CancellationToken cancel = default)
    {
        foreach (var path in inputs.SelectMany(i => new[] { i.First, i.Second }).Append(reference))
            if (!File.Exists(path)) throw new CheckException($"There is no file at {path}.");
        var named = new[] { reference, inputs[0].First, inputs[0].Second }.FirstOrDefault(p => Inputs.LanguagesOf(p) is not null) ?? reference;
        var source = Culture(Inputs.SourceOf(named, sourceLanguage, "Scoring needs the source language, as a locale (en-GB) or a language code (en)."));
        var target = Culture(Inputs.TargetOf(named, targetLanguage, "Scoring needs the target language, as a locale (de-DE) or a language code (de).")!);

        // An untranslated segment keeps its place, so a later repeat of its text isn't taken for it.
        var references = new Dictionary<string, List<string?>>(StringComparer.Ordinal);
        foreach (var s in Read(reference, source, target))
        {
            var key = CometScores.Line(s.Source);
            if (!references.TryGetValue(key, out var list)) references[key] = list = [];
            list.Add(string.IsNullOrWhiteSpace(s.Target) ? null : s.Target);
        }
        if (references.Values.All(l => l.All(t => t is null))) throw new CheckException($"{Path.GetFileName(reference)} has no translated text to use as the reference.");
        var comet = string.IsNullOrWhiteSpace(cometFile) ? null : CometScores.Read(cometFile);

        var pairs = new List<PairScores>();
        var scored = new List<Dictionary<(string, int), SegmentScore>>();
        foreach (var input in inputs)
        {
            cancel.ThrowIfCancellationRequested();
            var (pair, byKey) = Score(input, source, target, references, comet);
            pairs.Add(pair);
            scored.Add(byKey);
        }
        if (pairs.All(p => p.Segments.Count == 0))
            throw new CheckException($"No segment is translated in both files and in {Path.GetFileName(reference)}: the reference must be of the same source text, with the same segments.");

        // Each segment once, its scores averaged over the runs it is scored in: the runs of a segment aren't independent.
        List<(double, double)> PerSegment(Func<SegmentScore, (double, double)?> score) => scored.SelectMany(d => d).GroupBy(x => x.Key)
            .Select(g => g.Select(x => score(x.Value)).OfType<(double A, double B)>().ToList()).Where(l => l.Count > 0)
            .Select(l => (l.Average(x => x.A), l.Average(x => x.B))).ToList();
        static (double, double)? Comet(SegmentScore s) => s.CometFirst is { } a && s.CometSecond is { } b ? (a, b) : null;
        var cometDifference = comet is null ? null : MetricDifference.Of("COMET", PerSegment(Comet));
        if (comet is not null && cometDifference is null)
            throw new CheckException($"No score in {Path.GetFileName(cometFile)} is for these translations and this reference.  Score the text files the Lab wrote for them, without changing the files.");

        FigureAcrossRuns? Runs(string metric, Func<PairScores, double?> first, Func<PairScores, double?> second)
        {
            var used = pairs.Where(p => p.Segments.Count > 0).ToList();
            return used.Count < 2 ? null : new FigureAcrossRuns(metric, Spread.Of(used.Select(first)), Spread.Of(used.Select(second)), Spread.Of(used.Select(p => second(p) - first(p))));
        }
        return new ScoreResult(name, firstLabel, secondLabel, reference, cometFile, pairs, MetricDifference.Of("chrF", PerSegment(s => (s.ChrFFirst, s.ChrFSecond)))!,
            cometDifference, Runs("chrF", p => p.ChrFFirst, p => p.ChrFSecond), comet is null ? null : Runs("COMET", p => p.CometFirst, p => p.CometSecond),
            comet is null ? 0 : pairs.Sum(p => p.Segments.Count(s => Comet(s) is null)), warnings ?? []);
    }

    /// <summary>Writes the text files for comet-score, each translation's lines those of the segments with a reference; returns the command.</summary>
    public static string ExportComet(ScoreResult result, IReadOnlyList<(string First, string Second)> names, string folder)
    {
        // Every run has the same source, so the segments are the first's; one not scored in a run is an empty line there.
        static (string, int) Key(SegmentScore s) => (CometScores.Line(s.Source), s.Occurrence);
        var rows = result.Pairs.SelectMany(p => p.Segments).DistinctBy(Key).ToList();
        var files = new List<(string, IReadOnlyList<string?>)>();
        foreach (var (pair, name) in result.Pairs.Zip(names))
        {
            var by = pair.Segments.ToDictionary(Key);
            files.Add((name.First, rows.Select(r => by.GetValueOrDefault(Key(r))?.First).ToList()));
            files.Add((name.Second, rows.Select(r => by.GetValueOrDefault(Key(r))?.Second).ToList()));
        }
        return CometScores.Export(folder, rows.Select(r => (r.Source, r.Reference)).ToList(), files);
    }

    private static (PairScores, Dictionary<(string, int), SegmentScore>) Score(Input input, CultureInfo source, CultureInfo target,
        Dictionary<string, List<string?>> references, CometScores? comet)
    {
        var first = Keyed(Read(input.First, source, target));
        var second = Keyed(Read(input.Second, source, target)).ToDictionary(x => x.Key, x => x.Segment);
        var segments = new Dictionary<(string, int), SegmentScore>();
        List<string> noReference = [], untranslated = [], unpaired = [];
        foreach (var (key, a) in first)
        {
            if (!second.Remove(key, out var b)) unpaired.Add($"{input.First}: {a.Location}");
            else if (string.IsNullOrWhiteSpace(a.Target) || string.IsNullOrWhiteSpace(b.Target)) untranslated.Add(a.Location);
            // A text repeated more often than in the reference takes the reference's last translation of it.
            else if (!references.TryGetValue(key.Text, out var list)
                || (key.Occurrence < list.Count ? list[key.Occurrence] : list.FindLast(t => t is not null)) is not { } reference) noReference.Add(a.Location);
            else
            {
                segments[key] = new SegmentScore(a.Location, key.Occurrence, a.Source, reference, a.Target, b.Target, ChrF.Segment(a.Target, reference), ChrF.Segment(b.Target, reference),
                    comet?.Of(a.Source, a.Target, reference), comet?.Of(b.Source, b.Target, reference));
            }
        }
        unpaired.AddRange(second.Values.Select(b => $"{input.Second}: {b.Location}"));
        return (new PairScores(input.Name, segments.Values.ToList(), noReference, untranslated, unpaired), segments);
    }

    private static List<((string Text, int Occurrence) Key, SourceSegment Segment)> Keyed(IEnumerable<SourceSegment> segments)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return segments.Select(s =>
        {
            var text = CometScores.Line(s.Source);
            var n = seen.GetValueOrDefault(text);
            seen[text] = n + 1;
            return ((text, n), s);
        }).ToList();
    }

    private static List<SourceSegment> Read(string path, CultureInfo source, CultureInfo target)
    {
        List<SourceSegment> read;
        if (Inputs.IsProject(path))
        {
            // Each file of a project numbers its segments from 1.
            (read, _) = Inputs.Project(path, source, target, needTarget: true);
            read = read.Select(s => s with { Location = $"{s.Document} {s.Location}" }).ToList();
        }
        else if (SourceFiles.KindOf(path) == SourceKind.Sdlxliff)
        {
            var (from, to) = SdlxliffReader.Languages(path);
            if (!AfterCheck.Matches(from, source) || to is null || !AfterCheck.Matches(to, target))
                throw new CheckException($"{Path.GetFileName(path)} is {from} to {to ?? "no target language"}, not {source.Name} to {target.Name}.  Give the languages the file has.");
            read = SdlxliffReader.Read(path).ToList();
        }
        else if (SourceFiles.KindOf(path) == SourceKind.Tmx)
            read = TmxReader.Read(path, DocumentCheck.TmxLanguage(path, source), DocumentCheck.TmxLanguage(path, target)).ToList();
        else throw new CheckException($"{Path.GetFileName(path)} has no source and translation side by side: give an .sdlxliff or .tmx file or a Studio project (.sdlproj, .sdlppx, .sdlrpx).");
        return read.Where(s => !string.IsNullOrWhiteSpace(s.Source)).ToList();
    }

    private static CultureInfo Culture(string language) => DocumentCheck.CultureOf(language.Trim())
        ?? throw new CheckException($"'{language}' isn't a locale (en-GB) or a language code (en).");
}
