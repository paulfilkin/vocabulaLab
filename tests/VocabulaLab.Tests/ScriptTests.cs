using System.Globalization;
using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>Locales of one language in different scripts aren't matched (#34); regions still are.</summary>
[Collection("DocumentTools")]
public sealed class ScriptTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));

    public ScriptTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>A termbase with English and the locales given, one entry: printer.</summary>
    private string Termbase(params (string Name, string Locale, string Term)[] languages)
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".ttb");
        var def = new TermbaseDefinition { Name = "Scripts" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        foreach (var (name, locale, _) in languages) def.Languages.Add(new IndexDefinition(name, locale));
        using var tb = TtbTermbase.Create(path, def);
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm("printer");
        foreach (var (name, locale, term) in languages) e.AddLanguage(name, locale).AddTerm(term);
        tb.AddEntry(e, "test");
        return path;
    }

    private string Tmx(string source, string sourceText, string target, string targetText)
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".tmx");
        TmxWriter.Write(path, source, target, [new SourceUnit(1, "1", sourceText, [])], new Dictionary<int, string> { [1] = targetText }, "test", "1");
        return path;
    }

    [Theory]
    [InlineData("zh-TW", "zh-CN", false)]
    [InlineData("zh-HK", "zh-Hans", false)]
    [InlineData("zh-TW", "zh-HK", true)]
    [InlineData("zh-CN", "zh-SG", true)]
    [InlineData("zh", "zh-TW", true)]
    [InlineData("zh", "zh-CN", true)]
    [InlineData("sr-Latn-RS", "sr-Cyrl-RS", false)]
    [InlineData("sr-RS", "sr-Latn-RS", false)]
    [InlineData("sr-RS", "sr-Cyrl-RS", true)]
    [InlineData("sr-ME", "sr-Latn-RS", true)]
    [InlineData("uz-UZ", "uz-Cyrl-UZ", false)]
    [InlineData("en-GB", "en-US", true)]
    [InlineData("pt-BR", "pt-PT", true)]
    [InlineData("de-DE", "nl-NL", false)]
    public void The_same_language_needs_the_same_script(string a, string b, bool same)
    {
        var (x, y) = (CultureInfo.GetCultureInfo(a), CultureInfo.GetCultureInfo(b));
        Assert.Equal(same, DocumentCheck.SameLanguage(x, y));
        Assert.Equal(same, DocumentCheck.SameLanguage(y, x));
    }

    [Fact]
    public void A_translation_in_another_script_is_refused_naming_the_languages()
    {
        var termbase = Termbase(("Chinese", "ZH-CN", "打印机"));
        var file = TestFiles.Sdlxliff(_folder, "tw.sdlxliff", "en-GB", "zh-TW", ("The printer is ready.", "印表機已就緒。"));

        // The steps of #34: the languages left out, then given by the file's locale, then by a bare code.
        foreach (var target in new[] { null, "zh-TW" })
        {
            var message = Assert.Throws<CheckException>(() => AfterCheck.Run(file, termbase, null, target, Cancel)).Message;
            Assert.Contains("no language 'zh-TW'", message);
            Assert.Contains("Chinese (ZH-CN) is in another script", message);
        }
        Assert.Contains("is en-GB to zh-TW, not EN-GB to ZH-CN", Assert.Throws<CheckException>(() => AfterCheck.Run(file, termbase, "en", "zh", Cancel)).Message);
        Assert.Contains("is in another script", Assert.Throws<CheckException>(() => TargetOnlyCheck.Run(file, termbase, null, Cancel)).Message);
        Assert.Throws<CheckException>(() => TargetOnlyCheck.Run(file, termbase, "zh", Cancel));

        // Before translation the target is optional: one in another script is left out, as one the termbase lacks is.
        var before = DocumentCheck.Run(file, termbase, null, null, cancel: Cancel);
        Assert.Null(before.TargetLanguage);
        Assert.Single(before.Entries);
    }

    [Fact]
    public void The_same_script_in_another_region_still_matches()
    {
        var termbase = Termbase(("Chinese", "ZH-TW", "印表機"));
        var file = TestFiles.Sdlxliff(_folder, "hk.sdlxliff", "en-GB", "zh-HK", ("The printer is ready.", "印表機已就緒。"));
        var after = AfterCheck.Run(file, termbase, null, null, Cancel);
        Assert.Equal(TermOutcome.Used, Assert.Single(after.Findings).Outcome);
        Assert.Contains("the document is en-GB to zh-HK; the termbase has EN-GB and ZH-TW", after.Regions);
    }

    [Fact]
    public void A_termbase_with_both_scripts_uses_the_files()
    {
        var termbase = Termbase(("Simplified", "ZH-CN", "打印机"), ("Traditional", "ZH-TW", "印表機"));
        var file = TestFiles.Sdlxliff(_folder, "hk.sdlxliff", "en-GB", "zh-HK", ("The printer is ready.", "印表機已就緒。"));
        var after = AfterCheck.Run(file, termbase, null, null, Cancel);
        Assert.Equal("Traditional (ZH-TW)", after.TargetLanguage);
        Assert.Equal(TermOutcome.Used, Assert.Single(after.Findings).Outcome);
        Assert.Contains("more than one matches", Assert.Throws<CheckException>(() => AfterCheck.Run(file, termbase, "en", "zh", Cancel)).Message);
    }

    [Fact]
    public void A_source_in_another_script_is_refused_before_translation()
    {
        var termbase = Termbase(("Serbian", "SR-SP", "штампач"));
        var file = TestFiles.Sdlxliff(_folder, "latn.sdlxliff", "sr-Latn-RS", "en-GB", ("Štampač je spreman.", null));
        Assert.Contains("is in another script", Assert.Throws<CheckException>(() => DocumentCheck.Run(file, termbase, null, "en", cancel: Cancel)).Message);
        // A bare code finds the termbase's index; the file's own locale then refuses it.
        Assert.Contains("is from sr-Latn-RS, which is in another script", Assert.Throws<CheckException>(() => DocumentCheck.Run(file, termbase, "sr", "en", cancel: Cancel)).Message);
    }

    [Fact]
    public void A_tmx_in_another_script_is_refused()
    {
        var termbase = Termbase(("Serbian", "SH-SR", "štampač"));
        var cyrillic = Tmx("en-GB", "The printer is ready.", "sr-Cyrl-RS", "Штампач је спреман.");
        Assert.Contains("has no sr-Latn-RS text", Assert.Throws<CheckException>(() => AfterCheck.Run(cyrillic, termbase, "en", "sr", Cancel)).Message);
        var latin = Tmx("en-GB", "The printer is ready.", "sr-Latn-RS", "Štampač je spreman.");
        Assert.Equal(TermOutcome.Used, Assert.Single(AfterCheck.Run(latin, termbase, "en", "sr", Cancel).Findings).Outcome);
    }
}
