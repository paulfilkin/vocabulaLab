using System.IO.Compression;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>Trados Studio projects and packages, made here, in each mode of check_document, and list_studio_projects.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class ProjectTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private readonly string _project;
    private readonly int _printer, _cable, _tray;

    public ProjectTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Spanish", "ES-ES"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using (var tb = TtbTermbase.Create(_termbase, def))
        {
            _printer = Add(tb, "printer", ("Drucker", "preferred"), ("Printer", "deprecated"));
            _cable = Add(tb, "power cable", ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
            _tray = Add(tb, "paper tray", ("Papierfach", "preferred"));
        }
        _project = Project(Path.Combine(_folder, "Proj"), withFiles: true);
    }

    private static int Add(TtbTermbase tb, string en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(en);
        var german = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        return tb.AddEntry(e, "test");
    }

    /// <summary>
    /// A project from en-GB to de-DE and fr-FR: a.docx and b.docx in German and a.docx in French on disk; c.docx in
    /// German and b.docx in French listed but not there.
    /// </summary>
    private static string Project(string folder, bool withFiles)
    {
        Directory.CreateDirectory(folder);
        string Version(string language, string file, int n) =>
            $"""<LanguageFile LanguageCode="{language}"><FileVersions><FileVersion VersionNumber="{n}" FileName="{file}.sdlxliff" PhysicalPath="{language}\{file}.sdlxliff"/></FileVersions></LanguageFile>""";
        string File(string name, params string[] languages) =>
            $"""<ProjectFile Role="Translatable" Name="{name}"><LanguageFiles>{string.Concat(languages.Select((l, i) => Version(l, name, i + 1)))}</LanguageFiles></ProjectFile>""";
        var path = Path.Combine(folder, "Proj.sdlproj");
        System.IO.File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Project>
              <LanguageDirections>
                <LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="de-DE"/>
                <LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="fr-FR"/>
              </LanguageDirections>
              <ProjectFiles>
                {File("a.docx", "de-DE", "fr-FR")}
                {File("b.docx", "de-DE", "fr-FR")}
                {File("c.docx", "de-DE")}
                <ProjectFile Role="Reference" Name="style.pdf"/>
              </ProjectFiles>
            </Project>
            """);
        if (!withFiles) return path;
        Directory.CreateDirectory(Path.Combine(folder, "de-DE"));
        Directory.CreateDirectory(Path.Combine(folder, "fr-FR"));
        TestFiles.Sdlxliff(Path.Combine(folder, "de-DE"), "a.docx.sdlxliff", "en-GB", "de-DE",
            ("The printer is ready.", "Der Drucker ist bereit."),
            ("Connect the power cable.", "Schließen Sie das Stromkabel an."));
        TestFiles.Sdlxliff(Path.Combine(folder, "de-DE"), "b.docx.sdlxliff", "en-GB", "de-DE",
            ("The printer needs a power cable.", "Der Printer braucht ein Netzkabel."),
            ("Open the paper tray.", null));
        TestFiles.Sdlxliff(Path.Combine(folder, "fr-FR"), "a.docx.sdlxliff", "en-GB", "fr-FR",
            ("The printer is ready.", "L'imprimante est prête."));
        return path;
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void A_plan_takes_a_project_and_names_the_file_of_each_segment()
    {
        // The project's own translation: "Printer" in b.docx and "Stromkabel" in a.docx have room, the paper tray is untranslated.
        var r = PlanCheck.Run(_project, _termbase, [_project], null, "de", cancel: Cancel);

        Assert.Equal((4, 3, 5), (r.Segments, r.Entries.Count, r.Places));
        Assert.Equal("Proj", r.Project!.Name);
        var t = Assert.Single(r.Baseline!.Translations);
        Assert.Equal((0, 1, 4, 2), (t.Absent, t.Untranslated, t.Places, t.Room));
        Assert.Equal([_printer, _cable], r.Baseline.WithRoom.Select(e => e.Entry.Entry));
        Assert.Equal(["b.docx 1", "a.docx 2"], r.Baseline.WithRoom.Select(e => Assert.Single(e.Segments)));
        Assert.Contains("Files the project lists that aren't on this computer (left out): c.docx.", Report.Summary(r, null));
    }

    [Fact]
    public void Before_reads_the_projects_files_in_the_target_language()
    {
        var r = DocumentCheck.Run(_project, _termbase, "en", "de", cancel: Cancel);

        Assert.Equal((4, 4), (r.SegmentsRead, r.SegmentsWithTerms));
        Assert.Equal([("a.docx", 2, 2), ("b.docx", 2, 2)], r.Files!.Select(f => (f.File, f.Segments, f.WithTerms)));
        var p = r.Project!;
        Assert.Equal(("Proj", "de-DE", "en-GB to de-DE, fr-FR"), (p.Name, p.Language, p.Languages));
        Assert.Equal(["a.docx", "b.docx"], p.Files);
        Assert.Equal(["c.docx"], p.Missing);
        Assert.Equal(2, r.Entries.Single(e => e.Entry == _printer).Segments);

        // Candidates across the files: printer and power cable, each in both, are in the termbase.
        Assert.Equal((2, 2), (r.CandidatesFound, r.CandidatesKnown));
        Assert.Empty(r.Missing!);

        // Without a target language: the first target language with files, for their source text.
        Assert.Equal("de-DE", DocumentCheck.Run(_project, _termbase, "en", null, cancel: Cancel).Project!.Language);
    }

    [Fact]
    public void After_totals_the_project_and_each_file()
    {
        var r = AfterCheck.Run(_project, _termbase, "en", "de", Cancel);

        Assert.Equal((4, 1), (r.SegmentsRead, r.Untranslated));
        Assert.Equal(TermOutcome.NotUsed, r.Findings.Single(f => f.File == "b.docx" && f.Entry == _printer).Outcome);
        Assert.Equal(TermOutcome.Admitted, r.Findings.Single(f => f.File == "a.docx" && f.Entry == _cable).Outcome);
        Assert.Equal(
            [new AfterFile("a.docx", 2, 0, 2, 1, 0, 1, 0, 0), new AfterFile("b.docx", 2, 1, 1, 1, 0, 0, 1, 1)],
            r.Files);
        Assert.DoesNotContain(r.Findings, f => f.Entry == _tray);
    }

    [Fact]
    public void Target_only_counts_each_files_terms_by_status()
    {
        var r = TargetOnlyCheck.Run(_project, _termbase, "de", Cancel);

        Assert.Equal((3, 1), (r.SegmentsRead, r.Untranslated));
        Assert.Equal(
            [new TargetFile("a.docx", 2, 0, 2, 1, 1, 0, 0), new TargetFile("b.docx", 1, 1, 1, 1, 0, 1, 1)],
            r.Files);
        Assert.Equal(("b.docx", "Printer"), (Assert.Single(r.Forbidden).File, r.Forbidden[0].Term));
    }

    [Fact]
    public void Reads_a_package_without_unpacking_it()
    {
        var package = Path.Combine(_folder, "Proj.sdlppx");
        ZipFile.CreateFromDirectory(Path.GetDirectoryName(_project)!, package);

        var r = AfterCheck.Run(package, _termbase, "en", "de", Cancel);
        Assert.Equal((4, 1), (r.SegmentsRead, r.Untranslated));
        Assert.Equal(["a.docx", "b.docx"], r.Files.Select(f => f.File));
    }

    [Fact]
    public void Refuses_a_project_it_cant_check()
    {
        Assert.Contains("has no files in es-ES.  Its languages: en-GB to de-DE, fr-FR.",
            Assert.Throws<CheckException>(() => AfterCheck.Run(_project, _termbase, "en", "es", Cancel)).Message);
        Assert.Contains("is a project from en-GB, not de-DE",
            Assert.Throws<CheckException>(() => DocumentCheck.Run(_project, _termbase, "de", null, cancel: Cancel)).Message);
        var empty = Project(Path.Combine(_folder, "Cloud"), withFiles: false);
        Assert.Contains("None of Proj.sdlproj's de-DE files is on this computer",
            Assert.Throws<CheckException>(() => TargetOnlyCheck.Run(empty, _termbase, "de", Cancel)).Message);
        Assert.Contains("compares two files, not Studio projects",
            Assert.Throws<CheckException>(() => CompareCheck.Run(_project, _project, _termbase, "en", "de", cancel: Cancel)).Message);
    }

    [Fact]
    public void A_project_can_be_the_reference_of_a_comparison()
    {
        string Translation(string name, string printer) => TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE",
            ("The printer is ready.", $"Der {printer} ist bereit."),
            ("Connect the power cable.", "Schließen Sie das Netzkabel an."),
            ("The printer needs a power cable.", $"Der {printer} braucht ein Netzkabel."),
            ("Open the paper tray.", "Öffnen Sie das Papierfach."));
        var r = CompareCheck.Run(Translation("a.sdlxliff", "Printer"), Translation("b.sdlxliff", "Drucker"), _termbase, "en", "de", "a", "b",
            ReferenceTranslation.At(_project, _termbase, "en", "de"), Cancel);

        // Both files of the project are read: Drucker and Stromkabel in one, Printer and Netzkabel in the other; the tray is untranslated.
        Assert.Equal([(0, _printer, 3), (1, _cable, 2), (2, _printer, 1), (2, _cable, 3)], r.Reference!.Pairs.Select(p => (p.Segment, p.Finding.Entry, p.Reference.Rank)));
        Assert.Equal((0.5, 0.5, 1), (r.Reference.First.Preferred, r.Reference.Reference.Preferred, r.Reference.Second.Preferred));
        Assert.Equal(["4"], r.Reference.Untranslated);
    }

    [Fact]
    public void Reports_and_the_workbook_name_each_file()
    {
        var r = AfterCheck.Run(_project, _termbase, "en", "de", Cancel);
        var text = Report.Markdown(r);

        Assert.Contains("Studio project: Proj (en-GB to de-DE, fr-FR); de-DE files read: 2.", text);
        Assert.Contains("Files the project lists that aren't on this computer (left out): c.docx.", text);
        Assert.Contains("| b.docx | 2 | 1 | 1 | 1 | 0 | 0 | 1 | 1 |", text);
        Assert.Contains("| b.docx | 1 | " + _printer + " | not used |", text);

        var workbook = ReviewWorkbook.Write(r, Path.Combine(_folder, "proj.xlsx"));
        Assert.Contains("row 2 (segment 2 of a.docx)", ReviewSummary.Run(workbook).Unclassified);
    }

    [Fact]
    public void The_tool_checks_a_project()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        var text = DocumentTools.CheckDocument(_project, _termbase, "en", "de", "target_only", cancellationToken: Cancel);

        Assert.Contains("Studio project: Proj", text);
        Assert.Contains("- b.docx: 1 segment (1 without a translation), 1 with a term; preferred 1, admitted 0, forbidden 1 (in 1 segment)", text);
        Assert.Throws<McpException>(() => DocumentTools.CheckDocument(_project, _termbase, "en", "es", "after", cancellationToken: Cancel));
    }

    /// <summary>A project from en-GB to de-DE only, with a.docx in German on disk.</summary>
    private string SingleTargetProject()
    {
        var folder = Path.Combine(_folder, "Single");
        Directory.CreateDirectory(Path.Combine(folder, "de-DE"));
        var path = Path.Combine(folder, "Single.sdlproj");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="utf-8"?>
            <Project>
              <LanguageDirections><LanguageDirection SourceLanguageCode="en-GB" TargetLanguageCode="de-DE"/></LanguageDirections>
              <ProjectFiles>
                <ProjectFile Role="Translatable" Name="a.docx"><LanguageFiles><LanguageFile LanguageCode="de-DE"><FileVersions><FileVersion VersionNumber="1" FileName="a.docx.sdlxliff" PhysicalPath="de-DE\a.docx.sdlxliff"/></FileVersions></LanguageFile></LanguageFiles></ProjectFile>
              </ProjectFiles>
            </Project>
            """);
        TestFiles.Sdlxliff(Path.Combine(folder, "de-DE"), "a.docx.sdlxliff", "en-GB", "de-DE",
            ("The printer is ready.", "Der Printer ist bereit."),
            ("Connect the power cable.", "Schließen Sie das Netzkabel an."));
        return path;
    }

    [Fact]
    public void A_project_or_sdlxliff_gives_the_languages_left_out()
    {
        var single = SingleTargetProject();
        var before = DocumentCheck.Run(single, _termbase, null, null, cancel: Cancel);
        Assert.Equal(("English (EN-GB)", "German (DE-DE)"), (before.SourceLanguage, before.TargetLanguage));
        Assert.Equal(["Drucker"], before.Entries.Single(e => e.Entry == _printer).Preferred);

        var after = AfterCheck.Run(single, _termbase, null, null, Cancel);
        Assert.Equal(("English (EN-GB)", "German (DE-DE)", 2), (after.SourceLanguage, after.TargetLanguage, after.SegmentsRead));
        Assert.Equal("German (DE-DE)", TargetOnlyCheck.Run(single, _termbase, null, Cancel).Language);

        var sdlxliff = Path.Combine(Path.GetDirectoryName(single)!, "de-DE", "a.docx.sdlxliff");
        Assert.Equal("German (DE-DE)", AfterCheck.Run(sdlxliff, _termbase, null, null, Cancel).TargetLanguage);
        Assert.Equal("German (DE-DE)", TargetOnlyCheck.Run(sdlxliff, _termbase, null, Cancel).Language);
        Assert.Equal("German (DE-DE)", DocumentCheck.Run(sdlxliff, _termbase, null, null, cancel: Cancel).TargetLanguage);

        // A language given wins over the input's.
        Assert.Contains("is a project from en-GB, not es-ES",
            Assert.Throws<CheckException>(() => AfterCheck.Run(single, _termbase, "es", null, Cancel)).Message);
    }

    [Fact]
    public void A_project_with_more_than_one_target_language_needs_it_given_after_translation()
    {
        Assert.Contains("Proj.sdlproj has more than one target language (de-DE, fr-FR): give the target language.",
            Assert.Throws<CheckException>(() => AfterCheck.Run(_project, _termbase, null, null, Cancel)).Message);
        Assert.Contains("more than one target language",
            Assert.Throws<CheckException>(() => TargetOnlyCheck.Run(_project, _termbase, null, Cancel)).Message);

        // Before translation the target is optional: the source comes from the project, and the target is left out.
        var before = DocumentCheck.Run(_project, _termbase, null, null, cancel: Cancel);
        Assert.Equal(("English (EN-GB)", null, "de-DE"), (before.SourceLanguage, before.TargetLanguage, before.Project!.Language));
    }

    [Fact]
    public void A_target_language_the_termbase_lacks_is_left_out_before_translation()
    {
        var french = Path.Combine(Path.GetDirectoryName(_project)!, "fr-FR", "a.docx.sdlxliff");
        var r = DocumentCheck.Run(french, _termbase, null, null, cancel: Cancel);

        Assert.Equal(("English (EN-GB)", null, 1), (r.SourceLanguage, r.TargetLanguage, r.SegmentsWithTerms));
        Assert.Contains("termbase has no language 'fr'",
            Assert.Throws<CheckException>(() => DocumentCheck.Run(french, _termbase, null, "fr", cancel: Cancel)).Message);
    }

    /// <summary>A project from a source language to target languages, with a.docx on disk in each target language.</summary>
    private string RegionProject(string name, string source, params string[] targets)
    {
        var folder = Path.Combine(_folder, name);
        string Language(string t) =>
            $"""<LanguageFile LanguageCode="{t}"><FileVersions><FileVersion VersionNumber="1" FileName="a.docx.sdlxliff" PhysicalPath="{t}\a.docx.sdlxliff"/></FileVersions></LanguageFile>""";
        var path = Path.Combine(folder, name + ".sdlproj");
        Directory.CreateDirectory(folder);
        File.WriteAllText(path, $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Project>
              <LanguageDirections>{string.Concat(targets.Select(t => $"""<LanguageDirection SourceLanguageCode="{source}" TargetLanguageCode="{t}"/>"""))}</LanguageDirections>
              <ProjectFiles>
                <ProjectFile Role="Translatable" Name="a.docx"><LanguageFiles>{string.Concat(targets.Select(Language))}</LanguageFiles></ProjectFile>
              </ProjectFiles>
            </Project>
            """);
        foreach (var t in targets)
        {
            Directory.CreateDirectory(Path.Combine(folder, t));
            TestFiles.Sdlxliff(Path.Combine(folder, t), "a.docx.sdlxliff", source, t,
                ("The printer is ready.", "Der Printer ist bereit."),
                ("Connect the power cable.", "Schließen Sie das Netzkabel an."));
        }
        return path;
    }

    [Fact]
    public void A_region_the_termbase_lacks_matches_by_language()
    {
        // en-US to de-AT against a termbase with EN-GB and DE-DE.
        var project = RegionProject("Region", "en-US", "de-AT");
        var sdlxliff = Path.Combine(Path.GetDirectoryName(project)!, "de-AT", "a.docx.sdlxliff");
        const string both = "Regions differ: the document is en-US to de-AT; the termbase has EN-GB and DE-DE.  Terms were matched by language.";
        const string target = "Regions differ: the document is de-AT; the termbase has DE-DE.  Terms were matched by language.";

        foreach (var input in new[] { project, sdlxliff })
        {
            foreach (var (source, to) in new (string?, string?)[] { (null, null), ("en", "de") })
            {
                var before = DocumentCheck.Run(input, _termbase, source, to, cancel: Cancel);
                Assert.Equal(("English (EN-GB)", "German (DE-DE)", both), (before.SourceLanguage, before.TargetLanguage, before.Regions));
                Assert.Equal(["Drucker"], before.Entries.Single(e => e.Entry == _printer).Preferred);

                var after = AfterCheck.Run(input, _termbase, source, to, Cancel);
                Assert.Equal(("German (DE-DE)", 2, both), (after.TargetLanguage, after.SegmentsRead, after.Regions));
                Assert.Equal(TermOutcome.NotUsed, after.Findings.Single(f => f.Entry == _printer).Outcome);

                var only = TargetOnlyCheck.Run(input, _termbase, to, Cancel);
                Assert.Equal(("German (DE-DE)", target), (only.Language, only.Regions));
            }
        }

        Assert.Contains(both, Report.Markdown(AfterCheck.Run(project, _termbase, null, null, Cancel)));
        Assert.Contains(both, Report.Summary(DocumentCheck.Run(project, _termbase, null, null, cancel: Cancel), null));
        Assert.Contains(target, Report.Markdown(TargetOnlyCheck.Run(project, _termbase, null, Cancel)));
        // The same regions: no line.
        Assert.Null(AfterCheck.Run(_project, _termbase, "en", "de", Cancel).Regions);
        Assert.DoesNotContain("Regions differ", Report.Markdown(AfterCheck.Run(_project, _termbase, "en", "de", Cancel)));
    }

    [Fact]
    public void A_project_with_two_target_regions_the_termbase_lacks_needs_the_locale()
    {
        var project = RegionProject("Regions", "en-GB", "de-AT", "de-CH");

        Assert.Contains("Regions.sdlproj has more than one target language that could be de-DE (de-AT, de-CH), and none is de-DE.",
            Assert.Throws<CheckException>(() => AfterCheck.Run(project, _termbase, "en", "de", Cancel)).Message);
        var r = AfterCheck.Run(project, _termbase, "en", "de-CH", Cancel);
        Assert.Equal(("de-CH", "German (DE-DE)"), (r.Project!.Language, r.TargetLanguage));
        Assert.Contains("the document is en-GB to de-CH; the termbase has EN-GB and DE-DE", r.Regions);
    }

    [Fact]
    public void An_exact_locale_is_preferred_and_two_regions_neither_exact_are_refused()
    {
        var path = Path.Combine(_folder, "Two.ttb");
        var def = new TermbaseDefinition { Name = "Two" };
        def.Languages.Add(new IndexDefinition("English UK", "EN-GB"));
        def.Languages.Add(new IndexDefinition("English US", "EN-US"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        TtbTermbase.Create(path, def).Dispose();

        var us = TestFiles.Sdlxliff(_folder, "us.sdlxliff", "en-US", "de-DE", ("The printer is ready.", "Der Drucker ist bereit."));
        var r = DocumentCheck.Run(us, path, null, null, cancel: Cancel);
        Assert.Equal(("English US (EN-US)", null), (r.SourceLanguage, r.Regions));

        var au = TestFiles.Sdlxliff(_folder, "au.sdlxliff", "en-AU", "de-DE", ("The printer is ready.", "Der Drucker ist bereit."));
        Assert.Contains("The termbase has no language 'en-AU', or more than one matches it.",
            Assert.Throws<CheckException>(() => DocumentCheck.Run(au, path, null, null, cancel: Cancel)).Message);
    }

    [Fact]
    public void Other_documents_still_need_the_languages()
    {
        var text = Path.Combine(_folder, "manual.txt");
        File.WriteAllText(text, "The printer is ready.");

        Assert.Contains("The before mode needs the source language",
            Assert.Throws<CheckException>(() => DocumentCheck.Run(text, _termbase, null, null, cancel: Cancel)).Message);
        Assert.Contains("The target_only mode needs the translation's language",
            Assert.Throws<CheckException>(() => TargetOnlyCheck.Run(text, _termbase, null, Cancel)).Message);
        DocumentTools.ReportFolder = Path.Combine(_folder, "tool");
        Assert.Contains("needs the source language",
            Assert.Throws<McpException>(() => DocumentTools.CheckDocument(text, _termbase, null, null, "before", cancellationToken: Cancel)).Message);
    }

    [Fact]
    public void Lists_the_studio_projects_on_the_computer()
    {
        var settings = Path.Combine(_folder, "Settings");
        var projects = Path.Combine(_folder, "Projects");
        Directory.CreateDirectory(Path.Combine(settings, "Studio18"));
        Directory.CreateDirectory(projects);
        File.WriteAllText(Path.Combine(settings, "Studio18", "ProjectProviders.json"),
            $$"""[{"LocalDataFolder":"{{projects.Replace(@"\", @"\\")}}"}]""");
        File.WriteAllText(Path.Combine(projects, "projects.xml"), $"""
            <ProjectServer><Projects>
              <ProjectListItem ProjectFilePath="{_project}"><ProjectInfo Name="Office manual" CreatedAt="2026-11-30T10:00:00Z" Status="Started"/></ProjectListItem>
              <ProjectListItem ProjectFilePath="Old\Old.sdlproj"><ProjectInfo Name="Old one" CreatedAt="2025-01-01T10:00:00Z" Status="Completed"/></ProjectListItem>
            </Projects></ProjectServer>
            """);

        var text = ProjectTools.Describe(StudioProjects.Installed(settings, Path.Combine(_folder, "Documents")), 50);
        Assert.Contains("Studio18 (" + projects + "): 2 projects", text);
        Assert.Contains("- Office manual (Started, created 2026-11-30): " + _project, text);
        Assert.Contains("- Old one (Completed, created 2025-01-01, its project file isn't there)", text);
        Assert.True(text.IndexOf("Office manual", StringComparison.Ordinal) < text.IndexOf("Old one", StringComparison.Ordinal));
        Assert.Contains("the newest 1 shown", ProjectTools.Describe(StudioProjects.Installed(settings, Path.Combine(_folder, "Documents")), 1));
        Assert.Contains("No Trados Studio projects list", ProjectTools.Describe([], 50));

        Assert.Contains("1 Studio project file in " + _folder, ProjectTools.DescribeScan(_folder, 50));
        Assert.Contains("There is no folder", ProjectTools.DescribeScan(Path.Combine(_folder, "none"), 50));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
