using System.Security.Cryptography;
using Microsoft.AspNetCore.Cryptography.KeyDerivation;

namespace Core.Extensions
{
  public static class PasswordExtensions
  {
    public static string HashPassword(this string password)
    {
      byte[] salt = new byte[128 / 8];
      using (var rng = RandomNumberGenerator.Create())
      {
        rng.GetBytes(salt);
      }
      string hashed = Convert.ToBase64String(KeyDerivation.Pbkdf2(
          password: password,
          salt: salt,
          prf: KeyDerivationPrf.HMACSHA256,
          iterationCount: 10000,
          numBytesRequested: 256 / 8));
      return $"{Convert.ToBase64String(salt)}.{hashed}";
    }

    public static bool VerifyPassword(this string password, string hashedPassword)
    {
      var parts = hashedPassword.Split('.');
      if (parts.Length != 2) return false;
      var salt = Convert.FromBase64String(parts[0]);
      var hash = parts[1];
      var attempted = Convert.ToBase64String(KeyDerivation.Pbkdf2(
          password: password,
          salt: salt,
          prf: KeyDerivationPrf.HMACSHA256,
          iterationCount: 10000,
          numBytesRequested: 256 / 8));
      return hash == attempted;
    }
  }
}
