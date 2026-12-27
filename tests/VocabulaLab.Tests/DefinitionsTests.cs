using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The condition 'definitions' (#97): which definition and notes of an entry it sends, and the figures of the entries that have some, against values worked out by hand; its way through the tools is in <see cref="TranslationTests"/>.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class DefinitionsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _source;
    private readonly int _printer, _cable, _lid, _binding, _tray;

    private static readonly string[] Sources =
        ["The printer is ready.", "Connect the power cable to the printer.", "Close the cover.", "Open the paper tray."];

    public DefinitionsTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("French", "FR-FR"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        foreach (var name in new[] { "Definition", "Note", "Remark", "Usage note" }) def.Fields.Add(new FieldDefinition { Name = name });
        using var tb = TtbTermbase.Create(_termbase, def);
        // Something at every level, and French, which is neither of the languages.
        _printer = Add(tb, (e, en, de) =>
        {
            e.AddField("Definition", "The entry's own.");
            e.AddField("Note", "Office only.");
            e.AddField("Usage note", "Not a field that is recognised.");
            en.AddField("Definition", "A device\n  that prints.");
            en.AddField("Definition", "A second one.");
            en.AddField("Note", "Countable.");
            de.AddField("Definition", "Ein Gerät.");
            de.AddField("Note", "Allgemein.");
            var old = en.AddTerm("printing device");
            old.AddField("Definition", "On a term.");
            old.AddField("Note", "Of a term that isn't in the text.");
            en.AddTerm("printer").AddField("Note", "Not the person.");
            Term(de, "Drucker", "preferred").AddField("Note", "Der übliche Name.");
            Term(de, "Printer", "deprecated").AddField("Remark", "Avoid it.");
            var fr = e.AddLanguage("French", "FR-FR");
            fr.AddField("Definition", "Une machine.");
            fr.AddField("Note", "Une note.");
            fr.AddTerm("imprimante");
        });
        _cable = Add(tb, (e, en, de) =>
        {
            e.AddField("Definition", "It brings the power.");
            de.AddField("Definition", "Ein Kabel.");
            en.AddTerm("power cable");
            Term(de, "Netzkabel", "preferred");
        });
        // Two entries for "cover": one has only a note, the other only a definition, on its target term.
        _lid = Add(tb, (e, en, de) =>
        {
            e.AddField("Note", "Part of a device.");
            en.AddTerm("Cover");
            Term(de, "Klappe", "preferred");
        });
        _binding = Add(tb, (_, en, de) =>
        {
            en.AddTerm("cover");
            Term(de, "Umschlag", "preferred").AddField("Definition", "Der Karton um ein Buch.");
        });
        _tray = Add(tb, (e, en, de) =>
        {
            e.AddField("Usage note", "Not a field that is recognised.");
            en.AddTerm("paper tray");
            Term(de, "Papierfach", "preferred");
        });
        Add(tb, (e, en, de) => // Not in the text.
        {
            e.AddField("Definition", "A powder.");
            en.AddTerm("toner");
            Term(de, "Toner", "preferred");
        });
        _source = Guide("guide.sdlxliff", Sources);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static int Add(TtbTermbase tb, Action<Entry, LanguageGroup, LanguageGroup> fill)
    {
        var e = Entry.New();
        fill(e, e.AddLanguage("English", "EN-GB"), e.AddLanguage("German", "DE-DE"));
        return tb.AddEntry(e, "test");
    }

    private static TermGroup Term(LanguageGroup language, string text, string status)
    {
        var term = language.AddTerm(text);
        term.AddField("Status", status);
        return term;
    }

    private string Guide(string name, params string[] sources) =>
        TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", sources.Select(s => (s, (string?)null)).ToArray());

    private PreparedRun Prepare(string? source = null, params Condition[] conditions) =>
        TranslationRun.Prepare(source ?? _source, _termbase, null, null,
            new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, 2, 1, null)
            { Conditions = conditions.Length > 0 ? conditions : [Condition.With, Condition.Definitions] }, _ => null);

    [Fact]
    public void An_entry_has_one_definition_and_the_notes_of_both_languages()
    {
        var texts = Prepare().Units.SelectMany(u => u.Terms).DistinctBy(t => t.Entry).ToDictionary(t => t.Entry, t => t.Text);
        // The source language's own first, on one line; then the notes of the entry, the languages and the terms sent.
        Assert.Equal("A device that prints.", texts[_printer]!.Definition);
        Assert.Equal(["Office only.", "Countable.", "printer: Not the person.", "Allgemein.", "Drucker: Der übliche Name.", "Printer: Avoid it."], texts[_printer]!.Notes);
        // The entry's own comes before the target language's, and that one is better than none.
        Assert.Equal("It brings the power.", texts[_cable]!.Definition);
        Assert.Empty(texts[_cable]!.Notes);
        Assert.Equal("Der Karton um ein Buch.", texts[_binding]!.Definition);
        Assert.Null(texts[_lid]!.Definition);
        Assert.Equal(["Part of a device."], texts[_lid]!.Notes);
        Assert.Null(texts[_tray]);
    }

    [Theory]
    [InlineData("Definition", "The definition of a term is its language's.")]
    [InlineData("definitions", "Its name can be written in another way.")]
    public void A_definition_on_a_source_term_comes_before_the_entrys_own(string field, string text)
    {
        using (var tb = TtbTermbase.Open(_termbase))
            Add(tb, (e, en, de) =>
            {
                e.AddField("Definition", "The entry's own.");
                en.AddTerm("fuse").AddField(field, text);
                Term(de, "Sicherung", "preferred");
            });
        Assert.Equal(text, Prepare(Guide("fuse.sdlxliff", "Change the fuse.")).Units.Single().Terms.Single().Text!.Definition);
    }

    [Fact]
    public void Only_the_definitions_the_notes_and_the_sentence_about_them_are_added()
    {
        Assert.StartsWith(Condition.With.Paragraph + "  Where one has a \"definition\" or \"notes\", ", Condition.Definitions.Paragraph, StringComparison.Ordinal);
        Assert.Equal("with", Condition.Definitions.ComparedWith);

        var units = Prepare().Units;
        var with = Prompt.User(units, Condition.With);
        Assert.DoesNotContain("definition", with);
        Assert.DoesNotContain("notes", with);
        var sent = JsonNode.Parse(Prompt.User(units, Condition.Definitions))!;
        var (definitions, notes) = (new List<string>(), 0);
        foreach (var term in sent["segments"]!.AsArray().SelectMany(s => s!["terms"]?.AsArray() ?? []))
        {
            if (term!["definition"] is { } definition) definitions.Add(definition.GetValue<string>());
            notes += term["notes"]?.AsArray().Count ?? 0;
            term.AsObject().Remove("definition");
            term.AsObject().Remove("notes");
        }
        // The printer is in two segments.
        Assert.Equal(new[] { "A device that prints.", "A device that prints.", "Der Karton um ein Buch.", "It brings the power." }, definitions.Order(StringComparer.Ordinal));
        Assert.Equal(13, notes);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(with), sent));
        // The requests of 'with' are the same in a run that doesn't read the definitions.
        Assert.Equal(with, Prompt.User(Prepare(conditions: [Condition.Without, Condition.With]).Units, Condition.With));
    }

    [Fact]
    public void The_entries_with_a_definition_or_a_note_are_counted()
    {
        var texts = Prepare().Definitions!;
        // Five entries in six places: the printer is in two, and the tray has neither.
        Assert.Equal((5, 6), (texts.InText, texts.InTextPlaces));
        Assert.Equal((3, 2, 4, 5), (texts.WithDefinition, texts.WithNotes, texts.WithEither, texts.Places));
        Assert.Equal(2, texts.SharingSource); // "Cover" and "cover" are one term.
        // The printer's 21 + 12 + 10 + 24 + 10 + 26 + 18 characters twice, the cable's 20, the lid's 17 and the binding's 23.
        Assert.Equal(2 * 121 + 20 + 17 + 23, texts.Characters);
        Assert.Equal(new[] { _printer, _cable, _lid, _binding }.Order(), texts.Entries.Select(e => e.Entry));
        Assert.Equal(0, Prepare(Guide("printer.sdlxliff", "The printer is ready.")).Definitions!.SharingSource);

        var without = Prepare(conditions: [Condition.Without, Condition.With]);
        Assert.Null(without.Definitions);
        Assert.All(without.Units.SelectMany(u => u.Terms), t => Assert.Null(t.Text));
    }

    [Theory]
    [InlineData("Open the paper tray.")]
    [InlineData("Press start.")]
    public void A_text_without_a_definition_or_a_note_is_refused(string text) =>
        Assert.Equal("No entry found in none.sdlxliff has a definition or a note, so the condition 'definitions' would send the same terms as 'with': leave it out.  They are read from the fields named Definition, and Note, Comment or Remark.",
            Assert.Throws<CheckException>(() => Prepare(Guide("none.sdlxliff", text))).Message);

    /// <summary>Two runs of 'without', 'with' and 'definitions'.</summary>
    private string TwoRuns(int sharing = 2)
    {
        var folder = Path.Combine(_folder, "runs", "two");
        Directory.CreateDirectory(folder);
        string[] plain = ["Der Drucker ist bereit.", "Schließen Sie das Netzkabel an den Drucker an.", "Schließen Sie die Klappe.", "Öffnen Sie das Papierfach."];
        void Write(int run, string condition, params (int Segment, string Text)[] changes)
        {
            var texts = plain.ToArray();
            foreach (var (segment, text) in changes) texts[segment - 1] = text;
            TmxWriter.Write(Path.Combine(folder, TranslationRun.FileName(run, condition)), "en-GB", "de-DE",
                Sources.Select((s, i) => new SourceUnit(i + 1, $"place {i + 1}", s, [])).ToList(),
                texts.Index().ToDictionary(t => t.Index + 1, t => t.Item), "test", "1");
        }
        foreach (var run in new[] { 1, 2 }) Write(run, "without", (1, "Das Gerät ist bereit."));
        Write(1, "with");
        Write(2, "with", (2, "Schließen Sie das Kabel an den Drucker an."));
        // The cover is a book's in both runs, and the tray, which has no definition, is another word in the second.
        Write(1, "definitions", (3, "Schließen Sie den Umschlag."));
        Write(2, "definitions", (3, "Schließen Sie den Umschlag."), (4, "Öffnen Sie die Kassette."));

        JsonObject Named(string name, string? partner) => new() { ["name"] = name, ["comparedWith"] = partner, ["systemPrompt"] = "" };
        var condition = Named("definitions", "with");
        condition["definitions"] = new JsonObject
        {
            ["sharingSource"] = sharing,
            ["entries"] = new JsonArray([.. new[] { _printer, _cable, _lid, _binding }.Select(e => (JsonNode)new JsonObject { ["entry"] = e })]),
        };
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), new JsonObject
        {
            ["state"] = "done", ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = 2, ["source"] = "guide.txt",
            ["termbase"] = _termbase, ["termbaseSha256"] = TranslationRun.Sha256(_termbase),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
            ["conditions"] = new JsonArray(Named("without", null), Named("with", "without"), condition),
            ["files"] = new JsonArray([.. from run in new[] { 1, 2 } from name in new[] { "without", "with", "definitions" }
                select (JsonNode)new JsonObject { ["file"] = TranslationRun.FileName(run, name), ["translated"] = 4, ["modelsReturned"] = new JsonObject { ["model-a"] = 1 } }]),
        }.ToJsonString());
        return folder;
    }

    private static void Same(double first, double second, double change, FigureAcrossRuns figure)
    {
        Assert.Equal(first, figure.First!.Mean, 10);
        Assert.Equal(second, figure.Second!.Mean, 10);
        Assert.Equal(change, figure.Change!.Mean, 10);
    }

    [Fact]
    public void The_figures_of_the_entries_with_a_definition_or_a_note_match_values_worked_out_by_hand()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var comparisons = RunsCheck.Run(folder, cancel: cancel).Comparisons;
        Assert.Equal(["with", "definitions"], comparisons.Select(c => c.Condition));
        Assert.Null(comparisons[0].Definitions);
        var d = comparisons[1].Definitions!;
        // Five places in each run, without the tray's: 4 and 3 of them, and then 4 and 4.
        Assert.Equal(("definitions", 4, 2, 5.0), (d.Condition, d.Entries, d.SharingSource, d.Places.Mean));
        Same(0.7, 0.8, 0.1, d.Preferred);
        Assert.Equal([(_printer, 4, 0), (_cable, 2, 1), (_lid, 2, -2), (_binding, 2, 2)], d.ByEntry.Entries.Select(e => (e.Entry, e.Pairs, e.Net)));
        Assert.Equal(10, d.ByEntry.Change!.Value, 10);
        Assert.Equal(1, d.ByEntry.P!.Value, 10); // Every sign pattern of 1, 2 and 2 has a sum of at least 1.
        Assert.Equal(1, d.ByEntry.Comparisons);
        Assert.True(d.SomeLower);
        // Over all the entries, the tray's place counts too.
        Same(0.75, 0.75, 0, comparisons[1].Figures[0]);

        // The other way round, and against 'without', which has the printer in one place of two.
        d = RunsCheck.Run(folder, baseline: "definitions", cancel: cancel).Comparisons.Single(c => c.Condition == "with").Definitions!;
        Same(0.8, 0.7, -0.1, d.Preferred);
        Assert.True(d.SomeLower);
        d = RunsCheck.Run(folder, baseline: "without", cancel: cancel).Comparisons.Single(c => c.Condition == "definitions").Definitions!;
        Same(0.6, 0.8, 0.2, d.Preferred);

        // Now only the cable is different, and it is better with its definition.
        foreach (var run in new[] { 1, 2 }) File.Copy(Path.Combine(folder, "run1-with.tmx"), Path.Combine(folder, $"run{run}-definitions.tmx"), overwrite: true);
        foreach (var baseline in new[] { null, "definitions" })
        {
            d = RunsCheck.Run(folder, baseline: baseline, cancel: cancel).Comparisons.Single(c => c.Definitions is not null && c.Baseline != "without" && c.Condition != "without").Definitions!;
            Assert.Equal(_cable, Assert.Single(d.ByEntry.Changed).Entry);
            Assert.False(d.SomeLower);
        }
    }

    [Fact]
    public void The_answer_and_the_report_explain_a_lower_share()
    {
        DocumentTools.ReportFolder = _folder;
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var answer = CompareTools.CompareRuns(folder, cancellationToken: cancel);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "runs_two_*.md")));
        foreach (var text in new[] { answer, report })
        {
            Assert.Matches(@"\n- Entries that have a definition or a note, with the preferred term: 'with' 70\.0% \(60\.0 to 80\.0; [^)]+\), 'definitions' 80\.0% \([^)]+\); change \+10\.0 points \([^)]+\)\n", text);
            Assert.Matches(@"\n- The change in their share, by entry: Entries: 4; with a change in their share: 3 \(higher 2, lower 1\)\.  Change: \+10\.0 points; [^\n]+  This is a test of its own: it isn't corrected for other comparisons\.\n", text);
            Assert.Contains("'definitions' was sent the definitions or notes of 4 entries, in 5 places; 'with' was not.  'definitions' may leave out an entry where they show another sense, so a lower share isn't necessarily worse: the blind review shows whether the sense is right.  2 entries in the text share a source term with another one: where only one of them fits, the others count as without their preferred term.\n", text);
        }
        Assert.Equal(2, report.Split("\n### Entries with a definition or a note\n").Length);
        Assert.Contains("; 'without' was sent no terms at all.  ", CompareTools.CompareRuns(folder, baseline: "without", cancellationToken: cancel));

        const string Sharing = "\n- **2 entries in the text share a source term with another one.  Usually only one of them fits, so these shares can't reach 100%, and they don't show whether the sense is right.  The blind review does.**";
        const string Lower = "\n- **A lower share for an entry isn't necessarily worse: 'definitions' may leave it out where its definition or note shows another sense.  The blind review shows whether that was right.**\n";
        Assert.Contains("\n- Entries with a definition or a note (4), with the preferred term: 'with' 70.0%, 'definitions' 80.0%.  By entry: 3 changed, too few to tell." + Sharing + Lower,
            Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null));
        // The comparison without the definitions has neither.
        Assert.Equal(2, Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null).Split(Sharing).Length);
        // Nothing to explain when no entry has less.
        foreach (var run in new[] { 1, 2 }) File.Copy(Path.Combine(folder, "run1-with.tmx"), Path.Combine(folder, $"run{run}-definitions.tmx"), overwrite: true);
        var brief = Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null);
        Assert.Contains("\n- Entries with a definition or a note (4), with the preferred term: 'with' 70.0%, 'definitions' 80.0%.  By entry: 1 changed, too few to tell." + Sharing + "\n", brief);
        Assert.DoesNotContain("isn't necessarily worse: 'definitions'", brief);
        // Nor when no entry shares its source term.
        Assert.DoesNotContain("share a source term", Report.ShortAnswer(RunsCheck.Run(TwoRuns(sharing: 0), cancel: cancel), null));
    }
}
