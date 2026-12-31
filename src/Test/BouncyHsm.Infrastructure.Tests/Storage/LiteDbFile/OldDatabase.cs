using BouncyHsm.Core.UseCases.Contracts;
using BouncyHsm.Core.UseCases.Implementation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.IO.Compression;

namespace BouncyHsm.Infrastructure.Tests.Storage.LiteDbFile;

/// <summary>
/// A copy of a database file written by an older version, in its own temporary folder.
/// </summary>
internal sealed class OldDatabase : IDisposable
{
    private readonly string directory;

    public string FilePath
    {
        get;
    }

    private OldDatabase(string directory)
    {
        this.directory = directory;
        this.FilePath = Path.Combine(directory, "BouncyHsm.db");
    }

    public static OldDatabase Extract(string zipFileName)
    {
        string directory = Path.Combine(Path.GetTempPath(), "BouncyHsm.Infrastructure.Tests", Guid.NewGuid().ToString("N"));
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "Fixtures", zipFileName), directory);

        return new OldDatabase(directory);
    }

    /// <summary>
    /// Opens the file with the same registrations as the server. Disposing the provider closes the file.
    /// </summary>
    public ServiceProvider Open()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>()
            {
                ["LiteDbPersistentRepositorySetup:DbFilePath"] = this.FilePath
            })
            .Build();

        ServiceCollection services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.RegisterCommonServices();
        services.RegisterInMemoryClientAppCtx();
        services.RegisterLiteDbPersistence(configuration);
        services.AddTransient<IMigrationFacade, MigrationFacade>();

        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        Directory.Delete(this.directory, true);
    }
}
