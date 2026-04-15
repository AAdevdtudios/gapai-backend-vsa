using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Core.Infrastructure;
using System.IO;
using Npgsql;

namespace Core.Infrastructure
{
  public class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
  {
    public AppDbContext CreateDbContext(string[] args)
    {
      var connectionString = Environment.GetEnvironmentVariable("CONNECTION_STRING");

      if (string.IsNullOrWhiteSpace(connectionString))
      {
        var host = Environment.GetEnvironmentVariable("POSTGRES_HOST");
        var port = Environment.GetEnvironmentVariable("POSTGRES_PORT");
        var db = Environment.GetEnvironmentVariable("POSTGRES_DB");
        var user = Environment.GetEnvironmentVariable("POSTGRES_USER");
        var pass = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD");

        if (!string.IsNullOrWhiteSpace(host) &&
            !string.IsNullOrWhiteSpace(db) &&
            !string.IsNullOrWhiteSpace(user) &&
            !string.IsNullOrWhiteSpace(pass))
        {
          connectionString = $"Host={host};Port={port ?? "5432"};Database={db};Username={user};Password={pass}";
        }
      }

      if (string.IsNullOrWhiteSpace(connectionString))
      {
        var basePath = Directory.GetCurrentDirectory();
        var builder = new ConfigurationBuilder()
          .SetBasePath(basePath)
          .AddJsonFile("appsettings.json", optional: true)
          .AddJsonFile("appsettings.Development.json", optional: true)
          .AddEnvironmentVariables();

        var config = builder.Build();
        connectionString = config["CONNECTION_STRING"];

        if (string.IsNullOrWhiteSpace(connectionString))
        {
          var host = config["POSTGRES_HOST"];
          var port = config["POSTGRES_PORT"];
          var db = config["POSTGRES_DB"];
          var user = config["POSTGRES_USER"];
          var pass = config["POSTGRES_PASSWORD"];

          if (!string.IsNullOrWhiteSpace(host) &&
              !string.IsNullOrWhiteSpace(db) &&
              !string.IsNullOrWhiteSpace(user) &&
              !string.IsNullOrWhiteSpace(pass))
          {
            connectionString = $"Host={host};Port={port ?? "5432"};Database={db};Username={user};Password={pass}";
          }
        }

        connectionString ??= config.GetConnectionString("Postgres") ?? config.GetConnectionString("DefaultConnection");
      }

      if (string.IsNullOrEmpty(connectionString))
        throw new InvalidOperationException("No Postgres connection string found. Set ConnectionStrings:Postgres, CONNECTION_STRING, or POSTGRES_* variables.");

      connectionString = OverrideWithRuntimePartsIfNeeded(connectionString);

      var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
      optionsBuilder.UseNpgsql(connectionString);

      return new AppDbContext(optionsBuilder.Options);
    }

    private static string OverrideWithRuntimePartsIfNeeded(string connectionString)
    {
      var runtimeHost = Environment.GetEnvironmentVariable("POSTGRES_HOST");
      if (string.IsNullOrWhiteSpace(runtimeHost))
      {
        return connectionString;
      }

      var builder = new NpgsqlConnectionStringBuilder(connectionString);
      var currentHost = builder.Host?.Trim();
      var shouldOverrideHost = string.IsNullOrWhiteSpace(currentHost) ||
        currentHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        currentHost.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase);

      if (!shouldOverrideHost)
      {
        return connectionString;
      }

      builder.Host = runtimeHost;

      if (int.TryParse(Environment.GetEnvironmentVariable("POSTGRES_PORT"), out var parsedPort))
      {
        builder.Port = parsedPort;
      }

      var runtimeDb = Environment.GetEnvironmentVariable("POSTGRES_DB");
      if (!string.IsNullOrWhiteSpace(runtimeDb))
      {
        builder.Database = runtimeDb;
      }

      var runtimeUser = Environment.GetEnvironmentVariable("POSTGRES_USER");
      if (!string.IsNullOrWhiteSpace(runtimeUser))
      {
        builder.Username = runtimeUser;
      }

      var runtimePassword = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD");
      if (!string.IsNullOrWhiteSpace(runtimePassword))
      {
        builder.Password = runtimePassword;
      }

      return builder.ConnectionString;
    }
  }
}
