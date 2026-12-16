namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class WindowsBackgroundActivityTests
{
    [TestMethod]
    [DataRow(0u, true)]
    [DataRow(1u, false)]
    [DataRow(2u, true)]
    [DataRow(4u, true)]
    [DataRow(0x20002u, true)]
    [DataRow(0x20001u, false)]
    public void OnlyUnrestrictedCostAllowsAutomaticRequests(uint cost, bool defer)
    {
        Assert.AreEqual(defer, WindowsBackgroundActivity.ClassifyNetworkCost(0, cost).Defer);
    }

    [TestMethod]
    [DataRow(unchecked((int)0x8000000A), true)] // E_PENDING
    [DataRow(unchecked((int)0x800704C6), true)] // ERROR_NO_NETWORK
    [DataRow(unchecked((int)0x80070032), false)] // ERROR_NOT_SUPPORTED
    public void TemporaryNetworkErrorsDeferAutomaticRequests(int result, bool defer)
    {
        Assert.AreEqual((defer, false), WindowsBackgroundActivity.ClassifyNetworkCost(result, 0));
    }

    [TestMethod]
    [DataRow(0u, false)]
    [DataRow(1u, false)]
    [DataRow(2u, true)]
    [DataRow(4u, true)]
    [DataRow(0x20002u, true)]
    public void OnlyFixedAndVariableCostsShowAsMetered(uint cost, bool metered)
    {
        Assert.AreEqual(metered, WindowsBackgroundActivity.ClassifyNetworkCost(0, cost).Metered);
    }
}
