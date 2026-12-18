using DaywardGallery.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace DaywardGallery.Data;

/// <summary>
/// Creates the wallpaper index context with the supplied database options.
/// </summary>
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options)
{
    /// <summary>
    /// Applies the entity mappings for the local photo index.
    /// </summary>
    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.ApplyConfiguration(new ImageInfoConfiguration());

        base.OnModelCreating(builder);
    }

    public DbSet<ImageInfo> Images { get; set; }

    internal DbSet<BingPhotoMetadata> BingPhotoMetadata { get; set; }
}
