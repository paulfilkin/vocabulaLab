using System.Text.Json;
using System.Text.Json.Nodes;

namespace VocabulaLab.Translation;

/// <summary>An entry as it is sent with a segment: its number, which stays here, its source term, the one found in the segment where one is, and the target terms to use, to use only if no preferred one fits, and not to use.</summary>
public sealed record SegmentTerm(int Entry, string Source, IReadOnlyList<string> Preferred, IReadOnlyList<string> Admitted, IReadOnlyList<string> DoNotUse)
{
    /// <summary>The entry's definition and notes, which only <see cref="Condition.Definitions"/> sends; null for an entry with neither, and in a run without that condition.</summary>
    public EntryText? Text { get; init; }
}

/// <summary>A segment to translate: its number in the run (from 1), where it is, its source text and its terms in the termbase, which a condition sends or not.</summary>
public sealed record SourceUnit(int Number, string Location, string Source, IReadOnlyList<SegmentTerm> Terms)
{
    /// <summary>As many entries that have nothing to do with the segment (<see cref="UnrelatedTerms"/>); empty in a run without that condition.</summary>
    public IReadOnlyList<SegmentTerm> Unrelated { get; init; } = [];

    /// <summary>The segment's terms in the second termbase (<see cref="CleanedTermbase"/>); empty in a run without that condition.</summary>
    public IReadOnlyList<SegmentTerm> Cleaned { get; init; } = [];

    /// <summary>The translation to correct, which only <see cref="Condition.Repair"/> sends; null for a segment to translate.</summary>
    public string? Draft { get; init; }
}

/// <summary>
/// What the model is sent.  The system prompt is the same for every condition except for its paragraph on the
/// terminology (<see cref="Condition.Paragraph"/>), with the examples for the condition that sends some; the user
/// message is the batch as JSON, with the terms the condition sends with each segment, or once for all of them.  The reply
/// must be a JSON object from segment number to translation.
/// </summary>
public static class Prompt
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = global::System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string System(string source, string target, Condition condition, string? instructions, InflectionExamples? examples = null)
    {
        var text = $$"""
            You are a professional translator.  Translate each segment from {{source}} into {{target}}.
            Translate the whole segment, and only the segment: add nothing and leave nothing out.  Keep numbers, product names and placeholders as they are.
            The segments come in order from one document; use the ones around a segment as its context.
            Reply with a JSON object only, with no other text: each key is a segment's id, as a string, and its value is that segment's translation.  For example: {"1": "...", "2": "..."}.  Give one translation for every id.
            """;
        if (condition.Paragraph is { } paragraph) text += "\n" + paragraph;
        if (condition.SendsExamples && examples is not null) text += $"\n<examples>\n{examples.Text}\n</examples>";
        if (!string.IsNullOrWhiteSpace(instructions)) text += "\n" + instructions.Trim();
        return text;
    }

    /// <summary>The batch as JSON; the entries of <paramref name="whole"/> come first when the condition sends the whole termbase.</summary>
    public static string User(IReadOnlyList<SourceUnit> batch, Condition condition, WholeTermbase? whole = null)
    {
        var segments = new JsonArray();
        foreach (var unit in batch)
        {
            var segment = new JsonObject { ["id"] = unit.Number.ToString(global::System.Globalization.CultureInfo.InvariantCulture), ["text"] = unit.Source };
            if (unit.Draft is { } draft) segment["translation"] = draft;
            if (condition.Terms(unit) is { Count: > 0 } sent)
                segment["terms"] = new JsonArray(sent.Select(t => (JsonNode)Term(t, t.Source, condition.SendsDefinitions ? t.Text : null)).ToArray());
            segments.Add(segment);
        }
        var message = new JsonObject();
        if (condition.SendsWhole && whole is not null) message["terms"] = Terms(whole);
        message["segments"] = segments;
        return message.ToJsonString(Options);
    }

    /// <summary>The whole termbase as it is sent: an entry has the format of a segment's term, with a list of its source terms when it has several.</summary>
    internal static JsonArray Terms(WholeTermbase whole) =>
        new(whole.Entries.Select(e => (JsonNode)Term(e.Term, e.Sources is [var one] ? one : Array(e.Sources))).ToArray());

    private static JsonObject Term(SegmentTerm t, JsonNode source, EntryText? text = null)
    {
        var term = new JsonObject { ["source"] = source, ["preferred"] = Array(t.Preferred) };
        if (t.Admitted.Count > 0) term["admitted"] = Array(t.Admitted);
        if (t.DoNotUse.Count > 0) term["doNotUse"] = Array(t.DoNotUse);
        if (text?.Definition is { } definition) term["definition"] = definition;
        if (text?.Notes is { Count: > 0 } notes) term["notes"] = Array(notes);
        return term;
    }

    private static JsonArray Array(IReadOnlyList<string> items) => new(items.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());

    /// <summary>
    /// The translations in a reply, by segment number, when it has exactly the batch's numbers, each with text;
    /// otherwise null.  Text round the object, such as a code fence, is ignored.
    /// </summary>
    public static Dictionary<int, string>? Read(string reply, IReadOnlyList<SourceUnit> batch)
    {
        var start = reply.IndexOf('{');
        var end = reply.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        JsonObject? json;
        try
        {
            json = JsonNode.Parse(reply[start..(end + 1)]) as JsonObject;
        }
        catch (JsonException) { return null; }
        if (json is null || json.Count != batch.Count) return null;
        var result = new Dictionary<int, string>();
        foreach (var unit in batch)
        {
            if (json[unit.Number.ToString(global::System.Globalization.CultureInfo.InvariantCulture)] is not JsonValue value
                || !value.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text))
                return null;
            result[unit.Number] = text.Trim();
        }
        return result;
    }
}
