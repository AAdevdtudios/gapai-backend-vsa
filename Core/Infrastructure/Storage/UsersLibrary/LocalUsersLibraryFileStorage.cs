namespace Core.Infrastructure.Storage.UsersLibrary;

public sealed class LocalUsersLibraryFileStorage(IWebHostEnvironment env, IHttpContextAccessor http) : IUsersLibraryFileStorage
{
  private readonly IWebHostEnvironment _env = env;
  private readonly IHttpContextAccessor _http = http;

  public Task DeleteDocsFileAsync(string fileUrl, CancellationToken ct = default)
    => DeleteUploadAsync(fileUrl, ct);

  public Task DeleteUploadAsync(string keyOrUrl, CancellationToken ct = default)
  {
    try
    {
      var filePath = ResolveLocalUploadPath(keyOrUrl);
      if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
      {
        File.Delete(filePath);
      }
    }
    catch
    {
      throw new InvalidOperationException("Failed to delete file.");
    }
    return Task.CompletedTask;
  }

  public async Task<string> SaveDocsFileAsync(IFormFile file, CancellationToken ct = default)
    => (await SaveUploadAsync(file, UploadPurpose.LibraryDocument, ct)).Url;

  public async Task<StoredUploadResult> SaveUploadAsync(IFormFile file, UploadPurpose purpose, CancellationToken ct = default)
  {
    var allowed = purpose switch
    {
      UploadPurpose.LibraryDocument => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".pdf", ".doc", ".docx" },
      UploadPurpose.NoteImage => new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".gif" },
      _ => throw new InvalidOperationException("Unsupported upload purpose.")
    };

    var ext = Path.GetExtension(file.FileName);
    if (!allowed.Contains(ext))
    {
      throw new InvalidOperationException(purpose == UploadPurpose.NoteImage
        ? "Only PNG/JPG/JPEG/WEBP/GIF allowed."
        : "Only PDF/DOC/DOCX allowed.");
    }

    var folder = purpose == UploadPurpose.NoteImage ? "images" : "documents";
    var req = _http.HttpContext?.Request ?? throw new InvalidOperationException("No HttpContext.");
    var userId = _http.HttpContext?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous";
    var uploadsRoot = Path.Combine(_env.WebRootPath ?? "wwwroot", "uploads");
    var targetDirectory = Path.Combine(uploadsRoot, userId, folder);
    Directory.CreateDirectory(targetDirectory);

    var storedName = $"{Guid.NewGuid():N}{ext}";
    var fullPath = Path.Combine(targetDirectory, storedName);

    await using var stream = File.Create(fullPath);
    await file.CopyToAsync(stream, ct);

    var baseUrl = $"{req.Scheme}://{req.Host}";
    return new StoredUploadResult(
      Key: $"{userId}/{folder}/{storedName}",
      Url: $"{baseUrl}/uploads/{userId}/{folder}/{storedName}",
      FileName: file.FileName,
      ContentType: file.ContentType,
      Size: file.Length,
      Purpose: purpose);
  }

  private string ResolveLocalUploadPath(string keyOrUrl)
  {
    var uploadsRoot = Path.Combine(_env.WebRootPath ?? "wwwroot", "uploads");
    var fullUploadsRoot = Path.GetFullPath(uploadsRoot);
    string candidatePath;

    if (Uri.TryCreate(keyOrUrl, UriKind.Absolute, out var uri))
    {
      candidatePath = ResolvePathFromSegments(uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries), uploadsRoot);
    }
    else
    {
      var normalized = keyOrUrl.Trim().TrimStart('/');
      if (normalized.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase))
      {
        normalized = normalized["uploads/".Length..];
      }

      candidatePath = Path.Combine(uploadsRoot, normalized.Replace('/', Path.DirectorySeparatorChar));
    }

    var fullCandidatePath = Path.GetFullPath(candidatePath);
    if (!fullCandidatePath.StartsWith(fullUploadsRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
    {
      throw new InvalidOperationException("Invalid upload path.");
    }

    return fullCandidatePath;
  }

  private static string ResolvePathFromSegments(string[] segments, string uploadsRoot)
  {
    var uploadsIndex = Array.FindIndex(segments, x => x.Equals("uploads", StringComparison.OrdinalIgnoreCase));
    var relevantSegments = uploadsIndex >= 0
      ? segments[(uploadsIndex + 1)..]
      : segments;

    return Path.Combine(uploadsRoot, Path.Combine(relevantSegments));
  }
}
