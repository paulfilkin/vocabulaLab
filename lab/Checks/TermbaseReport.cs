using System.Text;

namespace VocabulaLab.Checks;

/// <summary>
/// A termbase checked against texts, in words (#122): the summary for the model and the Markdown report.  The report has
/// every figure but the entries never found, which can be tens of thousands: those are in the workbook
/// (<see cref="TermbaseWorkbook"/>).  With a target language (#123), each also has what the translations have for the
/// entries.  Both have the most frequent terms that no entry covers (#124).  The summary gives only the places of the
/// segments, as the help tells the person that the model doesn't see their texts.
/// </summary>
public static partial class Report
{
    /// <summary>The entries listed in the report as the most frequent ones, and the values of a field.</summary>
    private const int MostFrequentListed = 50, ValuesListed = 20;

    /// <summary>The entries to review listed in the report, those named in the short answer, and the entries with the same term named beside one.</summary>
    private const int ToReviewListed = 50, ToReviewNamed = 5, SameTermNamed = 5;

    /// <summary>The missing terms listed in the report, of one word and of more, and those named in the short answer.</summary>
    private const int MissingListed = 50, MissingNamed = 5;

    private const string SuggestedNote = "Suggested translations are found by the translated segments that have both, and aren't judged either: some will be wrong.";

    private const string LowShareNote = "A low share isn't proof against the entry: the translation can have a pronoun, a shorter form or a right synonym, and the text can mean another sense or another word with the same stem.";

    private const string NotFoundNote = "An entry that isn't found isn't a bad entry: it can be rare or new, or be there to steer writers, and the texts can be too few or the wrong ones for it.";

    private const string GeneralNote = "The Lab can't tell a term from a word of the general language.  Such words are usually among the most frequent entries, so look through those.";

    private const string LeftOutTitle = "Left out, as the same document is read from another file, in this language or as its translation";

    private const string FormNote = "Another form is a word with the same stem, which can be another word: regulator for regulation.";

    /// <summary>Saves the Markdown report, named termbase_ and the termbase's name and the time; returns its path.</summary>
    public static string Write(TermbaseCheckResult r, string? folder = null, DateTime? now = null) =>
        Save("termbase_" + Path.GetFileName(r.Termbase), Markdown(r), folder, now);

    /// <summary>The figures, and the first lines of each list.</summary>
    public static string Summary(TermbaseCheckResult r, string? reportPath, int top = 15, string? workbookPath = null)
    {
        var sb = new StringBuilder();
        TermbaseHeading(sb, r, "\n");
        sb.Append('\n');
        foreach (var line in TermbaseFigures(r)) sb.Append("- ").Append(line).Append('\n');

        if (r.OnlyForbidden is { Count: > 0 } only)
        {
            sb.Append(Invariant, $"\nEntries found only by a forbidden term (of {Thousands(only.Count)}):\n");
            foreach (var e in only.Take(top)) sb.Append("- ").Append(EntryCountLine(e)).Append('\n');
        }
        if (r.Forbidden is { Count: > 0 } forbidden)
        {
            sb.Append(Invariant, $"\nForbidden terms still in use (of {Thousands(forbidden.Count)}):\n");
            foreach (var f in forbidden.Take(top))
                sb.Append(Invariant, $"- entry {f.Entry.Entry}: {ForbiddenText(f)}; first in {FirstText(f.Term.First)}\n");
        }
        sb.Append("\nEntries never found, by what they have in common:\n");
        foreach (var (title, groups) in Common(r)) sb.Append(Invariant, $"- {title}: {string.Join("; ", groups.Take(top).Select(GroupText))}\n");
        if (r.MostFrequent is { Count: > 0 } most)
        {
            sb.Append(Invariant, $"\nMost frequent entries (of {Thousands(most.Count)} found):\n");
            foreach (var e in most.Take(top)) sb.Append("- ").Append(EntryCountLine(e)).Append('\n');
            sb.Append(GeneralNote).Append('\n');
        }
        if (r.Missing is { } missing)
        {
            sb.Append(Invariant, $"\nTerms not in the termbase:\n- {MissingCounts(missing)}\n");
            foreach (var (name, terms) in MissingLists(r))
            {
                if (terms.Count == 0) continue;
                sb.Append(Invariant, $"\nMost frequent {name} (of {Thousands(terms.Count)}):\n");
                foreach (var m in terms.Take(top)) sb.Append("- ").Append(MissingLine(r, m)).Append('\n');
            }
            if (OnceLine(r) is { } once) sb.Append('\n').Append(once).Append('\n');
            sb.Append(MissingNote(r)).Append('\n');
        }
        if (r.TargetLanguage is not null)
        {
            sb.Append(Invariant, $"\nThe translations into {r.TargetLanguage}:\n");
            foreach (var line in TranslationFigures(r)) sb.Append("- ").Append(line).Append('\n');
            if (r.ToReview is { Count: > 0 } review)
            {
                sb.Append(Invariant, $"\nEntries to review, the lowest share first (of {Thousands(review.Count)}):\n");
                foreach (var e in review.Take(top)) sb.Append("- ").Append(ReviewLine(e)).Append('\n');
            }
        }
        sb.Append(Invariant, $"\nTexts (of {Thousands(r.Texts.Count)}):\n");
        foreach (var t in r.Texts.Take(top)) sb.Append(Invariant, $"- {t.Name}: {Many(t.Segments, "segment")}{(r.WordsCounted ? $", {Many(t.Words, "word")}" : "")}, {Thousands(t.WithTerms)} with a termbase term{(r.TargetLanguage is null ? "" : t.Translations is { } x ? $", {Many(x.Counted, "translation")} counted" : $", no translations counted: {t.NoTranslations}")}\n");
        void Files(string title, IReadOnlyList<LeftOutText> files)
        {
            if (files.Count == 0) return;
            sb.Append(Invariant, $"\n{title} (of {Thousands(files.Count)}):\n");
            foreach (var f in files.Take(top)) sb.Append(Invariant, $"- {f.Name}: {f.Reason}\n");
        }
        Files("Not read", r.NotRead);
        Files(LeftOutTitle, r.LeftOut);
        if (r.OtherKinds.Count > 0) sb.Append('\n').Append(OtherKindsLine(r)).Append('\n');
        sb.Append('\n').Append(NotFoundNote).Append('\n');
        if (workbookPath is not null) sb.Append(Invariant, $"\nThe workbook, with a row for every entry, those never found too{(r.Missing is null ? "" : ", and for every term not in the termbase")}: {workbookPath}\n");
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>The whole check as Markdown.</summary>
    public static string Markdown(TermbaseCheckResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Termbase check: {Cell(Path.GetFileName(r.Termbase))}\n\n");
        TermbaseHeading(sb, r, "  \n");
        sb.Append('\n').Append(NotFoundNote).Append("\n\n");

        sb.Append("## How often the entries are found\n\n| Found | Entries | Share |\n|---|---|---|\n");
        foreach (var (name, entries) in TermbaseCheckResult.Frequencies.Zip(r.ByFrequency))
            sb.Append(Invariant, $"| {name} | {Thousands(entries)} | {ShareOf(entries, r.Entries.Count)} |\n");
        sb.Append("\nThe workbook beside this report has a row for every entry.\n\n");
        if (r.Entries.Count(e => e.OnlyOtherForms) is > 0 and var otherForms)
            sb.Append(Invariant, $"Of the entries found, {Thousands(otherForms)} are found only in another form than the termbase's.  {FormNote}\n\n");

        sb.Append("## By term\n\n").Append(RareText(r)).Append("\n\n");
        sb.Append(Invariant, $"| Counted | Terms | Never found |{(r.RareGiven ? " Rare | Never found or rare |" : "")}\n|---|---|---|{(r.RareGiven ? "---|---|" : "")}\n");
        foreach (var (name, share) in new[] { ("As the termbase has them", r.RareTerms(false)), ("With their other forms", r.RareTerms(true)) })
            sb.Append(Invariant, $"| {name} | {Thousands(share.Terms)} | {Thousands(share.Never)} ({ShareOf(share.Never, share.Terms)}) |{(r.RareGiven ? $" {Thousands(share.Rare)} ({ShareOf(share.Rare, share.Terms)}) | {ShareOf(share.Never + share.Rare, share.Terms)} |" : "")}\n");
        sb.Append('\n');

        sb.Append("## Entries found only by a forbidden term\n\n");
        if (r.OnlyForbidden is { Count: > 0 } only)
        {
            sb.Append("| Entry | Forbidden terms found | Occurrences | Segments | Texts | Preferred terms, never found | First |\n|---|---|---|---|---|---|---|\n");
            foreach (var e in only)
                sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.Terms.Where(t => t.Occurrences > 0).Select(SpellingsText)))} | {Thousands(e.Occurrences)} | {Thousands(e.Segments)} | {Thousands(e.Texts)} | {Cell(string.Join("; ", e.Terms.Where(t => t.Status == TermStatus.Preferred).Select(SpellingsText)))} | {Cell(FirstText(e.First, withSegment: true))} |\n");
        }
        else sb.Append(r.ForbiddenTerms == 0 ? NoForbiddenMarked : "None.").Append('\n');
        sb.Append('\n');

        sb.Append("## Forbidden terms still in use\n\n");
        if (r.Forbidden is { Count: > 0 } forbidden)
        {
            sb.Append("| Entry | Forbidden term | Occurrences | As it is | In another form | Segments | Texts | The entry's preferred terms | First |\n|---|---|---|---|---|---|---|---|---|\n");
            foreach (var f in forbidden)
                sb.Append(Invariant, $"| {f.Entry.Entry} | {Cell(SpellingsText(f.Term))} | {Thousands(f.Term.Occurrences)} | {Thousands(f.Term.AsItIs)} | {Thousands(f.Term.OtherForm)} | {Thousands(f.Term.Segments)} | {Thousands(f.Term.Texts)} | {(f.Preferred.Count == 0 ? "none" : Cell(string.Join("; ", f.Preferred.Select(t => $"{SpellingsText(t)} ({Thousands(t.Occurrences)})"))))} | {Cell(FirstText(f.Term.First, withSegment: true))} |\n");
        }
        else sb.Append(r.ForbiddenTerms == 0 ? NoForbiddenMarked : string.Create(Invariant, $"None of the {Thousands(r.ForbiddenTerms)} is in the texts.")).Append('\n');
        sb.Append('\n');

        sb.Append("## What the entries never found have in common\n\n");
        sb.Append(Invariant, $"Of all the entries, {ShareOf(r.Never, r.Entries.Count)} are never found.  A kind of entry with a much higher share is one these texts have little use for.\n\n");
        foreach (var (title, groups) in Common(r))
        {
            sb.Append(Invariant, $"### {title}\n\n| {(title.StartsWith("Every", StringComparison.Ordinal) ? "Has one" : "Value")} | Entries | Never found | Share |\n|---|---|---|---|\n");
            foreach (var g in groups.Take(ValuesListed)) sb.Append(Invariant, $"| {Cell(g.Name)} | {Thousands(g.Entries)} | {Thousands(g.Never)} | {Rate(g.Entries == 0 ? null : g.Share)} |\n");
            if (groups.Count > ValuesListed) sb.Append(Invariant, $"\nAnd {Many(groups.Count - ValuesListed, "more value")} with fewer entries.  The workbook has each entry's values.\n");
            sb.Append('\n');
        }

        sb.Append("## Most frequent entries\n\n");
        if (r.MostFrequent is { Count: > 0 } most)
        {
            sb.Append(GeneralNote).Append("\n\n| Entry | Terms found | Occurrences | As it is | In another form | Segments | Texts |\n|---|---|---|---|---|---|---|\n");
            foreach (var e in most.Take(MostFrequentListed))
                sb.Append(Invariant, $"| {e.Entry} | {Cell(FoundTerms(e))} | {Thousands(e.Occurrences)} | {Thousands(e.AsItIs)} | {Thousands(e.OtherForm)} | {Thousands(e.Segments)} | {Thousands(e.Texts)} |\n");
            if (most.Count > MostFrequentListed) sb.Append(Invariant, $"\nThe first {MostFrequentListed} of {Thousands(most.Count)}.  The workbook has them all.\n");
        }
        else sb.Append("No entry is in the texts.\n");

        if (r.Missing is not null) MissingMarkdown(sb, r);
        if (r.TargetLanguage is not null) TranslationsMarkdown(sb, r);

        sb.Append(Invariant, $"\n## Texts\n\n| Text | Segments |{(r.WordsCounted ? " Words |" : "")} With a termbase term | Share |{(r.Untranslated > 0 ? " Without a translation, left out |" : "")}\n|---|---|{(r.WordsCounted ? "---|" : "")}---|---|{(r.Untranslated > 0 ? "---|" : "")}\n");
        foreach (var t in r.Texts)
            sb.Append(Invariant, $"| {Cell(t.Name)} | {Thousands(t.Segments)} |{(r.WordsCounted ? $" {Thousands(t.Words)} |" : "")} {Thousands(t.WithTerms)} | {ShareOf(t.WithTerms, t.Segments)} |{(r.Untranslated > 0 ? $" {Thousands(t.Untranslated)} |" : "")}\n");
        if (r.TargetLanguage is not null)
        {
            sb.Append(Invariant, $"\n### Their translations into {r.TargetLanguage}\n\n| Text | Counted | Not translated | Not finished | Why none |\n|---|---|---|---|---|\n");
            foreach (var t in r.Texts)
                sb.Append(t.Translations is { } x ? string.Create(Invariant, $"| {Cell(t.Name)} | {Thousands(x.Counted)} | {Thousands(x.Untranslated)} | {Thousands(x.NotFinished)} | |\n") : $"| {Cell(t.Name)} | | | | {Cell(t.NoTranslations ?? "")} |\n");
        }

        void Files(string title, IReadOnlyList<LeftOutText> files)
        {
            if (files.Count == 0) return;
            sb.Append(Invariant, $"\n## {title}\n\n| File | Why |\n|---|---|\n");
            foreach (var f in files) sb.Append(Invariant, $"| {Cell(f.Name)} | {Cell(f.Reason)} |\n");
        }
        Files("Not read", r.NotRead);
        Files(LeftOutTitle, r.LeftOut);
        if (r.OtherKinds.Count > 0) sb.Append('\n').Append(OtherKindsLine(r)).Append('\n');
        return sb.ToString();
    }

    private const string NoForbiddenMarked = "The termbase marks no term deprecated or superseded in this language.";

    private static void TermbaseHeading(StringBuilder sb, TermbaseCheckResult r, string end)
    {
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Language: {r.Language}{end}");
        if (r.TargetLanguage is not null) sb.Append(Invariant, $"Target language: {r.TargetLanguage}{end}");
        sb.Append(Invariant, $"Texts given: {string.Join("; ", r.Given)}{end}");
        if (r.Regions is not null) sb.Append(r.Regions).Append(end);
        if (r.TargetRegions is not null) sb.Append(r.TargetRegions).Append(end);
        WordFormLines(sb, r.FormWarnings, end);
        sb.Append(Invariant, $"Texts read: {Thousands(r.Texts.Count)}, with {Size(r)}.{end}");
        sb.Append(Invariant, $"Segments with at least one termbase term: {Thousands(r.SegmentsWithTerms)} ({ShareOf(r.SegmentsWithTerms, r.Segments)}).{end}");
        sb.Append(RepeatedLine(r)).Append(end);
        if (r.Untranslated > 0) sb.Append(UntranslatedLine(r)).Append(end);
        sb.Append(Invariant, $"Entries with a term in this language: {Thousands(r.Entries.Count)} of the termbase's {Thousands(r.EntriesInTermbase)}, with {Many(r.Entries.Sum(e => e.Terms.Count), "term")}.{end}");
    }

    /// <summary>The figures over the termbase, a line each: the summary and the short answer have the same ones.</summary>
    private static IEnumerable<string> TermbaseFigures(TermbaseCheckResult r)
    {
        var found = r.ByFrequency;
        yield return string.Create(Invariant, $"Entries never found: {Thousands(found[0])} of {Thousands(r.Entries.Count)} ({ShareOf(found[0], r.Entries.Count)}).  Found {string.Join("; ", TermbaseCheckResult.Frequencies.Zip(found).Skip(1).Select(f => $"{f.First}: {Thousands(f.Second)}"))}.");
        yield return $"Never found, by the words in an entry's shortest term: {string.Join("; ", r.ByWords.Select(GroupText))}.";
        if (r.Entries.Count(e => e.OnlyOtherForms) is > 0 and var otherForms)
            yield return $"Entries found only in another form than the termbase's: {Thousands(otherForms)}.  {FormNote}";
        yield return RareText(r);
        yield return $"Entries found only by a forbidden term: {Thousands(r.OnlyForbidden.Count)}.";
        var forbidden = r.Forbidden;
        yield return r.ForbiddenTerms == 0 ? NoForbiddenMarked
            : forbidden.Count == 0 ? $"Forbidden terms still in use: none of the {Thousands(r.ForbiddenTerms)}."
            : $"Forbidden terms still in use: {Thousands(forbidden.Count)} of {Thousands(r.ForbiddenTerms)}.  Most often: {string.Join("; ", forbidden.Take(3).Select(ForbiddenText))}.";
    }

    private static string MissingCounts(MissingTermsResult m) =>
        $"Candidate terms that occur at least twice: {Thousands(m.Found)}.  Already in the termbase: {Thousands(m.Known)}; not in it: {Thousands(m.Missing.Count)}.";

    /// <summary>
    /// The missing terms in two lists, as by frequency alone the first ones are nearly all words of the general language.
    /// In a language written without spaces a term's words can't be counted, so there is one list.
    /// </summary>
    private static IEnumerable<(string Name, IReadOnlyList<MissingTerm> Terms)> MissingLists(TermbaseCheckResult r) =>
        r.Missing is not { } m ? [] : r.WordsCounted ? [("terms of one word", m.OneWord), ("terms of two or more words", m.Longer)] : [("terms", m.Missing)];

    /// <summary>How many terms occur once, or null when they weren't asked for.</summary>
    private static string? OnceLine(TermbaseCheckResult r) => r.Missing?.Once is not { } once ? null
        : $"Terms not in the termbase that occur once{(r.WordsCounted ? $", of at most {MissingTerms.MostWordsOnce} words" : "")}: {Thousands(once.Count)}."
            + (once.Count == 0 ? "" : "  They are in the workbook, on a sheet of their own.  Many won't be terms.");

    private static string MissingNote(TermbaseCheckResult r) => r.TargetLanguage is null ? CandidateNote : $"{CandidateNote}  {SuggestedNote}";

    /// <summary>The missing terms in a few lines, for the short answer: each list's most frequent, with the best suggestion for each.</summary>
    private static IEnumerable<string> MissingFigures(TermbaseCheckResult r)
    {
        yield return MissingCounts(r.Missing!);
        foreach (var (name, terms) in MissingLists(r))
            if (terms.Count > 0)
                yield return $"Most frequent {name} (of {Thousands(terms.Count)}): {string.Join("; ", terms.Take(MissingNamed).Select(m => $"{m.Term} {Times(m.Occurrences)}{Best(m)}"))}.";
        if (OnceLine(r) is { } once) yield return once;
        yield return MissingNote(r);

        string Best(MissingTerm m) => m.Suggested.Count == 0 ? "" : $" ({m.Suggested[0].Text} in {Thousands(m.Suggested[0].Segments)} of {Many(m.Translated, "translated segment")})";
    }

    /// <summary>A missing term with its counts and suggested translations, and the place of its first segment, but not the segment.</summary>
    private static string MissingLine(TermbaseCheckResult r, MissingTerm m) =>
        $"{m.Term}: {Times(m.Occurrences)} in {Many(m.Segments, "segment")} of {Many(m.Files, "text")}"
        + (r.TargetLanguage is null ? "" : m.Suggested.Count == 0 ? "; no suggested translation"
            : $"; suggested translations, with the segments they share of its {Many(m.Translated, "translated one")}: {SuggestedText(m)}")
        + $"; first in {m.SampleFile} {m.SampleLocation}";

    private static string SuggestedText(MissingTerm m) => string.Join("; ", m.Suggested.Select(s => $"{s.Text} ({Thousands(s.Segments)})"));

    /// <summary>The report's part on the terms no entry covers: the counts, and each list's most frequent terms with their first segment.</summary>
    private static void MissingMarkdown(StringBuilder sb, TermbaseCheckResult r)
    {
        var translations = r.TargetLanguage is not null;
        sb.Append(Invariant, $"\n## Terms not in the termbase\n\n{MissingCounts(r.Missing!)}  \n{MissingNote(r)}\n");
        foreach (var (name, terms) in MissingLists(r))
        {
            if (terms.Count == 0) continue;
            sb.Append(Invariant, $"\n### Most frequent {name}\n\n");
            if (translations) sb.Append("The number after a suggested translation is that of the translated segments with both.\n\n");
            sb.Append(Invariant, $"| Term | Forms | Occurrences | Segments | Texts |{(translations ? " Translated segments | Suggested translations |" : "")} First segment |\n|---|---|---|---|---|{(translations ? "---|---|" : "")}---|\n");
            foreach (var m in terms.Take(MissingListed))
                sb.Append(Invariant, $"| {Cell(m.Term)} | {Cell(string.Join("; ", m.Forms))} | {Thousands(m.Occurrences)} | {Thousands(m.Segments)} | {Thousands(m.Files)} |{(translations ? $" {Thousands(m.Translated)} | {Cell(SuggestedText(m))} |" : "")} {Cell($"{m.SampleFile} {m.SampleLocation}: {m.Sample}")} |\n");
            if (terms.Count > MissingListed) sb.Append(Invariant, $"\nThe first {MissingListed} of {Thousands(terms.Count)}.  The workbook has them all.\n");
        }
        if (OnceLine(r) is { } once) sb.Append('\n').Append(once).Append('\n');
    }

    /// <summary>What the translations have for the entries, a line each: the summary, the short answer and the report have the same ones.</summary>
    private static IEnumerable<string> TranslationFigures(TermbaseCheckResult r)
    {
        var leftOut = new[]
        {
            r.NotTranslated > 0 ? $"{Thousands(r.NotTranslated)} without a translation" : null,
            r.NotFinished > 0 ? $"{Thousands(r.NotFinished)} not finished in Studio (drafts and rejected ones that aren't locked)" : null,
        }.OfType<string>().ToList();
        var left = leftOut.Count == 0 ? "" : $"  Segments left out: {string.Join("; ", leftOut)}.";
        var without = r.Texts.Count(t => t.Translations is null);
        if (r.Translated == 0) yield return $"No translation into {r.TargetLanguage} counts, so there are no shares.{left}";
        else yield return $"Translated segments counted: {Thousands(r.Translated)}, in {Many(r.Texts.Count(t => t.Translations is { Counted: > 0 }), "text")}.{left}";
        if (without > 0) yield return $"Texts without translations from {r.Language} into {r.TargetLanguage}: {Thousands(without)} of {Thousands(r.Texts.Count)}.  The report has the reasons.";
        if (r.Translated == 0) yield break;

        var entries = r.InTranslated;
        if (entries.Count == 0) yield return "No entry with a preferred target term is in the translated segments.";
        else
        {
            var all = entries.Select(e => e.Translations!).ToList();
            var places = all.Sum(t => t.Segments);
            yield return $"With the preferred term: {ShareOf(all.Sum(t => t.WithPreferred), places)} of {Many(places, "place")}, a place being a segment and an entry in it.  With an admitted term: {ShareOf(all.Sum(t => t.Admitted), places)}; with only a forbidden term: {ShareOf(all.Sum(t => t.OnlyForbidden), places)}; with none of them: {ShareOf(all.Sum(t => t.None), places)}."
                + (all.Sum(t => t.ForbiddenBeside) is > 0 and var beside ? $"  Places with a forbidden term beside a preferred or admitted one: {Thousands(beside)}." : "");
            var (often, review) = (all.Count(t => t.Segments >= EntryTranslations.FewestSegments), r.ToReview);
            yield return $"Entries that can be checked, in at least {EntryTranslations.FewestSegments} translated segments: {Thousands(often)}"
                + (often == 0 ? ", so there are none to review." : $".  To review, with the preferred term in fewer than 50% of their segments: {(review.Count == 0 ? "none." : Thousands(review.Count))}")
                + (review.Count == 0 ? "" : $".  The lowest: {string.Join("; ", review.Take(ToReviewNamed).Select(e => $"{FoundNames(e)} ({PreferredText(e)}) {Rate(e.Translations!.Share)} of {Thousands(e.Translations.Segments)}"))}.  {LowShareNote}");
        }
        if (r.NotCheckable is { Count: > 0 } not) yield return $"Entries in the translated segments that can't be checked, as they have no preferred target term: {Thousands(not.Count)}.";
    }

    private static string PreferredText(EntryCount e) => $"preferred {string.Join(", ", e.Translations!.Preferred)}";

    /// <summary>An entry to review, with the place of its first segment without the preferred term, but not the segment.</summary>
    private static string ReviewLine(EntryCount e)
    {
        var t = e.Translations!;
        return $"entry {e.Entry.ToString(Invariant)}, {FoundNames(e)} ({PreferredText(e)}): {Rate(t.Share)} of {Many(t.Segments, "segment")}; admitted {Thousands(t.Admitted)}, only forbidden {Thousands(t.OnlyForbidden)}, none {Thousands(t.None)}"
            + (t.SourceInOtherForm == 0 ? "" : $"; the source term in another form in {Thousands(t.SourceInOtherForm)}")
            + (t.SameTerm.Count == 0 ? "" : $"; the same source term as entry {SameTermText(t)}")
            + $"; first without it in {t.Missed[0].Text} {t.Missed[0].Location}";
    }

    private static string SameTermText(EntryTranslations t) => string.Join(", ", t.SameTerm.Take(SameTermNamed).Select(e => e.ToString(Invariant)))
        + (t.SameTerm.Count > SameTermNamed ? $" and {Thousands(t.SameTerm.Count - SameTermNamed)} more" : "");

    /// <summary>The report's part on the translations: the figures, the entries to review and their first segments without the preferred term.</summary>
    private static void TranslationsMarkdown(StringBuilder sb, TermbaseCheckResult r)
    {
        sb.Append(Invariant, $"\n## How often the translations into {r.TargetLanguage} follow the entries\n\n");
        foreach (var line in TranslationFigures(r)) sb.Append("- ").Append(line).Append('\n');
        if (r.ToReview is not { Count: > 0 } review) return;

        var listed = review.Take(ToReviewListed).ToList();
        sb.Append("\n### Entries to review\n\nThe lowest share first.  Two columns can explain a low share: the segments whose source has the entry only in another form, which can be another word, and the other entries with the same source term, which the text can mean instead.\n\n");
        sb.Append("| Entry | Source terms found | Preferred target term | Segments | With the preferred term | Share | Admitted | Only forbidden | None | Source in another form | Same source term as entry |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var e in listed)
        {
            var t = e.Translations!;
            sb.Append(Invariant, $"| {e.Entry} | {Cell(FoundNames(e))} | {Cell(string.Join("; ", t.Preferred))} | {Thousands(t.Segments)} | {Thousands(t.WithPreferred)} | {Rate(t.Share)} | {Thousands(t.Admitted)} | {Thousands(t.OnlyForbidden)} | {Thousands(t.None)} | {Thousands(t.SourceInOtherForm)} | {SameTermText(t)} |\n");
        }
        if (review.Count > ToReviewListed) sb.Append(Invariant, $"\nThe first {ToReviewListed} of {Thousands(review.Count)}.  The workbook marks them all.\n");
        sb.Append(Invariant, $"\n### Their first segments without the preferred term\n\n| Entry | Preferred target term | Place | Segment | Translation |\n|---|---|---|---|---|\n");
        foreach (var e in listed)
            foreach (var m in e.Translations!.Missed)
                sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.Translations.Preferred))} | {Cell($"{m.Text} {m.Location}")} | {Cell(m.Segment)} | {Cell(m.Translation)} |\n");
    }

    /// <summary>The share of the terms never found or rare, or why rare terms aren't given.</summary>
    private static string RareText(TermbaseCheckResult r)
    {
        var (asTheyAre, all) = (r.RareTerms(otherForms: false), r.RareTerms(otherForms: true));
        var shares = $"{Rate(asTheyAre.Share)} as the termbase has them, {Rate(all.Share)} with their other forms";
        if (r.RareGiven)
            return string.Create(Invariant, $"Terms never found or rare: {shares}.  Rare is at most {Times(r.MostWhenRare)} in these texts ({TermbaseCheckResult.RareOccurrences} times in 4 million words, Warburton 2014).");
        return $"Terms never found: {shares}.  " + (r.WordsCounted
            ? string.Create(Invariant, $"Rare terms (at most {TermbaseCheckResult.RareOccurrences} times in 4 million words) aren't given: that takes {Thousands(TermbaseCheckResult.FewestWords)} words, and the texts have {Thousands(r.Words)}.")
            : "Rare terms aren't given, as words can't be counted in a language written without spaces between them.");
    }

    private static string RepeatedLine(TermbaseCheckResult r) =>
        $"Repeated segments, whose terms count each time: {Thousands(r.Repeated)} of {Thousands(r.Segments)}.";

    private static string UntranslatedLine(TermbaseCheckResult r) => $"Segments without a translation, left out: {Thousands(r.Untranslated)}.";

    private static string OtherKindsLine(TermbaseCheckResult r) =>
        $"Files of other kinds in the folders, not read: {string.Join(", ", r.OtherKinds.Select(k => $"{Thousands(k.Files)} {(k.Extension.Length == 0 ? "without an extension" : k.Extension)}"))}.";

    /// <summary>The figures for what unused entries have in common, each with the groups to compare.</summary>
    private static IEnumerable<(string Title, IReadOnlyList<EntryGroup> Groups)> Common(TermbaseCheckResult r)
    {
        yield return ("Words in the shortest term", r.ByWords);
        yield return ("Terms in the entry", r.ByTerms);
        foreach (var (with, others) in r.BySign) yield return ($"Every term has {with.Name}", [with with { Name = "yes" }, others with { Name = "no" }]);
        if (r.PartOfSpeechField is { } partOfSpeech) yield return (partOfSpeech, r.ByValue(e => e.PartsOfSpeech));
        if (r.SubjectField is { } subject) yield return (subject, r.ByValue(e => e.SubjectFields));
        if (r.TermTypeField is { } type) yield return (type, r.ByValue(e => e.TermTypes));
    }

    private static string GroupText(EntryGroup g) => $"{g.Name} {Rate(g.Entries == 0 ? null : g.Share)} of {Thousands(g.Entries)}";

    private static string EntryCountLine(EntryCount e) =>
        string.Create(Invariant, $"entry {e.Entry}, {Times(e.Occurrences)} in {Many(e.Segments, "segment")} of {Many(e.Texts, "text")}: {FoundTerms(e)}");

    /// <summary>The terms of an entry that the texts have, with how often.</summary>
    internal static string FoundTerms(EntryCount e) => string.Join("; ", e.Terms.Where(t => t.Occurrences > 0).Select(t =>
        $"{SpellingsText(t)} ({(t.Status == TermStatus.Forbidden ? "forbidden, " : "")}{(t.OtherForm == 0 ? Thousands(t.AsItIs) : $"{Thousands(t.AsItIs)} as it is, {Thousands(t.OtherForm)} in another form")})"));

    /// <summary>The terms of an entry that the texts have, the most frequent first, to go before the entry's count: it is of all of them.</summary>
    private static string FoundNames(EntryCount e)
    {
        var names = e.Terms.Where(t => t.Occurrences > 0).OrderByDescending(t => t.Occurrences).Select(SpellingsText).ToList();
        return names.Count < 2 ? string.Concat(names) : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
    }

    internal static string SpellingsText(TermCount t) => string.Join(" / ", t.Spellings);

    /// <summary>A forbidden term with how often the texts have it, and how often the entry's preferred terms.</summary>
    private static string ForbiddenText(ForbiddenInUse f) => $"{SpellingsText(f.Term)} {Times(f.Term.Occurrences)} ({(f.Preferred.Count == 0
        ? "the entry has no preferred term" : string.Join(", ", f.Preferred.Select(t => $"preferred {SpellingsText(t)} {(t.Occurrences == 0 ? "never" : Times(t.Occurrences))}")))})";

    private static string FirstText(FirstPlace? p, bool withSegment = false) => p is null ? "" : withSegment ? $"{p.Text} {p.Location}: {p.Segment}" : $"{p.Text} {p.Location}";

    /// <summary>How much text there is: the segments, and the words where the language's can be counted.</summary>
    private static string Size(TermbaseCheckResult r) => r.WordsCounted ? $"{Many(r.Segments, "segment")} and {Many(r.Words, "word")}" : Many(r.Segments, "segment");

    private static string ShareOf(int part, int all) => Rate(all == 0 ? null : (double)part / all);

    private static string Thousands(long n) => n.ToString("N0", Invariant);

    private static string Many(long n, string what) => $"{Thousands(n)} {what}{(n == 1 ? "" : "s")}";

    private static string Times(int n) => n == 1 ? "once" : $"{Thousands(n)} times";
}
