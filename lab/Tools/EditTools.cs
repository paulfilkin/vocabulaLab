using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Tools;

/// <summary>The tool for edited machine translations.  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class EditTools
{
    [McpServerTool(Name = "check_edits", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Shows what editors did with the terms of a machine translation: takes the machine translation, one or more edited versions of it and a vocabula .ttb termbase, and works out for each place (a segment and an entry whose source term is in it) what became of the term.  Use it for a question about post-editing: did the editor correct the wrong terms, did they change right ones, what did each student of a class do.  Use compare_translations for two translations that weren't made from each other.  Calls no service.  Reads .sdlxliff and .tmx files and Trados Studio projects and packages (.sdlproj, .sdlppx, .sdlrpx).  Approved is a preferred or an admitted term, as it is or inflected, without a forbidden term in the segment.  The outcomes: kept (approved, and the same term after editing), made worse (approved, and not after editing), changed without need (approved, and another approved term after editing), corrected (not approved, and approved after editing) and not corrected (not approved on either side).  Returns, for each edited version: the number and share of each outcome, the first three as shares of the places where the machine translation is approved and the last two of those where it isn't; how many of those changed without need went from an admitted term to the preferred one and how many the other way; how many of those not corrected are in a segment the editor left as it was; and the share with the preferred term before and after.  Also the entries with the most places in each outcome, the segments left out and why, and those that are in one of the files only.  Segments that are untranslated in either file, or that Studio has as draft or rejected in the edited one, aren't counted, unless they are locked; when the versions aren't finished in the same segments, tell the person not to compare their shares as they are.  With a reference, the final translation the client approved, it also gives how often that one has an approved term in the places of each outcome: where it has none either, a term that was made worse may have been changed for a good reason.  The outcomes are counted against the termbase and don't judge the translation or the editor: never call an editor good or bad because of them.  Also writes a Markdown report with every place that wasn't kept, and an Excel workbook with the source and all the versions of each.  The answer's first part is a short answer for the person: these figures in a few lines, the warnings and the paths.  Give it to them word for word, unless you are told that they have already seen it; then don't repeat it.  Answer their questions from the full text after it.  Studio replaces the machine translation in the file that is edited, so the person needs a copy saved before the editing started: ask for it when they give only the edited file, and never make a machine translation to stand in for it.  Ask the person for the files' and the termbase's full paths, and the languages, when they haven't given them.")]
    public static CallToolResult CheckEditsForPerson(
        [Description("Full path of the machine translation as it was before the editing (.sdlxliff, .tmx or a Studio project or package).")] string machine,
        [Description("Full paths of the edited versions of it, one or more, each a file, project or package of its own.")] string[] edited,
        [Description("Full path of the .ttb termbase.")] string termbase,
        [Description("The source language: the termbase's language name (English), its locale (EN-GB) or a language code (en).")] string sourceLanguage,
        [Description("The target language, named the same ways.")] string targetLanguage,
        [Description("Optional names for the edited versions in the report, one for each, in the same order, such as 'student 1'.  The file names otherwise, with their folders where two are the same.")] string[]? labels = null,
        [Description("Optional full path of the final translation the client approved (.tmx, .sdlxliff or a Studio project), to show how often it has an approved term in the same places.  Pass it when the person gives one.  Never a machine's translation or one of the versions, and never make one.")] string? reference = null,
        CancellationToken cancellationToken = default) =>
        CompareTools.ForPerson(Checked(machine, edited, termbase, sourceLanguage, targetLanguage, labels, reference, cancellationToken));

    /// <summary>The full text of <see cref="CheckEditsForPerson"/>, without the short answer.</summary>
    public static string CheckEdits(string machine, string[] edited, string termbase, string sourceLanguage, string targetLanguage,
        string[]? labels = null, string? reference = null, CancellationToken cancellationToken = default) =>
        Checked(machine, edited, termbase, sourceLanguage, targetLanguage, labels, reference, cancellationToken).Full;

    private static (string ForPerson, string Full) Checked(string machine, string[] edited, string termbase, string sourceLanguage, string targetLanguage,
        string[]? labels, string? reference, CancellationToken cancellationToken)
    {
        try
        {
            var result = EditsCheck.Run(machine, edited, termbase, sourceLanguage, targetLanguage, labels, reference, cancellationToken);
            var report = Report.Write(result, DocumentTools.ReportFolder);
            var workbook = EditsWorkbook.Write(result, Path.ChangeExtension(report, ".xlsx"));
            return (Report.ShortAnswer(result, report, workbook), Report.Summary(result, report, workbook));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"A translation can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }
}
