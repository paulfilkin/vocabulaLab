namespace VocabulaLab.Checks;

/// <summary>An entry of the text that can be checked: its source terms found, its preferred target terms and its places (the segments it is in).</summary>
public sealed record PlanEntry(int Entry, IReadOnlyList<string> SourceTerms, IReadOnlyList<string> Preferred, int Places);

/// <summary>
/// One translation made without the termbase: the text's segments that aren't in it and those untranslated in it, the
/// places checked, those without the preferred term, and the entries these are of.
/// </summary>
public sealed record PlanTranslation(string Path, int Absent, int Untranslated, int Places, int Room, int EntriesWithRoom);

/// <summary>
/// An entry in the translations, added together: the places checked, those without the preferred term (its room to
/// improve), what the translations have there instead, and the text's segments they are in.
/// </summary>
public sealed record EntryRoom(PlanEntry Entry, int Places, int Room, EntryConsistency? Instead, IReadOnlyList<string> Segments);

/// <summary>Whether enough entries can change for the test by entry (<see cref="EntryEffect"/>) to show an effect.</summary>
public enum PlanResult
{
    /// <summary>The text has fewer entries that can be checked than the test needs, whatever the model does.</summary>
    TextTooSmall,
    /// <summary>The text has enough entries, and there is no translation to show how many the model gets right by itself.</summary>
    NotKnown,
    /// <summary>Every place checked has the preferred term already.</summary>
    NothingToImprove,
    /// <summary>Fewer entries have room than the test needs.</summary>
    TooFew,
    /// <summary>Enough entries have room only if none gets worse.</summary>
    OnlyJust,
    /// <summary>Enough entries have room for one of them to get worse.</summary>
    Enough,
}

/// <summary>What the translations made without the termbase show: each one's figures, every entry in them, and how many of the text's segments have a place with room.</summary>
public sealed record PlanBaseline(IReadOnlyList<PlanTranslation> Translations, IReadOnlyList<EntryRoom> Entries, int RoomSegments)
{
    /// <summary>The places checked, over all the translations.</summary>
    public int Places => Entries.Sum(e => e.Places);

    /// <summary>The places without the preferred term, over all the translations.</summary>
    public int Room => Entries.Sum(e => e.Room);

    /// <summary>The entries with room to improve in any of the translations, those with the most first.</summary>
    public IReadOnlyList<EntryRoom> WithRoom { get; } = Entries.Where(e => e.Room > 0).OrderByDescending(e => e.Room).ThenBy(e => e.Entry.Entry).ToList();

    /// <summary>The preferred term's share, 0 to 1; null without places.</summary>
    public double? Preferred => Places == 0 ? null : (double)(Places - Room) / Places;

    /// <summary>The most the share can rise, in points: every place without the preferred term gets it.  Null without places.</summary>
    public double? MostRise => Places == 0 ? null : 100.0 * Room / Places;
}

/// <summary>
/// What an experiment on a text can show, before it is paid for (#90): the text against the termbase and, when there
/// are any, translations made without the termbase.
/// </summary>
public sealed record ExperimentPlan(
    string Source,
    string Termbase,
    string SourceLanguage,
    string TargetLanguage,
    int Segments,
    int SegmentsWithTerms,
    IReadOnlyList<PlanEntry> Entries,
    IReadOnlyList<EntryUse> Unchecked,
    ProjectInput? Project,
    PlanBaseline? Baseline)
{
    /// <summary>How many comparisons the experiment makes: each condition with the one it is compared with.  Their tests are corrected for one another.</summary>
    public int Comparisons { get; init; } = 1;

    /// <summary>
    /// The fewest entries that have to change, each better in one place: six for one comparison, and for several what the
    /// one with the smallest p needs (<see cref="EntryEffect.Fewest"/>).
    /// </summary>
    public int Fewest => EntryEffect.Fewest(Comparisons);

    /// <summary>
    /// The fewest entries that can change with one of them getting worse: for one comparison, eight better and one worse,
    /// in one place each, give p = 0.0391, and seven better and one worse 0.0703.
    /// </summary>
    public int FewestWithOneWorse => EntryEffect.Fewest(Comparisons, worse: 1);

    /// <summary>Where the text's locales differ by region from the termbase's, the line on it (<see cref="Inputs.Regions"/>).</summary>
    public string? Regions { get; init; }

    /// <summary>The warnings for a language whose inflected terms can't be recognised (<see cref="WordForms"/>); empty when there are none.</summary>
    public IReadOnlyList<string> FormWarnings { get; init; } = [];

    public int WithoutTerm => Segments - SegmentsWithTerms;

    /// <summary>The entries in two or more segments.</summary>
    public int Repeated => Entries.Count(e => e.Places > 1);

    /// <summary>The places in the text: each segment and entry in it that can be checked.</summary>
    public int Places => Entries.Sum(e => e.Places);

    /// <summary>
    /// The smallest change the test can show, in points: the fewest entries it needs, each better in one place.  Over
    /// the places of all the translations when there are several, as a run's places are added up; null without places.
    /// </summary>
    public double? SmallestChange => (Baseline?.Places ?? Places) is var places and > 0 ? 100.0 * Fewest / places : null;

    public PlanResult Result => Entries.Count < Fewest ? PlanResult.TextTooSmall
        : Baseline is null ? PlanResult.NotKnown
        : Baseline.WithRoom.Count == 0 ? PlanResult.NothingToImprove
        : Baseline.WithRoom.Count < Fewest ? PlanResult.TooFew
        : Baseline.WithRoom.Count < FewestWithOneWorse ? PlanResult.OnlyJust
        : PlanResult.Enough;
}

/// <summary>
/// Plans an experiment (#90): the before check (<see cref="DocumentCheck"/>) on the text and the after check
/// (<see cref="AfterCheck"/>) on each translation, whose segments are found by source text
/// (<see cref="ReferenceSegments"/>).  It counts what could change; it doesn't guess how much of it will.
/// </summary>
public static class PlanCheck
{
    /// <summary>The most comparisons to plan for: far more than a run has conditions.</summary>
    public const int MostComparisons = 20;

    public static ExperimentPlan Run(string source, string termbasePath, IReadOnlyList<string>? translations, string? sourceLanguage,
        string? targetLanguage, int comparisons = 1, CancellationToken cancel = default)
    {
        if (comparisons is < 1 or > MostComparisons)
            throw new CheckException($"The comparisons can be from 1 to {MostComparisons}: one for each condition that is compared with another.");
        DocumentCheck.MustExist(source, termbasePath);
        var sourceAsked = Inputs.SourceOf(source, sourceLanguage,
            "Planning needs the source language: its name in the termbase (English), its locale (EN-GB) or a language code (en).");
        var targetAsked = Inputs.TargetOf(source, targetLanguage,
            "Planning needs the target language: its name in the termbase (German), its locale (DE-DE) or a language code (de).")!;
        var paths = (translations ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList();
        if (paths.GroupBy(Path.GetFullPath, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new CheckException($"{Path.GetFileName(twice.Key)} is given twice: give each translation once.");

        var before = DocumentCheck.Run(source, termbasePath, sourceAsked, targetAsked, cancel: cancel, candidates: 0);
        if (before.SegmentsRead == 0) throw new CheckException($"{Path.GetFileName(source)} has no source text to plan for.");
        var entries = before.Entries.Where(e => e.TargetNote is null)
            .Select(e => new PlanEntry(e.Entry, e.Terms.Select(t => t.Term).ToList(), e.Preferred, e.Segments)).ToList();

        return new ExperimentPlan(source, termbasePath, before.SourceLanguage, before.TargetLanguage!, before.SegmentsRead, before.SegmentsWithTerms,
            entries, before.Entries.Where(e => e.TargetNote is not null).ToList(), before.Project,
            paths.Count == 0 ? null : Baseline(before, entries, paths, termbasePath, sourceAsked, targetAsked, cancel))
        {
            Regions = before.Regions, Comparisons = comparisons, FormWarnings = [.. before.FormWarnings, .. WordForms.Of(before.TargetFormWarning)],
        };
    }

    private static PlanBaseline Baseline(DocumentCheckResult before, List<PlanEntry> entries, List<string> paths, string termbase, string source,
        string target, CancellationToken cancel)
    {
        var text = ReferenceSegments.Keyed(before.Text, s => s.Source);
        var translations = new List<PlanTranslation>();
        var places = new List<(int Segment, AfterFinding Finding)>();
        foreach (var path in paths)
        {
            cancel.ThrowIfCancellationRequested();
            var translation = Read(path, termbase, source, target, cancel);
            int absent = 0, untranslated = 0;
            var found = new List<(int Segment, AfterFinding Finding)>();
            for (var i = 0; i < text.Count; i++)
            {
                if (!translation.Has(text[i].Key)) absent++;
                else if (translation.Of(text[i].Key) is not { } findings) untranslated++;
                else found.AddRange(findings.Select(f => (i, f)));
            }
            if (absent + untranslated == text.Count)
                throw new CheckException($"No segment of {Path.GetFileName(before.Document)} is translated in {Path.GetFileName(path)}: the translation must be of the same source text, with the same segments.");
            if (found.Count == 0 && entries.Count > 0)
                throw new CheckException($"The segments of {Path.GetFileName(before.Document)} that {Path.GetFileName(path)} translates have no term that can be checked, so it shows nothing: give a translation of the whole text.");
            var room = found.Where(f => HasRoom(f.Finding)).ToList();
            translations.Add(new PlanTranslation(path, absent, untranslated, found.Count, room.Count, room.Select(f => f.Finding.Entry).Distinct().Count()));
            places.AddRange(found);
        }

        var byEntry = places.ToLookup(p => p.Finding.Entry);
        // An entry whose every segment is missing or untranslated has no place: nothing is known about it.
        var rooms = entries.Where(e => byEntry[e.Entry].Any()).Select(e =>
        {
            var room = byEntry[e.Entry].Where(p => HasRoom(p.Finding)).ToList();
            return new EntryRoom(e, byEntry[e.Entry].Count(), room.Count,
                room.Count == 0 ? null : EntryConsistency.Of(e.Entry, room.Select(p => p.Finding.Rendering)),
                room.Select(p => p.Segment).Distinct().Order().Select(i => Location(before, i)).ToList());
        }).ToList();
        return new PlanBaseline(translations, rooms, places.Where(p => HasRoom(p.Finding)).Select(p => p.Segment).Distinct().Count());
    }

    /// <summary>A place without the preferred term, as it is or inflected: the figure the test by entry is of.</summary>
    private static bool HasRoom(AfterFinding f) => f.Outcome is TermOutcome.Admitted or TermOutcome.NotUsed;

    /// <summary>A translation's segments with their findings, from the after check; null for an untranslated one.</summary>
    private static ReferenceSegments<List<AfterFinding>> Read(string path, string termbase, string source, string target, CancellationToken cancel)
    {
        AfterCheckResult check;
        try { check = AfterCheck.Run(path, termbase, source, target, cancel); }
        catch (CheckException ex) { throw new CheckException($"{Path.GetFileName(path)} can't be used as a translation.  {ex.Message}"); }
        var bySegment = check.Findings.ToLookup(f => f.Segment);
        return new(check.Pairs.Select((p, i) => (p.Source, p.Translated ? bySegment[i].ToList() : null)));
    }

    /// <summary>Where a segment is in the text, with its file's name in a Studio project.</summary>
    private static string Location(DocumentCheckResult r, int segment) =>
        r.Project is null ? r.Text[segment].Location : $"{r.Text[segment].Document} {r.Text[segment].Location}";
}
