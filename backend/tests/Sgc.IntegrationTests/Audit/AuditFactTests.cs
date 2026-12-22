using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sgc.IntegrationTests.Identity;
using Sgc.IntegrationTests.Persistence;
using Sgc.Modules.Audit.Contracts;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Features.AppendFact;
using Sgc.Modules.Audit.Infrastructure;
using Sgc.Modules.Identity.Contracts.Events;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Infrastructure;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Modules.Tenancy.Contracts.Events;
using Sgc.Modules.Tenancy.Infrastructure;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Messaging;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Audit;

/// <summary>
/// The audit log records the facts the modules publish (task F2b, ADR-0014, ADR-0022, ADR-0023): the Audit module's handler appends each one
/// to the hash chain of the tenant it was published in, once, with the actor's name and the request's origin. A fact it can never append
/// goes to the dead letters without retries.
/// </summary>
public sealed class AuditFactTests(RolesDatabase roles) : IClassFixture<RolesDatabase>
{
    private const string BrandingPath = "/api/v1/tenant/branding";

    private static readonly DateTimeOffset _at = new(2026, 12, 9, 15, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ABrandingChange_IsAppended_WithItsActorTheRequestsOriginAndTheBrandingBeforeAndAfter()
    {
        // The Host's spans are recorded, as OpenTelemetry records them (C7), so the request's span continues the trace the client sent.
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);

        // The Host's clock runs three days ahead, so a time read from the system clock instead of TimeProvider would show.
        var clock = new TestClock();
        clock.Advance(TimeSpan.FromDays(3));
        await using var host = await ApiHost.StartAsync(
            roles, new ApiHostOptions { RecordEvents = true, ConfigureServices = services => services.AddSingleton<TimeProvider>(clock) });
        var user = await SignInFirstTimeAsync(host, "Marie-Ange Pierre-Louis");
        await TestUser.GiveTenantAdminAsync(host.Database.Superuser, host.TenantId, user.Id, Ct);
        const string trace = "4bf92f3577b34da6a3ce929d0e0e4736";
        const string userAgent = "Mozilla/5.0 (X11; Linux x86_64) Firefox/146.0";
        var before = clock.GetUtcNow();

        await host.TrackAsync(async () =>
        {
            using var response = await host.SendAsync(
                HttpMethod.Put,
                BrandingPath,
                new TestUser(user.Id),
                new { displayName = "Banque Acme", accentColor = "#f59e0b" },
                headers: headers =>
                {
                    headers.UserAgent.ParseAdd(userAgent);
                    headers.Add("traceparent", $"00-{trace}-00f067aa0ba902b7-01");
                });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        });

        // The user's first sign-in is the chain's first entry; the change, published in the request's tenant, is the second.
        var changed = Assert.IsType<TenantBrandingChanged>(host.Events.Handled.Last().Event);
        var entries = await host.AuditEntriesAsync();
        Assert.Equal(["identity.user.signed_in", "tenancy.branding.changed"], entries.Select(entry => entry.Action));
        var entry = entries[1];
        Assert.Equal(changed.FactId, entry.Id.Value);
        Assert.Equal(host.TenantId, entry.TenantId);
        Assert.Equal(2, entry.Seq);
        Assert.Equal(Microseconds(changed.OccurredAt), entry.OccurredAt);
        Assert.InRange(entry.RecordedAt, Microseconds(before), clock.GetUtcNow());
        Assert.Equal(((UserId?)user.Id, "Marie-Ange Pierre-Louis", (UserId?)null), (entry.ActorUserId, entry.ActorDisplay, entry.OnBehalfOfUserId));
        Assert.Equal(("tenant", host.TenantId.Value.ToString("D"), "Banque Acme"), (entry.SubjectType, entry.SubjectId, entry.SubjectDisplay));
        Assert.Equal(
            """{"after":{"accentColor":"#f59e0b","displayName":"Banque Acme"},"before":{"accentColor":"#1d4ed8","displayName":"Organisation démo"}}""",
            Canonical(entry.Data));
        Assert.Equal((IPAddress.Loopback, userAgent, trace), (entry.Ip, entry.UserAgent, entry.CorrelationId));
        Assert.Equal(entries[0].Hash, entry.PrevHash);

        using var verified = await VerifyAsync(host);
        Assert.True(verified.RootElement.GetProperty("intact").GetBoolean());
        Assert.Equal(2, verified.RootElement.GetProperty("verifiedEntries").GetInt64());
    }

    [Fact]
    public async Task TheActorsName_IsTheirNameWhenTheFactIsAppended_AndTheSystemHasNone()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var user = await SignInFirstTimeAsync(host, "Ti Jan");
        var stranger = UserId.New();

        await AppendAsync(host, host.TenantId, new UserSignedOut(user.Id, _at));
        await AppendAsync(host, host.TenantId, new UserSignedOut(stranger, _at)); // no user with that id in the tenant
        await AppendAsync(host, host.TenantId, new TestFact("tests.job.ran", Data: null)); // by the system itself

        var entries = await host.AuditEntriesAsync();
        Assert.Equal<(UserId?, string?)>(
            [(user.Id, "Ti Jan"), (stranger, null), (null, null)],
            entries.Skip(1).Select(entry => (entry.ActorUserId, entry.ActorDisplay)));
        Assert.Equal("{}", Canonical(entries[^1].Data)); // no details
    }

    [Fact]
    public async Task AFactDeliveredAgain_IsAppendedOnce_WithoutAnError()
    {
        var logs = new LogRecorder();
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { ConfigureServices = services => services.AddSingleton<ILoggerProvider>(logs) });

        // At-least-once delivery (ADR-0010). The instant is finer than the microsecond Postgres keeps, as the clock's are, and still the same.
        var fact = new UserSignedOut(UserId.New(), _at.AddTicks(1_234_567));
        await AppendAsync(host, host.TenantId, fact);
        await AppendAsync(host, host.TenantId, fact);

        var entry = Assert.Single(await host.AuditEntriesAsync());
        Assert.Equal((fact.FactId, 1L), (entry.Id.Value, entry.Seq));
        Assert.DoesNotContain(logs.Entries, log => log.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task TheSameFact_DeliveredTwiceAtOnce_IsAppendedOnce()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var fact = new UserSignedOut(UserId.New(), _at);

        // A redelivery while the first delivery still runs: the lock makes the second look for the fact after the first commits.
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => AppendAsync(host, host.TenantId, fact)));

        Assert.Equal(fact.FactId, Assert.Single(await host.AuditEntriesAsync()).Id.Value);
    }

    [Fact]
    public async Task ACopyOfAnEventMadeWithWith_IsLost_AndAnErrorSaysWhy()
    {
        var logs = new LogRecorder();
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions { ConfigureServices = services => services.AddSingleton<ILoggerProvider>(logs) });
        var fact = new UserSignedOut(UserId.New(), _at);

        // The copy keeps the FactId, so the log takes it for a redelivery (backend.md: create each event with its constructor).
        await AppendAsync(host, host.TenantId, fact);
        await AppendAsync(host, host.TenantId, fact with { OccurredAt = _at.AddHours(1) });

        var entry = Assert.Single(await host.AuditEntriesAsync());
        Assert.Equal((fact.FactId, _at), (entry.Id.Value, entry.OccurredAt));
        var error = Assert.Single(logs.Entries, log => log.Level == LogLevel.Error);
        Assert.Contains(fact.FactId.ToString(), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConcurrentFacts_AreNumberedWithoutAGapOrATwin_InEachTenantsOwnChain()
    {
        await using var demo = await ApiHost.StartAsync(roles);
        await using var acme = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" });
        const int perTenant = 12;

        // Each append runs in its own scope, as each handler's delivery does, all at once and interleaved across the two tenants.
        await Task.WhenAll(Enumerable.Range(0, 2 * perTenant).Select(
            i => AppendAsync(demo, i % 2 == 0 ? demo.TenantId : acme.TenantId, new UserSignedOut(UserId.New(), _at.AddSeconds(i)))));

        ApiHost[] hosts = [demo, acme];
        foreach (var host in hosts)
        {
            Assert.Equal(Enumerable.Range(1, perTenant).Select(seq => (long)seq), (await host.AuditEntriesAsync()).Select(entry => entry.Seq));
            using var verified = await VerifyAsync(host);
            Assert.True(verified.RootElement.GetProperty("intact").GetBoolean());
        }
    }

    [Theory]
    [InlineData("published without a tenant")]
    [InlineData("about another tenant")]
    [InlineData("without an id")]
    [InlineData("with details that aren't an object")]
    [InlineData("with a number JSON can't hold")]
    [InlineData("with an action longer than its column")]
    [InlineData("with a subject id longer than its column")]
    [InlineData("with an empty actor")]
    [InlineData("whose description throws")]
    [InlineData("with two details of one name once NUL is removed")]
    public async Task AFactThatCanNeverBeAppended_IsRefused_AsUnprocessable(string which)
    {
        await using var host = await ApiHost.StartAsync(roles);
        var (tenant, fact) = which switch
        {
            "published without a tenant" => ((TenantId?)null, (IAuditFact)new UserSignedOut(UserId.New(), _at)),
            "about another tenant" => (host.TenantId, new TenantBrandingChanged(
                TenantId.New(), new TenantBranding("Organisation démo", "#1d4ed8"), new TenantBranding("Banque Acme", "#f59e0b"), UserId.New(), _at)),
            "without an id" => (host.TenantId, new UserSignedOut(UserId.New(), _at) { FactId = Guid.Empty }),
            "with details that aren't an object" => (host.TenantId, new TestFact("tests.fact.recorded", Data: "text")),
            "with a number JSON can't hold" => (host.TenantId, new TestFact("tests.fact.recorded", Data: new { Ratio = double.NaN })),
            "with an action longer than its column" => (host.TenantId, new TestFact(new string('a', AuditEntry.ActionMaxLength + 1), Data: null)),
            "with a subject id longer than its column" => (host.TenantId, new TestFact(
                "tests.fact.recorded", Data: null, new AuditSubject("document", new string('1', AuditEntry.SubjectIdMaxLength + 1)))),
            "with an empty actor" => (host.TenantId, new UserSignedOut(default, _at)), // a message read back without its user id
            "whose description throws" => (host.TenantId, new TenantBrandingChanged( // read back without "after": its subject reads After.DisplayName
                host.TenantId, new TenantBranding("Organisation démo", "#1d4ed8"), After: null!, UserId.New(), _at)),
            "with two details of one name once NUL is removed" => (host.TenantId, new TestFact(
                "tests.fact.recorded", Data: new Dictionary<string, int> { ["marie@example.test"] = 1, ["marie@example.test\0"] = 2 })),
            _ => throw new ArgumentOutOfRangeException(nameof(which), which, null),
        };

        var refused = await Assert.ThrowsAsync<UnprocessableMessageException>(() => AppendAsync(host, tenant, fact));

        // Wolverine logs the exception: it names the fact, never what an inner exception could quote from the details.
        Assert.Contains(fact.FactId.ToString(), refused.Message, StringComparison.Ordinal);
        Assert.Null(refused.InnerException);
        Assert.DoesNotContain("marie@example.test", refused.Message, StringComparison.Ordinal);
        Assert.Empty(await host.AuditEntriesAsync());
    }

    [Fact]
    public async Task NamesAndTheUserAgent_AreCutToTheirColumn_AndTheChainVerifies()
    {
        await using var host = await ApiHost.StartAsync(roles);
        var grinning = char.ConvertFromUtf32(0x1F600);

        // Without its NUL, the name's 300th code unit starts a surrogate pair, which goes whole. With the NUL, Postgres would refuse it.
        var display = "\0" + new string('a', AuditEntry.SubjectDisplayMaxLength - 1) + grinning + "tail";
        var userAgent = new string('b', AuditEntry.UserAgentMaxLength) + "c";
        await using (var scope = host.CreateScope(host.TenantId))
        {
            scope.ServiceProvider.GetRequiredService<RequestOrigin>().Set(IPAddress.Parse("203.0.113.7"), userAgent, "4bf92f3577b34da6a3ce929d0e0e4736");
            await scope.ServiceProvider.GetRequiredService<AppendAuditFact>().HandleAsync(
                new TestFact("tests.fact.recorded", Data: new { Note = "x\0y" }, new AuditSubject("document", Guid.NewGuid().ToString(), display)), Ct);
        }

        var entry = Assert.Single(await host.AuditEntriesAsync());
        Assert.Equal(new string('a', AuditEntry.SubjectDisplayMaxLength - 1), entry.SubjectDisplay);
        Assert.Equal(new string('b', AuditEntry.UserAgentMaxLength), entry.UserAgent);
        Assert.Equal("""{"note":"xy"}""", Canonical(entry.Data));
        using var verified = await VerifyAsync(host);
        Assert.True(verified.RootElement.GetProperty("intact").GetBoolean());
    }

    [Fact]
    public async Task AnAppendWhoseSaveFails_IsRetried_AndAppendedOnce()
    {
        // A passing fault at the insert: the retry runs in a new scope, with a new context that doesn't still track the failed entry.
        var failFirstSave = new FailFirstSave();
        await using var host = await ApiHost.StartAsync(roles, new ApiHostOptions
        {
            ConfigureServices = services => services.ConfigureDbContext<AuditDbContext>(options => options.AddInterceptors(failFirstSave)),
        });

        await host.TrackAsync(
            async () =>
            {
                using var response = await host.SendAsync(HttpMethod.Put, BrandingPath, TestUser.Admin(), new { displayName = "Banque Acme", accentColor = "#f59e0b" });
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            },
            expectFailures: true);

        Assert.Equal(2, failFirstSave.Saves);
        Assert.Equal(1, Assert.Single(await host.AuditEntriesAsync()).Seq);
        using var verified = await VerifyAsync(host);
        Assert.True(verified.RootElement.GetProperty("intact").GetBoolean());
    }

    [Fact]
    public async Task AFactPublishedInAnotherTenantThanTheOneItsAbout_GoesToTheDeadLetters_WithoutRetries()
    {
        // Another tenant's branding changed during a request of the demo tenant: the fact can't go into either chain (ADR-0022).
        await using var demo = await ApiHost.StartAsync(roles);
        TenantId acme;
        await using (var acmeHost = await ApiHost.StartAsync(roles, new ApiHostOptions { Database = demo.Database, TenantSlug = "acme" }))
        {
            acme = acmeHost.TenantId; // the Host adds the tenant; only the demo Host handles messages from here on
        }

        var session = await demo.TrackAsync(
            async () =>
            {
                await using var scope = demo.CreateScope(demo.TenantId);
                var tenancy = scope.ServiceProvider.GetRequiredService<TenancyDbContext>();
                var tenant = await tenancy.Tenants.SingleAsync(tenant => tenant.Id == acme, Ct);
                tenant.ChangeBranding("Banque Acme", "#f59e0b", UserId.New(), _at);
                await tenancy.SaveChangesAsync(Ct);
            },
            expectFailures: true);

        // One attempt: a retry would be refused the same way.
        Assert.Single(session.AllExceptions(), error => error is UnprocessableMessageException);
        Assert.Equal(
            [(typeof(TenantBrandingChanged).FullName, typeof(UnprocessableMessageException).FullName)],
            await PostgresFixture.QueryAsync(
                demo.Database.Superuser,
                $"SELECT message_type, exception_type FROM {MessagingRegistration.Schema}.wolverine_dead_letters",
                reader => ((string?)reader.GetString(0), (string?)reader.GetString(1)),
                Ct));
        Assert.Empty(await demo.AuditEntriesAsync());
        Assert.Empty(await demo.AuditEntriesAsync(acme));
    }

    // A user of the tenant and their first sign-in (SignedInUsers), which the audit log records too.
    private static async Task<User> SignInFirstTimeAsync(ApiHost host, string name)
    {
        var user = SignedInUsers.Create("https://keycloak.test/realms/sgc", Guid.NewGuid().ToString(), email: null, name, _at);
        await host.TrackAsync(async () =>
        {
            await using var scope = host.CreateScope(host.TenantId);
            var identity = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            identity.Users.Add(user);
            await identity.SaveChangesAsync(Ct);
        });
        return user;
    }

    // What the handler does with a delivery: append the fact in the scope of the tenant it was published in, here outside any request.
    private static async Task AppendAsync(ApiHost host, TenantId? tenant, IAuditFact fact)
    {
        await using var scope = host.CreateScope(tenant);
        await scope.ServiceProvider.GetRequiredService<AppendAuditFact>().HandleAsync(fact, Ct);
    }

    private static async Task<JsonDocument> VerifyAsync(ApiHost host)
    {
        using var response = await host.SendAsync(HttpMethod.Get, "/api/v1/audit/verify", TestUser.Admin());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    // jsonb keeps the details' values, not their spacing or key order.
    private static string Canonical(string json) => Encoding.UTF8.GetString(CanonicalJson.Canonicalize(json));

    // Postgres keeps instants to the microsecond.
    private static DateTimeOffset Microseconds(DateTimeOffset value) => value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond));

    /// <summary>Fails the first save it sees, before anything is written, as a lost connection would.</summary>
    private sealed class FailFirstSave : SaveChangesInterceptor
    {
        private int _saves;

        public int Saves => _saves;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Interlocked.Increment(ref _saves) == 1
                ? throw new DbUpdateException("A passing fault, before the entry is written.")
                : ValueTask.FromResult(result);
    }

    /// <summary>A fact as any module could publish one, with the action, details and subject a test gives it.</summary>
    private sealed record TestFact(string Action, object? Data, AuditSubject? Subject = null) : IAuditFact
    {
        public Guid FactId { get; init; } = Guid.CreateVersion7();

        public UserId? Actor => null;

        public DateTimeOffset OccurredAt => _at;
    }
}
