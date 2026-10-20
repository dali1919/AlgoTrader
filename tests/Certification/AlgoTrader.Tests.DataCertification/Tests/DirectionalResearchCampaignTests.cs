using AlgoTrader.HostV6;

namespace AlgoTrader.Tests.DataCertification.Tests;

public sealed class DirectionalResearchCampaignTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void RunAsync_PreexistingOutput_RejectsOverwriteAndPreservesEvidence(bool file)
    {
        var folder = Path.Combine(Path.GetTempPath(), "directional-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = file ? Path.Combine(folder, "report.json") : folder;
        if (file)
        {
            File.WriteAllText(path, "retained evidence");
        }

        try
        {
            Assert.ThrowsAsync<InvalidOperationException>(() => DirectionalResearchCampaign.RunAsync("unused-root", path));
            Assert.That(Directory.Exists(folder), Is.True);
            if (file)
            {
                Assert.That(File.ReadAllText(path), Is.EqualTo("retained evidence"));
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
