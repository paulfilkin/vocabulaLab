using System.Globalization;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>
/// A Trados Studio project or package as a check read it: its name and languages, the language whose files were read,
/// the files read and those the project lists that aren't there.
/// </summary>
public sealed record ProjectInput(string Path, string Name, string SourceLanguage, IReadOnlyList<string> TargetLanguages,
    string Language, IReadOnlyList<string> Files, IReadOnlyList<string> Missing)
{
    /// <summary>The project's languages in words: en-GB to de-DE, fr-FR.</summary>
    public string Languages => $"{SourceLanguage} to {(TargetLanguages.Count == 0 ? "no target language" : string.Join(", ", TargetLanguages))}";
}

/// <summary>A file's figures in a project check before translation: its segments and those with a termbase term.</summary>
public sealed record FileFigures(string File, int Segments, int WithTerms)
{
    public double Coverage => Segments == 0 ? 0 : (double)WithTerms / Segments;
}

/// <summary>
/// What the checks read besides single files: a Trados Studio project (.sdlproj), a project package (.sdlppx) or a
/// return package (.sdlrpx), through vocabula's <see cref="StudioProject"/>, without Studio and without unpacking.
/// Each segment's <see cref="SourceSegment.Document"/> is its file's name.
/// </summary>
public static class Inputs
{
    public static bool IsProject(string path) => SourceFiles.KindOf(path) is SourceKind.StudioProject or SourceKind.StudioPackage;

    /// <summary>
    /// The languages an input names itself: a Studio project's or package's source and target languages, or an
    /// SDLXLIFF file's; null for any other input.
    /// </summary>
    public static (string Source, IReadOnlyList<string> Targets)? LanguagesOf(string path)
    {
        if (IsProject(path))
        {
            var project = StudioProject.Open(path);
            return (project.SourceLanguage, project.TargetLanguages);
        }
        if (SourceFiles.KindOf(path) == SourceKind.Sdlxliff)
        {
            var (source, target) = SdlxliffReader.Languages(path);
            return (source, target is null ? [] : [target]);
        }
        return null;
    }

    /// <summary>
    /// The source language asked for or, when none is, the input's own (<see cref="LanguagesOf"/>).  Without either the
    /// check can't run: <paramref name="refusal"/> says what to give.
    /// </summary>
    public static string SourceOf(string path, string? asked, string refusal)
    {
        if (!string.IsNullOrWhiteSpace(asked)) return asked;
        return LanguagesOf(path)?.Source ?? throw new CheckException(refusal);
    }

    /// <summary>
    /// The target language asked for or, when none is, the input's own when it has only one.  With
    /// <paramref name="refusal"/> null the target is optional and null is returned; otherwise an input with more than
    /// one target language is refused naming them, and any other with <paramref name="refusal"/>.
    /// </summary>
    public static string? TargetOf(string path, string? asked, string? refusal)
    {
        if (!string.IsNullOrWhiteSpace(asked)) return asked;
        var targets = LanguagesOf(path)?.Targets ?? [];
        if (targets.Count == 1) return targets[0];
        if (refusal is null) return null;
        if (targets.Count > 1)
            throw new CheckException($"{System.IO.Path.GetFileName(path)} has more than one target language ({string.Join(", ", targets)}): give the target language.");
        throw new CheckException(refusal);
    }

    /// <summary>
    /// A project's segments in a target language: its files in that language (each segment with its translation).
    /// <paramref name="source"/>, when given, must be the project's source language.  Without a
    /// <paramref name="target"/>, or with one the project lacks and <paramref name="needTarget"/> false, the first
    /// target language with files is read (the before check needs only the source text, which Studio segments in the
    /// target-language files).
    /// </summary>
    public static (List<SourceSegment> Segments, ProjectInput Project) Project(string path, CultureInfo? source, CultureInfo? target, bool needTarget)
    {
        var project = StudioProject.Open(path);
        var name = System.IO.Path.GetFileName(path);
        var languages = $"{project.SourceLanguage} to {(project.TargetLanguages.Count == 0 ? "no target language" : string.Join(", ", project.TargetLanguages))}";
        if (source is not null && !AfterCheck.Matches(project.SourceLanguage, source))
            throw new CheckException($"{name} is a project from {project.SourceLanguage}, not {source.Name}.  Its languages: {languages}.");

        bool Has(string code) => project.Files.Any(f => f.Exists && Same(f.Language, code));
        // The target language by locale, then by language whatever the region; two of the language, neither the locale, are refused.
        var asked = target is null ? null : project.TargetLanguages.FirstOrDefault(t => AfterCheck.SameCulture(t, target));
        if (asked is null && target is not null)
        {
            var same = project.TargetLanguages.Where(t => AfterCheck.Matches(t, target)).ToList();
            if (same.Count > 1)
                throw new CheckException($"{name} has more than one target language that could be {target.Name} ({string.Join(", ", same)}), and none is {target.Name}.  Give the target language's locale, or check one of its .sdlxliff files on its own.  Its languages: {languages}.");
            asked = same.FirstOrDefault();
        }
        if (asked is null && needTarget)
            throw new CheckException($"{name} has no files in {target?.Name ?? "a target language"}.  Its languages: {languages}.");
        var language = asked ?? project.TargetLanguages.FirstOrDefault(Has) ?? project.SourceLanguage;

        var files = project.Files.Where(f => Same(f.Language, language)).ToList();
        var present = files.Where(f => f.Exists).ToList();
        if (present.Count == 0)
            throw new CheckException(files.Count == 0
                ? $"{name} has no files in {language}.  Its languages: {languages}."
                : $"None of {name}'s {language} files is on this computer ({string.Join(", ", files.Select(f => f.Name))}).  A Trados Cloud project keeps its files online: open it in Studio first.");

        var segments = present.SelectMany(f => project.OpenFile(f).Select(s => s with { Document = f.Name })).ToList();
        return (segments, new ProjectInput(path, project.Name, project.SourceLanguage, project.TargetLanguages, language,
            present.Select(f => f.Name).ToList(), files.Where(f => !f.Exists).Select(f => f.Name).ToList()));
    }

    /// <summary>
    /// The line saying the input's locales differ by region from the termbase's languages they were matched to, or null
    /// when none does.  Each file locale is paired with its termbase language; a pair with a locale missing, or of two
    /// languages, is left out.
    /// </summary>
    internal static string? Regions(string? fileSource, string? fileTarget, TermIndex? source, TermIndex? target)
    {
        static (CultureInfo File, CultureInfo Termbase)? Pair(string? file, TermIndex? index) =>
            file is not null && index is not null && DocumentCheck.CultureOf(file) is { } f && DocumentCheck.CultureOf(index.Locale) is { } t
                && f.TwoLetterISOLanguageName == t.TwoLetterISOLanguageName ? (f, t) : null;
        var pairs = new[] { (fileSource, source, Pair(fileSource, source)), (fileTarget, target, Pair(fileTarget, target)) }
            .Where(p => p.Item3 is not null).ToList();
        if (!pairs.Any(p => !string.Equals(p.Item3!.Value.File.Name, p.Item3.Value.Termbase.Name, StringComparison.OrdinalIgnoreCase)))
            return null;
        var document = string.Join(" to ", pairs.Select(p => p.Item1));
        var termbase = string.Join(" and ", pairs.Select(p => p.Item2!.Locale));
        return $"Regions differ: the document is {document}; the termbase has {termbase}.  Terms were matched by language.";
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
