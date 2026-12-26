using System.Text;

namespace VocabulaLab.Checks;

/// <summary>Two translations beside a person's (<see cref="BesideReference"/>), as part of a comparison's and of the runs' summary and Markdown.</summary>
public static partial class Report
{
    private const string HigherNote = "That isn't necessarily better: a person writes a pronoun or a shorter form where a machine can repeat the full term.  The reference shows what one person's translation has, not the most that is possible.";

    private const string NoneFoundNote = "None found means that the check found none of the entry's terms: the reference can have a pronoun, another wording, a compound or the term with other words in between, or leave it out.";

    private static void ReferenceSummary(StringBuilder sb, BesideReference? r, string first, string second, (string First, string Second)? names = null, int top = 3)
    {
        if (r is null) return;
        sb.Append(Invariant, $"\nBeside the reference ({first} / {second} / the reference), over {ReferencePairs(r)}{(r.Runs > 1 ? string.Create(Invariant, $", the mean of the {r.Runs} runs") : "")}:\n");
        foreach (var f in r.Figures) sb.Append(Invariant, $"- {f.Name}: {SideBySide(names, Rate(f.First?.Mean), Rate(f.Second?.Mean), Rate(f.Reference))}\n");
        foreach (var line in ReferenceLines(r, first, second, Some, names)) sb.Append("- ").Append(line).Append('\n');
        if (r.Without.Count > 0)
            sb.Append(Invariant, $"- What the reference has there instead{(r.Without.Count > top ? string.Create(Invariant, $", the {top} entries with the most of {r.Without.Count}") : "")}: ")
                .AppendJoin("; ", r.Without.Take(top).Select(e => string.Create(Invariant, $"entry {e.Entry} ({string.Join("; ", e.SourceTerms)} → {string.Join("; ", e.Preferred)}), {Segments(e.Segments.Count)}: {Renderings(e.Instead)}")))
                .Append('.').Append(NoneFound(r)).Append('\n');
    }

    private static void ReferenceMarkdown(StringBuilder sb, BesideReference? r, string first, string second, string level = "##")
    {
        if (r is null) return;
        sb.Append(Invariant, $"{level} Beside the reference\n\nThe shares of the two translations and of the reference, over {ReferencePairs(r)}.");
        if (r.Runs > 1) sb.Append("  Each figure is the mean, the lowest and highest run, and the mean's 95% confidence interval.  The reference's is the mean only: it doesn't vary with the model.");
        sb.Append(Invariant, $"\n\n| | {Cell(Upper(first))} | {Cell(Upper(second))} | Reference |\n|---|---|---|---|\n");
        foreach (var f in r.Figures) sb.Append(Invariant, $"| {f.Name} | {ShareText(f.First)} | {ShareText(f.Second)} | {Rate(f.Reference)} |\n");
        sb.Append('\n');
        foreach (var line in ReferenceLines(r, first, second, all => string.Join(", ", all))) sb.Append("- ").Append(Cell(line)).Append('\n');
        sb.Append('\n');
        if (r.Without.Count == 0) return;
        sb.Append(Invariant, $"{level}# Where the reference has no preferred term\n\n");
        if (NoneFound(r).Length > 0) sb.Append(NoneFoundNote).Append("\n\n");
        sb.Append(Invariant, $"| Entry | Source terms | Preferred target | The reference has instead | Segments | {Cell(Upper(first))} | {Cell(Upper(second))} |\n|---|---|---|---|---|---|---|\n");
        foreach (var e in r.Without)
            sb.Append(Invariant, $"| {e.Entry} | {Cell(string.Join("; ", e.SourceTerms))} | {Cell(string.Join("; ", e.Preferred))} | {Cell(Renderings(e.Instead))} | {Cell(string.Join(", ", e.Segments))} | {e.First} of {e.Pairs} | {e.Second} of {e.Pairs} |\n");
        sb.Append('\n');
    }

    /// <summary>In sentences: the shares above the reference's with both figures, where it has no preferred term, and the segments left out, which <paramref name="list"/> lists.</summary>
    private static IEnumerable<string> ReferenceLines(BesideReference r, string first, string second, Func<IReadOnlyList<string>, string> list,
        (string First, string Second)? names = null)
    {
        static string Mean(Spread s) => s.Mean.ToString("0.#", Invariant);
        // With the figures, as a model that passes this line on can leave out the table above it.
        static string Against(ReferenceFigure f, Spread? share) => $"{Lower(f.Name)} {Rate(share?.Mean)} against {Rate(f.Reference)}";
        var higher = new[]
            {
                (Name: first, Shares: r.Figures.Where(f => f.FirstHigher).Select(f => Against(f, f.First)).ToList()),
                (Name: second, Shares: r.Figures.Where(f => f.SecondHigher).Select(f => Against(f, f.Second)).ToList()),
            }
            .Where(x => x.Shares.Count > 0).Select(x => $"{x.Name} ({string.Join(", ", x.Shares)})").ToList();
        if (higher.Count > 0) yield return $"Higher than the reference: {string.Join("; ", higher)}.  {HigherNote}";
        if (r.Pairs > 0)
        {
            var without = r.Without.Sum(e => e.Segments.Count);
            var pairs = r.Without.Sum(e => e.Pairs);
            yield return without == 0 ? "The reference has a preferred term in every one of these pairs." : string.Create(Invariant,
                $"The reference has no preferred term in {without} of the {r.Pairs} pairs.  In those pairs{(r.Runs > 1 ? string.Create(Invariant, $", the {r.Runs} runs added together") : "")}, the translations have it: {first} {r.Without.Sum(e => e.First)} of {pairs}; {second} {r.Without.Sum(e => e.Second)} of {pairs}.");
        }
        yield return $"{string.Join("; ", r.Added.Select(f => $"{f.Name}{(names is null ? "" : ":")} {SideBySide(names, Mean(f.First!), Mean(f.Second!), string.Create(Invariant, $"{f.Reference:0.#}"))}"))}, in the {Segments(r.Segments)} translated in all three.{(r.Added.Any(f => f.Reference > 0) ? "  A person's translation has such places too." : "")}";
        if (r.Absent.Count + r.Untranslated.Count > 0)
            yield return "Left out of the figures beside the reference, not of the others: " + string.Join("; ", new[]
            {
                r.Absent.Count > 0 ? $"{Segments(r.Absent.Count)} not in the reference ({list(r.Absent)})" : null,
                r.Untranslated.Count > 0 ? $"{Segments(r.Untranslated.Count)} untranslated in the reference ({list(r.Untranslated)})" : null,
            }.OfType<string>()) + ".";
    }

    private static string NoneFound(BesideReference r) => r.Without.Any(e => e.Instead.Renderings.Any(x => x.Term is null)) ? "  " + NoneFoundNote : "";

    private static string ReferencePairs(BesideReference r) => string.Create(Invariant, $"the {r.Pairs} segment and entry pair{(r.Pairs == 1 ? "" : "s")} translated in all three");

    private static string Upper(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static string Lower(string text) => char.ToLowerInvariant(text[0]) + text[1..];
}
