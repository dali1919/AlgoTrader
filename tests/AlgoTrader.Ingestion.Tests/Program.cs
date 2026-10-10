using System;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Ingestion.Tests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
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

                using var client = new HttpClient(new StaticHandler(Encoding.UTF8.GetBytes(payload)));
                var ai = new OpenAiExtractor(client, "test", "test", 1m, 1m);
                try
                {
                    await ai.ExtractAsync(source, CancellationToken.None);
                    throw new Exception("Invalid AI evidence accepted");
                }
                catch (InvalidDataException)
                {
                }
            }

            // Exercise real archive import with a deterministic in-memory ZIP; no network or billable API.
            var columns = Enumerable.Repeat("", 61).ToArray();
            columns[0] = "123";
            columns[1] = "20200101";
            columns[59] = "20200102";
            columns[60] = "https://example.org/article";

            using var zipBytes = new MemoryStream();
            using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, true))
            {
                using var writer = new StreamWriter(zip.CreateEntry("20200102.export.CSV").Open());
                writer.WriteLine(string.Join('\t', columns));
            }

            var dbPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
            try
            {
                using var client = new HttpClient(new StaticHandler(zipBytes.ToArray()));
                var adapter = new HistoricalDocumentAdapters(client, "Data Source=" + dbPath, NullLogger<HistoricalDocumentAdapters>.Instance);
                await adapter.InitializeAsync(CancellationToken.None);

                // Reproduce auxiliary-tables-before-EF startup and verify repeatability.
                await using (var context = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite("Data Source=" + dbPath).Options))
                {
                    await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
                    await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
                    if (await context.Instruments.CountAsync() != 0)
                        throw new Exception("Bootstrap schema missing");
                }

                var request = new ArchiveImportRequest(new(2020, 1, 2), new(2020, 1, 2));
                var first = await adapter.ImportGdeltDailyAsync(request, CancellationToken.None);
                var second = await adapter.ImportGdeltDailyAsync(request, CancellationToken.None);
                if (first.Imported != 1 || second.Imported != 0)
                    throw new Exception("Archive import not idempotent");

                if ((await adapter.ReadDocumentsAsync(new(2020, 1, 2, 12, 0, 0, TimeSpan.Zero), 10, CancellationToken.None)).Length != 0)
                    throw new Exception("Archive available too early");

                if ((await adapter.ReadDocumentsAsync(new(2020, 1, 3, 2, 0, 0, TimeSpan.FromHours(2)), 10, CancellationToken.None)).Length != 1)
                    throw new Exception("UTC as-of query failed");

                var budget = new SqliteStore(dbPath);
                await budget.InitializeAsync(CancellationToken.None);
                var quota = new MonthlyDocumentQuota("Data Source=" + dbPath, new DocumentFilterOptions { MaximumDocumentsPerMonth = 1 });
                await quota.InitializeAsync(CancellationToken.None);
                var fake = new FakeExtractor();
                var analysis = new DocumentAnalysisService(fake, budget, quota, new SqliteExtractionCache("Data Source=" + dbPath));

                await analysis.AnalyzeAsync(source, CancellationToken.None);
                await analysis.AnalyzeAsync(source with { Id = "different-id", Url = "https://other.example.org" }, CancellationToken.None);
                if (fake.Calls != 1 || await quota.GetUsedAsync(CancellationToken.None) != 1)
                    throw new Exception("Cache charged twice for same model/content");

                if (await analysis.AnalyzeAsync(source with { Text = "different text" }, CancellationToken.None) != null)
                    throw new Exception("Monthly quota exceeded");

                var archive = new ResearchArchive("Data Source=" + dbPath);
                await archive.InitializeAsync(CancellationToken.None);
                var at = new DateTimeOffset(2020, 1, 2, 23, 0, 0, TimeSpan.Zero);
                var snapshot = new DocumentSnapshot("article", "https://example.org/article", "Rates increased", "example.org", at, at, at, "archive-capture");
                await archive.SaveAsync(snapshot, CancellationToken.None);
                await archive.SaveAsync(snapshot, CancellationToken.None);
                try
                {
                    await archive.SaveAsync(snapshot with { Text = "changed" }, CancellationToken.None);
                    throw new Exception("Snapshot overwritten");
                }
                catch (InvalidOperationException)
                {
                }

                var dataset = await archive.ReadWindowAsync(at.AddDays(-1), at.AddDays(1), 10, CancellationToken.None);
                if (dataset.Documents.Length != 1 || dataset.Coverage.MetadataExcluded != 1)
                    throw new Exception("Metadata contaminated research corpus");

                if ((await archive.ReadWindowAsync(at.AddDays(-1), at.AddTicks(-1), 10, CancellationToken.None)).Documents.Length != 0)
                    throw new Exception("Snapshot leaked before availability");

                var market = Enumerable.Range(0, 30).SelectMany(i => new[] { new MarketObservation("A", at.AddDays(i), 100 + i), new MarketObservation("B", at.AddDays(i), 200 - i) }).ToArray();
                var forecasts = new[]
                {
                    new WalkForwardPoint("f", "A", at, at, 0.9, 0.1, false, null, null, Array.Empty<string>()),
                    new WalkForwardPoint("g", "A", at.AddDays(3), at, 0.1, 0.1, false, null, null, Array.Empty<string>())
                };

                var portfolio = ResearchPortfolioBacktester.Run(market, forecasts);
                if (portfolio.RiskManaged.Fills.Any(f => f.At <= at) || !portfolio.RiskManaged.Fills.Any(f => f.Symbol == "A" && f.At == at.AddDays(4)) || portfolio.RiskManaged.Curve.Any(p => p.Cash < -1e-6))
                    throw new Exception("Portfolio timing/reentry/cash violation");

                if (portfolio.BuyAndHold.Costs <= 0 || portfolio.BuyAndHold.Fills.Length != 2)
                    throw new Exception("Passive costs or initial allocation wrong");

                var signals = new[]
                {
                    new ResearchSignal("d", "rates", 1, at, "https://example.org", false, "cluster", new[] { "A" }),
                    new ResearchSignal("future", "rates", 1, at.AddDays(3), "https://example.org", false, null, null)
                };

                var features = DiscoveryLearningPipeline.BuildFeatures(market, signals, new[] { "rates" }, "A", at.AddDays(1));
                var v = features.SingleOrDefault();
                if (v == null)
                    throw new Exception("Feature pipeline failed");

                return 0;
            }
            finally
            {
                if (File.Exists(dbPath))
                    File.Delete(dbPath);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}

