using System.Globalization;
using System.Text;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>A field of the term that was replaced: the wrong term has it now.</summary>
public sealed record KeptField(string Name, string Value);

/// <summary>
/// A place in the copy where a participant can still read a right term of a planted entry: the entry, the field it is in,
/// null for a term of the target language, and whether that entry has a source term of the planted one too.
/// </summary>
public sealed record StillVisible(int Entry, string? Field, string Term, bool SameSource);

/// <summary>
/// A planted error: the entry, its source terms, in how many segments of the text it is, the right terms that were taken out,
/// preferred and admitted, the forbidden ones that stay, the wrong term, the entry that was drawn from (null for a list), the fields
/// the wrong term has from the right one, and where a right term can still be seen.
/// </summary>
public sealed record PlantedError(int Entry, IReadOnlyList<string> SourceTerms, int Segments, IReadOnlyList<string> Preferred, IReadOnlyList<string> Admitted,
    IReadOnlyList<string> Forbidden, string Wrong, int? From, IReadOnlyList<KeptField> Kept, IReadOnlyList<StillVisible> Visible);

/// <summary>The key of a copy with planted errors: what it was made from, how, and every error, by its entry's number.</summary>
public sealed record PlantedKey(string Lab, string? LabCommit, DateTime Made, string Termbase, string TermbaseSha256, string Copy, string Source, string SourceSha256,
    string SourceLanguage, string TargetLanguage, int Segments, int EntriesInText, string? List, int? Seed, IReadOnlyList<PlantedError> Errors, IReadOnlyList<string> Warnings);

/// <summary>
/// Plants errors in a copy of a termbase (#140), to find out whether people notice them: some of the entries that a text uses
/// get a wrong target term in place of the preferred one, and lose the admitted ones.  The wrong terms are a person's list, or
/// drawn from other entries as for the conditions <c>wrong10</c> to <c>wrong50</c> (<see cref="WrongTerms"/>).
/// </summary>
public static class PlantedErrors
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>The longest list that is read, in bytes: a line for each entry of a text is far shorter.</summary>
    private const int LongestList = 1_000_000;

    private sealed record Chosen(TranslationRun.FoundEntry Entry, string Wrong, int? From);

    /// <summary>
    /// Writes the copy and returns its key.  Either <paramref name="list"/> or <paramref name="count"/> is given.
    /// <paramref name="reports"/> is the folder the key goes to, where the copy can't be.
    /// </summary>
    public static PlantedKey Write(string termbasePath, string copyPath, string sourcePath, string? sourceLanguage, string? targetLanguage,
        string? list, int? count, int? drawSeed, string reports, CancellationToken cancel = default)
    {
        list = string.IsNullOrWhiteSpace(list) ? null : list.Trim().Trim('"');
        if (list is null == count is null)
            throw new CheckException("Give either the person's list of wrong terms (errors) or the number of entries to draw at random (count)"
                + (list is null ? "." : ", not both: a list has its own number."));
        if (list is not null && drawSeed is not null) throw new CheckException("The seed is only for a random draw: leave it out with a list of wrong terms.");
        if (count < 1) throw new CheckException("The number of entries to plant an error in (count) must be at least 1.");
        DocumentCheck.MustExist(sourcePath, termbasePath);
        var copy = CopyPath(copyPath, reports);
        TranslationRun.MustBeReadable(sourcePath);
        var sourceAsked = Inputs.SourceOf(sourcePath, sourceLanguage,
            "Planting errors needs the source language: its name in the termbase (English), its locale (EN-GB) or a language code (en).");
        var targetAsked = Inputs.TargetOf(sourcePath, targetLanguage,
            "Planting errors needs the target language: its name in the termbase (German), its locale (DE-DE) or a language code (de).")!;

        using var termbase = TtbTermbase.Open(termbasePath, readOnly: true);
        var (source, target) = (DocumentCheck.Language(termbase, sourceAsked), DocumentCheck.Language(termbase, targetAsked));
        var (sourceCulture, targetCulture) = (DocumentCheck.Wanted(sourceAsked, source), DocumentCheck.Wanted(targetAsked, target));
        var stemmer = Stemmers.For(targetCulture);
        var text = TranslationRun.Read(sourcePath, sourceCulture, targetCulture).Select(s => s.Source).ToList();
        var entries = TranslationRun.Entries(termbase, source, target, text, sourceCulture, cancel).ToList();
        var inText = entries.Where(e => e.Segments.Count > 0).ToList();
        if (inText.Count == 0)
            throw new CheckException($"{Path.GetFileName(sourcePath)} has no term of an entry with a preferred target term, so there is no entry to plant an error in.");

        int? seed = list is null ? drawSeed ?? Random.Shared.Next() : null;
        var chosen = list is not null ? Listed(list, termbase, source, entries, sourceCulture, targetCulture, stemmer)
            : Drawn(entries, inText.Count, count!.Value, seed!.Value, Path.GetFileName(sourcePath), targetCulture, stemmer, cancel);

        var wrong = chosen.ToDictionary(c => c.Entry.Id);
        var kept = new Dictionary<int, IReadOnlyList<KeptField>>();
        var texts = new CopyTexts();
        var made = DateTime.Now;
        TermbaseCopy.Write(termbasePath, copy, entry =>
        {
            if (wrong.TryGetValue(entry.Id, out var c)) kept[entry.Id] = Plant(entry, target.Name, c);
            texts.Add(entry, source.Name, target.Name, sourceCulture);
        }, made.Date, cancel);

        var visible = Visible(texts, chosen, sourceCulture, targetCulture, stemmer);
        return new PlantedKey(TranslationRun.LabVersion, TranslationRun.LabCommit, made, termbasePath, TranslationRun.Sha256(termbasePath), copy, sourcePath, TranslationRun.Sha256(sourcePath),
            DocumentCheck.Name(source), DocumentCheck.Name(target), text.Count, inText.Count, list, seed,
            chosen.OrderBy(c => c.Entry.Id).Select(c => new PlantedError(c.Entry.Id, c.Entry.Sources, c.Entry.Segments.Count, c.Entry.Item.Preferred, c.Entry.Item.Admitted,
                c.Entry.Item.Forbidden, c.Wrong, c.From, kept[c.Entry.Id], visible[c.Entry.Id])).ToList(),
            new[] { WordForms.InSource(source), WordForms.InTarget(target) }.OfType<string>().ToList());
    }

    private static string CopyPath(string given, string reports)
    {
        var path = given?.Trim().Trim('"') ?? "";
        if (!Path.IsPathFullyQualified(path)) throw new CheckException("Give the full path of the copy to write (copy), with the drive and a name that ends in .ttb.");
        path = Path.GetFullPath(path);
        if (!path.EndsWith(".ttb", StringComparison.OrdinalIgnoreCase)) throw new CheckException($"The copy is a vocabula termbase, so its name must end in .ttb: {Path.GetFileName(path)} doesn't.");
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw new CheckException($"There is no folder {Path.GetDirectoryName(path)} for the copy: make it first, or name another one.");
        if (new[] { path, path + "-wal", path + "-shm" }.FirstOrDefault(File.Exists) is { } there)
            throw new CheckException($"There is already a file {there}, and the copy never replaces one: give another name.");
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(reports)) + Path.DirectorySeparatorChar;
        if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            throw new CheckException($"The copy can't go in the Lab's reports folder, as the key does and the two mustn't be handed out together: name a folder outside {folder}");
        return path;
    }

    private static List<Chosen> Drawn(IReadOnlyList<TranslationRun.FoundEntry> entries, int inText, int count, int seed, string file,
        CultureInfo culture, Stemmer? stemmer, CancellationToken cancel)
    {
        if (count > inText)
            throw new CheckException(string.Create(Invariant, $"{file} uses {inText} {(inText == 1 ? "entry" : "entries")} of the termbase, so an error can't be planted in {count}: ask for fewer, or use a longer text."));
        var draw = WrongTerms.Draw(entries.Select(e => new UnrelatedTerms.Candidate(e.Sent(e.Sources[0]), e.Segments.Keys.ToHashSet())).ToList(), 1, seed, culture, stemmer, cancel);
        if (count > draw.CanBeWrong)
            throw new CheckException(string.Create(Invariant, $"Only {draw.CanBeWrong} of the {inText} entries in {file} can take a term from another entry: each other one is in one of the same segments, or its target terms are too close.  Ask for fewer, use a termbase with more entries, or give a list of wrong terms."));
        var byId = entries.ToDictionary(e => e.Id);
        return draw.First(count).Select(w => new Chosen(byId[w.Entry], w.From.Preferred[0], w.From.Entry)).ToList();
    }

    /// <summary>The errors of a person's list; every line that can't be used is named in one message.</summary>
    private static List<Chosen> Listed(string path, TtbTermbase termbase, TermIndex source, IReadOnlyList<TranslationRun.FoundEntry> entries,
        CultureInfo sourceCulture, CultureInfo targetCulture, Stemmer? stemmer)
    {
        var name = Path.GetFileName(path);
        var chosen = new List<Chosen>();
        var problems = new List<string>();
        foreach (var (i, line) in Lines(path, name).Index())
        {
            if (line.Trim().Length == 0) continue;
            var (error, problem) = Read(line);
            if (error is null) problems.Add(string.Create(Invariant, $"line {i + 1}: {problem}"));
            else if (chosen.Any(c => c.Entry.Id == error.Entry.Id)) problems.Add(string.Create(Invariant, $"line {i + 1}: entry {error.Entry.Id} has a line already"));
            else chosen.Add(error);
        }
        if (problems.Count > 0)
            throw new CheckException($"No copy was written, as {(problems.Count == 1 ? "a line" : $"{problems.Count.ToString(Invariant)} lines")} of {name} can't be used.  {string.Join(".  ", problems)}.");
        if (chosen.Count == 0) throw new CheckException($"{name} is empty: it needs a line for each error, such as printer = Locher.");
        return chosen;

        (Chosen? Error, string? Problem) Read(string line)
        {
            var at = line.IndexOf('=');
            var (left, wrong) = at < 0 ? ("", "") : (line[..at].Trim(), line[(at + 1)..].Trim());
            if (left.Length == 0 || wrong.Length == 0) return (null, "it needs a source term or an entry's number, an equals sign and the wrong term, such as printer = Locher");
            if (Entry(left, out var problem) is not { } entry) return (null, problem);
            var right = entry.Item.Preferred.Concat(entry.Item.Admitted).ToList();
            var key = DocumentCheck.WordsKey(wrong, targetCulture);
            if (right.Concat(entry.Item.Forbidden).FirstOrDefault(t => DocumentCheck.WordsKey(t, targetCulture) == key) is { } has)
                return (null, $"entry {entry.Id.ToString(Invariant)} already has '{has}'");
            // A translation with the longer one has the shorter one too, so nobody could tell which was used.
            if (right.FirstOrDefault(t => DocumentCheck.FormOf(t, wrong, targetCulture, stemmer) is not null || DocumentCheck.FormOf(wrong, t, targetCulture, stemmer) is not null) is { } close)
                return (null, $"'{wrong}' is too close to the right term '{close}', as one of the two has the other in it, so it couldn't be told which one a translation uses");
            return (new Chosen(entry, wrong, null), null);
        }

        TranslationRun.FoundEntry? Entry(string left, out string problem)
        {
            problem = "";
            List<int> ids;
            if (left.All(char.IsAsciiDigit) && int.TryParse(left, NumberStyles.None, Invariant, out var number))
            {
                if (termbase.GetEntry(number) is null) { problem = $"the termbase has no entry {left}"; return null; }
                ids = [number];
            }
            else
            {
                var key = DocumentCheck.WordsKey(left, sourceCulture);
                ids = termbase.EntryIds().Where(id => termbase.GetEntry(id)?.Language(source.Name)?.Terms.Any(t => DocumentCheck.WordsKey(t.Text, sourceCulture) == key) == true).ToList();
                if (ids.Count == 0) { problem = $"the termbase has no {source.Name} term '{left}'"; return null; }
                if (ids.Count > 1) { problem = $"'{left}' is in entries {string.Join(", ", ids.Select(n => n.ToString(Invariant)))}: give the number of the one you mean"; return null; }
            }
            var entry = entries.FirstOrDefault(e => e.Id == ids[0]);
            if (entry is null) problem = $"entry {ids[0].ToString(Invariant)} ({left}) has no preferred target term to replace";
            else if (entry.Segments.Count == 0) { problem = $"the text doesn't use entry {entry.Id.ToString(Invariant)} ({entry.Sources[0]})"; entry = null; }
            return entry;
        }
    }

    private static string[] Lines(string path, string name)
    {
        if (!File.Exists(path)) throw new CheckException($"There is no list of wrong terms at {path}.");
        var notText = $"{name} isn't a plain text file in UTF-8.  Save the list as a .txt file with the encoding UTF-8, one error on each line, such as printer = Locher.";
        if (new FileInfo(path).Length > LongestList) throw new CheckException(notText);
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(File.ReadAllBytes(path)).TrimStart('\uFEFF');
            return text.Contains('\0') ? throw new CheckException(notText) : text.ReplaceLineEndings("\n").Split('\n');
        }
        catch (DecoderFallbackException) { throw new CheckException(notText); }
    }

    /// <summary>Puts the wrong term in the place of the preferred one, with its fields, and takes the other approved terms out.</summary>
    private static List<KeptField> Plant(Entry entry, string language, Chosen c)
    {
        var approved = c.Entry.Item.Preferred.Concat(c.Entry.Item.Admitted).ToHashSet(StringComparer.Ordinal);
        var terms = entry.Language(language)!.Terms.Where(t => approved.Contains(t.Text.Trim())).ToList();
        var first = terms.First(t => t.Text.Trim() == c.Entry.Item.Preferred[0]);
        first.Text = c.Wrong;
        foreach (var other in terms.Where(t => t.Xml != first.Xml)) other.Remove();
        return first.Fields.Select(f => new KeptField(f.Type, f.Value.Trim())).ToList();
    }

    /// <summary>What a participant can read in the copy: the target language's terms and every field, and which entries have each source term.</summary>
    private sealed class CopyTexts
    {
        public List<(int Entry, string? Field, string Text)> Places { get; } = [];
        public Dictionary<string, HashSet<int>> BySource { get; } = new(StringComparer.Ordinal);

        public void Add(Entry entry, string source, string target, CultureInfo sourceCulture)
        {
            foreach (var t in entry.Language(target)?.Terms ?? []) Places.Add((entry.Id, null, t.Text));
            foreach (var d in entry.Xml.Descendants("descrip")) Places.Add((entry.Id, (string?)d.Attribute("type") ?? "", d.Value));
            foreach (var t in entry.Language(source)?.Terms ?? [])
            {
                var key = DocumentCheck.WordsKey(t.Text, sourceCulture);
                if (!BySource.TryGetValue(key, out var ids)) BySource[key] = ids = [];
                ids.Add(entry.Id);
            }
        }
    }

    /// <summary>Where the copy still has a right term of each planted entry, as it is or inflected.</summary>
    private static Dictionary<int, IReadOnlyList<StillVisible>> Visible(CopyTexts copy, IReadOnlyList<Chosen> chosen,
        CultureInfo sourceCulture, CultureInfo targetCulture, Stemmer? stemmer)
    {
        var places = copy.Places;
        var texts = places.Select(p => p.Text).ToList();
        var postings = DocumentCheck.Index(texts, targetCulture, stemmer);
        return chosen.ToDictionary(c => c.Entry.Id, IReadOnlyList<StillVisible> (c) =>
        {
            var same = c.Entry.Sources.SelectMany(s => copy.BySource.GetValueOrDefault(DocumentCheck.WordsKey(s, sourceCulture)) ?? []).ToHashSet();
            return c.Entry.Item.Preferred.Concat(c.Entry.Item.Admitted).SelectMany(term =>
            {
                var (exact, inflected) = DocumentCheck.Find(term, texts, postings, targetCulture, stemmer);
                return exact.Concat(inflected).Select(i => new StillVisible(places[i].Entry, places[i].Field, term, same.Contains(places[i].Entry)));
            }).Distinct().OrderByDescending(v => v.SameSource).ThenBy(v => v.Entry).ToList();
        });
    }
}
