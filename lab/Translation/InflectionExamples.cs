using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vocabula.Terminology.Search.Stemming;
using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>An entry of the text that is also in the examples, with its first source term.</summary>
public sealed record ExampleEntry(int Entry, string Source);

/// <summary>
/// The examples of terms fitted into sentences that <see cref="Condition.Inflected"/> sends (#98), for the prompt, the
/// answer and <c>run.json</c>: the file a person gave, how many examples it has, separated by blank lines, and their text
/// as it is sent.
/// </summary>
public sealed partial record InflectionExamples(string File, int Count, string Text)
{
    /// <summary>The most characters: the examples go with every request, and are meant to be a few.</summary>
    public const int MostCharacters = 4000;

    /// <summary>The entries of the text that are also in the examples: for those, the run partly tests the examples themselves.</summary>
    public IReadOnlyList<ExampleEntry> InText { get; init; } = [];

    /// <summary>Reads the file as it is, but for its line ends and the blank lines round it, and refuses one that can't be sent.</summary>
    internal static InflectionExamples Read(string path)
    {
        path = path.Trim().Trim('"');
        if (!System.IO.File.Exists(path)) throw new CheckException($"There is no file with examples at {path}.");
        var name = Path.GetFileName(path);
        // No text of the most characters is longer than this in UTF-8, so a large file isn't read.
        if (new FileInfo(path).Length > MostCharacters * 4L + 3) throw TooLong(name, null);
        string text;
        try
        {
            using var reader = new StreamReader(path, new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: false);
            text = reader.ReadToEnd().TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException) { throw NotText(name); }
        if (text.Contains('\0')) throw NotText(name);
        text = LineEnds().Replace(text, "\n").Trim();
        if (text.Length == 0) throw new CheckException($"{name} is empty: it needs a few examples of terms fitted into sentences, separated by blank lines.");
        if (text.Length > MostCharacters) throw TooLong(name, text.Length);
        return new(path, BlankLines().Split(text).Length, text);
    }

    private static CheckException NotText(string name) =>
        new($"{name} isn't a plain text file in UTF-8.  Save the examples as a .txt file with the encoding UTF-8.");

    private static CheckException TooLong(string name, int? characters) => new(string.Create(CultureInfo.InvariantCulture,
        $"{name} is too long{(characters is { } n ? $" ({n} characters)" : "")}: the examples can have at most {MostCharacters} characters, as they are sent with every request.  Keep a few."));

    [GeneratedRegex(@"\r\n?")]
    private static partial Regex LineEnds();

    [GeneratedRegex(@"\n(?:[^\S\n]*\n)+")]
    private static partial Regex BlankLines();

    /// <summary>Finds an entry's terms in the examples, line by line, as the checks find them in a text.</summary>
    internal sealed class Finder
    {
        private readonly string[] _lines;
        private readonly CultureInfo _source, _target;
        private readonly Dictionary<string, HashSet<int>> _bySource, _byTarget;

        public Finder(InflectionExamples examples, CultureInfo source, CultureInfo target)
        {
            _lines = examples.Text.Split('\n');
            (_source, _target) = (source, target);
            _bySource = DocumentCheck.Index(_lines, source, Stemmers.For(source));
            _byTarget = DocumentCheck.Index(_lines, target, Stemmers.For(target));
        }

        /// <summary>Whether one of the source terms or of the target terms is there, as it is or inflected.</summary>
        public bool Has(IEnumerable<string> sourceTerms, IEnumerable<string> targetTerms) =>
            sourceTerms.Any(t => In(t, _bySource, _source)) || targetTerms.Any(t => In(t, _byTarget, _target));

        private bool In(string term, Dictionary<string, HashSet<int>> index, CultureInfo culture)
        {
            var (exact, inflected) = DocumentCheck.Find(term, _lines, index, culture, Stemmers.For(culture));
            return exact.Count + inflected.Count > 0;
        }
    }
}
