using Core.Infrastructure;
using Core.Domain.Entities.Subscriptions;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Core.Features.Admin;

public sealed class ListStripeWebhookReceiptsEndpoint(AppDbContext db) : Endpoint<ListStripeWebhookReceiptsRequest, ListStripeWebhookReceiptsResponse>
{
  private readonly AppDbContext _db = db;

  public override void Configure()
  {
    Get("/admin/billing/stripe/webhooks");
    Roles("admin", "superadmin");
    Tags("Admin", "Billing");
  }

  public override async Task HandleAsync(ListStripeWebhookReceiptsRequest req, CancellationToken ct)
  {
    var page = req.Page <= 0 ? 1 : req.Page;
    var pageSize = req.PageSize <= 0 ? 50 : Math.Min(200, req.PageSize);
    var status = (req.Status ?? string.Empty).Trim();

    var query = _db.StripeWebhookReceipts.AsNoTracking();
    if (!string.IsNullOrWhiteSpace(status))
    {
      query = query.Where(x => x.Status == status);
    }

    var totalCount = await query.CountAsync(ct);
    var items = await query
      .OrderByDescending(x => x.ReceivedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .Select(x => new StripeWebhookReceiptItem(
        x.EventId,
        x.EventType,
        x.Status,
        x.ReceivedAtUtc,
        x.ProcessedAtUtc,
        x.Error))
      .ToListAsync(ct);

    HttpContext.Response.StatusCode = StatusCodes.Status200OK;
    await HttpContext.Response.WriteAsJsonAsync(
      new ListStripeWebhookReceiptsResponse(items.Count, totalCount, page, pageSize, items),
      ct);
  }
}

public sealed class ListStripeWebhookReceiptsRequest
{
  public string? Status { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 50;
}

public sealed record StripeWebhookReceiptItem(
  string EventId,
  string EventType,
  string Status,
  DateTimeOffset ReceivedAtUtc,
  DateTimeOffset? ProcessedAtUtc,
  string Error);

public sealed record ListStripeWebhookReceiptsResponse(
  int Count,
  int TotalCount,
  int Page,
  int PageSize,
  IReadOnlyList<StripeWebhookReceiptItem> Items);
