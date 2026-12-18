using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DaywardGallery.Tests.Infrastructure;

internal sealed class TestWorkspace : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("DaywardGallery.Tests-");

    public string DirectoryPath => _directory.FullName;

    /// <summary>
    /// Resolves a fixture name inside the temporary test directory.
    /// </summary>
    public string GetPath(string name) => Path.Combine(DirectoryPath, name);

    /// <summary>
    /// Creates an unpooled SQLite context so the test database can be deleted after use.
    /// </summary>
    public ApplicationDbContext CreateDbContext(string databaseName = "DaywardGallery.db")
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = GetPath(databaseName),
            Pooling = false
        }.ToString();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connectionString).Options;
        return new ApplicationDbContext(options);
    }

    /// <summary>
    /// Deletes the temporary directory and all test files in it.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);
}
