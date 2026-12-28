namespace VocabulaLab.Checks;

/// <summary>
/// What became of a term from the machine translation to an edited version.  A side is approved when it has a preferred or
/// an admitted term, as it is or inflected, and no forbidden one.
/// </summary>
public enum EditOutcome
{
    /// <summary>Approved on both sides, with the same term.</summary>
    Kept,
    /// <summary>Approved in the machine translation only.</summary>
    MadeWorse,
    /// <summary>Approved on both sides, with another term.</summary>
    ChangedWithoutNeed,
    /// <summary>Approved in the edited version only.</summary>
    Corrected,
    /// <summary>Approved on neither side.</summary>
    NotCorrected,
}

/// <summary>A place in one edited version: the outcome, what the version has there, and whether the whole segment is as the machine left it.</summary>
public sealed record EditedPlace(EditOutcome Outcome, CompareSide Edited, bool Untouched);

/// <summary>
/// A segment and an entry whose source term is in it: where it is in the machine translation, what that has, what each
/// edited version has (null where the segment isn't counted for the version), and what the reference has (null without one,
/// or where the segment isn't translated in it).
/// </summary>
public sealed record EditPlace(int Segment, string File, string Location, string Source, int Entry, string SourceTerm,
    CompareSide Machine, IReadOnlyList<EditedPlace?> Versions, CompareSide? Reference)
{
    /// <summary>Whether a version did anything but keep the term.</summary>
    public bool NotKept => Versions.Any(v => v is not null && v.Outcome != EditOutcome.Kept);
}

/// <summary>How often an outcome occurs, in how many of those places the reference has the segment, and in how many of these it is approved.</summary>
public sealed record OutcomeCount(int Places, int InReference, int ReferenceApproved);

/// <summary>The outcomes over some places of one version.</summary>
public sealed record EditCounts(IReadOnlyDictionary<EditOutcome, OutcomeCount> Outcomes, int ToPreferred, int FromPreferred, int Untouched)
{
    public int Of(EditOutcome outcome) => Outcomes[outcome].Places;

    /// <summary>The places where the machine translation is approved, and those where it isn't: what the shares are of.</summary>
    public int MachineApproved => Of(EditOutcome.Kept) + Of(EditOutcome.MadeWorse) + Of(EditOutcome.ChangedWithoutNeed);
    public int MachineNotApproved => Of(EditOutcome.Corrected) + Of(EditOutcome.NotCorrected);
    public int Places => MachineApproved + MachineNotApproved;

    /// <summary>An outcome's share of the places of its group, 0 to 1; null when the group has none.</summary>
    public double? Share(EditOutcome outcome)
    {
        var group = outcome is EditOutcome.Corrected or EditOutcome.NotCorrected ? MachineNotApproved : MachineApproved;
        return group == 0 ? null : (double)Of(outcome) / group;
    }

    /// <summary>The counts of the version at an index, over the places where its segment counts.</summary>
    internal static EditCounts Of(IEnumerable<EditPlace> places, int version)
    {
        var counted = places.Where(p => p.Versions[version] is not null).Select(p => (Place: p, Edited: p.Versions[version]!)).ToList();
        // One approved term for another: from an admitted one to a preferred one, or the other way.
        int Changed(int from, int to) => counted.Count(x => x.Edited.Outcome == EditOutcome.ChangedWithoutNeed && x.Place.Machine.Rank == from && x.Edited.Edited.Rank == to);
        return new EditCounts(
            Enum.GetValues<EditOutcome>().ToDictionary(o => o, o =>
            {
                var of = counted.Where(x => x.Edited.Outcome == o).ToList();
                return new OutcomeCount(of.Count, of.Count(x => x.Place.Reference is not null), of.Count(x => x.Place.Reference is { } r && EditsCheck.Approved(r)));
            }),
            Changed(2, 3), Changed(3, 2), counted.Count(x => x.Edited is { Outcome: EditOutcome.NotCorrected, Untouched: true }));
    }
}

/// <summary>
/// An edited version: its name in the answer, its path, the segments counted (by their places in the machine translation),
/// those left out because the machine translation or the version has no translation, or because the version's isn't
/// finished (a draft or rejected in Studio), and those that only one of the two files has.
/// </summary>
public sealed record EditedVersion(string Label, string Path, IReadOnlyList<int> Counted, int NoMachine, int Untranslated, int Unfinished,
    IReadOnlyList<string> OnlyInMachine, IReadOnlyList<string> OnlyInEdited)
{
    /// <summary>The project's files that aren't on this computer; empty for a file.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];
}

/// <summary>An entry in the places counted: its source terms found and its target terms.</summary>
public sealed record EditEntry(int Entry, IReadOnlyList<string> SourceTerms, IReadOnlyList<string> Preferred, IReadOnlyList<string> Admitted, IReadOnlyList<string> Forbidden);

/// <summary>A machine translation and its edited versions checked against a termbase, place by place.</summary>
public sealed record EditsResult(string Machine, string Termbase, string SourceLanguage, string TargetLanguage, string? Reference,
    IReadOnlyList<EditedVersion> Versions, IReadOnlyList<EditPlace> Places, IReadOnlyList<EditEntry> Entries, IReadOnlyList<AfterEntry> Unchecked)
{
    /// <summary>The warnings for a language whose inflected terms can't be recognised (<see cref="WordForms"/>); empty when there are none.</summary>
    public IReadOnlyList<string> FormWarnings { get; init; } = [];

    /// <summary>The machine translation's files that aren't on this computer, when it is a project.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>The outcomes of the version at an index.</summary>
    public EditCounts Counts(int version) => EditCounts.Of(Places, version);

    /// <summary>The entries with their places, those with the most that weren't kept first, all the versions together.</summary>
    public IReadOnlyList<(EditEntry Entry, IReadOnlyList<EditPlace> Places)> ByEntry()
    {
        var places = Places.ToLookup(p => p.Entry);
        return Entries.Select(e => (Entry: e, Places: (IReadOnlyList<EditPlace>)places[e.Entry].ToList()))
            .OrderByDescending(x => x.Places.Sum(p => p.Versions.Count(v => v is not null && v.Outcome != EditOutcome.Kept)))
            .ThenByDescending(x => x.Places.Count).ThenBy(x => x.Entry.Entry).ToList();
    }

    /// <summary>The places counted for a version that have the preferred term: in the machine translation and in the version.</summary>
    public (int Machine, int Edited) WithPreferred(int version)
    {
        var counted = Places.Where(p => p.Versions[version] is not null).ToList();
        return (counted.Count(p => p.Machine.Rank == 3), counted.Count(p => p.Versions[version]!.Edited.Rank == 3));
    }

    /// <summary>Whether the versions are finished in different segments, so that their shares are of different places.</summary>
    public bool FinishedDiffers => Versions.Skip(1).Any(v => !v.Counted.SequenceEqual(Versions[0].Counted));
}

/// <summary>
/// What editors did with the terms of a machine translation (#136).  The machine translation, each edited version and the
/// reference get the after check (<see cref="AfterCheck"/>), the segments are paired by source text, a repeated one first
/// with first, and each place gets an <see cref="EditOutcome"/> for each version.  A return package can have some of the
/// project's files only, so where the files have the same names the segments are paired within each.
/// </summary>
public static class EditsCheck
{
    public static EditsResult Run(string machine, IReadOnlyList<string> edited, string termbasePath, string sourceLanguage, string? targetLanguage,
        IReadOnlyList<string>? labels = null, string? reference = null, CancellationToken cancel = default)
    {
        machine = machine.Trim();
        var paths = edited.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToList();
        reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        if (paths.Count == 0) throw new CheckException("Give at least one edited version of the machine translation.");
        MustDiffer(machine, paths, reference);
        var names = Labels(paths, labels);

        AfterCheckResult Check(string path, string what)
        {
            try { return AfterCheck.Run(path, termbasePath, sourceLanguage, targetLanguage, cancel); }
            catch (CheckException ex) { throw new CheckException($"{what} can't be used.  {ex.Message}"); }
        }

        var a = Check(machine, "The machine translation");
        var files = a.Pairs.Select(p => p.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool SameFiles(AfterCheckResult other) => other.Pairs.All(p => files.Contains(p.File));
        static string Text(SegmentPair p, bool byFile) => byFile ? $"{p.File.ToUpperInvariant()} {p.Source}" : p.Source;
        List<(string Text, int Occurrence)> Keys(AfterCheckResult r, bool byFile) => ReferenceSegments.Keyed(r.Pairs, p => Text(p, byFile)).Select(k => k.Key).ToList();
        var versions = new List<EditedVersion>();
        var found = new List<IReadOnlyDictionary<(int Segment, int Entry), EditedPlace>>();
        var machineAt = a.Findings.ToLookup(f => f.Segment);
        foreach (var (path, label) in paths.Zip(names))
        {
            var b = Check(path, $"The edited version '{label}'");
            var byFile = SameFiles(b);
            var (keys, editedKeys) = (Keys(a, byFile), Keys(b, byFile));
            var at = editedKeys.Select((k, i) => (Key: k, i)).ToDictionary(k => k.Key, k => k.i);
            var editedAt = b.Findings.ToLookup(f => f.Segment);
            var (counted, onlyInMachine) = (new List<int>(), new List<string>());
            var (noMachine, untranslated, unfinished) = (0, 0, 0);
            var places = new Dictionary<(int, int), EditedPlace>();
            for (var i = 0; i < a.Pairs.Count; i++)
            {
                if (!at.TryGetValue(keys[i], out var j)) { onlyInMachine.Add(Where(a, i)); continue; }
                if (!a.Pairs[i].Translated) { noMachine++; continue; }
                if (!b.Pairs[j].Translated) { untranslated++; continue; }
                if (!b.Pairs[j].Finished) { unfinished++; continue; }
                counted.Add(i);
                var here = editedAt[j].ToDictionary(f => f.Entry);
                var untouched = CometScores.Line(a.Pairs[i].Target!) == CometScores.Line(b.Pairs[j].Target!);
                foreach (var f in machineAt[i])
                    if (here.TryGetValue(f.Entry, out var e))
                    {
                        var (first, second) = (CompareCheck.Side(f), CompareCheck.Side(e));
                        places[(i, f.Entry)] = new EditedPlace(Outcome(first, second), second, untouched);
                    }
            }
            if (onlyInMachine.Count == a.Pairs.Count)
                throw new CheckException($"No segment of the edited version '{label}' has the source text of one in {Path.GetFileName(machine)}: give edited versions of that translation.");
            if (counted.Count == 0)
                throw new CheckException($"The edited version '{label}' has no finished segment that the machine translation has too: {Left(noMachine, untranslated, unfinished)}.  Segments count when they are translated, approved or signed off in Studio, or locked, so confirm the edited ones and try again, or leave this version out.");
            var machineKeys = keys.ToHashSet();
            versions.Add(new EditedVersion(label, path, counted, noMachine, untranslated, unfinished, onlyInMachine,
                Enumerable.Range(0, editedKeys.Count).Where(j => !machineKeys.Contains(editedKeys[j])).Select(j => Where(b, j)).ToList()) { Missing = b.Project?.Missing ?? [] });
            found.Add(places);
        }

        ReferenceSegments<Dictionary<int, CompareSide>>? beside = null;
        IReadOnlyList<(string Text, int Occurrence)> besideKeys = [];
        if (reference is not null)
        {
            var c = Check(reference, "The reference");
            var inReference = c.Findings.ToLookup(f => f.Segment);
            var byFile = SameFiles(c);
            besideKeys = Keys(a, byFile);
            beside = new(c.Pairs.Select((p, i) => (Text(p, byFile), p.Translated ? inReference[i].ToDictionary(f => f.Entry, CompareCheck.Side) : null)));
            if (!besideKeys.Any(k => beside.Of(k) is not null))
                throw new CheckException($"No segment of the machine translation is translated in {Path.GetFileName(reference)}: the reference must be of the same source text, with the same segments.");
        }

        var all = a.Findings.Where(f => found.Any(v => v.ContainsKey((f.Segment, f.Entry))))
            .Select(f => new EditPlace(f.Segment, f.File, f.Location, f.Source, f.Entry, f.SourceTerm, CompareCheck.Side(f),
                found.Select(v => v.GetValueOrDefault((f.Segment, f.Entry))).ToList(), beside?.Of(besideKeys[f.Segment])?.GetValueOrDefault(f.Entry))).ToList();
        var used = all.Select(p => p.Entry).ToHashSet();
        return new EditsResult(machine, termbasePath, a.SourceLanguage, a.TargetLanguage, reference, versions, all,
            a.Entries.Where(e => used.Contains(e.Entry)).Select(e => new EditEntry(e.Entry, e.SourceTerms, e.Preferred, e.AdmittedTerms, e.DeprecatedTerms)).ToList(),
            a.Entries.Where(e => e.Unchecked is not null).ToList()) { FormWarnings = a.FormWarnings, Missing = a.Project?.Missing ?? [] };
    }

    /// <summary>A preferred or an admitted term, and no forbidden one.</summary>
    internal static bool Approved(CompareSide side) => side.Rank >= 2 && side.Forbidden.Count == 0;

    /// <summary>Two forms or spellings of one term are the same term (<see cref="SegmentRendering.Key"/>).</summary>
    internal static EditOutcome Outcome(CompareSide machine, CompareSide edited) => (Approved(machine), Approved(edited)) switch
    {
        (true, true) => machine.Rendering!.Key == edited.Rendering!.Key ? EditOutcome.Kept : EditOutcome.ChangedWithoutNeed,
        (true, false) => EditOutcome.MadeWorse,
        (false, true) => EditOutcome.Corrected,
        _ => EditOutcome.NotCorrected,
    };

    /// <summary>The segments left out, by reason; the reasons without any are left out too.</summary>
    internal static string Left(int noMachine, int untranslated, int unfinished) => string.Join(", ", new[]
    {
        noMachine > 0 ? $"{noMachine} untranslated in the machine translation" : null,
        untranslated > 0 ? $"{untranslated} untranslated in the edited version" : null,
        unfinished > 0 ? $"{unfinished} not finished (draft or rejected)" : null,
    }.OfType<string>());

    /// <summary>A segment's place, with its file in a project.</summary>
    private static string Where(AfterCheckResult r, int segment) =>
        r.Project is null ? r.Pairs[segment].Location : $"{r.Pairs[segment].File} {r.Pairs[segment].Location}";

    private static void MustDiffer(string machine, IReadOnlyList<string> edited, string? reference)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(machine) };
        foreach (var path in edited)
            if (!seen.Add(Path.GetFullPath(path)))
                throw new CheckException($"{Path.GetFileName(path)} is given twice.  The machine translation and each edited version must be files of their own: Studio replaces the machine translation in the file that is edited, so it has to be saved before the editing starts.");
        if (reference is not null && !seen.Add(Path.GetFullPath(reference)))
            throw new CheckException($"{Path.GetFileName(reference)} is one of the translations compared.  Give another file as the reference, or leave the reference out.");
    }

    /// <summary>The labels given, or the file names, with the folder where two are the same, as several people can return a file of one name.</summary>
    internal static IReadOnlyList<string> Labels(IReadOnlyList<string> paths, IReadOnlyList<string>? given)
    {
        static bool Unique(IEnumerable<string> names) => names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).All(g => g.Count() == 1);
        if (given is { Count: > 0 })
        {
            if (given.Count != paths.Count || given.Any(string.IsNullOrWhiteSpace) || !Unique(given.Select(l => l.Trim())))
                throw new CheckException($"Give one label for each edited version, in the same order and each different: there are {paths.Count} versions and {given.Count} labels.  Or leave the labels out.");
            return given.Select(l => l.Trim()).ToList();
        }
        var names = paths.Select(p => Path.GetFileName(p)).ToList();
        var same = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var withFolder = paths.Select((p, i) => same.Contains(names[i]) ? Path.Combine(Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(p))) ?? "", names[i]) : names[i]).ToList();
        return Unique(withFolder) ? withFolder : paths;
    }
}
