using System.ComponentModel;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The condition 'cleaned' (#125): which entries differ between the two termbases, what is sent, the runs that are refused, and the figures against both termbases, against values worked out by hand.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class CleanedTermbaseTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _original, _cleaned, _source;

    private static readonly string[] Sources =
        ["The printer is ready.", "Connect the power cable to the printer.", "Close the lid.", "Open the paper tray.", "Press the start button.", "The printer is a printing device."];

    /// <summary>An entry's English terms, and its German ones with their status.</summary>
    private sealed record Terms(string[] English, params (string Term, string Status)[] German);

    // The entries' numbers in both termbases, in the order they are added.
    private const int Printer = 1, Cable = 2, Tray = 3, Lid = 4, Start = 5;

    private static readonly Terms[] Original =
    [
        new(["printer", "printing device"], ("Drucker", "preferred"), ("Druckgerät", "preferred"), ("Printer", "deprecated")),
        new(["power cable"], ("Netzkabel", "preferred")),
        new(["paper tray"], ("Papierfach", "preferred")),
        new(["lid"], ("Deckel", "preferred")),
        new(["start button"], ("Starttaste", "admitted")), // No preferred term, so it isn't sent.
        new(["toner"], ("Toner", "preferred")), // Not in the text.
    ];

    private static readonly Terms[] Cleaned =
    [
        new(["printing device", "printer"], ("Printer", "deprecated"), ("Druckgerät", "preferred"), ("Drucker", "preferred")), // Another order only.
        new(["power cable"], ("Stromkabel", "preferred"), ("Netzkabel", "admitted")),
        new(["paper tray"], ("Papierfach", "preferred")), // Deleted below.
        new(["lid"], ("Deckel", "admitted")), // No longer sent.
        new(["start button"], ("Starttaste", "preferred")),
        new(["toner"], ("Farbpulver", "preferred")),
    ];

    public CleanedTermbaseTests()
    {
        Directory.CreateDirectory(_folder);
        DocumentTools.ReportFolder = _folder;
        _original = Termbase("Office.ttb", Original);
        _cleaned = Termbase("Office-cleaned.ttb", Cleaned, delete: Tray);
        _source = Guide("guide.sdlxliff", Sources);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        TranslateTools.Handler = null;
        TranslateTools.KeySource = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Termbase(string name, IReadOnlyList<Terms> entries, int? delete = null, (string Name, string Locale)? english = null, (string Name, string Locale)? german = null)
    {
        var (en, de) = (english ?? ("English", "EN-GB"), german ?? ("German", "DE-DE"));
        var path = Path.Combine(_folder, name);
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition(en.Name, en.Locale));
        def.Languages.Add(new IndexDefinition(de.Name, de.Locale));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated", "superseded"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(path, def);
        foreach (var terms in entries)
        {
            var e = Entry.New();
            var source = e.AddLanguage(en.Name, en.Locale);
            foreach (var term in terms.English) source.AddTerm(term);
            var target = e.AddLanguage(de.Name, de.Locale);
            foreach (var (term, state) in terms.German) target.AddTerm(term).AddField("Status", state);
            tb.AddEntry(e, "test");
        }
        if (delete is { } id) tb.DeleteEntry(id, "test");
        return path;
    }

    private string Guide(string name, params string[] sources) =>
        TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", sources.Select(s => (s, (string?)null)).ToArray());

    private PreparedRun Prepare(string? cleaned, string? source = null, params Condition[] conditions) =>
        TranslationRun.Prepare(source ?? _source, _original, null, null,
            new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, 2, 1, null)
            { Conditions = conditions.Length > 0 ? conditions : [Condition.With, Condition.Cleaned], CleanedTermbase = cleaned }, _ => null);

    private string Refused(string? cleaned, string? source = null, params Condition[] conditions) =>
        Assert.Throws<CheckException>(() => Prepare(cleaned, source, conditions)).Message;

    [Fact]
    public void Each_condition_is_sent_the_terms_of_its_own_termbase()
    {
        Assert.Equal((Condition.With.Paragraph, "with"), (Condition.Cleaned.Paragraph, Condition.Cleaned.ComparedWith));
        var run = Prepare(_cleaned);
        string Sent(Condition condition) => string.Join("\n", JsonNode.Parse(Prompt.User(run.Units, condition))!["segments"]!.AsArray().Select(s =>
            string.Join(" | ", (s!["terms"]?.AsArray() ?? []).Select(t => string.Join("; ", t!.AsObject().Select(p =>
                p.Value is JsonArray list ? $"{p.Key} {string.Join(", ", list.Select(x => x!.GetValue<string>()))}" : $"{p.Key} {p.Value}"))))));
        const string Same = "source printer; preferred Drucker, Druckgerät; doNotUse Printer", Turned = "preferred Druckgerät, Drucker; doNotUse Printer";
        Assert.Equal(string.Join("\n", Same, $"{Same} | source power cable; preferred Netzkabel", "source lid; preferred Deckel", "source paper tray; preferred Papierfach", "", Same), Sent(Condition.With));
        Assert.Equal(string.Join("\n", $"source printer; {Turned}", $"source printer; {Turned} | source power cable; preferred Stromkabel; admitted Netzkabel", "", "", "source start button; preferred Starttaste", $"source printing device; {Turned}"), Sent(Condition.Cleaned));

        // The printer has another order only, and the toner isn't in the text.
        var c = run.Cleaned!;
        Assert.Equal((_cleaned, TranslationRun.Sha256(_cleaned), "English (EN-GB)", "German (DE-DE)", 5), (c.Termbase, c.Sha256, c.SourceLanguage, c.TargetLanguage, c.InText));
        Assert.Equal([Cable], c.Changed);
        Assert.Equal([Tray, Lid], c.OnlyOriginal);
        Assert.Equal([Start], c.OnlyCleaned);
        Assert.Empty(c.NothingInCommon);
        // Without the condition, everything is as it was.
        var plain = Prepare(null, null, Condition.Without, Condition.With);
        Assert.Null(plain.Cleaned);
        Assert.Equal(Prompt.User(plain.Units, Condition.With), Prompt.User(run.Units, Condition.With));
    }

    [Theory]
    [InlineData(false, "power cable", "cable tie")] // One that isn't in the text.
    [InlineData(true, "cable", "power cable")] // One that is sent in the same segment instead of the other.
    [InlineData(true, "power cable", "printer")] // One that is in more segments.
    public void An_entry_with_another_source_term_has_changed_when_something_else_is_sent(bool changed, params string[] english)
    {
        var entries = Original.ToArray();
        entries[Cable - 1] = entries[Cable - 1] with { English = english };
        var path = Termbase("other.ttb", entries);
        if (changed) Assert.Equal([Cable], Prepare(path).Cleaned!.Changed);
        else Assert.StartsWith("No entry found in guide.sdlxliff differs between the two termbases", Refused(path));
    }

    [Theory]
    [InlineData("preferred", "Kabel", "admitted")]
    [InlineData("preferred", "Kabel", "superseded")]
    [InlineData("preferred", "Kabel", "preferred")]
    public void An_entry_with_another_target_term_of_any_status_has_changed(string status, string added, string addedStatus)
    {
        var entries = Original.ToArray();
        entries[Cable - 1] = new(["power cable"], ("Netzkabel", status), (added, addedStatus));
        Assert.Equal([Cable], Prepare(Termbase("other.ttb", entries)).Cleaned!.Changed);
    }

    [Fact]
    public void Runs_that_cannot_show_the_clean_up_are_refused()
    {
        Assert.Equal("The condition 'cleaned' needs a second termbase: give the full path of the cleaned .ttb termbase (cleanedTermbase), and the original one as termbase.", Refused(" "));
        Assert.Equal("The second termbase is only used in the condition 'cleaned', which this run doesn't have: name it in conditions beside 'with', or leave cleanedTermbase out.",
            Refused(_cleaned, null, Condition.Without, Condition.With));
        var none = Path.Combine(_folder, "none.ttb");
        Assert.Equal($"There is no termbase at {none}.", Refused(none));
        // The same file, and a copy of it under another name.
        const string Twice = "The two termbases are the same, so the condition 'cleaned' would be the same as 'with': give the cleaned one as cleanedTermbase, and the original one as termbase.";
        Assert.Equal(Twice, Refused(_original));
        var copy = Path.Combine(_folder, "copy.ttb");
        File.Copy(_original, copy);
        Assert.Equal(Twice, Refused(copy));
        Assert.Equal("The cleaned termbase french.ttb doesn't have both languages of the run, English (EN-GB) and German (DE-DE).  Its languages: English (EN-GB), French (FR-FR).",
            Refused(Termbase("french.ttb", Cleaned, german: ("French", "FR-FR"))));
        // The text has only the printer, whose terms are in another order, and the toner's change isn't in it.
        Assert.Equal("No entry found in same.sdlxliff differs between the two termbases, so the condition 'cleaned' would send the same terms as 'with': leave it out, or use a text with entries that the clean-up changed.",
            Refused(_cleaned, Guide("same.sdlxliff", "The printer is ready.")));
    }

    [Fact]
    public void Numbers_of_other_entries_are_refused_from_half_of_them_on()
    {
        // The same entries added in another order, as a new termbase from an export can have them: four of the five in the text aren't their own.
        var turned = Termbase("turned.ttb", [Original[4], Original[1], Original[0], Original[2], Original[3], Original[5]]);
        Assert.Equal("4 of the 5 entries in the text whose number is in both Office.ttb and turned.ttb have no term in common, so the numbers aren't those of the same entries.  vocabula gives an entry a new number when it adds it to a termbase, such as from an export.  Clean up a copy of the original .ttb file in vocabula, or import the cleaned entries into such a copy with \"Match entries with the same entry number\".",
            Refused(turned));

        // Two of the four in this text, which is half of them.
        var swapped = Termbase("swapped.ttb", [Original[0], Original[1], Original[3], Original[2], Original[4], Original[5]]);
        var four = Guide("four.sdlxliff", Sources[1], Sources[2], Sources[3]);
        Assert.StartsWith("2 of the 4 entries in the text whose number is in both ", Refused(swapped, four));
        // Two of five are fewer than half.
        var whole = Guide("whole.sdlxliff", [.. Sources, "The toner is empty."]);
        Assert.Equal([Tray, Lid], Prepare(swapped, whole).Cleaned!.NothingInCommon);
    }

    /// <summary>Two runs of 'without', 'with' and 'cleaned', and one of 'whole' beside them when asked for, whose files are those of 'with'.</summary>
    private string TwoRuns(string name = "two", bool cleaned = true, bool whole = false)
    {
        var folder = Path.Combine(_folder, "runs", name);
        Directory.CreateDirectory(folder);
        string[] plain = ["Der Drucker ist bereit.", "Schließen Sie das Netzkabel an den Drucker an.", "Schließen Sie den Deckel.", "Öffnen Sie das Papierfach.", "Drücken Sie den Startknopf.", "Der Drucker ist ein Gerät."];
        const string Current = "Schließen Sie das Stromkabel an den Drucker an.";
        void Write(int run, string condition, params (int Segment, string Text)[] changes)
        {
            var texts = plain.ToArray();
            foreach (var (segment, text) in changes) texts[segment - 1] = text;
            TmxWriter.Write(Path.Combine(folder, TranslationRun.FileName(run, condition)), "en-GB", "de-DE",
                Sources.Select((s, i) => new SourceUnit(i + 1, $"place {i + 1}", s, [])).ToList(), texts.Index().ToDictionary(t => t.Index + 1, t => t.Item), "test", "1");
        }
        foreach (var run in new[] { 1, 2 }) Write(run, "without", (1, "Der Printer ist bereit."), (3, "Schließen Sie die Klappe."));
        foreach (var condition in new[] { "with", "whole" })
        {
            Write(1, condition);
            Write(2, condition, (2, Current));
        }
        Write(1, "cleaned", (2, Current), (3, "Schließen Sie die Klappe."), (5, "Drücken Sie die Starttaste."));
        Write(2, "cleaned", (1, "Der Printer ist bereit."), (2, Current), (4, "Öffnen Sie die Papierschublade."));

        JsonObject Named(string condition, string? partner) => new() { ["name"] = condition, ["comparedWith"] = partner, ["systemPrompt"] = "" };
        var conditions = new List<JsonObject> { Named("without", null), Named("with", "without") };
        if (whole) conditions.Add(Named("whole", "with"));
        if (cleaned)
        {
            conditions.Add(Named("cleaned", "with"));
            conditions[^1]["cleaned"] = new JsonObject
            {
                ["termbase"] = _cleaned, ["sha256"] = TranslationRun.Sha256(_cleaned), ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
                ["inText"] = 5, ["changed"] = new JsonArray(Cable), ["onlyOriginal"] = new JsonArray(Tray, Lid), ["onlyCleaned"] = new JsonArray(Start), ["nothingInCommon"] = new JsonArray(),
            };
        }
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), new JsonObject
        {
            ["state"] = "done", ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = 2, ["source"] = "guide.txt",
            ["termbase"] = _original, ["termbaseSha256"] = TranslationRun.Sha256(_original),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
            ["conditions"] = new JsonArray([.. conditions]),
            ["files"] = new JsonArray([.. from run in new[] { 1, 2 } from c in conditions
                select (JsonNode)new JsonObject { ["file"] = TranslationRun.FileName(run, c["name"]!.GetValue<string>()), ["translated"] = 6, ["modelsReturned"] = new JsonObject { ["model-a"] = 1 } }]),
        }.ToJsonString());
        return folder;
    }

    private static void Same(double first, double second, FigureAcrossRuns figure)
    {
        Assert.Equal(first, figure.First!.Mean, 10);
        Assert.Equal(second, figure.Second!.Mean, 10);
        Assert.Equal(second - first, figure.Change!.Mean, 10);
    }

    [Fact]
    public void The_figures_against_both_termbases_match_values_worked_out_by_hand()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var r = RunsCheck.Run(folder, cancel: cancel);
        Assert.Empty(r.Warnings);
        Assert.Equal((_original, _cleaned), (r.Termbase, r.CleanedTermbase));
        Assert.Equal([("without", "with"), ("with", "cleaned")], r.Comparisons.Select(c => (c.Baseline, c.Condition)));

        var c = r.Comparisons[1];
        // The cleaned termbase has five places: the printer's three, the cable's and the start button's.
        Assert.All(c.Runs, x => Assert.Equal(5, x.Effect.Compared));
        Same((3 / 5.0 + 4 / 5.0) / 2, (5 / 5.0 + 3 / 5.0) / 2, c.Figures[0]);
        Assert.Equal([(Printer, 6, -1), (Cable, 2, 1), (Start, 2, 1)], c.ByEntry.Entries.Select(e => (e.Entry, e.Pairs, e.Net)));
        Assert.Equal(2, c.ByEntry.Comparisons);
        var u = c.Cleaned!;
        Assert.Equal(("cleaned", 4, 2.0), (u.Condition, u.Differing, u.Places.Mean));
        // The cable and the start button: none and one of two in 'with', two and one in 'cleaned'.
        Same(1 / 4.0, 3 / 4.0, u.Preferred);
        Assert.Equal([(Cable, 2, 1), (Start, 2, 1)], u.ByEntry.Entries.Select(e => (e.Entry, e.Pairs, e.Net)));
        Assert.Equal((50.0, 0.5, 1), (u.ByEntry.Change!.Value, u.ByEntry.P!.Value, u.ByEntry.Comparisons)); // 2 of the 4 sign patterns, and not corrected.
        // The original has six: the printer's three, and one each of the cable, the lid and the tray.
        Same((6 / 6.0 + 5 / 6.0) / 2, (4 / 6.0 + 3 / 6.0) / 2, u.Original[0]);
        Same((3 / 3.0 + 2 / 3.0) / 2, 1 / 3.0, u.PreferredInOriginal);

        // 'with' against 'without' is against the original, with the figures of the run without 'cleaned' but for the correction.
        var (plain, beside) = (RunsCheck.Run(TwoRuns("plain", cleaned: false), cancel: cancel), r.Comparisons[0]);
        Same(4 / 6.0, 11 / 12.0, beside.Figures[0]);
        Assert.Null(beside.Cleaned);
        Assert.Null(plain.CleanedTermbase);
        var alone = Assert.Single(plain.Comparisons);
        Assert.Equal(alone.Figures, beside.Figures);
        Assert.Equal(alone.Runs, beside.Runs);
        Assert.Equal((alone.ByEntry.Interval, alone.ByEntry.P), (beside.ByEntry.Interval, beside.ByEntry.P));
    }

    [Fact]
    public void With_another_baseline_only_the_comparisons_that_can_be_read_are_made()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns(whole: true);
        const string Left = "Both the termbase and the method differ, so a difference couldn't be put down to either.  'cleaned' is compared only with 'with' and 'without'.";
        var r = RunsCheck.Run(folder, baseline: "cleaned", cancel: cancel);
        Assert.Equal([("cleaned", "without"), ("cleaned", "with")], r.Comparisons.Select(c => (c.Baseline, c.Condition)));
        Assert.Equal([$"Not compared with 'cleaned': 'whole'.  {Left}"], r.Warnings);
        // The same figures the other way round, each against the cleaned termbase.
        Same(3 / 4.0, 1 / 4.0, r.Comparisons[1].Cleaned!.Preferred);
        Assert.NotNull(r.Comparisons[0].Cleaned);

        r = RunsCheck.Run(folder, baseline: "without", cancel: cancel);
        Assert.Equal([("with", false), ("whole", false), ("cleaned", true)], r.Comparisons.Select(c => (c.Condition, c.Cleaned is not null)));
        Assert.Empty(r.Warnings);
        // The note on what the check favours is about 'with', which was sent the old terms.
        Assert.DoesNotContain("favours", Report.Summary(r, null));
        r = RunsCheck.Run(folder, baseline: "whole", cancel: cancel);
        Assert.Equal(["without", "with"], r.Comparisons.Select(c => c.Condition));
        Assert.Equal([$"Not compared with 'whole': 'cleaned'.  {Left}"], r.Warnings);
        Assert.Null(r.CleanedTermbase);

        // A run with these two only.
        var path = Path.Combine(folder, TranslationRun.RecordName);
        var record = JsonNode.Parse(File.ReadAllText(path))!;
        record["conditions"]!.AsArray().RemoveAt(0);
        record["conditions"]!.AsArray().RemoveAt(0);
        File.WriteAllText(path, record.ToJsonString());
        Assert.Equal($"The run in {folder} has nothing to compare with 'whole'.  Not compared with 'whole': 'cleaned'.  {Left}",
            Assert.Throws<CheckException>(() => RunsCheck.Run(folder, baseline: "whole", cancel: cancel)).Message);
    }

    [Fact]
    public void The_answers_and_the_report_name_the_termbase_beside_each_comparison()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        const string Note = "Checking against the cleaned termbase favours 'cleaned' wherever a target term has changed, as 'with' wasn't sent the new one.  So the share shows whether the model followed the changes, not whether the translation is better: the blind review shows that.";
        var answer = CompareTools.CompareRuns(folder, cancellationToken: cancel);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "runs_two_*.md")));
        foreach (var text in new[] { answer, report })
        {
            Assert.Matches($@"\nOriginal termbase: {System.Text.RegularExpressions.Regex.Escape(_original)} *\nCleaned termbase: {System.Text.RegularExpressions.Regex.Escape(_cleaned)} *\n", text);
            Assert.Contains("Entries in the text that differ: 4 (1 changed, 2 only in the original, 1 only in the cleaned one).  Those only in the original have figures only against it.", text);
            Assert.Matches(@"\n- Entries that differ, with the cleaned termbase's preferred term: 'with' 25\.0% \([^)]+\), 'cleaned' 75\.0% \([^)]+\); change \+50\.0 points \([^)]+\)\n", text);
            Assert.Matches(@"\n- The change in their share, by entry: Entries: 2; with a change in their share: 2 [^\n]+ p = 0\.5\.  Too few entries to tell: [^\n]+  This is a test of its own: it isn't corrected for other comparisons\.\n", text);
            Assert.Matches(@"\n- Preferred term: 'with' 91\.7% \([^)]+\), 'cleaned' 58\.3% \([^)]+\); change -33\.3 points \([^)]+\)\n", text);
            Assert.Matches(@"\n- Entries that differ, with the original termbase's preferred term: 'with' 83\.3% \([^)]+\), 'cleaned' 33\.3% \([^)]+\); change -50\.0 points \([^)]+\)\n", text);
            Assert.Contains(Note, text);
        }
        Assert.Matches(@"\n- 'with' against 'without' \(original termbase\): 'without' 66\.7%, 'with' 91\.7%;", answer);
        Assert.Matches(@"\n- 'cleaned' against 'with' \(cleaned termbase\): 'with' 70\.0%, 'cleaned' 80\.0%;", answer);
        Assert.Matches(@"=== 'cleaned' against 'with' ===\nRuns compared: 2 of 2\.\nChecked against: the cleaned termbase\.\n", answer);
        Assert.Contains("\n- Changed, by entry number: 2.\n- Only in the original, by entry number: 3, 4.\n- Only in the cleaned one, by entry number: 5.\n", report);

        var brief = Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null);
        Assert.StartsWith("**'with' against 'without'** (2 runs, against the original termbase Office.ttb)\n", brief);
        Assert.Contains("\n**'cleaned' against 'with'** (2 runs, against the cleaned termbase Office-cleaned.ttb)\n- Preferred term: 'with' 70.0%, 'cleaned' 80.0%; change +10.0 points.", brief);
        Assert.EndsWith("\n- Entries in the text that differ: 4 (1 changed, 2 only in the original, 1 only in the cleaned one).  Those only in the original have figures only against it.\n"
            + "- Entries that differ, with the cleaned termbase's preferred term: 'with' 25.0%, 'cleaned' 75.0%.  By entry: 2 changed, too few to tell.\n"
            + "- Against the original termbase, preferred term: 'with' 91.7%, 'cleaned' 58.3%; of the entries that differ: 'with' 83.3%, 'cleaned' 33.3%.\n"
            + $"- **{Note}**\n", brief);

        // A run with one termbase has nothing about two.
        answer = CompareTools.CompareRuns(TwoRuns("plain", cleaned: false), cancellationToken: cancel);
        Assert.Contains($"\nTermbase: {_original}\n", answer);
        Assert.DoesNotContain("leaned", answer.Replace(_cleaned, "", StringComparison.Ordinal));
        Assert.DoesNotContain("Checked against", answer);
    }

    [Fact]
    public void Entries_that_are_only_in_the_original_have_no_share_against_the_cleaned_termbase()
    {
        var folder = TwoRuns();
        var path = Path.Combine(folder, TranslationRun.RecordName);
        var record = JsonNode.Parse(File.ReadAllText(path))!;
        record["conditions"]![2]!["cleaned"]!["changed"] = new JsonArray();
        record["conditions"]![2]!["cleaned"]!["onlyCleaned"] = new JsonArray();
        File.WriteAllText(path, record.ToJsonString());
        const string None = "\n- None of the entries that differ is in the cleaned termbase and in a segment translated on both sides, so they have no share against it.\n";
        var r = RunsCheck.Run(folder, cancel: TestContext.Current.CancellationToken);
        foreach (var text in new[] { Report.Summary(r, null), Report.Markdown(r), Report.ShortAnswer(r, null) })
        {
            Assert.Contains("Entries in the text that differ: 2 (2 only in the original).", text);
            Assert.Contains(None, text);
        }
    }

    [Fact]
    public void A_termbase_that_changed_or_moved_since_the_run_is_noticed()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        const string Rest = "the figures against it are against the termbase as it is now, not the terms the model was given.";
        const string First = "The original termbase has changed since the translations were made: " + Rest, Second = "The cleaned termbase has changed since the translations were made: " + Rest;
        void Change(string path, string term)
        {
            using var tb = TtbTermbase.Open(path);
            var e = Entry.New();
            e.AddLanguage("English", "EN-GB").AddTerm(term);
            tb.AddEntry(e, "test");
        }
        var (keptOriginal, keptCleaned) = (_original + ".kept", _cleaned + ".kept");
        File.Copy(_original, keptOriginal);
        File.Copy(_cleaned, keptCleaned);
        IReadOnlyList<string> Warnings() => RunsCheck.Run(folder, cancel: cancel).Warnings;
        void Restore(string kept, string path)
        {
            SqliteConnection.ClearAllPools();
            File.Copy(kept, path, overwrite: true);
        }

        Change(_original, "one");
        Assert.Equal([First], Warnings());
        Change(_cleaned, "two");
        Assert.Equal([First, Second], Warnings());
        Restore(keptOriginal, _original);
        Assert.Equal([Second], Warnings());
        Restore(keptCleaned, _cleaned);
        Assert.Empty(Warnings());

        // Moved: it has to be given, and then the figures are the same.
        var before = Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null);
        SqliteConnection.ClearAllPools();
        var moved = Path.Combine(_folder, "elsewhere", Path.GetFileName(_cleaned));
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.Move(_cleaned, moved);
        Assert.Equal($"There is no termbase at {_cleaned}, where the run had the cleaned one.  Give its path now (cleanedTermbase).",
            Assert.Throws<McpException>(() => CompareTools.CompareRuns(folder, cancellationToken: cancel)).Message);
        var r = RunsCheck.Run(folder, cleanedPath: moved, cancel: cancel);
        Assert.Empty(r.Warnings);
        Assert.Equal(before, Report.ShortAnswer(r, null));
        Assert.Contains($"\nCleaned termbase: {moved}\n", CompareTools.CompareRuns(folder, cleanedTermbase: moved, cancellationToken: cancel));

        var plain = WithoutCleaned(folder);
        Assert.Equal($"The run in {plain} has no condition 'cleaned', so it has no second termbase: leave cleanedTermbase out.",
            Assert.Throws<CheckException>(() => RunsCheck.Run(plain, cleanedPath: moved, cancel: cancel)).Message);
    }

    /// <summary>A copy of a run without its last condition.</summary>
    private static string WithoutCleaned(string folder)
    {
        var copy = folder + "-plain";
        Directory.CreateDirectory(copy);
        foreach (var file in Directory.GetFiles(folder)) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        var path = Path.Combine(copy, TranslationRun.RecordName);
        var record = JsonNode.Parse(File.ReadAllText(path))!;
        record["conditions"]!.AsArray().RemoveAt(2);
        File.WriteAllText(path, record.ToJsonString());
        return copy;
    }

    [Fact]
    public void The_reference_is_checked_against_the_termbase_of_each_comparison()
    {
        // It has the cable's new term: preferred in the cleaned termbase, and none in the original.
        var reference = TestFiles.Sdlxliff(_folder, "reference.sdlxliff", "en-GB", "de-DE", ("The printer is ready.", "Der Drucker ist bereit."),
            ("Connect the power cable to the printer.", "Schließen Sie das Stromkabel an den Drucker an."));
        var r = RunsCheck.Run(TwoRuns(), referencePath: reference, cancel: TestContext.Current.CancellationToken);
        Assert.Equal([2 / 3.0, 1.0], r.Comparisons.Select(c => c.Reference!.Figures[0].Reference!.Value));
    }

    [Fact]
    public async Task The_second_termbase_goes_through_the_tools()
    {
        var cancel = TestContext.Current.CancellationToken;
        // Its languages have other names, and the entries' numbers are the same.
        var cleaned = Termbase("clean.ttb", Cleaned, Tray, ("Englisch", "EN-GB"), ("Deutsch", "DE-DE"));
        var service = new StandIn();
        TranslateTools.Handler = service;
        TranslateTools.KeySource = _ => "test-key-not-a-real-one";
        string Start(string second, string? source = null, params string[] conditions) => TranslateTools.RunTranslations(source ?? _source, _original, "anthropic", "test-model", runs: 2, batchSize: 3,
            conditions: conditions.Length > 0 ? conditions : ["without", "with", "cleaned"], cleanedTermbase: second);
        var answer = Start(cleaned);
        Assert.Contains("\nCleaned termbase: 4 of the 5 entries in the text differ between the two termbases: 1 changed, 2 only in the original, 1 only in the cleaned one.  'cleaned' is sent the terms of clean.ttb.  With fewer than 6 such entries in the cleaned one, the test by entry can't show a difference in how often their preferred terms are used.",
            answer.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("Warning", answer);
        var id = answer.Split(' ')[2].TrimEnd(':');
        await TranslationJobs.Wait(TranslationJobs.Find(id)!);

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.RunsFolder, id, TranslationRun.RecordName)))!;
        Assert.Equal(_original, record["termbase"]!.GetValue<string>());
        var conditions = record["conditions"]!.AsArray();
        Assert.Null(conditions[1]!["cleaned"]);
        Assert.Equal(conditions[1]!["systemPrompt"]!.GetValue<string>(), conditions[2]!["systemPrompt"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(new JsonObject
        {
            ["termbase"] = cleaned, ["sha256"] = TranslationRun.Sha256(cleaned), ["sourceLanguage"] = "Englisch (EN-GB)", ["targetLanguage"] = "Deutsch (DE-DE)",
            ["inText"] = 5, ["changed"] = new JsonArray(Cable), ["onlyOriginal"] = new JsonArray(Tray, Lid), ["onlyCleaned"] = new JsonArray(CleanedTermbaseTests.Start), ["nothingInCommon"] = new JsonArray(),
        }, conditions[2]!["cleaned"]), conditions[2]!["cleaned"]!.ToJsonString());

        // The stand-in uses every term it is sent: against the cleaned termbase 'with' has the printer's only.
        var c = RunsCheck.Run(TranslateTools.FolderOf(id), cancel: cancel).Comparisons[1];
        Same(3 / 5.0, 1, c.Figures[0]);
        Same(0, 1, c.Cleaned!.Preferred);
        Same(1, 3 / 6.0, c.Cleaned.Original[0]);

        // Two entries that have changed places with each other, of five.
        var swapped = Termbase("swapped.ttb", [Original[0], Original[1], Original[3], Original[2], Original[4], Original[5]]);
        answer = Start(swapped, Guide("whole.sdlxliff", [.. Sources, "The toner is empty."]));
        Assert.Contains("Warning: 2 entries in the text have the same number in both termbases and no term in common (entry 3, 4).  They count as entries that differ, but each may be two different entries.", answer);
        await TranslationJobs.Wait(TranslationJobs.Find(answer.Split(' ')[2].TrimEnd(':'))!);

        var sent = service.Requests;
        Assert.Contains("needs a second termbase", Assert.Throws<McpException>(() => Start("")).Message);
        Assert.Contains("is only used in the condition 'cleaned'", Assert.Throws<McpException>(() => Start(cleaned, null, "without", "with")).Message);
        Assert.Equal(sent, service.Requests);
    }

    /// <summary>A client may cut a long description off, and this one has every condition: a new one has to fit in what it had before (#125).</summary>
    [Fact]
    public void The_description_of_run_translations_does_not_get_longer()
    {
        static int Length(ICustomAttributeProvider of) => ((DescriptionAttribute)of.GetCustomAttributes(typeof(DescriptionAttribute), false).Single()).Description.Length;
        var tool = typeof(TranslateTools).GetMethod(nameof(TranslateTools.RunTranslations))!;
        Assert.InRange(Length(tool), 1, 7026);
        Assert.InRange(Length(tool) + tool.GetParameters().Sum(Length), 1, 10022);
    }

    /// <summary>A service that puts the first preferred term of each entry it is sent into the source, and counts its requests.</summary>
    private sealed class StandIn : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            var reply = new JsonObject();
            foreach (var s in JsonNode.Parse(body["messages"]![0]!["content"]!.GetValue<string>())!["segments"]!.AsArray())
            {
                var text = s!["text"]!.GetValue<string>();
                foreach (var t in s["terms"]?.AsArray() ?? [])
                    text = text.Replace(t!["source"]!.GetValue<string>(), t["preferred"]![0]!.GetValue<string>(), StringComparison.Ordinal);
                reply[s["id"]!.GetValue<string>()] = text;
            }
            var answer = new JsonObject
            {
                ["model"] = "test-model",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = reply.ToJsonString() }),
                ["stop_reason"] = "end_turn",
                ["usage"] = new JsonObject { ["input_tokens"] = 100, ["output_tokens"] = 50 },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }
}
