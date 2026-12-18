using System.Text.Json.Nodes;

namespace DaywardGallery.Services.Settings;

/// <summary>
/// Captures the settings path, default values, and optional Windows startup lookup.
/// </summary>
public class SettingService(string userSettingsPath, ApplicationSettings defaults,
    Func<bool>? hasStartupRegistration = null) : ISettingService
{
    private const string Section = nameof(ApplicationSettings);
    private const string Startup = nameof(ApplicationSettings.RunOnStartup);
    private readonly string _path = Path.GetFullPath(userSettingsPath);
    private readonly ApplicationSettings _defaults = defaults with { };

    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowDuplicateProperties = false,
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>
    /// Validates the stored defaults and returns a copy for editing.
    /// </summary>
    public ApplicationSettings GetDefaults()
    {
        Validate(_defaults);
        return _defaults with { };
    }

    /// <summary>
    /// Combines user overrides with defaults and fills a missing installed startup choice from Windows.
    /// </summary>
    internal ApplicationSettings Load()
    {
        var (_, overrides) = ReadFile(_path);
        if (hasStartupRegistration is not null && !overrides.ContainsKey(Startup))
        {
            overrides[Startup] = hasStartupRegistration();
        }

        if (overrides.Count == 0)
        {
            return GetDefaults();
        }

        var hasFolder = overrides.ContainsKey(nameof(ApplicationSettings.BasePath));
        foreach (var property in JsonSerializer.SerializeToElement(_defaults).EnumerateObject())
        {
            overrides.TryAdd(property.Name, JsonValue.Create(property.Value));
        }

        var settings = overrides.Deserialize<ApplicationSettings>(SerializerOptions)
            ?? throw new JsonException("Invalid application settings.");
        Validate(settings);
        if (hasFolder)
        {
            settings.BasePath = Environment.ExpandEnvironmentVariables(settings.BasePath);
        }
        return settings;
    }

    /// <summary>
    /// Writes changed preferences while retaining unknown keys and the installed startup choice.
    /// </summary>
    public void SaveData(ApplicationSettings applicationSettings)
    {
        Validate(applicationSettings);
        var (document, overrides) = ReadFile(_path);
        var baseline = JsonSerializer.SerializeToElement(_defaults);
        foreach (var property in JsonSerializer.SerializeToElement(applicationSettings).EnumerateObject())
        {
            // Installed copies must remember the choice even if the Windows startup entry changes.
            var keepStartup = property.Name == Startup && hasStartupRegistration is not null;
            if (!keepStartup && JsonElement.DeepEquals(property.Value, baseline.GetProperty(property.Name)))
            {
                overrides.Remove(property.Name);
            }
            else
            {
                overrides[property.Name] = JsonValue.Create(property.Value);
            }
        }
        WriteFile(_path, document);
    }

    /// <summary>
    /// Updates only the sign-in preference in the latest settings document.
    /// </summary>
    internal static void SaveStartupChoice(string path, bool runOnStartup)
    {
        path = Path.GetFullPath(path);
        var (document, overrides) = ReadFile(path);
        overrides[Startup] = runOnStartup;
        WriteFile(path, document);
    }

    /// <summary>
    /// Rejects settings without a wallpaper folder.
    /// </summary>
    private static void Validate(ApplicationSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.BasePath))
        {
            throw new ArgumentException("Choose a folder for wallpapers.");
        }
    }

    /// <summary>
    /// Reads the JSON document and its application section, creating missing objects in memory.
    /// </summary>
    private static (JsonObject Document, JsonObject Overrides) ReadFile(string path)
    {
        JsonObject document;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(file);
            document = JsonNode.Parse(reader.ReadToEnd(), NodeOptions, ReadOptions) as JsonObject
                ?? throw new JsonException("The settings file must contain a JSON object.");
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            document = new JsonObject(NodeOptions);
        }

        document.TryAdd(Section, new JsonObject(NodeOptions));
        var overrides = document[Section] as JsonObject
            ?? throw new JsonException($"The {Section} section must be a JSON object.");
        return (document, overrides);
    }

    /// <summary>
    /// Writes a temporary settings file before replacing the previous document.
    /// </summary>
    private static void WriteFile(string path, JsonObject document)
    {
        var directory = Path.GetDirectoryName(path)
            ?? throw new IOException("The settings file path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, Path.GetRandomFileName());
        var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write);

        try
        {
            using (file)
            {
                JsonSerializer.Serialize(file, document, SerializerOptions);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
