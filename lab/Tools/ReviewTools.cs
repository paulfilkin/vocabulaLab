using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using VocabulaLab.Checks;

namespace VocabulaLab.Tools;

/// <summary>The review tools.  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class ReviewTools
{
    [McpServerTool(Name = "summarise_review", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Scores a review workbook (.xlsx) that check_document's after mode wrote and a person has filled in: each finding's MQM category and severity, chosen in Excel.  Counts the findings by category and severity, lists the rows still to classify, and works out the MQM figures from the severity weights on the workbook's Settings sheet (by default Neutral 0, Minor 1, Major 5, Critical 25; 'Not an error' scores nothing): the penalty total, the penalty per 1,000 words, and the raw quality score 100 × (1 − penalty / evaluation word count), where the word count is the source words of the translated segments.  With a pass threshold, says pass or fail.  Returns the figures and the path of a Markdown report.  The score covers only the terminology findings listed for review, not the whole translation.  Ask the person for the workbook's full path when they haven't given it; never fill in the categories or severities yourself.")]
    public static string SummariseReview(
        [Description("Full path of the review workbook (.xlsx).")] string workbook,
        [Description("Optional pass threshold for the quality score, from 0 to 100, such as 99.")] double? passThreshold = null)
    {
        try
        {
            var result = ReviewSummary.Run(workbook, passThreshold);
            return Report.Summary(result, Report.Write(result, DocumentTools.ReportFolder));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (IOException ex) { throw new McpException($"The workbook can't be read ({ex.Message}).", ex); }
    }
}
