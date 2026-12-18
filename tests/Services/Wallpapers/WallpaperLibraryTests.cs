using DaywardGallery.Services.Wallpapers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DaywardGallery.Tests.Services.Wallpapers;

[TestClass]
public class WallpaperLibraryTests
{
    /// <summary>
    /// Verifies that migrations create the index and repeated scans leave it unchanged.
    /// </summary>
    [TestMethod]
    public async Task InitialMigrationCreatesTheLocalIndexAndRefreshIsIdempotent()
    {
        using var workspace = new TestWorkspace();
        using var db = workspace.CreateDbContext();
        var initial = db.Database.GetMigrations().Single(migration => migration.EndsWith("_Initial", StringComparison.Ordinal));
        await db.GetService<IMigrator>().MigrateAsync(initial);

        var folder = Directory.CreateDirectory(workspace.GetPath("Photos")).FullName;
        var photo = Path.Combine(folder, "photo.JPG");
        File.WriteAllText(photo, "photo fixture");
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "not a photo");
        var subfolder = Directory.CreateDirectory(Path.Combine(folder, "Nested"));
        File.WriteAllText(Path.Combine(subfolder.FullName, "nested.jpg"), "photo fixture");
        var indexedPhoto = db.Images.Add(new() { Path = photo, ModifiedUtc = File.GetLastWriteTimeUtc(photo) }).Entity;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync();
        var library = new WallpaperLibrary(db);

        var first = (await library.RefreshAsync(folder, CancellationToken.None)).Single();
        var repeated = (await library.RefreshAsync(folder, CancellationToken.None)).Single();

        Assert.AreEqual(photo, first.Path);
        Assert.AreEqual(indexedPhoto.Id, first.Id);
        Assert.AreEqual(first.Id, repeated.Id);
        Assert.AreEqual(1, await db.Images.CountAsync());
        Assert.AreEqual("photo fixture", File.ReadAllText(photo));
        Assert.AreEqual(photo, (await library.ReadCachedAsync(folder, CancellationToken.None)).Single().Path);
        Assert.IsEmpty(await library.ReadCachedAsync(subfolder.FullName, CancellationToken.None));
    }

    /// <summary>
    /// Checks that only changes are tracked and edited photos retain their identifiers.
    /// </summary>
    [TestMethod]
    public async Task RefreshTracksOnlyChangesAndPreservesTheEditedPhotoId()
    {
        using var workspace = new TestWorkspace();
        using var db = workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = Directory.CreateDirectory(workspace.GetPath("Photos")).FullName;
        var edited = Path.Combine(folder, "edited.jpg");
        var unchanged = Path.Combine(folder, "unchanged.png");
        File.WriteAllText(edited, "first");
        File.WriteAllText(unchanged, "second");
        var library = new WallpaperLibrary(db);
        var original = await library.RefreshAsync(folder, CancellationToken.None);
        var id = original.Single(image => image.Path == edited).Id;

        var tracked = 0;
        db.ChangeTracker.Tracked += (_, _) => tracked++;
        await library.RefreshAsync(folder, CancellationToken.None);
        Assert.AreEqual(0, tracked);

        var modified = File.GetLastWriteTimeUtc(unchanged).AddDays(1);
        File.SetLastWriteTimeUtc(edited, modified);
        var refreshed = await library.RefreshAsync(folder, CancellationToken.None);
        Assert.AreEqual(1, tracked);
        Assert.AreEqual(id, refreshed[0].Id);
        var cached = await library.ReadCachedAsync(folder, CancellationToken.None);
        Assert.AreEqual(id, cached[0].Id);
        Assert.AreEqual(modified, cached[0].ModifiedUtc);
        Assert.AreEqual(unchanged, cached[1].Path);
    }

    /// <summary>
    /// Verifies that failed or canceled scans preserve the previous photo index.
    /// </summary>
    [TestMethod]
    public async Task UnavailableFolderAndCancellationKeepThePreviousIndex()
    {
        using var workspace = new TestWorkspace();
        using var db = workspace.CreateDbContext();
        await db.Database.MigrateAsync();
        var folder = Directory.CreateDirectory(workspace.GetPath("Photos")).FullName;
        var photo = Path.Combine(folder, "photo.jpg");
        File.WriteAllText(photo, "photo fixture");
        var library = new WallpaperLibrary(db);
        await library.RefreshAsync(folder, CancellationToken.None);
        await Assert.ThrowsExactlyAsync<DirectoryNotFoundException>(() =>
            library.RefreshAsync(workspace.GetPath("Missing"), CancellationToken.None));

        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => library.RefreshAsync(folder, stop.Token));

        Assert.AreEqual(photo, await db.Images.Select(image => image.Path).SingleAsync());
    }
}
