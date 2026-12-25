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

    /// <summary>How many comparisons <see cref="CorrectedP"/> is corrected for, this one with them; 1 for a comparison by itself.</summary>
    public int Comparisons { get; init; } = 1;

    /// <summary>p corrected for the comparisons of the same metric (<see cref="Statistics.Holm"/>); null for one comparison or without a p.</summary>
    public double? CorrectedP { get; init; }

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
/// A translation run scored: each condition with its baseline.  With several comparisons, the sign tests of a metric are
/// corrected for one another, and the warnings on the run are here and not in each.
/// </summary>
public sealed record RunScores(string Name, IReadOnlyList<ScoreResult> Comparisons, IReadOnlyList<string> Warnings);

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

        var references = new ReferenceSegments<string>(Read(reference, source, target).Select(s => (s.Source, string.IsNullOrWhiteSpace(s.Target) ? null : s.Target)));
        if (!references.AnyTranslated) throw new CheckException($"{Path.GetFileName(reference)} has no translated text to use as the reference.");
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

    /// <summary>A translation run's files scored, each condition's beside its baseline's (<see cref="RunsCheck.Files"/>).</summary>
    internal static RunScores Run(RunsCheck.RunFiles run, string reference, string? cometFile = null, CancellationToken cancel = default)
    {
        var several = run.Comparisons.Count > 1;
        var scored = run.Comparisons.Select(c => Run(run.Name, c.Pairs, reference, run.SourceLocale, run.TargetLocale, c.Baseline, c.Condition, cometFile,
            several ? null : run.Warnings, cancel)).ToList();
        if (!several) return new RunScores(run.Name, scored, run.Warnings);

        MetricDifference Corrected(MetricDifference d, double? p) => d with { Comparisons = scored.Count, CorrectedP = p };
        var (chrF, comet) = (Statistics.Holm(scored.Select(s => s.ChrF.P).ToList()), Statistics.Holm(scored.Select(s => s.Comet?.P).ToList()));
        return new RunScores(run.Name, scored.Select((s, i) => s with { ChrF = Corrected(s.ChrF, chrF[i]), Comet = s.Comet is { } c ? Corrected(c, comet[i]) : null }).ToList(), run.Warnings);
    }

    /// <summary>
    /// Writes the text files for comet-score, each translation's lines those of the segments with a reference; returns the
    /// command.  A baseline compared with several conditions has one file, with every segment scored in any of them.
    /// </summary>
    public static string ExportComet(IReadOnlyList<(ScoreResult Result, IReadOnlyList<(string First, string Second)> Names)> scored, string folder)
    {
        // Every run has the same source, so the segments are the first's; one not scored in a run is an empty line there.
        static (string, int) Key(SegmentScore s) => (CometScores.Line(s.Source), s.Occurrence);
        var rows = scored.SelectMany(r => r.Result.Pairs).SelectMany(p => p.Segments).DistinctBy(Key).ToList();
        var files = new List<(string Name, Dictionary<(string, int), string> Lines)>();
        void Add(string name, PairScores pair, Func<SegmentScore, string> text)
        {
            if (files.All(f => f.Name != name)) files.Add((name, []));
            var lines = files.First(f => f.Name == name).Lines;
            foreach (var s in pair.Segments) lines.TryAdd(Key(s), text(s));
        }
        foreach (var (pair, name) in scored.SelectMany(r => r.Result.Pairs.Zip(r.Names)))
        {
            Add(name.First, pair, s => s.First);
            Add(name.Second, pair, s => s.Second);
        }
        return CometScores.Export(folder, rows.Select(r => (r.Source, r.Reference)).ToList(),
            files.Select(f => (f.Name, (IReadOnlyList<string?>)rows.Select(r => f.Lines.GetValueOrDefault(Key(r))).ToList())).ToList());
    }

    private static (PairScores, Dictionary<(string, int), SegmentScore>) Score(Input input, CultureInfo source, CultureInfo target,
        ReferenceSegments<string> references, CometScores? comet)
    {
        var first = ReferenceSegments.Keyed(Read(input.First, source, target), s => s.Source);
        var second = ReferenceSegments.Keyed(Read(input.Second, source, target), s => s.Source).ToDictionary(x => x.Key, x => x.Segment);
        var segments = new Dictionary<(string, int), SegmentScore>();
        List<string> noReference = [], untranslated = [], unpaired = [];
        foreach (var (key, a) in first)
        {
            if (!second.Remove(key, out var b)) unpaired.Add($"{input.First}: {a.Location}");
            else if (string.IsNullOrWhiteSpace(a.Target) || string.IsNullOrWhiteSpace(b.Target)) untranslated.Add(a.Location);
            else if (references.Of(key) is not { } reference) noReference.Add(a.Location);
            else
            {
                segments[key] = new SegmentScore(a.Location, key.Occurrence, a.Source, reference, a.Target, b.Target, ChrF.Segment(a.Target, reference), ChrF.Segment(b.Target, reference),
                    comet?.Of(a.Source, a.Target, reference), comet?.Of(b.Source, b.Target, reference));
            }
        }
        unpaired.AddRange(second.Values.Select(b => $"{input.Second}: {b.Location}"));
        return (new PairScores(input.Name, segments.Values.ToList(), noReference, untranslated, unpaired), segments);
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
