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
    [Description("Scores a review workbook (.xlsx) that check_document's after mode wrote and a person has filled in: each finding's MQM category and severity, chosen in Excel.  Counts the findings by category and severity, lists the rows still to classify, and works out the MQM figures from the severity weights on the workbook's Settings sheet (by default Neutral 0, Minor 1, Major 5, Critical 25; 'Not an error' scores nothing): the penalty total, the penalty per 1,000 words, and the raw quality score 100 × (1 − penalty / evaluation word count), where the word count is the source words of the translated segments.  With a pass threshold, says pass or fail.  Returns the figures and the path of a Markdown report.  The score covers only the terminology findings listed for review, not the whole translation.  It also scores the blind review workbook compare_translations writes, once a person has set the MQM category and severity of each error in each version of each segment: it reveals which translation each version A and B was, and gives for each translation the errors by dimension and severity, the penalty, the penalty per 1,000 words and the quality score over the segments fully classified, then the second translation against the first: segments better, worse and the same, the mean penalty difference per segment with its 95% bootstrap confidence interval, an exact sign test, and the preferred-term shares from the term check.  When the interval includes 0, the review doesn't show a difference.  Last, the mean difference without each termbase entry's segments in turn, to show whether one entry carries the result: tell the person which entries stand out and the difference without them, or that none does.  Ask the person for the workbook's full path when they haven't given it; never fill in the categories or severities yourself.")]
    public static string SummariseReview(
        [Description("Full path of the review workbook (.xlsx).")] string workbook,
        [Description("Optional pass threshold for the quality score, from 0 to 100, such as 99.")] double? passThreshold = null)
    {
        try
        {
            if (ReviewSummary.IsComparison(workbook))
            {
                var compared = CompareReview.Run(workbook, passThreshold);
                return Report.Summary(compared, Report.Write(compared, DocumentTools.ReportFolder));
            }
            var result = ReviewSummary.Run(workbook, passThreshold);
            return Report.Summary(result, Report.Write(result, DocumentTools.ReportFolder));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (IOException ex) { throw new McpException($"The workbook can't be read ({ex.Message}).", ex); }
    }

    [McpServerTool(Name = "combine_reviews", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Puts several filled-in blind review workbooks of compare_translations together: more than one reviewer, run or text.  Use summarise_review for one workbook and for its errors by dimension.  Workbooks of the same two translations are reviewers of one comparison; comparisons that share most of their source segments are runs of one text; the result lists the grouping, so show it to the person.  Gives the mean penalty difference per segment (the second translation's minus the first's: below 0, the second is better) with its 95% bootstrap confidence interval, the segments better, worse and the same, and the exact sign test: overall, by text, by run and by reviewer, with all errors and without the terminology errors.  A segment's penalty is the mean of its reviewers and then of its runs.  When the interval includes 0, the reviews don't show a difference.  Overall and by text, it also gives the mean difference without each termbase entry's segments in turn, to show whether one entry carries the result: tell the person which entries stand out and the difference without them, or that none does.  For each pair of reviewers of one comparison it gives how often they gave the same verdict, Cohen's kappa, and how often they agreed on the direction where both saw a difference.  A segment counts only when every reviewer of that comparison has classified it; the others are listed.  Refuses workbooks with different languages or severity weights, or with nothing classified.  Returns the figures and the path of a Markdown report.  It can't tell a person's review from a model's: ask who filled in each workbook, and don't combine the two into one figure without saying so.  Ask the person for the full paths when they haven't given them.")]
    public static string CombineReviews(
        [Description("Full paths of the filled-in blind review workbooks (.xlsx), each once.")] string[] workbooks)
    {
        try
        {
            var result = CombinedReview.Run(workbooks);
            return Report.Summary(result, Report.Write(result, DocumentTools.ReportFolder));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (IOException ex) { throw new McpException($"A workbook can't be read ({ex.Message}).", ex); }
    }
}
