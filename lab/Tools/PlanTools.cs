using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Tools;

/// <summary>The planning tool (#90).  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class PlanTools
{
    [McpServerTool(Name = "plan_experiment", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Shows whether an experiment without and with the termbase (run_translations, then compare_runs) can show an effect on a text, before it is paid for.  Calls no service and costs nothing.  From the source and the .ttb termbase: the segments, how many have no term, the entries that can be checked, how many are in two or more segments, and whether there are enough of them: the test by entry in compare_runs needs at least 6 entries that change, and more when a run has several comparisons.  With one or more translations of the source made without the termbase by the model to be tested, also: the share with the preferred term already, the entries the model gets right everywhere and those with room to improve, the most the share can rise, the smallest change that can be shown, and whether there are too few entries with room, only just enough or enough.  One translation usually shows fewer entries with room than several runs have, so several give a better answer.  Give the person the result, how many entries have room and, when there are too few, what it suggests.  Without a translation, tell them that it can't tell what the model already gets right.  It covers term use, not quality, and it is no forecast: room to improve is the most there can be.  Returns the figures and the path of a Markdown report.  When the answer has a line that starts with 'Warning', always pass it on.  Suggest it before a run_translations of several runs.  Never start a translation only to have one for this tool without asking the person, as that costs money.  Ask for the full paths when they haven't given them.")]
    public static string PlanExperiment(
        [Description("Full path of the source to be translated: a document (.docx, .xlsx, .pptx, .txt, HTML, XML), an .sdlxliff or .tmx file (its source text is used), or a Studio project or package.")] string source,
        [Description("Full path of the .ttb termbase.")] string termbase,
        [Description("Optional full paths of translations of the same source (.tmx, .sdlxliff or a Studio project), each once, made without the termbase by the model to be tested, such as the run<n>-without.tmx files of an earlier run.  Never one made with the termbase, or a person's.")] string[]? translations = null,
        [Description("The source language: the termbase's language name (English), its locale (EN-GB) or a language code (en).  A Studio project, package or .sdlxliff gives its own when this is left out.")] string? sourceLanguage = null,
        [Description("The target language, named the same ways.  A Studio project, package or .sdlxliff with one target language gives it when this is left out.")] string? targetLanguage = null,
        [Description("How many comparisons the experiment makes, 1 to 20: 1 for 'without' and 'with', and one more for each condition added.  Their tests are corrected for one another, so each needs more entries.")] int comparisons = 1,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = PlanCheck.Run(source, termbase, translations, sourceLanguage, targetLanguage, comparisons, cancellationToken);
            return Report.Summary(result, Report.Write(result, DocumentTools.ReportFolder));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"The source or a translation can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }
}
