using Core.Infrastructure;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace Core.Features.System;

public sealed class HealthEndpoint(AppDbContext db, IConnectionMultiplexer redis) : EndpointWithoutRequest
{
  private readonly AppDbContext _db = db;
  private readonly IConnectionMultiplexer _redis = redis;

  public override void Configure()
  {
    Get("/health");
    AllowAnonymous();
    Tags("System");
  }

  public override async Task HandleAsync(CancellationToken ct)
  {
    var dbOk = false;
    var redisOk = false;

    try
    {
      dbOk = await _db.Database.CanConnectAsync(ct);
    }
    catch
    {
      dbOk = false;
    }

    try
    {
      var pong = await _redis.GetDatabase().PingAsync();
      redisOk = pong.TotalMilliseconds >= 0;
    }
    catch
    {
      redisOk = false;
    }

    var ok = dbOk && redisOk;
    HttpContext.Response.StatusCode = ok ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      status = ok ? "ok" : "degraded",
      db = dbOk ? "ok" : "down",
      redis = redisOk ? "ok" : "down"
    }, ct);
  }
}
