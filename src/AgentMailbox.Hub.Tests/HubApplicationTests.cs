using AgentMailbox.Hub.Storage;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace AgentMailbox.Hub.Tests;

/// <summary>
/// Tests the lifetime of the services of the hub application.
/// </summary>
public sealed class HubApplicationTests
{
    /// <remarks>
    /// The exclusive open detects a leaked database connection only on Windows. Linux does not enforce
    /// <see cref="FileShare.None"/> between processes or handles, so the test passes there even if the connection leaks.
    /// </remarks>
    [Fact]
    public async Task DisposeAsync_ReleasesDatabase()
    {
        string directory = Directory.CreateTempSubdirectory("amb-app-").FullName;
        try
        {
            var options = new HubOptions(directory, "http://127.0.0.1:0");
            await using (var app = HubApplication.Create(options))
            {
                Assert.NotNull(app.Services.GetRequiredService<HubStore>());
            }

            SqliteConnection.ClearAllPools();
            using FileStream file = File.Open(options.DatabasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(file.Length > 0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
