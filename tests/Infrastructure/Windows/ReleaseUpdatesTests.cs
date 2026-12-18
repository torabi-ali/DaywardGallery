using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;

namespace DaywardGallery.Tests.Infrastructure.Windows;

[TestClass]
public class ReleaseUpdatesTests
{
    private const string AssetName = "DaywardGallery.exe";
    private static readonly Version InstalledVersion = new(2, 9, 2);
    private static readonly Uri AssetUri = new(
        $"https://github.com/torabi-ali/DaywardGallery/releases/download/v3.0.0/{AssetName}");
    private readonly TestWorkspace _workspace = new();

    /// <summary>
    /// Removes the test's staged files and release metadata.
    /// </summary>
    [TestCleanup]
    public void DeleteTemporaryDirectory() => _workspace.Dispose();

    /// <summary>
    /// Checks that a failed update blocks retries only for the same digest.
    /// </summary>
    [TestMethod]
    public void HelperFailureBlocksOnlyTheAttemptedDigest()
    {
        var marker = _workspace.GetPath("DaywardGallery.failed");
        var update = new ReleaseUpdate(new Version(3, 0, 0), AssetUri, 1, SHA256.HashData([1]));
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            WindowsInstallation.BeginUpdate(update, marker, digest =>
            {
                Assert.AreEqual(digest, File.ReadAllText(marker));
                throw new InvalidOperationException("Helper failed before verification.");
            }));

        Assert.IsTrue(WindowsInstallation.FailedPreviously(update, marker));
        Assert.IsFalse(WindowsInstallation.FailedPreviously(update with { Digest = SHA256.HashData([2]) }, marker));
    }

    /// <summary>
    /// Verifies that the helper cannot run if its attempt marker cannot be saved.
    /// </summary>
    [TestMethod]
    public void CannotStartHelperWithoutRecordingTheAttempt()
    {
        var update = new ReleaseUpdate(new Version(3, 0, 0), AssetUri, 1, SHA256.HashData([1]));
        Assert.ThrowsExactly<UnauthorizedAccessException>(() =>
            WindowsInstallation.BeginUpdate(update, _workspace.DirectoryPath, _ => Assert.Fail("Helper started.")));
    }

    /// <summary>
    /// Checks that a newer release supplies the expected version and asset integrity fields.
    /// </summary>
    [TestMethod]
    [DataRow(AssetName)]
    public async Task CheckReturnsVersionAndVerifiedAssetMetadataForNewerRelease(string name)
    {
        var digest = SHA256.HashData([1, 2, 3]);
        using var client = CreateClient(request =>
        {
            Assert.AreEqual("https://api.github.com/repos/torabi-ali/DaywardGallery/releases/latest",
                request.RequestUri!.AbsoluteUri);
            return ReleaseResponse("v3.0.0", name, 3, $"sha256:{Convert.ToHexString(digest)}");
        });

        var check = await new ReleaseUpdates(client).CheckAsync(InstalledVersion);
        var update = check.Update;

        Assert.IsNotNull(update);
        Assert.AreEqual(update.Version, check.LatestVersion);
        Assert.AreEqual(new Version(3, 0, 0), update.Version);
        Assert.AreEqual(new Uri(AssetUri, name), update.Url);
        Assert.AreEqual(3L, update.Size);
        CollectionAssert.AreEqual(digest, update.Digest);
    }

    /// <summary>
    /// Verifies that the latest version remains available without an eligible download.
    /// </summary>
    [TestMethod]
    [DataRow("v2.9.2", AssetName)]
    [DataRow("v2.9.1", AssetName)]
    [DataRow("v3.0.0", "legacy-setup.exe")]
    public async Task CheckReportsLatestVersionWhenThereIsNoUsableUpdate(string tag, string assetName)
    {
        using var client = CreateClient(_ => ReleaseResponse(tag, assetName, 0, null));

        var check = await new ReleaseUpdates(client).CheckAsync(InstalledVersion);

        Assert.AreEqual(Version.Parse(tag[1..]), check.LatestVersion);
        Assert.IsNull(check.Update);
    }

    /// <summary>
    /// Checks that a missing GitHub release is treated as an empty result.
    /// </summary>
    [TestMethod]
    public async Task CheckReturnsNoUpdateWhenGitHubHasNoRelease()
    {
        using var client = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var check = await new ReleaseUpdates(client).CheckAsync(InstalledVersion);

        Assert.IsNull(check.LatestVersion);
        Assert.IsNull(check.Update);
    }

    /// <summary>
    /// Verifies that unusable release assets cannot trigger a download.
    /// </summary>
    [TestMethod]
    [DataRow("""{"tag_name":"v3.0.0"}""")]
    [DataRow("""{"tag_name":"v3.0.0","assets":[null,{}]}""")]
    public async Task CheckReturnsNoUpdateWithoutUsableAssets(string release)
    {
        using var client = CreateClient(_ => new HttpResponseMessage
        {
            Content = new StringContent(release, Encoding.UTF8, "application/json")
        });

        var check = await new ReleaseUpdates(client).CheckAsync(InstalledVersion);

        Assert.AreEqual(new Version(3, 0, 0), check.LatestVersion);
        Assert.IsNull(check.Update);
    }

    /// <summary>
    /// Checks that unexpected HTTP errors are reported to the update caller.
    /// </summary>
    [TestMethod]
    public async Task CheckReportsUnexpectedHttpFailure()
    {
        using var client = CreateClient(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));

        var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            new ReleaseUpdates(client).CheckAsync(InstalledVersion));

        Assert.AreEqual(HttpStatusCode.BadGateway, error.StatusCode);
    }

    /// <summary>
    /// Verifies that malformed release data is rejected.
    /// </summary>
    [TestMethod]
    [DataRow("v3.0.0.1", 1, null, "version tag")]
    [DataRow("v3.0", 1, null, "version tag")]
    [DataRow("v3.0.0", 0, "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "SHA-256")]
    [DataRow("v3.0.0", 1, null, "SHA-256")]
    [DataRow("v3.0.0", 1, "sha256:invalid", "SHA-256")]
    public async Task CheckRejectsInvalidReleaseMetadata(string tag, int size, string? digest, string message)
    {
        using var client = CreateClient(_ => ReleaseResponse(tag, AssetName, size, digest));

        var error = await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
            new ReleaseUpdates(client).CheckAsync(InstalledVersion));

        StringAssert.Contains(error.Message, message);
    }

    /// <summary>
    /// Checks that a matching executable and manifest are staged together.
    /// </summary>
    [TestMethod]
    public async Task DownloadKeepsAssetWithMatchingSizeDigestAndFileVersion()
    {
        var executable = typeof(ApplicationSettings).Assembly.Location;
        var bytes = File.ReadAllBytes(executable);
        var update = new ReleaseUpdate(WindowsInstallation.ReadVersion(executable), AssetUri, bytes.Length,
            SHA256.HashData(bytes));
        using var client = CreateClient(request =>
        {
            Assert.AreEqual(AssetUri, request.RequestUri);
            return new HttpResponseMessage { Content = new ByteArrayContent(bytes) };
        });
        var destination = _workspace.GetPath("DaywardGallery.pending");

        await new ReleaseUpdates(client).DownloadAsync(update, destination);

        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(destination));
        await ReleaseUpdates.VerifyForRestartAsync(destination, new Version(0, 0, 0), update);
        var saved = ReleaseUpdates.ReadStagedUpdate(destination, new Version(0, 0, 0));
        await ReleaseUpdates.VerifyStagedUpdateAsync(destination, saved);
        Assert.AreEqual(update.Version, saved.Version);
        Assert.ThrowsExactly<InvalidDataException>(() => ReleaseUpdates.ReadStagedUpdate(destination, saved.Version));
        Assert.IsFalse(File.Exists(destination + ".download"));
        Assert.IsFalse(File.Exists(destination + ".json.tmp"));
    }

    /// <summary>
    /// Verifies that restart requires the original manifest even when the file is unchanged.
    /// </summary>
    [TestMethod]
    [DataRow("digest")]
    [DataRow("size")]
    [DataRow("version")]
    [DataRow("missing")]
    public async Task RestartRejectsChangedOrMissingManifestEvenWhenExecutableIsIntact(string change)
    {
        var executable = typeof(ApplicationSettings).Assembly.Location;
        var bytes = File.ReadAllBytes(executable);
        var update = new ReleaseUpdate(WindowsInstallation.ReadVersion(executable), AssetUri, bytes.Length,
            SHA256.HashData(bytes));
        var destination = _workspace.GetPath("DaywardGallery.pending");
        File.WriteAllBytes(destination, bytes);
        // Rechecks the staged files against the update selected before the manifest changed.
        Task Verify() => ReleaseUpdates.VerifyForRestartAsync(destination, new Version(0, 0, 0), update);
        if (change == "missing")
        {
            await Assert.ThrowsExactlyAsync<FileNotFoundException>(Verify);
            return;
        }

        var altered = change switch
        {
            "digest" => update with { Digest = new byte[32] },
            "size" => update with { Size = bytes.Length + 1 },
            _ => update with { Version = new Version(99, 0, 0) }
        };
        File.WriteAllText(destination + ".json", System.Text.Json.JsonSerializer.Serialize(altered));
        await Assert.ThrowsExactlyAsync<InvalidDataException>(Verify);
    }

    /// <summary>
    /// Checks that a failed retry preserves the previously verified update.
    /// </summary>
    [TestMethod]
    public async Task InterruptedRetryKeepsAnExistingVerifiedDownload()
    {
        var executable = typeof(ApplicationSettings).Assembly.Location;
        var bytes = File.ReadAllBytes(executable);
        var update = new ReleaseUpdate(WindowsInstallation.ReadVersion(executable), AssetUri, bytes.Length,
            SHA256.HashData(bytes));
        var destination = _workspace.GetPath("DaywardGallery.pending");
        using var client = CreateClient(_ => new HttpResponseMessage { Content = new ByteArrayContent(bytes) });
        var updater = new ReleaseUpdates(client);
        await updater.DownloadAsync(update, destination);
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
            updater.DownloadAsync(update with { Digest = new byte[32] }, destination));

        var saved = ReleaseUpdates.ReadStagedUpdate(destination, new Version(0, 0, 0));
        await ReleaseUpdates.VerifyStagedUpdateAsync(destination, saved);
        CollectionAssert.AreEqual(update.Digest, saved.Digest);
    }

    /// <summary>
    /// Verifies that cancellation leaves no update ready to install.
    /// </summary>
    [TestMethod]
    public async Task CancelledDownloadLeavesNoCommittedUpdate()
    {
        var destination = _workspace.GetPath("DaywardGallery.pending");
        var update = new ReleaseUpdate(new Version(3, 0, 0), AssetUri, 3, SHA256.HashData([1, 2, 3]));
        using var cancellation = new CancellationTokenSource();
        using var client = CreateClient(_ =>
        {
            cancellation.Cancel();
            return new HttpResponseMessage { Content = new ByteArrayContent([1, 2, 3]) };
        });
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new ReleaseUpdates(client).DownloadAsync(update, destination, cancellation.Token));
        Assert.IsFalse(File.Exists(destination));
        Assert.IsFalse(File.Exists(destination + ".json"));
        Assert.IsFalse(File.Exists(destination + ".download"));
    }

    /// <summary>
    /// Checks that restart verification detects changes to the downloaded executable.
    /// </summary>
    [TestMethod]
    public async Task RestartVerificationRejectsAStagedAssetThatChangedAfterDownload()
    {
        var executable = typeof(ApplicationSettings).Assembly.Location;
        var bytes = File.ReadAllBytes(executable);
        var update = new ReleaseUpdate(WindowsInstallation.ReadVersion(executable), AssetUri, bytes.Length,
            SHA256.HashData(bytes));
        var destination = _workspace.GetPath("DaywardGallery.pending");
        File.WriteAllBytes(destination, bytes);

        await ReleaseUpdates.VerifyStagedUpdateAsync(destination, update);
        bytes[^1] ^= 1;
        File.WriteAllBytes(destination, bytes);

        var error = await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
            ReleaseUpdates.VerifyStagedUpdateAsync(destination, update));
        StringAssert.Contains(error.Message, "checksum");
    }

    /// <summary>
    /// Verifies that a failed integrity check removes the invalid download.
    /// </summary>
    [TestMethod]
    [DataRow(-1, false, false, "larger")]
    [DataRow(1, false, false, "checksum")]
    [DataRow(0, true, false, "checksum")]
    [DataRow(0, false, true, "version")]
    public async Task DownloadDeletesInvalidAsset(int sizeOffset, bool wrongDigest, bool wrongVersion, string message)
    {
        var executable = typeof(ApplicationSettings).Assembly.Location;
        var bytes = File.ReadAllBytes(executable);
        var version = wrongVersion ? new Version(100, 0, 0) : WindowsInstallation.ReadVersion(executable);
        var digest = wrongDigest ? new byte[32] : SHA256.HashData(bytes);
        var update = new ReleaseUpdate(version, AssetUri, bytes.Length + sizeOffset, digest);
        using var client = CreateClient(_ => new HttpResponseMessage { Content = new ByteArrayContent(bytes) });
        var destination = _workspace.GetPath("DaywardGallery.pending");

        var error = await Assert.ThrowsExactlyAsync<InvalidDataException>(() =>
            new ReleaseUpdates(client).DownloadAsync(update, destination));

        StringAssert.Contains(error.Message, message);
        Assert.IsFalse(File.Exists(destination));
    }

    /// <summary>
    /// Checks that an interrupted transfer can restart without leftover partial data.
    /// </summary>
    [TestMethod]
    public async Task InterruptedDownloadDeletesPartialAssetAndAllowsRetry()
    {
        var executable = typeof(ApplicationSettings).Assembly.Location;
        var bytes = File.ReadAllBytes(executable);
        var update = new ReleaseUpdate(WindowsInstallation.ReadVersion(executable), AssetUri, bytes.Length,
            SHA256.HashData(bytes));
        var attempts = 0;
        using var client = CreateClient(_ => new HttpResponseMessage
        {
            Content = ++attempts == 1 ? new StreamContent(new InterruptedStream(bytes)) : new ByteArrayContent(bytes)
        });
        var destination = _workspace.GetPath("DaywardGallery.pending");
        var updater = new ReleaseUpdates(client);

        await Assert.ThrowsExactlyAsync<IOException>(() => updater.DownloadAsync(update, destination));
        Assert.IsFalse(File.Exists(destination));
        Assert.IsFalse(File.Exists(destination + ".json"));
        Assert.IsFalse(File.Exists(destination + ".download"));

        await updater.DownloadAsync(update, destination);

        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(destination));
    }

    /// <summary>
    /// Creates an HTTP client backed by a test response factory.
    /// </summary>
    private static HttpClient CreateClient(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new StubHttpMessageHandler(respond));

    /// <summary>
    /// Builds a GitHub release response with one configurable asset.
    /// </summary>
    private static HttpResponseMessage ReleaseResponse(string tag, string name, long size, string? digest) => new()
    {
        Content = JsonContent.Create(new { tag_name = tag, assets = new[] { new { name, size, digest } } })
    };

    /// <summary>
    /// Simulates a download stream that fails after the first byte.
    /// </summary>
    private sealed class InterruptedStream(byte[] bytes) : MemoryStream(bytes)
    {
        /// <summary>
        /// Returns one byte on the first read and an I/O error on subsequent reads.
        /// </summary>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position == 0 ? base.ReadAsync(buffer[..1], cancellationToken)
                : ValueTask.FromException<int>(new IOException("Interrupted."));
    }
}
