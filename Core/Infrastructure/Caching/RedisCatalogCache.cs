using System.Text.Json;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Core.Infrastructure.Caching;

public sealed class RedisCatalogCache(
  IConnectionMultiplexer connectionMultiplexer,
  RedisCacheOptions options,
  ILogger<RedisCatalogCache> logger)
{
  private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
  private readonly IDatabase _database = connectionMultiplexer.GetDatabase();
  private readonly RedisCacheOptions _options = options;
  private readonly ILogger<RedisCatalogCache> _logger = logger;

  public async Task<string> GetVersionAsync(string scope, CancellationToken ct = default)
  {
    try
    {
      var key = BuildVersionKey(scope);
      var version = await _database.StringGetAsync(key).WaitAsync(ct);
      if (version.HasValue)
      {
        return version.ToString();
      }

      await _database.StringSetAsync(key, "1").WaitAsync(ct);
      return "1";
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Redis unavailable while reading cache version for scope {Scope}.", scope);
      return "bypass";
    }
  }

  public async Task InvalidateAsync(string scope, CancellationToken ct = default)
  {
    try
    {
      await _database.StringIncrementAsync(BuildVersionKey(scope)).WaitAsync(ct);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Redis unavailable while invalidating cache scope {Scope}.", scope);
    }
  }

  public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
  {
    try
    {
      var value = await _database.StringGetAsync(BuildDataKey(key)).WaitAsync(ct);
      if (!value.HasValue)
      {
        return default;
      }

      return JsonSerializer.Deserialize<T>(value!, SerializerOptions);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Redis unavailable while reading cache key {Key}.", key);
      return default;
    }
  }

  public async Task SetAsync<T>(string key, T value, CancellationToken ct = default)
  {
    try
    {
      var payload = JsonSerializer.Serialize(value, SerializerOptions);
      await _database.StringSetAsync(
          BuildDataKey(key),
          payload,
          TimeSpan.FromMinutes(_options.ExploreCacheMinutes))
        .WaitAsync(ct);
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Redis unavailable while writing cache key {Key}.", key);
    }
  }

  private string BuildVersionKey(string scope) => $"{_options.InstanceName}catalog:version:{scope}";
  private string BuildDataKey(string key) => $"{_options.InstanceName}{key}";
}
