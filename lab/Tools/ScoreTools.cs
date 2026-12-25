using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using VocabulaLab.Checks;

namespace VocabulaLab.Tools;

/// <summary>The automatic scores tool.  Its description is for the model, in English.</summary>
[McpServerToolType]
public static class ScoreTools
{
    [McpServerTool(Name = "score_translations", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Scores translations automatically against a reference translation of the same source, beside the term figures and the blind review: chrF (0 to 100), worked out here, and COMET, read from a file made outside the Lab.  Give either run, a translation run of run_translations (every run is scored, each condition beside the one it is compared with, as in compare_runs), or first and second, two translation files.  Segments are matched by source text.  Returns each file's scores, the difference by segment with a 95% bootstrap interval and an exact sign test and, for several runs, the scores over the runs with their confidence interval; for a run with several comparisons, also each sign test's p corrected for them: go by the corrected one; what was left out (no reference, not translated); and the path of a Markdown report.  Without cometFile it also writes the text files COMET needs and gives the command to run on them outside the Lab; pass the JSON file that makes as cometFile to add COMET.  The reference must be a person's translation, not a machine's and not one of the translations scored: ask for it when it hasn't been given, and never make one.  The scores measure closeness to the reference, not correctness: they don't replace the blind review.")]
    public static string ScoreTranslations(
        [Description("Full path of the reference translation of the same source: .tmx, .sdlxliff or a Studio project.")] string reference,
        [Description("The run ID run_translations returned, or the run's folder.  Leave out when giving first and second.")] string? run = null,
        [Description("Full path of the first translation, the baseline (.tmx or .sdlxliff).  Leave out when giving run.")] string? first = null,
        [Description("Full path of the second translation of the same source.  Leave out when giving run.")] string? second = null,
        [Description("The source language as a locale (en-GB) or code (en).  Not needed for a run, or when a file names it (.sdlxliff, a Studio project).")] string? sourceLanguage = null,
        [Description("The target language, the same ways.")] string? targetLanguage = null,
        [Description("Optional name for the first translation in the report, with first and second only: a run's are its conditions' names.")] string? firstLabel = null,
        [Description("Optional name for the second translation, the same way.")] string? secondLabel = null,
        [Description("Optional full path of the JSON file comet-score wrote with --to_json from the text files this tool made.")] string? cometFile = null,
        [Description("Optional name of the condition to compare all the others of the run with, as in compare_runs.  With run only.")] string? baseline = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var files = !string.IsNullOrWhiteSpace(first) && !string.IsNullOrWhiteSpace(second);
            if (string.IsNullOrWhiteSpace(run) ? !files : !string.IsNullOrWhiteSpace(first) || !string.IsNullOrWhiteSpace(second))
                throw new CheckException("Give either run, or both first and second.");
            if (string.IsNullOrWhiteSpace(run) && !string.IsNullOrWhiteSpace(baseline))
                throw new CheckException("The baseline is a condition of a run: with first and second, the first is the baseline.");

            RunScores result;
            List<IReadOnlyList<(string, string)>> names;
            if (!string.IsNullOrWhiteSpace(run))
            {
                var made = RunsCheck.Files(TranslateTools.FolderOf(run), baseline);
                result = ScoreCheck.Run(made, reference, cometFile, cancellationToken);
                names = made.Comparisons.Select(c => (IReadOnlyList<(string, string)>)c.Pairs.Select(p => (Text(p.First), Text(p.Second))).ToList()).ToList();
            }
            else
            {
                var (labelA, labelB) = CompareCheck.Labels(first!, second!, firstLabel, secondLabel);
                var name = $"{Path.GetFileNameWithoutExtension(first)}_{Path.GetFileNameWithoutExtension(second)}";
                result = new RunScores(name, [ScoreCheck.Run(name, [new ScoreCheck.Input("The two files", first!, second!)], reference, sourceLanguage, targetLanguage, labelA, labelB, cometFile, null, cancellationToken)], []);
                names = [[("first.txt", "second.txt")]];
            }

            var report = Report.Write(result, DocumentTools.ReportFolder);
            if (!string.IsNullOrWhiteSpace(cometFile)) return Report.Summary(result, report);
            var folder = Path.ChangeExtension(report, null) + "_comet";
            return Report.Summary(result, report, (folder, ScoreCheck.ExportComet(result.Comparisons.Zip(names).ToList(), folder)));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"A translation can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }

        static string Text(string path) => Path.GetFileNameWithoutExtension(path) + ".txt";
    }
}
