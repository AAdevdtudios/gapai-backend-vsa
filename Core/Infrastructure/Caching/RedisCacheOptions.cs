namespace Core.Infrastructure.Caching;

public sealed class RedisCacheOptions
{
  public const string SectionName = "Redis";

  public string ConnectionString { get; init; } = "localhost:6379";
  public string InstanceName { get; init; } = "gapai:";
  public int ExploreCacheMinutes { get; init; } = 15;
}
