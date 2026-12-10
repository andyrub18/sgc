using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Messaging;

// A module as a real one is built: aggregates that raise integration events, a ModuleDbContext, and public handler adapters
// (ADR-0019) that hand each event to code reached through the message's scope. Wolverine discovers the adapters in this assembly.

/// <summary>An integration event, as a module's Contracts declare it.</summary>
public sealed record PostingAdded(Guid PostingId) : IIntegrationEvent;

/// <summary>An event of a global aggregate, raised without a tenant.</summary>
public sealed record AnnouncementMade(Guid AnnouncementId) : IIntegrationEvent;

/// <summary>An event with two handlers, as when two modules react to the same fact.</summary>
public sealed record PostingFlagged(Guid PostingId) : IIntegrationEvent;

/// <summary>An event of a change to an existing aggregate, which a concurrency conflict can stop.</summary>
public sealed record PostingEdited(Guid PostingId) : IIntegrationEvent;

/// <summary>An event that can't be stored: serializing it throws, as a bug in a real event would.</summary>
public sealed record PostingBroken(Guid PostingId) : IIntegrationEvent
{
    public string Detail => throw new InvalidOperationException($"Posting {PostingId}'s event can't be serialized.");
}

/// <summary>An event whose handler saves an aggregate that raises another event: a chain, as when one module's reaction is another module's fact.</summary>
public sealed record PostingArchived(Guid PostingId) : IIntegrationEvent;

/// <summary>The event raised by the handler of <see cref="PostingArchived"/>.</summary>
public sealed record ArchiveNoted(Guid PostingId) : IIntegrationEvent;

/// <summary>An event whose handler fails until Wolverine reads it back from the database.</summary>
public sealed record PostingExported(Guid PostingId) : IIntegrationEvent;

/// <summary>An event whose handler can never process it, as the audit log can't append a fact about another tenant.</summary>
public sealed record PostingRejected(Guid PostingId) : IIntegrationEvent;

/// <summary>Records its trace, then saves a note whose event continues the chain.</summary>
public static class PostingArchivedHandler
{
    public static async Task HandleAsync(PostingArchived message, IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(services);

        var handled = services.GetRequiredService<HandledMessages>();
        handled.RecordTrace(nameof(PostingArchivedHandler));
        handled.RecordOrigin(nameof(PostingArchivedHandler), services);
        var ledger = services.GetRequiredService<LedgerDbContext>();
        ledger.ArchiveNotes.Add(ArchiveNote.Write(message.PostingId));
        await ledger.SaveChangesAsync(ct);
    }
}

/// <summary>Records its trace: the end of the chain.</summary>
public static class ArchiveNotedHandler
{
    public static Task HandleAsync(ArchiveNoted message, IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);

        var handled = services.GetRequiredService<HandledMessages>();
        handled.RecordTrace(nameof(ArchiveNotedHandler));
        handled.RecordOrigin(nameof(ArchiveNotedHandler), services);
        return Task.CompletedTask;
    }
}

/// <summary>Records each attempt, with the message it got and the origin it saw, and fails until the message is read back from the database.</summary>
public static class PostingExportedHandler
{
    public static Task HandleAsync(PostingExported message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<HandledMessages>().AttemptExportAsync(message, services);
}

/// <summary>Records each edit it handles.</summary>
public static class PostingEditedHandler
{
    public static Task HandleAsync(PostingEdited message, IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(services);

        services.GetRequiredService<HandledMessages>().Edits.Add(message.PostingId);
        return Task.CompletedTask;
    }
}

/// <summary>Never runs, since its event can't be stored. It exists so that the event is routed, and so stored.</summary>
public static class PostingBrokenHandler
{
    public static Task HandleAsync(PostingBroken message, IServiceProvider services, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Throws <see cref="UnprocessableMessageException"/> on every attempt.</summary>
public static class PostingRejectedHandler
{
    public static Task HandleAsync(PostingRejected message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<HandledMessages>().RejectAsync(nameof(PostingRejectedHandler));
}

/// <summary>Fails its first attempt, as after a passing fault, then completes.</summary>
public static class PostingFlaggedAuditHandler
{
    public static Task HandleAsync(PostingFlagged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<HandledMessages>().FailOnceThenCompleteAsync(nameof(PostingFlaggedAuditHandler));
}

/// <summary>The other handler of the same event, which also fails its first attempt.</summary>
public static class PostingFlaggedNoticeHandler
{
    public static Task HandleAsync(PostingFlagged message, IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<HandledMessages>().FailOnceThenCompleteAsync(nameof(PostingFlaggedNoticeHandler));
}

/// <summary>Records what the handler saw, and writes a receipt through its own DbContext.</summary>
public static class PostingAddedHandler
{
    public static async Task HandleAsync(PostingAdded message, IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(services);

        var ledger = services.GetRequiredService<LedgerDbContext>();
        var tenant = services.GetRequiredService<ITenantContext>().TenantId;

        // The query filter and row-level security each limit what the handler sees; the raw SQL is limited by row-level security alone.
        var filtered = await ledger.Postings.Select(posting => posting.Text).OrderBy(text => text).ToListAsync(ct);
        var rowLevel = await ledger.Database.SqlQuery<string>($"SELECT text AS \"Value\" FROM ledger.postings ORDER BY text").ToListAsync(ct);

        ledger.Receipts.Add(new Receipt { PostingId = message.PostingId }); // the tenant is stamped by the restored context
        await ledger.SaveChangesAsync(ct);

        services.GetRequiredService<HandledMessages>().Postings.Add(new HandledPosting(message.PostingId, tenant, filtered, rowLevel));
    }
}

/// <summary>Records whether the handler of a tenant-less event got a tenant.</summary>
public static class AnnouncementMadeHandler
{
    public static Task HandleAsync(AnnouncementMade message, IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(services);

        var hasTenant = services.GetRequiredService<ITenantContext>().HasTenant;
        services.GetRequiredService<HandledMessages>().Announcements.Add((message.AnnouncementId, hasTenant));
        return Task.CompletedTask;
    }
}

internal sealed record HandledPosting(Guid PostingId, TenantId Tenant, List<string> Filtered, List<string> RowLevel);

internal sealed record HandlerSpan(string? TraceId, string? SpanId, object? Tenant);

internal sealed class HandledMessages
{
    public ConcurrentBag<HandledPosting> Postings { get; } = [];

    public ConcurrentBag<(Guid AnnouncementId, bool HasTenant)> Announcements { get; } = [];

    public ConcurrentBag<Guid> Edits { get; } = [];

    public ConcurrentDictionary<string, int> Attempts { get; } = new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, int> Completions { get; } = new(StringComparer.Ordinal);

    /// <summary>The span each handler ran in, which Wolverine started for it: its trace, its own id, and the tenant it's tagged with.</summary>
    public ConcurrentDictionary<string, HandlerSpan> Spans { get; } = new(StringComparer.Ordinal);

    /// <summary>The origin each handler saw.</summary>
    public ConcurrentDictionary<string, HandledOrigin> Origins { get; } = new(StringComparer.Ordinal);

    /// <summary>Each attempt of <see cref="PostingExportedHandler"/>: the message object it got, and the origin it saw.</summary>
    public ConcurrentQueue<(PostingExported Message, HandledOrigin Origin)> ExportAttempts { get; } = new();

    public TaskCompletionSource ExportCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void RecordOrigin(string handler, IServiceProvider services) => Origins[handler] = HandledOrigin.Of(services);

    // The first attempt and the two quick retries get the object that was published. The first scheduled retry, 10 s later, reads the envelope
    // back from its table (ADR-0010's retry policy in MessagingRegistration).
    public Task AttemptExportAsync(PostingExported message, IServiceProvider services)
    {
        ExportAttempts.Enqueue((message, HandledOrigin.Of(services)));
        if (ExportAttempts.Count <= 3)
        {
            throw new InvalidOperationException($"{nameof(PostingExportedHandler)} fails until its message is read back from the database.");
        }

        ExportCompleted.TrySetResult();
        return Task.CompletedTask;
    }

    public void RecordTrace(string handler) =>
        Spans[handler] = new HandlerSpan(Activity.Current?.TraceId.ToString(), Activity.Current?.SpanId.ToString(), Activity.Current?.GetTagItem("tenant.id"));

    public Task RejectAsync(string handler)
    {
        Attempts.AddOrUpdate(handler, 1, (_, attempts) => attempts + 1);
        throw new UnprocessableMessageException($"{handler} can never process its message.");
    }

    public Task FailOnceThenCompleteAsync(string handler)
    {
        if (Attempts.AddOrUpdate(handler, 1, (_, attempts) => attempts + 1) == 1)
        {
            throw new InvalidOperationException($"{handler} fails its first attempt.");
        }

        Completions.AddOrUpdate(handler, 1, (_, completions) => completions + 1);
        return Task.CompletedTask;
    }
}

internal sealed class Posting : AggregateRoot, ITenantOwned
{
    public const int TextMaxLength = 20;

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public TenantId TenantId { get; init; }

    public string Text { get; set; } = "";

    public static Posting Add(string text)
    {
        var posting = new Posting { Text = text };
        posting.Raise(new PostingAdded(posting.Id));
        return posting;
    }

    public void Flag() => Raise(new PostingFlagged(Id));

    public void Edit(string text)
    {
        Text = text;
        Raise(new PostingEdited(Id));
    }

    public void Break() => Raise(new PostingBroken(Id));

    public void Archive() => Raise(new PostingArchived(Id));

    public void Export() => Raise(new PostingExported(Id));

    public void Reject() => Raise(new PostingRejected(Id));
}

internal sealed class Receipt : ITenantOwned
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public TenantId TenantId { get; init; }

    public Guid PostingId { get; init; }
}

internal sealed class Announcement : AggregateRoot
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public static Announcement Make()
    {
        var announcement = new Announcement();
        announcement.Raise(new AnnouncementMade(announcement.Id));
        return announcement;
    }
}

internal sealed class ArchiveNote : AggregateRoot
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid PostingId { get; init; }

    public static ArchiveNote Write(Guid postingId)
    {
        var note = new ArchiveNote { PostingId = postingId };
        note.Raise(new ArchiveNoted(postingId));
        return note;
    }
}

internal sealed class LedgerDbContext(DbContextOptions<LedgerDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, Schema, tenantContext)
{
    internal const string Schema = "ledger";

    public DbSet<Posting> Postings => Set<Posting>();

    public DbSet<Receipt> Receipts => Set<Receipt>();

    public DbSet<Announcement> Announcements => Set<Announcement>();

    public DbSet<ArchiveNote> ArchiveNotes => Set<ArchiveNote>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Posting>().Property(posting => posting.Text).HasMaxLength(Posting.TextMaxLength);
        modelBuilder.Entity<Announcement>().IsGlobal();
        modelBuilder.Entity<ArchiveNote>().IsGlobal();
    }
}
