using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Tools;

/// <summary>The comparison tools.  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class CompareTools
{
    [McpServerTool(Name = "compare_translations", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Compares two translations of one source (.sdlxliff or .tmx, in any mix) against a vocabula .ttb termbase: for example with and without the termbase or a reference, or a human and a machine translation.  Runs the after check on both, pairs the segments by source text (segments without a partner are listed, not compared), and for each paired segment and entry whose source term is in it, sets the two outcomes side by side: preferred term used (as it is or inflected), admitted term, none (not used), untranslated, and any deprecated or superseded term.  The first translation is the baseline: to measure what the termbase did, give the translation made without it first and the one made with it second.  Returns the terminology effect (over the pairs translated on both sides, each side's share with the preferred term, with the preferred or an admitted term, with a forbidden term, and of the entries in two or more segments, those with the same one preferred or admitted term in every segment (consistent) and those with two or more, or with one in some segments and none in others (mixed), with the change from the first to the second in percentage points, how many pairs the second improved, made worse or left the same, and how many gained and lost the preferred term), the change in the preferred term's share by entry (a repeated entry is one piece of evidence, not one for each segment: a 95% interval, an exact test, whether the change is shown, not shown or has too few entries to tell, and the entries with the largest parts of it; go by the test, not the interval), the segments where each side has a preferred term that the source doesn't have (added) or has it more often than the source does (extra), which can show a termbase pushing its terms in where they don't belong (they are places to look at, not errors, so give the change from the first to the second, not the number by itself), the totals side by side, the entries that differ most, the mixed entries (something to look at, not errors) and the path of a Markdown report with every differing segment.  With a reference, a person's translation, it also gives the reference's shares and its added and extra terms beside the two translations', over the segments it has, and the entries it has no preferred term for.  It also writes a blind review workbook (.xlsx) of every segment translated in both files, for judging the whole translation, not only its terms: each segment's versions are called A and B at random, a person sets the MQM category and severity of each error in Excel without knowing which translation is which, and summarise_review then unblinds and scores it.  Tell the person not to open the Markdown report before the review, as it names the translations.  'Closer to the termbase' and the effect are counted from the term statuses, not a judgement of the translation.  The answer's first part is a short answer for the person: these figures in a few lines, the warnings and the paths.  Give it to them word for word, unless you are told that they have already seen it; then don't repeat it.  Answer their questions from the full text after it.  Ask the person for the files' and the termbase's full paths when they haven't given them.")]
    public static CallToolResult CompareTranslationsForPerson(
        [Description("Full path of the first translation, the baseline: the one made without the termbase when measuring its effect.")] string first,
        [Description("Full path of the second translation of the same source.")] string second,
        [Description("Full path of the .ttb termbase.")] string termbase,
        [Description("The source language: the termbase's language name (English), its locale (EN-GB) or a language code (en).")] string sourceLanguage,
        [Description("The target language, named the same ways.")] string targetLanguage,
        [Description("Optional name for the first translation in the report, such as 'without termbase' or 'human'.  The file name otherwise.")] string? firstLabel = null,
        [Description("Optional name for the second translation, such as 'with termbase' or 'machine'.")] string? secondLabel = null,
        [Description("Optional full path of a person's translation of the same source (.tmx, .sdlxliff or a Studio project), to set its shares beside the two translations'.  Pass it when the person gives one.  Never a machine's translation or one of the two compared, and never make one.")] string? reference = null,
        CancellationToken cancellationToken = default) =>
        ForPerson(Compared(first, second, termbase, sourceLanguage, targetLanguage, firstLabel, secondLabel, reference, cancellationToken));

    /// <summary>The full text of compare_translations by itself.</summary>
    public static string CompareTranslations(string first, string second, string termbase, string sourceLanguage, string targetLanguage,
        string? firstLabel = null, string? secondLabel = null, string? reference = null, CancellationToken cancellationToken = default) =>
        Compared(first, second, termbase, sourceLanguage, targetLanguage, firstLabel, secondLabel, reference, cancellationToken).Full;

    private static (string ForPerson, string Full) Compared(string first, string second, string termbase, string sourceLanguage, string targetLanguage,
        string? firstLabel, string? secondLabel, string? reference, CancellationToken cancellationToken)
    {
        try
        {
            var result = CompareCheck.Run(first, second, termbase, sourceLanguage, targetLanguage, firstLabel, secondLabel,
                ReferenceTranslation.At(reference, termbase, sourceLanguage, targetLanguage), cancellationToken);
            var report = Report.Write(result, DocumentTools.ReportFolder);
            var workbook = CompareWorkbook.Write(result, Path.ChangeExtension(report, ".xlsx"));
            return (Report.ShortAnswer(result, report, workbook), Report.Summary(result, report, workbookPath: workbook));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"A translation can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }

    [McpServerTool(Name = "compare_runs", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Works out the figures across all the runs of a translation run that run_translations made, so the termbase's effect can be told from how much the model varies by itself.  Give the run's ID or its folder; the termbase and languages come from the run's record.  Compares each run's files as compare_translations does, each condition with the one it is meant to be compared with ('with' against 'without', the baseline; 'unrelated', the control with as many entries that have nothing to do with the segments, 'whole', every entry of the termbase with each request, 'wrong10', 'wrong25' and 'wrong50', where that share of the entries has the target terms of another entry, 'noforbidden', which leaves out the forbidden terms, 'definitions', which also has the entries' definitions and notes, 'inflected', which also has a person's examples of inflected terms, 'cleaned', which has the terms of a second termbase, such as the same one after a clean-up, and 'repair', the translation of 'without' corrected where a preferred term is missing, against 'with'), unless baseline names another for all of them.  With several comparisons, it gives them side by side first, each test's p and the p corrected for all of them (Holm's method): go by the corrected p, and tell the person when a result is only there without the correction.  A lower share in 'unrelated' than in 'with' means that the right terms make the difference, not just any glossary in the prompt.  No clear difference between 'whole' and 'with' doesn't show that 'whole' does as well: give the interval of the change by entry.  To tell whether a termbase with wrong entries is still better than none, compare again with the baseline 'without'.  For each comparison it returns, over the runs, the mean, the lowest and highest and the 95% confidence interval of each share (with the preferred term, with the preferred or an admitted term, with a forbidden term, and of the entries in two or more segments, those with the same one preferred or admitted term in every segment and those that are mixed) in the baseline and in the condition and of the change; the change in the preferred term's share by entry, the runs added together (a repeated entry is one piece of evidence, not one for each segment: a 95% interval, an exact test, whether the change is shown, not shown or has too few entries to tell, and the entries with the largest parts of it; go by the test, not the interval); each run's figures, with the segment and entry pairs that gained and lost the preferred term and an exact sign test (McNemar's test), which counts every pair as separate evidence; the segments where a translation has a preferred term that the source doesn't have (added) or has it more often than the source does (extra), in the baseline and in the condition, how many only one of the two has beside how many only one of two runs of the same condition has, and which places are in more runs of the condition (they are places to look at, not errors, so give the change, not the number by itself); for 'unrelated', how many of the unrelated terms it was sent it used, beside how many the other condition has without being sent them; for 'wrong10', 'wrong25' and 'wrong50', how often the places of the wrong entries have the right term and how often the wrong one, on both sides, and whether the share of the other entries changes; the places where such an entry still has its right term, with the form found; for 'noforbidden', of the entries that have a forbidden (deprecated or superseded) term, how often the forbidden term is there and how often the preferred one, on both sides, the change in the first by entry with a test of its own, and the places with a forbidden term, with the form found; for 'definitions', of the entries that have a definition or a note, how often the preferred term is there on both sides, with a test by entry of its own (a lower share isn't necessarily worse, as the model may leave out an entry with another sense: the blind review shows whether the sense is right); for 'inflected', where both translations have the preferred term, how often it is in another form than the termbase's, on both sides, with a test by entry of its own (it shows whether the forms changed, not whether they are right: the blind review shows that); for 'repair', how many segments were sent again and, against the translation of 'without' that it corrects, the places that gained and lost their preferred term, the segments whose text changed and how close the corrected ones stay to it (chrF), beside the same for 'with' (fewer changes aren't necessarily better: the blind review shows which translation is); for 'cleaned', whose comparison is checked against the cleaned termbase, of the entries that differ between the two termbases, how often the preferred term is there on both sides, with a test by entry of its own, and the shares against the original termbase (checking against the cleaned one favours 'cleaned' wherever a target term has changed: the blind review shows which translation is better); how much two runs of the same condition differ from each other beside how much the conditions differ; warnings, such as a model name that changed between runs, a termbase changed since, or untranslated segments; and the path of a Markdown report.  With a reference, a person's translation, it also gives the reference's shares and its added and extra terms beside the two translations', over the segments it has, and the entries it has no preferred term for.  The answer's first part is a short answer for the person: these figures in a few lines, what the run can't show, and the warnings.  Give it to them word for word, unless you are told that they have already seen it; then don't repeat it.  Answer their questions from the full text after it.  It measures terminology only: for the quality of the whole translation, compare one run's two files with compare_translations and have a person fill in its blind review workbook, choosing the run before looking at these figures.")]
    public static CallToolResult CompareRunsForPerson(
        [Description("The run ID run_translations returned, or the full path of the run's folder.")] string run,
        [Description("Optional full path of the .ttb termbase, when it has moved since the run.")] string? termbase = null,
        [Description("Optional full path of a person's translation of the same source (.tmx, .sdlxliff or a Studio project), to set its shares beside the two translations'.  Pass it when the person gives one.  Never a machine's translation or one of the two compared, and never make one.")] string? reference = null,
        [Description("Optional name of the condition to compare all the others with, such as 'without'.  Leave it out unless the person asks: the comparisons of a second report aren't in the first one's correction.")] string? baseline = null,
        [Description("Optional full path of the cleaned .ttb termbase of a run with 'cleaned', when it has moved since the run.")] string? cleanedTermbase = null,
        CancellationToken cancellationToken = default) =>
        ForPerson(Compared(run, termbase, reference, baseline, cleanedTermbase, cancellationToken));

    /// <summary>The full text of compare_runs by itself.</summary>
    public static string CompareRuns(string run, string? termbase = null, string? reference = null, string? baseline = null, string? cleanedTermbase = null,
        CancellationToken cancellationToken = default) =>
        Compared(run, termbase, reference, baseline, cleanedTermbase, cancellationToken).Full;

    private static (string ForPerson, string Full) Compared(string run, string? termbase, string? reference, string? baseline, string? cleanedTermbase, CancellationToken cancellationToken)
    {
        try
        {
            var result = RunsCheck.Run(TranslateTools.FolderOf(run), termbase, reference, baseline, cleanedTermbase, cancellationToken);
            var report = Report.Write(result, DocumentTools.ReportFolder);
            return (Report.ShortAnswer(result, report), Report.Summary(result, report));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"A translation can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }

    /// <summary>A tool's result in two parts: the short answer, marked as meant for the person, and the full text for the model.</summary>
    internal static CallToolResult ForPerson((string ForPerson, string Full) answer) => new()
    {
        Content =
        [
            new TextContentBlock { Text = answer.ForPerson, Annotations = new Annotations { Audience = [Role.User, Role.Assistant] } },
            new TextContentBlock { Text = answer.Full },
        ],
    };
}
