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
    [Description("Checks a document against a vocabula .ttb termbase.  Mode 'before' (a document being prepared for translation): which entries' source terms the document uses and in how many segments, as they are or inflected, the share of segments with at least one termbase term, each entry's preferred target term when a target language is given, and the termbase readiness findings for the entries used.  Documents: .docx, .xlsx, .pptx, .txt, HTML, XML, .sdlxliff and .tmx.  Mode 'after' (a translation, .sdlxliff or .tmx only, target language required): for each segment whose source has an entry's source term, whether the target used a preferred term as it is, inflected, an admitted term, or none (not used), the deprecated or superseded terms found, and the entries rendered by more than one target term.  Both return the headline figures and the path of a Markdown report.  Ask the person for the document's and the termbase's full paths when they haven't given them.  'Not used' means the term wasn't found, not that the translation is wrong.")]
    public static string CheckDocument(
        [Description("Full path of the document.")] string document,
        [Description("Full path of the .ttb termbase.")] string termbase,
        [Description("The document's source language: the termbase's language name (English), its locale (EN-GB) or a language code (en).")] string sourceLanguage,
        [Description("The target language, named the same ways: optional for 'before' (gives each entry's preferred target term), required for 'after'.")] string? targetLanguage = null,
        [Description("'before' (prepared for translation) or 'after' (a translation's segment pairs).  'target_only' isn't built yet.")] string mode = "before",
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
            if (checkMode == CheckMode.After)
            {
                var after = AfterCheck.Run(document, termbase, sourceLanguage, targetLanguage, cancellationToken);
                return Report.Summary(after, Report.Write(after, ReportFolder));
            }
            var result = DocumentCheck.Run(document, termbase, sourceLanguage, targetLanguage, checkMode, cancellationToken);
            var path = Report.Write(result, ReportFolder);
            return Report.Summary(result, path);
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"The document can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"The termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
    }
}
