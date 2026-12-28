using System.Globalization;
using Vocabula.Terminology.Extraction;

namespace VocabulaLab.Checks;

/// <summary>
/// A segment of a text in the language asked for: where it is, what it has and, when a target language is asked for too,
/// its translation, null where it has none that counts.
/// </summary>
public readonly record struct TextSegment(string Location, string Text, string? Translation = null);

/// <summary>
/// A text's translations into the target language (#123): the file's own locale for it, the segments whose translation
/// counts, those without one, and those whose translation isn't finished (<see cref="TermPairing.Counts"/>).
/// </summary>
public sealed record TextTranslations(string Locale, int Counted, int Untranslated, int NotFinished);

/// <summary>
/// A text of a collection, read in the language asked for: its segments, how many had no translation and were left out,
/// and the file's own locale for the language (null for a document, which names none).
/// </summary>
public sealed record ReadText(string Name, IReadOnlyList<TextSegment> Segments, int Untranslated, string? Locale)
{
    /// <summary>Its translations into the target language; null without a target language, and for a text that has none.</summary>
    public TextTranslations? Translations { get; init; }

    /// <summary>Why it has no translations into the target language; null when it has, and without a target language.</summary>
    public string? NoTranslations { get; init; }
}

/// <summary>A file that isn't counted, and why.</summary>
public sealed record LeftOutText(string Name, string Reason);

/// <summary>
/// A collection of texts in one language (#122): files, folders with their subfolders, and Trados Studio projects and
/// packages, in any mix.  A bilingual file is read on the side that is in the language.  Each file is a text, a project's
/// files too.
/// <para>
/// A document that is there more than once is read once: as a file of a project, as an SDLXLIFF file or as the document
/// itself, in that order.  Files are taken for the same document when they have its name (a.docx, a.docx.sdlxliff) and its
/// text, so two different files called index.html are both read.
/// </para>
/// <para>
/// With a target language (#123), the segments of a file translated from the language into it have their translation too,
/// where it counts: as vocabula counts segments for pairing, so TMX segments and those that are translated, approved,
/// signed off or locked in Studio, not drafts.  Of a document that is there in several languages, the file with that one is
/// read.  A text without such translations is read all the same.
/// </para>
/// </summary>
public sealed class Texts
{
    /// <summary>How many segments, spread over a file, are looked for in another one to tell whether it is the same document.</summary>
    private const int Sampled = 200;

    /// <summary>The share of their characters that has to be there.  Not all of it, as a document can be edited after it was converted.</summary>
    private const double SameShare = 0.8;

    private const string SdlxliffExtension = ".sdlxliff";

    /// <summary>The side of a bilingual file that is in the language.</summary>
    private enum Side { Source, Target, None }

    /// <summary>What a file has: its segments, the side to read and, for a bilingual file, its languages.</summary>
    private sealed record Content(IReadOnlyList<SourceSegment> Segments, Side Side, string? SourceLanguage, string? TargetLanguage)
    {
        public IReadOnlyList<string> Sources => Segments.Select(s => s.Source).Where(t => t.Length > 0).ToList();
        public IReadOnlyList<string> Targets => Segments.Select(s => s.Target).OfType<string>().Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        public IReadOnlyList<string> Read => Side switch { Side.Source => Sources, Side.Target => Targets, _ => [] };

        /// <summary>The file's locale for the target language asked for, when it is translated into it; otherwise why it isn't.</summary>
        public string? Into { get; init; }
        public string? NoTranslations { get; init; }
    }

    /// <summary>
    /// A file to read.  <paramref name="Key"/> is the document's name, the same for every file that can be that document.
    /// A project without text in the language has its files here too (<paramref name="OnlyToCompare"/>): a document with
    /// their text isn't in the language either.
    /// </summary>
    private sealed record Source(string Name, string Key, SourceKind Kind, string? Project, bool OnlyToCompare, Func<Content> Open)
    {
        /// <summary>Whether it is translated into the target language, to choose between the files of one document.</summary>
        public Func<bool> Translated { get; init; } = () => false;
    }

    private readonly CultureInfo _culture;
    private readonly CultureInfo? _target;
    private readonly List<Source> _sources = [];
    private readonly List<LeftOutText> _notRead = [], _leftOut = [];
    private readonly SortedDictionary<string, int> _otherKinds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The files projects list, and the folders a project keeps its own files and reports in.</summary>
    private readonly HashSet<string> _ofProjects = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _projectFolders = [];

    /// <summary>Finds the files.  <see cref="Read"/> then reads them, one at a time.</summary>
    internal Texts(IReadOnlyList<string> paths, CultureInfo culture, CultureInfo? target = null)
    {
        _culture = culture;
        _target = target;
        var files = new List<(string Path, string Name, bool Given)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var given in paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()))
        {
            var path = Path.GetFullPath(given);
            if (File.Exists(path))
            {
                if (seen.Add(path)) files.Add((path, Path.GetFileName(path), true));
            }
            else if (Directory.Exists(path))
            {
                var inFolder = Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                    // Word's and Excel's own files beside an open document.
                    .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal))
                    .Order(StringComparer.OrdinalIgnoreCase).ToList();
                if (!inFolder.Any(f => SourceFiles.KindOf(f) != SourceKind.None)) _notRead.Add(new(given, "The folder has no file that can be read."));
                foreach (var file in inFolder)
                    if (seen.Add(file)) files.Add((file, Path.GetRelativePath(path, file), false));
            }
            else _notRead.Add(new(given, "There is no file or folder with this path."));
        }

        foreach (var (path, name, _) in files.Where(f => Inputs.IsProject(f.Path))) AddProject(path, name);
        var others = new List<Source>();
        foreach (var (path, name, given) in files.Where(f => !Inputs.IsProject(f.Path)))
        {
            // A project's own files are read through it, in the version and the language that count.
            if (_ofProjects.Contains(path) || (!given && _projectFolders.Any(f => path.StartsWith(f, StringComparison.OrdinalIgnoreCase))))
            {
                if (given) _leftOut.Add(new(name, "It is read with its Studio project."));
                continue;
            }
            switch (SourceFiles.KindOf(path))
            {
                case SourceKind.Sdlxliff:
                    _sources.Add(new Source(name, DocumentName(path), SourceKind.Sdlxliff, null, false, () => Sdlxliff(path)) { Translated = () => IsTranslated(path) });
                    break;
                case SourceKind.Tmx:
                    others.Add(new Source(name, path, SourceKind.Tmx, null, false, () => Tmx(path)));
                    break;
                case SourceKind.Document:
                    others.Add(new Source(name, DocumentName(path), SourceKind.Document, null, false, () => new Content(DocumentReader.Read(path).ToList(), Side.Source, null, null) { NoTranslations = _target is null ? null : "It is a document, without translations." }));
                    break;
                default:
                    if (given) _notRead.Add(new(name, "It isn't a file that can be read: .docx, .xlsx, .pptx, .txt, HTML, XML, .sdlxliff, .tmx, or a Studio project (.sdlproj, .sdlppx, .sdlrpx)."));
                    else _otherKinds[Path.GetExtension(path).ToLowerInvariant()] = _otherKinds.GetValueOrDefault(Path.GetExtension(path).ToLowerInvariant()) + 1;
                    break;
            }
        }
        _sources.AddRange(others);
    }

    /// <summary>The files that can't be read or have no text in the language.  Complete once <see cref="Read"/> has finished, as are the others.</summary>
    public IReadOnlyList<LeftOutText> NotRead => _notRead;

    /// <summary>The files left out because their document is read already, or is the original or the translation of one, in another language.</summary>
    public IReadOnlyList<LeftOutText> LeftOut => _leftOut;

    /// <summary>The files in the folders that are of no kind that can be read, by their extension.</summary>
    public IReadOnlyList<(string Extension, int Files)> OtherKinds => _otherKinds.Select(k => (k.Key, k.Value)).ToList();

    /// <summary>The texts, one at a time, so that only one is held in memory.</summary>
    internal IEnumerable<ReadText> Read(CancellationToken cancel)
    {
        foreach (var files in _sources.GroupBy(s => s.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()))
        {
            // Of a document that is there in French and in German, the file in the target language is the one to read.
            var group = _target is null || files.Count == 1 ? files : files.OrderByDescending(s => s.Translated()).ToList();
            var earlier = new List<(Source Source, Content Content)>();
            foreach (var source in group)
            {
                cancel.ThrowIfCancellationRequested();
                if (source.OnlyToCompare && group.Count == 1) continue;
                if (Load(source) is not { } content) continue;
                if (SameDocument(source, content, earlier) is { } reason)
                {
                    _leftOut.Add(new(source.Name, reason));
                    continue;
                }
                if (source.Kind == SourceKind.Sdlxliff && group.Count > 1) earlier.Add((source, content));
                if (source.OnlyToCompare) continue;
                if (content.Side == Side.None)
                {
                    _notRead.Add(new(source.Name, $"It is {content.SourceLanguage} to {content.TargetLanguage ?? "no target language"}, without {_culture.Name} text."));
                    continue;
                }
                var (segments, untranslated) = Segments(content);
                if (segments.Count == 0) _notRead.Add(new(source.Name, content.Side == Side.Target ? "It has no translated text." : "It has no text."));
                else yield return new ReadText(source.Name, segments, untranslated, content.Side == Side.Target ? content.TargetLanguage : content.SourceLanguage)
                {
                    Translations = Translations(content), NoTranslations = content.NoTranslations,
                };
            }
        }
    }

    /// <summary>What a file has, or null when it can't be read.  Whatever a damaged file does to its reader, it doesn't stop the check.</summary>
    private Content? Load(Source source)
    {
        try { return source.Open(); }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            if (!source.OnlyToCompare) _notRead.Add(new(source.Name, Reason(ex)));
            return null;
        }
    }

    private static string Reason(Exception ex) => ex switch
    {
        CheckException => ex.Message,
        SourceException { Error: SourceError.NoProjectInPackage } => "The package has no Studio project file.",
        SourceException { Values.Count: > 1 } s => $"It can't be read: {s.Values[1].TrimEnd('.')}.",
        _ => $"It can't be read: {ex.Message.TrimEnd('.')}.",
    };

    private static (List<TextSegment> Segments, int Untranslated) Segments(Content content)
    {
        var all = content.Segments.Where(s => s.Source.Length > 0).ToList();
        var read = all.Select(s => new TextSegment(s.Location, content.Side == Side.Target ? s.Target ?? "" : s.Source, content.Into is not null && Counts(s) ? s.Target : null))
            .Where(s => !string.IsNullOrWhiteSpace(s.Text)).ToList();
        return (read, all.Count - read.Count);
    }

    /// <summary>The figures of a file's translations into the target language, or null when it isn't translated into it.</summary>
    private static TextTranslations? Translations(Content content)
    {
        if (content.Into is null) return null;
        var all = content.Segments.Where(s => s.Source.Length > 0).ToList();
        var (counted, untranslated) = (all.Count(Counts), all.Count(s => string.IsNullOrWhiteSpace(s.Target)));
        return new TextTranslations(content.Into, counted, untranslated, all.Count - counted - untranslated);
    }

    /// <summary>Whether a segment's translation counts: vocabula's rule for pairing, so the two agree on what is translated.</summary>
    internal static bool Counts(SourceSegment segment) =>
        !string.IsNullOrWhiteSpace(segment.Target) && TermPairing.Counts(segment, PairingSegments.TranslatedOrLocked);

    // ---- the kinds of file ----

    private Content Sdlxliff(string path)
    {
        var (source, target) = SdlxliffReader.Languages(path);
        var (side, _, _) = SideOf(source, target is null ? [] : [target]);
        var (into, why) = IntoTarget(side, source, target is null ? [] : [target]);
        return new Content(SdlxliffReader.Read(path).ToList(), side, source, target) { Into = into, NoTranslations = why };
    }

    /// <summary>Whether an SDLXLIFF file is translated from the language into the target language.  One that can't be read isn't.</summary>
    private bool IsTranslated(string path)
    {
        try
        {
            var (source, target) = SdlxliffReader.Languages(path);
            return target is not null && IntoTarget(SideOf(source, [target]).Side, source, [target]).Into is not null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    private Content Tmx(string path)
    {
        var language = DocumentCheck.TmxLanguage(path, _culture);
        var (into, why) = _target is null ? (null, null)
            : IntoTarget(Side.Source, language, TmxReader.Languages(path).Where(l => !Same(l, language)).ToList(), takeFirst: true);
        return new Content(TmxReader.Read(path, language, into).ToList(), Side.Source, language, into) { Into = into, NoTranslations = why };
    }

    /// <summary>
    /// A file's locale for the target language, when it is translated from the language into it, by locale first and then
    /// whatever the region; otherwise why its translations don't count.  Of several with the language, neither the locale,
    /// a TMX file has the first one read (<paramref name="takeFirst"/>), as <see cref="DocumentCheck.TmxLanguage"/> does.
    /// Both are null without a target language.
    /// </summary>
    private (string? Into, string? Why) IntoTarget(Side side, string source, IReadOnlyList<string> targets, bool takeFirst = false)
    {
        if (_target is null || side == Side.None) return (null, null);
        if (side == Side.Target) return (null, $"Its {_culture.Name} text is the translation, from {source}.");
        if (targets.FirstOrDefault(t => AfterCheck.SameCulture(t, _target)) is { } exact) return (exact, null);
        var same = targets.Where(t => AfterCheck.Matches(t, _target)).ToList();
        if (same.Count == 1 || (same.Count > 1 && takeFirst)) return (same[0], null);
        return (null, same.Count > 1 ? $"It has more than one target language that could be {_target.Name} ({string.Join(", ", same)}).  Give one of them as the target language."
            : targets.Count == 0 ? "It has no target language." : $"It is translated into {string.Join(", ", targets)}, not {_target.Name}.");
    }

    /// <summary>
    /// The side that is in the language: by locale first, then by language whatever the region, the source before a target.
    /// Two targets of the language, neither its locale, can't be told apart.
    /// </summary>
    private (Side Side, string? Target, string? Problem) SideOf(string source, IReadOnlyList<string> targets)
    {
        if (AfterCheck.SameCulture(source, _culture)) return (Side.Source, null, null);
        if (targets.FirstOrDefault(t => AfterCheck.SameCulture(t, _culture)) is { } exact) return (Side.Target, exact, null);
        if (AfterCheck.Matches(source, _culture)) return (Side.Source, null, null);
        var same = targets.Where(t => AfterCheck.Matches(t, _culture)).ToList();
        return same.Count switch
        {
            0 => (Side.None, null, null),
            1 => (Side.Target, same[0], null),
            _ => (Side.None, null, $"It has more than one target language that could be {_culture.Name} ({string.Join(", ", same)}).  Give one of them as the language."),
        };
    }

    /// <summary>
    /// A project's files in the language, each a text.  For the source side, each file once, from the first target language
    /// that has it, as Studio segments the source text there; its copy in the source language only where there is no other.
    /// When translations are asked for, their language comes before the other target languages.
    /// </summary>
    private void AddProject(string path, string name)
    {
        StudioProject project;
        try { project = StudioProject.Open(path); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { _notRead.Add(new(name, Reason(ex))); return; }

        var root = SourceFiles.KindOf(path) == SourceKind.StudioProject ? Path.GetDirectoryName(path)! : null;
        if (root is not null)
        {
            _ofProjects.UnionWith(project.Files.Select(f => f.Path));
            _projectFolders.AddRange(project.TargetLanguages.Append(project.SourceLanguage).Append("Reports").Where(l => l.Length > 0)
                .Select(l => Path.Combine(root, l) + Path.DirectorySeparatorChar));
        }

        var (side, target, problem) = SideOf(project.SourceLanguage, project.TargetLanguages);
        var (into, why) = IntoTarget(side, project.SourceLanguage, project.TargetLanguages);
        var languages = side == Side.Target ? [target!] : project.TargetLanguages.OrderByDescending(l => into is not null && Same(l, into)).Append(project.SourceLanguage).ToList();
        var files = project.Files.Where(f => side != Side.Target || Same(f.Language, target!)).GroupBy(f => Inner(root, f), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Inner: g.Key, File: languages.Select(l => g.FirstOrDefault(f => f.Exists && Same(f.Language, l))).FirstOrDefault(f => f is not null))).ToList();
        if (side == Side.None)
            _notRead.Add(new(name, problem ?? $"It is {project.SourceLanguage} to {(project.TargetLanguages.Count == 0 ? "no target language" : string.Join(", ", project.TargetLanguages))}, without {_culture.Name} text."));
        else if (files.All(f => f.File is null))
            _notRead.Add(new(name, files.Count == 0 ? $"It has no files in {_culture.Name}." : "None of its files is on this computer.  A Trados Cloud project keeps its files online: open it in Studio first."));
        else
            _notRead.AddRange(files.Where(f => f.File is null).Select(f => new LeftOutText($"{project.Name}: {f.Inner}", "The project lists it, but it isn't on this computer.")));

        foreach (var (inner, file) in files)
        {
            if (file is null) continue;
            var translated = into is not null && Same(file.Language, into);
            _sources.Add(new Source($"{project.Name}: {inner}", DocumentName(file.Name), SourceKind.Sdlxliff, path, side == Side.None,
                () => new Content(project.OpenFile(file).ToList(), side, project.SourceLanguage,
                    side == Side.Target ? target : Same(file.Language, project.SourceLanguage) ? null : file.Language)
                {
                    Into = translated ? into : null,
                    NoTranslations = translated ? null : into is null ? why : $"The project has no {into} file for it on this computer.",
                }) { Translated = () => translated });
        }
    }

    /// <summary>A project file's name with its subfolder, without the folder of its language: the same for the file in every language.</summary>
    private static string Inner(string? root, StudioProjectFile file)
    {
        var folders = (root is null ? file.Path : Path.GetRelativePath(root, file.Path)).Split('/', '\\')[..^1].ToList();
        var language = folders.FindIndex(f => Same(f, file.Language));
        if (language >= 0) folders.RemoveAt(language);
        return string.Join('\\', folders.Append(WithoutSdlxliff(file.Name)));
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The name of the document a file is, or was made from: a.docx for a.docx and for a.docx.sdlxliff.</summary>
    private static string DocumentName(string path) => WithoutSdlxliff(Path.GetFileName(path));

    private static string WithoutSdlxliff(string name) => name.EndsWith(SdlxliffExtension, StringComparison.OrdinalIgnoreCase) ? name[..^SdlxliffExtension.Length] : name;

    // ---- the same document twice ----

    /// <summary>
    /// Why a file isn't read, when one of the same name before it has its text; null when it is a text of its own.  A
    /// document is compared with both sides of a bilingual file, as it can be its original or its translation, and so in
    /// the other language.  Documents aren't compared with each other, nor the files of one project.
    /// </summary>
    private static string? SameDocument(Source source, Content content, List<(Source Source, Content Content)> earlier)
    {
        string? all = null;
        foreach (var (other, has) in earlier)
        {
            if (source.Project is not null && source.Project == other.Project) continue;
            all ??= string.Concat((content.Side == Side.None ? content.Sources : content.Read).Select(Unspaced));
            if (Has(all, has.Read)) return $"Its text is read already, in {other.Name}.";
            if (source.Kind == SourceKind.Sdlxliff) continue;
            if (has.Side != Side.Source && Has(all, has.Sources)) return $"It is in {has.SourceLanguage}: it has the source text of {other.Name}.";
            if (has.Side != Side.Target && Has(all, has.Targets)) return $"It is in {has.TargetLanguage}: it has the translation of {other.Name}.";
        }
        return null;
    }

    /// <summary>Whether a text, its white space taken out, has most of the segments of another one: segments and paragraphs are split differently.</summary>
    private static bool Has(string text, IReadOnlyList<string> segments)
    {
        long all = 0, found = 0;
        var count = Math.Min(Sampled, segments.Count);
        for (var i = 0; i < count; i++)
        {
            var segment = Unspaced(segments[(int)((long)i * segments.Count / count)]);
            all += segment.Length;
            if (text.Contains(segment, StringComparison.Ordinal)) found += segment.Length;
        }
        return all > 0 && found >= SameShare * all;
    }

    private static string Unspaced(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}
