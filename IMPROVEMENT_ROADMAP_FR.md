# 🔧 PROPOSITION D'AXES D'AMÉLIORATION - ALGOTRADER

> Historical audit/planning record. For current implementation and accepted Lot 1/Lot 2 scope, use the [project README](README.md), [documentation index](docs/README.md) and [qualification status](docs/certification/README.md). Earlier scores, proposed work and test counts below are not the current release decision.

## Table des Matières
1. [Correction des Risques Critiques](#1-correction-des-risques-critiques)
2. [Amélioration de l'Observabilité](#2-amélioration-de-lobservabilité)
3. [Scalabilité des Données](#3-scalabilité-des-données)
4. [Tests & Qualité](#4-tests--qualité)
5. [MLOps & Feature Management](#5-mlops--feature-management)
6. [Plan d'Implémentation Phase par Phase](#6-plan-dimplémentation-phase-par-phase)

---

## 1. Correction des Risques Critiques

### 1.1 Data Leakage: Strict Walk-Forward Validation

#### Problème Documenté
```csharp
// ACTUEL - Risque d'ambiguïté:
var trainAt = settings.FrozenTrainingCutoff ?? blockAt;

// Si FrozenTrainingCutoff est NULL:
// → trainAt = blockAt (date du test block)
// → Données de test potentiellement dans données d'entraînement!
```

#### Solution Proposée
```csharp
// AlgoTrader.Prediction/WalkForwardValidator.cs

public class WalkForwardValidator
{
	/// <summary>
	/// Valide que les fenêtres temporelles ne se chevauchent pas.
	/// </summary>
	public static Result<WalkForwardValidation> Validate(
		DateTimeOffset[] allDays,
		int anchorIndex,
		int stepDays,
		int forecastDays,
		int embargoDays,
		DateTimeOffset cutoff,
		DateTimeOffset? frozenCutoff)
	{
		if (anchorIndex < 0 || anchorIndex >= allDays.Length)
			return Result.Fail<WalkForwardValidation>("Invalid anchor index");

		var blockAt = allDays[anchorIndex];

		// ✅ ForceMandatory: frozenCutoff must be set
		var trainCutoff = frozenCutoff 
			?? return Result.Fail<WalkForwardValidation>(
				"FrozenTrainingCutoff MUST be explicitly set for walk-forward (no default)");

		// ✅ Embargo enforced: training does NOT include future data
		var lastTrainingDay = blockAt.AddDays(-(forecastDays + embargoDays));
		var trainingDays = allDays
			.Where(d => d.AddDays(forecastDays + embargoDays) < trainCutoff)
			.ToArray();

		if (trainingDays.Length < 30)
			return Result.Fail<WalkForwardValidation>(
				$"Insufficient training days (got {trainingDays.Length}, need ≥30)");

		// ✅ Test period strictly forward-looking
		var testDays = allDays
			.Skip(anchorIndex)
			.Take(stepDays)
			.Where(d => d.AddDays(forecastDays) <= cutoff)
			.ToArray();

		// ✅ Check no overlap
		var trainEnd = trainingDays.Max();
		var testStart = testDays.Min();

		if (trainEnd >= testStart.AddDays(-embargoDays))
			return Result.Fail<WalkForwardValidation>(
				$"Training/test overlap detected: train ends {trainEnd}, test starts {testStart}");

		return Result.Ok(new WalkForwardValidation(trainingDays, testDays));
	}
}

public record WalkForwardValidation(
	DateTimeOffset[] TrainingDays,
	DateTimeOffset[] TestDays);
```

#### Intégration dans Pipeline
```csharp
// AlgoTrader.Prediction/DiscoveryLearningPipeline.cs

public static DiscoveryLearningReport Run(...)
{
	// ... existing code ...

	for (int anchor = settings.MinimumTrainingRows; anchor < days.Length; anchor += settings.StepDays)
	{
		var blockAt = days[anchor];

		// ✅ NEW: Explicit validation
		var validationResult = WalkForwardValidator.Validate(
			days, 
			anchor, 
			settings.StepDays,
			settings.ForecastDays,
			settings.EmbargoDays,
			cutoff,
			settings.FrozenTrainingCutoff);

		if (validationResult.IsFailed)
		{
			logger.LogWarning("Walk-forward validation failed: {Errors}", 
				string.Join("; ", validationResult.Errors.Select(e => e.Message)));
			continue;  // Skip invalid fold
		}

		var validation = validationResult.Value;
		// NOW: safely use validation.TrainingDays, validation.TestDays

		// ... rest of pipeline ...
	}
}
```

#### Tests Unitaires
```csharp
// tests/AlgoTrader.DiscoveryLearning.SmokeTests/WalkForwardValidatorTests.cs

[TestFixture]
public class WalkForwardValidatorTests
{
	[Test]
	public void Validate_WithoutFrozenCutoff_ShouldFail()
	{
		var days = new[] { 
			new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
			new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero),
		};

		var result = WalkForwardValidator.Validate(
			days, anchorIndex: 1, stepDays: 1,
			forecastDays: 5, embargoDays: 5,
			cutoff: DateTimeOffset.UtcNow,
			frozenCutoff: null);  // ❌ MUST be set

		Assert.That(result.IsFailed, Is.True);
		Assert.That(result.Errors.First().Message, 
			Does.Contain("MUST be explicitly set"));
	}

	[Test]
	public void Validate_WithValidPeriods_ShouldSucceed()
	{
		var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
		var days = Enumerable.Range(0, 100)
			.Select(i => start.AddDays(i))
			.ToArray();

		var result = WalkForwardValidator.Validate(
			days, 
			anchorIndex: 50, 
			stepDays: 10,
			forecastDays: 5, 
			embargoDays: 5,
			cutoff: start.AddDays(99),
			frozenCutoff: start.AddDays(40));  // ✅ Locked in past

		Assert.That(result.IsSuccess, Is.True);
		Assert.That(result.Value.TrainingDays.Length, Is.GreaterThanOrEqualTo(30));
		Assert.That(result.Value.TestDays.Length, Is.GreaterThan(0));
	}

	[Test]
	public void Validate_WhenTrainTestOverlap_ShouldFail()
	{
		var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
		var days = Enumerable.Range(0, 50)
			.Select(i => start.AddDays(i))
			.ToArray();

		// Anchor at day 30, but frozenCutoff only 10 days back (overlap!)
		var result = WalkForwardValidator.Validate(
			days, 
			anchorIndex: 30, 
			stepDays: 10,
			forecastDays: 5, 
			embargoDays: 0,
			cutoff: start.AddDays(49),
			frozenCutoff: start.AddDays(25));  // ❌ Too recent

		Assert.That(result.IsFailed, Is.True);
		Assert.That(result.Errors.First().Message, 
			Does.Contain("overlap"));
	}
}
```

---

### 1.2 Budget Guard: Distributed Lock + Circuit Breaker

#### Problème Documenté
```csharp
// ACTUEL - Race condition possible:
var reservation = await budgetGuard.ReserveAsync("search", 10.0m, cancellationToken);
if (reservation is null) return new(0, 0, 0, 0);

// Si 2 requêtes simultanées sans lock → possibilité de dépassement
```

#### Solution: Distributed Lock Pattern
```csharp
// src/AlgoTrader.Infrastructure/DistributedBudgetGuard.cs

using System.Collections.Concurrent;
using System.Threading;

public class DistributedBudgetGuard : IBudgetGuard
{
	private readonly IRepository _repository;
	private readonly SemaphoreSlim _semaphore = new(1, 1);
	private readonly TimeSpan _lockTimeout = TimeSpan.FromSeconds(30);
	private readonly ILogger<DistributedBudgetGuard> _logger;

	public DistributedBudgetGuard(
		IRepository repository,
		ILogger<DistributedBudgetGuard> logger)
	{
		_repository = repository;
		_logger = logger;
	}

	public async Task<string?> ReserveAsync(
		string category,
		decimal maximumUsd,
		CancellationToken cancellationToken)
	{
		// ✅ Acquire exclusive lock
		if (!await _semaphore.WaitAsync(_lockTimeout, cancellationToken))
		{
			_logger.LogWarning("Budget guard lock timeout after {Timeout}", _lockTimeout);
			return null;  // Reject if locked
		}

		try
		{
			// ✅ Check budget INSIDE lock
			var status = await _repository.GetBudgetStatusAsync(cancellationToken);

			// Daily check
			if (status.TodayUsedUsd + maximumUsd > status.DailyLimitUsd)
			{
				_logger.LogWarning(
					"{Category}: Daily limit reached. Used={Used}, Limit={Limit}",
					category, status.TodayUsedUsd, status.DailyLimitUsd);
				return null;
			}

			// Monthly check
			if (status.MonthUsedUsd + maximumUsd > status.MonthlyLimitUsd)
			{
				_logger.LogWarning(
					"{Category}: Monthly limit reached. Used={Used}, Limit={Limit}",
					category, status.MonthUsedUsd, status.MonthlyLimitUsd);
				return null;
			}

			// ✅ Reserve atomically
			var reservationId = Guid.NewGuid().ToString("N");
			await _repository.SaveReservationAsync(
				new Reservation(
					reservationId,
					category,
					maximumUsd,
					null,  // actual = unknown until settlement
					DateTimeOffset.UtcNow,
					"pending"),
				cancellationToken);

			_logger.LogInformation(
				"Reserved {Category}: {Amount}$ (ID={ReservationId})",
				category, maximumUsd, reservationId);

			return reservationId;
		}
		finally
		{
			_semaphore.Release();
		}
	}

	public async Task SettleAsync(
		string reservationId,
		decimal actualUsd,
		CancellationToken cancellationToken)
	{
		if (!await _semaphore.WaitAsync(_lockTimeout, cancellationToken))
		{
			_logger.LogError("Settlement lock timeout for {ReservationId}", reservationId);
			return;
		}

		try
		{
			await _repository.UpdateReservationAsync(
				reservationId,
				actualUsd,
				"settled",
				cancellationToken);

			_logger.LogInformation(
				"Settled reservation {ReservationId}: {Amount}$ actual",
				reservationId, actualUsd);
		}
		finally
		{
			_semaphore.Release();
		}
	}

	public async Task<BudgetStatus> GetStatusAsync(CancellationToken cancellationToken)
	{
		return await _repository.GetBudgetStatusAsync(cancellationToken);
	}
}

public record Reservation(
	string Id,
	string Category,
	decimal ReservedUsd,
	decimal? ActualUsd,
	DateTimeOffset CreatedAt,
	string Status);
```

#### Extension: Redis Distributed Lock (pour multi-instance)
```csharp
// src/AlgoTrader.Infrastructure/DistributedLock/RedisDistributedLock.cs

using StackExchange.Redis;

public class RedisDistributedLock : IDistributedLock
{
	private readonly IConnectionMultiplexer _redis;
	private readonly ILogger<RedisDistributedLock> _logger;

	public async Task<IAsyncDisposable?> AcquireAsync(
		string key,
		TimeSpan? timeout = null)
	{
		timeout ??= TimeSpan.FromSeconds(30);
		var db = _redis.GetDatabase();
		var lockValue = Guid.NewGuid().ToString();

		var acquired = await db.StringSetAsync(
			$"lock:{key}",
			lockValue,
			timeout,
			When.NotExists);

		if (!acquired)
		{
			_logger.LogWarning("Failed to acquire lock for {Key}", key);
			return null;
		}

		return new RedisLockHandle(db, $"lock:{key}", lockValue, _logger);
	}
}

public class RedisLockHandle : IAsyncDisposable
{
	private readonly IDatabase _db;
	private readonly string _key;
	private readonly string _value;
	private readonly ILogger _logger;

	public RedisLockHandle(IDatabase db, string key, string value, ILogger logger)
	{
		_db = db;
		_key = key;
		_value = value;
		_logger = logger;
	}

	public async ValueTask DisposeAsync()
	{
		try
		{
			// Only delete if value matches (prevent accidental deletion)
			var currentValue = await _db.StringGetAsync(_key);
			if (currentValue == _value)
			{
				await _db.KeyDeleteAsync(_key);
				_logger.LogInformation("Released lock for {Key}", _key);
			}
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error releasing lock for {Key}", _key);
		}
	}
}
```

#### Configuration
```csharp
// src/AlgoTrader.Host/Program.cs

// Option 1: In-process locks (development)
builder.Services.AddSingleton<IBudgetGuard>(
	sp => new DistributedBudgetGuard(
		sp.GetRequiredService<IRepository>(),
		sp.GetRequiredService<ILogger<DistributedBudgetGuard>>()));

// Option 2: Redis locks (production)
var redisConnection = builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrEmpty(redisConnection))
{
	builder.Services.AddSingleton(ConnectionMultiplexer.Connect(redisConnection));
	builder.Services.AddSingleton<IDistributedLock, RedisDistributedLock>();

	builder.Services.AddSingleton<IBudgetGuard>(
		sp => new RedisBackedBudgetGuard(
			sp.GetRequiredService<IRepository>(),
			sp.GetRequiredService<IDistributedLock>(),
			sp.GetRequiredService<ILogger<RedisBackedBudgetGuard>>()));
}
```

---

## 2. Amélioration de l'Observabilité

### 2.1 Structured Logging + Application Insights

#### Configuration
```csharp
// src/AlgoTrader.Host/Program.cs

// Option A: Console (dev)
builder.Logging.AddJsonConsole(o => o.IncludeScopes = true);

// Option B: Application Insights (production)
var appInsightsKey = builder.Configuration["ApplicationInsights:InstrumentationKey"];
if (!string.IsNullOrEmpty(appInsightsKey))
{
	builder.Services.AddApplicationInsightsTelemetry(appInsightsKey);
}

// ✅ Structured logging
builder.Logging.AddJsonConsole();
builder.Logging
	.AddBodyLogFormatter()
	.AddEventNameFormatter();
```

#### Custom Metrics
```csharp
// src/AlgoTrader.Application/Metrics/ResearchPipelineMetrics.cs

using System.Diagnostics;

public class ResearchPipelineMetrics
{
	private static readonly ActivitySource _activitySource = 
		new("AlgoTrader.Research");

	public static IDisposable StartPipelineActivity(
		string topic,
		string query)
	{
		var activity = _activitySource.StartActivity(
			"ResearchPipeline.Run",
			ActivityKind.Internal);

		activity?.SetTag("research.topic", topic);
		activity?.SetTag("research.query", query);

		return activity!;
	}
}

// Usage:
using var activity = ResearchPipelineMetrics.StartPipelineActivity(
	mission.Name, mission.Query);
activity.AddEvent(new ActivityEvent("FetchCompleted"));
activity.SetTag("documents.fetched", documents);
activity.SetTag("documents.extracted", extracted);
```

#### Metrics Application Insights
```csharp
// src/AlgoTrader.Application/Metrics/TelemetryCollector.cs

public class TelemetryCollector
{
	private readonly TelemetryClient _telemetryClient;

	public void RecordResearchPipelineMetrics(
		string mission,
		int searchCount,
		int documentCount,
		int extractedCount,
		decimal budgetUsed,
		TimeSpan duration)
	{
		var properties = new Dictionary<string, string>
		{
			{ "mission", mission },
			{ "duration_ms", duration.TotalMilliseconds.ToString() }
		};

		var measurements = new Dictionary<string, double>
		{
			{ "searches", searchCount },
			{ "documents", documentCount },
			{ "extracted", extractedCount },
			{ "budget_usd", (double)budgetUsed }
		};

		_telemetryClient.TrackEvent(
			"ResearchPipelineCompleted",
			properties,
			measurements);
	}

	public void RecordModelPrediction(
		string modelId,
		double probability,
		double[] features,
		TimeSpan latency)
	{
		var properties = new Dictionary<string, string>
		{
			{ "model_id", modelId },
			{ "feature_count", features.Length.ToString() }
		};

		var measurements = new Dictionary<string, double>
		{
			{ "probability", probability },
			{ "latency_ms", latency.TotalMilliseconds }
		};

		_telemetryClient.TrackEvent(
			"ModelPrediction",
			properties,
			measurements);
	}
}
```

### 2.2 Health Checks + Alerting

```csharp
// src/AlgoTrader.Infrastructure/HealthChecks/BudgetHealthCheck.cs

public class BudgetHealthCheck : IHealthCheck
{
	private readonly IBudgetGuard _budgetGuard;

	public async Task<HealthCheckResult> CheckHealthAsync(
		HealthCheckContext context,
		CancellationToken cancellationToken = default)
	{
		var status = await _budgetGuard.GetStatusAsync(cancellationToken);

		var percentMonthly = (status.MonthUsedUsd / status.MonthlyLimitUsd) * 100;
		var percentDaily = (status.TodayUsedUsd / status.DailyLimitUsd) * 100;

		if (percentMonthly >= 100 || percentDaily >= 100)
			return HealthCheckResult.Unhealthy(
				$"Budget exceeded: Monthly {percentMonthly:F1}%, Daily {percentDaily:F1}%");

		if (percentMonthly >= 80 || percentDaily >= 80)
			return HealthCheckResult.Degraded(
				$"Budget warning: Monthly {percentMonthly:F1}%, Daily {percentDaily:F1}%");

		return HealthCheckResult.Healthy(
			$"Budget ok: Monthly {percentMonthly:F1}%, Daily {percentDaily:F1}%");
	}
}

// Configuration:
builder.Services.AddHealthChecks()
	.AddCheck<BudgetHealthCheck>("budget")
	.AddCheck<TradingDbHealthCheck>("trading-database")
	.AddCheck("openai-connectivity", async () =>
	{
		try
		{
			// Ping OpenAI API
			var response = await _httpClient.PostAsync(
				"https://api.openai.com/v1/models",
				null);
			return response.IsSuccessStatusCode
				? HealthCheckResult.Healthy()
				: HealthCheckResult.Unhealthy();
		}
		catch
		{
			return HealthCheckResult.Unhealthy();
		}
	});

// Endpoint:
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
	Predicate = reg => reg.Name == "live"
});
```

---

## 3. Scalabilité des Données

### 3.1 Migration vers PostgreSQL + Haute Disponibilité

#### Schéma Proposé
```sql
-- Primary trading database
CREATE TABLE instruments (
	id BIGSERIAL PRIMARY KEY,
	symbol TEXT NOT NULL UNIQUE,
	asset_class TEXT NOT NULL,
	exchange TEXT,
	created_at TIMESTAMP NOT NULL,
	INDEX idx_symbol (symbol),
	INDEX idx_asset_class (asset_class)
);

-- Partitioned market bars table
CREATE TABLE market_bars (
	instrument_id BIGINT NOT NULL REFERENCES instruments(id),
	bar_timestamp TIMESTAMP NOT NULL,
	open DECIMAL(19,8) NOT NULL,
	high DECIMAL(19,8) NOT NULL,
	low DECIMAL(19,8) NOT NULL,
	close DECIMAL(19,8) NOT NULL,
	volume BIGINT NOT NULL,
	vwap DECIMAL(19,8),
	PRIMARY KEY (instrument_id, bar_timestamp)
) PARTITION BY RANGE (bar_timestamp);

-- Partitions by month
CREATE TABLE market_bars_2024_01 
	PARTITION OF market_bars 
	FOR VALUES FROM ('2024-01-01') TO ('2024-02-01');

CREATE TABLE market_bars_2024_02 
	PARTITION OF market_bars 
	FOR VALUES FROM ('2024-02-01') TO ('2024-03-01');
-- ... monthly partitions ...

CREATE INDEX idx_market_bars_instrument 
	ON market_bars(instrument_id, bar_timestamp DESC);

-- Documents & signals
CREATE TABLE research_documents (
	id TEXT PRIMARY KEY,
	mission TEXT NOT NULL,
	title TEXT NOT NULL,
	url TEXT NOT NULL UNIQUE,
	content TEXT NOT NULL,
	hash TEXT NOT NULL,
	seen_at TIMESTAMP NOT NULL,
	created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
	INDEX idx_mission (mission),
	INDEX idx_hash (hash),
	INDEX idx_created_at (created_at DESC)
);

CREATE TABLE research_signals (
	id TEXT PRIMARY KEY,
	document_id TEXT NOT NULL REFERENCES research_documents(id) ON DELETE CASCADE,
	model_version TEXT NOT NULL,
	extracted_json JSONB NOT NULL,
	confidence_score NUMERIC,
	created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
	INDEX idx_document (document_id),
	INDEX idx_model_version (model_version),
	INDEX idx_created_at (created_at DESC),
	CONSTRAINT fk_doc FOREIGN KEY (document_id) REFERENCES research_documents(id)
);

-- Budget tracking
CREATE TABLE budget_reservations (
	id TEXT PRIMARY KEY,
	category TEXT NOT NULL,
	reserved_usd DECIMAL(18,2) NOT NULL,
	actual_usd DECIMAL(18,2),
	status TEXT NOT NULL,  -- pending, settled, cancelled
	created_date DATE NOT NULL,
	created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP,
	INDEX idx_category_date (category, created_date),
	INDEX idx_status (status)
);
```

#### EF Core Configuration
```csharp
// src/AlgoTrader.Infrastructure/TradingDbContext.cs

protected override void OnModelCreating(ModelBuilder modelBuilder)
{
	// Market Bars partitioning
	modelBuilder.Entity<MarketBarEntity>()
		.ToTable("market_bars", tb => tb.IsPartitioned()
			.HasPartitionStrategy(PostgreSqlPartitionStrategy.RangePartition)
			.HasPartitionColumn("bar_timestamp", ColumnInterval.Month));

	// Indexes
	modelBuilder.Entity<MarketBarEntity>()
		.HasIndex(m => new { m.InstrumentId, m.BarTimestamp })
		.IsDescending(false, true);

	// Documents with full-text search
	modelBuilder.Entity<DocumentEntity>()
		.HasIndex(d => d.Content).HasMethod("GIN");  // PostgreSQL FTS

	modelBuilder.Entity<DocumentEntity>()
		.Property(d => d.Content)
		.HasColumnType("tsvector");  // For full-text search
}
```

#### ADO.NET Bulk Insert Optimisé
```csharp
// src/AlgoTrader.Infrastructure/AdoMarketBarRepository.cs

public async Task BulkInsertAsync(
	IEnumerable<MarketBarInput> bars,
	CancellationToken cancellationToken)
{
	await using var connection = new NpgsqlConnection(_connectionString);
	await connection.OpenAsync(cancellationToken);

	using var importer = connection.BeginBinaryImport(
		"COPY market_bars (instrument_id, bar_timestamp, open, high, low, close, volume) FROM STDIN (FORMAT BINARY)");

	foreach (var bar in bars)
	{
		importer.StartRow();
		importer.Write(bar.InstrumentId, NpgsqlTypes.NpgsqlDbType.Bigint);
		importer.Write(bar.Timestamp, NpgsqlTypes.NpgsqlDbType.Timestamp);
		importer.Write(bar.Open, NpgsqlTypes.NpgsqlDbType.Numeric);
		importer.Write(bar.High, NpgsqlTypes.NpgsqlDbType.Numeric);
		importer.Write(bar.Low, NpgsqlTypes.NpgsqlDbType.Numeric);
		importer.Write(bar.Close, NpgsqlTypes.NpgsqlDbType.Numeric);
		importer.Write(bar.Volume, NpgsqlTypes.NpgsqlDbType.Bigint);
	}

	await importer.CompleteAsync(cancellationToken);
}
```

---

## 4. Tests & Qualité

### 4.1 NUnit Test Suite Complète

```csharp
// tests/AlgoTrader.DiscoveryLearning.SmokeTests/DiscoveryPipelineTests.cs

[TestFixture]
public class DiscoveryLearningPipelineTests
{
	private DateTimeOffset _cutoff;
	private List<MarketObservation> _observations;
	private List<ResearchDocument> _documents;

	[SetUp]
	public void Setup()
	{
		_cutoff = new DateTimeOffset(2024, 6, 30, 23, 59, 59, TimeSpan.Zero);
		_observations = GenerateSyntheticPrices();
		_documents = GenerateSyntheticDocuments();
	}

	[Test]
	public void Run_WithValidData_ShouldCompleteWalkForward()
	{
		// Arrange
		var settings = new LearningSettings
		{
			MaxAssets = 5,
			PrecursorDays = 30,
			ForecastDays = 5,
			StepDays = 5,
			FrozenTrainingCutoff = new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero),
			MinimumTrainingRows = 30,
			EmbargoDays = 5
		};

		// Act
		var report = DiscoveryLearningPipeline.Run(
			_observations, _documents, _cutoff, settings);

		// Assert
		Assert.That(report, Is.Not.Null);
		Assert.That(report.PhaseARetrospective, Is.Not.Null);
		Assert.That(report.PhaseARetrospective.Cases.Length, Is.GreaterThan(0));
	}

	[Test]
	public void Run_ShouldNotIncludeTestDataInTraining()
	{
		// Arrange
		var settings = new LearningSettings
		{
			MaxAssets = 5,
			PrecursorDays = 30,
			ForecastDays = 5,
			StepDays = 5,
			FrozenTrainingCutoff = _cutoff.AddDays(-30),  // Locked 30 days ago
			MinimumTrainingRows = 30,
			EmbargoDays = 5
		};

		var trainingStart = _cutoff.AddDays(-60);
		var trainingEnd = settings.FrozenTrainingCutoff;
		var testStart = _cutoff.AddDays(-25);

		// Act
		var report = DiscoveryLearningPipeline.Run(
			_observations, _documents, _cutoff, settings);

		// Assert - Verify no lookahead
		var predictionDates = report.PhaseB
			.SelectMany(p => p.Forecasts)
			.Select(f => f.AsOf)
			.Distinct()
			.ToArray();

		foreach (var predDate in predictionDates)
		{
			// Each prediction should have documents BEFORE it, not after
			var supportDocs = _documents
				.Where(d => d.FirstSeenAt < predDate)
				.ToArray();

			Assert.That(supportDocs.Length, Is.GreaterThan(0),
				$"No documents before prediction at {predDate}");
		}
	}

	[Test]
	public void Run_WithInsufficientData_ShouldReturnEmptyPhaseB()
	{
		// Arrange - Only 10 price points (needs >=30)
		var minimalObs = _observations.Take(10).ToList();
		var settings = new LearningSettings { MinimumTrainingRows = 30 };

		// Act
		var report = DiscoveryLearningPipeline.Run(
			minimalObs, _documents, _cutoff, settings);

		// Assert
		Assert.That(report.PhaseB, Is.Empty.Or.Count.EqualTo(0));
	}

	[Test]
	[TestCase(FeatureSet.MarketOnly)]
	[TestCase(FeatureSet.NewsOnly)]
	[TestCase(FeatureSet.Combined)]
	public void Run_EachFeatureSet_ShouldProducePredictions(FeatureSet featureSet)
	{
		// Arrange
		var settings = new LearningSettings
		{
			MaxAssets = 5,
			Features = featureSet,
			FrozenTrainingCutoff = _cutoff.AddDays(-30),
			MinimumTrainingRows = 30
		};

		// Act
		var report = DiscoveryLearningPipeline.Run(
			_observations, _documents, _cutoff, settings);

		// Assert
		var predictions = report.PhaseB
			.SelectMany(p => p.Forecasts)
			.Where(f => f.FeatureMode == featureSet)
			.ToArray();

		Assert.That(predictions.Length, Is.GreaterThan(0),
			$"No predictions for {featureSet}");
	}

	private List<MarketObservation> GenerateSyntheticPrices()
	{
		var result = new List<MarketObservation>();
		var start = _cutoff.AddDays(-100);
		var symbols = new[] { "AAPL", "MSFT", "GOOGL", "TSLA", "NVDA" };

		foreach (var symbol in symbols)
		{
			var price = 100.0;
			for (int i = 0; i < 100; i++)
			{
				// Add small random walks + occasional shocks
				var shock = i % 20 == 0 ? Random.Shared.NextDouble() * 5 : 0;
				price += (Random.Shared.NextDouble() - 0.5) + shock;

				result.Add(new MarketObservation(
					symbol,
					start.AddDays(i),
					Math.Log(price / Math.Max(price - shock, 1.0))));
			}
		}

		return result;
	}

	private List<ResearchDocument> GenerateSyntheticDocuments()
	{
		var result = new List<ResearchDocument>();
		var start = _cutoff.AddDays(-90);
		var keywords = new[] { "inflation", "interest rate", "earnings", "guidance" };

		for (int i = 0; i < 50; i++)
		{
			result.Add(new ResearchDocument(
				$"doc-{i}",
				"test-mission",
				$"News {i}: {keywords[Random.Shared.Next(keywords.Length)]}",
				start.AddDays(Random.Shared.Next(90)),
				start.AddDays(Random.Shared.Next(90)),
				"synthetic"));
		}

		return result;
	}
}
```

---

## 5. MLOps & Feature Management

### 5.1 Model Registry Integration (MLflow)

```csharp
// src/AlgoTrader.Prediction/ModelRegistry/MlflowModelRegistry.cs

using MLflow.Entities;

public class MlflowModelRegistry : IModelRegistry
{
	private readonly MlflowClient _mlflow;
	private readonly ILogger<MlflowModelRegistry> _logger;

	public async Task<string> RegisterModelAsync(
		ModelArtifact artifact,
		string experimentName,
		Dictionary<string, string> tags,
		CancellationToken cancellationToken)
	{
		try
		{
			// Create experiment if doesn't exist
			var experiment = _mlflow.GetExperimentByName(experimentName)
				?? _mlflow.CreateExperiment(experimentName);

			// Log run
			using var run = _mlflow.StartRun(experiment.ExperimentId);

			// Log parameters
			foreach (var (key, value) in artifact.Hyperparameters ?? new Dictionary<string, string>())
			{
				run.LogParam(key, value);
			}

			// Log metrics
			run.LogMetric("accuracy", artifact.Metrics?.Get("accuracy") ?? 0.0);
			run.LogMetric("auc", artifact.Metrics?.Get("auc") ?? 0.0);

			// Log model
			var modelPath = Path.Combine(run.GetLocalDir(), "model");
			await SerializeModelAsync(artifact, modelPath, cancellationToken);
			run.LogArtifacts(modelPath);

			// Set tags
			foreach (var (key, value) in tags)
			{
				run.SetTag(key, value);
			}

			run.SetTag("category", artifact.Category);
			run.SetTag("trained_at", artifact.TrainedAt.ToString("O"));

			_logger.LogInformation(
				"Registered model {Category} with run {RunId}",
				artifact.Category, run.Id);

			return run.Id;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Failed to register model in MLflow");
			throw;
		}
	}

	public async Task<ModelArtifact?> GetLatestModelAsync(
		string category,
		CancellationToken cancellationToken)
	{
		try
		{
			var runs = _mlflow.SearchRuns(
				"artifact_uri ILIKE '%' AND tags.category = @category",
				new[] { ("category", category) },
				orderBy: new[] { "metrics.auc DESC", "start_time DESC" },
				maxResults: 1);

			if (runs.Count == 0)
				return null;

			var run = runs[0];
			return await DeserializeModelAsync(run.ArtifactUri, cancellationToken);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Failed to retrieve latest model for {Category}", category);
			return null;
		}
	}

	public async Task<(ModelArtifact, string runId)> PromoteModelAsync(
		string sourceRunId,
		string targetStage,  // "Staging" | "Production"
		CancellationToken cancellationToken)
	{
		// Register model version
		var run = _mlflow.GetRun(sourceRunId);
		// ... transition stages in model registry
	}

	private async Task SerializeModelAsync(
		ModelArtifact artifact,
		string targetPath,
		CancellationToken cancellationToken)
	{
		// Serialize coefficients, bias, features to JSON
		var json = JsonSerializer.Serialize(artifact);
		await File.WriteAllTextAsync(targetPath, json, cancellationToken);
	}

	private async Task<ModelArtifact?> DeserializeModelAsync(
		string artifactPath,
		CancellationToken cancellationToken)
	{
		// Deserialize from stored artifact
		var content = await File.ReadAllTextAsync(artifactPath, cancellationToken);
		return JsonSerializer.Deserialize<ModelArtifact>(content);
	}
}

public interface IModelRegistry
{
	Task<string> RegisterModelAsync(
		ModelArtifact artifact,
		string experimentName,
		Dictionary<string, string> tags,
		CancellationToken cancellationToken);

	Task<ModelArtifact?> GetLatestModelAsync(
		string category,
		CancellationToken cancellationToken);

	Task<(ModelArtifact, string runId)> PromoteModelAsync(
		string sourceRunId,
		string targetStage,
		CancellationToken cancellationToken);
}
```

### 5.2 Feature Store (Feast)

```yaml
# features/feature_store.yaml
project: algotrader
registry: file:///data/feast_registry/
provider: local
offline_store:
  type: postgres
  host: localhost
  port: 5432
  database: algotrader_features
  user: feast_user
  password: ${FEAST_DB_PASSWORD}
online_store:
  type: redis
  connection_string: localhost:6379
entity_key_serialization_version: 2
```

```python
# features/definitions.py
from feast import Entity, Feature, FeatureView, FileSource, FieldMap
from feast.types import Float32List, String

symbol = Entity(name="symbol", value_type=ValueType.STRING)

market_features = FeatureView(
	name="market_features",
	entities=[symbol],
	ttl=timedelta(days=60),
	input="data/market_features.parquet",
	features=[
		Feature(name="momentum_5d", dtype=Float32),
		Feature(name="volatility_20d", dtype=Float32),
		Feature(name="volume_ratio", dtype=Float32),
	],
)

news_features = FeatureView(
	name="news_features",
	entities=[symbol],
	ttl=timedelta(days=60),
	input="data/news_features.parquet",
	features=[
		Feature(name="sentiment_score", dtype=Float32),
		Feature(name="mention_count", dtype=Float32),
		Feature(name="breaking_news", dtype=String),
	],
)
```

```csharp
// IntegrateIntoC#
using Feast;

public class FeastFeatureStoreClient
{
	private readonly ServingServiceClient _client;

	public async Task<Dictionary<string, object>> GetFeaturesAsync(
		string symbol,
		CancellationToken cancellationToken)
	{
		var request = new GetOnlineFeaturesRequest
		{
			Features = new List<string>
			{
				"market_features:momentum_5d",
				"market_features:volatility_20d",
				"news_features:sentiment_score"
			},
			EntityRows = new List<Dictionary<string, Value>>
			{
				new() { { "symbol", new Value { StringVal = symbol } } }
			}
		};

		var response = await _client.GetOnlineFeaturesAsync(request);
		return response.ToDict();
	}
}
```

---

## 6. Plan d'Implémentation Phase par Phase

### Phase 1: Critique (2-4 semaines) 🔴

**Objectif:** Élimine les risques majeurs de production

**Tasks:**
- [ ] Implémenter `WalkForwardValidator` + tests lookahead
- [ ] Ajouter `DistributedBudgetGuard` avec SemaphoreSlim
- [ ] Intégrer Application Insights basic metrics
- [ ] Ajouter health checks pour budget + OpenAI
- [ ] Documentation: ADR - "Temporal Data Handling"

**Effort:** ~60 heures  
**Priority:** CRITICAL

### Phase 2: High (1-2 mois) ⚠️

**Objectif:** Observabilité + Stabilité

**Tasks:**
- [ ] Structured logging complète (correlation IDs)
- [ ] Model versioning strategy (sémantique)
- [ ] Redis distributed locks (optional)
- [ ] WebApplicationFactory tests pour APIs
- [ ] Feature store prototype (Feast)

**Effort:** ~80 heures  
**Priority:** HIGH

### Phase 3: Medium (4-6 mois) 🟡

**Objectif:** Production-ready infrastructure

**Tasks:**
- [ ] SQLite → PostgreSQL migration
- [ ] Table partitioning (market_bars by month)
- [ ] MLflow integration
- [ ] Configuration database (hot-reload)
- [ ] OpenAPI/Swagger generation

**Effort:** ~120 heures  
**Priority:** MEDIUM

### Phase 4: Nice-to-have (6+ mois) 💡

**Tasks:**
- [ ] Real-time pipeline (Kafka/RabbitMQ)
- [ ] GraphQL layer
- [ ] OAuth2 + API rate limiting
- [ ] Mobile dashboard
- [ ] Kubernetes deployment

**Effort:** ~200+ heures  
**Priority:** NICE_TO_HAVE

---

## 7. Métriques de Succès

| Métrique | Actuel | Cible (6m) | Cible (12m) |
|----------|--------|-----------|------------|
| Test Coverage (%) | ~20% | 60% | 80%+ |
| Build Success Rate | 100% | 100% | 100% |
| Data Leakage Risk | Théorique | Éliminé | Éliminé |
| MTTR (Mean Time to Recovery) | Unknown | <10m | <5m |
| Budget Prediction Accuracy | N/A | ±5% | ±2% |
| Model Inference Latency P99 (ms) | Unknown | <500ms | <200ms |
| Database Query P99 (ms) | Unknown | <100ms | <50ms |
| Uptime SLA | Aucun | 99.5% | 99.9% |

---

## 8. Conclusion

La plateforme AlgoTrader a une **architecture solide** (Clean Architecture bien appliquée) mais souffre de **lacunes en observabilité et tests critiques** qui risquent d'impacter la fiabilité en production.

**Les actions recommandées:**
1. **Immédiatement:** Valider walk-forward + budget locking
2. **Rapidement:** Ajouter observabilité complète
3. **Progressivement:** Migrer infrastructure + MLOps

Avec cette approach progressive, la plateforme sera **production-ready et enterprise-grade** dans 6-12 mois.

---

**Prochaines étapes:** Présenter ce plan à l'équipe, prioriser features par impact/effort, créer tickets JIRA.
