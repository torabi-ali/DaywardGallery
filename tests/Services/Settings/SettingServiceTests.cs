using System.Text;
using Microsoft.Extensions.Configuration;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace DaywardGallery.Tests.Services.Settings;

[TestClass]
public class SettingServiceTests
{
    private readonly TestWorkspace _workspace = new();

    private string SettingsPath => _workspace.GetPath("appsettings.json");

    /// <summary>
    /// Loads test preferences using the selected environment's embedded configuration.
    /// </summary>
    private ApplicationSettings LoadSettings(bool isDevelopment = false, Func<bool>? hasStartupRegistration = null) =>
        LoadSettings(StartupExtensions.CreateConfiguration(isDevelopment), hasStartupRegistration);

    /// <summary>
    /// Loads the test file with supplied defaults and an optional startup registration lookup.
    /// </summary>
    private ApplicationSettings LoadSettings(IConfiguration configuration, Func<bool>? hasStartupRegistration = null) =>
        new SettingService(SettingsPath, configuration.GetApplicationDefaults(), hasStartupRegistration).Load();

    /// <summary>
    /// Creates an isolated settings store for the requested environment.
    /// </summary>
    private SettingService CreateService(bool isDevelopment = false) =>
        new(SettingsPath, StartupExtensions.CreateConfiguration(isDevelopment).GetApplicationDefaults());

    /// <summary>
    /// Deletes the temporary settings directory after each test.
    /// </summary>
    [TestCleanup]
    public void DeleteTemporaryDirectory() => _workspace.Dispose();

    /// <summary>
    /// Verifies that installer edits preserve external changes to unrelated preferences.
    /// </summary>
    [TestMethod]
    public void InstallerUpdatesOnlyTheStartupChoiceAfterAnExternalEdit()
    {
        var service = CreateService();
        var settings = service.Load();
        Assert.IsFalse(File.Exists(SettingsPath));
        File.WriteAllText(SettingsPath, """
            { "applicationsettings": { "runonstartup": true, "FutureOption": 42 }, "Other": true }
            """);

        SettingService.SaveStartupChoice(SettingsPath, false);

        Assert.AreEqual(settings with { RunOnStartup = false }, service.Load());
        using var file = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        var section = file.RootElement.GetProperty("applicationsettings");
        Assert.AreEqual(42, section.GetProperty("FutureOption").GetInt32());
        Assert.IsTrue(file.RootElement.GetProperty("Other").GetBoolean());
    }

    /// <summary>
    /// Checks that installation leaves malformed settings available for repair.
    /// </summary>
    [TestMethod]
    public void InstallerLeavesInvalidSettingsIntact()
    {
        const string original = """{ "ApplicationSettings": [] }""";
        File.WriteAllText(SettingsPath, original);

        var error = Assert.ThrowsExactly<JsonException>(() => SettingService.SaveStartupChoice(SettingsPath, true));

        StringAssert.Contains(error.Message, "ApplicationSettings");
        Assert.AreEqual(original, File.ReadAllText(SettingsPath));
    }

    /// <summary>
    /// Verifies that startup can retry a repaired file and share the resulting settings instance.
    /// </summary>
    [TestMethod]
    public void StartupRetriesAfterRepairAndSharesTheLoadedSettings()
    {
        File.WriteAllText(SettingsPath, "{");
        var services = new ServiceCollection();
        services.AddSettings(StartupExtensions.CreateConfiguration(isDevelopment: true), SettingsPath);
        using var provider = services.BuildServiceProvider();

        Assert.Throws<JsonException>(() => provider.GetRequiredService<ApplicationSettings>());
        File.WriteAllText(SettingsPath, """{ "ApplicationSettings": { "AutomaticUpdates": true } }""");

        var settings = provider.GetRequiredService<ApplicationSettings>();
        Assert.IsTrue(settings.AutomaticUpdates);
        Assert.IsFalse(settings.RunOnStartup);
        Assert.AreSame(settings, provider.GetRequiredService<ApplicationSettings>());
        provider.GetRequiredService<ISettingService>().SaveData(settings);
        Assert.AreEqual(settings, LoadSettings(isDevelopment: true));
    }

    /// <summary>
    /// Checks that reset retains unknown values and the installed sign-in preference.
    /// </summary>
    [TestMethod]
    public void ResetPreservesUnknownValuesAndTheInstalledStartupChoice()
    {
        File.WriteAllText(SettingsPath, """
            {
                "ApplicationSettings": { "AutomaticUpdates": false, "BasePath": "old", "Extra": 42 },
                "Other": true
            }
            """);
        var services = new ServiceCollection();
        services.AddSettings(StartupExtensions.CreateConfiguration(isDevelopment: false), SettingsPath, () => false);
        using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<ISettingService>();
        var defaults = service.GetDefaults();

        service.SaveData(defaults);

        Assert.AreEqual(defaults, LoadSettings(hasStartupRegistration: () => false));
        using var file = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        var section = file.RootElement.GetProperty("ApplicationSettings");
        Assert.IsTrue(section.GetProperty("RunOnStartup").GetBoolean());
        Assert.IsFalse(section.TryGetProperty("BasePath", out _));
        Assert.IsFalse(section.TryGetProperty("AutomaticUpdates", out _));
        Assert.AreEqual(42, section.GetProperty("Extra").GetInt32());
        Assert.IsTrue(file.RootElement.GetProperty("Other").GetBoolean());
    }

    /// <summary>
    /// Verifies that editing input or loaded preferences cannot mutate stored defaults.
    /// </summary>
    [TestMethod]
    public void ChangesToTheOriginalOrLoadedSettingsDoNotChangeTheDefaults()
    {
        var defaults = new ApplicationSettings { BasePath = "original", AutomaticUpdates = false };
        var service = new SettingService(SettingsPath, defaults);
        var expected = defaults with { };

        defaults.BasePath = "changed";
        service.Load().AutomaticUpdates = true;

        Assert.AreEqual(expected, service.GetDefaults());
        service.SaveData(expected);
        using var file = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        Assert.AreEqual(0, file.RootElement.GetProperty("ApplicationSettings").GetPropertyCount());
    }

    /// <summary>
    /// Checks that a missing overrides file yields the embedded preferences.
    /// </summary>
    [TestMethod]
    public void LoadSettingsReturnsEmbeddedDefaultsWhenNoOverridesExist()
    {
        var settings = LoadSettings();

        Assert.AreEqual(new ApplicationSettings
        {
            RunOnStartup = true,
            InitialLoadingImageCount = 10,
            BasePath = Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\Pictures\DaywardGallery")
        }, settings);
        Assert.IsFalse(File.Exists(SettingsPath));
    }

    /// <summary>
    /// Verifies that Windows registration supplies an unspecified installed sign-in preference.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LoadSettingsUsesTheInstalledStartupRegistrationWhenThereIsNoOverride(bool registered)
    {
        File.WriteAllText(SettingsPath, """{ "ApplicationSettings": { "InitialLoadingImageCount": 4 } }""");
        var settings = LoadSettings(hasStartupRegistration: () => registered);

        Assert.AreEqual(registered, settings.RunOnStartup);
        Assert.IsTrue(settings.AutomaticUpdates);
        Assert.IsTrue(settings.AutomaticBingDownloads);
        Assert.AreEqual(4, settings.InitialLoadingImageCount);
    }

    /// <summary>
    /// Checks that saving a startup choice leaves unrelated settings untouched.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SaveStartupChoicePersistsTheChoiceWithoutOverridingOtherSettings(bool enabled)
    {
        File.WriteAllText(SettingsPath, """{ "ApplicationSettings": { "InitialLoadingImageCount": 5 } }""");
        SettingService.SaveStartupChoice(SettingsPath, enabled);
        var settings = LoadSettings(hasStartupRegistration: () =>
            throw new AssertFailedException("The saved choice should take precedence."));

        Assert.AreEqual(enabled, settings.RunOnStartup);
        Assert.AreEqual(5, settings.InitialLoadingImageCount);
        using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        Assert.IsFalse(document.RootElement.GetProperty("ApplicationSettings").TryGetProperty("BasePath", out _));
    }

    /// <summary>
    /// Verifies that user preferences override development-specific defaults.
    /// </summary>
    [TestMethod]
    public void DevelopmentUsesSeparateDefaultsAndHonorsUserOverrides()
    {
        var service = CreateService(isDevelopment: true);

        var defaults = LoadSettings(isDevelopment: true);
        Assert.IsFalse(defaults.RunOnStartup);
        Assert.AreEqual(10, defaults.InitialLoadingImageCount);
        Assert.IsFalse(defaults.AutomaticUpdates);
        Assert.IsTrue(defaults.AutomaticBingDownloads);
        Assert.AreEqual(Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\Pictures\DaywardGallery.Dev"),
            defaults.BasePath);

        defaults.BasePath = _workspace.GetPath("TestWallpapers");
        service.SaveData(defaults);
        Assert.AreEqual(defaults, LoadSettings(isDevelopment: true));
    }

    /// <summary>
    /// Checks that reload uses fresh development defaults and isolates logging from user edits.
    /// </summary>
    [TestMethod]
    public void ReloadUsesFreshDevelopmentDefaultsAndKeepsUserChangesOutOfLogging()
    {
        var configuration = StartupExtensions.CreateConfiguration(isDevelopment: true);
        File.WriteAllText(SettingsPath, """
            {
                "ApplicationSettings": { "AutomaticUpdates": true },
                "Serilog": { "MinimumLevel": { "Default": "Verbose" } }
            }
            """);

        var first = LoadSettings(configuration);
        Assert.IsTrue(first.AutomaticUpdates);
        Assert.IsFalse(first.RunOnStartup);
        Assert.AreEqual("Debug", configuration["Serilog:MinimumLevel:Default"]);

        File.WriteAllText(SettingsPath, """{ "ApplicationSettings": { "RunOnStartup": true } }""");
        var second = LoadSettings(configuration);
        Assert.IsFalse(second.AutomaticUpdates);
        Assert.IsTrue(second.RunOnStartup);
        Assert.IsFalse(first.RunOnStartup);
    }

    /// <summary>
    /// Verifies that saved overrides survive a fresh load.
    /// </summary>
    [TestMethod]
    public void SaveDataPreservesOverridesAfterReload()
    {
        var service = CreateService();
        var overrides = new ApplicationSettings
        {
            RunOnStartup = false,
            AutomaticUpdates = false,
            InitialLoadingImageCount = 4,
            BasePath = _workspace.GetPath("SavedWallpapers")
        };

        service.SaveData(overrides);

        var reloaded = LoadSettings();
        Assert.AreEqual(overrides, reloaded);
    }

    /// <summary>
    /// Checks that values of the wrong JSON type are rejected without rewriting the document.
    /// </summary>
    [TestMethod]
    [DataRow("RunOnStartup", "null")]
    [DataRow("RunOnStartup", "\"False\"")]
    [DataRow("RunOnStartup", "\"enabled\"")]
    [DataRow("RunOnStartup", "{}")]
    [DataRow("AutomaticUpdates", "\"true\"")]
    [DataRow("AutomaticUpdates", "\"sometimes\"")]
    [DataRow("InitialLoadingImageCount", "\"12\"")]
    [DataRow("InitialLoadingImageCount", "\"invalid\"")]
    [DataRow("BasePath", "42")]
    public void LoadRejectsWrongJsonTypesWithoutChangingTheFile(string name, string value)
    {
        var json = $$"""{ "ApplicationSettings": { "{{name}}": {{value}} } }""";
        File.WriteAllText(SettingsPath, json);

        var error = Assert.ThrowsExactly<JsonException>(() => LoadSettings(hasStartupRegistration: () => true));

        StringAssert.Contains(error.Message, name);
        Assert.AreEqual(json, File.ReadAllText(SettingsPath));
    }

    /// <summary>
    /// Verifies that explicit JSON values take precedence and defaults fill missing keys.
    /// </summary>
    [TestMethod]
    public void LoadSettingsUsesJsonAndFillsMissingKeys()
    {
        File.WriteAllText(SettingsPath, """
            { "ApplicationSettings": { "RunOnStartup": false, "BasePath": "%USERPROFILE%\\Wallpapers" } }
            """);

        var settings = LoadSettings();

        Assert.IsFalse(settings.RunOnStartup);
        Assert.AreEqual(10, settings.InitialLoadingImageCount);
        Assert.AreEqual(Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\Wallpapers"), settings.BasePath);
    }

    /// <summary>
    /// Checks that saving known preferences preserves unfamiliar keys and sections.
    /// </summary>
    [TestMethod]
    public void SaveDataPreservesUnknownKeysAndSections()
    {
        File.WriteAllText(SettingsPath, """
            {
                // This file was edited outside the app.
                "applicationsettings": { "basepath": "old", "FutureOption": true },
                "Other": { "Value": 42 },
            }
            """, Encoding.Unicode);
        var service = CreateService();
        var settings = new ApplicationSettings { BasePath = _workspace.GetPath("Wallpapers") };

        Assert.AreEqual("old", LoadSettings().BasePath);
        service.SaveData(settings);

        using var document = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        var savedSection = document.RootElement.GetProperty("applicationsettings");
        Assert.IsTrue(savedSection.GetProperty("FutureOption").GetBoolean());
        Assert.AreEqual(42, document.RootElement.GetProperty("Other").GetProperty("Value").GetInt32());
        Assert.AreEqual(settings, LoadSettings());
    }

    /// <summary>
    /// Verifies that malformed settings block reads and writes until repaired.
    /// </summary>
    [TestMethod]
    [DataRow("{ \"ApplicationSettings\": ")]
    [DataRow("[]")]
    [DataRow("""{ "ApplicationSettings": null }""")]
    [DataRow("""{ "ApplicationSettings": { "RunOnStartup": true, "RunOnStartup": false } }""")]
    [DataRow("{ \"ApplicationSettings\": [{ \"FutureOption\": true }] }")]
    public void LoadAndSaveRejectMalformedFilesAndAllowRepair(string malformed)
    {
        File.WriteAllText(SettingsPath, malformed);
        var service = CreateService();

        var settings = new ApplicationSettings { BasePath = _workspace.DirectoryPath };

        Assert.Throws<JsonException>(() => LoadSettings());
        Assert.Throws<JsonException>(() => service.SaveData(settings));

        Assert.AreEqual(malformed, File.ReadAllText(SettingsPath));

        File.Delete(SettingsPath);
        Assert.AreEqual(Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\Pictures\DaywardGallery"),
            LoadSettings().BasePath);
    }

    /// <summary>
    /// Checks that replacement failure preserves the original and cleans up the temporary file.
    /// </summary>
    [TestMethod]
    public void SaveDataKeepsOriginalAndRemovesTemporaryFileWhenReplacementFails()
    {
        const string original = "{}";
        File.WriteAllText(SettingsPath, original);
        using var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var service = CreateService();

        var settings = new ApplicationSettings { BasePath = _workspace.DirectoryPath };
        var failure = Assert.Throws<Exception>(() => service.SaveData(settings));

        Assert.IsTrue(failure is IOException or UnauthorizedAccessException);
        Assert.AreEqual(original, File.ReadAllText(SettingsPath));
        CollectionAssert.AreEqual(new[] { SettingsPath }, Directory.GetFiles(_workspace.DirectoryPath));
    }

    /// <summary>
    /// Verifies that an empty wallpaper path cannot be saved.
    /// </summary>
    [TestMethod]
    public void SaveDataRejectsBlankWallpaperPath()
    {
        var service = CreateService();

        Assert.ThrowsExactly<ArgumentException>(() => service.SaveData(new ApplicationSettings { BasePath = " " }));
        Assert.IsFalse(File.Exists(SettingsPath));
    }

    /// <summary>
    /// Checks that a blank wallpaper path is rejected when loading overrides.
    /// </summary>
    [TestMethod]
    public void LoadSettingsRejectsBlankWallpaperPath()
    {
        File.WriteAllText(SettingsPath, """{ "ApplicationSettings": { "BasePath": " " } }""");
        Assert.ThrowsExactly<ArgumentException>(() => LoadSettings());
    }
}
