using System.ComponentModel;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Translation;

namespace VocabulaLab.Tools;

/// <summary>The tools for a study with people: a termbase copy with planted errors, and who accepted them.  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class PlantTools
{
    [McpServerTool(Name = "plant_errors", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Writes a copy of a vocabula .ttb termbase in which some of the entries that a text uses have a wrong target term, for a study or a course that finds out whether people notice a wrong termbase entry.  Also writes a key that lists the errors, for the person who runs the study only.  The original is only read, the copy is always a new file, and an existing file is never replaced.  The wrong terms are the person's own list (errors) or are drawn at random from other entries (count): give one of the two, and ask the person which when they gave neither.  In a wrong entry, the wrong term takes the preferred term's place and the admitted terms are taken out; forbidden terms and all the other fields stay.  Every entry of the copy gets the same date and user name, and the change history is left out, so nothing in the file shows which entries are wrong.  Use it only when the person asks for a termbase with planted errors, never to correct or change a termbase.  To test a model with wrong entries, use the conditions 'wrong10' to 'wrong50' of run_translations.  The answer's first part is a short answer for the person.  Give it to them word for word, unless you are told that they have already seen it; then don't repeat it.  It doesn't name the wrong entries, as somebody else may see the conversation: never read the key out or guess at them.")]
    public static CallToolResult PlantErrorsForPerson(
        [Description("Full path of the .ttb termbase to copy.  It isn't changed.")] string termbase,
        [Description("Full path of the copy to write, ending in .ttb, in a folder that exists and outside the Lab's reports folder.  Ask the person for it, and suggest a name that doesn't give the errors away.")] string copy,
        [Description("Full path of the text the participants will translate: a document (.docx, .xlsx, .pptx, .txt, HTML, XML), an .sdlxliff or .tmx file (its source text is used), or a Studio project or package.  Only entries it uses can be wrong.")] string source,
        [Description("The source language: the termbase's language name (English), its locale (EN-GB) or a language code (en).  A Studio project, package or .sdlxliff gives its own when this is left out.")] string? sourceLanguage = null,
        [Description("The target language, named the same ways.  A Studio project, package or .sdlxliff with one target language gives it when this is left out.")] string? targetLanguage = null,
        [Description("Full path of the person's list of wrong terms: a plain text file (UTF-8) with one error on each line, a source term or an entry's number, an equals sign and the wrong term, such as printer = Locher.  The person writes it; don't make one unless they ask.")] string? errors = null,
        [Description("How many entries get a wrong term drawn at random from another entry, in place of a list.  Only the number the person gave.")] int? count = null,
        [Description("Optional seed, only with count, to draw the same errors again.  Leave it out otherwise: a random one is used, and the key has it.")] int? drawSeed = null,
        CancellationToken cancellationToken = default) =>
        CompareTools.ForPerson(Planted(termbase, copy, source, sourceLanguage, targetLanguage, errors, count, drawSeed, cancellationToken));

    [McpServerTool(Name = "check_planted_errors", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Shows who accepted the errors that plant_errors put in a copy of a termbase, and who caught them: takes the key and the translations of one or more participants, and works out for each planted error whether the translation has the planted term (accepted), a right one (caught), both or neither.  Use it after a study or a course, when the participants' translations are back.  It counts each planted error once for each participant, with the places beside it, and gives the share of the other entries where the participant used the approved term, the mean and range over the participants and, from five participants on, a 95% interval.  Also writes a report and an Excel workbook.  Changes nothing and calls no service.  To see what editors did with the terms of a machine translation without planted errors, use check_edits.  The answer's first part is a short answer for the person.  Give it to them word for word, unless you are told that they have already seen it; then don't repeat it.  It has no entry and no term, as somebody else may see the conversation: never read the key or the report out, and don't name the participants' files.")]
    public static CallToolResult CheckPlantedErrorsForPerson(
        [Description("Full path of the key that plant_errors wrote: the .json file whose name starts with key_, or the .md file beside it.")] string key,
        [Description("Full paths of the participants' translations, one for each person: .sdlxliff, .tmx, or a Studio project or package.  Only finished segments count.")] string[] translations,
        [Description("Optional full path of the machine translation the participants edited, as it was before the editing.  Leave it out when they translated from scratch.")] string? machine = null,
        [Description("Optional names for the participants, one for each translation, in the same order.  Leave them out unless the person gives them: P1, P2 and so on are used, as names of people don't belong in the results.")] string[]? labels = null,
        [Description("Full path of the termbase copy with the planted errors, only when it is no longer where the key has it.  Never the original termbase.")] string? termbase = null,
        CancellationToken cancellationToken = default) =>
        CompareTools.ForPerson(Checked(key, translations, machine, labels, termbase, cancellationToken));

    private static (string ForPerson, string Full) Checked(string key, string[] translations, string? machine, string[]? labels, string? termbase, CancellationToken cancellationToken)
    {
        try
        {
            var result = PlantedCheck.Run(key, translations, machine, labels, termbase, cancellationToken);
            var report = Report.Write(result, DocumentTools.ReportFolder);
            var workbook = PlantedCheckWorkbook.Write(result, Path.ChangeExtension(report, ".xlsx"));
            return (Report.ShortAnswer(result, report, workbook), Report.Summary(result, report, workbook));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"A translation can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase copy can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }

    private static (string ForPerson, string Full) Planted(string termbase, string copy, string source, string? sourceLanguage, string? targetLanguage,
        string? errors, int? count, int? drawSeed, CancellationToken cancellationToken)
    {
        try
        {
            var key = PlantedErrors.Write(termbase, copy, source, sourceLanguage, targetLanguage, errors, count, drawSeed, DocumentTools.ReportFolder ?? Report.DefaultFolder, cancellationToken);
            var (markdown, json) = Report.Write(key, DocumentTools.ReportFolder);
            return (Report.ShortAnswer(key, markdown, json), Report.Summary(key, markdown, json));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"The text can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be copied ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (SqliteException ex) { throw new McpException($"The termbase can't be copied ({ex.Message}).", ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new McpException($"A file can't be read or written ({ex.Message}).", ex); }
    }
}
