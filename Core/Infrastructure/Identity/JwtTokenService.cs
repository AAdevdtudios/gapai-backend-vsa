using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Core.Domain.Entities;
using Microsoft.IdentityModel.Tokens;

namespace Core.Infrastructure.Identity;

public sealed class JwtTokenService(JwtOptions options)
{
  private readonly JwtOptions _options = options;

  public AuthTokens CreateTokens(AppUser user)
  {
    var now = DateTimeOffset.UtcNow;
    var accessExpiry = now.AddMinutes(_options.AccessTokenMinutes);
    var refreshExpiry = now.AddDays(_options.RefreshTokenDays);

    var claims = new[]
    {
      new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
      new Claim(ClaimTypes.Email, user.Email),
      new Claim(ClaimTypes.Role, user.Role)
    };

    var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
    var creds = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

    var jwt = new JwtSecurityToken(
      issuer: _options.Issuer,
      audience: _options.Audience,
      claims: claims,
      notBefore: now.UtcDateTime,
      expires: accessExpiry.UtcDateTime,
      signingCredentials: creds);

    var accessToken = new JwtSecurityTokenHandler().WriteToken(jwt);
    var refreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    return new AuthTokens(accessToken, refreshToken, accessExpiry, refreshExpiry);
  }

  public static string HashRefreshToken(string rawToken)
  {
    var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
    return Convert.ToHexString(bytes);
  }
}
