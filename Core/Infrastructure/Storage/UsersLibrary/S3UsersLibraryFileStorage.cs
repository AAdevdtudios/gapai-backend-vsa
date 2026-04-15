using Amazon.S3;
using Amazon.S3.Model;

namespace Core.Infrastructure.Storage.UsersLibrary;

public sealed class S3UsersLibraryFileStorage(
  IAmazonS3 s3,
  ObjectStorageOptions options,
  IHttpContextAccessor http) : IUsersLibraryFileStorage
{
  private readonly IAmazonS3 _s3 = s3;
  private readonly ObjectStorageOptions _options = options;
  private readonly IHttpContextAccessor _http = http;

  public Task DeleteDocsFileAsync(string fileUrl, CancellationToken ct = default)
    => DeleteUploadAsync(fileUrl, ct);

  public async Task DeleteUploadAsync(string keyOrUrl, CancellationToken ct = default)
  {
    var key = ResolveKey(keyOrUrl);
    if (string.IsNullOrWhiteSpace(key))
    {
      throw new InvalidOperationException("Invalid upload key.");
    }

    try
    {
      await _s3.DeleteObjectAsync(new DeleteObjectRequest
      {
        BucketName = _options.S3Bucket,
        Key = key
      }, ct);
    }
    catch
    {
      throw new InvalidOperationException("Failed to delete file.");
    }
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
    var userId = _http.HttpContext?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anonymous";
    var storedName = $"{Guid.NewGuid():N}{ext}";
    var key = $"{userId}/{folder}/{storedName}";

    try
    {
      await using var stream = file.OpenReadStream();
      var put = new PutObjectRequest
      {
        BucketName = _options.S3Bucket,
        Key = key,
        InputStream = stream,
        ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType
      };

      await _s3.PutObjectAsync(put, ct);
    }
    catch
    {
      throw new InvalidOperationException("Failed to save upload.");
    }

    var baseUrl = _options.PublicBaseUrl?.TrimEnd('/') ?? string.Empty;
    if (string.IsNullOrWhiteSpace(baseUrl))
    {
      // For safety, force explicit public base url (custom domain/R2 public URL) instead of guessing.
      throw new InvalidOperationException("Storage public base URL is not configured.");
    }

    return new StoredUploadResult(
      Key: key,
      Url: $"{baseUrl}/{key}",
      FileName: file.FileName,
      ContentType: file.ContentType,
      Size: file.Length,
      Purpose: purpose);
  }

  private static string ResolveKey(string keyOrUrl)
  {
    if (string.IsNullOrWhiteSpace(keyOrUrl))
    {
      return string.Empty;
    }

    if (Uri.TryCreate(keyOrUrl, UriKind.Absolute, out var uri))
    {
      return uri.AbsolutePath.Trim('/'); // assumes public base url maps object keys directly
    }

    return keyOrUrl.Trim().TrimStart('/');
  }
}

