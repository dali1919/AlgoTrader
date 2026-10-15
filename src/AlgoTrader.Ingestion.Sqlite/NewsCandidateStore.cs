using AlgoTrader.HostV6;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Host;

public sealed class NewsCandidateStore(string connectionString) : INewsCandidateStore
{
    public async Task<IReadOnlyList<NewsCandidate>> ReadAsync(
        int requestedLimit,
        CancellationToken cancellationToken)
    {
        var results = new List<NewsCandidate>();
        await using var database = new SqliteConnection(connectionString);
        await database.OpenAsync(cancellationToken);
        await using var command = database.CreateCommand();
        command.CommandText = """
            SELECT
                id,
                title,
                url,
                source,
                published_utc,
                first_seen_utc,
                search_query
            FROM external_news_candidates
            ORDER BY first_seen_utc DESC
            LIMIT $n;
            """;
        command.Parameters.AddWithValue("$n", Math.Clamp(requestedLimit, 1, 200));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new NewsCandidate(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6)));
        }

        return results;
    }
}
