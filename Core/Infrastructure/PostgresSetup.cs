using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Core.Infrastructure;

public static class PostgresSetup
{
  public static IServiceCollection AddPostgresDb(this IServiceCollection services, IConfiguration configuration)
  {
    var connectionString = ResolveConnectionString(configuration);

    if (string.IsNullOrWhiteSpace(connectionString))
    {
      throw new InvalidOperationException(
        "Postgres connection string is missing. Set ConnectionStrings:Postgres, CONNECTION_STRING, or POSTGRES_* variables.");
    }

    services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

    return services;
  }

  private static string? ResolveConnectionString(IConfiguration configuration)
  {
    var connectionString = ReadRuntimeEnv("CONNECTION_STRING")
      ?? configuration["CONNECTION_STRING"]
      ?? BuildConnectionStringFromParts(configuration)
      ?? configuration.GetConnectionString("Postgres");

    if (string.IsNullOrWhiteSpace(connectionString))
    {
      return null;
    }

    return OverrideWithRuntimePartsIfNeeded(connectionString);
  }

  private static string? BuildConnectionStringFromParts(IConfiguration configuration)
  {
    var host = ReadRuntimeEnv("POSTGRES_HOST") ?? configuration["POSTGRES_HOST"];
    var port = ReadRuntimeEnv("POSTGRES_PORT") ?? configuration["POSTGRES_PORT"];
    var db = ReadRuntimeEnv("POSTGRES_DB") ?? configuration["POSTGRES_DB"];
    var user = ReadRuntimeEnv("POSTGRES_USER") ?? configuration["POSTGRES_USER"];
    var pass = ReadRuntimeEnv("POSTGRES_PASSWORD") ?? configuration["POSTGRES_PASSWORD"];

    if (string.IsNullOrWhiteSpace(host) ||
        string.IsNullOrWhiteSpace(port) ||
        string.IsNullOrWhiteSpace(db) ||
        string.IsNullOrWhiteSpace(user) ||
        string.IsNullOrWhiteSpace(pass))
    {
      return null;
    }

    return $"Host={host};Port={port};Database={db};Username={user};Password={pass}";
  }

  private static string? ReadRuntimeEnv(string key)
  {
    var value = Environment.GetEnvironmentVariable(key);
    return string.IsNullOrWhiteSpace(value) ? null : value;
  }

  private static string OverrideWithRuntimePartsIfNeeded(string connectionString)
  {
    var runtimeHost = ReadRuntimeEnv("POSTGRES_HOST");
    var runtimePort = ReadRuntimeEnv("POSTGRES_PORT");
    var runtimeDb = ReadRuntimeEnv("POSTGRES_DB");
    var runtimeUser = ReadRuntimeEnv("POSTGRES_USER");
    var runtimePassword = ReadRuntimeEnv("POSTGRES_PASSWORD");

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

    if (int.TryParse(runtimePort, out var parsedPort))
    {
      builder.Port = parsedPort;
    }

    if (!string.IsNullOrWhiteSpace(runtimeDb))
    {
      builder.Database = runtimeDb;
    }

    if (!string.IsNullOrWhiteSpace(runtimeUser))
    {
      builder.Username = runtimeUser;
    }

    if (!string.IsNullOrWhiteSpace(runtimePassword))
    {
      builder.Password = runtimePassword;
    }

    return builder.ConnectionString;
  }
}
