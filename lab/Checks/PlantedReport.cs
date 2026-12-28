using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// The key of a termbase copy with planted errors (#140), as Markdown to read and JSON for a program, and the answers.  Which
/// entries are wrong is only in the key: the answers don't name them, as they are on screen and go to the Assistant's model.
/// </summary>
public static partial class Report
{
    private static readonly JsonSerializerOptions KeyJson = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Saves the key as key_, the copy's name and the time, .md and .json; returns both paths.</summary>
    public static (string Markdown, string Json) Write(PlantedKey k, string? folder = null, DateTime? now = null)
    {
        var path = Save("key_" + Path.GetFileName(k.Copy), Markdown(k), folder, now);
        var json = Path.ChangeExtension(path, ".json");
        using var writer = new StreamWriter(new FileStream(json, FileMode.CreateNew), new UTF8Encoding(false));
        writer.Write(JsonSerializer.Serialize(k, KeyJson));
        return (path, json);
    }

    public static string ShortAnswer(PlantedKey k, string keyPath, string jsonPath)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"**Termbase copy with planted errors written** ({WrongEntries(k.Errors.Count)})\n\n");
        sb.Append(Invariant, $"- The text, '{Path.GetFileName(k.Source)}', uses {EntryCount(k.EntriesInText)} of the termbase.\n");
        sb.Append(Invariant, $"- The wrong terms: {(k.List is null ? "drawn at random from other entries" : $"those of '{Path.GetFileName(k.List)}'")}.\n");
        sb.Append("- Which entries are wrong is only in the key.\n");
        sb.Append("\n**Before you hand it out**\n");
        var visible = k.Errors.Count(e => e.Visible.Count > 0);
        sb.Append(Invariant, $"- Read the key.  {(visible == 0 ? "No right term can still be seen in the copy." : $"For {WrongEntries(visible)}, a right term can still be seen somewhere in the copy.")}\n");
        sb.Append("- Give the participants the copy only, and tell them about the errors as your institution requires.\n");
        sb.Append("- Use the copy for the study only.\n");
        ShortWarnings(sb, k.Warnings);
        sb.Append(Invariant, $"\nThe copy: {k.Copy}\nThe key, for you only: {keyPath}\nThe key for a program: {jsonPath}\n");
        return sb.ToString();
    }

    private static string WrongEntries(int n) => n == 1 ? "1 wrong entry" : $"{Thousands(n)} wrong entries";

    public static string Summary(PlantedKey k, string keyPath, string jsonPath) => string.Create(Invariant,
        $"The copy: {k.Copy}\nThe key: {keyPath} and {jsonPath}\nThe original termbase, {k.Termbase}, wasn't changed.\nWhich entries are wrong isn't given here on purpose, as somebody else may see this conversation: the person reads the key.\n");

    /// <summary>The key to read.</summary>
    public static string Markdown(PlantedKey k)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Key to the planted errors: {Cell(Path.GetFileName(k.Copy))}\n\nFor the person who runs the study only.  Don't give it to the participants.\n\n| | |\n|---|---|\n");
        void Row(string name, string value) => sb.Append(Invariant, $"| {name} | {Cell(value)} |\n");
        Row("Copy", k.Copy);
        Row("Original termbase", k.Termbase);
        Row("Original termbase, SHA-256", k.TermbaseSha256);
        Row("Text", k.Source);
        Row("Text, SHA-256", k.SourceSha256);
        Row("Languages", $"{k.SourceLanguage} to {k.TargetLanguage}");
        Row("Segments", Thousands(k.Segments));
        Row("Entries the text uses", Thousands(k.EntriesInText));
        Row("Entries with a planted error", Thousands(k.Errors.Count));
        Row("The wrong terms", k.List ?? string.Create(Invariant, $"drawn at random, seed {k.Seed}"));
        Row("Made", string.Create(Invariant, $"{k.Made:yyyy-MM-dd HH:mm}, vocabulaLab {k.Lab}{CommitText(k.LabCommit)}"));
        if (k.Warnings.Count > 0)
        {
            sb.Append("\n## Warnings\n\n");
            foreach (var w in k.Warnings) sb.Append("- ").Append(Cell(w)).Append('\n');
        }

        static string List(IEnumerable<string> terms) => Cell(string.Join("; ", terms));
        sb.Append(Invariant, $"\n## The errors\n\n| Entry | Source terms | Segments | Planted term | Right terms taken out: preferred | Admitted | Forbidden terms that stay |{(k.List is null ? " Drawn from entry |" : "")}\n|---|---|---|---|---|---|---|{(k.List is null ? "---|" : "")}\n");
        foreach (var e in k.Errors)
            sb.Append(Invariant, $"| {e.Entry} | {List(e.SourceTerms)} | {e.Segments} | {Cell(e.Wrong)} | {List(e.Preferred)} | {List(e.Admitted)} | {List(e.Forbidden)} |{(e.From is { } from ? $" {from} |" : "")}\n");

        sb.Append("\n## What can give an error away\n\n### The right term's fields\n\nThe planted term has the fields of the term it replaces, such as its gender.  One that doesn't fit can give it away.\n\n");
        var kept = k.Errors.SelectMany(e => e.Kept.Select(f => (e.Entry, e.Wrong, Field: f))).ToList();
        if (kept.Count == 0) sb.Append("The terms replaced have no fields.\n");
        else
        {
            sb.Append("| Entry | Planted term | Field | Value |\n|---|---|---|---|\n");
            foreach (var (entry, wrong, f) in kept) sb.Append(Invariant, $"| {entry} | {Cell(wrong)} | {Cell(f.Name)} | {Cell(f.Value)} |\n");
        }
        sb.Append("\n### Right terms still in the copy\n\nThe tool doesn't change these.  An entry with the same source term shows the right answer beside the wrong one.\n\n");
        var visible = k.Errors.SelectMany(e => e.Visible.Select(v => (e.Entry, Place: v))).ToList();
        if (visible.Count == 0) sb.Append("There are none.\n");
        else
        {
            sb.Append("| Planted entry | Right term | Where it still is | Same source term |\n|---|---|---|---|\n");
            foreach (var (entry, v) in visible)
                sb.Append(Invariant, $"| {entry} | {Cell(v.Term)} | entry {v.Entry}, {(v.Field is null ? "a target term" : $"field {Cell(v.Field)}")} | {(v.SameSource ? "yes" : "no")} |\n");
        }
        sb.Append("\nEvery entry of the copy has the same date and user name, and the copy has no change history, so those don't show which entries are wrong.\n");
        return sb.ToString();
    }
}
