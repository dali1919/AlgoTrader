using AlgoTrader.Application.Ports;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class SelectedProviderCollectionTests
{
    [Test]
    public async Task PersistAsync_SelectedProvider_MacroNewsAndArchiveReadsShareOwnerAcrossRestart()
    {
        await using var database = SqliteTestDatabase.Create($"ProviderRoot/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create($"SelectedDomains/{Guid.NewGuid():N}");
        var domains = SpecialistDatabaseOptions.Create(Path.GetDirectoryName(selected.DatabasePath)!);
        var date = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var restart = 0; restart < 2; restart++)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
            builder.Services.AddSingleton<ISpecialistPersistenceProvider>(new SqliteSpecialistPersistenceProvider(domains));
            await HostServiceRegistration.RegisterAsync(builder);
            await using var app = builder.Build();
            await HostApplicationInitializer.InitializeAsync(app);
            var data = app.Services.GetRequiredService<IDataHubStore>();

            var macroRows = await data.PersistMacroAsync([new("REVIEW", new(2019, 12, 1), 1, date, "official")], CancellationToken.None);
            var newsRows = await data.PersistNewsAsync([new("selected-news", "Retained news title", "https://example.org/news", "source", date.ToString("O"), date.ToString("O"), "query")], CancellationToken.None);

            Assert.That(macroRows, Is.EqualTo(restart == 0 ? 1 : 0));
            Assert.That(newsRows, Is.EqualTo(restart == 0 ? 1 : 0));
            var native = await app.Services.GetRequiredService<IMacroVintageReader>().ReadVintagesAsync("REVIEW", DateTimeOffset.UtcNow, "HistoricalReconstruction", CancellationToken.None);
            Assert.That(native, Has.Length.EqualTo(1));
            Assert.That((await app.Services.GetRequiredService<INativeSourceVersionReader>().GetMacroAsync(native[0].VersionId, CancellationToken.None)).Series, Is.EqualTo("REVIEW"));
            Assert.That(await app.Services.GetRequiredService<IMacroVintageStore>().ReadAsync("REVIEW", date.AddDays(1), CancellationToken.None), Has.Length.EqualTo(1));
            Assert.That((await app.Services.GetRequiredService<INewsCandidateStore>().ReadAsync(10, CancellationToken.None)).Single().Id, Is.EqualTo("selected-news"));
            var archive = await app.Services.GetRequiredService<IResearchArchive>().ReadWindowAsync(date, date.AddDays(1), 100, CancellationToken.None);
            Assert.That(archive.Documents.Select(row => row.Text), Does.Contain("Retained news title"));
            var defaults = app.Services.GetRequiredService<SpecialistDatabaseOptions>();
            Assert.That(await HasTableAsync(defaults.Paths[PersistenceDomain.Macro], "external_macro_observations"), Is.False);
            Assert.That(await HasTableAsync(defaults.Paths[PersistenceDomain.News], "external_news_candidates"), Is.False);
            Assert.CatchAsync<OperationCanceledException>(() => data.PersistMacroAsync([], new CancellationToken(true)));
        }
    }

    private static async Task<bool> HasTableAsync(string path, string table)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt64(await command.ExecuteScalarAsync()) != 0;
    }
}
