namespace Core.Infrastructure.Storage.UsersLibrary;

public enum UploadPurpose
{
  LibraryDocument = 0,
  NoteImage = 1
}

public sealed record StoredUploadResult(
  string Key,
  string Url,
  string FileName,
  string ContentType,
  long Size,
  UploadPurpose Purpose);

public interface IUsersLibraryFileStorage
{
  Task<string> SaveDocsFileAsync(IFormFile file, CancellationToken ct = default);
  Task<StoredUploadResult> SaveUploadAsync(IFormFile file, UploadPurpose purpose, CancellationToken ct = default);
  Task DeleteDocsFileAsync(string fileUrl, CancellationToken ct = default);
  Task DeleteUploadAsync(string keyOrUrl, CancellationToken ct = default);
}
