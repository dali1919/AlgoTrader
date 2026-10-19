# ⚡ QUICK WINS - ALGOTRADER (Actions Immédiates < 1 semaine)

> Historical audit/planning record. For current implementation and accepted Lot 1/Lot 2 scope, use the [project README](README.md), [documentation index](docs/README.md) and [qualification status](docs/certification/README.md). Earlier scores, proposed work and test counts below are not the current release decision.

## 1. Ajout d'un Health Check Budget (30 min)

**Fichier:** `src/AlgoTrader.Infrastructure/HealthChecks/BudgetHealthCheck.cs`

```csharp
using Microsoft.Extensions.Diagnostics.HealthChecks;
using AlgoTrader.Application;

namespace AlgoTrader.Infrastructure;

public class BudgetHealthCheck : IHealthCheck
{
	private readonly IBudgetGuard _budgetGuard;

	public BudgetHealthCheck(IBudgetGuard budgetGuard)
	{
		_budgetGuard = budgetGuard;
	}

	public async Task<HealthCheckResult> CheckHealthAsync(
		HealthCheckContext context,
		CancellationToken cancellationToken = default)
	{
		var status = await _budgetGuard.GetStatusAsync(cancellationToken);

		var percentMonthly = (status.MonthUsedUsd / status.MonthlyLimitUsd) * 100;
		var percentDaily = (status.TodayUsedUsd / status.DailyLimitUsd) * 100;

		var data = new Dictionary<string, object>
		{
			{ "MonthlyPercent", Math.Round(percentMonthly, 2) },
			{ "DailyPercent", Math.Round(percentDaily, 2) },
			{ "MonthlyUsed", status.MonthUsedUsd },
			{ "MonthlyLimit", status.MonthlyLimitUsd },
			{ "DailyUsed", status.TodayUsedUsd },
			{ "DailyLimit", status.DailyLimitUsd }
		};

		if (percentMonthly >= 100 || percentDaily >= 100)
			return HealthCheckResult.Unhealthy(
				$"Budget exhausted: Monthly {percentMonthly:F1}%, Daily {percentDaily:F1}%",
				data: data);

		if (percentMonthly >= 80 || percentDaily >= 80)
			return HealthCheckResult.Degraded(
				$"Budget warning: Monthly {percentMonthly:F1}%, Daily {percentDaily:F1}%",
				data: data);

		return HealthCheckResult.Healthy(
			$"Budget OK: Monthly {percentMonthly:F1}%, Daily {percentDaily:F1}%",
			data: data);
	}
}
```

**Intégration dans Program.cs:**
```csharp
// src/AlgoTrader.Host/Program.cs, ligne ~33
builder.Services.AddHealthChecks()
	.AddCheck<TradingDbHealthCheck>("trading-database")
	.AddCheck<BudgetHealthCheck>("budget");  // ✅ Ajout

// ...
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/live", new HealthCheckOptions 
{ 
	Predicate = r => r.Name is "budget" or "trading-database" 
});
```

**Test:**
```bash
curl http://localhost:5080/health/live
# Response:
# {"status":"Healthy","checks":{"budget":{"status":"Healthy","data":{...}}}}
```

---

## 2. Activer Swagger/OpenAPI (45 min)

**Package:** Ajout NuGet
```bash
dotnet add src/AlgoTrader.Host package Swashbuckle.AspNetCore --version 6.4.0
```

**Configuration dans Program.cs:**
```csharp
// AVANT app.Run()
if (app.Environment.IsDevelopment())
{
	app.UseSwagger();
	app.UseSwaggerUI(c =>
	{
		c.SwaggerEndpoint("/swagger/v1/swagger.json", "AlgoTrader API v1");
		c.RoutePrefix = string.Empty;  // Swagger at root
	});
}

builder.Services.AddSwaggerGen(c =>
{
	c.SwaggerDoc("v1", new() 
	{ 
		Title = "AlgoTrader API", 
		Version = "v1",
		Description = "Quantitative research & backtesting platform"
	});
});
```

**Accès:**
```
http://localhost:5080/swagger/ui
```

---

## 3. Logging Structuré avec Tags (1 heure)

**Extension pour logs JSON:**
```csharp
// src/AlgoTrader.Infrastructure/Logging/LoggerExtensions.cs

using Microsoft.Extensions.Logging;
using System;

namespace AlgoTrader.Infrastructure.Logging;

public static class LoggerExtensions
{
	public static void LogResearchPipelineStart(
		this ILogger logger,
		string topic,
		string query,
		int maxResults)
	{
		logger.LogInformation(
			"ResearchPipeline starting: topic={Topic}, query={Query}, maxResults={MaxResults}",
			topic, query, maxResults);
	}

	public static void LogResearchPipelineComplete(
		this ILogger logger,
		string topic,
		int searches,
		int documents,
		int extracted,
		TimeSpan duration)
	{
		logger.LogInformation(
			"ResearchPipeline completed: topic={Topic}, searches={SearchCount}, documents={DocumentCount}, extracted={ExtractedCount}, duration={Duration}ms",
			topic, searches, documents, extracted, duration.TotalMilliseconds);
	}

	public static void LogBudgetReserved(
		this ILogger logger,
		string category,
		decimal amount,
		string reservationId)
	{
		logger.LogInformation(
			"Budget reserved: category={Category}, amount={Amount}USD, id={ReservationId}",
			category, amount, reservationId);
	}

	public static void LogBudgetLimitReached(
		this ILogger logger,
		string category,
		string period,  // "daily" | "monthly"
		decimal used,
		decimal limit)
	{
		logger.LogWarning(
			"Budget limit reached: category={Category}, period={Period}, used={Used}USD, limit={Limit}USD",
			category, period, used, limit);
	}
}
```

**Usage dans ResearchPipeline:**
```csharp
// src/AlgoTrader.Application/ResearchPipeline.cs

public sealed class ResearchPipeline(...)
{
	public async Task<PipelineRunReport> RunAsync(ResearchMission mission, CancellationToken cancellationToken)
	{
		logger.LogResearchPipelineStart(mission.Name, mission.Query, mission.MaxResults);
		var sw = System.Diagnostics.Stopwatch.StartNew();

		try
		{
			// ... existing logic ...

			sw.Stop();
			logger.LogResearchPipelineComplete(
				mission.Name, 
				searches: 1,
				documents: documents,
				extracted: extracted,
				sw.Elapsed);

			return new PipelineRunReport(1, documents, extracted, skipped);
		}
		catch (Exception ex)
		{
			sw.Stop();
			logger.LogError(ex, 
				"ResearchPipeline failed: topic={Topic}, duration={Duration}ms",
				mission.Name, sw.ElapsedMilliseconds);
			throw;
		}
	}
}
```

---

## 4. Ajout de Version API Endpoint (30 min)

**Fichier:** `src/AlgoTrader.Host/Endpoints/VersionEndpoint.cs`

```csharp
namespace AlgoTrader.Host.Endpoints;

public static class VersionEndpoint
{
	public static void MapVersionEndpoint(this WebApplication app)
	{
		app.MapGet("/api/version", () =>
		{
			var assembly = typeof(Program).Assembly;
			var version = assembly.GetName().Version?.ToString() ?? "unknown";
			var buildTime = System.Reflection.Assembly.GetExecutingAssembly()
				.GetLinkerTimestamp();

			return Results.Ok(new
			{
				version = version,
				buildTime = buildTime,
				environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "unknown",
				net = "net8.0"
			});
		});
	}
}

public static class AssemblyExtensions
{
	public static DateTime GetLinkerTimestamp(this System.Reflection.Assembly assembly)
	{
		const string resourceName = "AlgoTrader.Host.BuildTime.txt";
		var resource = assembly.GetManifestResourceStream(resourceName);
		if (resource == null)
			return DateTime.UtcNow;

		using var reader = new System.IO.StreamReader(resource);
		return DateTime.TryParse(reader.ReadToEnd(), out var dt) ? dt : DateTime.UtcNow;
	}
}
```

**Dans Program.cs:**
```csharp
app.MapVersionEndpoint();
```

**Test:**
```bash
curl http://localhost:5080/api/version
# {"version":"1.0.0.0","buildTime":"2025-01-15T10:30:00Z","environment":"Development","net":"net8.0"}
```

---

## 5. Ajout d'un Test Basique de Lookahead (1 heure)

**Fichier:** `tests/AlgoTrader.DiscoveryLearning.SmokeTests/LookaheadValidationTests.cs`

```csharp
using NUnit.Framework;
using AlgoTrader.Prediction;
using System;
using System.Linq;
using System.Collections.Generic;

namespace AlgoTrader.DiscoveryLearning.SmokeTests;

[TestFixture]
public class LookaheadValidationTests
{
	[Test]
	public void DiscoveryLearningPipeline_ShouldNotIncludeTestDataInTraining()
	{
		// Arrange
		var cutoff = new DateTimeOffset(2024, 6, 30, 23, 59, 59, TimeSpan.Zero);
		var trainCutoff = cutoff.AddDays(-30);

		var observations = GeneratePrices(cutoff.AddDays(-100), cutoff, 100);
		var documents = GenerateDocuments(cutoff.AddDays(-90), cutoff, 50);

		var settings = new LearningSettings
		{
			MaxAssets = 3,
			PrecursorDays = 30,
			ForecastDays = 5,
			StepDays = 5,
			EmbargoDays = 5,
			MinimumTrainingRows = 30,
			FrozenTrainingCutoff = trainCutoff  // ✅ FROZEN
		};

		// Act
		var report = DiscoveryLearningPipeline.Run(
			observations, documents, cutoff, settings);

		// Assert
		Assert.That(report.PhaseARetrospective, Is.Not.Null, 
			"Phase A should complete");

		// Verify all retrospective documents are BEFORE first shock
		var shocks = report.PhaseARetrospective.Shocks;
		Assert.That(shocks, Is.Not.Empty, "Should detect shocks");

		foreach (var shock in shocks)
		{
			// Documents preceding this shock must be before shock date
			var precedingDocs = report.PhaseARetrospective.Cases
				.Where(c => c.Symbol == shock.Symbol)
				.SelectMany(c => c.EvidenceDocuments)
				.Distinct()
				.ToArray();

			var docsBeforeShock = documents
				.Where(d => d.FirstSeenAt < shock.At)
				.Select(d => d.Id)
				.ToHashSet();

			foreach (var docId in precedingDocs)
			{
				Assert.That(docsBeforeShock.Contains(docId), Is.True,
					$"Evidence document {docId} must appear before shock at {shock.At}");
			}
		}

		// Verify training cutoff is respected
		if (report.PhaseB is not null)
		{
			var phaseBDates = report.PhaseB
				.SelectMany(f => f.Forecasts.Select(p => p.AsOf))
				.Distinct()
				.ToArray();

			foreach (var date in phaseBDates)
			{
				Assert.That(date, Is.GreaterThan(trainCutoff),
					$"Phase B prediction at {date} should be after frozen cutoff {trainCutoff}");
			}
		}
	}

	private static List<MarketObservation> GeneratePrices(
		DateTimeOffset start,
		DateTimeOffset end,
		int pointsPerSymbol)
	{
		var result = new List<MarketObservation>();
		var symbols = new[] { "AAPL", "MSFT", "GOOGL" };
		var dayCount = (int)((end - start).TotalDays);
		var step = dayCount / pointsPerSymbol;

		foreach (var symbol in symbols)
		{
			var price = 100.0;
			for (int i = 0; i < pointsPerSymbol; i++)
			{
				var date = start.AddDays(i * step);
				var change = (Random.Shared.NextDouble() - 0.5) * 0.02;
				price *= (1 + change);

				result.Add(new MarketObservation(
					symbol,
					date,
					Math.Log(1 + change)));
			}
		}

		return result;
	}

	private static List<ResearchDocument> GenerateDocuments(
		DateTimeOffset start,
		DateTimeOffset end,
		int count)
	{
		var result = new List<ResearchDocument>();
		var dayCount = (int)((end - start).TotalDays);

		for (int i = 0; i < count; i++)
		{
			var date = start.AddDays(Random.Shared.Next(dayCount));
			result.Add(new ResearchDocument(
				$"doc-{i}",
				"test",
				$"News about inflation interest rates markets",
				date,
				date,
				"test"));
		}

		return result;
	}
}
```

**Exécution:**
```bash
dotnet test tests/AlgoTrader.DiscoveryLearning.SmokeTests --filter "LookaheadValidationTests"
```

---

## 6. Documentation: Ajouter README API (1 heure)

**Fichier:** `docs/API_GUIDE.md`

```markdown
# AlgoTrader API Guide

## Quick Start

### Health Check
```bash
GET /health
```

### Autonomous Research
```bash
POST /api/research/run
Content-Type: application/json

{
  "topic": "Federal Reserve inflation policy",
  "policy": {
	"maxSearches": 3,
	"maxResultsPerSearch": 5,
	"maxDocuments": 20
  }
}
```

Response:
```json
{
  "searches": 3,
  "documents": 18,
  "extracted": 12,
  "skipped": 6,
  "queries": ["Federal Reserve inflation policy", "site:federalreserve.gov ...]
}
```

### Model Prediction
```bash
POST /api/ai/models/predict
Content-Type: application/json

{
  "symbol": "AAPL",
  "asOf": "2024-06-30T12:00:00Z",
  "marketFeatures": [0.01, -0.02, 0.005, 1000000],
  "newsFeatures": [0.5, 2, -0.1, 0.7, 0.3]
}
```

Response:
```json
{
  "probability": 0.72,
  "confidence": 0.68,
  "featuresImportance": {
	"momentum": 0.35,
	"sentiment": 0.28
  },
  "supportingDocuments": ["doc-123", "doc-456"]
}
```

## Production Deployment

### Environment Variables
```
OPENAI_API_KEY=sk-...
BRAVE_API_KEY=...
ASPNETCORE_ENVIRONMENT=Production
PostgresConnection=Host=...;Username=...
```

### Monitoring
- Health: `GET /health`
- Metrics: Application Insights dashboard
```

---

## 7. Git Commit avec Audit & Documentation

```bash
cd C:\Users\LENOVO\OneDrive\Documents\AlgoTrader

git add AUDIT_REPORT_ALGOTRADER_FR.md IMPROVEMENT_ROADMAP_FR.md

git commit -m "docs: Complete architectural audit & improvement roadmap

- Added comprehensive audit report covering all 7 layers
- Identified 10+ actionable improvements (critical + nice-to-have)
- Documented Phase 1-4 implementation plan (2-36 months)
- Included quick wins for immediate deployment
- Proposed solutions: walk-forward validation, budget locking, observability

BREAKING: Recommends adding unit tests before Phase 1 deployment
PERF: Suggests database migration for production scalability
"

git push origin dev/audit-fixes
```

---

## 8. Checklist Implémentation « Quick Wins »

- [ ] **Health Check Budget** (BudgetHealthCheck.cs) — 30 min
  - [ ] Code review
  - [ ] Test manually: `curl /health/live`

- [ ] **Swagger API Docs** — 45 min
  - [ ] Add NuGet package
  - [ ] Update Program.cs
  - [ ] Test: `http://localhost:5080/swagger/ui`

- [ ] **Structured Logging** (LoggerExtensions.cs) — 1 heure
  - [ ] Create extension class
  - [ ] Integrate into ResearchPipeline
  - [ ] Verify JSON console output

- [ ] **API Version Endpoint** — 30 min
  - [ ] Create VersionEndpoint
  - [ ] Test: `curl /api/version`

- [ ] **Lookahead Validation Test** — 1 heure
  - [ ] Create LookaheadValidationTests.cs
  - [ ] Run: `dotnet test --filter "LookaheadValidationTests"`
  - [ ] Verify all tests pass

- [ ] **Documentation** (API_GUIDE.md) — 1 heure
  - [ ] Create docs folder
  - [ ] Add examples pour each endpoint

- [ ] **Push to Git** — 15 min
  - [ ] Commit audit reports
  - [ ] Push to dev/audit-fixes

**Total Effort:** ~4.5-5 heures  
**Impact:** Produit observabilité, API docs, validation tests d'ici 1 jour

---

## 9. Prochaines Étapes (Après Quick Wins)

### Week 2: Budget Locking
```csharp
// Implement SemaphoreSlim in DistributedBudgetGuard
// Add unit tests for concurrent reservations
```

### Week 3: Walk-Forward Validator
```csharp
// Add WalkForwardValidator class
// Integrate into DiscoveryLearningPipeline
// Create comprehensive test suite
```

### Week 4: MLflow Integration
```csharp
// Setup MLflow server (Docker)
// Register models after training
// Dashboard for model comparison
```

---

## 10. Contact & Support

Pour questions sur l'audit:
- Repo: https://github.com/dali1919/AlgoTrader
- Branch: `dev/audit-fixes`
- Documents: AUDIT_REPORT_ALGOTRADER_FR.md, IMPROVEMENT_ROADMAP_FR.md

**Audit Date:** 2025  
**Next Review:** 1 month (post Phase 1)
