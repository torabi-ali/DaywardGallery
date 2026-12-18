using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DaywardGallery.Data.Models;

public class ImageInfoConfiguration : IEntityTypeConfiguration<ImageInfo>
{
    /// <summary>
    /// Defines the database mapping for indexed photos.
    /// </summary>
    public void Configure(EntityTypeBuilder<ImageInfo> builder)
    {
        builder.HasIndex(image => image.Path).IsUnique();
    }
}
