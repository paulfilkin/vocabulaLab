using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>
/// plant_errors (#140): the copy, its key, the list and the draw, against values worked out by hand.  The copy is read back
/// through vocabula's library, and its bytes are searched for what must not be in the file.
/// </summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class PlantErrorsTests : IDisposable
{
    private const int Printer = 1, Cable = 2, Lid = 4, Tray = 5, Start = 6, Toner = 7, Fuser = 8, Second = 9;
    private static readonly DateTime Long = new(2019, 3, 4, 5, 6, 7);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _text;

    public PlantErrorsTests()
    {
        Directory.CreateDirectory(_folder);
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        _termbase = Path.Combine(_folder, "Office.ttb");
        Make(_termbase);
        _text = TestFiles.Sdlxliff(_folder, "guide.sdlxliff", "en-GB", "de-DE", new[]
            { "The printer is ready.", "Connect the power cable to the printer.", "Close the lid.", "Open the paper tray.", "Press the start button.", "The laser printer is new." }.Select(s => (s, (string?)null)).ToArray());
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>
    /// A termbase whose entry 3 is deleted, with a field that keeps history, and a change history from an editor's change:
    /// "Altdrucker" was the preferred term of the printer.  That change is still in the -wal file while the writer is open.
    /// </summary>
    private static void Make(string path)
    {
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        def.Fields.Add(new FieldDefinition { Name = "Gender" });
        def.Fields.Add(new FieldDefinition { Name = "Definition", History = true });
        using var tb = TtbTermbase.Create(path, def);
        void Add(string english, string? definition, params (string Term, string Status, string? Gender)[] german)
        {
            var e = Entry.New();
            e.AddLanguage("English", "EN-GB").AddTerm(english);
            if (definition is not null) e.AddField("Definition", definition);
            var de = e.AddLanguage("German", "DE-DE");
            foreach (var (term, state, gender) in german)
            {
                var t = de.AddTerm(term);
                t.AddField("Status", state);
                if (gender is not null) t.AddField("Gender", gender);
            }
            tb.AddEntry(e, "Anna Muster", Long.AddDays(tb.EntryCount));
        }
        Add("printer", null, ("Altdrucker", "preferred", "masculine"), ("Druckgerät", "admitted", "neuter"), ("Printer", "deprecated", null));
        Add("power cable", "The Netzkabel in the box.", ("Netzkabel", "preferred", null));
        Add("deleted", null, ("Gelöscht", "preferred", null));
        Add("lid", null, ("Deckel", "preferred", null));
        Add("paper tray", null, ("Papierfach", "preferred", null));
        Add("start button", null, ("Starttaste", "admitted", null)); // No preferred term.
        Add("toner", null, ("Toner", "preferred", null)); // Not in the text.
        Add("fuser", null, ("Fixiereinheit", "preferred", null)); // Not in the text.
        Add("laser printer", null, ("Laserdrucker", "preferred", null), ("Drucker mit Laser", "admitted", null));
        tb.DeleteEntry(3, "Anna Muster");
        tb.RecordHistory = true;
        var printer = tb.GetEntry(Printer)!;
        printer.Language("German")!.Terms.First().Text = "Drucker";
        tb.UpdateEntry(printer, "Ben Beispiel", Long.AddYears(1));
    }

    private string Copy(string name = "Study.ttb") => Path.Combine(_folder, name);

    private string List(params string[] lines)
    {
        var path = Path.Combine(_folder, "errors.txt");
        File.WriteAllLines(path, lines);
        return path;
    }

    private PlantedKey Plant(string? list = null, int? count = null, int? seed = null, string? copy = null) =>
        PlantedErrors.Write(_termbase, copy ?? Copy(), _text, null, null, list, count, seed, DocumentTools.ReportFolder!, TestContext.Current.CancellationToken);

    private string Refused(string? list = null, int? count = null, int? seed = null, string? copy = null)
    {
        var before = Directory.GetFiles(_folder, "*.ttb");
        var message = Assert.Throws<CheckException>(() => Plant(list, count, seed, copy)).Message;
        Assert.Equal(before, Directory.GetFiles(_folder, "*.ttb"));
        return message;
    }

    private static string Sha(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static bool Has(string path, string text) =>
        new[] { path, path + "-wal" }.Where(File.Exists).Any(f => File.ReadAllBytes(f).AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0);

    private static string German(TtbTermbase tb, int id) => string.Join(", ", tb.GetEntry(id)!.Language("German")!.Terms.Select(t => $"{t.Text} [{string.Join(" ", t.Fields.Select(f => f.Value))}]"));

    [Fact]
    public void Only_the_planted_entries_target_terms_differ_and_the_original_is_as_it_was()
    {
        var sha = Sha(_termbase);
        var key = Plant(List("printer = Locher", "", "  2 =Netzteil "));
        Assert.Equal(sha, Sha(_termbase));
        Assert.Equal([Copy()], Directory.GetFiles(_folder, "Study*")); // One file to hand out, with no -wal or -shm beside it.

        using var original = TtbTermbase.Open(_termbase, readOnly: true);
        using var copy = TtbTermbase.Open(Copy(), readOnly: true);
        Assert.Empty(copy.Warnings);
        Assert.Equal((original.Name, original.EntryIds().Count), (copy.Name, copy.EntryCount));
        Assert.Equal([1, 2, 4, 5, 6, 7, 8, 9], copy.EntryIds());
        // The wrong term has the right one's place and fields, the admitted one is gone and the forbidden one stays.
        Assert.Equal("Locher [preferred masculine], Printer [deprecated]", German(copy, Printer));
        Assert.Equal("Netzteil [preferred]", German(copy, Cable));
        foreach (var id in copy.EntryIds().Where(i => i is not (Printer or Cable))) Assert.Equal(Without(original.GetEntry(id)!), Without(copy.GetEntry(id)!));
        Assert.Equal("The Netzkabel in the box.", copy.GetEntry(Cable)!.Fields.Single().Value);

        // vocabula's search finds the wrong term, and the right one no more.
        var german = copy.FindIndex("German", "DE-DE")!.Id;
        Assert.Equal(Printer, Assert.Single(copy.Search(new SearchQuery("Locher", german))).EntryId);
        Assert.DoesNotContain(copy.Search(new SearchQuery("Druckgerät", german)), h => h.EntryId == Printer);

        Assert.Equal([Printer, Cable], key.Errors.Select(e => e.Entry));
        // The printer is also found in "laser printer".
        Assert.Equal((3, 1), (key.Errors[0].Segments, key.Errors[1].Segments));

        static string Without(Entry e)
        {
            var clone = e.Clone();
            foreach (var h in clone.Xml.Descendants("transacGrp").ToList()) h.Remove();
            return clone.Xml.ToString();
        }
    }

    [Fact]
    public void Nothing_in_the_copy_shows_which_entries_are_wrong()
    {
        using (var before = TtbTermbase.Open(_termbase, readOnly: true)) Assert.True(before.HasHistory);
        Assert.True(Has(_termbase, "Altdrucker") && Has(_termbase, "Anna Muster") && Has(_termbase, "Ben Beispiel"));
        Plant(List("printer = Locher", "lid = Haube"));

        using (var copy = TtbTermbase.Open(Copy(), readOnly: true))
        {
            Assert.False(copy.HasHistory);
            var today = DateTime.Today.ToString(Transaction.DateFormat);
            foreach (var id in copy.EntryIds())
            {
                var e = copy.GetEntry(id)!;
                string[] both = [$"origination user {today}", $"modification user {today}"];
                Assert.Equal(both, e.Transactions.Select(Shown));
                foreach (var t in e.Languages.SelectMany(l => l.Terms)) Assert.Equal(both, t.Transactions.Select(Shown));
                foreach (var f in e.Fields) Assert.Equal(both, f.Transactions.Select(Shown));
            }
        }
        // Not in the free parts of the file either: "Druckgerät" and "Deckel" were right terms, "Altdrucker" one of the past.
        foreach (var gone in new[] { "Altdrucker", "Druckgerät", "Deckel", "Anna Muster", "Ben Beispiel", "vocabulaHistory", "Gelöscht" }) Assert.False(Has(Copy(), gone), gone);
        Assert.DoesNotContain(Directory.GetDirectories(Path.GetTempPath(), "vocabulaLab-*"), d => File.Exists(Path.Combine(d, "copy.ttb")));

        static string Shown(Transaction t) => $"{t.Type} {t.User} {t.DateText}";
    }

    [Fact]
    public void A_change_that_is_still_in_the_wal_file_comes_along()
    {
        using var writer = TtbTermbase.Open(_termbase);
        writer.Checkpoint();
        var tray = writer.GetEntry(Tray)!;
        tray.Language("German")!.Terms.First().Text = "Papierkassette";
        writer.UpdateEntry(tray, "Ben Beispiel");
        // The library's own file doesn't have it yet.
        Assert.True(new FileInfo(_termbase + "-wal").Length > 0);
        Plant(List("printer = Locher"));
        using var copy = TtbTermbase.Open(Copy(), readOnly: true);
        Assert.Equal("Papierkassette [preferred]", German(copy, Tray));
    }

    [Fact]
    public void The_same_seed_plants_the_same_errors_and_they_are_those_of_the_wrong_conditions()
    {
        var first = Plant(count: 2, seed: 11);
        var again = Plant(count: 2, seed: 11, copy: Copy("Again.ttb"));
        static IEnumerable<string> Errors(PlantedKey k) => k.Errors.Select(e => $"{e.Entry} {e.Wrong} {e.From}");
        Assert.Equal(Errors(first), Errors(again));
        Assert.Contains(Enumerable.Range(1, 20), s => !Errors(Plant(count: 2, seed: s, copy: Copy($"Seed{s}.ttb"))).SequenceEqual(Errors(first)));

        // Four entries of the text have a preferred term, printer, cable, lid and tray, and the laser printer makes five; half of them is three.
        var run = TranslationRun.Prepare(_text, _termbase, null, null, new RunSettings(Provider.OpenAiCompatible, "test-model", new Uri("http://localhost/v1/"), null, null, null, 2, 1, null)
            { Conditions = Condition.Named(["with", "wrong50"]), DrawSeed = 11 }, _ => null, TestContext.Current.CancellationToken);
        var record = run.Wrong!.Record(50);
        var three = Plant(count: 3, seed: 11, copy: Copy("Three.ttb"));
        Assert.Equal((5, 3), (three.EntriesInText, record.Wrong));
        Assert.Equal(record.Given.Select(g => (g.Entry, g.From)), three.Errors.Select(e => (e.Entry, e.From!.Value)));

        using var original = TtbTermbase.Open(_termbase, readOnly: true);
        Assert.All(three.Errors, e => Assert.Contains(original.GetEntry(e.From!.Value)!.Language("German")!.Terms, t => t.Text == e.Wrong));
    }

    [Fact]
    public void The_key_has_the_fields_and_places_that_can_give_an_error_away()
    {
        var key = Plant(List("printer = Locher", "power cable = Netzteil", "lid = Haube"));
        var printer = key.Errors[0];
        Assert.Equal(["Drucker", "Druckgerät", "Printer", "Locher"], [.. printer.Preferred, .. printer.Admitted, .. printer.Forbidden, printer.Wrong]);
        Assert.Null(printer.From);
        Assert.Equal([new KeptField("Status", "preferred"), new KeptField("Gender", "masculine")], printer.Kept);
        // The right term is in the laser printer's second term, which has another source term, and in the cable's own definition.
        Assert.Equal([new StillVisible(Second, null, "Drucker", false)], printer.Visible);
        Assert.Equal([new StillVisible(Cable, "Definition", "Netzkabel", true)], key.Errors[1].Visible);
        Assert.Empty(key.Errors[2].Visible);

        var (markdown, json) = Report.Write(key, DocumentTools.ReportFolder);
        Assert.StartsWith("key_Study_", Path.GetFileName(markdown));
        var text = File.ReadAllText(markdown);
        Assert.Contains("| 1 | printer | 3 | Locher | Drucker | Druckgerät | Printer |\n", text);
        Assert.Contains("| 1 | Locher | Gender | masculine |\n", text);
        Assert.Contains("| 1 | Drucker | entry 9, a target term | no |\n| 2 | Netzkabel | entry 2, field Definition | yes |\n", text);
        var error = JsonNode.Parse(File.ReadAllText(json))!["errors"]![0]!;
        Assert.Equal((1, "Locher", "Drucker"), (error["entry"]!.GetValue<int>(), error["wrong"]!.GetValue<string>(), error["preferred"]![0]!.GetValue<string>()));
    }

    [Theory]
    [InlineData("printer", "line 1: it needs a source term or an entry's number, an equals sign and the wrong term")]
    [InlineData("scanner = Locher", "line 1: the termbase has no English term 'scanner'")]
    [InlineData("77 = Locher", "line 1: the termbase has no entry 77")]
    [InlineData("toner = Locher", "line 1: the text doesn't use entry 7 (toner)")]
    [InlineData("start button = Locher", "line 1: entry 6 (start button) has no preferred target term to replace")]
    [InlineData("printer = druckgerät", "line 1: entry 1 already has 'Druckgerät'")]
    [InlineData("printer = Printer", "line 1: entry 1 already has 'Printer'")]
    [InlineData("printer = Drucker mit Fach", "line 1: 'Drucker mit Fach' is too close to the right term 'Drucker'")]
    [InlineData("laser printer = Laser", "line 1: 'Laser' is too close to the right term 'Drucker mit Laser'")]
    public void A_line_that_cant_be_used_is_refused(string line, string reason)
    {
        var message = Refused(List(line));
        Assert.StartsWith("No copy was written, as a line of errors.txt can't be used.  ", message);
        Assert.Contains(reason, message);
    }

    [Fact]
    public void Every_line_that_cant_be_used_is_named_and_a_term_in_two_entries_needs_its_number()
    {
        using (var tb = TtbTermbase.Open(_termbase))
        {
            var e = Entry.New();
            e.AddLanguage("English", "EN-GB").AddTerm("Lid");
            e.AddLanguage("German", "DE-DE").AddTerm("Klappe");
            tb.AddEntry(e, "test");
        }
        var message = Refused(List("printer = Locher", "lid = Haube", "1 = Stanze"));
        Assert.StartsWith("No copy was written, as 2 lines of errors.txt can't be used.  ", message);
        Assert.Contains("line 2: 'lid' is in entries 4, 10: give the number of the one you mean", message);
        Assert.Contains("line 3: entry 1 has a line already", message);

        // By its number it can be planted, and the key shows that the other entry has the same source term.
        var key = Plant(List("4 = Klappe"));
        Assert.Equal("Klappe", Assert.Single(key.Errors).Wrong);
    }

    [Fact]
    public void What_doesnt_fit_together_is_refused()
    {
        var list = List("printer = Locher");
        Assert.StartsWith("Give either the person's list of wrong terms (errors) or the number", Refused());
        Assert.Contains("not both", Refused(list, 2));
        Assert.StartsWith("The seed is only for a random draw", Refused(list, seed: 3));
        Assert.Contains("at least 1", Refused(count: 0));
        Assert.Contains("guide.sdlxliff uses 5 entries of the termbase, so an error can't be planted in 6", Refused(count: 6));
        Assert.StartsWith("Give the full path", Refused(list, copy: "Study.ttb"));
        Assert.Contains("must end in .ttb", Refused(list, copy: Copy("Study.sdltb")));
        Assert.StartsWith("There is no folder", Refused(list, copy: Path.Combine(_folder, "none", "Study.ttb")));
        Assert.Contains("never replaces one", Refused(list, copy: _termbase));
        Assert.Contains("handed out together", Refused(list, copy: Path.Combine(DocumentTools.ReportFolder!.ToUpperInvariant(), "Study.ttb"), prepare: true));
        Assert.StartsWith("There is no list of wrong terms at", Refused(Path.Combine(_folder, "none.txt")));
        Assert.StartsWith("errors.txt is empty", Refused(List("", " ")));
        File.WriteAllBytes(list, [0x44, 0xFC, 0x3D, 0x41]);
        Assert.StartsWith("errors.txt isn't a plain text file in UTF-8", Refused(list));
    }

    private string Refused(string list, string copy, bool prepare)
    {
        if (prepare) Directory.CreateDirectory(DocumentTools.ReportFolder!);
        return Refused(list, copy: copy);
    }

    [Fact]
    public void No_half_made_copy_is_left_when_something_goes_wrong()
    {
        var calls = 0;
        Assert.Throws<InvalidOperationException>(() => TermbaseCopy.Write(_termbase, Copy(), _ => { if (++calls == 3) throw new InvalidOperationException(); }, DateTime.Today, TestContext.Current.CancellationToken));
        using var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => TermbaseCopy.Write(_termbase, Copy(), _ => stop.Cancel(), DateTime.Today, stop.Token));
        Assert.Empty(Directory.GetFiles(_folder, "Study*"));

        // A file that was made there in the meantime stays as it is.
        Assert.Throws<IOException>(() => TermbaseCopy.Write(_termbase, Copy(), _ => File.WriteAllText(Copy(), "somebody's"), DateTime.Today, TestContext.Current.CancellationToken));
        Assert.Equal("somebody's", File.ReadAllText(Copy()));
    }

    [Fact]
    public void An_entry_marked_as_incomplete_stays_incomplete()
    {
        using (var c = new SqliteConnection($"Data Source={_termbase};Pooling=False"))
        {
            c.Open();
            using var set = c.CreateCommand();
            set.CommandText = "UPDATE mtConcepts SET Incomplete = 1 WHERE ConceptId = 4";
            set.ExecuteNonQuery();
        }
        Plant(List("printer = Locher"));
        using var copy = new SqliteConnection($"Data Source={Copy()};Mode=ReadOnly;Pooling=False");
        copy.Open();
        using var read = copy.CreateCommand();
        read.CommandText = "SELECT group_concat(ConceptId) FROM mtConcepts WHERE Incomplete <> 0";
        Assert.Equal("4", read.ExecuteScalar()!.ToString());
    }

    [Fact]
    public void The_answer_gives_the_files_but_not_which_entries_are_wrong()
    {
        var answer = PlantTools.PlantErrorsForPerson(_termbase, Copy(), _text, errors: List("printer = Locher", "power cable = Netzteil", "lid = Haube"), cancellationToken: TestContext.Current.CancellationToken);
        string Part(int i) => ((TextContentBlock)answer.Content[i]).Text;
        var key = Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder!, "key_Study_*.md"));
        Assert.Equal($"""
            **Termbase copy with planted errors written** (3 wrong entries)

            - The text, 'guide.sdlxliff', uses 5 entries of the termbase.
            - The wrong terms: those of 'errors.txt'.
            - Which entries are wrong is only in the key.

            **Before you hand it out**
            - Read the key.  For 2 wrong entries, a right term can still be seen somewhere in the copy.
            - Give the participants the copy only, and tell them about the errors as your institution requires.
            - Use the copy for the study only.

            The copy: {Copy()}
            The key, for you only: {key}
            The key for a program: {Path.ChangeExtension(key, ".json")}

            """.ReplaceLineEndings("\n"), Part(0));
        Assert.Equal([Role.User, Role.Assistant], answer.Content[0].Annotations!.Audience!);
        foreach (var term in new[] { "Locher", "Netzteil", "Haube", "Drucker", "Netzkabel", "Deckel", "printer", "power cable", "lid ", "entry 1" })
            Assert.DoesNotContain(term, Part(0) + Part(1));

        var refused = Assert.Throws<McpException>(() => PlantTools.PlantErrorsForPerson(_termbase, Copy(), _text, count: 1, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("never replaces one", refused.Message);
    }
}
