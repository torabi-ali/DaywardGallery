using DaywardGallery.Infrastructure;

namespace DaywardGallery.Tests.Infrastructure;

[TestClass]
public class StartupExtensionsTests
{
    [TestMethod]
    [DataRow(null, "Production")]
    [DataRow("", "Production")]
    [DataRow("  ", "Production")]
    [DataRow("Development", "Development")]
    [DataRow(" development ", "Development")]
    [DataRow("Production", "Production")]
    [DataRow(" PRODUCTION ", "Production")]
    public void SourceBuildAcceptsEnvironment(string? environment, string expectedName)
    {
        var name = StartupExtensions.ResolveEnvironmentName(false, environment);
        Assert.AreEqual(expectedName, name);
        StartupExtensions.ValidateEnvironment(name);
    }

    [TestMethod]
    public void SourceBuildRejectsUnsupportedEnvironment()
    {
        var name = StartupExtensions.ResolveEnvironmentName(false, " Staging ");
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => StartupExtensions.ValidateEnvironment(name));
        StringAssert.Contains(error.Message, "DaywardGallery launch profile");
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("  ")]
    [DataRow("Development")]
    [DataRow(" development ")]
    [DataRow("Staging")]
    public void SingleFileAlwaysUsesProduction(string? environment)
    {
        Assert.AreEqual("Production", StartupExtensions.ResolveEnvironmentName(true, environment));
    }
}
