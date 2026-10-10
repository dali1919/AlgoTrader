using AlgoTrader.Host;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class ApiRequestAuthorizationTests
{
    [TestCase(null, "supplied")]
    [TestCase("", "supplied")]
    [TestCase("configured", null)]
    [TestCase("configured", "")]
    [TestCase("configured", "wrong")]
    [TestCase("configured", "Configured")]
    public void IsAuthorized_RejectsMissingOrMismatchedTokens(string? configured, string? supplied)
    {
        Assert.That(ApiRequestAuthorization.IsAuthorized(configured, supplied), Is.False);
    }

    [Test]
    public void IsAuthorized_AcceptsExactConfiguredToken()
    {
        Assert.That(ApiRequestAuthorization.IsAuthorized("operator-secret", "operator-secret"), Is.True);
    }

    [Test]
    public void IsAuthorized_RejectsUnicodeTokenWithDifferentUtf8Length()
    {
        Assert.That(ApiRequestAuthorization.IsAuthorized("é", "e"), Is.False);
    }
}
