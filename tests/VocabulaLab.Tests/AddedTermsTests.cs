using System.Globalization;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The preferred terms a translation has where its source doesn't, counted by hand in translations made here.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class AddedTermsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private readonly int _printer, _user, _cover, _lid;

    public AddedTermsTests()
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
        Add(tb, "power cable", ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
        _user = Add(tb, "user", ("Anwender", "preferred"));
        _cover = Add(tb, "cover", ("Abdeckung", "preferred"));
        _lid = Add(tb, "lid", ("Abdeckung", "preferred"));
        Add(tb, "sheet", ("Papier", "preferred"));
        Add(tb, "tray", ("Fach für Papier", "preferred"));
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static int Add(TtbTermbase tb, string en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(en);
        var german = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        return tb.AddEntry(e, "test");
    }

    /// <summary>The source, the first and the second translation, and a person's; a null is untranslated.</summary>
    private static readonly (string Source, string? First, string? Second, string? Reference)[] Text =
    [
        ("Switch it on.", "Schalten Sie ihn ein.", "Schalten Sie den Drucker ein.", "Schalten Sie den Drucker ein."),                      // 1: added in the second
        ("The printer is ready.", "Der Drucker ist bereit.", "Der Drucker ist bereit, wenn der Drucker leuchtet.", "Der Drucker ist bereit."), // 2: extra in the second, 2 for 1
        ("Check it.", "Prüfen Sie den Drucker.", "Prüfen Sie den Drucker genau.", null),                                                     // 3: added in both
        ("When in operation", "Im Betrieb", "Bei der Anwendung", "In Betrieb"),                                                              // 4: added in the second, inflected
        ("Close the lid.", "Schließen Sie die Abdeckung.", "Schließen Sie die Abdeckung.", "Schließen Sie die Abdeckung."),                  // 5: the lid's own term, though also the cover's
        ("Close it.", "Schließen Sie es.", "Schließen Sie die Abdeckung.", "Schließen Sie die Abdeckung."),                                  // 6: added in the second, for two entries
        ("Wait.", null, "Warten Sie auf den Drucker.", "Warten Sie."),                                                                       // 7: untranslated in the first
        ("Open the tray.", "Öffnen Sie das Fach.", "Öffnen Sie das Fach für Papier.", "Öffnen Sie das Fach für Papier."),                    // 8: Papier is inside the tray's term
        ("Two printers and one printer.", "Zwei Drucker und ein Drucker.", "Zwei Drucker und ein Drucker.", "Drei Drucker."),                // 9: twice in both
        ("Plug it in.", "Stecken Sie es ein.", "Schließen Sie das Stromkabel an.", "Stecken Sie es ein."),                                   // 10: an admitted term
        ("Load a sheet.", "Legen Sie Papier ein.", "Legen Sie ein Blatt ein.", "Legen Sie Papier ein."),                                     // 11: lost
    ];

    private string File(string name, Func<(string Source, string? First, string? Second, string? Reference), string?> target) =>
        TestFiles.Sdlxliff(_folder, name + ".sdlxliff", "en-GB", "de-DE", [.. Text.Select(t => (t.Source, target(t)))]);

    private string First() => File("first", t => t.First);
    private string Second() => File("second", t => t.Second);
    private string Reference() => File("reference", t => t.Reference);

    private CompareResult Run(string? reference = null) => CompareCheck.Run(First(), Second(), _termbase, "en", "de", "without", "with",
        ReferenceTranslation.At(reference, _termbase, "en", "de"), TestContext.Current.CancellationToken);

    [Fact]
    public void Counts_each_side_and_what_only_one_has()
    {
        var r = Run();

        Assert.Equal(["1", "2", "3", "4", "6"], r.Added.Select(p => p.Pair.FirstLocation));
        Assert.Equal(new AddedCounts(1, 0), r.AddedIn(first: true));
        Assert.Equal(new AddedCounts(4, 1), r.AddedIn(first: false));
        Assert.Equal(["1", "2", "4", "6"], r.Added.Where(p => p.First is null).Select(p => p.Pair.FirstLocation));
        Assert.DoesNotContain(r.Added, p => p.Second is null);
        Assert.Equal((1, 1), (r.Effect.Gained, r.Effect.Lost)); // the tray gained, the sheet lost
    }

    [Fact]
    public void An_extra_term_has_both_counts()
    {
        var p = Run().Added.Single(p => p.Extra);
        Assert.Equal(("2", _printer, 1, 2), (p.Pair.FirstLocation, p.Term.Entries.Single(), p.InSource, p.Second!.InTarget));
        Assert.Equal(["Drucker"], p.Second.Found);
        Assert.False(p.Second.Inflected);
    }

    [Fact]
    public void An_inflected_form_is_marked_and_an_entry_not_in_the_source_counts()
    {
        var p = Run().Added.Single(p => p.Pair.FirstLocation == "4");
        Assert.Equal((_user, "Anwender", 0), (p.Term.Entries.Single(), p.Term.Term, p.InSource));
        Assert.Equal(["Anwendung"], p.Second!.Found);
        Assert.True(p.Second.Inflected);
    }

    [Fact]
    public void Entries_that_share_a_term_are_one()
    {
        var p = Assert.Single(Run().Added, p => p.Term.Term == "Abdeckung"); // not in segment 5, where the source has lid
        Assert.Equal("6", p.Pair.FirstLocation);
        Assert.Equal([_cover, _lid], p.Term.Entries);
        Assert.Equal(["cover", "lid"], p.Term.SourceTerms);
    }

    [Fact]
    public void A_term_inside_anothers_counts_only_when_the_source_has_neither()
    {
        var with = TestFiles.Sdlxliff(_folder, "tray.sdlxliff", "en-GB", "de-DE", ("Open the tray.", "Öffnen Sie das Fach für Papier."), ("Open it.", "Öffnen Sie das Fach für Papier."),
            ("Open the tray.", "Öffnen Sie das Fach für Papier und legen Sie Papier ein."));
        var added = AfterCheck.Run(with, _termbase, "en", "de", TestContext.Current.CancellationToken).Added;
        Assert.Equal([(1, "Papier", 1), (1, "Fach für Papier", 1), (2, "Papier", 1)], added.Select(p => (p.Segment, p.Term.Term, p.InTarget)));
    }

    [Theory]
    [InlineData("en-GB", "The guardrail and the guard", "guard", 1)]   // it starts another word
    [InlineData("en-GB", "A safeguard, a guard and guards", "guard", 2)] // it ends one, and an inflected form
    [InlineData("en-GB", "guard", "guard", 1)]
    [InlineData("en-GB", "A power-cable and two power cables", "power cable", 2)]
    [InlineData("de-DE", "Die Produktverwendung des Produkts", "Produkt", 1)]
    [InlineData("zh-CN", "打印机和打印机", "打印机", 2)]
    [InlineData("en-GB", "Nothing here", "guard", 0)]
    public void Finds_each_occurrence_once(string culture, string text, string term, int times)
    {
        var c = CultureInfo.GetCultureInfo(culture);
        var found = DocumentCheck.Occurrences(text, term, c, Stemmers.For(c) ?? DocumentCheck.AsItIs(term, c));
        Assert.Equal(times, found.Count);
        Assert.All(found, f => Assert.StartsWith(term[..3], text[f.Start..f.End]));
    }

    [Fact]
    public void The_reference_is_counted_in_the_segments_all_three_have()
    {
        var added = Run(Reference()).Reference!.Added;
        // Without segment 3, which the reference doesn't have, and 7, which the first doesn't.
        Assert.Equal(9, added.Segments);
        Assert.Equal((new AddedCounts(0, 0), new AddedCounts(3, 1), new AddedCounts(2, 0)), (added.First, added.Second, added.Reference));
        Assert.Equal(10, added.Compared);

        // A reference with every segment has nothing to add to its count, and there is no count without one.
        var whole = Report.Summary(Run(File("whole", t => t.Reference ?? "Prüfen Sie ihn.")), null);
        Assert.Contains("- Added: 1 / 4 (+3); the reference has 2\n- Extra: 0 / 1 (+1); the reference has 0\n", whole);
        Assert.Contains("- Added: 1 / 4 (+3)\n- Extra: 0 / 1 (+1)\n", Report.Summary(Run(), null));
    }

    [Fact]
    public void The_answer_and_the_report_have_the_counts_and_the_places()
    {
        DocumentTools.ReportFolder = _folder;
        var answer = CompareTools.CompareTranslations(First(), Second(), _termbase, "en", "de", "without", "with", Reference(), TestContext.Current.CancellationToken);
        Assert.Contains("Added and extra terms (without / with), over the 10 segments translated on both sides:\n- Added: 1 / 4 (+3); the reference has 2, in 9 of the 10 segments\n- Extra: 0 / 1 (+1); the reference has 0, in 9 of the 10 segments\n- Only in with (4): ", answer);
        Assert.Contains("Drucker (printer), segment 1, added", answer);
        Assert.Contains("Drucker (printer), segment 2, extra", answer);
        Assert.Contains("Anwender (user), segment 4, added, found as Anwendung", answer);
        Assert.Contains("Abdeckung (cover; lid), segment 6, added", answer);
        Assert.Contains("places to look at, not errors", answer);
        Assert.Contains("- Pairs with the preferred term only in with (gained): 1; only in without (lost): 1.", answer);
        Assert.Contains("- Added terms 0 / 3 / 2; Extra terms 0 / 1 / 0, in the 9 segments translated in all three.", answer);

        var brief = Report.ShortAnswer(Run(Reference()), null);
        Assert.Contains("** (10 segments)\n", brief);
        Assert.Contains("\n- Terms the source doesn't have: added 'without' 1, 'with' 4; extra 'without' 0, 'with' 1.\n", brief);
        Assert.Contains("\n- Terms the source doesn't have, in the reference: added 2; extra 0, in 9 of the 10 segments.\n", brief);

        var report = System.IO.File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "*.md")));
        Assert.Contains("| Added | 1 | 4 | +3 |\n| Extra | 0 | 1 | +1 |\n", report);
        Assert.Contains("### Only in with\n", report);
        Assert.Contains($"| Drucker | {_printer} | printer | 2 | Extra: 2 for 1 | Drucker | The printer is ready. | Der Drucker ist bereit, wenn der Drucker leuchtet. |", report);
        Assert.Contains($"| Anwender | {_user} | user | 4 | Added | Anwendung (inflected) | When in operation | Bei der Anwendung |", report);
        Assert.Contains($"| Abdeckung | {_cover}, {_lid} | cover; lid | 6 | Added | Abdeckung | Close it. | Schließen Sie die Abdeckung. |", report);
        // The term in the most segments first; what both have isn't in the list.
        Assert.True(report.IndexOf("| Drucker |", StringComparison.Ordinal) < report.IndexOf("| Anwender |", StringComparison.Ordinal));
        Assert.DoesNotContain("Prüfen Sie den Drucker genau.", report[report.IndexOf("### Only in", StringComparison.Ordinal)..report.IndexOf("## Beside", StringComparison.Ordinal)]);
    }

    [Fact]
    public void Nothing_added_is_given_as_0()
    {
        var file = TestFiles.Sdlxliff(_folder, "a.sdlxliff", "en-GB", "de-DE", ("The printer is ready.", "Der Drucker ist bereit."));
        var other = TestFiles.Sdlxliff(_folder, "b.sdlxliff", "en-GB", "de-DE", ("The printer is ready.", "Der Printer ist bereit."));
        var r = CompareCheck.Run(file, other, _termbase, "en", "de", "one", "two", TestContext.Current.CancellationToken);
        var (summary, report) = (Report.Summary(r, null), Report.Markdown(r));
        Assert.Contains("over the 1 segment translated on both sides:\n- Added: 0 / 0 (0)\n- Extra: 0 / 0 (0)\n", summary);
        Assert.Contains("| Added | 0 | 0 | 0 |", report);
        foreach (var text in new[] { summary, report }) Assert.DoesNotContain("places to look at", text);
        Assert.DoesNotContain("### Only in", report);
    }
}
