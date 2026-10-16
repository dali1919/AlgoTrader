using Microsoft.Data.Sqlite;

namespace AlgoTrader.Testing;

public static class SqliteCrashWorker
{
    public static Task Main(string[] args)
    {
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, name) =>
            context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, name.Name + ".dll"));
        return HoldTransactionAsync(args[0], args[1]);
    }

    private static async Task HoldTransactionAsync(string path, string signal)
    {
        var options = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false };
        await using var connection = new SqliteConnection(options.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=DELETE; PRAGMA cache_size=10;";
        await command.ExecuteNonQueryAsync();
        await using var transaction = connection.BeginTransaction();
        command.Transaction = transaction;
        command.CommandText = "UPDATE recovery_evidence SET value=randomblob(4096)";
        await command.ExecuteNonQueryAsync();
        // Dirty pages spill before acknowledgement; the parent kills only this child process.
        await File.WriteAllTextAsync(signal, "uncommitted");
        await Task.Delay(Timeout.Infinite);
    }
}
