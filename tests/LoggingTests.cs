using DaywardGallery.Infrastructure;
using Microsoft.Extensions.Logging;

namespace DaywardGallery.Tests;

[TestClass]
public class LoggingTests
{
    [TestMethod]
    [DataRow("Development", true)]
    [DataRow("Production", false)]
    public void EmbeddedSettingsControlFileOutput(string environmentName, bool expectDebug)
    {
        using var workspace = new TestWorkspace();
        var directory = workspace.GetPath("Logs");
        using (var logger = StartupExtensions.CreateLogger(directory, environmentName))
        using (var factory = LoggerFactory.Create(builder => builder.ConfigureLogging(logger)))
        {
            var app = factory.CreateLogger("DaywardGallery.Test");
            app.LogTrace("Trace event");
            app.LogError(new IOException("Write failed"), "Settings error");
            app.LogDebug("Debug event");
            app.LogInformation("Loaded {Count} photos", 42);
            var framework = factory.CreateLogger("Microsoft.EntityFrameworkCore.Database");
            framework.LogInformation("Filtered event");
            framework.LogWarning(new IOException("Test failure"), "Database warning");
        }

        var file = Directory.GetFiles(directory, "DaywardGallery_????????.log").Single();
        using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
        using var reader = new StreamReader(stream);
        var output = reader.ReadToEnd();
        Assert.AreEqual(expectDebug, output.Contains("Debug event"));
        Assert.IsFalse(output.Contains("Trace event"));
        Assert.IsFalse(output.Contains(environmentName));
        StringAssert.Contains(output, "ERR |");
        StringAssert.Contains(output, "Write failed");
        StringAssert.Matches(output, new(@"INF \|\s*\d+ \|\s*DaywardGallery\.Test \| Loaded 42 photos"));
        Assert.IsFalse(output.Contains("Filtered event"));
        StringAssert.Contains(output, "Database warning");
        StringAssert.Contains(output, "Test failure");
    }

    [TestMethod]
    public void KeepsSevenNewestTextLogsAndLeavesLegacyLogsAlone()
    {
        using var workspace = new TestWorkspace();
        var legacy = workspace.GetPath("DaywardGallery-20200101.jsonl");
        File.WriteAllText(legacy, "legacy");
        for (var day = 1; day <= 7; day++)
        {
            File.WriteAllText(workspace.GetPath($"DaywardGallery_2020010{day}.log"), "old");
        }

        using (var logger = StartupExtensions.CreateLogger(workspace.DirectoryPath, "Production"))
        {
            logger.Information("New log");
        }

        var files = Directory.GetFiles(workspace.DirectoryPath, "DaywardGallery_*.log");
        Assert.HasCount(7, files);
        Assert.IsFalse(File.Exists(workspace.GetPath("DaywardGallery_20200101.log")));
        Assert.IsTrue(File.Exists(workspace.GetPath("DaywardGallery_20200102.log")));
        Assert.IsTrue(files.Any(file => File.ReadAllText(file).Contains("New log")));
        Assert.AreEqual("legacy", File.ReadAllText(legacy));
    }

    [TestMethod]
    public void UnavailableLogDirectoryDoesNotStopApplicationLogging()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("Logs");
        File.WriteAllText(path, "existing file");
        using var logger = StartupExtensions.CreateLogger(path, StartupExtensions.EnvironmentName);
        logger.Warning("Cannot write to the log directory");
        Assert.AreEqual("existing file", File.ReadAllText(path));
    }
}
