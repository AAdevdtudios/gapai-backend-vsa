using Core.Domain.Entities.Admin;
using Core.Infrastructure;
using Core.Infrastructure.Admin;
using Core.Infrastructure.Persistence.Support;
using Core.Shared.Contracts;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace Core.Features.Support;

public sealed class CreateSupportTicketEndpoint(AppDbContext db) : Endpoint<CreateSupportTicketRequest>
{
  private readonly AppDbContext _db = db;

  public override void Configure()
  {
    Post("/support/tickets");
    Roles("user", "admin");
    Tags("Support");
  }

  public override async Task HandleAsync(CreateSupportTicketRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var ticket = new SupportTicket
    {
      OwnerUserId = actor.UserId,
      Title = req.Title!.Trim(),
      Description = req.Description!.Trim(),
      Module = req.Module!.Trim().ToLowerInvariant(),
      Priority = req.Priority!.Trim().ToLowerInvariant(),
      Status = "open",
      CreatedAtUtc = DateTimeOffset.UtcNow,
      UpdatedAtUtc = DateTimeOffset.UtcNow
    };

    await _db.SupportTickets.AddAsync(ticket, ct);
    await _db.SaveChangesAsync(ct);

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(SupportTicketMapper.ToTicketDto(ticket), ct);
  }
}

public sealed class ListSupportTicketsEndpoint(AppDbContext db) : Endpoint<ListSupportTicketsRequest>
{
  private readonly AppDbContext _db = db;

  public override void Configure()
  {
    Get("/support/tickets");
    Roles("user", "admin");
    Tags("Support");
  }

  public override async Task HandleAsync(ListSupportTicketsRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var page = Math.Max(1, req.Page);
    var pageSize = Math.Clamp(req.PageSize, 1, 100);

    var query = _db.SupportTickets
      .AsNoTracking()
      .Where(x => x.OwnerUserId == actor.UserId);

    if (!string.IsNullOrWhiteSpace(req.Status))
    {
      var status = req.Status.Trim().ToLowerInvariant();
      query = query.Where(x => x.Status == status);
    }

    if (!string.IsNullOrWhiteSpace(req.Module))
    {
      var module = req.Module.Trim().ToLowerInvariant();
      query = query.Where(x => x.Module == module);
    }

    var totalCount = await query.CountAsync(ct);
    var items = await query
      .OrderByDescending(x => x.UpdatedAtUtc)
      .Skip((page - 1) * pageSize)
      .Take(pageSize)
      .ToListAsync(ct);

    var mapped = items.Select(SupportTicketMapper.ToTicketDto).ToList();
    await Send.OkAsync(new PagedResponse<SupportTicketDto>(mapped.Count, totalCount, page, pageSize, mapped), ct);
  }
}

public sealed class GetSupportTicketEndpoint(AppDbContext db) : Endpoint<GetSupportTicketRequest>
{
  private readonly AppDbContext _db = db;

  public override void Configure()
  {
    Get("/support/tickets/{ticketId:guid}");
    Roles("user", "admin");
    Tags("Support");
  }

  public override async Task HandleAsync(GetSupportTicketRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var ticket = await _db.SupportTickets
      .AsNoTracking()
      .SingleOrDefaultAsync(x => x.Id == req.TicketId && x.OwnerUserId == actor.UserId, ct);

    if (ticket is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Support ticket not found.", ct: ct);
      return;
    }

    var notes = await _db.SupportTicketNotes
      .AsNoTracking()
      .Where(x => x.TicketId == ticket.Id && !x.IsInternal)
      .OrderByDescending(x => x.CreatedAtUtc)
      .Select(x => new SupportTicketNoteDto
      {
        Id = x.Id,
        TicketId = x.TicketId,
        AuthorUserId = x.AuthorUserId,
        Note = x.Note,
        IsInternal = x.IsInternal,
        CreatedAtUtc = x.CreatedAtUtc
      })
      .ToListAsync(ct);

    await HttpContext.Response.WriteAsJsonAsync(new
    {
      ticket = SupportTicketMapper.ToTicketDto(ticket),
      notes
    }, ct);
  }
}

public sealed class ReplySupportTicketEndpoint(AppDbContext db) : Endpoint<ReplySupportTicketRequest>
{
  private readonly AppDbContext _db = db;

  public override void Configure()
  {
    Post("/support/tickets/{ticketId:guid}/reply");
    Roles("user", "admin");
    Tags("Support");
  }

  public override async Task HandleAsync(ReplySupportTicketRequest req, CancellationToken ct)
  {
    var actor = User.ToCurrentUser();
    if (actor is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
      await HttpContext.WriteErrorAsync("Missing or invalid access token.", ct: ct);
      return;
    }

    var ticket = await _db.SupportTickets
      .SingleOrDefaultAsync(x => x.Id == req.TicketId && x.OwnerUserId == actor.UserId, ct);

    if (ticket is null)
    {
      HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
      await HttpContext.WriteErrorAsync("Support ticket not found.", ct: ct);
      return;
    }

    // Keep ticket workflow simple for MVP: once resolved, users should open a new ticket.
    if (ticket.Status.Equals("resolved", StringComparison.OrdinalIgnoreCase))
    {
      HttpContext.Response.StatusCode = StatusCodes.Status409Conflict;
      await HttpContext.WriteErrorAsync("Ticket is resolved. Please open a new ticket if you need further help.", ct: ct);
      return;
    }

    var note = new SupportTicketNote
    {
      TicketId = ticket.Id,
      AuthorUserId = actor.UserId,
      Note = req.Message!.Trim(),
      IsInternal = false,
      CreatedAtUtc = DateTimeOffset.UtcNow
    };

    await _db.SupportTicketNotes.AddAsync(note, ct);
    ticket.UpdatedAtUtc = DateTimeOffset.UtcNow;
    await _db.SaveChangesAsync(ct);

    HttpContext.Response.StatusCode = StatusCodes.Status201Created;
    await HttpContext.Response.WriteAsJsonAsync(new
    {
      ticket = SupportTicketMapper.ToTicketDto(ticket),
      note = new SupportTicketNoteDto
      {
        Id = note.Id,
        TicketId = note.TicketId,
        AuthorUserId = note.AuthorUserId,
        Note = note.Note,
        IsInternal = note.IsInternal,
        CreatedAtUtc = note.CreatedAtUtc
      }
    }, ct);
  }
}

public sealed class CreateSupportTicketRequest
{
  public string? Title { get; init; }
  public string? Description { get; init; }
  public string? Module { get; init; }
  public string? Priority { get; init; }
}

public sealed class ListSupportTicketsRequest
{
  public string? Status { get; init; }
  public string? Module { get; init; }
  public int Page { get; init; } = 1;
  public int PageSize { get; init; } = 20;
}

public sealed class GetSupportTicketRequest
{
  public Guid TicketId { get; init; }
}

public sealed class ReplySupportTicketRequest
{
  public Guid TicketId { get; init; }
  public string? Message { get; init; }
}

public sealed class SupportTicketDto
{
  public required Guid Id { get; init; }
  public required Guid OwnerUserId { get; init; }
  public required string Title { get; init; }
  public required string Description { get; init; }
  public required string Module { get; init; }
  public required string Priority { get; init; }
  public required string Status { get; init; }
  public required DateTimeOffset CreatedAtUtc { get; init; }
  public required DateTimeOffset UpdatedAtUtc { get; init; }
}

public sealed class SupportTicketNoteDto
{
  public required Guid Id { get; init; }
  public required Guid TicketId { get; init; }
  public required Guid AuthorUserId { get; init; }
  public required string Note { get; init; }
  public required bool IsInternal { get; init; }
  public required DateTimeOffset CreatedAtUtc { get; init; }
}

public sealed class CreateSupportTicketValidator : Validator<CreateSupportTicketRequest>
{
  public CreateSupportTicketValidator()
  {
    RuleFor(x => x.Title).NotEmpty().MaximumLength(160);
    RuleFor(x => x.Description).NotEmpty().MaximumLength(2000);
    RuleFor(x => x.Module)
      .NotEmpty()
      .Must(x => SupportCategories.Allowed.Contains(x!.Trim().ToLowerInvariant()) && x!.Trim().ToLowerInvariant() != SupportCategories.All)
      .WithMessage("Invalid support module.");
    RuleFor(x => x.Priority)
      .NotEmpty()
      .Must(x => x!.Trim().ToLowerInvariant() is "low" or "medium" or "high")
      .WithMessage("Invalid priority. Use low|medium|high.");
  }
}

public sealed class ListSupportTicketsValidator : Validator<ListSupportTicketsRequest>
{
  public ListSupportTicketsValidator()
  {
    RuleFor(x => x.Page).GreaterThan(0);
    RuleFor(x => x.PageSize).InclusiveBetween(1, 100);

    When(x => x.Status is not null, () =>
    {
      RuleFor(x => x.Status!)
        .Must(x => x.Trim().ToLowerInvariant() is "open" or "in-review" or "resolved")
        .WithMessage("Invalid status.");
    });

    When(x => x.Module is not null, () =>
    {
      RuleFor(x => x.Module!)
        .Must(x => SupportCategories.Allowed.Contains(x.Trim().ToLowerInvariant()) && x.Trim().ToLowerInvariant() != SupportCategories.All)
        .WithMessage("Invalid module.");
    });
  }
}

public sealed class ReplySupportTicketValidator : Validator<ReplySupportTicketRequest>
{
  public ReplySupportTicketValidator()
  {
    RuleFor(x => x.TicketId).NotEmpty();
    RuleFor(x => x.Message).NotEmpty().MaximumLength(2000);
  }
}

public sealed class GetSupportTicketValidator : Validator<GetSupportTicketRequest>
{
  public GetSupportTicketValidator()
  {
    RuleFor(x => x.TicketId).NotEmpty();
  }
}

internal static class SupportTicketMapper
{
  public static SupportTicketDto ToTicketDto(SupportTicket ticket)
    => new()
    {
      Id = ticket.Id,
      OwnerUserId = ticket.OwnerUserId,
      Title = ticket.Title,
      Description = ticket.Description,
      Module = ticket.Module,
      Priority = ticket.Priority,
      Status = ticket.Status,
      CreatedAtUtc = ticket.CreatedAtUtc,
      UpdatedAtUtc = ticket.UpdatedAtUtc
    };
}
