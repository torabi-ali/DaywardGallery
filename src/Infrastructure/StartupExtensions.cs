using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Reflection;
using DaywardGallery.Services.Wallpapers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Serilog;

namespace DaywardGallery.Infrastructure;

internal static class StartupExtensions
{
    private const string Development = "Development";
    private const string Production = "Production";

    [UnconditionalSuppressMessage("SingleFile", "IL3000", Justification = "An empty location identifies the release bundle.")]
    internal static bool IsSingleFile => string.IsNullOrEmpty(typeof(StartupExtensions).Assembly.Location);

    internal static string EnvironmentName { get; } =
        ResolveEnvironmentName(IsSingleFile, Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"));

    /// <summary>
    /// Selects the application environment and forces single-file builds to use Production.
    /// </summary>
    internal static string ResolveEnvironmentName(bool isSingleFile, string? environment)
    {
        var name = environment?.Trim();
        if (isSingleFile || string.IsNullOrEmpty(name) || name.Equals(Production, StringComparison.OrdinalIgnoreCase))
        {
            return Production;
        }

        return name.Equals(Development, StringComparison.OrdinalIgnoreCase) ? Development : name;
    }

    internal static bool IsDevelopment => EnvironmentName == Development;

    /// <summary>
    /// Rejects unsupported environment names before startup.
    /// </summary>
    internal static void ValidateEnvironment(string name)
    {
        if (name is not (Development or Production))
        {
            throw new InvalidOperationException(
                "Use the DaywardGallery launch profile for development or unset DOTNET_ENVIRONMENT for production.");
        }
    }

    /// <summary>
    /// Builds the service provider for settings, SQLite, downloads, updates, and logging.
    /// </summary>
    internal static ServiceProvider CreateServices(WindowsInstallation installation, Serilog.ILogger logger,
        IConfiguration configuration)
    {
        var services = new ServiceCollection();
        var connectionString = new SqliteConnectionStringBuilder { DataSource = WindowsInstallation.DatabasePath };
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connectionString.ToString()), ServiceLifetime.Singleton);

        services.AddHttpClient<ReleaseUpdates>(client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"DaywardGallery/{WindowsInstallation.CurrentVersion}");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseCookies = false });
        services.AddHttpClient(BingDownloaderService.ClientName, client =>
        {
            client.BaseAddress = BingDownloaderService.BaseAddress;
            client.Timeout = TimeSpan.FromSeconds(20);
            client.MaxResponseContentBufferSize = 32 * 1024 * 1024;
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"DaywardGallery/{WindowsInstallation.CurrentVersion}");
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddSingleton<IBingDownloaderService>(provider => new BingDownloaderService(
            provider.GetRequiredService<IHttpClientFactory>(),
            Path.Combine(WindowsInstallation.DataDirectory, "bing-wallpaper.json"),
            provider.GetRequiredService<ILogger<BingDownloaderService>>(), TimeProvider.System, BingMarket.GetWindowsMarket,
            provider.GetRequiredService<WallpaperLibrary>(), WindowsBackgroundActivity.PauseBingDownloads));
        services.AddSingleton(installation);

        services.AddLogging(logging => logging.ConfigureLogging(logger));

        services.AddSettings(configuration, WindowsInstallation.UserSettingsPath,
            WindowsInstallation.IsInstalled ? WindowsInstallation.HasStartupRegistration : null);

        services.AddSingleton<WallpaperLibrary>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Registers the settings store and shares the loaded preferences across the application.
    /// </summary>
    internal static void AddSettings(this IServiceCollection services, IConfiguration configuration,
        string path, Func<bool>? hasStartupRegistration = null)
    {
        var service = new SettingService(path, configuration.GetApplicationDefaults(), hasStartupRegistration);
        services.AddSingleton<ISettingService>(service);
        services.AddSingleton(_ => service.Load());
    }

    /// <summary>
    /// Binds application defaults from the supplied configuration.
    /// </summary>
    internal static ApplicationSettings GetApplicationDefaults(this IConfiguration configuration)
    {
        var settings = configuration.GetRequiredSection(nameof(ApplicationSettings)).Get<ApplicationSettings>()
            ?? throw new InvalidOperationException("Application settings are missing.");
        settings.BasePath = Environment.ExpandEnvironmentVariables(settings.BasePath);
        return settings;
    }

    /// <summary>
    /// Loads embedded defaults and overlays development settings when requested.
    /// </summary>
    internal static IConfigurationRoot CreateConfiguration(bool isDevelopment)
    {
        var assembly = typeof(StartupExtensions).Assembly;
        var builder = new ConfigurationBuilder();
        builder.AddEmbeddedJson(assembly, "appsettings.json");
        if (isDevelopment)
        {
            builder.AddEmbeddedJson(assembly, "appsettings.Development.json");
        }

        return builder.Build();
    }

    /// <summary>
    /// Creates the configured Serilog logger with file output when available.
    /// </summary>
    internal static Serilog.Core.Logger CreateLogger(string logDirectory, IConfiguration configuration)
    {
        const string pathKey = "Serilog:WriteTo:File:Args:path";
        configuration[pathKey] = Path.Combine(logDirectory, configuration[pathKey]
            ?? throw new InvalidOperationException("The Serilog file name is missing."));
        return new LoggerConfiguration().ReadFrom.Configuration(configuration).CreateLogger();
    }

    /// <summary>
    /// Routes application logs to Serilog and lets it filter messages by level.
    /// </summary>
    internal static void ConfigureLogging(this ILoggingBuilder logging, Serilog.ILogger logger)
    {
        // Let Serilog apply the levels from the embedded settings.
        logging.ClearProviders();
        logging.SetMinimumLevel(LogLevel.Trace);
        logging.AddSerilog(logger);
    }

    /// <summary>
    /// Adds a JSON resource from the application assembly to the configuration.
    /// </summary>
    private static void AddEmbeddedJson(this IConfigurationBuilder builder, Assembly assembly, string resourceName)
    {
        var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded configuration resource '{resourceName}' was not found.");
        builder.AddJsonStream(stream);
    }
}
