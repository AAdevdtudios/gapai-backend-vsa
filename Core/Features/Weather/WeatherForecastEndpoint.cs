using FastEndpoints;

namespace Core.Features.Weather;

public sealed class WeatherForecastEndpoint : EndpointWithoutRequest
{
  private static readonly string[] Summaries =
  {
    "Freezing", "Bracing", "Chilly", "Cool", "Mild",
    "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
  };

  public override void Configure()
  {
    Get("/weather");
    AllowAnonymous();
    Tags("Weather");
  }

  public override Task HandleAsync(CancellationToken ct)
  {
    var forecast = Enumerable.Range(1, 5)
      .Select(index => new WeatherForecastItem(
        DateOnly.FromDateTime(DateTime.UtcNow.AddDays(index)),
        Random.Shared.Next(-20, 55),
        Summaries[Random.Shared.Next(Summaries.Length)]))
      .ToArray();

    return Send.OkAsync(new WeatherForecastResponse { Forecast = forecast }, ct);
  }
}

public sealed class WeatherForecastResponse
{
  public required IReadOnlyList<WeatherForecastItem> Forecast { get; init; }
}

public sealed record WeatherForecastItem(DateOnly Date, int TemperatureC, string Summary)
{
  public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}
