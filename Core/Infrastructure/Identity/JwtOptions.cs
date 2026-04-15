namespace Core.Infrastructure.Identity;

public sealed class JwtOptions
{
  public const string SectionName = "Jwt";

  public string Issuer { get; init; } = "GapAi.Core";
  public string Audience { get; init; } = "GapAi.Client";
  public string SigningKey { get; init; } = "ChangeThisDevelopmentKeyToSomethingLongAndRandom123!";
  public int AccessTokenMinutes { get; init; } = 30;
  public int RefreshTokenDays { get; init; } = 7;
}
