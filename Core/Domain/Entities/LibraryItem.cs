using System;
using System.Text.Json.Serialization;
using Core.Extensions;

namespace Core.Domain.Entities;

[JsonConverter(typeof(LibraryItemTypeJsonConverter))]
public enum LibraryItemType
{
  Docs,
  Url,
  Note
}
public sealed class LibraryItem
{
  public Guid Id { get; set; } = Guid.NewGuid();
  public required string Title { get; set; }
  public string DocsUrl { get; set; } = string.Empty;
  public string Url { get; set; } = string.Empty;
  public string Content { get; set; } = string.Empty;
  public string IngestionStatus { get; set; } = LibraryIngestionStatus.Pending;
  public string IngestionError { get; set; } = string.Empty;
  public required Guid OwnerUserId { get; set; }
  public Guid? ProjectId { get; set; }
  public bool IsDeleted { get; set; }
  public LibraryItemType LibraryItemType { get; set; } = LibraryItemType.Note;
  public string AiSummary { get; set; } = string.Empty;
  public string AiInsightVersion { get; set; } = string.Empty;
  public DateTimeOffset? AiLastAnalyzedAtUtc { get; set; }
  public int ProcessedPageCount { get; set; }
  public DateTimeOffset? ContentProcessedAtUtc { get; set; }
  public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
  public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public static class LibraryIngestionStatus
{
  public const string Pending = "pending";
  public const string Processing = "processing";
  public const string Ready = "ready";
  public const string Failed = "failed";
  public const string Unsupported = "unsupported";
}
