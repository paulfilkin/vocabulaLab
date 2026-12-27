using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>Terms in capitals (#126): found only where the text has the capitals, in every check and in the terms sent to a model.</summary>
public sealed class CapitalsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private readonly int _aids, _ins, _services, _led, _aid, _nox, _laser, _power, _unit;

    public CapitalsTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Health.ttb");
        var def = new TermbaseDefinition { Name = "Health" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(_termbase, def);
        _aids = Add(tb, ["AIDS"], ("AIDS", "preferred"));
        _ins = Add(tb, ["INS"], ("INS", "preferred"));
        _services = Add(tb, ["IT services"], ("IT-Dienste", "preferred"));
        _led = Add(tb, ["LED"], ("LED", "preferred"));
        _aid = Add(tb, ["aid"], ("Hilfe", "preferred"));
        _nox = Add(tb, ["NOX", "NOx"], ("Stickoxid", "preferred"));
        _laser = Add(tb, ["laser"], ("Laser", "preferred"), ("LASER", "deprecated"));
        _power = Add(tb, ["reactive power"], ("VAR", "preferred"));
        _unit = Add(tb, ["reactive unit"], ("Var", "preferred"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static int Add(TtbTermbase tb, string[] en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        var english = e.AddLanguage("English", "EN-GB");
        foreach (var t in en) english.AddTerm(t);
        var german = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        return tb.AddEntry(e, "test");
    }

    private static readonly string[] Letter =
    [
        "The aid arrived in March.",         // 1: aid; not AIDS, and "in" isn't INS
        "The patient has AIDS.",             // 2: AIDS; aid too, as an ordinary term is found whatever the case
        "The hotel and its services",        // 3: nothing
        "Our IT services are new.",          // 4: IT services
        "Two LEDs are red.",                 // 5: LED, inflected
        "HOW AID WORKS",                     // 6: aid
        "NOx is measured.",                  // 7: NOX by its second spelling
        "The aid helps patients with AIDS.", // 8: aid, and AIDS after a word that isn't it
        "HOW AIDS SPREADS",                  // 9: AIDS; aid too
    ];

    private string Document(string name, params string[] lines)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private string Sdlxliff(string name, params (string Source, string? Target)[] pairs) => TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", pairs);

    [Fact]
    public void A_document_has_a_term_in_capitals_only_where_it_is_in_capitals()
    {
        var r = DocumentCheck.Run(Document("letter.txt", Letter), _termbase, "en", "de", cancel: TestContext.Current.CancellationToken);

        (int, int, int) Counts(int entry) => r.Entries.Single(e => e.Entry == entry).Terms.Single() is var t ? (t.Segments, t.Exact, t.Inflected) : default;
        Assert.Equal((3, 3, 0), Counts(_aids));
        Assert.Equal((1, 1, 0), Counts(_services));
        Assert.Equal((1, 0, 1), Counts(_led));
        Assert.Equal((5, 3, 2), Counts(_aid));
        Assert.DoesNotContain(r.Entries, e => e.Entry == _ins);
        Assert.Equal(8, r.SegmentsWithTerms);
    }

    [Fact]
    public void Every_spelling_of_a_term_is_searched()
    {
        var r = DocumentCheck.Run(Document("nox.txt", "NOx is measured.", "NOX is measured.", "Nox is measured."), _termbase, "en", null,
            cancel: TestContext.Current.CancellationToken);

        // The second spelling isn't in capitals throughout, so it is found whatever the case.
        var term = r.Entries.Single(e => e.Entry == _nox).Terms.Single();
        Assert.Equal("NOX", term.Term);
        Assert.Equal(["NOX", "NOx"], term.Spellings);
        Assert.Equal((3, 3, 0), (term.Segments, term.Exact, term.Inflected));
    }

    [Fact]
    public void A_model_is_sent_only_the_terms_that_are_there()
    {
        var source = Sdlxliff("letter.sdlxliff", [.. Letter.Select(l => (l, (string?)null))]);
        var units = TranslationRun.Prepare(source, _termbase, null, null,
            new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, 2, 1, null)
            { Conditions = [Condition.With] }, _ => null, TestContext.Current.CancellationToken).Units;

        int[][] expected = [[_aid], [_aids, _aid], [], [_services], [_led], [_aid], [_nox], [_aids, _aid], [_aids, _aid]];
        Assert.Equal(expected, units.Select(u => u.Terms.Select(t => t.Entry).ToArray()));
        // Sent by the spelling the segment has.
        Assert.Equal("NOx", units[6].Terms.Single().Source);
    }

    [Fact]
    public void A_translation_has_a_term_in_capitals_only_in_capitals()
    {
        var r = AfterCheck.Run(Sdlxliff("after.sdlxliff",
            ("The aid arrived.", "Die Hilfe kam an."),
            ("The patient has AIDS.", "Der Patient hat AIDS."),
            ("The patient has AIDS.", "Der Patient hat Aids."),
            ("Use the laser.", "Nutzen Sie den Laser."),
            ("Use the laser.", "Nutzen Sie den LASER."),
            ("NOx is measured.", "Stickoxid wird gemessen.")), _termbase, "en", "de", TestContext.Current.CancellationToken);

        AfterFinding Finding(string location, int entry) => r.Findings.Single(f => f.Location == location && f.Entry == entry);
        Assert.DoesNotContain(r.Findings, f => f.Location == "1" && f.Entry == _aids);
        Assert.Equal(TermOutcome.Used, Finding("2", _aids).Outcome);
        Assert.Equal(TermOutcome.NotUsed, Finding("3", _aids).Outcome);
        // The preferred Laser isn't the forbidden LASER.
        Assert.Equal(TermOutcome.Used, Finding("4", _laser).Outcome);
        Assert.Empty(Finding("4", _laser).Forbidden);
        Assert.Equal(["LASER"], Finding("5", _laser).Forbidden);
        Assert.Equal(("NOx", TermOutcome.Used), (Finding("6", _nox).SourceTerm, Finding("6", _nox).Outcome));
    }

    [Fact]
    public void A_translation_alone_has_each_spellings_own_status()
    {
        var r = TargetOnlyCheck.Run(Document("handbuch.txt", "Nutzen Sie den Laser.", "Nutzen Sie den LASER.", "Beide Laser sind neu."), _termbase, "de",
            TestContext.Current.CancellationToken);

        var entry = r.Entries.Single(e => e.Entry == _laser);
        Assert.Equal((3, 1), (entry.Segments, entry.ForbiddenSegments));
        Assert.Equal([("Laser", TermStatus.Preferred, 2), ("LASER", TermStatus.Forbidden, 1)], entry.Terms.Select(t => (t.Term, t.Status, t.Segments)));
        var forbidden = r.Forbidden.Single();
        Assert.Equal(("2", "LASER"), (forbidden.Location, forbidden.Term));
    }

    [Fact]
    public void An_added_term_is_found_by_any_of_its_spellings()
    {
        var r = CompareCheck.Run(Sdlxliff("first.sdlxliff", ("Check it.", "Prüfen Sie es."), ("Read it.", "Lesen Sie es.")),
            Sdlxliff("second.sdlxliff", ("Check it.", "Prüfen Sie den Var."), ("Read it.", "Lesen Sie den VAR.")),
            _termbase, "en", "de", "without", "with", null, TestContext.Current.CancellationToken);

        Assert.Equal(["Var", "VAR"], r.Added.Select(p => p.Second!.Found.Single()));
        Assert.All(r.Added, p => Assert.Equal([_power, _unit], p.Term.Entries));
    }
}
