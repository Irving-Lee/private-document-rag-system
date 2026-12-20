namespace PrivateRag.Infrastructure.Persistence;

using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

/// <summary>
/// Used by <c>dotnet ef</c>. The runtime data source registers pgvector's <c>vector</c> type,
/// which cannot be resolved until the migration has created the extension; migrations must
/// therefore run on a plain connection.
///
/// Connection string resolution: the <c>ConnectionStrings__DefaultConnection</c> environment
/// variable, then the user secrets of the <c>PrivateRag.Api</c> project found upwards from the
/// current directory, then the default local Docker Compose port.
/// </summary>
public sealed class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    private const string SettingName = "ConnectionStrings:DefaultConnection";
    private const string Fallback = "Host=localhost;Port=5433;Database=private_rag;Username=appuser";

    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? ReadUserSecret(SettingName)
            ?? Fallback;

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AppDbContext(options);
    }

    private static string? ReadUserSecret(string key)
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var projectFile = Path.Combine(directory.FullName, "PrivateRag.Api.csproj");
            if (File.Exists(projectFile))
            {
                var userSecretsId = XDocument.Load(projectFile)
                    .Descendants("UserSecretsId")
                    .FirstOrDefault()?.Value;
                if (string.IsNullOrWhiteSpace(userSecretsId))
                {
                    return null;
                }

                return new ConfigurationBuilder()
                    .AddUserSecrets(userSecretsId)
                    .Build()[key];
            }

            directory = directory.Parent;
        }

        return null;
    }
}
