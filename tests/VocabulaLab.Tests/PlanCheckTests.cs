using System.Security;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>plan_experiment on a text, a termbase and translations made here, against figures worked out by hand.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class PlanCheckTests : IDisposable
{
    /// <summary>Nine entries with a preferred term, in the termbase's order.</summary>
    private static readonly (string En, string De)[] Terms =
    [
        ("printer", "Drucker"), ("power cable", "Netzkabel"), ("paper tray", "Papierfach"), ("scanner", "Abtaster"), ("fuse", "Sicherung"),
        ("keyboard", "Tastatur"), ("screen", "Bildschirm"), ("hinge", "Scharnier"), ("battery", "Akku"),
    ];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;

    public PlanCheckTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(_termbase, def);
        foreach (var (en, de) in Terms)
            if (en == "power cable") Add(tb, en, (de, "preferred"), ("Stromkabel", "admitted"));
            else Add(tb, en, (de, "preferred"));
        // No target term at all, so it can't be checked.
        Add(tb, "toner");
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static void Add(TtbTermbase tb, string en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(en);
        if (de.Length > 0)
        {
            var german = e.AddLanguage("German", "DE-DE");
            foreach (var (term, s) in de) german.AddTerm(term).AddField("Status", s);
        }
        tb.AddEntry(e, "test");
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>
    /// The text: a segment for each of the first <paramref name="entries"/> terms, the printer in two more (the same text
    /// twice), one with toner and one without a term.  With all nine: 13 segments, 11 places.
    /// </summary>
    private static List<(string En, string De)> Lines(int entries = 9) =>
    [
        .. Terms.Take(entries).Select(t => ($"Check the {t.En}.", $"Prüfen: {t.De}.")),
        ("The printer is ready.", "Der Drucker ist bereit."),
        ("Add toner.", "Toner nachfüllen."),
        ("The printer is ready.", "Der Drucker ist bereit."),
        ("Close the lid.", "Schließen Sie den Deckel."),
    ];

    private string Text(int entries = 9)
    {
        var path = Path.Combine(_folder, $"guide{entries}.txt");
        File.WriteAllLines(path, Lines(entries).Select(l => l.En));
        return path;
    }

    private string Tmx(string name, IEnumerable<(string En, string? De)> lines)
    {
        var path = Path.Combine(_folder, name);
        var units = string.Concat(lines.Select(l =>
            $"<tu><tuv xml:lang=\"en-GB\"><seg>{SecurityElement.Escape(l.En)}</seg></tuv><tuv xml:lang=\"de-DE\"><seg>{SecurityElement.Escape(l.De ?? "")}</seg></tuv></tu>\n"));
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body>
            {units}</body></tmx>
            """);
        return path;
    }

    /// <summary>A translation with something else for the term in the segments at these places, counted from 0.</summary>
    private string Translation(string name, IEnumerable<int> wrong, int entries = 9) =>
        Tmx(name, Lines(entries).Select((l, i) => (l.En, (string?)(wrong.Contains(i) ? "Das Ding." : l.De))));

    private ExperimentPlan Plan(string source, params string[] translations) => PlanCheck.Run(source, _termbase, translations, "en", "de", cancel: Cancel);

    [Fact]
    public void The_text_and_the_termbase_alone()
    {
        var r = Plan(Text());

        Assert.Equal((13, 12, 1), (r.Segments, r.SegmentsWithTerms, r.WithoutTerm));
        Assert.Equal((9, 1, 11), (r.Entries.Count, r.Repeated, r.Places));
        Assert.Equal("toner", Assert.Single(r.Unchecked).Terms.Single().Term);
        // Six entries in one place each, of 11: 600 / 11.
        Assert.Equal(54.545, r.SmallestChange!.Value, 3);
        Assert.Null(r.Baseline);
        Assert.Equal(PlanResult.NotKnown, r.Result);

        var text = Report.Summary(r, null);
        Assert.Contains("Result: Not known yet: the text has 9 entries that can be checked", text);
        Assert.Contains("- Segments: 13; without a termbase term: 1.", text);
        Assert.Contains("- Entries that can be checked: 9; in two or more segments: 1.  Without a preferred target term, so left out: 1.", text);
        // The printer's 3 places and one each for the next two: 5 of 11.
        Assert.Contains("the three most frequent entries (printer, power cable, paper tray) have 45.5% of them", text);
        Assert.Contains("- The smallest change one run can show: +54.55 points", text);
        Assert.Contains("none given", text);
    }

    [Theory]
    [InlineData(0, PlanResult.NothingToImprove, "Nothing to improve")]
    [InlineData(5, PlanResult.TooFew, "Too few entries with room to improve: 5")]
    [InlineData(6, PlanResult.OnlyJust, "Only just enough entries with room to improve: 6")]
    [InlineData(8, PlanResult.OnlyJust, "Only just enough entries with room to improve: 8")]
    [InlineData(9, PlanResult.Enough, "Enough entries with room to improve, if the model follows the termbase: 9")]
    public void The_result_follows_the_entries_with_room(int room, PlanResult expected, string words)
    {
        var r = Plan(Text(), Translation("one.tmx", Enumerable.Range(0, room)));

        Assert.Equal(expected, r.Result);
        var b = r.Baseline!;
        Assert.Equal((11, room, room, room), (b.Places, b.Room, b.WithRoom.Count, b.RoomSegments));
        Assert.Equal((11 - room) / 11.0, b.Preferred!.Value, 9);
        Assert.Equal(100.0 * room / 11, b.MostRise!.Value, 9);
        Assert.Contains($"Result: {words}", Report.Summary(r, null));
        // Only a verdict that more runs could change suggests more translations.
        Assert.Equal(expected != PlanResult.Enough, Report.PlanResultText(r).Contains("Several runs usually have more entries with room than one", StringComparison.Ordinal));
    }

    /// <summary>The bands are the test's own: the fewest entries that can change with none worse, and with one worse.</summary>
    [Fact]
    public void The_bands_come_from_the_exact_test()
    {
        static double P(int better, int worse) => Statistics.SignFlip([.. Enumerable.Repeat(1, better), .. Enumerable.Repeat(-1, worse)])!.Value;

        Assert.Equal(6, EntryEffect.FewestToTell);
        Assert.True(P(5, 0) > 0.05);
        Assert.True(P(6, 0) <= 0.05);
        var r = Plan(Text());
        Assert.Equal((1, 6, 9), (r.Comparisons, r.Fewest, r.FewestWithOneWorse));
        Assert.True(P(7, 1) > 0.05);
        Assert.True(P(8, 1) <= 0.05);
    }

    [Theory] // Two comparisons need seven entries that change, or ten with one worse; four need eight and eleven.
    [InlineData(1, 6, PlanResult.OnlyJust, "Only just enough entries with room to improve: 6.  At least 6 have to improve")]
    [InlineData(2, 6, PlanResult.TooFew, "Too few entries with room to improve: 6, and the test by entry needs at least 7 that change")]
    [InlineData(2, 7, PlanResult.OnlyJust, "Only just enough entries with room to improve: 7.  At least 7 have to improve")]
    [InlineData(2, 9, PlanResult.OnlyJust, "Only just enough entries with room to improve: 9.")]
    [InlineData(4, 7, PlanResult.TooFew, "Too few entries with room to improve: 7, and the test by entry needs at least 8 that change")]
    [InlineData(20, 9, PlanResult.TextTooSmall, "Too few entries in the text: 9 can be checked, and the test by entry needs at least 10 that change")]
    public void Several_comparisons_need_more_entries_with_room(int comparisons, int room, PlanResult expected, string words)
    {
        var r = PlanCheck.Run(Text(), _termbase, [Translation("one.tmx", Enumerable.Range(0, room))], "en", "de", comparisons, Cancel);

        Assert.Equal(expected, r.Result);
        var fewest = EntryEffect.Fewest(comparisons);
        Assert.Equal(100.0 * fewest / 11, r.SmallestChange!.Value, 9);
        foreach (var output in new[] { Report.Summary(r, null), Report.Markdown(r) })
        {
            Assert.Contains(words, output);
            Assert.Contains($"points, {fewest} entries better in one place each and none worse.", output);
            Assert.Equal(comparisons > 1, output.Contains($"Comparisons: {comparisons}, corrected for one another, so the one with the smallest p needs {fewest} entries that change and not 6.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Several_translations_are_added_together_by_entry()
    {
        // Entries 1 to 5 in the first and 4 to 8 in the second: five each, eight together.
        var r = Plan(Text(), Translation("one.tmx", [0, 1, 2, 3, 4]), Translation("two.tmx", [3, 4, 5, 6, 7]));

        var b = r.Baseline!;
        Assert.Equal([5, 5], b.Translations.Select(t => t.EntriesWithRoom));
        Assert.Equal((22, 10, 8, 8), (b.Places, b.Room, b.WithRoom.Count, b.RoomSegments));
        Assert.Equal(PlanResult.OnlyJust, r.Result);
        Assert.Equal(["scanner", "fuse"], b.WithRoom.Take(2).Select(e => e.Entry.SourceTerms[0]));
        Assert.Equal([2, 2, 1, 1, 1, 1, 1, 1], b.WithRoom.Select(e => e.Room));
        Assert.Equal(600.0 / 22, r.SmallestChange!.Value, 9);

        var text = Report.Summary(r, null);
        Assert.Contains("- Entries with room in each translation on its own: 5, 5.", text);
        Assert.Contains("- The smallest change 2 runs can show: +27.27 points", text);
        Assert.Contains("- The most the share can rise: +45.5 points, in 8 of the text's 13 segments.", text);
        // Three entries with the most room: 2 + 2 + 1 of 10.
        Assert.Contains("The three entries with the most room have 50.0% of it.", text);
        Assert.DoesNotContain("Several runs usually", text);
    }

    [Fact]
    public void A_text_with_fewer_entries_than_the_test_needs_is_too_small_whatever_the_model_does()
    {
        Assert.Equal(PlanResult.TextTooSmall, Plan(Text(5)).Result);
        var r = Plan(Text(5), Translation("one.tmx", [0, 1, 2, 3, 4], 5));
        Assert.Equal(PlanResult.TextTooSmall, r.Result);
        Assert.Contains("Result: Too few entries in the text: 5 can be checked", Report.Summary(r, null));
        Assert.Equal(PlanResult.NotKnown, Plan(Text(6)).Result);
    }

    [Fact]
    public void A_text_without_an_entry_that_can_be_checked_has_no_figures_to_give()
    {
        var source = Path.Combine(_folder, "plain.txt");
        File.WriteAllLines(source, ["Close the lid.", "Add toner."]);
        var r = Plan(source, Tmx("plain.tmx", [("Close the lid.", "Schließen Sie den Deckel."), ("Add toner.", "Toner nachfüllen.")]));

        Assert.Equal(PlanResult.TextTooSmall, r.Result);
        Assert.Null(r.SmallestChange);
        Assert.Null(r.Baseline!.Preferred);
        Assert.Null(r.Baseline.MostRise);
        Assert.DoesNotContain("NaN", Report.Summary(r, null) + Report.Markdown(r));
    }

    [Fact]
    public void Segments_missing_untranslated_and_repeated()
    {
        // Without the power cable's segment, the paper tray's untranslated, and the second "The printer is ready." wrong.
        var lines = Lines().Select((l, i) => (l.En, De: i switch { 2 => null, 11 => "Das Ding ist bereit.", _ => l.De })).Where((_, i) => i != 1);
        var r = Plan(Text(), Tmx("part.tmx", lines));

        var b = r.Baseline!;
        var t = Assert.Single(b.Translations);
        Assert.Equal((1, 1, 9, 1, 1), (t.Absent, t.Untranslated, t.Places, t.Room, t.EntriesWithRoom));
        // Nothing is known about the two entries left out: they are neither right nor have room.
        Assert.Equal(7, b.Entries.Count);
        var printer = Assert.Single(b.WithRoom);
        Assert.Equal((3, 1), (printer.Places, printer.Room));
        Assert.Equal(["12"], printer.Segments);

        var text = Report.Summary(r, null);
        Assert.Contains("- Entries right everywhere: 6; with room to improve: 1; in no translated segment: 2.", text);
        Assert.Contains("- part.tmx lacks part of the text, which is left out: 1 segment not in it, 1 segment untranslated.", text);
    }

    [Fact]
    public void An_admitted_term_has_room_and_the_report_shows_what_is_there()
    {
        var r = Plan(Text(), Tmx("admitted.tmx", Lines().Select((l, i) => (l.En, (string?)(i switch { 1 => "Prüfen: Stromkabel.", 3 => "Das Ding.", _ => l.De })))));

        Assert.Equal(["power cable", "scanner"], r.Baseline!.WithRoom.Select(e => e.Entry.SourceTerms[0]));
        var text = Report.Summary(r, null);
        Assert.Contains("(power cable → Netzkabel), 1 of 1 place: Stromkabel (1)", text);
        Assert.Contains("(scanner → Abtaster), 1 of 1 place: none found (1)", text);

        var md = Report.Markdown(r);
        Assert.Contains("| power cable | Netzkabel | 1 | 1 | Stromkabel (1) | 2 |", md);
        Assert.Contains("## Entries that can't be checked", md);
        Assert.Contains("| toner |", md);
    }

    [Fact]
    public void An_sdlxliff_source_gives_its_own_languages()
    {
        var source = TestFiles.Sdlxliff(_folder, "guide.sdlxliff", "en-GB", "de-DE", [.. Lines().Select(l => (l.En, (string?)null))]);
        var r = PlanCheck.Run(source, _termbase, [Translation("one.tmx", [0, 1])], null, null, cancel: Cancel);

        Assert.Equal(("English (EN-GB)", "German (DE-DE)"), (r.SourceLanguage, r.TargetLanguage));
        Assert.Equal((13, 9, 2), (r.Segments, r.Entries.Count, r.Baseline!.WithRoom.Count));
    }

    [Fact]
    public void What_cant_be_planned_is_refused()
    {
        string Refused(string source, string? from, string? to, params string[] translations) =>
            Assert.Throws<CheckException>(() => PlanCheck.Run(source, _termbase, translations, from, to, cancel: Cancel)).Message;

        var one = Translation("one.tmx", [0]);
        Assert.StartsWith("Planning needs the source language", Refused(Text(), null, "de"), StringComparison.Ordinal);
        Assert.StartsWith("Planning needs the target language", Refused(Text(), "en", " "), StringComparison.Ordinal);
        Assert.StartsWith("The termbase has no language 'fr'", Refused(Text(), "en", "fr"), StringComparison.Ordinal);
        Assert.StartsWith("There is no document at", Refused(Path.Combine(_folder, "none.txt"), "en", "de"), StringComparison.Ordinal);
        // The same file twice, however its path is written, would count its places twice.
        Assert.StartsWith("one.tmx is given twice", Refused(Text(), "en", "de", one, Path.Combine(_folder, "x", "..", "ONE.tmx")), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("none.tmx can't be used as a translation.  There is no document at", Refused(Text(), "en", "de", Path.Combine(_folder, "none.tmx")), StringComparison.Ordinal);
        Assert.StartsWith("No segment of guide9.txt is translated in other.tmx", Refused(Text(), "en", "de", Tmx("other.tmx", [("Another text.", "Ein anderer Text.")])), StringComparison.Ordinal);
        Assert.Contains("have no term that can be checked", Refused(Text(), "en", "de", Tmx("lid.tmx", [("Close the lid.", "Schließen Sie den Deckel.")])));
        var empty = Path.Combine(_folder, "empty.txt");
        File.WriteAllText(empty, "\n");
        Assert.StartsWith("empty.txt has no source text", Refused(empty, "en", "de"), StringComparison.Ordinal);
        foreach (var comparisons in new[] { 0, 21 })
            Assert.StartsWith("The comparisons can be from 1 to 20", Assert.Throws<CheckException>(() =>
                PlanCheck.Run(Text(), _termbase, null, "en", "de", comparisons, Cancel)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tool_saves_the_report_and_passes_refusals_on()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var text = PlanTools.PlanExperiment(Text(), _termbase, [Translation("one.tmx", [0, 1, 2, 3, 4, 5]), " "], "en", "de", cancellationToken: Cancel);

        var report = Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder));
        Assert.StartsWith("plan_guide9", Path.GetFileName(report), StringComparison.Ordinal);
        Assert.Contains($"The full report: {report}", text);
        Assert.Contains("Result: Only just enough entries with room to improve: 6.", text);
        Assert.Contains("# Experiment plan: guide9.txt", File.ReadAllText(report));

        Assert.Contains("Planning needs the target language", Assert.Throws<McpException>(() =>
            PlanTools.PlanExperiment(Text(), _termbase, null, "en", null, cancellationToken: Cancel)).Message);
        Assert.Contains("Comparisons: 3, corrected for one another", PlanTools.PlanExperiment(Text(), _termbase, null, "en", "de", 3, Cancel));
    }
}
