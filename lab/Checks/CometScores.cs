using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VocabulaLab.Checks;

/// <summary>
/// COMET scores made outside the Lab: the text files <c>comet-score</c> reads, one segment a line, and the JSON file it
/// writes with <c>--to_json</c> (for each translation file, its segments' src, mt, ref and COMET).  A score is found by
/// the segment's texts, not its place, so one can't go to another segment.
/// </summary>
public sealed class CometScores
{
    public const string Source = "source.txt", Reference = "reference.txt", Output = "comet.json";
    private readonly Dictionary<(string, string, string?), double> _scores;

    private CometScores(Dictionary<(string, string, string?), double> scores) => _scores = scores;

    /// <summary>The segment's score, or null when the file has none for these texts.  A model without references writes no ref.</summary>
    public double? Of(string source, string translation, string reference)
    {
        var (s, t) = (Line(source), Line(translation));
        return _scores.TryGetValue((s, t, Line(reference)), out var x) || _scores.TryGetValue((s, t, null), out x) ? x : null;
    }

    public static CometScores Read(string path)
    {
        if (!File.Exists(path)) throw new CheckException($"There is no COMET file at {path}.");
        CheckException Wrong(string why) => new($"{Path.GetFileName(path)} isn't a file comet-score wrote with --to_json: {why}.");
        JsonObject files;
        try { files = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw Wrong("it has no translation files"); }
        catch (JsonException) { throw Wrong("it isn't JSON"); }

        var scores = new Dictionary<(string, string, string?), double>();
        foreach (var (name, node) in files)
        {
            if (node is not JsonArray segments) throw Wrong($"'{name}' isn't a list of segments");
            foreach (var s in segments)
            {
                if (Text(s, "src") is not { } source || Text(s, "mt") is not { } translation || Number(s) is not { } score)
                    throw Wrong($"a segment of '{name}' lacks its src, mt or COMET");
                scores.TryAdd((Line(source), Line(translation), Text(s, "ref") is { } r ? Line(r) : null), score);
            }
        }
        if (scores.Count == 0) throw Wrong("it has no scores");
        return new CometScores(scores);

        static string? Text(JsonNode? s, string name) => s is JsonObject o && o[name] is JsonValue v && v.TryGetValue<string>(out var x) ? x : null;
        static double? Number(JsonNode? s) => s is JsonObject o && o["COMET"] is JsonValue v && v.TryGetValue<double>(out var x) && double.IsFinite(x) ? x : null;
    }

    /// <summary>Writes the text files into a new folder; returns the command that scores them, to be run in it.</summary>
    public static string Export(string folder, IReadOnlyList<(string Source, string Reference)> segments, IReadOnlyList<(string Name, IReadOnlyList<string?> Texts)> translations)
    {
        Directory.CreateDirectory(folder);
        void Write(string name, IEnumerable<string?> lines) =>
            File.WriteAllText(Path.Combine(folder, name), string.Concat(lines.Select(l => Line(l ?? "") + "\n")), new UTF8Encoding(false));
        Write(Source, segments.Select(s => s.Source));
        Write(Reference, segments.Select(s => s.Reference));
        foreach (var (name, texts) in translations) Write(name, texts);
        return $"comet-score -s {Source} -r {Reference} -t {string.Join(" ", translations.Select(t => t.Name))} --to_json {Output}";
    }

    /// <summary>A segment on one line, its runs of white space as one space each.</summary>
    internal static string Line(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
