using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DaywardGallery.Data.Migrations
{
    /// <inheritdoc />
    public partial class BingFallbackTitle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FallbackTitle",
                table: "BingPhotoMetadata",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FallbackTitle",
                table: "BingPhotoMetadata");
        }
    }
}
