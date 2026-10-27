using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Macro.ML;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class MacroLightGbmTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2016-01-01T21:00:00Z");
    private static MacroMlOptions Options() => new("target", 63, "USD", ["Down", "Stable", "Up"],
        MinimumTrainingDates: 40, MinimumCalibrationDates: 20, MinimumClassSupport: 3,
        MinimumExampleCountPerLeaf: 3, NumberOfIterations: 20);

    internal static NativeMacroVintage[] Vintages() => Enumerable.Range(0, 80).SelectMany(i =>
    {
        var month = new DateOnly(2014, 1, 1).AddMonths(i);
        var available = new DateTimeOffset(month.AddMonths(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return new[] { ("FEDFUNDS", 1 + i % 3 * .5), ("CPIAUCSL", 200 + i * .5), ("UNRATE", 4 + i % 4 * .1) }
            .Select(pair => new NativeMacroVintage(pair.Item1 + i, pair.Item1, month, pair.Item2, available, "captured-hash", available));
    }).ToArray();

    private static MacroMlTrainingRow[] Rows() => Enumerable.Range(0, 240).Select(i =>
        new MacroMlTrainingRow(new MacroMlFeatureBuilder(Vintages()).Build("AAPL", Start.AddDays(i), Options()),
            Start.AddDays(i + 3), i % 3)).ToArray();

    [Test]
    public void Build_FutureRevision_DoesNotChangePastSnapshot()
    {
        var options = Options();
        var rows = Vintages();
        var future = rows.First() with
        {
            VersionId = "revision",
            Value = 999,
            AvailableAtUtc = Start.AddYears(1),
            RecordedAtUtc = Start.AddYears(1)
        };
        var expected = new MacroMlFeatureBuilder(rows).Build("AAPL", Start, options);

        var actual = new MacroMlFeatureBuilder(rows.Append(future).ToArray()).Build("AAPL", Start, options);

        Assert.That(actual.Id, Is.EqualTo(expected.Id));
    }

    [Test]
    public void Build_HistoricalCapture_RequiresExplicitReconstructionPolicy()
    {
        var rows = Vintages().Select(row => row with { RecordedAtUtc = Start.AddYears(10) }).ToArray();
        var builder = new MacroMlFeatureBuilder(rows);

        var strict = builder.Build("AAPL", Start, Options());
        var historical = builder.Build("AAPL", Start, Options() with
        {
            KnowledgeMode = "HistoricalReconstruction"
        });

        Assert.That(strict.Values, Is.All.Zero);
        Assert.That(historical.Values.Where((_, i) => i % 2 == 1), Is.All.EqualTo(1));
        Assert.That(strict.SchemaId, Is.Not.EqualTo(historical.SchemaId));
    }

    [Test]
    public void Build_ConflictingVintage_RejectsAmbiguity()
    {
        var rows = Vintages();
        var conflict = rows[0] with
        {
            VersionId = "conflict",
            Value = 999
        };

        Assert.Throws<ArgumentException>(() => new MacroMlFeatureBuilder(rows.Append(conflict).ToArray()).Build("AAPL", Start, Options()));
    }

    [Test]
    public void Build_ManyOlderRevisions_PreservesLatestValuesAndDeterministicIdentity()
    {
        // Arrange
        var original = Vintages();
        var expected = new MacroMlFeatureBuilder(original).Build("AAPL", Start, Options());
        var older = original.SelectMany(row => Enumerable.Range(1, 20).Select(index => row with
        {
            VersionId = row.VersionId + "-older-" + index,
            AvailableAtUtc = row.AvailableAtUtc.AddHours(-index),
            RecordedAtUtc = row.AvailableAtUtc.AddHours(-index),
            Value = row.Value + 100 + index
        }));
        var equivalentLatest = original.Select(row => row with { VersionId = "zzz-" + row.VersionId });
        var captures = original.Concat(older).Concat(equivalentLatest).Reverse().ToArray();

        // Act
        var actual = new MacroMlFeatureBuilder(captures).Build("AAPL", Start, Options());

        // Assert
        Assert.That(actual.Id, Is.EqualTo(expected.Id));
        Assert.That(actual.Values, Is.EqualTo(expected.Values));
        Assert.That(actual.SourceVersions, Is.EqualTo(expected.SourceVersions));
    }

    [Test]
    public void Build_StaleSources_UsesExplicitMissingFlags()
    {
        var result = new MacroMlFeatureBuilder(Vintages()).Build("AAPL", Start.AddYears(10), Options());

        Assert.That(result.Values, Is.All.Zero);
    }

    [Test]
    public void Train_NativePipeline_RoundTripsAndEmitsMacroSignal()
    {
        var model = new MacroMlTrainer().Train(Rows(), Options(), Start.AddDays(300), ["AAPL"]);
        var reopened = JsonSerializer.Deserialize<MacroMlModel>(JsonSerializer.Serialize(model))!;
        var snapshot = new MacroMlFeatureBuilder(Vintages()).Build("MSFT", Start.AddDays(310), Options());

        var forecast = new MacroMlPredictor(reopened).Predict(snapshot);

        Assert.That(forecast.Engine, Is.EqualTo("Macro"));
        Assert.That(forecast.Probabilities.Sum(), Is.EqualTo(1).Within(1e-9));
        Assert.That(forecast.Probabilities, Is.EqualTo(new MacroMlPredictor(model).Predict(snapshot).Probabilities));
        Assert.That(model.TrainingKnowledgeThrough, Is.LessThan(model.CalibrationStart));
        Assert.That(model.KnowledgeThrough, Is.LessThan(snapshot.DecisionAt));
    }

    [Test]
    public void Train_ExternalOrImmatureOrDuplicateLabels_RejectsLeakage()
    {
        var rows = Rows();
        var trainer = new MacroMlTrainer();

        Assert.Throws<ArgumentException>(() => trainer.Train(rows, Options(), Start.AddDays(200), ["AAPL"]));
        Assert.Throws<ArgumentException>(() => trainer.Train(rows, Options(), Start.AddDays(300), ["XOM"]));
        Assert.Throws<ArgumentException>(() => trainer.Train(rows.Append(rows[0]).ToArray(), Options(), Start.AddDays(300), ["AAPL"]));
        Assert.Throws<ArgumentException>(() => trainer.Train(rows.Select(row => row with { Class = 0 }).ToArray(), Options(), Start.AddDays(300), ["AAPL"]));
    }

    [Test]
    public void Predict_TamperedArtifactOrWrongKnowledgePolicy_RejectsMismatch()
    {
        var model = new MacroMlTrainer().Train(Rows(), Options(), Start.AddDays(300), ["AAPL"]);
        var snapshot = new MacroMlFeatureBuilder(Vintages()).Build("MSFT", Start.AddDays(310), Options() with
        {
            KnowledgeMode = "HistoricalReconstruction"
        });

        Assert.Throws<ArgumentException>(() => new MacroMlPredictor(model with { Id = "tampered" }));
        Assert.Throws<ArgumentException>(() => new MacroMlPredictor(model).Predict(snapshot));
        Assert.Throws<ArgumentException>(() => new MacroMlPredictor(model).Predict(Rows()[0].Features));
    }

    [Test]
    public async Task StageAsync_IsolatedSqlite_PreservesCandidateWithoutActivation()
    {
        var path = Path.Combine(Path.GetTempPath(), "macro-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var model = new MacroMlTrainer().Train(Rows(), Options(), Start.AddDays(300), ["AAPL"]);
            var store = new SqliteMlResearchStore("Data Source=" + path, MacroMlModel.Engine, model.Options.TargetId);
            await store.InitializeAsync();
            var repository = new MacroMlRepository(store);

            var id = await repository.StageAsync(model, Start.AddDays(400));
            var reopened = await repository.ReadAsync(id);

            Assert.That(reopened!.Id, Is.EqualTo(model.Id));
            Assert.That((await store.ReadRegistryAsync()).CurrentId, Is.Null);
            Assert.That(await repository.ReadAsync("absent"), Is.Null);
            Assert.ThrowsAsync<ArgumentException>(() => repository.StageAsync(model, model.KnowledgeThrough));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Test]
    public void Validate_InvalidConfigurationAndMalformedSnapshots_RejectsUnsafeInputs()
    {
        Assert.Throws<ArgumentException>(() => (Options() with { Currency = "EUR" }).Validate());
        Assert.Throws<ArgumentException>(() => (Options() with { KnowledgeMode = "implicit" }).Validate());
        Assert.Throws<ArgumentException>(() => (Options() with { NumberOfIterations = 0 }).Validate());
        Assert.Throws<ArgumentException>(() => new MacroMlFeatureBuilder([Vintages()[0] with { Value = double.NaN }]));
        var snapshot = Rows()[0].Features;
        Assert.Throws<ArgumentException>(() => (snapshot with { Id = "tampered" }).Validate());
    }

    [Test]
    public void CreateSnapshot_ThirdExpert_PreservesProbabilitiesAndTarget()
    {
        var input = LightGbmMetaTests.Input(20);
        var macro = input.Technical with
        {
            Engine = "Macro",
            ModelId = "macro"
        };
        var options = LightGbmMetaTests.Options() with
        {
            MacroTarget = MetaTargetDefinition.From(macro)
        };

        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input with
        {
            Macro = macro
        }, options, input.Technical.DecisionAt);

        Assert.That(LightGbmMetaFeatures.Names(macro.ClassOrder, options), Does.Contain("Macro.Present"));
        Assert.That(snapshot.Values.Skip(7).Take(3), Is.EqualTo(macro.Probabilities.Select(value => (float)value)));
        Assert.Throws<ArgumentException>(() => LightGbmMetaFeatures.CreateSnapshot(input with { Macro = macro with { TargetId = "wrong" } }, options, input.Technical.DecisionAt));
    }

    [Test]
    public void Predict_MissingConfiguredMacro_WithholdsForecast()
    {
        var options = LightGbmMetaTests.Options() with
        {
            MacroTarget = MetaTargetDefinition.From(LightGbmMetaTests.Input(0).Technical)
        };
        var rows = Enumerable.Range(0, 240).Select(i => new LightGbmMetaRow(LightGbmMetaTests.Input(i) with
        {
            Macro = LightGbmMetaTests.Input(i).Technical with
            {
                Engine = "Macro",
                ModelId = "macro"
            }
        }, LightGbmMetaTests.Input(i).Technical.DecisionAt.AddDays(3), i % 3)).ToArray();
        var model = new LightGbmMetaTrainer().Train(rows, options, rows[^1].Input.Technical.DecisionAt.AddDays(30), ["AAPL"]);
        var input = LightGbmMetaTests.Input(500);
        var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, options, input.Technical.DecisionAt);

        Assert.Throws<InvalidOperationException>(() => new LightGbmMetaPredictor(model).Predict(snapshot));
    }
}
