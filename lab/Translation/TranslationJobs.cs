using System.Collections.Concurrent;

namespace VocabulaLab.Translation;

/// <summary>A run working in the background: its ID and folder, the segments done of the total, and its record when finished.</summary>
public sealed class TranslationJob(string id, string folder, PreparedRun run)
{
    private int _done;

    public string Id { get; } = id;
    public string Folder { get; } = folder;
    public PreparedRun Run { get; } = run;
    public int Done => Volatile.Read(ref _done);
    public RunRecord? Record { get; internal set; }
    public string? Error { get; internal set; }
    internal Task? Task { get; set; }

    internal void Progress(int done) => Volatile.Write(ref _done, done);
}

/// <summary>
/// The runs this server has started, by ID.  Each works on its own task until it finishes or the server stops; a
/// run stopped with the server keeps the files it wrote, and its <c>run.json</c> says it was running.
/// </summary>
public static class TranslationJobs
{
    private static readonly ConcurrentDictionary<string, TranslationJob> Jobs = new(StringComparer.OrdinalIgnoreCase);

    public static TranslationJob Start(string id, string folder, PreparedRun run, ModelClient client)
    {
        var job = new TranslationJob(id, folder, run);
        if (!Jobs.TryAdd(id, job)) throw new InvalidOperationException($"There is already a run {id}.");
        job.Task = Task.Run(async () =>
        {
            try { job.Record = await TranslationRun.Execute(run, client, folder, job.Progress).ConfigureAwait(false); }
            catch (Exception ex) { job.Error = ex.Message; }
        });
        return job;
    }

    public static TranslationJob? Find(string id) => Jobs.TryGetValue(id.Trim(), out var job) ? job : null;

    public static IReadOnlyList<TranslationJob> All => Jobs.Values.OrderBy(j => j.Id, StringComparer.Ordinal).ToList();

    /// <summary>Waits for a run to finish (tests).</summary>
    internal static Task Wait(TranslationJob job) => job.Task ?? Task.CompletedTask;
}
