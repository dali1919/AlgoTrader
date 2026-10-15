using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;

namespace AlgoTrader.Ingestion.Tests;

public class IngestionSmokeTests
{
    [Test]
    public async Task Ingestion_InMemoryZipAndQuotaAndArchive()
    {
        var source = new SourceDocument("id", "mission", "title", "https://example.org", "Rates increased", DateTimeOffset.UtcNow, "hash");

        foreach (var sample in new[]
        {
            ("", "stop"),
            ("Rates increased", "length"),
            ("invented", "stop")
        })
        {
            var payloadObj = new
            {
                choices = new[] { new { finish_reason = sample.Item2, message = new { content = JsonSerializer.Serialize(new { observations = new[] { new { evidence = sample.Item1 } } }) } } },
                usage = new { prompt_tokens = 10, completion_tokens = 5 }
            };
            var payload = JsonSerializer.Serialize(payloadObj);

            using var client = new System.Net.Http.HttpClient(new StaticHandler(Encoding.UTF8.GetBytes(payload)));
            var ai = new OpenAiExtractor(client, "test", "test", 1m, 1m);
            try
            {
                await ai.ExtractAsync(source, CancellationToken.None);
                Assert.Fail("Invalid AI evidence accepted");
            }
            catch (InvalidDataException)
            {
            }
        }

        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "123";
        columns[1] = "20200101";
        columns[56] = "20200102";
        columns[57] = "https://example.org/article";

        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("20200102.export.CSV").Open());
            writer.WriteLine(string.Join('\t', columns));
        }

        var dbPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        try
        {
            using var client = new System.Net.Http.HttpClient(new StaticHandler(zipBytes.ToArray()));
            var adapter = new HistoricalDocumentAdapters(client, new SqliteDocumentCollectionStore("Data Source=" + dbPath), NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapter.InitializeAsync(CancellationToken.None);

            await using (var context = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite("Data Source=" + dbPath).Options))
            {
                await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
                await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
                Assert.That(await context.Instruments.CountAsync(), Is.EqualTo(0));
            }

            var request = new ArchiveImportRequest(new(2020, 1, 2), new(2020, 1, 2));
            var first = await adapter.ImportGdeltDailyAsync(request, CancellationToken.None);
            var second = await adapter.ImportGdeltDailyAsync(request, CancellationToken.None);
            Assert.That(first.Imported, Is.EqualTo(1));
            Assert.That(second.Imported, Is.EqualTo(0));

            Assert.That((await adapter.ReadDocumentsAsync(new(2020, 1, 2, 12, 0, 0, TimeSpan.Zero), 10, CancellationToken.None)).Length, Is.EqualTo(0));
            Assert.That((await adapter.ReadDocumentsAsync(new(2020, 1, 3, 2, 0, 0, TimeSpan.FromHours(2)), 10, CancellationToken.None)).Length, Is.EqualTo(1));

            var budget = new SqliteStore(dbPath);
            await budget.InitializeAsync(CancellationToken.None);
            var quota = new MonthlyDocumentQuota("Data Source=" + dbPath, new DocumentFilterOptions { MaximumDocumentsPerMonth = 1 });
            await quota.InitializeAsync(CancellationToken.None);
            var fake = new FakeExtractor();
            var analysis = new DocumentAnalysisService(fake, budget, quota, new SqliteExtractionCache("Data Source=" + dbPath));

            await analysis.AnalyzeAsync(source, CancellationToken.None);
            await analysis.AnalyzeAsync(source with { Id = "different-id", Url = "https://other.example.org" }, CancellationToken.None);
            Assert.That(fake.Calls, Is.EqualTo(1));
            Assert.That(await quota.GetUsedAsync(CancellationToken.None), Is.EqualTo(1));

            Assert.That(await analysis.AnalyzeAsync(source with { Text = "different text" }, CancellationToken.None), Is.Null);

            var archive = new ResearchArchive("Data Source=" + dbPath);
            await archive.InitializeAsync(CancellationToken.None);
            var at = new DateTimeOffset(2020, 1, 2, 23, 0, 0, TimeSpan.Zero);
            var snapshot = new DocumentSnapshot("article", "https://example.org/article", "Rates increased", "example.org", at, at, at, "archive-capture");
            await archive.SaveAsync(snapshot, CancellationToken.None);
            await archive.SaveAsync(snapshot, CancellationToken.None);
            try
            {
                await archive.SaveAsync(snapshot with { Text = "changed" }, CancellationToken.None);
                Assert.Fail("Snapshot overwritten");
            }
            catch (InvalidOperationException)
            {
            }

            var dataset = await archive.ReadWindowAsync(at.AddDays(-1), at.AddDays(1), 10, CancellationToken.None);
            Assert.That(dataset.Documents.Length, Is.EqualTo(1));
            Assert.That(dataset.Coverage.MetadataExcluded, Is.EqualTo(1));

            Assert.That((await archive.ReadWindowAsync(at.AddDays(-1), at.AddTicks(-1), 10, CancellationToken.None)).Documents.Length, Is.EqualTo(0));

            var market = Enumerable.Range(0, 30).SelectMany(i => new[] { new MarketObservation("A", at.AddDays(i), 100 + i), new MarketObservation("B", at.AddDays(i), 200 - i) }).ToArray();
            var pf = ResearchPortfolioBacktester.Run(market, Array.Empty<WalkForwardPoint>());
            Assert.IsNotNull(pf);

            var feature = DiscoveryLearningPipeline.BuildFeatures(market, Array.Empty<ResearchSignal>(), Array.Empty<string>(), "A", market.Where(x => x.Symbol == "A").Max(x => x.At), 30);
            Assert.That(feature.Length, Is.GreaterThan(0));

        }
        finally
        {
            try { File.Delete(dbPath); } catch { }
        }
    }
}
