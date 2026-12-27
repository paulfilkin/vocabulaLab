using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Tools;

/// <summary>The termbase tools.  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class TermbaseTools
{
    [McpServerTool(Name = "check_termbase", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Checks a vocabula .ttb termbase against a collection of texts in one of its languages: which entries the texts use, how often, and which they never use.  Use it for a question about the termbase (which entries are never used, are the terms rare, which forbidden terms are still in use); use check_document for a question about one document, such as the terms it needs or a translation's use of them.  Texts are files (.docx, .xlsx, .pptx, .txt, HTML, XML, .sdlxliff, .tmx), folders, read with their subfolders, and Trados Studio projects and packages (.sdlproj, .sdlppx, .sdlrpx), in any mix; a bilingual file is read on the side that is in the language, and a document that is there twice, for example as .docx and as .sdlxliff, is read once.  Calls no service.  Returns, for the entries with a term in the language: how many are never found, found once, 2 to 9, 10 to 99 and 100 times or more; the share never found by the words in the shortest term, by the number of terms, for terms with a capital, a digit, or a bracket, slash or comma, and by part of speech, subject field and term type where the termbase has those fields; the terms never found or rare (at most 10 times in 4 million words, given only with 400,000 words or more); the entries found only by a deprecated or superseded term; the forbidden terms still in use, with how often the entry's preferred term is; the most frequent entries; and the files that weren't read, and why.  Every occurrence counts, in repeated segments too.  An entry that isn't found isn't a bad entry: never tell the person to delete entries because of this check.  Also writes a Markdown report with all the figures and an Excel workbook with a row for every entry.  The answer's first part is a short answer for the person: these figures in a few lines, the warnings and the paths.  Give it to them word for word, unless you are told that they have already seen it; then don't repeat it.  Answer their questions from the full text after it.  Ask the person for the texts' and the termbase's full paths, and the language, when they haven't given them.")]
    public static CallToolResult CheckTermbaseForPerson(
        [Description("The full path of the termbase (.ttb).")] string termbase,
        [Description("The full paths of the texts: files, folders, and Studio projects or packages, in any mix.")] string[] texts,
        [Description("The language to check, one of the termbase's: its name (English), its locale (EN-GB) or a language code (en).")] string language,
        CancellationToken cancellationToken = default) =>
        CompareTools.ForPerson(Checked(termbase, texts, language, cancellationToken));

    /// <summary>The full text of <see cref="CheckTermbaseForPerson"/>, without the short answer.</summary>
    public static string CheckTermbase(string termbase, string[] texts, string language, CancellationToken cancellationToken = default) =>
        Checked(termbase, texts, language, cancellationToken).Full;

    private static (string ForPerson, string Full) Checked(string termbase, string[] texts, string language, CancellationToken cancellationToken)
    {
        try
        {
            var result = TermbaseCheck.Run(termbase, texts, language, cancellationToken);
            var report = Report.Write(result, DocumentTools.ReportFolder);
            var workbook = TermbaseWorkbook.Write(result, Path.ChangeExtension(report, ".xlsx"));
            return (Report.ShortAnswer(result, report, workbook), Report.Summary(result, report, workbookPath: workbook));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"A text can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }
}
