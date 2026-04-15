using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Core.Infrastructure.Admin;

public sealed class AdminPermissionService(AppDbContext db)
{
  private readonly AppDbContext _db = db;

  public async Task<bool> IsSuperAdminAsync(Guid userId, CancellationToken ct = default)
  {
    return await _db.Users.AsNoTracking().AnyAsync(x => x.Id == userId && x.Role == "superadmin" && !x.IsDeleted, ct);
  }

  public async Task<bool> HasFeatureAsync(Guid userId, string featureKey, CancellationToken ct = default)
  {
    if (await IsSuperAdminAsync(userId, ct))
    {
      return true;
    }

    var roleIds = await _db.AdminUserRoles.AsNoTracking()
      .Where(x => x.UserId == userId)
      .Select(x => x.RoleId)
      .ToListAsync(ct);

    if (roleIds.Count == 0)
    {
      return false;
    }

    var roles = await _db.AdminRoles.AsNoTracking()
      .Where(x => roleIds.Contains(x.Id))
      .Select(x => x.FeatureKeysJson)
      .ToListAsync(ct);

    foreach (var json in roles)
    {
      if (string.IsNullOrWhiteSpace(json)) continue;
      try
      {
        var keys = JsonSerializer.Deserialize<string[]>(json) ?? Array.Empty<string>();
        if (keys.Any(k => string.Equals(k, featureKey, StringComparison.OrdinalIgnoreCase)))
        {
          return true;
        }
      }
      catch
      {
        // ignore malformed json
      }
    }

    return false;
  }
}
