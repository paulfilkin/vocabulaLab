using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Tools;

/// <summary>The tool for publishing an experiment.  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class PackTools
{
    [McpServerTool(Name = "write_results_pack", ReadOnly = true, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Writes the results of an experiment into a new folder that can be published, as an appendix or beside a paper, when the text and the termbase are confidential.  Takes one or more translation runs that run_translations made, usually one for each text, and optionally their filled-in blind review workbooks and a reference translation for each.  Calls no service.  The pack has the settings, the Lab's own prompts, the figures of compare_runs (entries by their number only), the reviews' scores, intervals and agreement as combine_reviews gives them, and SHA-256 checksums: Results.md to read, settings.json, and CSV files for a statistics program.  It never has the source or target text, terms, definitions, notes, examples, file names, paths, error messages, the termbase's own language names, or a reviewer's name or notes, and there is no option to keep them.  The person's own instructions to the model are left out too, and only their length is given, unless they ask for them (includeInstructions).  A model that isn't one of the standard OpenAI or Anthropic models at their own address can have a company's name in it: then nothing is written and the answer asks for the name to publish.  Put that question to the person and never choose the name yourself.  A new pack never replaces another.  The answer's first part is a short answer for the person: what is in the pack, what was left out, what to check before publishing, and its folder.  Give it to them word for word, unless you are told that they have already seen it; then don't repeat it.  Never tell them that the pack is safe to publish: they read it and decide.")]
    public static CallToolResult WriteResultsPackForPerson(
        [Description("The run IDs run_translations returned, or the full paths of the runs' folders, one or more.")] string[] runs,
        [Description("Optional full paths of the filled-in blind review workbooks (.xlsx) of these runs, in any order.  A workbook of another run is refused.")] string[]? reviews = null,
        [Description("Optional full paths of a person's translation of each run's source (.tmx, .sdlxliff or a Studio project): only its shares and checksum go in.  One for each run, in the same order, and an empty one for a run without.")] string[]? references = null,
        [Description("The names to publish the models under, one for each run, in the same order, and an empty one for a standard model.  Only names the person gave: the model's own, or another one such as 'a model trained on client data'.")] string[]? modelNames = null,
        [Description("Whether to put the person's own instructions to the model in the pack.  Only when they ask for it.")] bool includeInstructions = false,
        [Description("Optional name of the condition to compare all the others with, as in compare_runs.  Leave it out unless the person asks.")] string? baseline = null,
        [Description("Optional full paths of the .ttb termbases, one for each run, when they have moved since the runs; an empty one for a run whose termbase hasn't.")] string[]? termbases = null,
        [Description("Optional full paths of the cleaned .ttb termbases of runs with 'cleaned', the same way.")] string[]? cleanedTermbases = null,
        CancellationToken cancellationToken = default) =>
        CompareTools.ForPerson(Written(runs, reviews, references, modelNames, includeInstructions, baseline, termbases, cleanedTermbases, cancellationToken));

    private static (string ForPerson, string Full) Written(string[] runs, string[]? reviews, string[]? references, string[]? modelNames, bool includeInstructions,
        string? baseline, string[]? termbases, string[]? cleanedTermbases, CancellationToken cancellationToken)
    {
        try
        {
            var pack = ResultsPack.Run(runs.Select(TranslateTools.FolderOf).ToList(), reviews, references, modelNames, includeInstructions, termbases, cleanedTermbases, baseline, cancellationToken);
            var folder = ResultsPackWriter.Write(pack, DocumentTools.ReportFolder);
            return (Report.ShortAnswer(pack, folder), Report.Summary(pack, folder));
        }
        catch (CheckException ex) { throw new McpException(ex.Message, ex); }
        catch (SourceException ex) { throw new McpException($"A translation can't be read ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (TermbaseException ex) { throw new McpException($"A termbase can't be opened ({ex.Error}: {string.Join(", ", ex.Values)}).", ex); }
        catch (IOException ex) { throw new McpException($"A file can't be read or written ({ex.Message}).", ex); }
    }
}
