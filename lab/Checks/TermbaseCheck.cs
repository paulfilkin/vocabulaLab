using System.Globalization;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>A text's figures: its segments and words, the segments with a termbase term, and those without a translation, left out.</summary>
public sealed record CheckedText(string Name, int Segments, long Words, int WithTerms, int Untranslated);

/// <summary>Where a term is first: the text, the place in it and the segment.</summary>
public sealed record FirstPlace(string Text, string Location, string Segment);

/// <summary>
/// A term of an entry, with its other spellings (a forbidden spelling is a term of its own), and how often the texts have
/// it: as it is, in another form, in how many segments and in how many texts.
/// </summary>
public sealed record TermCount(string Term, IReadOnlyList<string> Spellings, TermStatus Status, int AsItIs, int OtherForm, int Segments, int Texts, FirstPlace? First)
{
    public int Occurrences => AsItIs + OtherForm;
}

/// <summary>An entry with a term in the language: its terms and how often the texts have any of them.</summary>
public sealed record EntryCount(int Entry, IReadOnlyList<TermCount> Terms, int Segments, int Texts, FirstPlace? First)
{
    public int AsItIs => Terms.Sum(t => t.AsItIs);
    public int OtherForm => Terms.Sum(t => t.OtherForm);
    public int Occurrences => Terms.Sum(t => t.Occurrences);

    /// <summary>Found, but never as the termbase has it: the other forms can be another word with the same stem.</summary>
    public bool OnlyOtherForms => OtherForm > 0 && AsItIs == 0;

    /// <summary>Found, and only by a deprecated or superseded term.</summary>
    public bool OnlyForbidden => Occurrences > 0 && Terms.All(t => t.Occurrences == 0 || t.Status == TermStatus.Forbidden);

    /// <summary>The words of its shortest term.</summary>
    public int ShortestWords { get; init; }

    public IReadOnlyList<string> PartsOfSpeech { get; init; } = [];
    public IReadOnlyList<string> SubjectFields { get; init; } = [];
    public IReadOnlyList<string> TermTypes { get; init; } = [];
}

/// <summary>A forbidden term that the texts have, its entry and how often they have the entry's preferred terms.</summary>
public sealed record ForbiddenInUse(EntryCount Entry, TermCount Term)
{
    public IReadOnlyList<TermCount> Preferred => Entry.Terms.Where(t => t.Status == TermStatus.Preferred).ToList();
}

/// <summary>How many entries of a kind there are, and how many of them the texts never have.</summary>
public sealed record EntryGroup(string Name, int Entries, int Never)
{
    public double Share => Entries == 0 ? 0 : (double)Never / Entries;

    internal static EntryGroup Of(string name, IReadOnlyCollection<EntryCount> entries) => new(name, entries.Count, entries.Count(e => e.Occurrences == 0));
}

/// <summary>The terms the texts never have and those that are rare in them, out of all.</summary>
public sealed record TermShare(int Terms, int Never, int Rare)
{
    public double Share => Terms == 0 ? 0 : (double)(Never + Rare) / Terms;
}

/// <summary>A termbase checked against a collection of texts in one of its languages.</summary>
public sealed record TermbaseCheckResult(
    string Termbase,
    string Language,
    IReadOnlyList<string> Given,
    IReadOnlyList<CheckedText> Texts,
    int EntriesInTermbase,
    IReadOnlyList<EntryCount> Entries)
{
    /// <summary>A term is rare with at most this many occurrences in <see cref="RareWords"/> words (Warburton 2014).</summary>
    public const int RareOccurrences = 10, RareWords = 4_000_000;

    /// <summary>With fewer words, a single occurrence is already above the limit.</summary>
    public const int FewestWords = RareWords / RareOccurrences;

    public int Segments => Texts.Sum(t => t.Segments);
    public long Words => Texts.Sum(t => t.Words);
    public int SegmentsWithTerms => Texts.Sum(t => t.WithTerms);
    public int Untranslated => Texts.Sum(t => t.Untranslated);

    /// <summary>The segments with the text of an earlier one.  They count like any other.</summary>
    public int Repeated { get; init; }

    /// <summary>The files that can't be read or have no text in the language; those whose document is read already; and the files of other kinds in the folders.</summary>
    public IReadOnlyList<LeftOutText> NotRead { get; init; } = [];
    public IReadOnlyList<LeftOutText> LeftOut { get; init; } = [];
    public IReadOnlyList<(string Extension, int Files)> OtherKinds { get; init; } = [];

    /// <summary>Where the files' locales differ by region from the termbase's, the line that names them.</summary>
    public string? Regions { get; init; }

    /// <summary>The warning for a language whose inflected terms can't be recognised (<see cref="WordForms"/>); empty when there is none.</summary>
    public IReadOnlyList<string> FormWarnings { get; init; } = [];

    /// <summary>Whether the language separates its words, so that they can be counted.</summary>
    public bool WordsCounted { get; init; } = true;

    /// <summary>The termbase's fields for the three categories; null for one it doesn't have.</summary>
    public string? PartOfSpeechField { get; init; }
    public string? SubjectField { get; init; }
    public string? TermTypeField { get; init; }

    public int Never => Entries.Count(e => e.Occurrences == 0);

    /// <summary>The names of the groups by how often an entry is found.</summary>
    public static readonly string[] Frequencies = ["never", "once", "2 to 9 times", "10 to 99 times", "100 times or more"];

    public static string FrequencyOf(int occurrences) => Frequencies[occurrences switch { 0 => 0, 1 => 1, < 10 => 2, < 100 => 3, _ => 4 }];

    /// <summary>How many entries are in each of <see cref="Frequencies"/>.</summary>
    public IReadOnlyList<int> ByFrequency => Frequencies.Select(f => Entries.Count(e => FrequencyOf(e.Occurrences) == f)).ToList();

    public IReadOnlyList<EntryCount> OnlyForbidden => Entries.Where(e => e.OnlyForbidden).OrderByDescending(e => e.Occurrences).ThenBy(e => e.Entry).ToList();

    /// <summary>The forbidden terms the entries have, whether the texts have them or not.</summary>
    public int ForbiddenTerms => Entries.Sum(e => e.Terms.Count(t => t.Status == TermStatus.Forbidden));

    public IReadOnlyList<ForbiddenInUse> Forbidden => Entries.SelectMany(e => e.Terms.Where(t => t.Status == TermStatus.Forbidden && t.Occurrences > 0).Select(t => new ForbiddenInUse(e, t)))
        .OrderByDescending(f => f.Term.Occurrences).ThenBy(f => f.Entry.Entry).ToList();

    /// <summary>The entries the texts have, the most frequent first.</summary>
    public IReadOnlyList<EntryCount> MostFrequent => Entries.Where(e => e.Occurrences > 0).OrderByDescending(e => e.Occurrences).ThenBy(e => e.Entry).ToList();

    /// <summary>Whether there is enough text to tell a rare term from one that isn't.</summary>
    public bool RareGiven => WordsCounted && Words >= FewestWords;

    /// <summary>The most occurrences a rare term has in these texts.</summary>
    public int MostWhenRare => (int)(Words * RareOccurrences / RareWords);

    /// <summary>By term, not by entry: those never found or rare, counted as the termbase has them or with their other forms too.</summary>
    public TermShare RareTerms(bool otherForms)
    {
        var counts = Entries.SelectMany(e => e.Terms).Select(t => otherForms ? t.Occurrences : t.AsItIs).ToList();
        return new TermShare(counts.Count, counts.Count(c => c == 0), RareGiven ? counts.Count(c => c > 0 && c <= MostWhenRare) : 0);
    }

    /// <summary>By the words in an entry's shortest term, and by how many terms it has.</summary>
    public IReadOnlyList<EntryGroup> ByWords => BySize(e => e.ShortestWords, "word");
    public IReadOnlyList<EntryGroup> ByTerms => BySize(e => e.Terms.Count, "term");

    private List<EntryGroup> BySize(Func<EntryCount, int> size, string what) => Entries.GroupBy(e => Math.Min(size(e), 5)).OrderBy(g => g.Key)
        .Select(g => EntryGroup.Of(g.Key == 1 ? $"1 {what}" : string.Create(CultureInfo.InvariantCulture, $"{g.Key}{(g.Key == 5 ? " or more" : "")} {what}s"), g.ToList())).ToList();

    /// <summary>
    /// The entries whose every term has a sign, so that the texts can't have the entry without it, each beside all the other entries.
    /// </summary>
    public IReadOnlyList<(EntryGroup With, EntryGroup Others)> BySign => new (string Name, Func<char, bool> Is)[]
        {
            ("a capital letter", char.IsUpper), ("a digit", char.IsDigit), ("a bracket, slash or comma", c => "()[]{}/\\,".Contains(c, StringComparison.Ordinal)),
        }.Select(s =>
        {
            var split = Entries.ToLookup(e => e.Terms.SelectMany(t => t.Spellings).All(t => t.Any(s.Is)));
            return (EntryGroup.Of(s.Name, split[true].ToList()), EntryGroup.Of("the others", split[false].ToList()));
        }).ToList();

    /// <summary>By the values of a field, the most entries first.  An entry with several values is in each of their groups.</summary>
    public IReadOnlyList<EntryGroup> ByValue(Func<EntryCount, IReadOnlyList<string>> values) => Entries
        .SelectMany(e => values(e).DefaultIfEmpty("").Select(v => (Value: v, Entry: e))).GroupBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
        .Select(g => EntryGroup.Of(g.Key.Length == 0 ? "(none)" : g.Key, g.Select(x => x.Entry).ToList()))
        .OrderByDescending(g => g.Entries).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>
/// Checks a termbase against a collection of texts in one of its languages (#122): how often the texts have each entry's
/// terms, and which entries they never have.  A term is found as <see cref="DocumentCheck"/> finds it
/// (<see cref="DocumentCheck.Places"/>), and every occurrence counts, not only the segments.  The texts
/// (<see cref="Texts"/>) are read one at a time, and the entries are looked for in each on several threads.
/// <para>
/// Where one of an entry's terms is inside a longer one of the same entry (ink in printing ink), the place is the longer
/// one's, so that a preferred term doesn't count as the forbidden one inside it, and no place counts twice for an entry.
/// </para>
/// </summary>
public static class TermbaseCheck
{
    /// <summary>Languages written without spaces between words, whose words can't be counted.</summary>
    private static readonly HashSet<string> WithoutSpaces = new(StringComparer.OrdinalIgnoreCase) { "zh", "ja", "th", "lo", "km", "my" };

    public static TermbaseCheckResult Run(string termbasePath, IReadOnlyList<string> texts, string language, CancellationToken cancel = default)
    {
        DocumentCheck.TermbaseMustExist(termbasePath);
        if (string.IsNullOrWhiteSpace(language))
            throw new CheckException("The language of the texts is needed: its name in the termbase (English), its locale (EN-GB) or a language code (en).");
        if (!texts.Any(t => !string.IsNullOrWhiteSpace(t)))
            throw new CheckException("Give at least one text: the full path of a file, a folder, or a Trados Studio project or package.");

        using var termbase = TtbTermbase.Open(termbasePath, readOnly: true);
        var index = DocumentCheck.Language(termbase, language);
        var culture = DocumentCheck.CultureOf(index.Locale) ?? CultureInfo.InvariantCulture;
        var stemmer = Stemmers.For(culture);
        var threads = new ParallelOptions { CancellationToken = cancel };

        string? FieldOf(DataCategory category) => termbase.Definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == category)?.Name;
        var (status, partOfSpeech, subject, termType) = (FieldOf(DataCategories.AdministrativeStatus), FieldOf(DataCategories.PartOfSpeech),
            FieldOf(DataCategories.SubjectField), FieldOf(DataCategories.TermType));
        var ids = termbase.EntryIds();
        var read = new Counted?[ids.Count];
        Parallel.For(0, ids.Count, threads, i =>
        {
            // The text is read here and made an entry outside the termbase's lock.
            if (termbase.GetStoredText(ids[i]) is not { } stored) return;
            var entry = Entry.FromStored(stored);
            var terms = TargetOnlyCheck.Statuses(entry, index.Name, status);
            if (terms.Count == 0) return;
            read[i] = new Counted(ids[i], terms, culture, stemmer)
            {
                PartsOfSpeech = Values(entry, index.Name, partOfSpeech), SubjectFields = Values(entry, index.Name, subject), TermTypes = Values(entry, index.Name, termType),
            };
        });
        var entries = read.OfType<Counted>().ToList();
        if (entries.Count == 0) throw new CheckException($"The termbase has no terms in {DocumentCheck.Name(index)}.");

        // A folder can have thousands of files: only the entries a text can have are looked for in it.
        var byWord = entries.SelectMany(e => e.Words.Select(w => (Word: w, Entry: e))).ToLookup(x => x.Word, x => x.Entry, StringComparer.Ordinal);
        var anyText = entries.Where(e => e.InAnyText).ToList();
        var folded = entries.Any(e => e.NeedsFolded);

        var collection = new Texts(texts, DocumentCheck.Wanted(language, index));
        var figures = new List<CheckedText>();
        var locales = new List<string>();
        var different = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in collection.Read(cancel))
        {
            var search = new Search(text, culture, stemmer, folded);
            Parallel.ForEach(anyText.Concat(search.Postings.Keys.SelectMany(w => byWord[w])).Distinct().ToList(), threads, e => e.Count(search));
            different.UnionWith(text.Segments.Select(s => s.Text));
            figures.Add(new CheckedText(text.Name, text.Segments.Count, text.Segments.Sum(s => (long)TermKey.Words(s.Text).Count), search.WithTerms, text.Untranslated));
            if (text.Locale is not null) locales.Add(text.Locale);
        }
        if (figures.Count == 0)
            throw new CheckException($"There is no text in {DocumentCheck.Name(index)} to check.  {string.Join("  ", collection.NotRead.Take(5).Select(n => $"{n.Name}: {n.Reason}"))}{(collection.NotRead.Count > 5 ? $"  And {collection.NotRead.Count - 5} more." : "")}".TrimEnd());

        return new TermbaseCheckResult(termbasePath, DocumentCheck.Name(index), texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).ToList(), figures, ids.Count,
            entries.Select(e => e.Result()).ToList())
        {
            Repeated = figures.Sum(f => f.Segments) - different.Count,
            NotRead = collection.NotRead, LeftOut = collection.LeftOut, OtherKinds = collection.OtherKinds,
            Regions = Regions(locales, index), FormWarnings = WordForms.Of(WordForms.Alone(index)),
            WordsCounted = !WithoutSpaces.Contains(culture.TwoLetterISOLanguageName),
            PartOfSpeechField = partOfSpeech, SubjectField = subject, TermTypeField = termType,
        };
    }

    /// <summary>An entry's values of a field, at any level: the entry's, the language's and its terms'.</summary>
    private static List<string> Values(Entry entry, string language, string? field)
    {
        if (field is null) return [];
        var group = entry.Language(language);
        return entry.Fields.Concat(group?.Fields ?? []).Concat(group?.Terms.SelectMany(t => t.Fields) ?? [])
            .Where(f => f.Type == field).Select(f => string.Join(' ', f.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string? Regions(IReadOnlyList<string> locales, TermIndex index)
    {
        var others = locales.Where(l => Inputs.Regions(l, null, index, null) is not null).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return others.Count == 0 ? null : $"Regions differ: there are texts in {string.Join(", ", others)}; the termbase has {index.Locale}.  Terms were matched by language.";
    }

    /// <summary>One text, ready to be searched: its words' index and, for terms that aren't found by their words, its folded segments.</summary>
    private sealed class Search
    {
        private readonly bool[] _withTerms;

        public Search(ReadText text, CultureInfo culture, Stemmer? stemmer, bool folded)
        {
            Text = text;
            Culture = culture;
            Stemmer = stemmer;
            Segments = text.Segments.Select(s => s.Text).ToList();
            Postings = DocumentCheck.Index(Segments, culture, stemmer);
            Folded = folded ? Segments.AsParallel().AsOrdered().Select(s => TermKey.Fold(s, culture, matchAccents: true, compact: false).Text).ToArray() : [];
            _withTerms = new bool[Segments.Count];
        }

        public ReadText Text { get; }
        public CultureInfo Culture { get; }
        public Stemmer? Stemmer { get; }
        public IReadOnlyList<string> Segments { get; }
        public Dictionary<string, HashSet<int>> Postings { get; }
        public string[] Folded { get; }
        public int WithTerms => _withTerms.Count(w => w);

        /// <summary>Several entries can be in a segment, on several threads: each only ever sets it.</summary>
        public void Covers(int segment) => _withTerms[segment] = true;

        public FirstPlace Place(int segment) => new(Text.Name, Text.Segments[segment].Location, Segments[segment]);
    }

    /// <summary>Terms of an entry that are counted together: the spellings of one term, those that are forbidden apart.</summary>
    private sealed class CountedTerm(string term, TermStatus status)
    {
        public List<string> Spellings { get; } = [term];
        public TermStatus Status { get; } = status;
        public int AsItIs, OtherForm, Segments, Texts;
        public FirstPlace? First;

        public TermCount Result() => new(Spellings[0], Spellings, Status, AsItIs, OtherForm, Segments, Texts, First);
    }

    /// <summary>
    /// A term with all its spellings (<see cref="DocumentCheck.Spellings"/>), and what it needs in a text before it is looked
    /// for there: each spelling's words.  Looking each term up in full in every text would take most of the time.
    /// </summary>
    private sealed class Group
    {
        private readonly List<string[]> _words;
        private readonly string[] _keys;

        public Group(List<string> spellings, IReadOnlyDictionary<string, CountedTerm> terms, CultureInfo culture, Stemmer? stemmer)
        {
            Spellings = spellings;
            Terms = spellings.Select(s => terms[s]).ToList();
            _keys = spellings.Select(s => TermKey.Fold(s, culture, matchAccents: true, compact: false).Text.Trim()).ToArray();
            _words = _keys.Select(k => TermKey.Words(k).Select(w => k.Substring(w.Start, w.Length)).Select(w => stemmer?.Stem(w) ?? w).Distinct().ToArray()).ToList();
            // Without words of its own to look up, a term is found only where the folded text has it (DocumentCheck.Find).
            ByText = _words.Zip(_keys).All(x => x.First.Length == 0 || (stemmer is null && TermKey.HasUnspacedScript(x.Second)));
            InAnyText = _words.Zip(_keys).Any(x => x.First.Length == 0 || TermKey.HasUnspacedScript(x.Second));
        }

        public List<string> Spellings { get; }
        public List<CountedTerm> Terms { get; }
        public bool ByText { get; }

        /// <summary>Whether its words can't tell which texts it can be in.  Otherwise it needs one of <see cref="Words"/>: each spelling's longest.</summary>
        public bool InAnyText { get; }
        public IEnumerable<string> Words => _words.Select(w => w.MaxBy(x => x.Length)!);

        /// <summary>The segments the term is in, as every check finds them.</summary>
        public IEnumerable<int> Places(Search text)
        {
            if (!ByText)
                return InAnyText || _words.Any(w => w.All(text.Postings.ContainsKey))
                    ? DocumentCheck.Places(Spellings, text.Segments, text.Postings, text.Culture, text.Stemmer).Select(p => p.Segment) : [];
            var may = Enumerable.Range(0, text.Folded.Length).Where(i => _keys.Any(k => text.Folded[i].Contains(k, StringComparison.Ordinal))).ToList();
            return may.Count == 0 ? [] : DocumentCheck.Places(Spellings, may.Select(i => text.Segments[i]).ToList(), text.Postings, text.Culture, text.Stemmer).Select(p => may[p.Segment]);
        }
    }

    /// <summary>A place of a term in a segment.</summary>
    private readonly record struct Span(int Start, int End, bool AsItIs, CountedTerm Term);

    /// <summary>An entry and its counts so far.  One thread at a time counts it, so that nothing needs a lock.</summary>
    private sealed class Counted
    {
        private readonly int _entry;
        private readonly List<CountedTerm> _terms = [];
        private readonly List<Group> _groups = [];
        private readonly int _shortestWords;
        private int _segments, _texts;
        private FirstPlace? _first;

        public Counted(int entry, IReadOnlyList<(string Term, TermStatus Status)> terms, CultureInfo culture, Stemmer? stemmer)
        {
            _entry = entry;
            var statusOf = terms.ToDictionary(t => t.Term, t => t.Status, StringComparer.Ordinal);
            foreach (var spellings in DocumentCheck.Spellings(terms.Select(t => t.Term).ToList(), culture))
            {
                // A forbidden spelling is a term of its own beside the others: log-in forbidden, log in preferred.
                var bySpelling = new Dictionary<string, CountedTerm>(StringComparer.Ordinal);
                foreach (var same in spellings.GroupBy(s => statusOf[s] == TermStatus.Forbidden))
                {
                    var term = new CountedTerm(same.First(), same.Min(s => statusOf[s]));
                    term.Spellings.AddRange(same.Skip(1));
                    foreach (var s in same) bySpelling[s] = term;
                    _terms.Add(term);
                }
                _groups.Add(new Group(spellings, bySpelling, culture, stemmer));
            }
            _shortestWords = terms.Min(t => Math.Max(1, TermKey.Words(t.Term).Count));
        }

        public required IReadOnlyList<string> PartsOfSpeech { get; init; }
        public required IReadOnlyList<string> SubjectFields { get; init; }
        public required IReadOnlyList<string> TermTypes { get; init; }

        public bool NeedsFolded => _groups.Any(g => g.ByText);
        public bool InAnyText => _groups.Any(g => g.InAnyText);

        /// <summary>The words of which a text needs one to have the entry; none when that can't be told.</summary>
        public IEnumerable<string> Words => InAnyText ? [] : _groups.SelectMany(g => g.Words).Distinct(StringComparer.Ordinal);

        public void Count(Search text)
        {
            var places = new SortedDictionary<int, List<Group>>();
            foreach (var group in _groups)
                foreach (var i in group.Places(text))
                {
                    if (!places.TryGetValue(i, out var there)) places[i] = there = [];
                    there.Add(group);
                }
            if (places.Count == 0) return;

            _texts++;
            _segments += places.Count;
            _first ??= text.Place(places.First().Key);
            var inText = new HashSet<CountedTerm>();
            foreach (var (i, groups) in places)
            {
                text.Covers(i);
                foreach (var spans in InSegment(text.Segments[i], groups, text.Culture, text.Stemmer).GroupBy(s => s.Term))
                {
                    var term = spans.Key;
                    var asItIs = spans.Count(s => s.AsItIs);
                    term.AsItIs += asItIs;
                    term.OtherForm += spans.Count() - asItIs;
                    term.Segments++;
                    term.First ??= text.Place(i);
                    if (inText.Add(term)) term.Texts++;
                }
            }
        }

        public EntryCount Result() => new(_entry, _terms.Select(t => t.Result()).ToList(), _segments, _texts, _first)
        {
            ShortestWords = _shortestWords, PartsOfSpeech = PartsOfSpeech, SubjectFields = SubjectFields, TermTypes = TermTypes,
        };
    }

    /// <summary>
    /// Each place the entry's terms are in a segment, one inside another left out: the longest counts, then the one as it
    /// is, then the preferred one.
    /// </summary>
    private static List<Span> InSegment(string text, List<Group> groups, CultureInfo culture, Stemmer? stemmer)
    {
        var all = new List<Span>();
        foreach (var group in groups)
        {
            var found = new Dictionary<(int Start, int End), (bool AsItIs, List<int> Spellings)>();
            void Add(int spelling, Stemmer? by, bool asItIs)
            {
                foreach (var place in DocumentCheck.Occurrences(text, group.Spellings[spelling], culture, by))
                {
                    if (!found.TryGetValue(place, out var had)) had = (false, []);
                    if (!had.Spellings.Contains(spelling)) had.Spellings.Add(spelling);
                    found[place] = (had.AsItIs || asItIs, had.Spellings);
                }
            }
            for (var s = 0; s < group.Spellings.Count; s++)
            {
                Add(s, DocumentCheck.AsItIs(group.Spellings[s], culture), asItIs: true);
                if (stemmer is not null) Add(s, stemmer, asItIs: false);
            }
            all.AddRange(found.Select(f => new Span(f.Key.Start, f.Key.End, f.Value.AsItIs, Written(text[f.Key.Start..f.Key.End], group, f.Value.Spellings))));
        }
        var spans = new List<Span>();
        foreach (var span in all.OrderByDescending(s => s.End - s.Start).ThenByDescending(s => s.AsItIs).ThenBy(s => s.Term.Status))
            if (!spans.Any(s => s.Start <= span.Start && s.End >= span.End)) spans.Add(span);
        return spans;
    }

    /// <summary>
    /// The term a place is of when a forbidden spelling and another one are found there: the spelling the text has, by its
    /// case and separators, then whatever its case.  Where neither tells, the forbidden one, as in
    /// <see cref="TargetOnlyCheck"/>.
    /// </summary>
    private static CountedTerm Written(string found, Group group, List<int> spellings)
    {
        if (spellings.Select(s => group.Terms[s]).Distinct().Count() == 1) return group.Terms[spellings[0]];
        var written = spellings.Where(s => found.StartsWith(group.Spellings[s], StringComparison.Ordinal)).ToList();
        if (written.Count == 0) written = spellings.Where(s => found.StartsWith(group.Spellings[s], StringComparison.OrdinalIgnoreCase)).ToList();
        var terms = (written.Count == 0 ? spellings : written).Select(s => group.Terms[s]).ToList();
        return terms.FirstOrDefault(t => t.Status == TermStatus.Forbidden) ?? terms[0];
    }
}
