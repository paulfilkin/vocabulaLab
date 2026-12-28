using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>How a run is made: the service, the model, where and with which key variable, the sampling settings sent, the batch size, the runs, extra instructions and the conditions.</summary>
public sealed record RunSettings(Provider Provider, string Model, Uri Address, string? KeyVariable, double? Temperature, int? Seed,
    int BatchSize, int Runs, string? Instructions)
{
    /// <summary>The conditions each run has, in the order the first run makes them.</summary>
    public IReadOnlyList<Condition> Conditions { get; init; } = Condition.Default;

    /// <summary>The seed the entries of <see cref="Condition.Unrelated"/> and <see cref="Condition.Wrong"/> are drawn with; null for a random one.</summary>
    public int? DrawSeed { get; init; }

    /// <summary>The most entries <see cref="Condition.Whole"/> may send with each request: a run with more is refused.</summary>
    public int MaxEntries { get; init; } = WholeTermbase.DefaultLimit;

    /// <summary>The path of the file with the examples <see cref="Condition.Inflected"/> sends; null for none.</summary>
    public string? Examples { get; init; }

    /// <summary>The path of the second termbase, whose terms <see cref="Condition.Cleaned"/> sends; null for none.</summary>
    public string? CleanedTermbase { get; init; }

    /// <summary>The requests one condition takes for this many segments, in all the runs, when every reply is right the first time.</summary>
    public int RequestsFor(int segments) => (segments + BatchSize - 1) / BatchSize * Runs;
}

/// <summary>
/// A run ready to go: its settings, the key (held here only), the source and termbase, the languages, the TMX locales
/// and the segments with each one's terms.
/// </summary>
public sealed record PreparedRun(RunSettings Settings, string? Key, string Source, string Termbase, string SourceLanguage,
    string TargetLanguage, string SourceLocale, string TargetLocale, IReadOnlyList<SourceUnit> Units)
{
    /// <summary>The segments with at least one entry whose source term the Lab found in them.</summary>
    public int WithTerms => Units.Count(u => u.Terms.Count > 0);

    /// <summary>The entries drawn for <see cref="Condition.Unrelated"/>, the same in every run; null in a run without it.</summary>
    public DrawRecord? Drawn { get; init; }

    /// <summary>The entries <see cref="Condition.Whole"/> sends with each request; null in a run without it.</summary>
    public WholeTermbase? Whole { get; init; }

    /// <summary>The wrong entries of <see cref="Condition.Wrong"/>, another set in each run; null in a run without one of them.</summary>
    public WrongTerms? Wrong { get; init; }

    /// <summary>The forbidden terms <see cref="Condition.NoForbidden"/> leaves out; null in a run without it.</summary>
    public ForbiddenTerms? Forbidden { get; init; }

    /// <summary>The definitions and notes <see cref="Condition.Definitions"/> sends; null in a run without it.</summary>
    public EntryTexts? Definitions { get; init; }

    /// <summary>The examples <see cref="Condition.Inflected"/> sends; null in a run without it.</summary>
    public InflectionExamples? Examples { get; init; }

    /// <summary>The second termbase and how it differs from the first one; null in a run without <see cref="Condition.Cleaned"/>.</summary>
    public CleanedTermbase? Cleaned { get; init; }

    /// <summary>The warnings for a language whose inflected terms can't be recognised (<see cref="WordForms"/>); of the source and of the target, null for each that needs none.</summary>
    public (string? Source, string? Target) FormWarnings { get; init; }

    /// <summary>The segments with the terms a condition has in one run: with those of the wrong entries replaced, for a condition that has some.</summary>
    internal IReadOnlyList<SourceUnit> UnitsFor(Condition condition, int number)
    {
        if (condition.WrongShare is not { } share || Wrong is null) return Units;
        var wrong = Wrong.In(number, share);
        return Units.Select(u => u with { Terms = Wrong.Replace(u.Terms, wrong) }).ToList();
    }

    /// <summary>Segments to translate in all: each segment, in every condition, in each run.  <see cref="Condition.Repair"/> takes most of its segments as they are.</summary>
    public int Total => Units.Count * Settings.Conditions.Count * Settings.Runs;

    /// <summary>The most segments that are sent: all of them, but for <see cref="Condition.Repair"/> at most those with a term.</summary>
    public int MostSent => Settings.Runs * Settings.Conditions.Sum(MostIn);

    /// <summary>The requests that takes when every reply is right the first time.</summary>
    public int Requests => Settings.Conditions.Sum(c => Settings.RequestsFor(MostIn(c)));

    private int MostIn(Condition condition) => condition.Repairs ? WithTerms : Units.Count;

    public override string ToString() => $"{Settings.Provider} {Settings.Model}";
}

/// <summary>A segment left untranslated: its number, where it is, its source text, and why.</summary>
public sealed record Failure(int Segment, string Location, string Source, string Reason);

/// <summary>One run in one condition: its file, the figures, the model names the responses gave (with how many responses each), and the segments that failed.</summary>
public sealed record RunFile(int Run, string Condition, string File, int Translated, int Failed, int Requests, long InputTokens,
    long OutputTokens, double Seconds, IReadOnlyDictionary<string, int> ModelsReturned, IReadOnlyList<string> Fingerprints,
    IReadOnlyList<string> StopReasons, IReadOnlyList<Failure> Failures)
{
    /// <summary>The segments sent again to be corrected; null for a condition that translates them all.</summary>
    public IReadOnlyList<SentAgain>? SentAgain { get; init; }
}

/// <summary>A condition as <c>run.json</c> has it: its name, the condition it is compared with, null for one that is only a baseline, and its exact system prompt.</summary>
public sealed record ConditionRecord(string Name, string? ComparedWith, string SystemPrompt)
{
    /// <summary>The entries drawn at random for it; null for a condition that draws none.</summary>
    public DrawRecord? Drawn { get; init; }

    /// <summary>The whole termbase as it is sent; null for a condition that doesn't send it.</summary>
    public WholeRecord? Whole { get; init; }

    /// <summary>The entries sent with another one's target terms; null for a condition without wrong entries.</summary>
    public WrongRecord? Wrong { get; init; }

    /// <summary>The entries whose forbidden terms it leaves out; null for a condition that sends them.</summary>
    public ForbiddenTerms? Forbidden { get; init; }

    /// <summary>The definitions and notes it sends; null for a condition that sends none.</summary>
    public EntryTexts? Definitions { get; init; }

    /// <summary>The examples it sends; null for a condition that sends none.</summary>
    public InflectionExamples? Examples { get; init; }

    /// <summary>The condition whose translation it corrects; null for one that translates the source.</summary>
    public string? Corrects { get; init; }

    /// <summary>The second termbase, whose terms it sends; null for a condition that sends those of the run's.</summary>
    public CleanedTermbase? Cleaned { get; init; }
}

/// <summary>What <c>run.json</c> records about a run: everything sent and returned except the key and the texts.</summary>
public sealed record RunRecord
{
    public required string Lab { get; init; }
    /// <summary>The commits this Lab and vocabula's library were built from, as the version is the same in every build that isn't a release (#138); null for a build without git.  Changes not committed yet don't show.</summary>
    public string? LabCommit { get; init; }
    public string? VocabulaCommit { get; init; }
    public required DateTime Started { get; init; }
    public DateTime? Finished { get; set; }
    public required string State { get; set; }
    public string? Error { get; set; }
    public required string Provider { get; init; }
    public required string Model { get; init; }
    public required string Address { get; init; }
    public string? KeyVariable { get; init; }
    public double? Temperature { get; init; }
    public int? Seed { get; init; }
    public required int BatchSize { get; init; }
    public required int Runs { get; init; }
    public string? Instructions { get; init; }
    public required string Source { get; init; }
    public required string SourceSha256 { get; init; }
    public required string Termbase { get; init; }
    public required string TermbaseSha256 { get; init; }
    public required string SourceLanguage { get; init; }
    public required string TargetLanguage { get; init; }
    public required int Segments { get; init; }
    public required int SegmentsWithTerms { get; init; }
    /// <summary>Records made before the conditions had names (#91) lack this, and have <c>without</c> and <c>with</c>.</summary>
    public required IReadOnlyList<ConditionRecord> Conditions { get; init; }
    public List<RunFile> Files { get; } = [];
}

/// <summary>
/// The Lab translating a source itself, with and without the termbase (#48) or in other conditions (#91).
/// <see cref="Prepare"/> reads and refuses up front; <see cref="Execute"/> makes the runs, every condition in each,
/// taking turns at which goes first, and writes each run and condition as a TMX file as it finishes, with
/// <c>run.json</c> beside them.
/// </summary>
public static partial class TranslationRun
{
    public const string RecordName = "run.json";
    public const int MaxRuns = 50, MaxBatch = 50;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>The Lab's version, as reported to clients.</summary>
    public static string LabVersion => typeof(TranslationRun).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>The commits of the Lab and of vocabula's library, which finds the terms.</summary>
    public static string? LabCommit { get; } = Commit(typeof(TranslationRun).Assembly);
    public static string? VocabulaCommit { get; } = Commit(typeof(TtbTermbase).Assembly);

    /// <summary>The commit the .NET SDK adds to an assembly's version, after a plus sign.</summary>
    private static string? Commit(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+') is [_, { Length: 40 } commit] ? commit : null;

    /// <summary>
    /// Checks the settings, reads the key from its environment variable, and reads the source's segments with each
    /// one's terms: the entries whose source term the checks' matching finds in it and that have a preferred target
    /// term, with their preferred, admitted and deprecated or superseded target terms.  Draws the entries of
    /// <see cref="Condition.Unrelated"/> and <see cref="Condition.Wrong"/> and takes the whole termbase for
    /// <see cref="Condition.Whole"/> when the run has them, counts the forbidden terms <see cref="Condition.NoForbidden"/>
    /// leaves out, and reads the definitions and notes for <see cref="Condition.Definitions"/>, the examples for
    /// <see cref="Condition.Inflected"/> and the second termbase for <see cref="Condition.Cleaned"/>.
    /// </summary>
    public static PreparedRun Prepare(string sourcePath, string termbasePath, string? sourceLanguage, string? targetLanguage,
        RunSettings settings, Func<string, string?>? environment = null, CancellationToken cancel = default)
    {
        environment ??= Environment.GetEnvironmentVariable;
        if (string.IsNullOrWhiteSpace(settings.Model))
            throw new CheckException("Name the model to translate with, as the service names it (such as claude-opus-5-5 or gpt-5).  There is no default, so every run records the model it asked for.");
        if (settings.Runs is < 1 or > MaxRuns)
            throw new CheckException($"The number of runs must be from 1 to {MaxRuns}.");
        if (settings.BatchSize is < 1 or > MaxBatch)
            throw new CheckException($"The batch size must be from 1 to {MaxBatch} segments.");
        if (settings.Provider == Provider.Anthropic && (settings.Temperature is not null || settings.Seed is not null))
            throw new CheckException("The Anthropic API takes no temperature or seed: leave them out.");
        if (settings.Temperature is < 0 or > 2)
            throw new CheckException("The temperature must be from 0 to 2.");
        if (settings.MaxEntries < 1)
            throw new CheckException("The most entries to send with a request (maxEntries) must be at least 1.");
        var sendsExamples = settings.Conditions.Any(c => c.SendsExamples);
        if (sendsExamples && string.IsNullOrWhiteSpace(settings.Examples))
            throw new CheckException($"The condition '{Condition.Inflected.Name}' needs examples of terms fitted into sentences: give the full path of a text file with a few (examples).  Someone who knows the target language writes them, so ask the person for the file.");
        if (!sendsExamples && !string.IsNullOrWhiteSpace(settings.Examples))
            throw new CheckException($"The examples are only sent in the condition '{Condition.Inflected.Name}', which this run doesn't have: name it in conditions beside '{Condition.With.Name}', or leave the examples out.");
        var examples = sendsExamples ? InflectionExamples.Read(settings.Examples!) : null;
        var sendsCleaned = settings.Conditions.Any(c => c.SendsCleaned);
        if (sendsCleaned && string.IsNullOrWhiteSpace(settings.CleanedTermbase))
            throw new CheckException($"The condition '{Condition.Cleaned.Name}' needs a second termbase: give the full path of the cleaned .ttb termbase (cleanedTermbase), and the original one as termbase.");
        if (!sendsCleaned && !string.IsNullOrWhiteSpace(settings.CleanedTermbase))
            throw new CheckException($"The second termbase is only used in the condition '{Condition.Cleaned.Name}', which this run doesn't have: name it in conditions beside '{Condition.With.Name}', or leave cleanedTermbase out.");
        var repairs = settings.Conditions.Any(c => c.Repairs);
        if (repairs && !settings.Conditions.Contains(Condition.Without))
            throw new CheckException($"The condition '{Condition.Repair.Name}' corrects the translation of '{Condition.Without.Name}' in the same run, and this run doesn't have it: name '{Condition.Without.Name}' in conditions too, and '{Condition.With.Name}' to compare it with.");
        if (!settings.Address.IsAbsoluteUri || settings.Address.Scheme is not ("http" or "https"))
            throw new CheckException($"The address must be a full http or https address, not {settings.Address}.");

        string? key = null;
        if (settings.KeyVariable is { } variable)
        {
            key = environment(variable);
            if (string.IsNullOrWhiteSpace(key))
                throw new CheckException($"There is no key in the environment variable {variable}.  Add it to the Lab's entry in vocabula (Settings › Assistant › MCP servers, the vocabulaLab server, Environment), then switch the server off and on again.");
        }

        DocumentCheck.MustExist(sourcePath, termbasePath);
        (string Path, string Sha256)? second = null;
        if (sendsCleaned)
        {
            var path = settings.CleanedTermbase!.Trim();
            DocumentCheck.TermbaseMustExist(path);
            second = (path, Sha256(path));
            if (second.Value.Sha256 == Sha256(termbasePath))
                throw new CheckException($"The two termbases are the same, so the condition '{Condition.Cleaned.Name}' would be the same as '{Condition.With.Name}': give the cleaned one as cleanedTermbase, and the original one as termbase.");
        }
        MustBeReadable(sourcePath);
        var sourceAsked = Inputs.SourceOf(sourcePath, sourceLanguage,
            "Translating needs the source language: its name in the termbase (English), its locale (EN-GB) or a language code (en).");
        var targetAsked = Inputs.TargetOf(sourcePath, targetLanguage,
            "Translating needs the target language: its name in the termbase (German), its locale (DE-DE) or a language code (de).")!;

        using var termbase = TtbTermbase.Open(termbasePath, readOnly: true);
        var source = DocumentCheck.Language(termbase, sourceAsked);
        var target = DocumentCheck.Language(termbase, targetAsked);
        var sourceCulture = DocumentCheck.Wanted(sourceAsked, source);
        var targetCulture = DocumentCheck.Wanted(targetAsked, target);

        var read = Read(sourcePath, sourceCulture, targetCulture);
        var sources = read.Select(s => s.Source).ToList();
        var terms = sources.Select(_ => new List<SegmentTerm>()).ToList();
        var candidates = new List<UnrelatedTerms.Candidate>();
        var entries = new List<WholeEntry>();
        var definitions = settings.Conditions.Any(c => c.SendsDefinitions);
        // The entries found in the text by a source term, spellings that differ only in case or separators as one.
        var bySource = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var finder = examples is null ? null : new InflectionExamples.Finder(examples, sourceCulture, targetCulture);
        var inExamples = new List<ExampleEntry>();
        var inText = new Dictionary<int, FoundEntry>();
        foreach (var each in Entries(termbase, source, target, sources, sourceCulture, cancel))
        {
            var (id, entry, sourceTerms, item, termIn) = (each.Id, each.Entry, each.Sources, each.Item, each.Segments);
            if (termIn.Count > 0) inText[id] = each;
            if (definitions)
                foreach (var spelling in each.Found)
                {
                    var words = DocumentCheck.WordsKey(spelling, sourceCulture);
                    if (!bySource.TryGetValue(words, out var found)) bySource[words] = found = [];
                    found.Add(id);
                }
            foreach (var (i, term) in termIn)
            {
                var found = each.Sent(term);
                terms[i].Add(definitions ? found with { Text = EntryText.Of(entry, source.Name, target.Name, found) } : found);
            }
            if (termIn.Count > 0 && finder is not null && finder.Has(sourceTerms, item.Preferred.Concat(item.Admitted))) inExamples.Add(new(id, sourceTerms[0]));
            var sent = each.Sent(sourceTerms[0]);
            candidates.Add(new(sent, termIn.Keys.ToHashSet()));
            entries.Add(new(sourceTerms, sent));
        }

        var units = read.Select((s, i) => new SourceUnit(i + 1, s.Location, s.Source, terms[i])).ToList();
        if (repairs && units.All(u => u.Terms.Count == 0))
            throw new CheckException($"No segment of {Path.GetFileName(sourcePath)} has a termbase term, so the condition '{Condition.Repair.Name}' has nothing to correct: leave it out.");
        WholeTermbase? whole = null;
        if (settings.Conditions.Any(c => c.SendsWhole))
        {
            whole = new(entries, candidates.Count(c => c.Segments.Count > 0));
            if (entries.Count == 0)
                throw new CheckException($"{Path.GetFileName(termbasePath)} has no entry with a preferred target term, so the condition '{Condition.Whole.Name}' has nothing to send: leave it out.");
            if (entries.Count > settings.MaxEntries)
                throw new CheckException(string.Create(CultureInfo.InvariantCulture, $"The condition '{Condition.Whole.Name}' would send {entries.Count} entries with each of its {settings.RequestsFor(units.Count)} requests, and the limit is {settings.MaxEntries}, as a large termbase makes every request cost much more.  To send them all the same, set maxEntries to {entries.Count} or more.  Otherwise use a smaller termbase, or leave the condition out."));
        }
        // One seed for both draws, so that drawSeed repeats them.
        var seed = settings.DrawSeed ?? Random.Shared.Next();
        DrawRecord? drawn = null;
        if (settings.Conditions.Any(c => c.Name == Condition.Unrelated.Name))
        {
            (drawn, var unrelated) = UnrelatedTerms.Draw(candidates, units.Count, settings.BatchSize, seed, targetCulture, Stemmers.For(targetCulture), cancel);
            if (drawn.Needed == 0)
                throw new CheckException($"No segment of {Path.GetFileName(sourcePath)} has a termbase term, so the condition '{Condition.Unrelated.Name}' has no number of entries to match: leave it out.");
            if (drawn.Drawn == 0)
                throw new CheckException($"There is no entry to draw for the condition '{Condition.Unrelated.Name}': each one is found in the segments of the same request, or has a target term of one that is.  Use a termbase with more entries{(settings.BatchSize > 1 ? ", or a smaller batch size, which leaves more to draw from" : "")}, or leave the condition out.");
            units = units.Select((u, i) => u with { Unrelated = unrelated[i] }).ToList();
        }
        WrongTerms? wrong = null;
        if (settings.Conditions.Where(c => c.WrongShare is not null).Select(c => $"'{c.Name}'").ToList() is { Count: > 0 } shares)
        {
            wrong = WrongTerms.Draw(candidates, settings.Runs, seed, targetCulture, Stemmers.For(targetCulture), cancel);
            var (names, leave) = (string.Join(", ", shares), $"leave {(shares.Count == 1 ? "it" : "them")} out");
            if (wrong.InText == 0)
                throw new CheckException($"No segment of {Path.GetFileName(sourcePath)} has a termbase term, so there is no entry to make wrong for {names}: {leave}.");
            if (wrong.CanBeWrong == 0)
                throw new CheckException($"No entry can be made wrong for {names}: each other entry is in one of the same segments, or one of the two has a target term that is, or has inside it, one of the other's.  Use a termbase with more entries, or {leave}.");
        }
        ForbiddenTerms? forbidden = null;
        if (settings.Conditions.Any(c => c.LeavesOutForbidden))
        {
            forbidden = ForbiddenTerms.Of(units);
            if (forbidden.Entries.Count == 0)
                throw new CheckException($"No entry found in {Path.GetFileName(sourcePath)} has a deprecated or superseded target term, so the condition '{Condition.NoForbidden.Name}' would be the same as '{Condition.With.Name}': leave it out.");
        }
        EntryTexts? texts = null;
        if (definitions)
        {
            texts = EntryTexts.Of(units, bySource.Values.Where(e => e.Count > 1).SelectMany(e => e).Distinct().Count());
            if (texts.WithEither == 0)
                throw new CheckException($"No entry found in {Path.GetFileName(sourcePath)} has a definition or a note, so the condition '{Condition.Definitions.Name}' would send the same terms as '{Condition.With.Name}': leave it out.  They are read from the fields named Definition, and Note, Comment or Remark.");
        }
        CleanedTermbase? cleaned = null;
        if (second is { } file)
        {
            (cleaned, var ofCleaned) = CleanedTermbase.Read(file.Path, file.Sha256, termbasePath, termbase, source, target, sourceCulture, sources, inText, cancel);
            if (cleaned.Changed.Count + cleaned.OnlyOriginal.Count + cleaned.OnlyCleaned.Count == 0)
                throw new CheckException($"No entry found in {Path.GetFileName(sourcePath)} differs between the two termbases, so the condition '{Condition.Cleaned.Name}' would send the same terms as '{Condition.With.Name}': leave it out, or use a text with entries that the clean-up changed.");
            units = units.Select((u, i) => u with { Cleaned = ofCleaned[i] }).ToList();
        }
        return new PreparedRun(settings, key, sourcePath, termbasePath, DocumentCheck.Name(source), DocumentCheck.Name(target),
            sourceCulture.Name, targetCulture.Name, units)
        {
            Drawn = drawn, Whole = whole, Wrong = wrong, Forbidden = forbidden, Definitions = texts,
            Examples = examples is null ? null : examples with { InText = inExamples }, Cleaned = cleaned,
            FormWarnings = (WordForms.InSource(source), WordForms.InTarget(target)),
        };
    }

    /// <summary>Refuses a file that isn't a document, translation file or Studio project with a source text.</summary>
    internal static void MustBeReadable(string sourcePath)
    {
        var kind = SourceFiles.KindOf(sourcePath);
        if (kind is not (SourceKind.Document or SourceKind.Sdlxliff or SourceKind.Tmx) && !Inputs.IsProject(sourcePath))
            throw new CheckException($"{Path.GetFileName(sourcePath)} isn't a source that can be read: .docx, .xlsx, .pptx, .txt, HTML, XML, .sdlxliff, .tmx, or a Studio project (.sdlproj, .sdlppx, .sdlrpx).");
    }

    /// <summary>The source text's segments, those without text left out; one with none is refused.</summary>
    internal static List<SourceSegment> Read(string sourcePath, CultureInfo sourceCulture, CultureInfo targetCulture)
    {
        List<SourceSegment> read;
        if (Inputs.IsProject(sourcePath))
        {
            (read, _) = Inputs.Project(sourcePath, sourceCulture, targetCulture, needTarget: false);
            read = read.Select(s => s with { Location = $"{s.Document} {s.Location}" }).ToList();
        }
        else read = DocumentCheck.Segments(sourcePath, sourceCulture).ToList();
        read = read.Where(s => s.Source.Length > 0).ToList();
        if (read.Count == 0) throw new CheckException($"{Path.GetFileName(sourcePath)} has no source text to translate.");
        return read;
    }

    /// <summary>
    /// An entry that can be sent, as it has a source term and a preferred target term: its number, its source terms and its
    /// target terms by status, the segments it is found in, each with the source term found there, and the source terms
    /// found, spellings that differ only in case or separators as one.
    /// </summary>
    internal sealed record FoundEntry(int Id, Entry Entry, IReadOnlyList<string> Sources, TranslationTestItem Item,
        SortedDictionary<int, string> Segments, IReadOnlyList<string> Found)
    {
        /// <summary>The entry as it is sent with one of its source terms.</summary>
        public SegmentTerm Sent(string source) => new(Id, source, Item.Preferred, Item.Admitted, Item.Forbidden);
    }

    /// <summary>The entries of a termbase that can be sent, in its order, whether they are found in the text or not.</summary>
    internal static IEnumerable<FoundEntry> Entries(TtbTermbase termbase, TermIndex source, TermIndex target, IReadOnlyList<string> sources,
        CultureInfo sourceCulture, CancellationToken cancel)
    {
        var stemmer = Stemmers.For(sourceCulture);
        var postings = DocumentCheck.Index(sources, sourceCulture, stemmer);
        var status = termbase.Definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == DataCategories.AdministrativeStatus)?.Name;
        foreach (var id in termbase.EntryIds())
        {
            cancel.ThrowIfCancellationRequested();
            if (termbase.GetEntry(id) is not { } entry) continue;
            var sourceTerms = entry.Language(source.Name)?.Terms.Select(t => t.Text.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (sourceTerms is null || sourceTerms.Count == 0) continue;
            if (TranslationCheck.Item(entry, source.Name, target.Name, status, null) is not { } item) continue;
            var termIn = new SortedDictionary<int, string>();
            var found = new List<string>();
            foreach (var spellings in DocumentCheck.Spellings(sourceTerms, sourceCulture))
            {
                var places = DocumentCheck.Places(spellings, sources, postings, sourceCulture, stemmer);
                foreach (var p in places) termIn.TryAdd(p.Segment, p.Spelling);
                if (places.Count > 0) found.Add(spellings[0]);
            }
            yield return new FoundEntry(id, entry, sourceTerms, item, termIn, found);
        }
    }

    /// <summary>The address a provider is reached at: the one given (ending in a slash), or the provider's own.</summary>
    public static Uri Address(Provider provider, string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return provider switch
            {
                Provider.Anthropic => AnthropicClient.DefaultAddress,
                Provider.OpenAi => OpenAiClient.DefaultAddress,
                _ => throw new CheckException("An OpenAI-compatible service needs its address, such as http://localhost:11434/v1/ for Ollama."),
            };
        var text = address.Trim();
        if (!text.EndsWith('/')) text += "/";
        return Uri.TryCreate(text, UriKind.Absolute, out var uri)
            ? uri
            : throw new CheckException($"'{address}' isn't an address: give a full one, such as https://api.mistral.ai/v1/.");
    }

    /// <summary>
    /// Makes the runs into <paramref name="folder"/>, the conditions of each in the order of <see cref="Order"/>.
    /// <paramref name="progress"/> gets the segments done so far.  A service that refuses the key, the model or the address
    /// stops the run, with the error in the record, and so does a translation that can't be checked to be corrected; the
    /// files written so far stay.
    /// </summary>
    public static async Task<RunRecord> Execute(PreparedRun run, ModelClient client, string folder, Action<int>? progress = null,
        CancellationToken cancel = default)
    {
        Directory.CreateDirectory(folder);
        var s = run.Settings;
        var record = new RunRecord
        {
            Lab = LabVersion,
            LabCommit = LabCommit,
            VocabulaCommit = VocabulaCommit,
            Started = DateTime.UtcNow,
            State = "running",
            Provider = Providers.Name(s.Provider),
            Model = s.Model,
            Address = s.Address.ToString(),
            KeyVariable = s.KeyVariable,
            Temperature = s.Temperature,
            Seed = s.Seed,
            BatchSize = s.BatchSize,
            Runs = s.Runs,
            Instructions = string.IsNullOrWhiteSpace(s.Instructions) ? null : s.Instructions.Trim(),
            Source = run.Source,
            SourceSha256 = Sha256(run.Source),
            Termbase = run.Termbase,
            TermbaseSha256 = Sha256(run.Termbase),
            SourceLanguage = run.SourceLanguage,
            TargetLanguage = run.TargetLanguage,
            Segments = run.Units.Count,
            SegmentsWithTerms = run.WithTerms,
            Conditions = s.Conditions.Select(c => new ConditionRecord(c.Name, c.ComparedWith, Prompt.System(run.SourceLanguage, run.TargetLanguage, c, s.Instructions, run.Examples))
            {
                Drawn = c.Name == Condition.Unrelated.Name ? run.Drawn : null,
                Whole = c.SendsWhole && run.Whole is { } whole ? new WholeRecord(whole.Entries.Count, whole.InText, Prompt.Terms(whole)) : null,
                Wrong = c.WrongShare is { } share ? run.Wrong?.Record(share) : null,
                Forbidden = c.LeavesOutForbidden ? run.Forbidden : null,
                Definitions = c.SendsDefinitions ? run.Definitions : null,
                Examples = c.SendsExamples ? run.Examples : null,
                Corrects = c.Repairs ? Condition.Without.Name : null,
                Cleaned = c.SendsCleaned ? run.Cleaned : null,
            }).ToList(),
        };
        var done = 0;
        Save(record, folder);
        try
        {
            for (var r = 1; r <= s.Runs; r++)
            {
                IReadOnlyDictionary<int, string> draft = new Dictionary<int, string>();
                foreach (var condition in Order(s.Conditions, r))
                {
                    var (file, texts) = await Make(run, client, folder, r, condition, draft, n => progress?.Invoke(done += n), cancel).ConfigureAwait(false);
                    if (condition == Condition.Without) draft = texts;
                    record.Files.Add(file);
                    Save(record, folder);
                }
            }
            record.State = "done";
        }
        catch (Exception ex) when (ex is ModelException or CheckException)
        {
            record.State = "failed";
            record.Error = ex.Message;
        }
        catch (Exception ex) when (ex is TermbaseException or SourceException)
        {
            record.State = "failed";
            record.Error = $"The translation of '{Condition.Without.Name}' can't be checked to be corrected: {ex.Message}";
        }
        catch (OperationCanceledException)
        {
            record.State = "stopped";
            record.Error = "The run was stopped before it finished; the files written so far are complete.";
        }
        record.Finished = DateTime.UtcNow;
        Save(record, folder);
        return record;
    }

    /// <summary>
    /// A run's conditions in the order they are made: they keep their order and take turns at going first, so run 1 starts
    /// with the first, run 2 with the second, and so on.  <see cref="Condition.Repair"/> comes right after
    /// <see cref="Condition.Without"/> when its turn is before that, as it corrects its translation.
    /// </summary>
    internal static IReadOnlyList<Condition> Order(IReadOnlyList<Condition> conditions, int run)
    {
        var order = conditions.Select((_, turn) => conditions[(run - 1 + turn) % conditions.Count]).ToList();
        var repair = order.FindIndex(c => c.Repairs);
        var without = order.IndexOf(Condition.Without);
        if (repair < 0 || repair > without) return order;
        order.Insert(without + 1, order[repair]);
        order.RemoveAt(repair);
        return order;
    }

    /// <summary>The file name of one run and condition: run1-without.tmx.</summary>
    public static string FileName(int run, string condition) => $"run{run.ToString(CultureInfo.InvariantCulture)}-{condition}.tmx";

    /// <summary>The condition in a run's file name (<see cref="FileName"/>); null for another file.</summary>
    internal static string? ConditionOf(string path) => FileNames().Match(Path.GetFileName(path)) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"^run\d+-(.+)\.tmx$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileNames();

    /// <summary>Makes one run in one condition and writes its file; <paramref name="draft"/> is what a condition that corrects starts from.</summary>
    private static async Task<(RunFile File, IReadOnlyDictionary<int, string> Texts)> Make(PreparedRun run, ModelClient client, string folder, int number, Condition condition,
        IReadOnlyDictionary<int, string> draft, Action<int> progress, CancellationToken cancel)
    {
        var started = DateTime.UtcNow;
        var system = Prompt.System(run.SourceLanguage, run.TargetLanguage, condition, run.Settings.Instructions, run.Examples);
        var translations = new Dictionary<int, string>();
        var failures = new List<Failure>();
        var models = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var fingerprints = new SortedSet<string>(StringComparer.Ordinal);
        var stops = new SortedSet<string>(StringComparer.Ordinal);
        int requests = 0;
        long input = 0, output = 0;

        // A reply: the translations when it has one for each segment; otherwise why not, and whether the service
        // itself failed (after its retries) rather than the model answering wrongly.
        async Task<(Dictionary<int, string>? Texts, string Why, bool ServiceFailed)> Ask(IReadOnlyList<SourceUnit> batch)
        {
            try
            {
                requests++;
                var reply = await client.Send(system, Prompt.User(batch, condition, run.Whole), cancel).ConfigureAwait(false);
                input += reply.InputTokens;
                output += reply.OutputTokens;
                if (reply.Model is { } m) models[m] = models.GetValueOrDefault(m) + 1;
                if (reply.Fingerprint is { } f) fingerprints.Add(f);
                if (reply.StopReason is { } stop) stops.Add(stop);
                return (Prompt.Read(reply.Text, batch),
                    $"The reply didn't have one translation for each segment (stop reason: {reply.StopReason ?? "none given"}).", false);
            }
            catch (ModelException ex) when (!ex.Fatal) { return (null, ex.Message, true); }
        }

        void Fail(IEnumerable<SourceUnit> units, string why) =>
            failures.AddRange(units.Select(u => new Failure(u.Number, u.Location, u.Source, why)));

        var toSend = run.UnitsFor(condition, number);
        IReadOnlyList<SentAgain>? again = null;
        if (condition.Repairs)
        {
            // A segment that passes stays as it is, and one without a translation has nothing to correct.
            Fail(toSend.Where(u => !draft.ContainsKey(u.Number)), $"There is no translation in {FileName(number, Condition.Without.Name)} to correct.");
            again = draft.Count == 0 ? [] : DraftCheck.Failing(Path.Combine(folder, FileName(number, Condition.Without.Name)), run, cancel);
            var sent = again.Select(s => s.Segment).ToHashSet();
            foreach (var (n, t) in draft.Where(d => !sent.Contains(d.Key))) translations[n] = t;
            toSend = toSend.Where(u => sent.Contains(u.Number)).Select(u => u with { Draft = draft[u.Number] }).ToList();
            progress(run.Units.Count - toSend.Count);
        }
        foreach (var batch in toSend.Chunk(run.Settings.BatchSize))
        {
            var answer = await Ask(batch).ConfigureAwait(false);
            if (answer.Texts is null && !answer.ServiceFailed) answer = await Ask(batch).ConfigureAwait(false);
            if (answer.Texts is not null)
                foreach (var (n, t) in answer.Texts) translations[n] = t;
            else if (answer.ServiceFailed) Fail(batch, answer.Why);
            else
                // A batch the model answered wrongly twice goes one segment at a time, each tried twice.
                foreach (var unit in batch)
                {
                    SourceUnit[] one = [unit];
                    var single = await Ask(one).ConfigureAwait(false);
                    if (single.Texts is null && !single.ServiceFailed) single = await Ask(one).ConfigureAwait(false);
                    if (single.Texts is not null) translations[unit.Number] = single.Texts[unit.Number];
                    else Fail(one, single.Why);
                }
            progress(batch.Length);
        }

        var name = FileName(number, condition.Name);
        TmxWriter.Write(Path.Combine(folder, name), run.SourceLocale, run.TargetLocale, run.Units, translations, "vocabulaLab", LabVersion);
        return (new RunFile(number, condition.Name, name, translations.Count, failures.Count, requests, input, output,
            Math.Round((DateTime.UtcNow - started).TotalSeconds, 1), models, fingerprints.ToList(), stops.ToList(), failures) { SentAgain = again }, translations);
    }

    private static void Save(RunRecord record, string folder) =>
        File.WriteAllText(Path.Combine(folder, RecordName), JsonSerializer.Serialize(record, Json), new UTF8Encoding(false));

    /// <summary>A file's SHA-256 in hex, read while others may have it open (vocabula with the termbase).</summary>
    internal static string Sha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
