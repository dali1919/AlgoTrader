using AlgoTrader.Application;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteStore(string path) : IRepository, IBudgetGuard
{
    readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = true
    }.ToString();
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteCommandAsync(connection, @"PRAGMA journal_mode=WAL;
 CREATE TABLE IF NOT EXISTS documents(id TEXT PRIMARY KEY,mission TEXT,title TEXT,url TEXT,content TEXT,seen TEXT,hash TEXT);
 CREATE TABLE IF NOT EXISTS signals(id TEXT PRIMARY KEY,document_id TEXT,model TEXT,json TEXT,created TEXT);
 CREATE TABLE IF NOT EXISTS reservations(id TEXT PRIMARY KEY,category TEXT,amount REAL,actual REAL,day TEXT,month TEXT,status TEXT);", cancellationToken);
    }

    static async Task ExecuteCommandAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken, params (string, object)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (key, value) in parameters)
        {
            command.Parameters.AddWithValue(key, value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> SaveDocumentAsync(SourceDocument document, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = @"INSERT OR IGNORE INTO documents VALUES($id,$m,$t,$u,$c,$s,$h)";
        command.Parameters.AddWithValue("$id", document.Id);
        command.Parameters.AddWithValue("$m", document.Mission);
        command.Parameters.AddWithValue("$t", document.Title);
        command.Parameters.AddWithValue("$u", document.Url);
        command.Parameters.AddWithValue("$c", document.Text);
        command.Parameters.AddWithValue("$s", document.FirstSeenAt.ToString("O"));
        command.Parameters.AddWithValue("$h", document.Sha256);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    public async Task SaveSignalAsync(SignalRecord signal, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteCommandAsync(connection, "INSERT INTO signals VALUES($i,$d,$m,$j,$t)", cancellationToken, ("$i", signal.Id), ("$d", signal.DocumentId), ("$m", signal.Model), ("$j", signal.Json), ("$t", signal.CreatedAt.ToString("O")));
    }

    public async Task<IReadOnlyList<SignalRecord>> LatestSignalsAsync(int take, CancellationToken cancellationToken)
    {
        var list = new List<SignalRecord>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,document_id,model,json,created FROM signals ORDER BY created DESC LIMIT $n";
        command.Parameters.AddWithValue("$n", Math.Clamp(take, 1, 100));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), DateTimeOffset.Parse(reader.GetString(4))));
        }

        return list;
    }

    public async Task<IReadOnlyList<SourceDocument>> LatestDocumentsAsync(int take, CancellationToken cancellationToken)
    {
        var list = new List<SourceDocument>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,mission,title,url,content,seen,hash FROM documents ORDER BY seen DESC LIMIT $n";
        command.Parameters.AddWithValue("$n", Math.Clamp(take, 1, 100));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), DateTimeOffset.Parse(reader.GetString(5)), reader.GetString(6)));
        }

        return list;
    }

    public async Task<SourceDocument?> FindDocumentAsync(string id, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,mission,title,url,content,seen,hash FROM documents WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), DateTimeOffset.Parse(reader.GetString(5)), reader.GetString(6)) : null;
    }

    public async Task<bool> HasSignalAsync(string id, string model, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM signals WHERE document_id=$id AND model=$model";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$model", model);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) > 0;
    }

    public decimal MonthlyLimitUsd { get; set; } = 20m;
    public decimal DailyLimitUsd { get; set; } = 1m;

    public async Task<string?> ReserveAsync(string category, decimal maximumUsd, CancellationToken cancellationToken)
    {
        if (maximumUsd <= 0)
        {
            return null;
        }

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteCommandAsync(connection, "BEGIN IMMEDIATE", cancellationToken);
        try
        {
            var (month, day) = await GetTotalsAsync(connection, cancellationToken);
            if (month + maximumUsd > MonthlyLimitUsd || day + maximumUsd > DailyLimitUsd)
            {
                await ExecuteCommandAsync(connection, "ROLLBACK", cancellationToken);
                return null;
            }

            var id = Guid.NewGuid().ToString("N");
            await ExecuteCommandAsync(connection, "INSERT INTO reservations VALUES($id,$cat,$amount,NULL,$day,$month,'reserved')", cancellationToken, ("$id", id), ("$cat", category), ("$amount", (double)maximumUsd), ("$day", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("$month", DateTime.UtcNow.ToString("yyyy-MM")));
            await ExecuteCommandAsync(connection, "COMMIT", cancellationToken);
            return id;
        }
        catch
        {
            await ExecuteCommandAsync(connection, "ROLLBACK", cancellationToken);
            throw;
        }
    }

    static async Task<(decimal month, decimal day)> GetTotalsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = @"SELECT COALESCE(SUM(CASE WHEN month=$m THEN COALESCE(actual,amount) ELSE 0 END),0),COALESCE(SUM(CASE WHEN day=$d THEN COALESCE(actual,amount) ELSE 0 END),0) FROM reservations WHERE status IN ('reserved','settled')";
        command.Parameters.AddWithValue("$m", DateTime.UtcNow.ToString("yyyy-MM"));
        command.Parameters.AddWithValue("$d", DateTime.UtcNow.ToString("yyyy-MM-dd"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (Convert.ToDecimal(reader.GetDouble(0)), Convert.ToDecimal(reader.GetDouble(1)));
    }

    public async Task SettleAsync(string reservationId, decimal actualUsd, CancellationToken cancellationToken)
    {
        if (actualUsd < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(actualUsd));
        }

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteCommandAsync(connection, "UPDATE reservations SET actual=$a,status='settled' WHERE id=$id AND status='reserved'", cancellationToken, ("$a", (double)actualUsd), ("$id", reservationId));
    }

    public async Task<BudgetStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = @"SELECT COALESCE(SUM(CASE WHEN month=$m AND status='settled' THEN actual ELSE 0 END),0),COALESCE(SUM(CASE WHEN month=$m AND status='reserved' THEN amount ELSE 0 END),0),COALESCE(SUM(CASE WHEN day=$d AND status='settled' THEN actual ELSE 0 END),0),COALESCE(SUM(CASE WHEN day=$d AND status='reserved' THEN amount ELSE 0 END),0) FROM reservations";
        command.Parameters.AddWithValue("$m", DateTime.UtcNow.ToString("yyyy-MM"));
        command.Parameters.AddWithValue("$d", DateTime.UtcNow.ToString("yyyy-MM-dd"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new(MonthlyLimitUsd, DailyLimitUsd, Convert.ToDecimal(reader.GetDouble(0)), Convert.ToDecimal(reader.GetDouble(1)), Convert.ToDecimal(reader.GetDouble(2)), Convert.ToDecimal(reader.GetDouble(3)));
    }
}
