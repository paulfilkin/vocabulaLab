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
/// The terms that a collection of texts has and no entry covers (#124), with counts worked out by hand: over several
/// texts, with suggested translations, those that occur once, and what the answer, the report and the workbook have.
/// </summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class MissingTermsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _texts;

    public MissingTermsTests()
    {
        _texts = Path.Combine(_folder, "texts");
        Directory.CreateDirectory(_texts);
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Chinese", "ZH-CN"));
        using var tb = TtbTermbase.Create(_termbase, def);
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("power cable");
        e.AddLanguage("German", "DE-DE").AddTerm("Netzkabel");
        e.AddLanguage("Chinese", "ZH-CN").AddTerm("打印机");
        tb.AddEntry(e, "test");
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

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

    /// <summary>
    /// A memory and a document.  Only drive shaft (5 times), gasket (twice) and power cable (twice) recur, as the other
    /// words are stop words.  Drive and shaft are always inside drive shaft.
    /// </summary>
    private string[] Manual() =>
    [
        Tmx("a.tmx",
            ("The drive shaft is here.", "Die Antriebswelle ist hier."),
            ("Is the drive shaft here?", "Ist sie hier?"),                    // a translation without the word
            ("The drive shafts are here.", "Die Antriebswellen sind hier."), // both in another form
            ("The gasket is here.", "Die Dichtung ist hier."),               // one translated segment, too few to pair
            ("The power cable is here.", "Das Netzkabel ist hier."),         // in the termbase
            ("The power cables are here.", "Die Netzkabel sind hier."),
            ("The lever.", "Der Hebel.")),                                   // once
        Text("b.txt",
            "The drive shaft and the drive shaft.",                          // twice in a segment
            "The gasket.",
            "The bracket.",                                                  // once
            "The hinge pin.",                                                // once, two words
            "The spare inlet valve cover."),                                 // once, four words
    ];

    private TermbaseCheckResult Run(string[] texts, string? target = null, MissingTermsWanted wanted = MissingTermsWanted.Frequent) =>
        TermbaseCheck.Run(_termbase, texts, "English", Cancel, target, wanted);

    // ---- the counts ----

    [Fact]
    public void Counts_the_terms_no_entry_covers_over_the_texts()
    {
        var missing = Run(Manual()).Missing!;

        // Three recur, and the entry covers power cable, as it is and as power cables.
        Assert.Equal((3, 1), (missing.Found, missing.Known));
        Assert.Equal([("drive shaft", 2, 5, 4, 2), ("gasket", 1, 2, 2, 2)], missing.Missing.Select(m => (m.Term, m.Words, m.Occurrences, m.Segments, m.Files)));
        Assert.Equal(["drive shaft", "drive shafts"], missing.Missing[0].Forms);
        Assert.Equal(("a.tmx", "1", "The drive shaft is here."), (missing.Missing[0].SampleFile, missing.Missing[0].SampleLocation, missing.Missing[0].Sample));
        Assert.Equal(["gasket"], missing.OneWord.Select(m => m.Term));
        Assert.Equal(["drive shaft"], missing.Longer.Select(m => m.Term));
        // Without a target language there is nothing about translations, and those that occur once are only given when asked for.
        Assert.All(missing.Missing, m => Assert.Equal((0, 0), (m.Translated, m.Suggested.Count)));
        Assert.Null(missing.Once);
    }

    [Fact]
    public void The_most_frequent_term_is_first_then_the_one_in_more_segments()
    {
        Text("a.txt", "The gasket.", "The gasket.", "The lever and a lever.", "The bracket.", "The bracket.", "The bracket.");

        Assert.Equal([("bracket", 3, 3), ("gasket", 2, 2), ("lever", 2, 1)], Run([_texts]).Missing!.Missing.Select(m => (m.Term, m.Occurrences, m.Segments)));
    }

    [Fact]
    public void Two_files_of_one_name_are_two_texts()
    {
        Text(@"x\a.txt", "The gasket.");
        Text(@"y\a.txt", "The gasket.");

        var r = Run([Path.Combine(_texts, "x"), Path.Combine(_texts, "y")]);

        Assert.Equal(["a.txt", "a.txt"], r.Texts.Select(t => t.Name));
        Assert.Equal([("gasket", 2, 2)], r.Missing!.Missing.Select(m => (m.Term, m.Occurrences, m.Files)));
    }

    [Fact]
    public void One_document_has_the_terms_the_document_check_lists()
    {
        var text = Text("one.txt", "Open the front cover.", "The front cover is open.", "Use the power cables.", "The power cable is black.", "Close the front covers and lock the lid.", "The lid is locked.");
        static (string, string, int, int, int, string, string, string) Figures(MissingTerm m) =>
            (m.Term, string.Join("; ", m.Forms), m.Occurrences, m.Segments, m.Files, m.SampleFile, m.SampleLocation, m.Sample);

        var document = DocumentCheck.Run(text, _termbase, "en", null, cancel: Cancel);
        var r = Run([text]).Missing!;

        Assert.Contains(document.Missing!, m => m.Term == "front cover");
        Assert.Equal(document.Missing!.Select(Figures), r.Missing.Select(Figures));
        Assert.Equal((document.CandidatesFound, document.CandidatesKnown), (r.Found, r.Known));
    }

    [Fact]
    public void Chinese_has_one_list_as_its_words_cant_be_counted()
    {
        Text("a.txt", "墨盒。", "墨盒。");

        var r = TermbaseCheck.Run(_termbase, [_texts], "zh", Cancel);

        Assert.Equal([("墨盒", 2)], r.Missing!.Missing.Select(m => (m.Term, m.Occurrences)));
        Assert.Contains("\n- Most frequent terms (of 1): 墨盒 2 times.\n", Report.ShortAnswer(r, null));
        Assert.Contains("\n### Most frequent terms\n", Report.Markdown(r));
    }

    // ---- the suggested translations ----

    [Fact]
    public void Suggests_translations_with_the_segments_they_share_with_the_term()
    {
        var missing = Run(Manual(), "German").Missing!;

        // The drive shaft is in three translated segments, two of which have Antriebswelle.  The document has no translations.
        var shaft = missing.Missing[0];
        Assert.Equal(("drive shaft", 4, 3), (shaft.Term, shaft.Segments, shaft.Translated));
        Assert.Equal([new SuggestedTranslation("Antriebswelle", 2)], shaft.Suggested);
        Assert.Equal("Die Antriebswelle ist hier.", shaft.SampleTranslation);
        // The gasket is in one translated segment, which is too few.
        var gasket = missing.Missing[1];
        Assert.Equal(("gasket", 1), (gasket.Term, gasket.Translated));
        Assert.Empty(gasket.Suggested);
        // The same terms as without a target language.
        Assert.Equal(Run(Manual()).Missing!.Missing.Select(m => (m.Term, m.Occurrences)), missing.Missing.Select(m => (m.Term, m.Occurrences)));
    }

    [Fact]
    public void Suggests_three_translations_at_most_the_best_first()
    {
        Tmx("a.tmx", [.. Enumerable.Repeat(("The gasket.", "Dichtung, Ring, Scheibe, Platte."), 2), ("The gasket.", "Dichtung, Ring, Scheibe."), ("The gasket.", "Dichtung, Ring."), ("The gasket.", "Dichtung.")]);

        Assert.Equal([("Dichtung", 5), ("Ring", 4), ("Scheibe", 3)], Assert.Single(Run([_texts], "German").Missing!.Missing).Suggested.Select(s => (s.Text, s.Segments)));
    }

    [Fact]
    public void A_text_without_translations_has_terms_and_no_suggestions()
    {
        Text("a.txt", "The gasket.", "The gasket.");

        var r = Run([_texts], "German");

        Assert.Equal((0, 0), (r.Missing!.Missing[0].Translated, r.Missing.Missing[0].Suggested.Count));
        Assert.Contains("- gasket: 2 times in 2 segments of 1 text; no suggested translation; first in a.txt 1\n", Report.Summary(r, null));
    }

    // ---- those that occur once ----

    [Fact]
    public void Terms_that_occur_once_are_apart_and_have_at_most_three_words()
    {
        var (frequent, once) = (Run(Manual(), "German").Missing!, Run(Manual(), "German", MissingTermsWanted.Once).Missing!);

        Assert.Equal([("bracket", 1), ("lever", 1), ("hinge pin", 2)], once.Once!.Select(m => (m.Term, m.Words)));
        Assert.All(once.Once!, m => Assert.Equal((1, 0), (m.Occurrences, m.Suggested.Count)));
        Assert.Equal(("a.tmx", "7", "The lever.", "Der Hebel."), once.Once!.Where(m => m.Term == "lever").Select(m => (m.SampleFile, m.SampleLocation, m.Sample, m.SampleTranslation)).Single());
        // The spare inlet valve cover has four words, and its parts are only inside it.
        Assert.DoesNotContain(once.Once!, m => m.Term.Contains("valve", StringComparison.Ordinal));
        // The others are the same as without them.
        Assert.Equal(frequent.Missing.Select(m => (m.Term, m.Occurrences, m.Translated)), once.Missing.Select(m => (m.Term, m.Occurrences, m.Translated)));
        Assert.Equal((frequent.Found, frequent.Known), (once.Found, once.Known));
    }

    [Fact]
    public void Terms_can_be_left_out()
    {
        var r = Run(Manual(), "German", MissingTermsWanted.None);

        Assert.Null(r.Missing);
        foreach (var text in new[] { Report.ShortAnswer(r, null, "w.xlsx"), Report.Summary(r, null, workbookPath: "w.xlsx"), Report.Markdown(r) })
        {
            Assert.DoesNotContain("not in the termbase", text);
            Assert.DoesNotContain("drive shaft", text);
        }
        Assert.Equal([TermbaseWorkbook.EntriesSheet, TermbaseWorkbook.AboutSheet], Sheets(r).Keys);
        Assert.Equal(Run(Manual(), "German").Entries.Select(e => (e.Entry, e.Occurrences, e.Translations!.Segments)), r.Entries.Select(e => (e.Entry, e.Occurrences, e.Translations!.Segments)));
    }

    // ---- the answer, the report and the workbook ----

    [Fact]
    public void The_short_answer_has_the_most_frequent_of_each_list()
    {
        const string counts = "\n**Terms not in the termbase**\n- Candidate terms that occur at least twice: 3.  Already in the termbase: 1; not in it: 2.\n- Most frequent terms of one word (of 1): gasket 2 times.\n";
        const string judged = "- Candidates are found by frequency (word sequences that recur), not judged: some won't be terms.";
        const string suggested = "  Suggested translations are found by the translated segments that have both, and aren't judged either: some will be wrong.";

        Assert.Contains($"{counts}- Most frequent terms of two or more words (of 1): drive shaft 5 times.\n{judged}\n", Report.ShortAnswer(Run(Manual()), null));
        Assert.Contains($"{counts}- Most frequent terms of two or more words (of 1): drive shaft 5 times (Antriebswelle in 2 of 3 translated segments).\n{judged}{suggested}\n\n**The translations into German (DE-DE)**\n",
            Report.ShortAnswer(Run(Manual(), "German"), null));
        Assert.Contains($"drive shaft 5 times.\n- Terms not in the termbase that occur once, of at most 3 words: 3.  They are in the workbook, on a sheet of their own.  Many won't be terms.\n{judged}\n",
            Report.ShortAnswer(Run(Manual(), wanted: MissingTermsWanted.Once), null));

        // Nothing recurs that the entry doesn't cover.
        Text(@"none\a.txt", "The power cable.", "The power cable.");
        Assert.Contains($"\n**Terms not in the termbase**\n- Candidate terms that occur at least twice: 1.  Already in the termbase: 1; not in it: 0.\n{judged}\n", Report.ShortAnswer(Run([Path.Combine(_texts, "none")]), null));
    }

    [Fact]
    public void The_summary_has_the_places_and_only_the_report_the_segments()
    {
        var r = Run(Manual(), "German", MissingTermsWanted.Once);

        var summary = Report.Summary(r, null);
        Assert.Contains("\nMost frequent terms of one word (of 1):\n- gasket: 2 times in 2 segments of 2 texts; no suggested translation; first in a.tmx 4\n", summary);
        Assert.Contains("\nMost frequent terms of two or more words (of 1):\n- drive shaft: 5 times in 4 segments of 2 texts; suggested translations, with the segments they share of its 3 translated ones: Antriebswelle (2); first in a.tmx 1\n", summary);
        Assert.Contains("\nTerms not in the termbase that occur once, of at most 3 words: 3.", summary);
        // The help tells the person that the model doesn't see their texts.
        Assert.DoesNotContain("The drive shaft is here", summary);
        Assert.DoesNotContain("hinge pin", summary);

        var report = Report.Markdown(r);
        Assert.Contains("\n## Terms not in the termbase\n\nCandidate terms that occur at least twice: 3.  Already in the termbase: 1; not in it: 2.  \nCandidates are found by frequency", report);
        Assert.Contains("| Term | Forms | Occurrences | Segments | Texts | Translated segments | Suggested translations | First segment |\n|---|---|---|---|---|---|---|---|\n| gasket | gasket | 2 | 2 | 2 | 1 |  | a.tmx 4: The gasket is here. |\n", report);
        Assert.Contains("| drive shaft | drive shaft; drive shafts | 5 | 4 | 2 | 3 | Antriebswelle (2) | a.tmx 1: The drive shaft is here. |\n", report);
        Assert.Contains("| Term | Forms | Occurrences | Segments | Texts | First segment |\n|---|---|---|---|---|---|\n| gasket | gasket | 2 | 2 | 2 | a.tmx 4: The gasket is here. |\n", Report.Markdown(Run(Manual())));
    }

    [Fact]
    public void Lists_fifty_terms_in_the_report_fifteen_in_the_summary_and_five_in_the_short_answer()
    {
        var one = Run(Manual());
        var gasket = one.Missing!.Missing.Single(m => m.Term == "gasket");
        var r = one with { Missing = one.Missing with { Missing = Enumerable.Range(1, 60).Select(i => gasket with { Term = $"gasket{i:00}" }).ToList() } };

        Assert.Equal(5, Report.ShortAnswer(r, null).Split("gasket").Length - 1);
        Assert.Equal(15, Report.Summary(r, null).Split("- gasket").Length - 1);
        var report = Report.Markdown(r);
        Assert.Equal(50, report.Split("| gasket | 2 | 2 | 2 |").Length - 1);
        Assert.Contains("\nThe first 50 of 60.  The workbook has them all.\n", report);
        Assert.Equal(61, Sheets(r)[TermbaseWorkbook.MissingSheet].Count);
    }

    /// <summary>The workbook's sheets with their rows, checked against the file format.</summary>
    private Dictionary<string, List<List<string>>> Sheets(TermbaseCheckResult r)
    {
        using var doc = SpreadsheetDocument.Open(TermbaseWorkbook.Write(r, Path.Combine(_folder, $"{Guid.NewGuid():N}.xlsx")), false);
        Assert.Empty(new OpenXmlValidator().Validate(doc, Cancel).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        return doc.WorkbookPart!.Workbook.Sheets!.Elements<Sheet>().ToDictionary(s => s.Name!.Value!, s =>
            ((WorksheetPart)doc.WorkbookPart.GetPartById(s.Id!)).Worksheet.Descendants<Row>().Select(x => x.Elements<Cell>().Select(c => c.InnerText).ToList()).ToList());
    }

    [Fact]
    public void The_workbook_has_every_missing_term_and_those_that_occur_once_on_a_sheet_of_their_own()
    {
        var sheets = Sheets(Run(Manual(), "German", MissingTermsWanted.Once));

        Assert.Equal([TermbaseWorkbook.EntriesSheet, TermbaseWorkbook.MissingSheet, TermbaseWorkbook.OnceSheet, TermbaseWorkbook.AboutSheet], sheets.Keys);
        var missing = sheets[TermbaseWorkbook.MissingSheet];
        Assert.Equal([.. TermbaseWorkbook.MissingColumns, .. TermbaseWorkbook.SuggestedColumns], missing[0]);
        Assert.Equal(["drive shaft", "2", "5", "4", "2", "drive shaft; drive shafts", "a.tmx", "1", "The drive shaft is here.", "Die Antriebswelle ist hier.", "3", "Antriebswelle", "2", "", "", "", ""], missing[1]);
        Assert.Equal(["gasket", "1", "2", "2", "2", "gasket", "a.tmx", "4", "The gasket is here.", "Die Dichtung ist hier.", "1", "", "", "", "", "", ""], missing[2]);
        Assert.Equal(3, missing.Count);
        var once = sheets[TermbaseWorkbook.OnceSheet];
        Assert.Equal([.. TermbaseWorkbook.OnceColumns, TermbaseWorkbook.OnceTranslation], once[0]);
        Assert.Equal([["bracket", "1", "b.txt", "3", "The bracket.", ""], ["lever", "1", "a.tmx", "7", "The lever.", "Der Hebel."], ["hinge pin", "2", "b.txt", "4", "The hinge pin.", ""]], once.Skip(1));
        Assert.Contains(sheets[TermbaseWorkbook.AboutSheet], r => r[0] == "Suggested translations");

        var plain = Sheets(Run(Manual()));
        Assert.Equal([TermbaseWorkbook.EntriesSheet, TermbaseWorkbook.MissingSheet, TermbaseWorkbook.AboutSheet], plain.Keys);
        Assert.Equal(TermbaseWorkbook.MissingColumns, plain[TermbaseWorkbook.MissingSheet][0]);
        Assert.Equal(["gasket", "1", "2", "2", "2", "gasket", "a.tmx", "4", "The gasket is here."], plain[TermbaseWorkbook.MissingSheet][2]);
        Assert.DoesNotContain(plain[TermbaseWorkbook.AboutSheet], r => r[0] is "Suggested translations" or "Found once sheet");
    }

    // ---- the tool ----

    [Fact]
    public void The_tool_lists_the_frequent_terms_unless_told_otherwise()
    {
        var texts = Manual();
        string Answer(string wanted) => TermbaseTools.CheckTermbaseForPerson(_termbase, texts, "en", missingTerms: wanted, cancellationToken: Cancel).Content.Cast<TextContentBlock>().First().Text;

        var usual = TermbaseTools.CheckTermbase(_termbase, texts, "en", cancellationToken: Cancel);
        Assert.Contains("- drive shaft: 5 times", usual);
        Assert.DoesNotContain("occur once", usual);
        Assert.Contains("that occur once, of at most 3 words: 3.", Answer(" Once "));
        Assert.DoesNotContain("not in the termbase", Answer("none"));
        Assert.Equal("Unknown missingTerms 'all': use frequent, once or none.", Assert.Throws<McpException>(() => Answer("all")).Message);
    }
}
