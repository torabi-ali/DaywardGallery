using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace DaywardGallery.Infrastructure.Windows;

/// <summary>
/// Uses the supplied HTTP client for GitHub release checks and downloads.
/// </summary>
internal sealed class ReleaseUpdates(HttpClient client)
{
    private const string Repository = "torabi-ali/DaywardGallery";
    private const string AssetName = "DaywardGallery.exe";

    /// <summary>
    /// Finds the latest release and identifies a usable executable newer than the running version.
    /// </summary>
    public async Task<ReleaseCheck> CheckAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        var url = $"https://api.github.com/repos/{Repository}/releases/latest";
        using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new(null, null);
        }

        response.EnsureSuccessStatusCode();
        var release = await response.Content.ReadFromJsonAsync<Release>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("GitHub did not return release information.");
        var tag = release.Tag ?? "";
        var versionText = tag.StartsWith('v') ? tag[1..] : tag;
        if (!Version.TryParse(versionText, out var version) || version.Build < 0 || version.Revision >= 0)
        {
            throw new InvalidDataException("The latest release has an invalid version tag.");
        }

        if (version <= currentVersion)
        {
            return new(version, null);
        }

        var asset = release.Assets?.FirstOrDefault(asset => asset?.Name == AssetName);
        if (asset is null)
        {
            return new(version, null);
        }

        const string digestPrefix = "sha256:";
        if (asset.Size <= 0 || asset.Digest is null || !asset.Digest.StartsWith(digestPrefix, StringComparison.Ordinal)
            || asset.Digest.Length != digestPrefix.Length + 64 || !asset.Digest[digestPrefix.Length..].All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("GitHub did not provide a valid SHA-256 checksum for the update.");
        }

        var assetUrl = new Uri($"https://github.com/{Repository}/releases/download/{Uri.EscapeDataString(tag)}/{asset.Name}");
        var update = new ReleaseUpdate(version, assetUrl, asset.Size,
            Convert.FromHexString(asset.Digest[digestPrefix.Length..]));
        return new(version, update);
    }

    /// <summary>
    /// Stages the verified executable and publishes its manifest last.
    /// </summary>
    public async Task DownloadAsync(ReleaseUpdate update, string destination,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await client.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var temporary = destination + ".download";
        try
        {
            using (var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 64 * 1024, useAsync: true))
            {
                var buffer = new byte[64 * 1024];
                int bytesRead;
                while ((bytesRead = await source.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    if (file.Position + bytesRead > update.Size)
                    {
                        throw new InvalidDataException("The download is larger than the GitHub release asset.");
                    }

                    await file.WriteAsync(buffer.AsMemory(0, bytesRead), timeout.Token).ConfigureAwait(false);
                }

                file.Position = 0;
                await VerifyContentsAsync(file, update, timeout.Token).ConfigureAwait(false);
                file.Flush(flushToDisk: true);
            }

            VerifyVersion(temporary, update.Version);
            // The manifest is the commit point. An incomplete pair is never applied.
            using (var manifest = File.Create(destination + ".json.tmp"))
            {
                JsonSerializer.Serialize(manifest, update);
                manifest.Flush(flushToDisk: true);
            }
            timeout.Token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            File.Move(destination + ".json.tmp", destination + ".json", overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
            File.Delete(destination + ".json.tmp");
        }
    }

    /// <summary>
    /// Reads the staged manifest and checks that it describes a valid upgrade.
    /// </summary>
    internal static ReleaseUpdate ReadStagedUpdate(string path, Version currentVersion)
    {
        using var manifest = File.OpenRead(path + ".json");
        var update = JsonSerializer.Deserialize<ReleaseUpdate>(manifest);
        if (update?.Version is null || update.Version <= currentVersion || update.Size <= 0
            || update.Digest is not { Length: 32 })
        {
            throw new InvalidDataException("The saved update information is invalid or out of date.");
        }
        return update;
    }

    /// <summary>
    /// Confirms that the staged manifest and executable still match the expected update.
    /// </summary>
    internal static async Task VerifyForRestartAsync(string path, Version currentVersion, ReleaseUpdate expected)
    {
        var saved = ReadStagedUpdate(path, currentVersion);
        if (saved.Version != expected.Version || saved.Size != expected.Size
            || !CryptographicOperations.FixedTimeEquals(saved.Digest, expected.Digest))
        {
            throw new InvalidDataException("The saved update no longer matches the GitHub release.");
        }
        await VerifyStagedUpdateAsync(path, expected).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the staged executable against its release metadata.
    /// </summary>
    public static async Task VerifyStagedUpdateAsync(string path, ReleaseUpdate update)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 64 * 1024, useAsync: true);
        await VerifyContentsAsync(file, update, CancellationToken.None).ConfigureAwait(false);
        VerifyVersion(path, update.Version);
    }

    /// <summary>
    /// Compares the downloaded length and SHA-256 digest with the release asset.
    /// </summary>
    private static async Task VerifyContentsAsync(FileStream file, ReleaseUpdate update, CancellationToken cancellationToken)
    {
        if (file.Length != update.Size || !CryptographicOperations.FixedTimeEquals(
            await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false), update.Digest))
        {
            throw new InvalidDataException("The download did not match the GitHub release checksum.");
        }
    }

    /// <summary>
    /// Checks that the executable's file version matches the release version.
    /// </summary>
    private static void VerifyVersion(string path, Version version)
    {
        if (WindowsInstallation.ReadVersion(path) != version)
        {
            throw new InvalidDataException("The downloaded app version did not match the GitHub release tag.");
        }
    }

    /// <summary>
    /// Maps the GitHub release tag and its downloadable assets.
    /// </summary>
    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string? Tag,
        [property: JsonPropertyName("assets")] ReleaseAsset?[]? Assets);

    /// <summary>
    /// Captures the asset name, byte count, and digest returned by GitHub.
    /// </summary>
    private sealed record ReleaseAsset(string? Name, long Size, string? Digest);
}

/// <summary>
/// Pairs the latest known version with an eligible update when available.
/// </summary>
internal sealed record ReleaseCheck(Version? LatestVersion, ReleaseUpdate? Update);

/// <summary>
/// Describes the version and integrity values expected for an update.
/// </summary>
internal sealed record ReleaseUpdate(Version Version, Uri Url, long Size, byte[] Digest);
