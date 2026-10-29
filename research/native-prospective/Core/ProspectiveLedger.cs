using AlgoTrader.MachineLearning;
using Microsoft.Data.Sqlite;

namespace NativeProspective;

public sealed class ProspectiveLedger
{
    private readonly string _connectionString;

    public ProspectiveLedger(string path)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(path), Pooling = false }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=DELETE;
            PRAGMA synchronous=FULL;
            CREATE TABLE IF NOT EXISTS Events (
                Sequence INTEGER PRIMARY KEY, Kind TEXT NOT NULL, EventKey TEXT NOT NULL,
                Payload TEXT NOT NULL, PreviousSha256 TEXT NOT NULL, Sha256 TEXT NOT NULL,
                UNIQUE(Kind, EventKey));
            CREATE TRIGGER IF NOT EXISTS EventsNoUpdate BEFORE UPDATE ON Events
                BEGIN SELECT RAISE(ABORT, 'Immutable prospective events'); END;
            CREATE TRIGGER IF NOT EXISTS EventsNoDelete BEFORE DELETE ON Events
                BEGIN SELECT RAISE(ABORT, 'Immutable prospective events'); END;
            """;
        command.ExecuteNonQuery();
    }

    public ProspectiveEvent[] ReadAll()
    {
        using var connection = Open();
        return Read(connection, null);
    }

    public void Append(string kind, string key, string payload, Action? beforeCommit = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var all = Read(connection, transaction);
        if (all.Any(row => row.Kind == kind && row.Key == key))
        {
            throw new InvalidOperationException("The prospective event is already frozen; use readback instead of replacement.");
        }
        var row = new ProspectiveEvent(all.Length + 1, kind, key, payload, all.LastOrDefault()?.Sha256 ?? string.Empty, string.Empty);
        row = row with { Sha256 = Hash(row) };
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO Events VALUES ($sequence,$kind,$key,$payload,$previous,$hash)";
        command.Parameters.AddWithValue("$sequence", row.Sequence);
        command.Parameters.AddWithValue("$kind", row.Kind);
        command.Parameters.AddWithValue("$key", row.Key);
        command.Parameters.AddWithValue("$payload", row.Payload);
        command.Parameters.AddWithValue("$previous", row.PreviousSha256);
        command.Parameters.AddWithValue("$hash", row.Sha256);
        command.ExecuteNonQuery();
        beforeCommit?.Invoke();
        transaction.Commit();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA synchronous=FULL; PRAGMA busy_timeout=5000;";
        command.ExecuteNonQuery();
        return connection;
    }

    private static string Hash(ProspectiveEvent row) => MlContentIdentity.Compute(row with { Sha256 = string.Empty });

    private static ProspectiveEvent[] Read(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Sequence,Kind,EventKey,Payload,PreviousSha256,Sha256 FROM Events ORDER BY Sequence";
        using var reader = command.ExecuteReader();
        var rows = new List<ProspectiveEvent>();
        while (reader.Read())
        {
            var row = new ProspectiveEvent(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5));
            if (row.Sequence != rows.Count + 1 || row.PreviousSha256 != (rows.LastOrDefault()?.Sha256 ?? string.Empty) || row.Sha256 != Hash(row))
            {
                throw new InvalidDataException("Prospective ledger sequence or content chain is corrupt.");
            }
            rows.Add(row);
        }
        return rows.ToArray();
    }
}
