using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>
/// A termbase against a collection of texts (#122), with counts worked out by hand: which entries the texts have and how
/// often, each kind of text, no text counted twice, and what the answer, the report and the workbook have.
/// </summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class TermbaseCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _texts;
    private readonly int _cable, _ink, _laser, _tray, _aid, _aids, _toner, _login, _duplex, _fan;

    public TermbaseCheckTests()
    {
        _texts = Path.Combine(_folder, "texts");
        Directory.CreateDirectory(_texts);
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Polish", "PL-PL"));
        def.Languages.Add(new IndexDefinition("Chinese", "ZH-CN"));
        def.Languages.Add(new IndexDefinition("French", "FR-FR"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        def.Fields.Add(new FieldDefinition { Name = "Part of speech", Type = FieldType.Text });
        def.Fields.Add(new FieldDefinition { Name = "Subject field", Type = FieldType.Text });
        using var tb = TtbTermbase.Create(_termbase, def);
        _cable = Add(tb, ["power cable", "mains lead:admitted"], ["Netzkabel"], subject: "Power");
        _ink = Add(tb, ["printing ink", "ink:deprecated"], ["Druckfarbe"], subject: "Supplies");
        _laser = Add(tb, ["laser printer", "laser jet:deprecated"], ["Laserdrucker"]);
        _tray = Add(tb, ["paper tray"], ["Papierfach"]);
        _aid = Add(tb, ["aid"], ["Hilfe"]);
        _aids = Add(tb, ["AIDS"], ["AIDS"]);
        _toner = Add(tb, ["toner"], ["Toner"], subject: "Supplies");
        _login = Add(tb, ["log in", "log-in:deprecated"], ["anmelden"], partOfSpeech: "verb");
        _duplex = Add(tb, ["duplex unit (A4/A3)"], ["Duplexeinheit (A4/A3)"]);
        _fan = Add(tb, ["fan"], ["Lüfter"]);
        var other = Entry.New();
        other.AddLanguage("Polish", "PL-PL").AddTerm("drukarka");
        other.AddLanguage("Chinese", "ZH-CN").AddTerm("打印机");
        tb.AddEntry(other, "test");
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>An entry; a term is preferred unless a status follows it after a colon.</summary>
    private static int Add(TtbTermbase tb, string[] en, string[] de, string? partOfSpeech = null, string? subject = null)
    {
        var e = Entry.New();
        if (subject is not null) e.AddField("Subject field", subject);
        foreach (var (language, locale, terms) in new[] { ("English", "EN-GB", en), ("German", "DE-DE", de) })
        {
            var group = e.AddLanguage(language, locale);
            foreach (var term in terms.Select(t => t.Split(':')))
            {
                var added = group.AddTerm(term[0]);
                added.AddField("Status", term.Length > 1 ? term[1] : "preferred");
                if (partOfSpeech is not null) added.AddField("Part of speech", partOfSpeech);
            }
        }
        return tb.AddEntry(e, "test");
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>A text file in the folder of texts, a segment for each line.</summary>
    private string Text(string name, params string[] lines)
    {
        var path = Path.Combine(_texts, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        return path;
    }

    private string Tmx(string name, params (string En, string De)[] pairs)
    {
        var path = Path.Combine(_texts, name);
        File.WriteAllText(path, $"""
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body>{string.Concat(pairs.Select(p => $"""<tu><tuv xml:lang="en-GB"><seg>{p.En}</seg></tuv><tuv xml:lang="de-DE"><seg>{p.De}</seg></tuv></tu>"""))}</body></tmx>
            """);
        return path;
    }

    /// <summary>A project from en-GB to de-DE and fr-FR in a folder of its own: manual.txt in both, more.txt in German only.</summary>
    private string Project(string folder)
    {
        Directory.CreateDirectory(folder);
        static string Version(string language, string file) =>
            $"""<LanguageFile LanguageCode="{language}"><FileVersions><FileVersion VersionNumber="1" FileName="{file}.sdlxliff" PhysicalPath="{language}\{file}.sdlxliff"/></FileVersions></LanguageFile>""";
        static string Listed(string name, params string[] languages) =>
            $"""<ProjectFile Role="Translatable" Name="{name}"><LanguageFiles>{string.Concat(languages.Select(l => Version(l, name)))}</LanguageFiles></ProjectFile>""";
        var path = Path.Combine(folder, "Proj.sdlproj");
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Project>
              <LanguageDirections>
                <LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="de-DE"/>
                <LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="fr-FR"/>
              </LanguageDirections>
              <ProjectFiles>{Listed("manual.txt", "de-DE", "fr-FR")}{Listed("more.txt", "de-DE")}</ProjectFiles>
            </Project>
            """);
        foreach (var language in new[] { "de-DE", "fr-FR" }) Directory.CreateDirectory(Path.Combine(folder, language));
        TestFiles.Sdlxliff(Path.Combine(folder, "de-DE"), "manual.txt.sdlxliff", "en-GB", "de-DE",
            ("The power cable is black.", "Das Netzkabel ist schwarz."), ("Open the paper tray.", "Öffnen Sie das Papierfach."));
        TestFiles.Sdlxliff(Path.Combine(folder, "fr-FR"), "manual.txt.sdlxliff", "en-GB", "fr-FR",
            ("The power cable is black.", "Le câble est noir."), ("Open the paper tray.", "Ouvrez le bac."));
        TestFiles.Sdlxliff(Path.Combine(folder, "de-DE"), "more.txt.sdlxliff", "en-GB", "de-DE",
            ("Unplug the power cable.", "Ziehen Sie das Netzkabel ab."), ("Refill the toner.", null));
        return path;
    }

    private TermbaseCheckResult Run(params string[] texts) => TermbaseCheck.Run(_termbase, texts, "English", Cancel);

    private static EntryCount Of(TermbaseCheckResult r, int entry) => r.Entries.Single(e => e.Entry == entry);

    /// <summary>The files of a list in the answer, with the start of the reason.</summary>
    private static IEnumerable<string> Named(IEnumerable<LeftOutText> files) => files.Select(f => $"{f.Name}: {f.Reason}");

    /// <summary>Two texts with 11 segments and 46 words, one of them in a subfolder.</summary>
    private void Manual()
    {
        Text("manual.txt",
            "The power cable is black.",          // 1: cable
            "Two power cables and a power cable.", // 2: cable twice, once in another form
            "Use the mains lead.",                // 3: cable, by its admitted term
            "Printing ink is not ink.",           // 4: printing ink, and ink by itself, which is forbidden
            "Check the paper tray.",              // 5: tray
            "The aid arrived.",                   // 6: aid, not AIDS
            "Fans are loud.");                    // 7: fan, in another form only
        Text(@"letters\letter.txt",
            "Check the paper tray.",              // 1: tray, the same segment again
            "The laser jet is old.",              // 2: laser printer, by its forbidden term
            "Please log-in here.",                // 3: log in, by its forbidden spelling
            "Nothing here.");                     // 4
    }

    // ---- the counts ----

    [Fact]
    public void Counts_every_occurrence_by_entry_over_the_texts()
    {
        Manual();

        var r = Run(_texts);

        Assert.Equal((11, 46L, 10, 1), (r.Segments, r.Words, r.SegmentsWithTerms, r.Repeated));
        Assert.Equal([(@"letters\letter.txt", 4, 15L, 3), ("manual.txt", 7, 31L, 7)], r.Texts.Select(t => (t.Name, t.Segments, t.Words, t.WithTerms)));
        Assert.Equal((11, 10, 3), (r.EntriesInTermbase, r.Entries.Count, r.Never));
        (int, int, int, int, int) Figures(int entry) => Of(r, entry) is var e ? (e.Occurrences, e.AsItIs, e.OtherForm, e.Segments, e.Texts) : default;
        Assert.Equal((4, 3, 1, 3, 1), Figures(_cable));
        Assert.Equal((2, 2, 0, 1, 1), Figures(_ink));
        Assert.Equal((2, 2, 0, 2, 2), Figures(_tray));
        Assert.Equal((1, 1, 0, 1, 1), Figures(_laser));
        Assert.Equal((1, 1, 0, 1, 1), Figures(_login));
        Assert.Equal((1, 1, 0, 1, 1), Figures(_aid));
        Assert.Equal((1, 0, 1, 1, 1), Figures(_fan));
        foreach (var never in new[] { _aids, _toner, _duplex })
        {
            Assert.Equal((0, 0, 0, 0, 0), Figures(never));
            Assert.Null(Of(r, never).First);
        }

        // By term: the preferred and the admitted one of the cable, each where it is first.
        Assert.Equal([("power cable", TermStatus.Preferred, 2, 1, 2, "1"), ("mains lead", TermStatus.Admitted, 1, 0, 1, "3")],
            Of(r, _cable).Terms.Select(t => (t.Term, t.Status, t.AsItIs, t.OtherForm, t.Segments, t.First!.Location)));
        Assert.Equal(new FirstPlace(@"letters\letter.txt", "1", "Check the paper tray."), Of(r, _tray).First);

        Assert.Equal([3, 4, 3, 0, 0], r.ByFrequency);
        Assert.Equal([_cable, _ink, _tray, _laser, _aid, _login, _fan], r.MostFrequent.Select(e => e.Entry));
        Assert.Equal([_fan], r.Entries.Where(e => e.OnlyOtherForms).Select(e => e.Entry));
    }

    [Theory]
    [InlineData(0, "never")]
    [InlineData(1, "once")]
    [InlineData(2, "2 to 9 times")]
    [InlineData(9, "2 to 9 times")]
    [InlineData(10, "10 to 99 times")]
    [InlineData(99, "10 to 99 times")]
    [InlineData(100, "100 times or more")]
    public void Groups_the_entries_by_how_often_they_are_found(int occurrences, string group) => Assert.Equal(group, TermbaseCheckResult.FrequencyOf(occurrences));

    [Fact]
    public void A_term_inside_a_longer_one_of_its_entry_is_the_longer_one()
    {
        Text("a.txt", "Printing ink dries.", "Printing inks dry.");

        var ink = Of(Run(_texts), _ink);

        // "ink" is forbidden, and the texts have it only as a part of the preferred term.
        Assert.Equal([("printing ink", 1, 1), ("ink", 0, 0)], ink.Terms.Select(t => (t.Term, t.AsItIs, t.OtherForm)));
        Assert.False(ink.OnlyForbidden);
    }

    [Fact]
    public void A_forbidden_spelling_is_told_from_the_preferred_one_by_how_the_text_writes_it()
    {
        Text("a.txt", "Log in first.", "Then log-in again.", "To log in, wait.");

        var terms = Of(Run(_texts), _login).Terms;

        Assert.Equal([("log in", TermStatus.Preferred, 2), ("log-in", TermStatus.Forbidden, 1)], terms.Select(t => (t.Term, t.Status, t.Occurrences)));
    }

    [Fact]
    public void Spellings_that_arent_forbidden_are_one_term()
    {
        var path = Path.Combine(_folder, "Spellings.ttb");
        var def = new TermbaseDefinition { Name = "Spellings" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        using (var tb = TtbTermbase.Create(path, def))
        {
            var e = Entry.New();
            var english = e.AddLanguage("English", "EN-GB");
            foreach (var t in new[] { "e-mail", "E-mail", "message" }) english.AddTerm(t);
            tb.AddEntry(e, "test");
        }
        Text("a.txt", "An e-mail came.", "E-mail is quick.");

        var r = TermbaseCheck.Run(path, [_texts], "en", Cancel);

        var entry = Assert.Single(r.Entries);
        Assert.Equal(["e-mail / E-mail: 2", "message: 0"], entry.Terms.Select(t => $"{string.Join(" / ", t.Spellings)}: {t.Occurrences}"));
        Assert.Equal((2, 1), (r.RareTerms(true).Terms, r.RareTerms(true).Never));
    }

    [Fact]
    public void A_term_in_capitals_isnt_counted_for_the_ordinary_word()
    {
        Text("a.txt", "The aid arrived.", "First aids.", "Two patients have AIDS.");

        var r = Run(_texts);

        Assert.Equal((1, 1), (Of(r, _aids).Occurrences, Of(r, _aids).Segments));
        Assert.Equal("3", Of(r, _aids).First!.Location);
    }

    [Fact]
    public void Names_the_forbidden_terms_still_in_use_and_the_entries_found_only_by_one()
    {
        Manual();
        Text("more.txt", "The laser jet hums.", "This laser jet is new.");

        var r = Run(_texts);

        Assert.Equal((3, 3), (r.ForbiddenTerms, r.Forbidden.Count));
        Assert.Equal([("laser jet", 3, 3, 2), ("ink", 1, 1, 1), ("log-in", 1, 1, 1)], r.Forbidden.Select(f => (f.Term.Term, f.Term.Occurrences, f.Term.Segments, f.Term.Texts)));
        Assert.Equal((@"letters\letter.txt", "2"), (r.Forbidden[0].Term.First!.Text, r.Forbidden[0].Term.First!.Location));
        Assert.Equal([("laser printer", 0), ("printing ink", 1), ("log in", 0)], r.Forbidden.Select(f => (Assert.Single(f.Preferred).Term, f.Preferred[0].Occurrences)));
        // The ink's preferred term is there too.
        Assert.Equal([_laser, _login], r.OnlyForbidden.Select(e => e.Entry));
    }

    [Fact]
    public void Shows_what_the_unused_entries_have_in_common()
    {
        Manual();

        var r = Run(_texts);

        Assert.Equal([("1 word", 5, 2), ("2 words", 4, 0), ("4 words", 1, 1)], r.ByWords.Select(g => (g.Name, g.Entries, g.Never)));
        Assert.Equal([("1 term", 6, 3), ("2 terms", 4, 0)], r.ByTerms.Select(g => (g.Name, g.Entries, g.Never)));
        // AIDS and the duplex unit have a capital; only the duplex unit has a digit, and brackets with a slash.
        Assert.Equal([("a capital letter", 2, 2, 8, 1), ("a digit", 1, 1, 9, 2), ("a bracket, slash or comma", 1, 1, 9, 2)],
            r.BySign.Select(s => (s.With.Name, s.With.Entries, s.With.Never, s.Others.Entries, s.Others.Never)));
        Assert.Equal(("Part of speech", "Subject field", null), (r.PartOfSpeechField, r.SubjectField, r.TermTypeField));
        Assert.Equal([("(none)", 9, 3), ("verb", 1, 0)], r.ByValue(e => e.PartsOfSpeech).Select(g => (g.Name, g.Entries, g.Never)));
        Assert.Equal([("(none)", 7, 2), ("Supplies", 2, 1), ("Power", 1, 0)], r.ByValue(e => e.SubjectFields).Select(g => (g.Name, g.Entries, g.Never)));
    }

    [Fact]
    public void Repeated_segments_count_each_time()
    {
        Text("a.txt", "Open the paper tray.", "Open the paper tray.");
        Text("b.txt", "Open the paper tray.", "Refill it.");

        var r = Run(_texts);

        Assert.Equal((3, 3, 2), (Of(r, _tray).Occurrences, Of(r, _tray).Segments, Of(r, _tray).Texts));
        Assert.Equal((2, 4), (r.Repeated, r.Segments));
    }

    [Fact]
    public void Terms_are_rare_as_in_the_paper_and_only_with_enough_words()
    {
        Text("a.txt", "Open the paper tray.", "The paper tray is empty.", "The aid arrived.");
        var few = Run(_texts);
        TermbaseCheckResult With(long words) => few with { Texts = [few.Texts[0] with { Words = words }] };

        // 14 terms: the tray twice, the aid once, 12 never.
        Assert.False(With(399_999).RareGiven);
        Assert.Equal(new TermShare(14, 12, 0), With(399_999).RareTerms(true));
        Assert.True(With(400_000).RareGiven);
        Assert.Equal((1, new TermShare(14, 12, 1)), (With(400_000).MostWhenRare, With(400_000).RareTerms(true)));
        Assert.Equal((1, 2), (With(799_999).MostWhenRare, With(800_000).MostWhenRare));
        Assert.Equal(new TermShare(14, 12, 2), With(800_000).RareTerms(true));
        Assert.Equal((10, 20), (With(4_000_000).MostWhenRare, With(8_000_000).MostWhenRare));

        Assert.Contains("- Terms never found: 85.7% as the termbase has them, 85.7% with their other forms.  Rare terms (at most 10 times in 4 million words) aren't given: that takes 400,000 words, and the texts have 399,999.\n", Report.ShortAnswer(With(399_999), null));
        Assert.Contains("- Terms never found or rare: 92.9% as the termbase has them, 92.9% with their other forms.  Rare is at most once in these texts (10 times in 4 million words, Warburton 2014).\n", Report.ShortAnswer(With(400_000), null));
        var report = Report.Markdown(With(800_000));
        Assert.Contains("| Counted | Terms | Never found | Rare | Never found or rare |\n|---|---|---|---|---|\n| As the termbase has them | 14 | 12 (85.7%) | 2 (14.3%) | 100.0% |\n", report);
    }

    [Fact]
    public void Terms_in_a_language_without_spaces_are_found_and_words_arent_counted()
    {
        Text("a.txt", "打开打印机。", "关闭。");

        var r = TermbaseCheck.Run(_termbase, [_texts], "zh", Cancel);

        Assert.Equal((1, 1, 1), (r.Entries.Count, r.Entries[0].Occurrences, r.SegmentsWithTerms));
        Assert.Equal((false, false), (r.WordsCounted, r.RareGiven));
        var answer = Report.ShortAnswer(r, null);
        Assert.StartsWith("**'Office.ttb' against 1 text, Chinese (ZH-CN)** (2 segments)\n", answer);
        Assert.Contains("Rare terms aren't given, as words can't be counted in a language written without spaces between them.", answer);
        Assert.Contains("\n- The termbase marks no term deprecated or superseded in this language.\n", answer);
        Assert.Contains("| Text | Segments | With a termbase term | Share |\n|---|---|---|---|\n| a.txt | 2 | 1 | 50.0% |\n", Report.Markdown(r));
    }

    [Fact]
    public void The_same_text_in_many_files_has_the_same_counts()
    {
        Manual();
        var one = Run(_texts);
        var lines = Directory.GetFiles(_texts, "*.txt", SearchOption.AllDirectories).SelectMany(f => File.ReadAllLines(f)).ToList();
        var many = Path.Combine(_folder, "many");
        Directory.CreateDirectory(many);
        for (var i = 0; i < lines.Count; i++) File.WriteAllText(Path.Combine(many, $"{i:00}.txt"), lines[i]);

        var r = Run(many);

        Assert.Equal(11, r.Texts.Count);
        Assert.Equal(one.Entries.Select(e => (e.Entry, e.AsItIs, e.OtherForm, e.Segments)), r.Entries.Select(e => (e.Entry, e.AsItIs, e.OtherForm, e.Segments)));
        Assert.Equal((one.Words, one.Repeated, one.SegmentsWithTerms), (r.Words, r.Repeated, r.SegmentsWithTerms));
    }

    // ---- the kinds of text ----

    [Fact]
    public void Reads_a_bilingual_file_on_the_side_in_the_language()
    {
        var pairs = new (string, string?)[] { ("The power cable is black.", "Das Netzkabel ist schwarz."), ("Open the paper tray.", null) };
        var file = TestFiles.Sdlxliff(_texts, "a.docx.sdlxliff", "en-GB", "de-DE", pairs);
        var memory = Tmx("memory.tmx", ("The toner is empty.", "Der Toner ist leer."));

        var english = Run(file, memory);
        Assert.Equal([("a.docx.sdlxliff", 2, 0), ("memory.tmx", 1, 0)], english.Texts.Select(t => (t.Name, t.Segments, t.Untranslated)));
        Assert.Equal((1, 1, 1), (Of(english, _cable).Occurrences, Of(english, _tray).Occurrences, Of(english, _toner).Occurrences));

        var german = TermbaseCheck.Run(_termbase, [file, memory], "de", Cancel);
        Assert.Equal([("a.docx.sdlxliff", 1, 1), ("memory.tmx", 1, 0)], german.Texts.Select(t => (t.Name, t.Segments, t.Untranslated)));
        Assert.Equal((1, 0, 1), (Of(german, _cable).Occurrences, Of(german, _tray).Occurrences, Of(german, _toner).Occurrences));
        Assert.Contains("\n- Segments without a translation, left out: 1.\n", Report.ShortAnswer(german, null));
    }

    [Theory]
    [InlineData(".sdlproj")]
    [InlineData(".sdlppx")]
    [InlineData("folder")]
    public void Reads_a_project_a_package_and_a_folder_with_a_project(string kind)
    {
        var path = Project(Path.Combine(_texts, "Proj"));
        if (kind == "folder") path = _texts;
        else if (kind == ".sdlppx")
        {
            path = Path.Combine(_folder, "Proj.sdlppx");
            ZipFile.CreateFromDirectory(Path.Combine(_texts, "Proj"), path);
        }

        // The source text once, though manual.txt is there in two target languages.
        var english = Run(path);
        Assert.Equal([("Proj: manual.txt", 2), ("Proj: more.txt", 2)], english.Texts.Select(t => (t.Name, t.Segments)));
        Assert.Equal((2, 2, 1, 1), (Of(english, _cable).Occurrences, Of(english, _cable).Texts, Of(english, _tray).Occurrences, Of(english, _toner).Occurrences));
        Assert.Empty(english.NotRead);

        var german = TermbaseCheck.Run(_termbase, [path], "German", Cancel);
        Assert.Equal([("Proj: manual.txt", 2, 0), ("Proj: more.txt", 1, 1)], german.Texts.Select(t => (t.Name, t.Segments, t.Untranslated)));
        Assert.Equal((2, 1, 0), (Of(german, _cable).Occurrences, Of(german, _tray).Occurrences, Of(german, _toner).Occurrences));
    }

    [Fact]
    public void A_file_with_another_region_is_read_and_named()
    {
        var file = TestFiles.Sdlxliff(_texts, "us.sdlxliff", "en-US", "de-DE", ("The paper tray is empty.", null));

        var r = Run(file);

        Assert.Equal(1, Of(r, _tray).Occurrences);
        Assert.Contains("Regions differ: there are texts in en-US; the termbase has EN-GB.  Terms were matched by language.\n", Report.Summary(r, null));
    }

    // ---- no text twice ----

    [Fact]
    public void A_document_that_is_there_as_sdlxliff_too_is_read_once()
    {
        var document = Text("a.txt", "The power cable is black.", "Open the paper tray.");
        TestFiles.Sdlxliff(_texts, "a.txt.sdlxliff", "en-GB", "de-DE", ("The power cable is black.", "Das Netzkabel ist schwarz."), ("Open the paper tray.", "Öffnen Sie das Papierfach."));

        var r = Run(_texts);

        Assert.Equal(["a.txt.sdlxliff"], r.Texts.Select(t => t.Name));
        Assert.Equal((1, 1), (Of(r, _cable).Occurrences, Of(r, _tray).Occurrences));
        Assert.Equal(["a.txt: Its text is read already, in a.txt.sdlxliff."], Named(r.LeftOut));
        // The same when the files are given one by one, and a file given twice.
        Assert.Equal(["a.txt.sdlxliff"], Run(document, document, Path.Combine(_texts, "a.txt.sdlxliff")).Texts.Select(t => t.Name));
        const string leftOut = "Left out, as the same document is read from another file, in this language or as its translation";
        Assert.Contains($"\n- {leftOut}: 1 file.\n", Report.ShortAnswer(r, null));
        Assert.Contains($"\n{leftOut} (of 1):\n- a.txt: Its text is read already, in a.txt.sdlxliff.\n", Report.Summary(r, null));
        Assert.Contains($"\n## {leftOut}\n\n| File | Why |\n|---|---|\n| a.txt | Its text is read already, in a.txt.sdlxliff. |\n", Report.Markdown(r));

        // For the German side the document is the original of the file, not a German text.
        var german = TermbaseCheck.Run(_termbase, [_texts], "de", Cancel);
        Assert.Equal(["a.txt.sdlxliff"], german.Texts.Select(t => t.Name));
        Assert.Equal(["a.txt: It is in en-GB: it has the source text of a.txt.sdlxliff."], Named(german.LeftOut));
    }

    [Fact]
    public void A_document_and_an_sdlxliff_that_are_part_of_a_project_are_read_once()
    {
        Project(Path.Combine(_texts, "Proj"));
        Text(@"originals\manual.txt", "The power cable is black.", "Open the paper tray.");
        TestFiles.Sdlxliff(_texts, "manual.txt.sdlxliff", "en-GB", "de-DE", ("The power cable is black.", "Das Netzkabel ist schwarz."), ("Open the paper tray.", "Öffnen Sie das Papierfach."));

        var r = Run(_texts);

        Assert.Equal(["Proj: manual.txt", "Proj: more.txt"], r.Texts.Select(t => t.Name));
        Assert.Equal((2, 1), (Of(r, _cable).Occurrences, Of(r, _tray).Occurrences));
        Assert.Equal(["manual.txt.sdlxliff: Its text is read already, in Proj: manual.txt.", @"originals\manual.txt: Its text is read already, in Proj: manual.txt."], Named(r.LeftOut).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Files_with_one_name_and_different_texts_are_all_read()
    {
        Text(@"one\index.txt", "The power cable is black.");
        Text(@"two\index.txt", "Open the paper tray.");
        TestFiles.Sdlxliff(_texts, "index.txt.sdlxliff", "en-GB", "de-DE", ("The toner is empty.", "Der Toner ist leer."));

        var r = Run(_texts);

        Assert.Equal(["index.txt.sdlxliff", @"one\index.txt", @"two\index.txt"], r.Texts.Select(t => t.Name));
        Assert.Empty(r.LeftOut);
    }

    // ---- what can't be read ----

    [Fact]
    public void Files_that_cant_be_read_are_named_and_dont_stop_the_check()
    {
        Text("a.txt", "Open the paper tray.");
        Text("damaged.docx", "This isn't a Word document.");
        Text("empty.txt");
        Text("photo.png", "x");
        Text("photo2.png", "x");
        TestFiles.Sdlxliff(_texts, "french.sdlxliff", "fr-FR", "de-DE", ("Le câble est noir.", "Das Kabel ist schwarz."));

        var r = Run(_texts, Path.Combine(_folder, "missing.txt"), _termbase);

        Assert.Equal((1, 1), (r.Texts.Count, Of(r, _tray).Occurrences));
        var reasons = r.NotRead.ToDictionary(f => Path.GetFileName(f.Name), f => f.Reason);
        Assert.Equal(["Office.ttb", "damaged.docx", "empty.txt", "french.sdlxliff", "missing.txt"], reasons.Keys.Order(StringComparer.Ordinal));
        Assert.StartsWith("It can't be read: ", reasons["damaged.docx"]);
        Assert.Equal("It has no text.", reasons["empty.txt"]);
        Assert.Equal("It is fr-FR to de-DE, without en-GB text.", reasons["french.sdlxliff"]);
        Assert.Equal("There is no file or folder with this path.", reasons["missing.txt"]);
        Assert.StartsWith("It isn't a file that can be read: ", reasons["Office.ttb"]);
        Assert.Equal([(".png", 2)], r.OtherKinds);

        var answer = Report.ShortAnswer(r, null);
        Assert.Contains("\n**Warnings**\n- Not read: ", answer);
        Assert.Contains("\n- Not read: french.sdlxliff.  It is fr-FR to de-DE, without en-GB text.\n", answer);
        Assert.Contains("| french.sdlxliff | It is fr-FR to de-DE, without en-GB text. |\n", Report.Markdown(r));
        Assert.Contains("Files of other kinds in the folders, not read: 2 .png.\n", Report.Summary(r, null));
    }

    [Fact]
    public void The_short_answer_names_five_files_that_werent_read()
    {
        Text("a.txt", "Open the paper tray.");
        for (var i = 1; i <= 7; i++) Text($"empty{i}.txt");

        var answer = Report.ShortAnswer(Run(_texts), null);

        Assert.Contains("- Not read: empty5.txt.  It has no text.\n- 2 more files not read.  The report lists them.\n", answer);
        Assert.DoesNotContain("empty6", answer);
    }

    [Fact]
    public void Refuses_what_it_cant_check()
    {
        var text = Text("a.txt", "Open the paper tray.");
        var empty = Text("empty.txt");
        string Refused(string termbase, string[] texts, string language) => Assert.Throws<CheckException>(() => TermbaseCheck.Run(termbase, texts, language, Cancel)).Message;

        Assert.Contains("missing.ttb", Refused(Path.Combine(_folder, "missing.ttb"), [text], "en"));
        Assert.StartsWith("Give at least one text", Refused(_termbase, [" "], "en"));
        Assert.StartsWith("The language of the texts is needed", Refused(_termbase, [text], ""));
        Assert.Contains("Spanish", Refused(_termbase, [text], "Spanish"));
        Assert.Equal("The termbase has no terms in French (FR-FR).", Refused(_termbase, [text], "French"));
        Assert.Equal("There is no text in English (EN-GB) to check.  empty.txt: It has no text.", Refused(_termbase, [empty], "en"));
        // The tool gives the person the same sentence.
        Assert.Equal("There is no text in English (EN-GB) to check.  empty.txt: It has no text.",
            Assert.Throws<McpException>(() => TermbaseTools.CheckTermbase(_termbase, [empty], "en", cancellationToken: Cancel)).Message);
    }

    // ---- the answer, the report and the workbook ----

    [Fact]
    public void The_short_answer_has_the_figures_in_a_few_lines()
    {
        Manual();

        var parts = TermbaseTools.CheckTermbaseForPerson(_termbase, [_texts], "en", cancellationToken: Cancel).Content.Cast<TextContentBlock>().ToList();

        Assert.Equal(2, parts.Count);
        Assert.Equal([Role.User, Role.Assistant], parts[0].Annotations!.Audience!);
        Assert.Null(parts[1].Annotations);
        var report = Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder!, "termbase_Office_*.md"));
        var workbook = Path.ChangeExtension(report, ".xlsx");
        Assert.True(File.Exists(workbook));
        Assert.Equal($"""
            **'Office.ttb' against 2 texts, English (EN-GB)** (11 segments and 46 words)
            - Entries never found: 3 of 10 (30.0%).  Found once: 4; 2 to 9 times: 3; 10 to 99 times: 0; 100 times or more: 0.
            - Never found, by the words in an entry's shortest term: 1 word 40.0% of 5; 2 words 0.0% of 4; 4 words 100.0% of 1.
            - Entries found only in another form than the termbase's: 1.  Another form is a word with the same stem, which can be another word: regulator for regulation.
            - Terms never found: 42.9% as the termbase has them, 35.7% with their other forms.  Rare terms (at most 10 times in 4 million words) aren't given: that takes 400,000 words, and the texts have 46.
            - Entries found only by a forbidden term: 2.
            - Forbidden terms still in use: 3 of 3.  Most often: ink once (preferred printing ink once); laser jet once (preferred laser printer never); log-in once (preferred log in never).
            - Most frequent entries: power cable and mains lead 4 times (3 as it is); printing ink and ink 2 times; paper tray 2 times; laser jet once; aid once.  The Lab can't tell a term from a word of the general language.  Such words are usually among the most frequent entries, so look through those.
            - Repeated segments, whose terms count each time: 1 of 11.
            - An entry that isn't found isn't a bad entry: it can be rare or new, or be there to steer writers, and the texts can be too few or the wrong ones for it.

            **Terms not in the termbase**
            - Candidate terms that occur at least twice: 3.  Already in the termbase: 2; not in it: 1.
            - Most frequent terms of two or more words (of 1): Check the paper tray 2 times.
            - Candidates are found by frequency (word sequences that recur), not judged: some won't be terms.

            The workbook, with a row for every entry and for every term not in the termbase: {workbook}

            The full report: {report}

            """.ReplaceLineEndings("\n"), parts[0].Text);
    }

    [Fact]
    public void The_summary_and_the_report_have_the_lists()
    {
        Manual();
        var r = Run(_texts);

        var summary = Report.Summary(r, null);
        Assert.Contains("Texts read: 2, with 11 segments and 46 words.\nSegments with at least one termbase term: 10 (90.9%).\n", summary);
        Assert.Contains("Entries with a term in this language: 10 of the termbase's 11, with 14 terms.\n", summary);
        Assert.Contains($"\nEntries found only by a forbidden term (of 2):\n- entry {_laser}, once in 1 segment of 1 text: laser jet (forbidden, 1)\n", summary);
        Assert.Contains($"- entry {_ink}: ink once (preferred printing ink once); first in manual.txt 4\n", summary);
        Assert.Contains($"- entry {_cable}, 4 times in 3 segments of 1 text: power cable (2 as it is, 1 in another form); mains lead (1)\n", summary);
        Assert.Contains("- Subject field: (none) 28.6% of 7; Supplies 50.0% of 2; Power 0.0% of 1\n", summary);

        var report = Report.Markdown(r);
        Assert.StartsWith("# Termbase check: Office.ttb\n\n", report);
        Assert.Contains("| Found | Entries | Share |\n|---|---|---|\n| never | 3 | 30.0% |\n| once | 4 | 40.0% |\n| 2 to 9 times | 3 | 30.0% |\n| 10 to 99 times | 0 | 0.0% |\n| 100 times or more | 0 | 0.0% |\n", report);
        Assert.Contains("| Counted | Terms | Never found |\n|---|---|---|\n| As the termbase has them | 14 | 6 (42.9%) |\n| With their other forms | 14 | 5 (35.7%) |\n", report);
        Assert.Contains($"| {_laser} | laser jet | 1 | 1 | 1 | laser printer | letters\\letter.txt 2: The laser jet is old. |\n", report);
        Assert.Contains($"| {_ink} | ink | 1 | 1 | 0 | 1 | 1 | printing ink (1) | manual.txt 4: Printing ink is not ink. |\n", report);
        Assert.Contains("### Every term has a digit\n\n| Has one | Entries | Never found | Share |\n|---|---|---|---|\n| yes | 1 | 1 | 100.0% |\n| no | 9 | 2 | 22.2% |\n", report);
        Assert.Contains($"| {_cable} | power cable (2 as it is, 1 in another form); mains lead (1) | 4 | 3 | 1 | 3 | 1 |\n", report);
        Assert.Contains("| Text | Segments | Words | With a termbase term | Share |\n|---|---|---|---|---|\n| letters\\letter.txt | 4 | 15 | 3 | 75.0% |\n| manual.txt | 7 | 31 | 7 | 100.0% |\n", report);
        // The entries never found are in the workbook only.
        Assert.DoesNotContain("toner", report);
    }

    [Fact]
    public void Warns_where_inflected_terms_arent_recognised()
    {
        Text("a.txt", "Wyłącz drukarkę.");

        var r = TermbaseCheck.Run(_termbase, [_texts], "Polish", Cancel);

        Assert.Contains("\n**Warnings**\n- Inflected terms aren't recognised in Polish.  A term in another form than the termbase's isn't found", Report.ShortAnswer(r, null));
        Assert.Contains("Warning: Inflected terms aren't recognised in Polish.", Report.Markdown(r));
        Assert.Contains("## Most frequent entries\n\nNo entry is in the texts.\n", Report.Markdown(r));
    }

    [Fact]
    public void The_workbook_has_a_row_for_every_entry()
    {
        Manual();
        var path = TermbaseWorkbook.Write(Run(_texts), Path.Combine(_folder, "entries.xlsx"));

        using var doc = SpreadsheetDocument.Open(path, false);
        Assert.Empty(new OpenXmlValidator().Validate(doc, Cancel).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        List<List<string>> Rows(string name)
        {
            var sheet = doc.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == name);
            return ((WorksheetPart)doc.WorkbookPart.GetPartById(sheet.Id!)).Worksheet.Descendants<Row>().Select(r => r.Elements<Cell>().Select(c => c.InnerText).ToList()).ToList();
        }
        var rows = Rows(TermbaseWorkbook.EntriesSheet);
        Assert.Equal(TermbaseWorkbook.Columns, rows[0]);
        Assert.Equal(new[] { _cable, _ink, _tray, _laser, _aid, _login, _fan, _aids, _toner, _duplex }.Select(e => $"{e}"), rows.Skip(1).Select(r => r[0]));
        Assert.Equal([$"{_cable}", "power cable; mains lead", "4", "3", "1", "3", "1", "2 to 9 times", "power cable (2 as it is, 1 in another form); mains lead (1)", "", "",
            "manual.txt", "1", "2", "2", "", "Power", ""], rows[1]);
        Assert.Equal([$"{_login}", "log in; log-in", "1", "1", "0", "1", "1", "once", "log-in (forbidden, 1)", "yes", "log-in", @"letters\letter.txt", "3", "2", "2", "verb", "", ""], rows[6]);
        Assert.Equal([$"{_toner}", "toner", "0", "0", "0", "0", "0", "never", "", "", "", "", "", "1", "1", "", "Supplies", ""], rows[9]);
        var about = Rows(TermbaseWorkbook.AboutSheet).ToDictionary(r => r[0], r => r[1]);
        Assert.Equal("English (EN-GB)", about["Language"]);
        Assert.EndsWith("A capital letter makes no difference, except in an abbreviation such as IT or AIDS.", about["As in the termbase"]);
    }
}
