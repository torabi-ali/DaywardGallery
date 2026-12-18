using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DaywardGallery.Data;

public class DbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    /// <summary>
    /// Creates the SQLite context used by EF Core design tools.
    /// </summary>
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(AppContext.BaseDirectory, "DaywardGallery.db")
        };
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connectionString.ToString());
        return new ApplicationDbContext(options.Options);
    }
}
