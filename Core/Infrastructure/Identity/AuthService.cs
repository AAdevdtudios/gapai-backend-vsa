using Core.Domain.Entities;
using Core.Extensions;
using Core.Infrastructure;
using Core.Infrastructure.Subscriptions;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Core.Infrastructure.Identity;

public sealed class AuthService
{
  private readonly AppDbContext _db;
  private readonly JwtTokenService _tokenService;
  private readonly SubscriptionService _subscriptionService;
  private readonly PasswordResetOptions _passwordResetOptions;
  private readonly ILogger<AuthService> _logger;

  public AuthService(
    AppDbContext db,
    JwtTokenService tokenService,
    SubscriptionService subscriptionService,
    PasswordResetOptions passwordResetOptions,
    ILogger<AuthService> logger)
  {
    _db = db;
    _tokenService = tokenService;
    _subscriptionService = subscriptionService;
    _passwordResetOptions = passwordResetOptions;
    _logger = logger;
  }

  public AuthResult Register(string email, string name, string displayName, string password)
  {
    var normalizedEmail = email.Trim().ToLowerInvariant();
    var normalizedName = name.Trim();
    var normalizedDisplayName = displayName.Trim();

    var exists = _db.Users.Any(x => x.Email == normalizedEmail);
    if (exists)
    {
      return AuthResult.Fail(AuthFailure.EmailTaken, "Email is already registered.");
    }

    var usernameTaken = _db.Users.Any(x => !x.IsDeleted && x.DisplayName.ToLower() == normalizedDisplayName.ToLower());
    if (usernameTaken)
    {
      return AuthResult.Fail(AuthFailure.DisplayNameTaken, "Username is already taken.");
    }

    var user = new AppUser
    {
      Email = normalizedEmail,
      Name = normalizedName,
      DisplayName = normalizedDisplayName,
      PasswordHash = password.HashPassword(),
      Role = "user",
      CreatedAtUtc = DateTimeOffset.UtcNow
    };

    _db.Users.Add(user);
    var tokens = CreateAndStoreTokens(user);
    _db.SaveChanges();
    _subscriptionService.EnsureFreeSubscriptionAsync(user.Id).GetAwaiter().GetResult();

    return AuthResult.Ok(user, tokens, "Registration successful.");
  }

  public AuthResult Login(string email, string password)
  {
    var normalizedEmail = email.Trim().ToLowerInvariant();

    var user = _db.Users.FirstOrDefault(x => x.Email == normalizedEmail);
    if (user is null)
    {
      return AuthResult.Fail(AuthFailure.InvalidCredentials, "Invalid credentials.");
    }

    if (user.IsDeleted)
    {
      return AuthResult.Fail(AuthFailure.UserDeleted, "Account is deleted. Recover it to login again.");
    }

    if (user.IsLocked)
    {
      return AuthResult.Fail(AuthFailure.UserLocked, "User is locked due to repeated failed logins.");
    }

    if (user.IsSuspended)
    {
      return AuthResult.Fail(AuthFailure.UserLocked, "Account is suspended. Contact support.");
    }

    if (!password.VerifyPassword(user.PasswordHash))
    {
      user.FailedLoginAttempts++;
      if (user.FailedLoginAttempts >= 5)
      {
        user.IsLocked = true;
      }

      _db.SaveChanges();
      return AuthResult.Fail(AuthFailure.InvalidCredentials, "Invalid credentials.");
    }

    user.FailedLoginAttempts = 0;
    var tokens = CreateAndStoreTokens(user);
    _db.SaveChanges();

    return AuthResult.Ok(user, tokens, "Login successful.");
  }

  public AuthResult Refresh(string rawRefreshToken)
  {
    var tokenHash = JwtTokenService.HashRefreshToken(rawRefreshToken);

    var session = _db.RefreshTokenSessions.FirstOrDefault(x => x.TokenHash == tokenHash);
    if (session is null)
    {
      return AuthResult.Fail(AuthFailure.InvalidRefreshToken, "Refresh token is invalid.");
    }

    if (!session.IsActive(DateTimeOffset.UtcNow))
    {
      return AuthResult.Fail(AuthFailure.InvalidRefreshToken, "Refresh token is expired or revoked.");
    }

    var user = _db.Users.FirstOrDefault(x => x.Id == session.UserId);
    if (user is null)
    {
      return AuthResult.Fail(AuthFailure.UserNotFound, "User no longer exists.");
    }

    if (user.IsDeleted)
    {
      session.RevokedAtUtc = DateTimeOffset.UtcNow;
      _db.SaveChanges();
      return AuthResult.Fail(AuthFailure.UserDeleted, "Account is deleted. Recover it to continue.");
    }

    var tokens = _tokenService.CreateTokens(user);
    var newHash = JwtTokenService.HashRefreshToken(tokens.RefreshToken);

    session.RevokedAtUtc = DateTimeOffset.UtcNow;
    session.ReplacedByTokenHash = newHash;

    _db.RefreshTokenSessions.Add(new RefreshTokenSession
    {
      TokenHash = newHash,
      UserId = user.Id,
      ExpiresAtUtc = tokens.RefreshTokenExpiresAtUtc,
      CreatedAtUtc = DateTimeOffset.UtcNow
    });

    _db.SaveChanges();
    return AuthResult.Ok(user, tokens, "Token refreshed.");
  }

  public AuthResult Logout(string rawRefreshToken)
  {
    var tokenHash = JwtTokenService.HashRefreshToken(rawRefreshToken);

    var session = _db.RefreshTokenSessions.FirstOrDefault(x => x.TokenHash == tokenHash);
    if (session is null)
    {
      return AuthResult.Fail(AuthFailure.InvalidRefreshToken, "Refresh token is invalid.");
    }

    session.RevokedAtUtc = DateTimeOffset.UtcNow;
    _db.SaveChanges();

    var user = _db.Users.FirstOrDefault(x => x.Id == session.UserId);

    return AuthResult.Ok(
      user ?? new AppUser { Email = "n/a", Name = "n/a", DisplayName = "n/a", PasswordHash = "n/a" },
      new AuthTokens(string.Empty, string.Empty, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
      "Logged out.");
  }

  public bool TryGetUser(Guid userId, out AppUser user)
  {
    user = _db.Users.FirstOrDefault(x => x.Id == userId && !x.IsDeleted)!;
    return user is not null;
  }

  public bool TryPromoteToAdmin(Guid targetUserId)
  {
    var user = _db.Users.FirstOrDefault(x => x.Id == targetUserId && !x.IsDeleted);
    if (user is null)
    {
      return false;
    }

    user.Role = "admin";

    var activeSessions = _db.RefreshTokenSessions.Where(x => x.UserId == targetUserId && x.RevokedAtUtc == null);
    foreach (var session in activeSessions)
    {
      session.RevokedAtUtc = DateTimeOffset.UtcNow;
    }

    _db.SaveChanges();
    return true;
  }

  public AuthResult UpdateName(Guid userId, string name)
  {
    var user = _db.Users.FirstOrDefault(x => x.Id == userId);
    if (user is null || user.IsDeleted)
    {
      return AuthResult.Fail(AuthFailure.UserNotFound, "User not found.");
    }

    var normalizedName = name.Trim();
    user.Name = normalizedName;
    _db.SaveChanges();

    return AuthResult.Ok(
      user,
      new AuthTokens(string.Empty, string.Empty, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
      "Name updated.");
  }

  public AuthResult UpdateDisplayName(Guid userId, string displayName)
  {
    var user = _db.Users.FirstOrDefault(x => x.Id == userId);
    if (user is null || user.IsDeleted)
    {
      return AuthResult.Fail(AuthFailure.UserNotFound, "User not found.");
    }

    var normalizedDisplayName = displayName.Trim();
    var usernameTaken = _db.Users.Any(x =>
      x.Id != userId &&
      !x.IsDeleted &&
      x.DisplayName.ToLower() == normalizedDisplayName.ToLower());

    if (usernameTaken)
    {
      return AuthResult.Fail(AuthFailure.DisplayNameTaken, "Username is already taken.");
    }

    user.DisplayName = normalizedDisplayName;
    _db.SaveChanges();

    return AuthResult.Ok(
      user,
      new AuthTokens(string.Empty, string.Empty, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
      "Username updated.");
  }

  public AuthResult SoftDeleteAccount(Guid userId)
  {
    var user = _db.Users.FirstOrDefault(x => x.Id == userId);
    if (user is null)
    {
      return AuthResult.Fail(AuthFailure.UserNotFound, "User not found.");
    }

    if (user.IsDeleted)
    {
      return AuthResult.Fail(AuthFailure.UserDeleted, "Account is already deleted.");
    }

    user.IsDeleted = true;
    user.DeletedAtUtc = DateTimeOffset.UtcNow;
    user.FailedLoginAttempts = 0;

    var activeSessions = _db.RefreshTokenSessions.Where(x => x.UserId == userId && x.RevokedAtUtc == null);
    foreach (var session in activeSessions)
    {
      session.RevokedAtUtc = DateTimeOffset.UtcNow;
    }

    _db.SaveChanges();
    return AuthResult.Ok(
      user,
      new AuthTokens(string.Empty, string.Empty, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
      "Account deleted.");
  }

  public AuthResult RecoverAccount(string email, string password)
  {
    var normalizedEmail = email.Trim().ToLowerInvariant();
    var user = _db.Users.FirstOrDefault(x => x.Email == normalizedEmail);
    if (user is null)
    {
      return AuthResult.Fail(AuthFailure.InvalidCredentials, "Invalid credentials.");
    }

    if (!password.VerifyPassword(user.PasswordHash))
    {
      return AuthResult.Fail(AuthFailure.InvalidCredentials, "Invalid credentials.");
    }

    if (!user.IsDeleted)
    {
      return AuthResult.Fail(AuthFailure.AccountAlreadyActive, "Account is already active.");
    }

    user.IsDeleted = false;
    user.DeletedAtUtc = null;
    user.IsLocked = false;
    user.FailedLoginAttempts = 0;

    var tokens = CreateAndStoreTokens(user);
    _db.SaveChanges();

    return AuthResult.Ok(user, tokens, "Account recovered.");
  }

  public PasswordResetRequestResult RequestPasswordReset(string email)
  {
    var safeMessage = "If an account exists for this email, password reset instructions have been sent.";
    if (string.IsNullOrWhiteSpace(email))
    {
      return new PasswordResetRequestResult(true, safeMessage);
    }

    var normalizedEmail = email.Trim().ToLowerInvariant();
    var user = _db.Users.FirstOrDefault(x => x.Email == normalizedEmail && !x.IsDeleted && !x.IsSuspended);
    if (user is null)
    {
      return new PasswordResetRequestResult(true, safeMessage);
    }

    var windowMinutes = Math.Max(1, _passwordResetOptions.ForgotPerEmailWindowMinutes);
    var maxPerWindow = Math.Max(1, _passwordResetOptions.ForgotPerEmailMax);
    var windowStart = DateTimeOffset.UtcNow.AddMinutes(-windowMinutes);
    var recentCount = _db.PasswordResetTokens
      .Count(x => x.UserId == user.Id && x.CreatedAtUtc >= windowStart);
    if (recentCount >= maxPerWindow)
    {
      _logger.LogInformation("Password reset request throttled for user {UserId}.", user.Id);
      return new PasswordResetRequestResult(true, safeMessage);
    }

    var now = DateTimeOffset.UtcNow;
    var activeTokens = _db.PasswordResetTokens
      .Where(x => x.UserId == user.Id && x.UsedAtUtc == null && x.ExpiresAtUtc > now);
    foreach (var token in activeTokens)
    {
      token.UsedAtUtc = now;
    }

    var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    var tokenHash = JwtTokenService.HashRefreshToken(rawToken);
    var expiresAt = now.AddMinutes(Math.Max(5, _passwordResetOptions.TokenMinutes));

    _db.PasswordResetTokens.Add(new PasswordResetToken
    {
      UserId = user.Id,
      TokenHash = tokenHash,
      ExpiresAtUtc = expiresAt,
      CreatedAtUtc = now
    });

    _db.SaveChanges();

    if (_passwordResetOptions.DebugLogToken)
    {
      _logger.LogWarning("Password reset debug token issued for {Email}: {Token}", user.Email, rawToken);
      var resetUrl = BuildResetUrl(rawToken);
      if (!string.IsNullOrWhiteSpace(resetUrl))
      {
        _logger.LogWarning("Password reset debug URL for {Email}: {ResetUrl}", user.Email, resetUrl);
      }
    }

    var debugToken = _passwordResetOptions.DebugReturnToken ? rawToken : null;
    return new PasswordResetRequestResult(true, safeMessage, debugToken);
  }

  public PasswordResetConfirmResult ResetPassword(string rawToken, string newPassword)
  {
    if (string.IsNullOrWhiteSpace(rawToken))
    {
      return PasswordResetConfirmResult.Fail(AuthFailure.InvalidPasswordResetToken, "Reset token is invalid or expired.");
    }

    var tokenHash = JwtTokenService.HashRefreshToken(rawToken.Trim());
    var now = DateTimeOffset.UtcNow;

    var resetToken = _db.PasswordResetTokens
      .FirstOrDefault(x => x.TokenHash == tokenHash);
    if (resetToken is null || resetToken.UsedAtUtc.HasValue || resetToken.ExpiresAtUtc <= now)
    {
      return PasswordResetConfirmResult.Fail(AuthFailure.InvalidPasswordResetToken, "Reset token is invalid or expired.");
    }

    var user = _db.Users.FirstOrDefault(x => x.Id == resetToken.UserId);
    if (user is null || user.IsDeleted)
    {
      resetToken.UsedAtUtc = now;
      _db.SaveChanges();
      return PasswordResetConfirmResult.Fail(AuthFailure.InvalidPasswordResetToken, "Reset token is invalid or expired.");
    }

    user.PasswordHash = newPassword.HashPassword();
    user.FailedLoginAttempts = 0;
    user.IsLocked = false;

    resetToken.UsedAtUtc = now;

    var sameUserTokens = _db.PasswordResetTokens
      .Where(x => x.UserId == user.Id && x.UsedAtUtc == null && x.Id != resetToken.Id);
    foreach (var token in sameUserTokens)
    {
      token.UsedAtUtc = now;
    }

    var activeSessions = _db.RefreshTokenSessions
      .Where(x => x.UserId == user.Id && x.RevokedAtUtc == null);
    foreach (var session in activeSessions)
    {
      session.RevokedAtUtc = now;
    }

    _db.SaveChanges();
    return PasswordResetConfirmResult.Ok();
  }

  private string BuildResetUrl(string rawToken)
  {
    var baseUrl = (_passwordResetOptions.ResetDashboardUrl ?? string.Empty).Trim();
    if (string.IsNullOrWhiteSpace(baseUrl))
    {
      return string.Empty;
    }

    var separator = baseUrl.Contains('?') ? "&" : "?";
    return $"{baseUrl}{separator}token={Uri.EscapeDataString(rawToken)}";
  }

  public void SeedAdminIfMissing()
  {
    // Explicit local/dev helper. Production seeding must pass concrete values via configuration.
    SeedAdminIfMissing(
      email: "admin@gapai.local",
      displayName: "demo_admin",
      name: "Demo Admin",
      password: "Admin123!",
      role: "admin");
  }

  public void SeedAdminIfMissing(string email, string displayName, string name, string password, string role = "admin")
  {
    var normalizedEmail = (email ?? string.Empty).Trim().ToLowerInvariant();
    if (string.IsNullOrWhiteSpace(normalizedEmail))
    {
      return;
    }

    if (_db.Users.Any(x => x.Email == normalizedEmail))
    {
      return;
    }

    _db.Users.Add(new AppUser
    {
      Email = normalizedEmail,
      Name = (name ?? string.Empty).Trim(),
      DisplayName = (displayName ?? string.Empty).Trim(),
      PasswordHash = (password ?? string.Empty).HashPassword(),
      Role = string.IsNullOrWhiteSpace(role) ? "admin" : role.Trim().ToLowerInvariant(),
      CreatedAtUtc = DateTimeOffset.UtcNow
    });

    _db.SaveChanges();
    var adminUser = _db.Users.Single(x => x.Email == normalizedEmail);
    _subscriptionService.EnsureFreeSubscriptionAsync(adminUser.Id).GetAwaiter().GetResult();
  }

  private AuthTokens CreateAndStoreTokens(AppUser user)
  {
    var tokens = _tokenService.CreateTokens(user);
    var hash = JwtTokenService.HashRefreshToken(tokens.RefreshToken);

    _db.RefreshTokenSessions.Add(new RefreshTokenSession
    {
      TokenHash = hash,
      UserId = user.Id,
      ExpiresAtUtc = tokens.RefreshTokenExpiresAtUtc,
      CreatedAtUtc = DateTimeOffset.UtcNow
    });

    return tokens;
  }
}
