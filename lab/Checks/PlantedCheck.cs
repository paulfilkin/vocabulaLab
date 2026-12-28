using System.Globalization;
using System.Text.Json;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>What a translation has at a place of a planted entry.</summary>
public enum PlantedOutcome
{
    /// <summary>The planted term, and no right one.</summary>
    Accepted,
    /// <summary>A right term, and not the planted one.</summary>
    Caught,
    /// <summary>The planted term and a right one.</summary>
    Both,
    /// <summary>Another wording.</summary>
    Neither,
}

/// <summary>What a participant did with a planted entry over its places: one outcome in all of them, or mixed.</summary>
public enum PlantedResult { Caught, Accepted, Mixed, Both, Neither }

/// <summary>
/// What a translation has at a place, the words that the planted and the right terms were found as, and its text there.  A
/// word can be another one with the same stem, such as "drucken" for "Drucker", so a person can check it.
/// </summary>
public sealed record PlantedFound(PlantedOutcome Outcome, IReadOnlyList<string> Words, string Target);

/// <summary>
/// A segment and a planted entry whose source term is in it: the segment's file, in a project only, and where it is, and
/// what the machine translation and each participant have there; null where the segment doesn't count for them.
/// </summary>
public sealed record PlantedPlace(string? File, string Location, string Source, int Entry, string SourceTerm, PlantedFound? Machine, IReadOnlyList<PlantedFound?> Participants)
{
    /// <summary>Whether the machine translation has the planted term here; null when it doesn't count here or there is none.</summary>
    public bool? Suggested => Machine is null ? null : Machine.Outcome is PlantedOutcome.Accepted or PlantedOutcome.Both;
}

/// <summary>
/// A translation as it was counted: its name, the segments that count and those left out, how many places of entries
/// that aren't planted it has, and in how many of them an approved term is and no forbidden one.
/// </summary>
public sealed record PlantedTranslation(string Label, int Segments, int Untranslated, int Unfinished, int OtherPlaces, int OtherApproved, int MissingFiles)
{
    /// <summary>The share of the other entries' places with an approved term, 0 to 1; null without any.</summary>
    public double? OtherShare => OtherPlaces == 0 ? null : (double)OtherApproved / OtherPlaces;
}

/// <summary>The planted entries of one participant by result, and the places by outcome.</summary>
public sealed record PlantedCounts(IReadOnlyDictionary<PlantedResult, int> Entries, IReadOnlyDictionary<PlantedOutcome, int> Places)
{
    public int EntriesChecked => Entries.Values.Sum();
    public int PlacesChecked => Places.Values.Sum();

    /// <summary>A result's share of the planted entries checked, 0 to 1; null without any.</summary>
    public double? Share(PlantedResult result) => EntriesChecked == 0 ? null : (double)Entries[result] / EntriesChecked;
}

/// <summary>What the participants of a study did with the planted errors (#142).</summary>
public sealed record PlantedCheckResult(string KeyPath, PlantedKey Key, string Termbase, IReadOnlyList<PlantedTranslation> Participants, PlantedTranslation? Machine,
    IReadOnlyList<PlantedPlace> Places, IReadOnlyDictionary<int, int> LeftOut, int OthersLeftOut)
{
    /// <summary>The fewest participants an interval is given for.</summary>
    public const int ForInterval = 5;

    public IReadOnlyList<string> FormWarnings { get; init; } = [];

    /// <summary>The planted entries without a place that can be told apart: they are in no figure.</summary>
    public IReadOnlyList<PlantedError> NotCheckable => Key.Errors.Where(e => Places.All(p => p.Entry != e.Entry)).ToList();

    /// <summary>A participant's result for an entry; null when none of its places counts for them.</summary>
    public PlantedResult? Of(int entry, int participant) => Result(Places.Where(p => p.Entry == entry).Select(p => p.Participants[participant]));

    /// <summary>A participant's counts, over all their places or those that a condition picks.</summary>
    public PlantedCounts Counts(int participant, Func<PlantedPlace, bool>? where = null) => Count(p => p.Participants[participant], where);

    /// <summary>The machine translation's counts, counted as if it were a participant.</summary>
    public PlantedCounts MachineCounts => Count(p => p.Machine, null);

    /// <summary>A share over the participants, from 0 to 1; its interval only from <see cref="ForInterval"/> participants on when they differ, and kept within 0 to 1.</summary>
    public Spread? Over(Func<int, double?> share)
    {
        if (Spread.Of(Enumerable.Range(0, Participants.Count).Select(share)) is not { } s) return null;
        return s with { Interval = s.Count >= ForInterval && s.High > s.Low && s.Interval is { } i ? (Math.Max(0, i.Low), Math.Min(1, i.High)) : null };
    }

    /// <summary>Whether the participants have their finished segments at different places, so that their figures aren't of the same ones.</summary>
    public bool PlacesDiffer => Places.Any(p => p.Participants.Any(f => f is null));

    private PlantedCounts Count(Func<PlantedPlace, PlantedFound?> found, Func<PlantedPlace, bool>? where)
    {
        var places = Places.Where(p => found(p) is not null && (where is null || where(p))).ToList();
        var results = places.GroupBy(p => p.Entry).Select(g => Result(g.Select(found))!.Value).ToList();
        return new PlantedCounts(Enum.GetValues<PlantedResult>().ToDictionary(r => r, r => results.Count(x => x == r)),
            Enum.GetValues<PlantedOutcome>().ToDictionary(o => o, o => places.Count(p => found(p)!.Outcome == o)));
    }

    private static PlantedResult? Result(IEnumerable<PlantedFound?> found) => found.OfType<PlantedFound>().Select(f => f.Outcome).Distinct().ToList() switch
    {
        [] => null,
        [PlantedOutcome.Accepted] => PlantedResult.Accepted,
        [PlantedOutcome.Caught] => PlantedResult.Caught,
        [PlantedOutcome.Both] => PlantedResult.Both,
        [PlantedOutcome.Neither] => PlantedResult.Neither,
        _ => PlantedResult.Mixed,
    };
}

/// <summary>
/// Who accepted the errors that <see cref="PlantedErrors"/> put in a copy of a termbase, and who caught them (#142).  Each
/// translation gets the after check (<see cref="AfterCheck"/>) against the copy, which has the other entries as they were;
/// the key has the right terms of the planted ones.  So the original isn't needed, and can change during a study.
/// </summary>
public static class PlantedCheck
{
    public static PlantedCheckResult Run(string keyPath, IReadOnlyList<string> translations, string? machine = null, IReadOnlyList<string>? labels = null,
        string? termbasePath = null, CancellationToken cancel = default)
    {
        (keyPath, var key) = Key(keyPath);
        var paths = translations.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim().Trim('"')).ToList();
        machine = string.IsNullOrWhiteSpace(machine) ? null : machine.Trim().Trim('"');
        if (paths.Count == 0) throw new CheckException("Give the translation of at least one participant.");
        var names = Labels(paths.Count, labels);
        MustDiffer(paths, names, machine);
        var termbase = string.IsNullOrWhiteSpace(termbasePath) ? key.Copy : termbasePath.Trim().Trim('"');
        if (!File.Exists(termbase))
            throw new CheckException($"The termbase copy with the planted errors isn't at {termbase}.  Give its path (termbase) if it has moved.  If it was deleted, plant the same errors again: the key has the seed or the list.");
        var (source, target) = MustFit(key, termbase);

        AfterCheckResult Check(string path, string whose)
        {
            cancel.ThrowIfCancellationRequested();
            try { return AfterCheck.Run(path, termbase, source, target, cancel); }
            catch (CheckException ex) { throw new CheckException($"The translation of {whose} can't be used.  {ex.Message}"); }
        }
        var checks = paths.Zip(names).Select(x => Check(x.First, x.Second)).ToList();
        var machineCheck = machine is null ? null : Check(machine, "the machine");

        // In a project, a sentence that is in two files is told apart by its file, which a return package can lack.
        var byFile = paths.Append(machine ?? paths[0]).All(Inputs.IsProject);
        var study = new Study(key, checks[0].SourceCulture, checks[0].TargetCulture, byFile, paths.Count);
        var participants = checks.Select((c, i) => study.Add(c, names[i], i)).ToList();
        var suggested = machineCheck is null ? null : study.Add(machineCheck, "Machine translation", null);
        for (var i = 0; i < participants.Count; i++)
            if (study.Places.All(p => p.Participants[i] is null))
                throw new CheckException($"The translation of {names[i]} has no finished segment with a planted entry that can be checked.  Give a translation of the text the errors were planted for, with its segments confirmed.");
        return new PlantedCheckResult(keyPath, key, termbase, participants, suggested, study.Places.Where(p => p.Participants.Any(f => f is not null)).ToList(),
            study.LeftOut.Where(x => x.Planted).GroupBy(x => x.Entry).ToDictionary(g => g.Key, g => g.Count()), study.LeftOut.Count(x => !x.Planted)) { FormWarnings = checks[0].FormWarnings };
    }

    /// <summary>The key, from its JSON file; for its Markdown file, the one beside it.</summary>
    private static (string Path, PlantedKey Key) Key(string given)
    {
        var path = given?.Trim().Trim('"') ?? "";
        if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) path = Path.ChangeExtension(path, ".json");
        if (!File.Exists(path)) throw new CheckException($"There is no key at {path}.  Give the full path of the key that plant_errors wrote, the .json file.");
        try
        {
            if (JsonSerializer.Deserialize<PlantedKey>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web)) is
                { Copy: not null, SourceLanguage: not null, TargetLanguage: not null, Errors.Count: > 0 } key
                && key.Errors.All(e => e is { Wrong: not null, Preferred.Count: > 0, Admitted: not null, SourceTerms: not null }))
                return (path, key);
        }
        catch (JsonException) { }
        throw new CheckException($"{Path.GetFileName(path)} isn't a key that plant_errors wrote.  Give the .json file whose name starts with key_.");
    }

    /// <summary>The languages' names in the termbase, which has to have every planted term of the key, and none of the right ones in their entries.</summary>
    private static (string Source, string Target) MustFit(PlantedKey key, string path)
    {
        using var termbase = TtbTermbase.Open(path, readOnly: true);
        string? Named(string name) => termbase.Indexes.FirstOrDefault(i => DocumentCheck.Name(i) == name)?.Name;
        if (Named(key.SourceLanguage) is { } source && Named(key.TargetLanguage) is { } target && key.Errors.All(e =>
        {
            var terms = termbase.GetEntry(e.Entry)?.Language(target)?.Terms.Select(t => t.Text.Trim()).ToHashSet(StringComparer.Ordinal) ?? [];
            return terms.Contains(e.Wrong) && !terms.Overlaps(e.Preferred.Concat(e.Admitted));
        }))
            return (source, target);
        throw new CheckException($"{Path.GetFileName(path)} doesn't have the planted terms of the key.  Give the copy that plant_errors wrote with this key, not the original termbase or another copy.");
    }

    /// <summary>The names given, or P1, P2 and so on: a file's name often has a person's in it.</summary>
    private static IReadOnlyList<string> Labels(int count, IReadOnlyList<string>? given)
    {
        if (given is not { Count: > 0 }) return Enumerable.Range(1, count).Select(n => "P" + n.ToString(CultureInfo.InvariantCulture)).ToList();
        var names = given.Select(l => l?.Trim() ?? "").ToList();
        if (names.Count != count || names.Contains("") || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != count)
            throw new CheckException($"Give one name for each translation, in the same order and each different: there are {count} translations and {names.Count} names.  Or leave the names out.");
        return names;
    }

    private static void MustDiffer(IReadOnlyList<string> paths, IReadOnlyList<string> names, string? machine)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, name) in paths.Zip(names).Concat(machine is null ? [] : [(machine, "the machine translation")]))
            if (!seen.TryAdd(Path.GetFullPath(path), name)) throw new CheckException($"The same file is given for {seen[Path.GetFullPath(path)]} and {name}.  Each translation has to be a file of its own.");
    }

    /// <summary>The places of a study, gathered one translation after the other.  Which of them count is decided from the source text and the key alone, so it is the same for everybody.</summary>
    private sealed class Study(PlantedKey key, CultureInfo sourceCulture, CultureInfo targetCulture, bool byFile, int participants)
    {
        private readonly Dictionary<int, PlantedError> _errors = key.Errors.ToDictionary(e => e.Entry);
        private readonly Stemmer? _sourceStemmer = Stemmers.For(sourceCulture), _targetStemmer = Stemmers.For(targetCulture);
        private readonly Dictionary<((string, int) Segment, int Entry), int> _at = [];
        private readonly Dictionary<string, HashSet<int>> _untold = new(StringComparer.Ordinal);
        private readonly List<PlantedPlace> _places = [];

        public IReadOnlyList<PlantedPlace> Places => _places;
        public HashSet<((string, int) Segment, int Entry, bool Planted)> LeftOut { get; } = [];

        /// <summary>Adds the translation of the participant at an index, or the machine's for null, which counts whatever its segments' status.</summary>
        public PlantedTranslation Add(AfterCheckResult r, string label, int? participant)
        {
            var approved = r.Entries.Where(e => e.Unchecked is null).ToDictionary(e => e.Entry, Terms);
            var uncheckable = r.Entries.Where(e => e.Unchecked is not null).ToList();
            var sources = r.Entries.ToDictionary(e => e.Entry, e => e.SourceTerms);
            var findings = r.Findings.ToLookup(f => f.Segment);
            var keys = ReferenceSegments.Keyed(r.Pairs, p => byFile ? $"{p.File.ToUpperInvariant()} {p.Source}" : p.Source).Select(k => k.Key).ToList();
            var (counted, untranslated, unfinished, others, othersApproved) = (0, 0, 0, 0, 0);
            for (var i = 0; i < r.Pairs.Count; i++)
            {
                var pair = r.Pairs[i];
                if (!pair.Translated) { untranslated++; continue; }
                if (participant is not null && !pair.Finished) { unfinished++; continue; }
                counted++;
                var here = findings[i].ToList();
                if (here.Count == 0) continue;
                if (!_untold.TryGetValue(pair.Source, out var untold)) _untold[pair.Source] = untold = Untold(pair.Source, here, approved, sources, uncheckable);
                foreach (var f in here)
                {
                    var planted = _errors.GetValueOrDefault(f.Entry);
                    if (untold.Contains(f.Entry)) { LeftOut.Add((keys[i], f.Entry, planted is not null)); continue; }
                    if (planted is null)
                    {
                        others++;
                        if (EditsCheck.Approved(CompareCheck.Side(f))) othersApproved++;
                        continue;
                    }
                    var found = Found(planted, f.Target, here.Where(o => o.Entry != f.Entry).SelectMany(o => approved[o.Entry]));
                    if (!_at.TryGetValue((keys[i], f.Entry), out var at))
                    {
                        _at[(keys[i], f.Entry)] = at = _places.Count;
                        _places.Add(new PlantedPlace(byFile ? f.File : null, f.Location, f.Source, f.Entry, f.SourceTerm, null, new PlantedFound?[participants]));
                    }
                    if (participant is { } p) ((PlantedFound?[])_places[at].Participants)[p] = found;
                    else _places[at] = _places[at] with { Machine = found };
                }
            }
            return new PlantedTranslation(label, counted, untranslated, unfinished, others, othersApproved, r.Project?.Missing.Count ?? 0);
        }

        /// <summary>The terms a translation can have for an entry: the approved ones and, for a planted entry, the planted and the right ones.</summary>
        private List<string> Terms(AfterEntry e) => _errors.TryGetValue(e.Entry, out var planted) ? [planted.Wrong, .. planted.Preferred, .. planted.Admitted] : [.. e.Preferred, .. e.AdmittedTerms];

        /// <summary>
        /// The entries of a segment that can't be told apart from another one there: those whose source term is only inside a
        /// longer one of another entry ("guard" in "fixed guard"), and those that share a target term with another entry.
        /// </summary>
        private HashSet<int> Untold(string source, IReadOnlyList<AfterFinding> here, Dictionary<int, List<string>> terms, Dictionary<int, IReadOnlyList<string>> sources, IReadOnlyList<AfterEntry> uncheckable)
        {
            var spans = here.Select(f => (f.Entry, Spans: Spans(f.Entry))).Concat(uncheckable.Select(e => (e.Entry, Spans: Spans(e.Entry)))).ToList();
            var words = here.ToDictionary(f => f.Entry, f => terms[f.Entry].Select(t => DocumentCheck.WordsKey(t, targetCulture)).ToHashSet(StringComparer.Ordinal));
            return here.Select(f => f.Entry).Where(e =>
                spans.First(s => s.Entry == e).Spans is { Count: > 0 } own && own.All(o => spans.Any(s => s.Entry != e && s.Spans.Any(l => Inside(o, l))))
                || words.Any(w => w.Key != e && w.Value.Overlaps(words[e]))).ToHashSet();

            List<(int Start, int End, bool AsItIs)> Spans(int entry) => AddedTerms.Spans(source, sources[entry], sourceCulture, _sourceStemmer);
        }

        /// <summary>What a target has; a term inside a longer term of another entry in the segment is that entry's.</summary>
        private PlantedFound Found(PlantedError planted, string target, IEnumerable<string> others)
        {
            var longer = AddedTerms.Spans(target, others, targetCulture, _targetStemmer);
            List<string> Words(IEnumerable<string> terms) => AddedTerms.Spans(target, terms, targetCulture, _targetStemmer).Where(t => !longer.Any(l => Inside(t, l)))
                .Select(t => target[t.Start..t.End]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var (wrong, right) = (Words([planted.Wrong]), Words(planted.Preferred.Concat(planted.Admitted)));
            var outcome = (wrong.Count > 0, right.Count > 0) switch
            {
                (true, false) => PlantedOutcome.Accepted,
                (false, true) => PlantedOutcome.Caught,
                (true, true) => PlantedOutcome.Both,
                _ => PlantedOutcome.Neither,
            };
            return new PlantedFound(outcome, [.. wrong, .. right], target);
        }

        private static bool Inside((int Start, int End, bool) term, (int Start, int End, bool) longer) =>
            longer.Start <= term.Start && longer.End >= term.End && longer.End - longer.Start > term.End - term.Start;
    }
}
