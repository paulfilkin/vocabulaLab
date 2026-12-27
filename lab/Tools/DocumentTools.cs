using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Tools;

/// <summary>The document tools.  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class DocumentTools
{
    /// <summary>Where reports are written; tests point it at their own folder.</summary>
    internal static string? ReportFolder { get; set; }

    [McpServerTool(Name = "check_document", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Checks a document against a vocabula .ttb termbase.  Mode 'before' (a document being prepared for translation): which entries' source terms the document uses and in how many segments, as they are or inflected, the share of segments with at least one termbase term, each entry's preferred target term when a target language is given, the termbase readiness findings for the entries used, and the document's term candidates that no source term covers (vocabula's extraction, by frequency: terms to consider adding, not judged), most frequent first.  Documents: .docx, .xlsx, .pptx, .txt, HTML, XML, .sdlxliff and .tmx.  Mode 'after' (a translation, .sdlxliff or .tmx only, target language required): for each segment whose source has an entry's source term, whether the target used a preferred term as it is, inflected, an admitted term, or none (not used), the deprecated or superseded terms found, and the mixed entries, those in two or more segments with two or more preferred or admitted terms, or with one in some segments and none in others (something to look at, not errors); it also writes an Excel review workbook of those findings, where a person sets each one's MQM category and severity for summarise_review to score.  Mode 'target_only' (a translation without its source; the document is in the target language, and the source language isn't needed): which of the termbase's terms in that language it uses, by status (preferred, admitted, forbidden), the forbidden terms with their segments, and the entries found with more than one of their terms; it can't say what the translation should have used.  The document can also be a Trados Studio project (.sdlproj), project package (.sdlppx) or return package (.sdlrpx): its files in the target language are checked together, with project totals and figures per file (list_studio_projects lists the projects on this computer).  A Studio project, package or .sdlxliff file names its own languages: leave sourceLanguage and targetLanguage out and they are taken from it (the target only when it has one target language).  A file's languages match the termbase's by language whatever the region (en-GB against EN-US), and the result says when the regions differ.  Each returns the headline figures and the path of a Markdown report.  When the answer has a line that starts with 'Warning', always pass it on.  Ask the person for the document's and the termbase's full paths when they haven't given them.  'Not used' means the term wasn't found, not that the translation is wrong.")]
    public static string CheckDocument(
        [Description("Full path of the document, or of a Studio project or package.")] string document,
        [Description("Full path of the .ttb termbase.")] string termbase,
        [Description("The source language: the termbase's language name (English), its locale (EN-GB) or a language code (en).  Required for 'before' and 'after', unless the document is a Studio project, package or .sdlxliff, whose own source language is used; not used for 'target_only'.")] string? sourceLanguage = null,
        [Description("The target language, named the same ways: optional for 'before' (gives each entry's preferred target term), required for 'after' and 'target_only' (the translation's language).  A Studio project, package or .sdlxliff with one target language gives it when this is left out.")] string? targetLanguage = null,
        [Description("'before' (prepared for translation), 'after' (a translation's segment pairs) or 'target_only' (a translation without its source).")] string mode = "before",
        [Description("Mode 'before' only: how many of the document's term candidates that the termbase lacks to list, most frequent first (default 30; 0 leaves them out).")] int candidates = DocumentCheck.DefaultCandidates,
        CancellationToken cancellationToken = default)
    {
        var checkMode = mode.Trim().ToLowerInvariant() switch
        {
            "before" => CheckMode.Before,
            "after" => CheckMode.After,
            "target_only" => CheckMode.TargetOnly,
            _ => throw new McpException($"Unknown mode '{mode}': use before, after or target_only."),
        };
        try
        {
            if (checkMode == CheckMode.TargetOnly)
            {
                var only = TargetOnlyCheck.Run(document, termbase, targetLanguage, cancellationToken);
                return Report.Summary(only, Report.Write(only, ReportFolder));
            }
            if (checkMode == CheckMode.After)
            {
                var after = AfterCheck.Run(document, termbase, sourceLanguage, targetLanguage, cancellationToken);
                var report = Report.Write(after, ReportFolder);
                var workbook = ReviewWorkbook.Write(after, Path.ChangeExtension(report, ".xlsx"));
                return Report.Summary(after, report, workbookPath: workbook);
            }
            var result = DocumentCheck.Run(document, termbase, sourceLanguage, targetLanguage, checkMode, cancellationToken, candidates);
            var path = Report.Write(result, ReportFolder);
            return Report.Summary(result, path);
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"The document can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }
}
