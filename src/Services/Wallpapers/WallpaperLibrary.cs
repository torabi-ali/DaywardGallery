using DaywardGallery.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace DaywardGallery.Services.Wallpapers;

/// <summary>
/// Uses the application database to index local photos and store Bing metadata.
/// </summary>
public sealed class WallpaperLibrary(ApplicationDbContext dbContext, ILogger<WallpaperLibrary>? logger = null)
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp"
    };

    /// <summary>
    /// Returns indexed photos directly in the folder without scanning the disk.
    /// </summary>
    internal async Task<List<ImageInfo>> ReadCachedAsync(string folder, CancellationToken cancellationToken)
    {
        var fullFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var prefix = FolderPrefix(fullFolder);
        var images = await dbContext.Images.AsNoTracking()
            .Where(image => image.Path.StartsWith(prefix)).ToListAsync(cancellationToken);
        images.RemoveAll(image => Path.GetDirectoryName(image.Path) != fullFolder);
        if (images.Count > 0)
        {
            var metadata = await ReadFolderMetadataAsync(prefix, cancellationToken);
            foreach (var image in images)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (metadata.TryGetValue(image.Path, out var photo))
                {
                    ApplyBingDetails(image, photo, new FileInfo(image.Path));
                }
            }
        }

        return OrderImages(images);
    }

    /// <summary>
    /// Reconciles the folder's photos with the index and saves only changed entries.
    /// </summary>
    internal async Task<List<ImageInfo>> RefreshAsync(string folder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = new DirectoryInfo(folder);
        var remaining = await dbContext.Images.AsNoTracking()
            .ToDictionaryAsync(image => image.Path, StringComparer.Ordinal, cancellationToken);
        var metadata = await ReadFolderMetadataAsync(FolderPrefix(directory.FullName), cancellationToken);
        var current = new List<ImageInfo>(remaining.Count);
        try
        {
            foreach (var file in directory.EnumerateFiles())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!ImageExtensions.Contains(file.Extension) || !file.Exists)
                {
                    continue;
                }

                if (!remaining.Remove(file.FullName, out var image))
                {
                    image = new ImageInfo { Path = file.FullName };
                    dbContext.Images.Add(image);
                }
                else if (image.ModifiedUtc != file.LastWriteTimeUtc)
                {
                    dbContext.Images.Attach(image);
                }

                image.ModifiedUtc = file.LastWriteTimeUtc;
                if (metadata.TryGetValue(image.Path, out var photo))
                {
                    ApplyBingDetails(image, photo, file);
                }
                current.Add(image);
            }

            // Only remove missing entries after the entire directory was read successfully.
            cancellationToken.ThrowIfCancellationRequested();
            dbContext.Images.RemoveRange(remaining.Values);
            var changes = await dbContext.SaveChangesAsync(cancellationToken);
            if (changes > 0)
            {
                logger?.LogInformation("Updated {ChangeCount} index entries. The gallery contains {PhotoCount} photos.",
                    changes, current.Count);
            }
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }

        return OrderImages(current);
    }

    /// <summary>
    /// Looks up stored Bing metadata by photo path without tracking it.
    /// </summary>
    internal Task<BingPhotoMetadata?> ReadBingMetadataAsync(string path, CancellationToken cancellationToken) =>
        dbContext.BingPhotoMetadata.AsNoTracking().SingleOrDefaultAsync(photo => photo.Path == path, cancellationToken);

    internal Task<List<BingPhotoMetadata>> ReadUntitledCandidatesAsync(string[] paths, CancellationToken cancellationToken) =>
        dbContext.BingPhotoMetadata.AsNoTracking()
            .Where(photo => paths.Contains(photo.Path) && photo.FallbackTitle == null)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Inserts or updates the Bing metadata for a photo.
    /// </summary>
    internal async Task SaveBingMetadataAsync(BingPhotoMetadata photo, CancellationToken cancellationToken)
    {
        try
        {
            var previous = await dbContext.BingPhotoMetadata.FindAsync([photo.Path], cancellationToken);
            if (previous is null)
            {
                dbContext.BingPhotoMetadata.Add(photo);
            }
            else
            {
                dbContext.Entry(previous).CurrentValues.SetValues(photo);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Builds a folder prefix ending in a directory separator for path queries.
    /// </summary>
    private static string FolderPrefix(string folder) =>
        Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;

    /// <summary>
    /// Indexes matching Bing metadata by file path for the folder scan.
    /// </summary>
    private Task<Dictionary<string, BingPhotoMetadata>> ReadFolderMetadataAsync(string prefix,
        CancellationToken cancellationToken) =>
        dbContext.BingPhotoMetadata.AsNoTracking().Where(photo => photo.Path.StartsWith(prefix))
            .ToDictionaryAsync(photo => photo.Path, StringComparer.Ordinal, cancellationToken);

    /// <summary>
    /// Attaches Bing details only when the file still matches the recorded photo.
    /// </summary>
    private static void ApplyBingDetails(ImageInfo image, BingPhotoMetadata photo, FileInfo file)
    {
        if (file.Exists && file.LastWriteTimeUtc == photo.ModifiedUtc && file.Length == photo.FileLength)
        {
            image.BingDetails = BingArchiveImage.ReadDetails(photo);
        }
    }

    /// <summary>
    /// Sorts photos by newest modification time and breaks ties by path.
    /// </summary>
    private static List<ImageInfo> OrderImages(IEnumerable<ImageInfo> images) =>
        images.OrderByDescending(image => image.ModifiedUtc)
            .ThenBy(image => image.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(image => image.Path, StringComparer.Ordinal)
            .ToList();
}
