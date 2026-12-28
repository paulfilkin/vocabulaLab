using Microsoft.Data.Sqlite;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Translation;

/// <summary>
/// Writes a copy of a termbase for people, some of whose entries are changed (#140).  Nothing in the file shows which: every
/// entry, term and field has the same date and user name, and the file has no change history, no record of searches and no
/// trace of what was there before.  This is the only thing the Lab writes to a termbase, and always to a new file.
/// </summary>
internal static class TermbaseCopy
{
    /// <summary>The user name every entry of a copy has: nobody's.</summary>
    public const string User = "user";

    /// <summary>
    /// Copies <paramref name="original"/>, which is only read, to <paramref name="copy"/>, a file that doesn't exist yet.
    /// <paramref name="change"/> gets every entry before it is saved.  When something goes wrong, no copy is left.
    /// </summary>
    public static void Write(string original, string copy, Action<Entry> change, DateTime when, CancellationToken cancel)
    {
        var folder = Directory.CreateTempSubdirectory("vocabulaLab-");
        var work = Path.Combine(folder.FullName, "copy.ttb");
        var started = false;
        try
        {
            // SQLite makes the copy, so changes that are still in the original's -wal file come along.
            Vacuum(original, work);
            var incomplete = Prepare(work);
            using (var termbase = TtbTermbase.Open(work))
            {
                foreach (var id in termbase.EntryIds())
                {
                    cancel.ThrowIfCancellationRequested();
                    var entry = termbase.GetEntry(id)!;
                    change(entry);
                    foreach (var history in entry.Xml.Descendants("transacGrp").ToList()) history.Remove();
                    entry.AddTransaction("origination", User, when);
                    // Gives the entry its modification, and every term and field that keeps history both.
                    termbase.UpdateEntry(entry, User, when);
                }
                termbase.Checkpoint();
            }
            // Saving an entry marks it as complete.
            if (incomplete.Count > 0) Execute(work, $"UPDATE mtConcepts SET Incomplete = 1 WHERE ConceptId IN ({string.Join(",", incomplete)})");

            // Taking the name first, so that a file made there in the meantime isn't replaced: SQLite writes into an empty one.
            using (new FileStream(copy, FileMode.CreateNew)) started = true;
            // A file that is written anew has none of the old text in its free pages.
            Vacuum(work, copy);
            // As vocabula makes its termbases.
            Execute(copy, "PRAGMA journal_mode=WAL");
        }
        catch
        {
            if (started) foreach (var file in new[] { copy, copy + "-wal", copy + "-shm" }) File.Delete(file);
            throw;
        }
        finally
        {
            foreach (var file in folder.GetFiles()) file.Delete();
            folder.Delete();
        }
    }

    /// <summary>Removes the change history, the searches and the locks; returns the entries marked as incomplete.</summary>
    private static List<long> Prepare(string path)
    {
        Execute(path, "DROP TABLE IF EXISTS vocabulaHistory; DELETE FROM mtSearchStats; DELETE FROM mtLocks; PRAGMA journal_mode=WAL");
        using var connection = Connect(path, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ConceptId FROM mtConcepts WHERE Incomplete <> 0";
        using var reader = command.ExecuteReader();
        var ids = new List<long>();
        while (reader.Read()) ids.Add(reader.GetInt64(0));
        return ids;
    }

    private static void Vacuum(string from, string to)
    {
        using var connection = Connect(from, SqliteOpenMode.ReadOnly);
        using var command = connection.CreateCommand();
        command.CommandText = "VACUUM INTO $to";
        command.Parameters.AddWithValue("$to", to);
        command.ExecuteNonQuery();
    }

    private static void Execute(string path, string sql)
    {
        using var connection = Connect(path, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = 30 }.ToString());
        connection.Open();
        return connection;
    }
}
