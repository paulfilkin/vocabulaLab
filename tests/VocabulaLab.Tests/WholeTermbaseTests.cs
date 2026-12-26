using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>What the condition 'whole' sends (#94), and the runs it refuses; its way through the tools is in <see cref="TranslationTests"/>.</summary>
public sealed class WholeTermbaseTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _source;
    private readonly int[] _sent;

    public WholeTermbaseTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        using var tb = Create(_termbase);
        var toner = Add(tb, ["toner"], ("Toner", "preferred"));
        var printer = Add(tb, ["printer", "printing device"], ("Drucker", "preferred"), ("Printer", "deprecated"));
        Add(tb, ["lever"]); // No target term, so it can't be sent.
        Add(tb, ["handle"], ("Griff", "deprecated")); // None that is preferred, so neither can this.
        Add(tb, [], ("Schraube", "preferred")); // No source term.
        var cable = Add(tb, ["power cable"], ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
        var lid = Add(tb, ["lid"], ("Gerätedeckel", "preferred"), ("Deckel", "preferred"));
        _sent = [toner, printer, cable, lid];
        // The printer's second term, the lid, the handle, which can't be sent, and a segment with nothing.
        _source = TestFiles.Sdlxliff(_folder, "guide.sdlxliff", "en-GB", "de-DE",
            ("The printing device is ready.", null), ("Close the lid with the handle.", null), ("Press start.", null));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static TtbTermbase Create(string path)
    {
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        return TtbTermbase.Create(path, def);
    }

    private static int Add(TtbTermbase tb, string[] en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        if (en.Length > 0)
        {
            var english = e.AddLanguage("English", "EN-GB");
            foreach (var term in en) english.AddTerm(term);
        }
        if (de.Length > 0)
        {
            var german = e.AddLanguage("German", "DE-DE");
            foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        }
        return tb.AddEntry(e, "test");
    }

    private PreparedRun Prepare(string? termbase = null, int? limit = null, params Condition[] conditions)
    {
        var settings = new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, 2, 3, null)
            { Conditions = conditions.Length > 0 ? conditions : [Condition.Without, Condition.With, Condition.Whole] };
        return TranslationRun.Prepare(_source, termbase ?? _termbase, null, null, limit is { } l ? settings with { MaxEntries = l } : settings, _ => null);
    }

    [Fact]
    public void Every_entry_with_a_preferred_term_is_sent_once_before_segments_without_terms()
    {
        var run = Prepare();
        // The termbase's order, whatever the text has; two of them are in it, one by its second source term.
        Assert.Equal(_sent, run.Whole!.Entries.Select(e => e.Term.Entry));
        Assert.Equal(2, run.Whole.InText);

        var expected = JsonNode.Parse("""
            {
              "terms": [
                { "source": "toner", "preferred": ["Toner"] },
                { "source": ["printer", "printing device"], "preferred": ["Drucker"], "doNotUse": ["Printer"] },
                { "source": "power cable", "preferred": ["Netzkabel"], "admitted": ["Stromkabel"] },
                { "source": "lid", "preferred": ["Gerätedeckel", "Deckel"] }
              ],
              "segments": [
                { "id": "1", "text": "The printing device is ready." },
                { "id": "2", "text": "Close the lid with the handle." }
              ]
            }
            """)!;
        var sent = Prompt.User(run.Units.Take(2).ToList(), Condition.Whole, run.Whole);
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(sent)), sent);
        Assert.Contains("Gerätedeckel", sent);
        // The terms are the start of the message, the same for the next segments.
        var next = Prompt.User(run.Units.Skip(2).ToList(), Condition.Whole, run.Whole);
        var start = sent[..sent.IndexOf("\"segments\"", StringComparison.Ordinal)];
        Assert.StartsWith(start, next);
        Assert.StartsWith("{\"terms\":[", start.ReplaceLineEndings("").Replace(" ", "", StringComparison.Ordinal));
    }

    [Fact]
    public void The_other_conditions_are_sent_as_they_are_without_it()
    {
        var (run, plain) = (Prepare(), Prepare(conditions: [Condition.Without, Condition.With]));
        Assert.Null(plain.Whole);
        foreach (var condition in new[] { Condition.Without, Condition.With })
            Assert.Equal(Prompt.User(plain.Units, condition), Prompt.User(run.Units, condition, run.Whole));
        // 'with' has the source term found in the segment, and the paragraphs differ in where the terms are.
        Assert.Contains("\"source\": \"printing device\"", Prompt.User(run.Units, Condition.With));
        const string rule = "use one of its \"preferred\"";
        static string From(Condition c) => c.Paragraph![c.Paragraph!.IndexOf(rule, StringComparison.Ordinal)..];
        Assert.Equal(From(Condition.With), From(Condition.Whole));
    }

    [Fact]
    public void More_entries_than_the_limit_or_none_are_refused_and_only_for_this_condition()
    {
        // 3 segments in requests of two, three times.
        Assert.StartsWith("The condition 'whole' would send 4 entries with each of its 6 requests, and the limit is 3,",
            Assert.Throws<CheckException>(() => Prepare(limit: 3)).Message);
        Assert.Equal(4, Prepare(limit: 4).Whole!.Entries.Count);
        Assert.Equal(500, Prepare().Settings.MaxEntries);
        Assert.Null(Prepare(limit: 1, conditions: [Condition.Without, Condition.With]).Whole);

        var empty = Path.Combine(_folder, "Empty.ttb");
        using (var tb = Create(empty)) Add(tb, ["lever"]);
        Assert.StartsWith("Empty.ttb has no entry with a preferred target term, so the condition 'whole' has nothing to send",
            Assert.Throws<CheckException>(() => Prepare(empty)).Message);
        Assert.Equal(3, Prepare(empty, conditions: [Condition.Without, Condition.With]).Units.Count);
    }
}
