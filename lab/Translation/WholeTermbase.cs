using System.Text.Json.Nodes;

namespace VocabulaLab.Translation;

/// <summary>An entry of the whole termbase: all its source terms, and the entry as <c>with</c> would send it.</summary>
public sealed record WholeEntry(IReadOnlyList<string> Sources, SegmentTerm Term);

/// <summary>
/// The terms of the condition <c>whole</c> (#94): every entry with a preferred target term, in the termbase's order, and
/// how many of them are found in the text.  Where nearly all are, a run can't show what the others do.
/// </summary>
public sealed record WholeTermbase(IReadOnlyList<WholeEntry> Entries, int InText)
{
    /// <summary>The most entries sent unless a run asks for more, as they go with every request: about 20,000 tokens at 40 an entry.</summary>
    public const int DefaultLimit = 500;
}

/// <summary>The whole termbase as <c>run.json</c> has it: the entries sent with each request, how many of them are in the text, and the terms as they are sent.</summary>
public sealed record WholeRecord(int Entries, int InText, JsonArray Terms);
