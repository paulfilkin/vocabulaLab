using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>
/// How often the translations follow each entry of a termbase (#123), with counts worked out by hand: the outcomes over
/// several texts, the segments that count, which file of a document is read, the entries to review, and what the answer,
/// the report and the workbook have.  What there is without a target language is in <see cref="TermbaseCheckTests"/>.
/// </summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class TermbaseTranslationsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _texts;
    private readonly int _cable, _tray, _fan, _lamp, _button, _lock;

    public TermbaseTranslationsTests()
    {
        _texts = Path.Combine(_folder, "texts");
        Directory.CreateDirectory(_texts);
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Polish", "PL-PL"));
        def.Languages.Add(new IndexDefinition("French", "FR-FR"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(_termbase, def);
        _cable = Add(tb, "power cable", ["Netzkabel", "Stromkabel:admitted", "Kabel:deprecated"]);
        _tray = Add(tb, "paper tray", ["Papierfach"], ["podajnik"]);
        _fan = Add(tb, "fan", ["Lüfter:admitted"]);
        _lamp = Add(tb, "lamp", []);
        _button = Add(tb, "key", ["Taste"]);
        _lock = Add(tb, "key", ["Schlüssel"]);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>An entry; a term is preferred unless a status follows it after a colon.</summary>
    private static int Add(TtbTermbase tb, string english, string[] german, string[]? polish = null)
    {
        var e = Entry.New();
        foreach (var (language, locale, terms) in new[] { ("English", "EN-GB", new[] { english }), ("German", "DE-DE", german), ("Polish", "PL-PL", polish ?? []) })
        {
            if (terms.Length == 0) continue;
            var group = e.AddLanguage(language, locale);
            foreach (var term in terms.Select(t => t.Split(':'))) group.AddTerm(term[0]).AddField("Status", term.Length > 1 ? term[1] : "preferred");
        }
        return tb.AddEntry(e, "test");
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Tmx(string name, params (string En, string De)[] pairs) => TmxInto("de-DE", name, pairs);

    private string TmxInto(string target, string name, params (string Source, string Target)[] pairs)
    {
        var path = Path.Combine(_texts, name);
        File.WriteAllText(path, $"""
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body>{string.Concat(pairs.Select(p => $"""<tu><tuv xml:lang="en-GB"><seg>{p.Source}</seg></tuv><tuv xml:lang="{target}"><seg>{p.Target}</seg></tuv></tu>"""))}</body></tmx>
            """);
        return path;
    }

    /// <summary>An SDLXLIFF file in a subfolder of the texts, its segments translated, a null one empty.</summary>
    private string Sdlxliff(string folder, string name, string source, string target, params (string, string?)[] pairs)
    {
        var path = Path.Combine(_texts, folder);
        Directory.CreateDirectory(path);
        return TestFiles.Sdlxliff(path, name, source, target, pairs);
    }

    /// <summary>A project from en-GB in a folder of its own, with a file of one segment in each language given for it.</summary>
    private string Project(string[] targets, params (string File, string[] Languages)[] files)
    {
        var folder = Path.Combine(_texts, "Proj");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Proj.sdlproj");
        static string Version(string language, string file) =>
            $"""<LanguageFile LanguageCode="{language}"><FileVersions><FileVersion VersionNumber="1" FileName="{file}.sdlxliff" PhysicalPath="{language}\{file}.sdlxliff"/></FileVersions></LanguageFile>""";
        var directions = string.Concat(targets.Select(t => $"""<LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="{t}"/>"""));
        var listed = string.Concat(files.Select(f => $"""<ProjectFile Role="Translatable" Name="{f.File}"><LanguageFiles>{string.Concat(f.Languages.Select(l => Version(l, f.File)))}</LanguageFiles></ProjectFile>"""));
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Project>
              <LanguageDirections>{directions}</LanguageDirections>
              <ProjectFiles>{listed}</ProjectFiles>
            </Project>
            """);
        foreach (var (file, languages) in files)
            foreach (var language in languages)
                Sdlxliff(Path.Combine("Proj", language), $"{file}.sdlxliff", "en-GB", language,
                    ("Open the paper tray.", language.StartsWith("de", StringComparison.Ordinal) ? "Öffnen Sie das Papierfach." : "Ouvrez le bac."));
        return path;
    }

    private TermbaseCheckResult Run(params string[] texts) => TermbaseCheck.Run(_termbase, texts, "English", Cancel, "German");

    private static EntryTranslations Of(TermbaseCheckResult r, int entry) => r.Entries.Single(e => e.Entry == entry).Translations!;

    private static (int Segments, int Used, int Inflected, int Admitted, int OnlyForbidden, int None, int Beside) Figures(EntryTranslations t) =>
        (t.Segments, t.Used, t.Inflected, t.Admitted, t.OnlyForbidden, t.None, t.ForbiddenBeside);

    /// <summary>Two texts with 11 segments, 10 of them translated.  The SDLXLIFF file is read first.</summary>
    private string[] Manual() =>
    [
        Tmx("a.tmx",
            ("The power cable is black.", "Das Netzkabel ist schwarz."),     // 1: preferred
            ("Measure the power cable.", "Die Länge des Netzkabels."),       // 2: preferred, in another form
            ("Check the power cable.", "Das Stromkabel prüfen."),            // 3: admitted
            ("A power cable is long.", "Ein Kabel ist lang."),               // 4: only forbidden
            ("Two power cables are here.", "Zwei Leitungen sind hier."),     // 5: none, and the source in another form
            ("Open the paper tray.", "Öffnen Sie das Papierfach.")),         // 6: preferred
        Sdlxliff("", "b.sdlxliff", "en-GB", "de-DE",
            ("The power cable is new.", "Das Netzkabel, kein Kabel."),       // 1: preferred, with a forbidden term beside it
            ("The power cable is old.", null),                               // 2: not translated
            ("Open the paper tray.", "Öffnen Sie es."),                      // 3: none
            ("The fan is loud.", "Der Lüfter ist laut."),                    // 4: no term marked preferred
            ("The lamp is on.", "Die Lampe ist an.")),                       // 5: no target term
    ];

    /// <summary>The manual, and a memory with five more segments for the cable, two with the preferred term and three with none: 5 of 11.</summary>
    private string[] LongManual() =>
    [
        .. Manual(),
        Tmx("c.tmx", ("Take the power cable.", "Das Netzkabel nehmen."), ("Clean the power cable.", "Das Netzkabel reinigen."),
            ("Turn the power cable.", "Drehen."), ("Pull the power cable.", "Ziehen."), ("Push the power cable.", "Drücken.")),
    ];

    // ---- the counts ----

    [Fact]
    public void Counts_what_the_translations_have_for_each_entry_over_the_texts()
    {
        var r = Run(Manual());

        Assert.Equal(("German (DE-DE)", 10, 1, 0), (r.TargetLanguage, r.Translated, r.NotTranslated, r.NotFinished));
        Assert.Equal((6, 2, 1, 1, 1, 1, 1), Figures(Of(r, _cable)));
        Assert.Equal((2, 1, 0, 0, 0, 1, 0), Figures(Of(r, _tray)));
        Assert.Equal((3, 0.5, 1), (Of(r, _cable).WithPreferred, Of(r, _cable).Share, Of(r, _cable).SourceInOtherForm));
        Assert.Equal(["Netzkabel"], Of(r, _cable).Preferred);
        Assert.Equal([("a.tmx", "3"), ("a.tmx", "4"), ("a.tmx", "5")], Of(r, _cable).Missed.Select(m => (m.Text, m.Location)));
        Assert.Equal([new MissedPlace("b.sdlxliff", "3", "Open the paper tray.", "Öffnen Sie es.")], Of(r, _tray).Missed);
        Assert.Equal([_cable, _tray], r.InTranslated.Select(e => e.Entry));

        // Entries without a preferred target term have no outcomes and no share.
        Assert.Equal([(_fan, "no target term marked preferred", 1), (_lamp, "no target term", 1)], r.NotCheckable.Select(e => (e.Entry, e.Translations!.Unchecked!, e.Translations.Segments)));
        Assert.Equal((1, 0, 0, 0, 0, 0, 0), Figures(Of(r, _fan)));
        Assert.Null(Of(r, _fan).Share);
        Assert.Equal((0, null), (Of(r, _button).Segments, Of(r, _button).Share));
    }

    [Fact]
    public void For_one_text_the_counts_are_those_of_the_after_check()
    {
        var repeated = Tmx("repeated.tmx", ("Open the paper tray.", "Öffnen Sie es."), ("Open the paper tray.", "Öffnen Sie es."), ("Press the key.", "Drücken Sie die Taste."));
        foreach (var text in Manual().Append(repeated))
        {
            var after = AfterCheck.Run(text, _termbase, "English", "German", Cancel);
            var r = Run(text);

            Assert.Equal((after.Translated, after.Untranslated), (r.Translated, r.NotTranslated));
            Assert.Equal(after.Entries.OrderBy(e => e.Entry).Select(e => (e.Entry, e.Segments, e.Used, e.Inflected, e.Admitted, e.NotUsed, e.ForbiddenSegments, e.Unchecked)),
                r.Entries.Where(e => e.Translations!.Segments > 0).OrderBy(e => e.Entry).Select(e => (e.Entry, T: e.Translations!))
                    .Select(x => (x.Entry, x.T.Segments, x.T.Used, x.T.Inflected, x.T.Admitted, x.T.OnlyForbidden + x.T.None, x.T.OnlyForbidden + x.T.ForbiddenBeside, x.T.Unchecked)));
        }
    }

    [Fact]
    public void A_target_language_changes_nothing_in_the_counts_of_the_terms()
    {
        var texts = Manual();

        var (without, with) = (TermbaseCheck.Run(_termbase, texts, "English", Cancel), Run(texts));

        Assert.Null(without.TargetLanguage);
        Assert.All(without.Entries, e => Assert.Null(e.Translations));
        Assert.All(without.Texts, t => Assert.Equal((null, null), (t.Translations, t.NoTranslations)));
        Assert.Equal(without.Entries.Select(e => (e.Entry, e.AsItIs, e.OtherForm, e.Segments, e.Texts, e.First)), with.Entries.Select(e => (e.Entry, e.AsItIs, e.OtherForm, e.Segments, e.Texts, e.First)));
        Assert.Equal(without.Texts, with.Texts.Select(t => t with { Translations = null }));
        // The answer has the same lines, and then its own.  The missing terms gain suggestions: MissingTermsTests has those.
        Assert.DoesNotContain("translation", Report.ShortAnswer(without, null));
        Assert.StartsWith(Report.ShortAnswer(without with { Missing = null }, null), Report.ShortAnswer(with with { Missing = null }, null));
    }

    // ---- the segments that count ----

    [Fact]
    public void Drafts_and_rejected_segments_are_left_out_unless_they_are_locked()
    {
        var segments = new (string Attributes, string Target)[]
        {
            ("conf=\"Translated\"", "Papierfach"), ("conf=\"ApprovedTranslation\"", "Papierfach"), ("conf=\"ApprovedSignOff\"", "Papierfach"), ("conf=\"Draft\" locked=\"true\"", "Papierfach"),
            ("conf=\"Draft\"", "Ablage"), ("conf=\"RejectedTranslation\"", "Ablage"), ("conf=\"RejectedSignOff\"", "Ablage"), ("", "Ablage"),
            ("conf=\"Draft\"", ""), ("conf=\"Draft\" locked=\"true\"", ""),
        };
        var units = string.Concat(segments.Select((s, i) => $"""
            <trans-unit id="u{i}"><source>The paper tray.</source><seg-source><mrk mtype="seg" mid="{i + 1}">The paper tray.</mrk></seg-source>
            <target><mrk mtype="seg" mid="{i + 1}">{s.Target}</mrk></target><sdl:seg-defs><sdl:seg id="{i + 1}" {s.Attributes}/></sdl:seg-defs></trans-unit>
            """));
        var path = Path.Combine(_texts, "status.sdlxliff");
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <xliff version="1.2" xmlns="urn:oasis:names:tc:xliff:document:1.2" xmlns:sdl="http://sdl.com/FileTypes/SdlXliff/1.0">
              <file original="test.docx" source-language="en-GB" target-language="de-DE" datatype="x-sdlfilterframework2"><body>{units}</body></file>
            </xliff>
            """);

        var r = Run(path);

        Assert.Equal(new TextTranslations("de-DE", 4, 2, 4), Assert.Single(r.Texts).Translations);
        Assert.Equal((4, 4, 0, 0, 0, 0, 0), Figures(Of(r, _tray)));
        // The terms of the source text count in every segment, whatever its status.
        Assert.Equal(10, r.Entries.Single(e => e.Entry == _tray).Segments);
        Assert.Contains("\n- Translated segments counted: 4, in 1 text.  Segments left out: 2 without a translation; 4 not finished in Studio (drafts and rejected ones that aren't locked).\n", Report.ShortAnswer(r, null));
        Assert.Contains("- Entries that can be checked, in at least 5 translated segments: 0, so there are none to review.\n", Report.ShortAnswer(r, null));
    }

    [Fact]
    public void Texts_that_arent_translated_into_the_language_count_for_the_terms_only()
    {
        File.WriteAllText(Path.Combine(_texts, "a.txt"), "Open the paper tray.");
        Sdlxliff("", "back.sdlxliff", "de-DE", "en-GB", ("Öffnen Sie das Fach.", "Open the paper tray."));
        TmxInto("fr-FR", "french.tmx", ("Open the paper tray.", "Ouvrez le bac."));

        var r = Run(_texts);

        Assert.Equal((3, 0, 0), (r.Entries.Single(e => e.Entry == _tray).Occurrences, r.Translated, Of(r, _tray).Segments));
        Assert.Equal([("a.txt", "It is a document, without translations."), ("back.sdlxliff", "Its en-GB text is the translation, from de-DE."), ("french.tmx", "It is translated into fr-FR, not de-DE.")],
            r.Texts.Select(t => (t.Name, t.NoTranslations!)).Order());
        Assert.EndsWith("""

            **The translations into German (DE-DE)**
            - No translation into German (DE-DE) counts, so there are no shares.
            - Texts without translations from English (EN-GB) into German (DE-DE): 3 of 3.  The report has the reasons.

            """.ReplaceLineEndings("\n"), Report.ShortAnswer(r, null));
        Assert.Contains("| french.tmx | | | | It is translated into fr-FR, not de-DE. |\n", Report.Markdown(r));
    }

    [Fact]
    public void A_memory_unit_without_the_target_language_counts_for_the_terms_and_has_no_translation()
    {
        var path = Path.Combine(_texts, "three.tmx");
        static string Unit(string language, string target) =>
            $"""<tu><tuv xml:lang="en-GB"><seg>Open the paper tray.</seg></tuv><tuv xml:lang="{language}"><seg>{target}</seg></tuv></tu>""";
        File.WriteAllText(path, $"""
            <tmx version="1.4"><header srclang="en-GB" datatype="plaintext" segtype="sentence" adminlang="en" creationtool="test" creationtoolversion="1" o-tmf="test"/>
            <body>{Unit("fr-FR", "Ouvrez le bac.")}{Unit("de-DE", "Öffnen Sie das Papierfach.")}{Unit("fr-FR", "Ouvrez-le.")}</body></tmx>
            """);

        var r = Run(path);

        Assert.Equal(new TextTranslations("de-DE", 1, 2, 0), Assert.Single(r.Texts).Translations);
        Assert.Equal((3, 1), (r.Entries.Single(e => e.Entry == _tray).Segments, Of(r, _tray).Segments));
        Assert.Equal((1, 1, 0, 0, 0, 0, 0), Figures(Of(r, _tray)));
    }

    [Fact]
    public void Of_a_document_in_several_languages_the_file_in_the_target_language_is_read()
    {
        Sdlxliff("1", "a.docx.sdlxliff", "en-GB", "fr-FR", ("Open the paper tray.", "Ouvrez le bac."));
        Sdlxliff("2", "a.docx.sdlxliff", "en-GB", "de-DE", ("Open the paper tray.", "Öffnen Sie das Papierfach."));

        Assert.Equal([@"1\a.docx.sdlxliff"], TermbaseCheck.Run(_termbase, [_texts], "en", Cancel).Texts.Select(t => t.Name));
        var r = Run(_texts);

        Assert.Equal([(@"2\a.docx.sdlxliff", 1)], r.Texts.Select(t => (t.Name, t.Translations!.Counted)));
        Assert.Equal([@"1\a.docx.sdlxliff"], r.LeftOut.Select(f => f.Name));
        Assert.Equal((1, 1, 0, 0, 0, 0, 0), Figures(Of(r, _tray)));
    }

    [Fact]
    public void A_project_is_read_in_the_target_language()
    {
        var path = Project(["fr-FR", "de-DE"], ("manual.txt", ["fr-FR", "de-DE"]), ("more.txt", ["fr-FR"]));

        var r = Run(path);

        Assert.Equal([("Proj: manual.txt", 1, null), ("Proj: more.txt", 0, "The project has no de-DE file for it on this computer.")],
            r.Texts.Select(t => (t.Name, t.Translations?.Counted ?? 0, t.NoTranslations)));
        Assert.Equal((1, 1, 0, 0, 0, 0, 0), Figures(Of(r, _tray)));
        Assert.Equal(2, r.Entries.Single(e => e.Entry == _tray).Occurrences);
    }

    [Fact]
    public void Another_region_of_the_target_language_is_read_and_named_but_not_one_of_two()
    {
        var austrian = TmxInto("de-AT", "at.tmx", ("Open the paper tray.", "Öffnen Sie das Papierfach."));

        var r = Run(austrian);

        Assert.Equal((1, 1, 0, 0, 0, 0, 0), Figures(Of(r, _tray)));
        Assert.Contains("\nRegions differ: there are translations into de-AT; the termbase has DE-DE.  Terms were matched by language.\n", Report.Summary(r, null));

        var project = Project(["de-AT", "de-CH"], ("manual.txt", ["de-AT", "de-CH"]));
        Assert.Equal("It has more than one target language that could be de-DE (de-AT, de-CH).  Give one of them as the target language.", Assert.Single(Run(project).Texts).NoTranslations);
        Assert.Equal("de-CH", Assert.Single(TermbaseCheck.Run(_termbase, [project], "en", Cancel, "de-CH").Texts).Translations!.Locale);
    }

    // ---- the entries to review ----

    [Theory]
    [InlineData(4, 0, false)]
    [InlineData(5, 0, true)]
    [InlineData(5, 2, true)]
    [InlineData(5, 3, false)]
    [InlineData(6, 3, false)]
    [InlineData(99, 49, true)]
    [InlineData(100, 50, false)]
    public void An_entry_is_to_be_reviewed_below_half_of_at_least_five_segments(int segments, int preferred, bool toReview)
    {
        Assert.Equal(toReview, new EntryTranslations(segments, preferred, 0, 0, 0, segments - preferred).ToReview);
        // A preferred term in another form counts like one as it is, and an admitted term doesn't.
        Assert.Equal(toReview, new EntryTranslations(segments, 0, preferred, segments - preferred, 0, 0).ToReview);
        Assert.False(new EntryTranslations(segments, 0, 0, 0, 0, 0) { Unchecked = "no target term" }.ToReview);
    }

    [Fact]
    public void The_lowest_share_is_first_then_the_most_segments()
    {
        static (string, string)[] Pairs(string source, string right, int with, int without) =>
            [.. Enumerable.Repeat((source, right), with), .. Enumerable.Repeat((source, "Nichts."), without)];
        // The memory has four segments for the cable, one too few, and a second one the fifth.
        Tmx("a.tmx", [.. Pairs("The power cable.", "Netzkabel", 1, 3), .. Pairs("The paper tray.", "Papierfach", 0, 5), .. Pairs("The key.", "Taste", 0, 6), .. Pairs("The fan.", "Lüfter", 0, 6)]);

        // Both entries for "key" have none in 6 segments, and the tray none in 5.  The fan can't be checked.
        Assert.Equal([_button, _lock, _tray], Run(_texts).ToReview.Select(e => e.Entry));
        Tmx("b.tmx", ("Take the power cable.", "Nichts."));
        var r = Run(_texts);

        Assert.Equal([(_button, 0.0), (_lock, 0.0), (_tray, 0.0), (_cable, 0.2)], r.ToReview.Select(e => (e.Entry, e.Translations!.Share!.Value)));
        Assert.Equal(3, Of(r, _tray).Missed.Count);
    }

    [Fact]
    public void Names_the_other_entries_with_the_same_source_term()
    {
        Tmx("a.tmx", [.. Enumerable.Repeat(("Press the keys.", "Drücken Sie die Taste."), 5)]);

        var r = Run(_texts);

        Assert.Equal([_lock], r.ToReview.Select(e => e.Entry));
        Assert.Equal([_button], Of(r, _lock).SameTerm);
        Assert.Equal([_lock], Of(r, _button).SameTerm);
        Assert.Empty(Of(r, _tray).SameTerm);
        Assert.Equal(5, Of(r, _lock).SourceInOtherForm);
        Assert.Contains($"\n- entry {_lock}, key (preferred Schlüssel): 0.0% of 5 segments; admitted 0, only forbidden 0, none 5; the source term in another form in 5; the same source term as entry {_button}; first without it in a.tmx 1\n", Report.Summary(r, null));
        Assert.Contains($"| {_lock} | key | Schlüssel | 5 | 0 | 0.0% | 0 | 0 | 5 | 5 | {_button} |\n", Report.Markdown(r));
    }

    // ---- the warning and the refusals ----

    [Fact]
    public void Warns_where_inflected_terms_of_the_target_language_arent_recognised()
    {
        TmxInto("pl-PL", "a.tmx", ("Open the paper tray.", "Otwórz podajnik."));

        var r = TermbaseCheck.Run(_termbase, [_texts], "en", Cancel, "Polish");

        Assert.Equal((1, 1, 0, 0, 0, 0, 0), Figures(Of(r, _tray)));
        const string warning = "Inflected terms aren't recognised in Polish, the target language.  A correct term in another form than the termbase's counts as not used";
        Assert.Contains($"\n**Warnings**\n- {warning}", Report.ShortAnswer(r, null));
        Assert.Contains($"Warning: {warning}", Report.Summary(r, null));
        Assert.Contains($"Warning: {warning}", Report.Markdown(r));
        Assert.DoesNotContain("Warnings", Report.ShortAnswer(Run(Manual()), null));
    }

    [Fact]
    public void Refuses_a_target_language_it_cant_check()
    {
        var text = Tmx("a.tmx", ("Open the paper tray.", "Öffnen Sie das Papierfach."));
        string Refused(string target) => Assert.Throws<CheckException>(() => TermbaseCheck.Run(_termbase, [text], "English", Cancel, target)).Message;

        Assert.Equal("The target language is the language of the texts, English (EN-GB).  Give the language they are translated into, or leave it out.", Refused("en"));
        Assert.Equal("No entry with a term in English (EN-GB) has one in French (FR-FR), so the translations can't be checked.", Refused("French"));
        Assert.StartsWith("The termbase has no language 'Spanish'", Refused("Spanish"));
        // An empty one is none.
        Assert.Null(TermbaseCheck.Run(_termbase, [text], "English", Cancel, " ").TargetLanguage);
    }

    // ---- the answer, the report and the workbook ----

    [Fact]
    public void The_short_answer_has_the_figures_of_the_translations()
    {
        var parts = TermbaseTools.CheckTermbaseForPerson(_termbase, LongManual(), "en", "de", cancellationToken: Cancel).Content.Cast<TextContentBlock>().ToList();

        Assert.Equal(2, parts.Count);
        var report = Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder!, "termbase_Office_*.md"));
        Assert.EndsWith($"""

            **The translations into German (DE-DE)**
            - Translated segments counted: 15, in 3 texts.  Segments left out: 1 without a translation.
            - With the preferred term: 46.2% of 13 places, a place being a segment and an entry in it.  With an admitted term: 7.7%; with only a forbidden term: 7.7%; with none of them: 38.5%.  Places with a forbidden term beside a preferred or admitted one: 1.
            - Entries that can be checked, in at least 5 translated segments: 1.  To review, with the preferred term in fewer than 50% of their segments: 1.  The lowest: power cable (preferred Netzkabel) 45.5% of 11.  A low share isn't proof against the entry: the translation can have a pronoun, a shorter form or a right synonym, and the text can mean another sense or another word with the same stem.
            - Entries in the translated segments that can't be checked, as they have no preferred target term: 2.

            The workbook, with a row for every entry and for every term not in the termbase: {Path.ChangeExtension(report, ".xlsx")}

            The full report: {report}

            """.ReplaceLineEndings("\n"), parts[0].Text);
        // At exactly half there is nothing to review.
        Assert.Contains("- Entries that can be checked, in at least 5 translated segments: 1.  To review, with the preferred term in fewer than 50% of their segments: none.\n", Report.ShortAnswer(Run(Manual()), null));
    }

    [Fact]
    public void The_summary_and_the_report_have_the_entries_to_review_and_only_the_report_their_segments()
    {
        var r = Run(LongManual());

        var summary = Report.Summary(r, null);
        Assert.Contains("Language: English (EN-GB)\nTarget language: German (DE-DE)\n", summary);
        Assert.Contains($"\nEntries to review, the lowest share first (of 1):\n- entry {_cable}, power cable (preferred Netzkabel): 45.5% of 11 segments; admitted 1, only forbidden 1, none 4; the source term in another form in 1; first without it in a.tmx 3\n", summary);
        Assert.Contains("- b.sdlxliff: 5 segments, 22 words, 5 with a termbase term, 4 translations counted\n", summary);
        // The help tells the person that the model doesn't see their texts.
        Assert.DoesNotContain("Stromkabel prüfen", summary);
        Assert.DoesNotContain("Check the power cable", summary);

        var report = Report.Markdown(r);
        Assert.Contains("\n## How often the translations into German (DE-DE) follow the entries\n\n- Translated segments counted: 15, in 3 texts.", report);
        Assert.Contains($"| {_cable} | power cable | Netzkabel | 11 | 5 | 45.5% | 1 | 1 | 4 | 1 |  |\n", report);
        Assert.Contains($"\n### Their first segments without the preferred term\n\n| Entry | Preferred target term | Place | Segment | Translation |\n|---|---|---|---|---|\n| {_cable} | Netzkabel | a.tmx 3 | Check the power cable. | Das Stromkabel prüfen. |\n| {_cable} | Netzkabel | a.tmx 4 |", report);
        Assert.Contains("\n### Their translations into German (DE-DE)\n\n| Text | Counted | Not translated | Not finished | Why none |\n|---|---|---|---|---|\n| b.sdlxliff | 4 | 1 | 0 | |\n| a.tmx | 6 | 0 | 0 | |\n", report);
        // The tray is in 2 translated segments, too few to be listed.
        Assert.DoesNotContain($"| {_tray} | Papierfach |", report);
    }

    [Fact]
    public void Lists_fifty_entries_in_the_report_fifteen_in_the_summary_and_five_in_the_short_answer()
    {
        var one = Run(LongManual());
        var entry = one.Entries.Single(e => e.Entry == _cable);
        var r = one with { Entries = Enumerable.Range(1, 60).Select(i => entry with { Entry = 1000 + i }).ToList() };

        Assert.Equal(5, Report.ShortAnswer(r, null).Split("45.5% of 11").Length - 1);
        Assert.Equal(15, Report.Summary(r, null).Split("; first without it in ").Length - 1);
        var report = Report.Markdown(r);
        Assert.Equal(50, report.Split("| 11 | 5 | 45.5% |").Length - 1);
        Assert.Contains("\nThe first 50 of 60.  The workbook marks them all.\n", report);
    }

    [Fact]
    public void The_workbook_has_the_translations_of_every_entry()
    {
        var texts = LongManual();
        List<List<string>> Rows(TermbaseCheckResult r, string name)
        {
            using var doc = SpreadsheetDocument.Open(TermbaseWorkbook.Write(r, Path.Combine(_folder, $"{Guid.NewGuid():N}.xlsx")), false);
            Assert.Empty(new OpenXmlValidator().Validate(doc, Cancel).Select(e => $"{e.Path?.XPath}: {e.Description}"));
            var sheet = doc.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>().Single(s => s.Name == name);
            return ((WorksheetPart)doc.WorkbookPart.GetPartById(sheet.Id!)).Worksheet.Descendants<Row>().Select(x => x.Elements<Cell>().Select(c => c.InnerText).ToList()).ToList();
        }

        var rows = Rows(Run(texts), TermbaseWorkbook.EntriesSheet);

        Assert.Equal([.. TermbaseWorkbook.Columns, .. TermbaseWorkbook.TranslationColumns], rows[0]);
        List<string> Translations(int entry) => rows.Single(r => r[0] == $"{entry}")[TermbaseWorkbook.Columns.Length..];
        Assert.Equal(["Netzkabel", "11", "5", "45.5", "1", "1", "1", "4", "1", "yes", "", "1", "", "a.tmx", "3", "Check the power cable.", "Das Stromkabel prüfen."], Translations(_cable));
        Assert.Equal(["Papierfach", "2", "1", "50", "0", "0", "0", "1", "0", "", "", "0", "", "b.sdlxliff", "3", "Open the paper tray.", "Öffnen Sie es."], Translations(_tray));
        Assert.Equal(["", "1", "", "", "", "", "", "", "", "", "no target term marked preferred", "0", "", "", "", "", ""], Translations(_fan));
        Assert.Equal(["Taste", "0", "", "", "", "", "", "", "", "", "", "0", $"{_lock}", "", "", "", ""], Translations(_button));
        Assert.Equal("German (DE-DE)", Rows(Run(texts), TermbaseWorkbook.AboutSheet).Single(r => r[0] == "Target language")[1]);

        var without = TermbaseCheck.Run(_termbase, texts, "en", Cancel);
        Assert.Equal(TermbaseWorkbook.Columns, Rows(without, TermbaseWorkbook.EntriesSheet)[0]);
        Assert.DoesNotContain(Rows(without, TermbaseWorkbook.AboutSheet), r => r[0] == "Target language");
    }
}
