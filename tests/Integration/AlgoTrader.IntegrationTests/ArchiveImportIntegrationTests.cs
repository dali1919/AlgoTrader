using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public class ArchiveImportIntegrationTests
{
    [Test]
    public async Task ImportGdeltDaily_IdempotentAndQueryable()
    {
        // Prepare deterministic in-memory ZIP
        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "123";
        columns[1] = "20200101";
        columns[56] = "20200102";
        columns[57] = "https://example.org/article";

        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("20200102.export.CSV").Open(), Encoding.UTF8);
            writer.WriteLine(string.Join('\t', columns));
        }

        var dbPath = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid() + ".db");
        try
        {
            using var client = new System.Net.Http.HttpClient(new MockHttpMessageHandler(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.ByteArrayContent(zipBytes.ToArray())
            }));

            var adapter = new HistoricalDocumentAdapters(client, new SqliteDocumentCollectionStore("Data Source=" + dbPath), Microsoft.Extensions.Logging.Abstractions.NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapter.InitializeAsync(System.Threading.CancellationToken.None);

            await using (var context = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite("Data Source=" + dbPath).Options))
            {
                await DatabaseBootstrap.InitializeAsync(context, System.Threading.CancellationToken.None);
                await DatabaseBootstrap.InitializeAsync(context, System.Threading.CancellationToken.None);
                (await context.Instruments.CountAsync()).Should().Be(0);
            }

            var request = new ArchiveImportRequest(new(2020, 1, 2), new(2020, 1, 2));
            var first = await adapter.ImportGdeltDailyAsync(request, System.Threading.CancellationToken.None);
            var second = await adapter.ImportGdeltDailyAsync(request, System.Threading.CancellationToken.None);
            first.Imported.Should().Be(1);
            second.Imported.Should().Be(0);

            (await adapter.ReadDocumentsAsync(new(2020, 1, 2, 12, 0, 0, System.TimeSpan.Zero), 10, System.Threading.CancellationToken.None)).Length.Should().Be(0);
            (await adapter.ReadDocumentsAsync(new(2020, 1, 3, 2, 0, 0, System.TimeSpan.FromHours(2)), 10, System.Threading.CancellationToken.None)).Length.Should().Be(1);
        }
        finally
        {
            try { File.Delete(dbPath); } catch { }
        }
    }
}
