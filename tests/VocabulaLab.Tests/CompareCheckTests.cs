using System.IO.Compression;
using System.Reflection;
using System.Security;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>compare_translations: a translation that applies the termbase against one that doesn't, made here.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class CompareCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private readonly int _printer, _cable, _tray, _toner;

    public CompareCheckTests()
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
        _printer = Add(tb, "printer", ("Drucker", "preferred"), ("Printer", "deprecated"));
        _cable = Add(tb, "power cable", ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
        _tray = Add(tb, "paper tray", ("Papierfach", "preferred"));
        _toner = Add(tb, "toner", ("Toner", "admitted"));
    }

    private static int Add(TtbTermbase tb, string en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(en);
        var german = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        return tb.AddEntry(e, "test");
    }

    /// <summary>Applies the termbase; one segment untranslated, one only here.</summary>
    private string WithTermbase() => TestFiles.Sdlxliff(_folder, "with.sdlxliff", "en-GB", "de-DE",
        ("The printer is ready.", "Der Drucker ist bereit."),
        ("Connect the power cable.", "Schließen Sie das Netzkabel an."),
        ("Open the paper tray.", "Öffnen Sie das Papierfach."),
        ("The printer is ready.", "Der Drucker ist bereit."),
        ("Add toner.", "Toner nachfüllen."),
        ("Only in the first.", "Nur im ersten."),
        ("The power cable is long.", null),
        ("Check the power cable.", "Prüfen Sie das Netzkabel."));

    /// <summary>Doesn't apply it, as TMX; one segment only here.</summary>
    private string WithoutTermbase()
    {
        (string, string)[] units =
        [
            ("The printer is ready.", "Der Printer ist bereit."),
            ("Connect the power cable.", "Schließen Sie das Stromkabel an."),
            ("Open the paper tray.", "Öffnen Sie das Papierfach."),
            ("The printer is ready.", "Der Drucker ist bereit."),
            ("Add toner.", "Toner nachfüllen."),
            ("The power cable is long.", "Das Netzkabel ist lang."),
            ("Check the power cable.", "Prüfen Sie den Zustand des Netzkabels."),
            ("Only in the second.", "Nur im zweiten."),
        ];
        var tus = string.Concat(units.Select(u =>
            $"<tu><tuv xml:lang=\"en-GB\"><seg>{SecurityElement.Escape(u.Item1)}</seg></tuv><tuv xml:lang=\"de-DE\"><seg>{SecurityElement.Escape(u.Item2)}</seg></tuv></tu>\n"));
        var path = Path.Combine(_folder, "without.tmx");
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body>
            {tus}</body></tmx>
            """);
        return path;
    }

    private CompareResult Run(string? firstLabel = null, string? secondLabel = null) =>
        CompareCheck.Run(WithTermbase(), WithoutTermbase(), _termbase, "en", "de", firstLabel, secondLabel, TestContext.Current.CancellationToken);

    private static CompareFinding Finding(CompareResult r, string firstLocation, int entry) =>
        r.Findings.Single(f => f.FirstLocation == firstLocation && f.Entry == entry);

    [Fact]
    public void Compares_a_termbase_applied_translation_with_one_without()
    {
        var r = Run();

        Assert.Equal(7, r.Paired);
        Assert.Equal(["6"], r.OnlyInFirst);
        Assert.Single(r.OnlyInSecond);
        Assert.Equal(6, r.Findings.Count);
        Assert.Equal(3, r.Findings.Count(f => f.Differs));
        Assert.Equal((2, 1), (r.Findings.Count(f => f.Closer == 1), r.Findings.Count(f => f.Closer == 2)));
        Assert.Equal(new SideCounts(5, 0, 0, 0, 1, 0), r.FirstTotals);
        Assert.Equal(new SideCounts(3, 1, 1, 1, 0, 1), r.SecondTotals);
    }

    [Fact]
    public void Ranks_the_outcomes_on_each_side()
    {
        var r = Run();

        var printer = Finding(r, "1", _printer);
        Assert.Equal((TermOutcome.Used, TermOutcome.NotUsed), (printer.First.Outcome, printer.Second.Outcome));
        Assert.Equal(["Printer"], printer.Second.Forbidden);
        Assert.Equal(1, printer.Closer);
        Assert.Equal(1, Finding(r, "2", _cable).Closer);
        Assert.False(Finding(r, "3", _tray).Differs);
    }

    [Fact]
    public void Used_and_inflected_are_the_same_rank()
    {
        var f = Finding(Run(), "8", _cable);
        Assert.Equal((TermOutcome.Used, TermOutcome.Inflected), (f.First.Outcome, f.Second.Outcome));
        Assert.False(f.Differs);
    }

    [Fact]
    public void A_repeated_sentence_pairs_first_with_first()
    {
        var r = Run();

        Assert.True(Finding(r, "1", _printer).Differs);
        Assert.False(Finding(r, "4", _printer).Differs);
        Assert.NotEqual(Finding(r, "1", _printer).SecondLocation, Finding(r, "4", _printer).SecondLocation);
    }

    [Fact]
    public void An_untranslated_segment_counts_on_its_side()
    {
        var f = Finding(Run(), "7", _cable);
        Assert.Null(f.First.Outcome);
        Assert.Equal(TermOutcome.Used, f.Second.Outcome);
        Assert.Equal(2, f.Closer);
    }

    [Fact]
    public void Lists_entries_that_cant_be_checked_and_counts_per_entry()
    {
        var r = Run();

        Assert.Equal(_toner, Assert.Single(r.Unchecked).Entry);
        var cable = r.Entries.Single(e => e.Entry == _cable);
        Assert.Equal((3, 2, 1, 1), (cable.Segments, cable.Differing, cable.FirstCloser, cable.SecondCloser));
        Assert.Equal(_cable, r.Entries[0].Entry);
    }

    [Fact]
    public void The_report_names_the_translations()
    {
        var r = Run("with termbase", "without termbase");
        var path = Report.Write(r, Path.Combine(_folder, "reports"), new DateTime(2026, 12, 2, 18, 0, 0));

        Assert.Equal("compare_with_20261202-180000.md", Path.GetFileName(path));
        var text = File.ReadAllText(path);
        Assert.Contains("| | with termbase | without termbase |", text);
        Assert.Contains("| Used | 5 | 3 |", text);
        Assert.Contains("not used; forbidden: Printer", text);
        Assert.Contains("Only in with termbase: 6", text);
        Assert.Contains("not a judgement of the translation", text);
        Assert.Equal(("with.sdlxliff", "without.tmx"), (Run().FirstLabel, Run().SecondLabel));
    }

    /// <summary>The baseline first: the translation without the termbase, then the one with it.</summary>
    private CompareResult RunBaseline() =>
        CompareCheck.Run(WithoutTermbase(), WithTermbase(), _termbase, "en", "de", "without termbase", "with termbase", TestContext.Current.CancellationToken);

    [Fact]
    public void The_effect_gives_each_sides_rates_over_the_pairs_translated_on_both()
    {
        var e = RunBaseline().Effect;

        Assert.Equal((5, 0, 1), (e.Compared, e.UntranslatedFirst, e.UntranslatedSecond));
        Assert.Equal(0.6, e.First.Preferred!.Value, 6);
        Assert.Equal(0.8, e.First.Accepted!.Value, 6);
        Assert.Equal(0.2, e.First.Forbidden!.Value, 6);
        // The printer and the power cable are in two of the five; the paper tray is in one, so it isn't counted.
        Assert.Equal(2, e.Repeated);
        Assert.Equal((0, 1), (e.First.Consistent!.Value, e.First.Mixed!.Value));
        Assert.Equal(new SideRates(1, 1, 0, 1, 0), e.Second);
    }

    [Fact]
    public void An_entry_only_the_second_side_uses_counts_on_both()
    {
        // The second side starts to use Papierfach, in one of two segments: its consistent share mustn't fall for it.
        var first = TestFiles.Sdlxliff(_folder, "tray1.sdlxliff", "en-GB", "de-DE",
            ("Open the paper tray.", "Öffnen Sie das Fach."), ("The paper tray is empty.", "Das Fach ist leer."),
            ("Connect the power cable.", "Schließen Sie das Netzkabel an."), ("Check the power cable.", "Prüfen Sie das Netzkabel."));
        var second = TestFiles.Sdlxliff(_folder, "tray2.sdlxliff", "en-GB", "de-DE",
            ("Open the paper tray.", "Öffnen Sie das Papierfach."), ("The paper tray is empty.", "Das Fach ist leer."),
            ("Connect the power cable.", "Schließen Sie das Netzkabel an."), ("Check the power cable.", "Prüfen Sie das Netzkabel."));
        var r = CompareCheck.Run(first, second, _termbase, "en", "de", cancel: TestContext.Current.CancellationToken);

        Assert.Equal(2, r.Effect.Repeated);
        Assert.Equal((0.5, 0), (r.Effect.First.Consistent!.Value, r.Effect.First.Mixed!.Value));
        Assert.Equal((0.5, 0.5), (r.Effect.Second.Consistent!.Value, r.Effect.Second.Mixed!.Value));
        var (x, y) = Assert.Single(r.Mixed());
        Assert.Equal((_tray, true, true), (x.Entry, x.Never, y.Mixed));
        // An index only beside a mixed side: the first has no approved term at all.
        Assert.Contains($"| {_tray} | paper tray | 2 | none found (2) |  | Papierfach (1), none found (1) | 0.50 |", Report.Markdown(r));
    }

    [Fact]
    public void The_effect_counts_the_pairs_improved_worse_and_the_same()
    {
        var e = RunBaseline().Effect;
        Assert.Equal((2, 0, 3, 2), (e.Improved, e.Worse, e.Same, e.Net));
        Assert.Equal(40.0, TermEffect.Points(e.First.Preferred, e.Second.Preferred)!.Value, 6);
        Assert.Equal(-20.0, TermEffect.Points(e.First.Forbidden, e.Second.Forbidden)!.Value, 6);

        var reversed = Run().Effect;
        Assert.Equal((0, 2, 3, -2), (reversed.Improved, reversed.Worse, reversed.Same, reversed.Net));
        Assert.Equal(-40.0, TermEffect.Points(reversed.First.Preferred, reversed.Second.Preferred)!.Value, 6);
    }

    [Fact]
    public void The_effect_without_terms_has_no_rates()
    {
        var first = TestFiles.Sdlxliff(_folder, "plain1.sdlxliff", "en-GB", "de-DE", ("Good morning.", "Guten Morgen."));
        var second = TestFiles.Sdlxliff(_folder, "plain2.sdlxliff", "en-GB", "de-DE", ("Good morning.", "Hallo."));
        var r = CompareCheck.Run(first, second, _termbase, "en", "de", cancel: TestContext.Current.CancellationToken);

        Assert.Equal(new TermEffect(0, 0, 0, new SideRates(null, null, null, null, null), new SideRates(null, null, null, null, null), 0, 0, 0, 0), r.Effect);
        Assert.Contains("- Preferred term: n/a / n/a (n/a)", Report.Summary(r, null));
        Assert.Empty(r.ByEntry().Entries);
        Assert.DoesNotContain("by entry", Report.Summary(r, null), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("by entry", Report.Markdown(r), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_report_and_summary_give_the_effect()
    {
        var r = RunBaseline();
        var text = Report.Markdown(r);
        var summary = Report.Summary(r, null);

        Assert.Contains("## Terminology effect", text);
        Assert.Contains("with termbase against without termbase", text);
        Assert.Contains("left out as untranslated: without termbase 0, with termbase 1", text);
        Assert.Contains("| Preferred term | 60.0% | 100.0% | +40.0 points |", text);
        Assert.Contains("| With a forbidden term | 20.0% | 0.0% | -20.0 points |", text);
        Assert.Contains("| Consistent entries | 0.0% | 100.0% | +100.0 points |", text);
        Assert.Contains("| Mixed entries | 100.0% | 0.0% | -100.0 points |", text);
        Assert.Contains("shares of the 2 entries in two or more of those segments", text);
        Assert.Contains("| Mixed entries (segments translated on both sides) | 2 | 0 |", text);
        Assert.Contains($"| {_cable} | power cable | 2 | Stromkabel (1), Netzkabel (1) | 0.50 | Netzkabel (2) |  |", text);
        Assert.Contains($"- entry {_printer}, 2 segments: printer: without termbase forbidden: Printer (1), Drucker (1); with termbase Drucker (2)", summary);
        Assert.Contains("something to look at, not an error", summary);
        Assert.Contains("Pairs improved: 2; worse: 0; the same: 3; net +2.", text);
        Assert.Contains("- Preferred or admitted: 80.0% / 100.0% (+20.0 points)", summary);
        Assert.True(summary.IndexOf("Terminology effect", StringComparison.Ordinal) < summary.IndexOf("Totals over", StringComparison.Ordinal));
    }

    [Fact]
    public void The_change_by_entry_covers_the_pairs_translated_on_both()
    {
        var r = RunBaseline();
        var e = r.ByEntry();

        // The power cable's third segment is untranslated on one side; the paper tray is the same on both.
        Assert.Equal([(_printer, 2, 1), (_cable, 2, 1), (_tray, 1, 0)], e.Entries.Select(x => (x.Entry, x.Pairs, x.Net)));
        Assert.Equal(TermEffect.Points(r.Effect.First.Preferred, r.Effect.Second.Preferred)!.Value, e.Change!.Value, 9);
        // Of the 27 resamples, one is the tray three times (0 of 3) and eight are without it (half of the pairs).
        Assert.Equal((0.0, 50.0), e.Interval);
        Assert.Equal(0.5, e.P!.Value, 12);
        Assert.True(e.TooFew);

        var reversed = Run().ByEntry();
        Assert.Equal((-40.0, 0.5), (Math.Round(reversed.Change!.Value, 9), reversed.P!.Value));
        Assert.Equal((-50.0, 0.0), reversed.Interval);
    }

    [Fact]
    public void The_report_and_summary_give_the_change_by_entry()
    {
        var r = RunBaseline();
        var (text, summary) = (Report.Markdown(r), Report.Summary(r, null));

        foreach (var output in new[] { text, summary })
        {
            Assert.Contains("- Entries: 3; with a change in their share: 2 (higher 2, lower 0).", output);
            Assert.Contains("- Change: +40.0 points; 95% interval 0.0 to +50.0 points; exact sign-flip test p = 0.5.", output);
            Assert.Contains("- Too few entries to tell: 2 changed", output);
            Assert.Contains("The test decides, and the interval shows the size", output);
        }
        Assert.Contains("### By entry", text);
        Assert.Contains("| Entry | Source terms | Pairs | Net change in pairs | Part of the change |", text);
        Assert.Contains($"| {_cable} | power cable | 2 | +1 | +20.0 points |", text);
        Assert.DoesNotContain($"| {_tray} | paper tray | 1 | 0 |", text);
        Assert.Contains($"- Largest parts of the change: entry {_printer} (printer) +20.0 points, net +1 of 2 pairs; entry {_cable} (power cable) +20.0 points, net +1 of 2 pairs.", summary);
    }

    [Fact]
    public void The_tool_returns_the_summary_and_its_errors()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var cancel = TestContext.Current.CancellationToken;
        var text = CompareTools.CompareTranslations(WithTermbase(), WithoutTermbase(), _termbase, "en", "de", "with termbase", "without termbase", cancellationToken: cancel);

        Assert.Contains("Totals over the paired segments (with termbase / without termbase):", text);
        Assert.Contains("- Used: 5 / 3", text);
        Assert.Contains("The full report: " + DocumentTools.ReportFolder, text);
        Assert.Throws<McpException>(() => CompareTools.CompareTranslations(WithTermbase(), WithoutTermbase(), _termbase, "en", "fr", cancellationToken: cancel));
    }

    /// <summary>
    /// A person's translation: the printer once as a pronoun, once as the term; the cable's admitted term; the paper tray
    /// missing; the last segment untranslated.
    /// </summary>
    private string Reference() => TestFiles.Sdlxliff(_folder, "reference.sdlxliff", "en-GB", "de-DE",
        ("The printer is ready.", "Er ist bereit."),
        ("Connect the power cable.", "Schließen Sie das Stromkabel an."),
        ("The  printer is ready.", "Der Drucker ist bereit."),
        ("Add toner.", "Toner nachfüllen."),
        ("The power cable is long.", "Das Netzkabel ist lang."),
        ("Check the power cable.", null));

    private CompareResult RunBeside(string reference, string? first = null, string? second = null) =>
        CompareCheck.Run(first ?? WithoutTermbase(), second ?? WithTermbase(), _termbase, "en", "de", "without termbase", "with termbase",
            ReferenceTranslation.At(reference, _termbase, "en", "de"), TestContext.Current.CancellationToken);

    [Fact]
    public void The_reference_and_both_translations_are_scored_over_the_same_segments()
    {
        var r = RunBeside(Reference());
        var beside = r.Reference!;

        // The printer twice and the cable once: the tray isn't in the reference, the last cable is untranslated in it, and
        // the long cable is untranslated in the second translation.
        Assert.Equal([(0, _printer), (1, _cable), (3, _printer)], beside.Pairs.Select(p => (p.Segment, p.Finding.Entry)));
        Assert.Equal([r.Pairs[2].FirstLocation], beside.Absent);
        Assert.Equal([r.Pairs[6].FirstLocation], beside.Untranslated);
        Assert.Equal(new SideRates(1.0 / 3, 2.0 / 3, 1.0 / 3, 0, 1), beside.First);
        Assert.Equal(new SideRates(1, 1, 0, 1, 0), beside.Second);
        Assert.Equal(new SideRates(1.0 / 3, 2.0 / 3, 0, 0, 1), beside.Reference);

        // The first translation's shares are the reference's, not higher; a forbidden term is never "higher".
        var figures = r.Beside()!.Figures;
        Assert.DoesNotContain(figures, f => f.FirstHigher);
        Assert.Equal(["Preferred term", "Preferred or admitted", "Consistent entries"], figures.Where(f => f.SecondHigher).Select(f => f.Name));
    }

    [Fact]
    public void The_entries_without_a_preferred_term_in_the_reference_are_listed_with_what_it_has()
    {
        var b = RunBeside(Reference()).Beside()!;

        Assert.Equal((1, 3), (b.Runs, b.Pairs));
        Assert.Equal([(_printer, 1, 0, 1), (_cable, 1, 0, 1)], b.Without.Select(e => (e.Entry, e.Pairs, e.First, e.Second)));
        Assert.Equal([null, "Stromkabel"], b.Without.Select(e => Assert.Single(e.Instead.Renderings).Term));
        Assert.All(b.Without, e => Assert.Single(e.Segments));
    }

    [Fact]
    public void A_reference_changes_nothing_else()
    {
        var (with, without) = (RunBeside(Reference()), RunBaseline());
        Assert.Null(without.Reference);
        Assert.Null(without.Beside());
        Assert.Equal((without.Effect, without.FirstTotals, without.SecondTotals), (with.Effect, with.FirstTotals, with.SecondTotals));

        // Without one, no line of the summary or the report is about a reference; with one, every other line is the same,
        // but for the summary's added and extra terms, which end with the reference's count.
        foreach (var (plain, beside) in new[] { (Report.Summary(without, null), Report.Summary(with, null)), (Report.Markdown(without), Report.Markdown(with)) })
        {
            Assert.DoesNotContain("reference", plain, StringComparison.OrdinalIgnoreCase);
            var lines = beside.Split('\n').ToList();
            var ended = 0;
            Assert.All(plain.Split('\n'), l => Assert.True(lines.Remove(l) || lines.RemoveAll(x => x.StartsWith(l + "; the reference has ", StringComparison.Ordinal)) == 1 && ++ended > 0, l));
            Assert.Equal(plain.StartsWith('#') ? 0 : 2, ended);
            Assert.Contains(lines, l => l.Contains("Beside the reference", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_sentence_repeated_more_often_than_in_the_reference_takes_its_last_translation()
    {
        var one = TestFiles.Sdlxliff(_folder, "one.sdlxliff", "en-GB", "de-DE", ("The printer is ready.", "Der Drucker ist bereit."));
        var r = RunBeside(one);
        Assert.Equal([3, 3], r.Reference!.Pairs.Select(p => p.Reference.Rank));
        Assert.Equal(5, r.Reference.Absent.Count);

        // An untranslated repeat keeps its place: the first sentence has no reference then, the second has.
        var second = TestFiles.Sdlxliff(_folder, "second.sdlxliff", "en-GB", "de-DE", ("The printer is ready.", null), ("The printer is ready.", "Der Drucker ist bereit."));
        r = RunBeside(second);
        Assert.Equal([3], r.Reference!.Pairs.Select(p => p.Segment));
        Assert.Equal([r.Pairs[0].FirstLocation], r.Reference.Untranslated);
    }

    [Fact]
    public void The_report_and_summary_show_the_reference()
    {
        var r = RunBeside(Reference());
        var (text, summary) = (Report.Markdown(r), Report.Summary(r, null));
        var (tray, last) = (r.Pairs[2].FirstLocation, r.Pairs[6].FirstLocation);

        Assert.Contains("| | Without termbase | With termbase | Reference |", text);
        Assert.Contains("| Preferred term | 33.3% | 100.0% | 33.3% |", text);
        Assert.Contains("| With a forbidden term | 33.3% | 0.0% | 0.0% |", text);
        Assert.Contains("### Where the reference has no preferred term", text);
        Assert.Contains($"| {_printer} | printer | Drucker | none found (1) | {r.Pairs[0].FirstLocation} | 0 of 1 | 1 of 1 |", text);
        Assert.Contains($"| {_cable} | power cable | Netzkabel | Stromkabel (1) | {r.Pairs[1].FirstLocation} | 0 of 1 | 1 of 1 |", text);
        Assert.Contains("Beside the reference (without termbase / with termbase / the reference), over the 3 segment and entry pairs translated in all three:", summary);
        Assert.Contains("- Preferred or admitted: 66.7% / 100.0% / 66.7%", summary);
        Assert.Contains($"entry {_printer} (printer → Drucker), 1 segment: none found (1); entry {_cable} (power cable → Netzkabel), 1 segment: Stromkabel (1).  None found means", summary);
        foreach (var output in new[] { text, summary })
        {
            Assert.Contains("Reference: " + Path.Combine(_folder, "reference.sdlxliff"), output);
            Assert.Contains("- Higher than the reference: with termbase (preferred term 100.0% against 33.3%, preferred or admitted 100.0% against 66.7%, consistent entries 100.0% against 0.0%).  That isn't necessarily better", output);
            Assert.Contains("- The reference has no preferred term in 2 of the 3 pairs.  In those pairs, the translations have it: without termbase 0 of 2; with termbase 2 of 2.", output);
            Assert.Contains($"1 segment not in the reference ({tray}); 1 segment untranslated in the reference ({last}).", output);
        }

        // One that has the preferred term everywhere has nothing to list, and no share can be higher.
        var full = RunBeside(TestFiles.Sdlxliff(_folder, "full.sdlxliff", "en-GB", "de-DE", ("Connect the power cable.", "Schließen Sie das Netzkabel an.")));
        Assert.Contains("- The reference has a preferred term in every one of these pairs.", Report.Markdown(full));
        Assert.DoesNotContain("Higher than the reference", Report.Markdown(full));
        Assert.DoesNotContain("Where the reference has no preferred term", Report.Markdown(full));
    }

    [Fact]
    public void A_reference_that_cant_be_used_is_refused()
    {
        string Refused(string reference, string? termbase = null) => Assert.Throws<CheckException>(() => CompareCheck.Run(WithoutTermbase(), WithTermbase(), termbase ?? _termbase,
            "en", "de", null, null, ReferenceTranslation.At(reference, termbase ?? _termbase, "en", "de"), TestContext.Current.CancellationToken)).Message;

        // One of the translations, however its path is written.
        Assert.Contains("is one of the translations compared", Refused(WithTermbase().ToUpperInvariant()));
        Assert.Contains("is one of the translations compared", Refused(Path.Combine(_folder, "x", "..", "without.tmx")));

        var french = TestFiles.Sdlxliff(_folder, "french.sdlxliff", "en-GB", "fr-FR", ("The printer is ready.", "L'imprimante est prête."));
        Assert.StartsWith("The reference can't be used.  french.sdlxliff is en-GB to fr-FR", Refused(french), StringComparison.Ordinal);
        var tmx = Path.Combine(_folder, "french.tmx");
        File.WriteAllText(tmx, File.ReadAllText(WithoutTermbase()).Replace("de-DE", "fr-FR", StringComparison.Ordinal));
        Assert.StartsWith("The reference can't be used.  The TMX file has no de-DE text.", Refused(tmx), StringComparison.Ordinal);
        Assert.StartsWith("The reference can't be used.  There is no document at", Refused(Path.Combine(_folder, "none.tmx")), StringComparison.Ordinal);
        Assert.StartsWith("The reference can't be used.", Refused(TestFiles.Sdlxliff(_folder, "empty.sdlxliff", "en-GB", "de-DE", ("The printer is ready.", null))), StringComparison.Ordinal);
        Assert.StartsWith("No segment that is in both translations is translated in other.sdlxliff",
            Refused(TestFiles.Sdlxliff(_folder, "other.sdlxliff", "en-GB", "de-DE", ("Another text.", "Ein anderer Text."), ("Open the paper tray.", null))), StringComparison.Ordinal);

        // A missing termbase isn't the reference's fault.
        Assert.StartsWith("There is no termbase at", Refused(Reference(), Path.Combine(_folder, "none.ttb")), StringComparison.Ordinal);
    }

    /// <summary>
    /// Of the five pairs translated on both sides, 3 without the termbase have the preferred term and 1 a forbidden one; with
    /// it all have the preferred.  The printer and the cable each gain one.  The reference has 1 of its 3 pairs.
    /// </summary>
    [Fact]
    public void The_short_answer_has_the_figures_the_warnings_and_the_paths()
    {
        Assert.Equal("""
            **'with termbase' against 'without termbase'** (6 segments)
            - Preferred term: 'without termbase' 60.0%, 'with termbase' 100.0%; change +40.0 points.  By entry: 2 changed, too few to tell.
            - Forbidden term: 'without termbase' 20.0%, 'with termbase' 0.0%.
            - Terms the source doesn't have: added 'without termbase' 0, 'with termbase' 0; extra 'without termbase' 0, 'with termbase' 0.
            - Beside the reference, preferred term: 'without termbase' 33.3%, 'with termbase' 100.0%, the reference 33.3%.  Higher than the reference isn't necessarily better.
            - Terms the source doesn't have, in the reference: added 0; extra 0, in 4 of the 6 segments.

            **Warnings**
            - Not compared, as they are in one of the files only: 1 segment in 'without termbase', 1 segment in 'with termbase'.
            - Left out, as they are untranslated: 1 segment in 'with termbase'.

            The review workbook: C:\reports\compare.xlsx.  **Give the reviewer the workbook only, not this answer or the report.**

            The full report: C:\reports\compare.md

            """.ReplaceLineEndings("\n"),
            Report.ShortAnswer(RunBeside(Reference()), @"C:\reports\compare.md", @"C:\reports\compare.xlsx"));
    }

    [Fact]
    public void The_short_answer_has_only_the_parts_there_is_something_for()
    {
        string File(string name, params (string, string?)[] segments) => TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", segments);
        CompareResult Compare(string first, string second) => CompareCheck.Run(first, second, _termbase, "en", "de", "a", "b", TestContext.Current.CancellationToken);

        // The same translation twice, without a reference, a workbook or a report.
        (string, string?)[] ready = [("The printer is ready.", "Der Drucker ist bereit.")];
        Assert.Equal("**'b' against 'a'** (1 segment)\n- Preferred term: 'a' 100.0%, 'b' 100.0%; no change.  By entry: none changed.\n"
            + "- Forbidden term: 'a' 0.0%, 'b' 0.0%.\n- Terms the source doesn't have: added 'a' 0, 'b' 0; extra 'a' 0, 'b' 0.\n",
            Report.ShortAnswer(Compare(File("a.sdlxliff", ready), File("b.sdlxliff", ready)), null));

        // Each translated a different segment, so there is nothing to compare or to review.
        var text = Report.ShortAnswer(Compare(File("c.sdlxliff", ("The printer is ready.", "Der Drucker ist bereit."), ("Open the paper tray.", null)),
            File("d.sdlxliff", ("The printer is ready.", null), ("Open the paper tray.", "Öffnen Sie das Papierfach."))), null, "review.xlsx");
        Assert.StartsWith("**'b' against 'a'** (0 segments)\n- No entry of the termbase is in the segments translated on both sides, so there are no shares to compare.\n- Terms", text);
        Assert.EndsWith("\n\n**Warnings**\n- Left out, as they are untranslated: 1 segment in 'a', 1 segment in 'b'.\n", text);
        Assert.DoesNotContain("n/a", text);
    }

    [Fact]
    public void The_tool_marks_the_short_answer_for_the_person_and_nothing_else()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "marked");
        var cancel = TestContext.Current.CancellationToken;
        var result = CompareTools.CompareTranslationsForPerson(WithoutTermbase(), WithTermbase(), _termbase, "en", "de", "without termbase", "with termbase", Reference(), cancel);
        var (report, workbook) = (Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "*.md")), Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "*.xlsx")));
        var parts = result.Content.Cast<TextContentBlock>().ToList();
        Assert.Equal(2, parts.Count);
        Assert.Equal([Role.User, Role.Assistant], parts[0].Annotations!.Audience!);
        Assert.Null(parts[1].Annotations);
        Assert.NotEqual(true, result.IsError);

        var compared = RunBeside(Reference());
        Assert.Equal(Report.ShortAnswer(compared, report, workbook), parts[0].Text);
        Assert.Equal(Report.Summary(compared, report, workbookPath: workbook), parts[1].Text);
        Assert.DoesNotContain("too few to tell", File.ReadAllText(report));

        // It is the tool that clients call, and an error is thrown as before, so it has no mark.
        Assert.Equal("compare_translations", typeof(CompareTools).GetMethod(nameof(CompareTools.CompareTranslationsForPerson))!.GetCustomAttribute<McpServerToolAttribute>()!.Name);
        Assert.Null(typeof(CompareTools).GetMethod(nameof(CompareTools.CompareTranslations))!.GetCustomAttribute<McpServerToolAttribute>());
        Assert.Throws<McpException>(() => CompareTools.CompareTranslationsForPerson(WithTermbase(), WithoutTermbase(), _termbase, "en", "fr", cancellationToken: cancel));
    }

    [Fact]
    public void The_tool_takes_a_reference_and_keeps_it_out_of_the_blind_workbook()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var cancel = TestContext.Current.CancellationToken;
        var text = CompareTools.CompareTranslations(WithoutTermbase(), WithTermbase(), _termbase, "en", "de", "without termbase", "with termbase", Reference(), cancel);
        Assert.Contains("- Preferred term: 33.3% / 100.0% / 33.3%", text);

        using (var zip = ZipFile.OpenRead(Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "*.xlsx"))))
            Assert.All(zip.Entries, e =>
            {
                using var reader = new StreamReader(e.Open());
                var part = reader.ReadToEnd();
                Assert.DoesNotContain("reference.sdlxliff", part);
                Assert.DoesNotContain("Er ist bereit.", part);
            });

        // An empty one is none, and a refusal reaches the model as an error it can act on.
        Assert.DoesNotContain("Beside the reference", CompareTools.CompareTranslations(WithoutTermbase(), WithTermbase(), _termbase, "en", "de", reference: " ", cancellationToken: cancel));
        Assert.Contains("one of the translations compared", Assert.Throws<McpException>(() =>
            CompareTools.CompareTranslations(WithoutTermbase(), WithTermbase(), _termbase, "en", "de", reference: WithTermbase(), cancellationToken: cancel)).Message);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
