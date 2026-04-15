namespace Core.Infrastructure.Storage;

public sealed class ObjectStorageOptions
{
  // local|s3
  public string Provider { get; set; } = "local";

  // S3-compatible settings (Cloudflare R2/MinIO/AWS S3)
  public string S3Endpoint { get; set; } = string.Empty;
  public string S3AccessKeyId { get; set; } = string.Empty;
  public string S3SecretAccessKey { get; set; } = string.Empty;
  public string S3Bucket { get; set; } = string.Empty;

  // Public base url used to construct file URLs, e.g. https://cdn.example.com/uploads
  public string PublicBaseUrl { get; set; } = string.Empty;
}

