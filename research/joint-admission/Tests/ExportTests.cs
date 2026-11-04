using System.Text.Json;
using NUnit.Framework;

namespace JointAdmission.Tests;

[TestFixture]
public sealed class ExportTests
{
    [Test]
    public void Run_QualifiedSyntheticInputs_ExportsOnlyMatureNativeLabels()
    {
        using var fixture = new ExportFixture();
        fixture.Run();
        var medium = File.ReadAllLines(Path.Combine(fixture.Output, "training-63.jsonl"));
        var inference = File.ReadAllLines(Path.Combine(fixture.Output, "inference-63.jsonl"));
        Assert.That(medium, Has.Length.EqualTo(18));
        Assert.That(inference, Has.Length.EqualTo(63));
        Assert.That(File.ReadAllLines(Path.Combine(fixture.Output, "training-252.jsonl")), Is.Empty);
        using var row = JsonDocument.Parse(medium[0]);
        Assert.That(row.RootElement.GetProperty("Technical").GetArrayLength(), Is.EqualTo(50));
        Assert.That(row.RootElement.GetProperty("Technical").EnumerateArray().Skip(44).Take(5).All(value => value.GetDouble() == 0), Is.True);
        Assert.That(row.RootElement.GetProperty("Fundamental").GetArrayLength(), Is.EqualTo(9));
    }

    [Test]
    public void Run_IndependentOpenConflicts_RejectsBeforeOutput()
    {
        using var fixture = new ExportFixture(priceConflict: true);
        Assert.Throws<InvalidDataException>(() => fixture.Run());
        Assert.That(Directory.Exists(fixture.Output), Is.False);
    }

    [Test]
    public void Run_UnreviewedSplit_RejectsBeforeOutput()
    {
        using var fixture = new ExportFixture(noncashEvent: true);
        Assert.Throws<InvalidDataException>(() => fixture.Run());
        Assert.That(Directory.Exists(fixture.Output), Is.False);
    }

    [Test]
    public void Run_LegacyDebtProof_RejectsBeforeOutput()
    {
        using var fixture = new ExportFixture(badDebt: true);
        Assert.Throws<InvalidDataException>(() => fixture.Run());
        Assert.That(Directory.Exists(fixture.Output), Is.False);
    }

    [Test]
    public void Run_NoCompleteFundamentals_RejectsEmptyAdmission()
    {
        using var fixture = new ExportFixture(complete: false);
        Assert.Throws<InvalidDataException>(() => fixture.Run());
    }

    [Test]
    public void Run_AmbiguousDatedIdentity_RejectsBeforeOutput()
    {
        using var fixture = new ExportFixture();
        var scope = fixture.Policy.Scopes[0];
        var conflict = scope.Registry[0] with { SecurityId = "different-security" };
        Assert.Throws<InvalidDataException>(() => fixture.Run(fixture.Policy with { Scopes = [scope with { Registry = [scope.Registry[0], conflict] }] }));
    }

    [Test]
    public void Run_PreexistingOutput_RefusesOverwrite()
    {
        using var fixture = new ExportFixture();
        fixture.Run();
        Assert.Throws<InvalidDataException>(() => fixture.Run());
    }
}
