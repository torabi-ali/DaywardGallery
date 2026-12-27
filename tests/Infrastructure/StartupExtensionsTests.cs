using DaywardGallery.Services.Wallpapers;

namespace DaywardGallery.Tests.Infrastructure;

[TestClass]
public class StartupExtensionsTests
{
    /// <summary>
    /// Checks that both clients omit cookies and only the release client follows redirects.
    /// </summary>
    [TestMethod]
    [DataRow(BingDownloaderService.ClientName, false)]
    [DataRow(nameof(ReleaseUpdates), true)]
    public void DownloadClientsDisableCookiesAndKeepRedirectPolicy(string clientName, bool allowRedirects)
    {
        using var installation = new WindowsInstallation();
        using var logger = new Serilog.LoggerConfiguration().CreateLogger();
        using var services = StartupExtensions.CreateServices(installation, logger,
            StartupExtensions.CreateConfiguration(isDevelopment: false));
        var factory = services.GetRequiredService<IHttpMessageHandlerFactory>();
        using var pipeline = factory.CreateHandler(clientName);
        var handler = pipeline;
        while (handler is DelegatingHandler { InnerHandler: { } inner })
        {
            handler = inner;
        }

        Assert.IsInstanceOfType<HttpClientHandler>(handler);
        var client = (HttpClientHandler)handler;
        Assert.IsFalse(client.UseCookies);
        Assert.AreEqual(allowRedirects, client.AllowAutoRedirect);
    }

    /// <summary>
    /// Verifies that source builds accept supported environment names.
    /// </summary>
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

    /// <summary>
    /// Checks that an unknown environment stops source build startup.
    /// </summary>
    [TestMethod]
    public void SourceBuildRejectsUnsupportedEnvironment()
    {
        var name = StartupExtensions.ResolveEnvironmentName(false, " Staging ");
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => StartupExtensions.ValidateEnvironment(name));
        StringAssert.Contains(error.Message, "DaywardGallery launch profile");
    }

    /// <summary>
    /// Verifies that packaged builds ignore development environment overrides.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("  ")]
    [DataRow("Development")]
    [DataRow(" development ")]
    [DataRow("Staging")]
    public void PublishedBundleAlwaysUsesProduction(string? environment)
    {
        Assert.AreEqual("Production", StartupExtensions.ResolveEnvironmentName(true, environment));
    }

    /// <summary>
    /// Checks that embedded logging settings determine whether files are written.
    /// </summary>
    [TestMethod]
    [DataRow("Development", true)]
    [DataRow("Production", false)]
    public void EmbeddedSettingsControlFileOutput(string environmentName, bool expectDebug)
    {
        using var workspace = new TestWorkspace();
        using var activity = new System.Diagnostics.Activity("test.refresh").Start();
        var directory = workspace.GetPath("Logs");
        var configuration = StartupExtensions.CreateConfiguration(environmentName == "Development");
        using (var logger = StartupExtensions.CreateLogger(directory, configuration))
        using (var factory = LoggerFactory.Create(builder => builder.ConfigureLogging(logger)))
        {
            var app = factory.CreateLogger("DaywardGallery.Test");
            app.LogTrace("Trace event");
            app.LogError(new IOException("Write failed"), "Settings error");
            app.LogDebug("Debug event");
            app.LogInformation(new EventId(201, "gallery.refresh.completed"), "Loaded {Count} photos", 42);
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
        StringAssert.Contains(output, "gallery.refresh.completed");
        StringAssert.Contains(output, activity.TraceId.ToString());
        StringAssert.Contains(output, activity.SpanId.ToString());
        Assert.IsFalse(output.Contains("Filtered event"));
        StringAssert.Contains(output, "Database warning");
        StringAssert.Contains(output, "Test failure");
    }

    /// <summary>
    /// Verifies that log rotation keeps seven recent text files and preserves legacy logs.
    /// </summary>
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

        var configuration = StartupExtensions.CreateConfiguration(isDevelopment: false);
        using (var logger = StartupExtensions.CreateLogger(workspace.DirectoryPath, configuration))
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

    /// <summary>
    /// Checks that logging continues when the log directory is inaccessible.
    /// </summary>
    [TestMethod]
    public void UnavailableLogDirectoryDoesNotStopApplicationLogging()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.GetPath("Logs");
        File.WriteAllText(path, "existing file");
        var configuration = StartupExtensions.CreateConfiguration(StartupExtensions.IsDevelopment);
        using var logger = StartupExtensions.CreateLogger(path, configuration);
        logger.Warning("Cannot write to the log directory");
        Assert.AreEqual("existing file", File.ReadAllText(path));
    }
}
