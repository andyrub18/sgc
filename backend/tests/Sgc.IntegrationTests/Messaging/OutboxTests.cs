using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Sgc.Shared.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Infrastructure.Persistence;
using Sgc.Shared.Infrastructure.Tenancy;
using Sgc.Shared.Kernel;
using Wolverine;
using Wolverine.Tracking;

namespace Sgc.IntegrationTests.Messaging;

/// <summary>
/// ADR-0010 against a real Postgres: saving an aggregate stores its integration events in Wolverine's outbox in the same transaction,
/// and their handlers run once the transaction commits, in the tenant the events were raised in (ADR-0005).
/// The Host runs as a role that may only read and write rows, so these tests also show that it never changes the schema.
/// </summary>
public sealed class OutboxTests(PostgresFixture postgres)
{
    private static readonly TenantId _tenantA = TenantId.New();
    private static readonly TenantId _tenantB = TenantId.New();

    // The origin of a request (ADR-0022), as the tenant resolution middleware records it.
    private static readonly HandledOrigin _origin = new("203.0.113.7", "Mozilla/5.0 (X11; Linux x86_64) Firefox/146.0", "4bf92f3577b34da6a3ce929d0e0e4736");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SavingAnAggregate_RunsTheHandlersOfItsEvents_InTheTenantTheyWereRaisedIn()
    {
        await using var ledger = await StartAsync();
        var posting = Posting.Add("a2");

        var session = await ledger.TrackAsync(() => ledger.SaveAsync(_tenantA, context => context.Postings.Add(posting)));

        Assert.Equal(posting.Id, session.Executed.SingleMessage<PostingAdded>().PostingId);
        var handled = Assert.Single(ledger.Handled.Postings);
        Assert.Equal(_tenantA, handled.Tenant);
        Assert.Equal(["a1", "a2"], handled.Filtered);
        Assert.Equal(["a1", "a2"], handled.RowLevel);
        Assert.Equal([(posting.Id, _tenantA.Value)], await ReceiptsAsync(ledger.Admin));
        Assert.Empty(((IHasIntegrationEvents)posting).IntegrationEvents);
    }

    [Fact]
    public async Task AFailedSave_StoresNoEvent_AndSavingAgainPublishesItOnce()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var posting = Posting.Add(new string('x', Posting.TextMaxLength + 1));
        context.Postings.Add(posting);

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));

        Assert.Equal(0, await InboxCountAsync(ledger.Admin));
        Assert.Single(((IHasIntegrationEvents)posting).IntegrationEvents);

        posting.Text = "a2";
        var session = await ledger.TrackAsync(() => context.SaveChangesAsync(Ct));

        Assert.Equal(posting.Id, session.Executed.SingleMessage<PostingAdded>().PostingId);
        Assert.Single(ledger.Handled.Postings);
        Assert.Equal(1, await InboxCountAsync(ledger.Admin)); // the failed save left no envelope row behind for the next save
    }

    [Fact]
    public async Task InTheCallersTransaction_HandlersWaitForTheCommit()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(Ct);
        var posting = Posting.Add("a2");
        context.Postings.Add(posting);
        await context.SaveChangesAsync(Ct);
        context.Postings.Add(Posting.Add("a3"));
        await context.SaveChangesAsync(Ct);

        Assert.Empty(ledger.Handled.Postings);
        Assert.Equal(0, await InboxCountAsync(ledger.Admin)); // stored, but not committed

        var session = await ledger.TrackAsync(() => transaction.CommitAsync(Ct));

        Assert.Equal(2, session.Executed.MessagesOf<PostingAdded>().Count());
        Assert.Equal(2, ledger.Handled.Postings.Count);
    }

    [Fact]
    public async Task ARolledBackTransaction_PublishesNothing_EvenWhenTheContextCommitsLater()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var later = Posting.Add("a3");

        var session = await ledger.TrackAsync(async () =>
        {
            await using (var transaction = await context.Database.BeginTransactionAsync(Ct))
            {
                context.Postings.Add(Posting.Add("a2"));
                await context.SaveChangesAsync(Ct);
                await transaction.RollbackAsync(Ct);
            }

            await using (var transaction = await context.Database.BeginTransactionAsync(Ct))
            {
                context.Postings.Add(later);
                await context.SaveChangesAsync(Ct);
                await transaction.CommitAsync(Ct);
            }
        });

        Assert.Equal(later.Id, session.Executed.SingleMessage<PostingAdded>().PostingId);
        Assert.Equal(1, await InboxCountAsync(ledger.Admin));
    }

    [Fact]
    public async Task ATransactionDisposedWithoutACommit_PublishesNothing_EvenWhenTheContextCommitsLater()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var abandoned = Posting.Add("a2");

        await using (var transaction = await context.Database.BeginTransactionAsync(Ct))
        {
            context.Postings.Add(abandoned);
            await context.SaveChangesAsync(Ct);
        } // as when an exception leaves the block: Postgres rolls the transaction back

        context.Entry(abandoned).State = EntityState.Detached;
        await ledger.TrackAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(Ct);
            context.Receipts.Add(new Receipt { PostingId = Guid.NewGuid() });
            await context.SaveChangesAsync(Ct);
            await transaction.CommitAsync(Ct);
        });

        Assert.Empty(ledger.Handled.Postings);
        Assert.Equal(0, await InboxCountAsync(ledger.Admin));
    }

    [Fact]
    public async Task ASynchronousCommit_WithEventsWaiting_IsRefusedBeforeItCommits()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(Ct);
        context.Postings.Add(Posting.Add("a2"));
        await context.SaveChangesAsync(Ct);

        var refused = Assert.Throws<InvalidOperationException>(() => transaction.Commit());

        Assert.Contains("CommitAsync", refused.Message, StringComparison.Ordinal);
        await transaction.RollbackAsync(Ct);
        Assert.Equal(["a1"], await TextsAsync(ledger.Admin, _tenantA)); // nothing committed, so a retry can't do the work twice
    }

    [Fact]
    public async Task AConcurrencyConflict_StoresNoEvent_AndALaterSaveOfSomethingElsePublishesNothing()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var posting = await ConflictingEditAsync(ledger, context);

        context.Entry(posting).State = EntityState.Detached; // the edit is abandoned
        context.Receipts.Add(new Receipt { PostingId = Guid.NewGuid() });
        await ledger.TrackAsync(() => context.SaveChangesAsync(Ct));

        Assert.Empty(ledger.Handled.Edits);
        Assert.Equal(0, await InboxCountAsync(ledger.Admin));
    }

    [Fact]
    public async Task AConcurrencyConflict_ThenSavingAgain_PublishesTheEventOnce()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var posting = await ConflictingEditAsync(ledger, context);
        await PostgresFixture.ExecuteAsync(
            ledger.Admin, $"INSERT INTO ledger.postings (id, tenant_id, text) VALUES ('{posting.Id}', '{_tenantA}', 'a2')", Ct);

        await ledger.TrackAsync(() => context.SaveChangesAsync(Ct));

        Assert.Equal([posting.Id], ledger.Handled.Edits);
        Assert.Equal(1, await InboxCountAsync(ledger.Admin));
    }

    [Fact]
    public async Task AnEventThatCantBeStored_FailsTheSave_AndLeavesNothingForALaterSave()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(_tenantA);
        var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        var posting = Posting.Add("a2"); // its first event is stored before the second one fails
        posting.Break();
        context.Postings.Add(posting);

        await Assert.ThrowsAnyAsync<Exception>(() => context.SaveChangesAsync(Ct));

        context.Entry(posting).State = EntityState.Detached;
        context.Receipts.Add(new Receipt { PostingId = Guid.NewGuid() });
        await ledger.TrackAsync(() => context.SaveChangesAsync(Ct));

        Assert.Empty(ledger.Handled.Postings);
        Assert.Equal(0, await InboxCountAsync(ledger.Admin));
        Assert.Equal(["a1"], await TextsAsync(ledger.Admin, _tenantA));
    }

    [Fact]
    public async Task AMessageWhoseTenantIsntATenantId_GoesStraightToTheDeadLetters()
    {
        await using var ledger = await StartAsync();
        await using var scope = ledger.Scope(tenant: null);
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();

        await ledger.TrackAsync(
            () => bus.PublishAsync(new PostingAdded(Guid.NewGuid()), new DeliveryOptions { TenantId = "demo" }).AsTask(),
            expectFailures: true);

        Assert.Empty(ledger.Handled.Postings);
        Assert.Equal(1, await DeadLetterCountAsync(ledger.Admin)); // no retries: they couldn't succeed
    }

    [Fact]
    public async Task AnUnprocessableMessage_GoesToTheDeadLetters_AfterOneAttempt()
    {
        await using var ledger = await StartAsync();
        var posting = Posting.Add("a2");
        posting.Reject();

        await ledger.TrackAsync(() => ledger.SaveAsync(_tenantA, context => context.Postings.Add(posting)), expectFailures: true);

        // UnprocessableMessageException says that every attempt would fail the same way, such as an audit fact about another tenant (F2b).
        Assert.Equal(1, ledger.Handled.Attempts[nameof(PostingRejectedHandler)]);
        Assert.Equal(1, await DeadLetterCountAsync(ledger.Admin));
    }

    [Fact]
    public async Task EachHandlerOfAnEvent_IsRetriedAlone()
    {
        await using var ledger = await StartAsync();
        var posting = Posting.Add("a2");
        posting.Flag();

        await ledger.TrackAsync(() => ledger.SaveAsync(_tenantA, context => context.Postings.Add(posting)), expectFailures: true);

        // In one shared chain, the retry after the second handler's failure would run the first handler again.
        Assert.Equal(1, ledger.Handled.Completions[nameof(PostingFlaggedAuditHandler)]);
        Assert.Equal(1, ledger.Handled.Completions[nameof(PostingFlaggedNoticeHandler)]);
    }

    [Fact]
    public async Task AnEventSavedWithoutATenant_IsHandledWithoutATenant()
    {
        await using var ledger = await StartAsync();
        var announcement = Announcement.Make();

        await ledger.TrackAsync(() => ledger.SaveAsync(tenant: null, context => context.Announcements.Add(announcement)));

        Assert.Equal([(announcement.Id, false)], ledger.Handled.Announcements);
    }

    // Task C7: one trace from the request to the last handler, through an event that a handler raised.
    [Fact]
    public async Task AnEventRaisedByAHandler_ContinuesTheTraceOfTheRequestThatStartedTheChain()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Wolverine" or nameof(OutboxTests),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource(nameof(OutboxTests));
        await using var ledger = await StartAsync();
        string? trace = null;

        var session = await ledger.TrackAsync(async () =>
        {
            using var request = source.StartActivity("request");
            trace = request!.TraceId.ToString();
            await ledger.SaveAsync(_tenantA, context => context.Postings.Single(posting => posting.Text == "a1").Archive());
        });

        // Each handler runs in the request's trace: Wolverine takes the parent span and the correlation id from the current activity.
        var archived = ledger.Handled.Spans[nameof(PostingArchivedHandler)];
        var noted = ledger.Handled.Spans[nameof(ArchiveNotedHandler)];
        Assert.Equal((trace, trace), (archived.TraceId, noted.TraceId));
        var envelopes = Envelopes(session);
        Assert.Equal(2, envelopes.Count);
        Assert.All(envelopes, envelope => Assert.Equal(trace, envelope.CorrelationId));

        // The second event's parent is the span of the handler that raised it.
        Assert.StartsWith($"00-{trace}-{archived.SpanId}-", envelopes.Single(envelope => envelope.Message is ArchiveNoted).ParentId, StringComparison.Ordinal);

        // Both handler spans carry the tenant, which their logs copy (C7).
        Assert.Equal((_tenantA.ToString(), _tenantA.ToString()), (archived.Tenant, noted.Tenant));
    }

    // ADR-0022: no span is recorded here, so the chain keeps the request's correlation id because the outbox writes it from the origin.
    [Fact]
    public async Task AnEventSavedDuringARequest_ReachesItsHandlerWithTheRequestsOrigin_AndSoDoesTheEventItsHandlerRaises()
    {
        await using var ledger = await StartAsync();

        var session = await ledger.TrackAsync(
            () => ledger.SaveAsync(_tenantA, context => context.Postings.Single(posting => posting.Text == "a1").Archive(), _origin));

        Assert.Equal(_origin, ledger.Handled.Origins[nameof(PostingArchivedHandler)]);
        Assert.Equal(_origin, ledger.Handled.Origins[nameof(ArchiveNotedHandler)]);

        // Both envelopes carry it: the IP address and user agent as headers, the trace id as the correlation id.
        var envelopes = Envelopes(session);
        Assert.Equal(2, envelopes.Count);
        Assert.All(envelopes, envelope => Assert.Equal(
            _origin,
            new HandledOrigin(
                envelope.Headers[MessageOriginMiddleware.IpAddressHeader], envelope.Headers[MessageOriginMiddleware.UserAgentHeader], envelope.CorrelationId)));
    }

    [Fact]
    public async Task AnEventSavedOutsideARequest_ReachesItsHandlerWithoutAnOrigin_EvenAfterOneSavedWithAnOrigin()
    {
        await using var ledger = await StartAsync();
        await ledger.TrackAsync(() => ledger.SaveAsync(_tenantA, context => context.Postings.Single(posting => posting.Text == "a1").Archive(), _origin));
        Assert.Equal(_origin, ledger.Handled.Origins[nameof(PostingArchivedHandler)]);

        // Each save reads the origin of its own scope: the earlier one's never reaches this envelope.
        var session = await ledger.TrackAsync(() => ledger.SaveAsync(_tenantA, context => context.Postings.Single(posting => posting.Text == "a1").Archive()));

        var handled = ledger.Handled.Origins[nameof(PostingArchivedHandler)];
        Assert.Equal((null, null), (handled.IpAddress, handled.UserAgent));
        var envelope = Envelopes(session).Single(envelope => envelope.Message is PostingArchived);
        Assert.DoesNotContain(envelope.Headers.Keys, key => key.StartsWith("sgc-", StringComparison.Ordinal));

        // The correlation id is the one Wolverine wrote: the trace id of the code that saved, or one it made up when no span is recorded.
        Assert.NotNull(handled.CorrelationId);
        Assert.NotEqual(_origin.CorrelationId, handled.CorrelationId);
        Assert.Equal(envelope.CorrelationId, handled.CorrelationId);
    }

    // Wolverine stores the headers and the correlation id with the envelope, so a retry from its row, or a replayed dead letter, keeps the origin.
    [Fact]
    public async Task AMessageReadBackFromTheDatabase_KeepsTheRequestsOrigin()
    {
        await using var ledger = await StartAsync();
        PostingExported? published = null;

        await ledger.SaveAsync(
            _tenantA,
            context =>
            {
                var posting = context.Postings.Single(candidate => candidate.Text == "a1");
                posting.Export();
                published = (PostingExported)((IHasIntegrationEvents)posting).IntegrationEvents.Single();
            },
            _origin);
        await ledger.Handled.ExportCompleted.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        var attempts = ledger.Handled.ExportAttempts.ToList();
        Assert.Equal(4, attempts.Count);
        Assert.Same(published, attempts[0].Message); // the first delivery hands over the published object
        Assert.NotSame(published, attempts[^1].Message); // the scheduled retry read it back from the envelope's row
        Assert.Equal(published, attempts[^1].Message);
        Assert.All(attempts, attempt => Assert.Equal(_origin, attempt.Origin));
    }

    [Fact]
    public async Task TheHost_DoesNotCreateTheMessageStorage_AndRefusesToStartWithoutIt()
    {
        var admin = await postgres.CreateDatabaseAsync(Ct);

        // As the superuser, which could create the schema: the Host still doesn't.
        await Assert.ThrowsAnyAsync<Exception>(() => StartHostAsync(admin));

        Assert.Empty(await PostgresFixture.QueryAsync(
            admin, $"SELECT nspname FROM pg_namespace WHERE nspname = '{MessagingRegistration.Schema}'", reader => reader.GetString(0), Ct));
    }

    [Fact]
    public async Task CreateMessageStorage_CreatesWolverinesTables_AndRunningItAgainChangesNothing()
    {
        var admin = await postgres.CreateDatabaseAsync(Ct);

        await CreateMessageStorageAsync(admin);
        var tables = await MessageStorageTablesAsync(admin);
        await CreateMessageStorageAsync(admin);

        Assert.Contains("wolverine_incoming_envelopes", tables);
        Assert.Contains("wolverine_outgoing_envelopes", tables);
        Assert.Contains("wolverine_dead_letters", tables);
        Assert.Equal(tables, await MessageStorageTablesAsync(admin));
    }

    // A database prepared as the migration service will: Wolverine's tables and the module's tables, created by the owner,
    // readable and writable by the app role. One posting per tenant is already there. The Host runs as the app role.
    private async Task<Ledger> StartAsync()
    {
        var admin = await postgres.CreateDatabaseAsync(Ct);
        await CreateMessageStorageAsync(admin);
        await using (var context = LedgerAsOwner(admin))
        {
            // Not EnsureCreated, which does nothing once Wolverine's tables exist. The module's DDL leaves Wolverine's tables out.
            await PostgresFixture.ExecuteAsync(admin, context.Database.GenerateCreateScript(), Ct);
        }

        var migration = new MigrationBuilder("Npgsql.EntityFrameworkCore.PostgreSQL");
        migration.EnableTenantRls(LedgerDbContext.Schema, "postings");
        migration.EnableTenantRls(LedgerDbContext.Schema, "receipts");
        var enableRls = string.Join(Environment.NewLine, migration.Operations.Cast<SqlOperation>().Select(operation => operation.Sql));
        var app = PostgresFixture.AppRole;
        await PostgresFixture.ExecuteAsync(
            admin,
            $"""
            {enableRls}
            GRANT USAGE ON SCHEMA ledger, {MessagingRegistration.Schema} TO {app};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA ledger, {MessagingRegistration.Schema} TO {app};
            GRANT USAGE ON ALL SEQUENCES IN SCHEMA {MessagingRegistration.Schema} TO {app};
            INSERT INTO ledger.postings (id, tenant_id, text) VALUES
                ('{Guid.CreateVersion7()}', '{_tenantA}', 'a1'),
                ('{Guid.CreateVersion7()}', '{_tenantB}', 'b1');
            """,
            Ct);

        return new Ledger(admin, await StartHostAsync(postgres.AsAppRole(admin)));
    }

    private static async Task<IHost> StartHostAsync(string connectionString)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection([new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString)]);
        builder.Services
            .AddSharedInfrastructure()
            .AddModuleDbContext<LedgerDbContext>(builder.Configuration, LedgerDbContext.Schema)
            .AddMessaging()
            .AddMessageHandlers(typeof(OutboxTests).Assembly)
            .AddSingleton<HandledMessages>();

        var host = builder.Build();
        try
        {
            await host.StartAsync(Ct);
            return host;
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    private static Task CreateMessageStorageAsync(string connectionString) =>
        MessagingRegistration.CreateMessageStorageAsync(
            new ConfigurationBuilder()
                .AddInMemoryCollection([new($"ConnectionStrings:{ModuleDbContextRegistration.ConnectionStringName}", connectionString)])
                .Build(),
            NullLoggerFactory.Instance,
            Ct);

    private static LedgerDbContext LedgerAsOwner(string connectionString) =>
        new(new DbContextOptionsBuilder<LedgerDbContext>().UseModulePostgres(connectionString, LedgerDbContext.Schema).Options, new TenantContext());

    // Loads the posting a1 into the context, deletes its row behind the context's back, and edits it: saving fails with a conflict.
    private static async Task<Posting> ConflictingEditAsync(Ledger ledger, LedgerDbContext context)
    {
        var posting = await context.Postings.SingleAsync(candidate => candidate.Text == "a1", Ct);
        await PostgresFixture.ExecuteAsync(ledger.Admin, $"DELETE FROM ledger.postings WHERE id = '{posting.Id}'", Ct);
        posting.Edit("a2");

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync(Ct));

        Assert.Equal(0, await InboxCountAsync(ledger.Admin));
        Assert.Single(((IHasIntegrationEvents)posting).IntegrationEvents);
        return posting;
    }

    // Each envelope of the session once, as it was sent.
    private static List<Envelope> Envelopes(ITrackedSession session) =>
        session.AllRecordsInOrder().Select(record => record.Envelope).OfType<Envelope>().DistinctBy(envelope => envelope.Id).ToList();

    private static async Task<int> InboxCountAsync(string admin) =>
        (int)(await PostgresFixture.QueryAsync(
            admin, $"SELECT count(*) FROM {MessagingRegistration.Schema}.wolverine_incoming_envelopes", reader => reader.GetInt64(0), Ct)).Single();

    private static async Task<int> DeadLetterCountAsync(string admin) =>
        (int)(await PostgresFixture.QueryAsync(
            admin, $"SELECT count(*) FROM {MessagingRegistration.Schema}.wolverine_dead_letters", reader => reader.GetInt64(0), Ct)).Single();

    private static Task<List<string>> TextsAsync(string admin, TenantId tenant) =>
        PostgresFixture.QueryAsync(admin, $"SELECT text FROM ledger.postings WHERE tenant_id = '{tenant}' ORDER BY text", reader => reader.GetString(0), Ct);

    private static Task<List<(Guid PostingId, Guid TenantId)>> ReceiptsAsync(string admin) =>
        PostgresFixture.QueryAsync(admin, "SELECT posting_id, tenant_id FROM ledger.receipts", reader => (reader.GetGuid(0), reader.GetGuid(1)), Ct);

    private static Task<List<string>> MessageStorageTablesAsync(string admin) =>
        PostgresFixture.QueryAsync(
            admin,
            $"SELECT tablename FROM pg_tables WHERE schemaname = '{MessagingRegistration.Schema}' ORDER BY tablename",
            reader => reader.GetString(0),
            Ct);

    private sealed class Ledger(string admin, IHost host) : IAsyncDisposable
    {
        public string Admin { get; } = admin;

        public HandledMessages Handled { get; } = host.Services.GetRequiredService<HandledMessages>();

        /// <summary>A scope with the tenant and the origin set, as the tenant resolution middleware sets them for a request.</summary>
        public AsyncServiceScope Scope(TenantId? tenant, HandledOrigin? origin = null)
        {
            var scope = host.Services.CreateAsyncScope();
            if (tenant is { } tenantId)
            {
                scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenantId);
            }

            if (origin is not null)
            {
                scope.ServiceProvider.GetRequiredService<RequestOrigin>()
                    .Set(origin.IpAddress is null ? null : IPAddress.Parse(origin.IpAddress), origin.UserAgent, origin.CorrelationId);
            }

            return scope;
        }

        public async Task SaveAsync(TenantId? tenant, Action<LedgerDbContext> change, HandledOrigin? origin = null)
        {
            await using var scope = Scope(tenant, origin);
            var context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
            change(context);
            await context.SaveChangesAsync(Ct);
        }

        /// <summary>
        /// Runs <paramref name="action"/>, then waits until every message it led to has been handled. Fails on a handler's exception
        /// unless <paramref name="expectFailures"/>.
        /// </summary>
        public Task<ITrackedSession> TrackAsync(Func<Task> action, bool expectFailures = false)
        {
            var tracking = host.TrackActivity(TimeSpan.FromSeconds(30));
            return (expectFailures ? tracking.DoNotAssertOnExceptionsDetected() : tracking).ExecuteAndWaitAsync(_ => action());
        }

        public async ValueTask DisposeAsync()
        {
            await host.StopAsync(CancellationToken.None);
            host.Dispose();
        }
    }
}
