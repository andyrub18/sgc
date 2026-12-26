using System.Collections.Concurrent;
using Sgc.Modules.Identity.Infrastructure.IdentityProvider;
using Sgc.Shared.Kernel;

namespace Sgc.IntegrationTests.Identity;

/// <summary>
/// The identity provider's admin port in memory, for <see cref="ApiHost"/>: it keeps the accounts it has by address, whatever the case,
/// as Keycloak does, records each call, and fails the calls a test asks it to fail.
/// Keycloak's adapter is tested against Keycloak itself (<c>IdentityProviderAdminTests</c>, <c>InvitationFlowTests</c>).
/// </summary>
internal sealed class FakeIdentityProvider : IIdentityProviderAdmin
{
    private readonly Dictionary<string, string> _accounts = new(EmailAddress.Comparer);
    private readonly Lock _lock = new();
    private TaskCompletionSource? _gathered;
    private int _gathering;

    /// <summary>Each user that <see cref="CreateOrFindUserAsync"/> was asked for, in order, failed calls included.</summary>
    public ConcurrentQueue<NewProviderUser> CreateCalls { get; } = [];

    /// <summary>Each set-up email that <see cref="SendSetUpEmailAsync"/> was asked for, in order, failed calls included.</summary>
    public ConcurrentQueue<(string Subject, TimeSpan Lifespan)> SendCalls { get; } = [];

    /// <summary>The error of the next calls of <see cref="CreateOrFindUserAsync"/>, or <see langword="null"/> for them to succeed.</summary>
    public Func<NewProviderUser, Error?> CreateError { get; set; } = _ => null;

    /// <summary>The error of the next calls of <see cref="SendSetUpEmailAsync"/>, or <see langword="null"/> for them to succeed.</summary>
    public Func<string, Error?> SendError { get; set; } = _ => null;

    /// <summary>What happens elsewhere during a call of <see cref="SendSetUpEmailAsync"/>, before it answers.</summary>
    public Func<Task> WhenSending { get; set; } = () => Task.CompletedTask;

    /// <summary>Each account that <see cref="SetEnabledAsync"/> was asked to enable or disable, in order, failed calls included.</summary>
    public ConcurrentQueue<(string Subject, bool Enabled)> SetEnabledCalls { get; } = [];

    /// <summary>The error of the next calls of <see cref="SetEnabledAsync"/>, or <see langword="null"/> for them to succeed.</summary>
    public Func<string, Error?> SetEnabledError { get; set; } = _ => null;

    /// <summary>What happens elsewhere during a call of <see cref="SetEnabledAsync"/>, before it answers.</summary>
    public Func<bool, Task> WhenSettingEnabled { get; set; } = _ => Task.CompletedTask;

    /// <summary>Each subject whose sessions <see cref="EndSessionsAsync"/> was asked to end, in order, failed calls included.</summary>
    public ConcurrentQueue<string> EndSessionsCalls { get; } = [];

    /// <summary>The error of the next calls of <see cref="EndSessionsAsync"/>, or <see langword="null"/> for them to succeed.</summary>
    public Func<string, Error?> EndSessionsError { get; set; } = _ => null;

    /// <summary>Adds an account with <paramref name="email"/>, as an invitation that failed halfway leaves one, and returns its subject.</summary>
    public string AddAccount(string email) => Account(email).Subject;

    /// <summary>Gives the account with <paramref name="email"/> another address, as an operator may at the provider.</summary>
    public void ChangeAddress(string email, string newEmail)
    {
        lock (_lock)
        {
            Assert.True(_accounts.Remove(email, out var subject));
            Assert.True(_accounts.TryAdd(newEmail, subject));
        }
    }

    /// <summary>
    /// Makes the next <paramref name="callers"/> calls of <see cref="CreateOrFindUserAsync"/> wait for each other before they answer, so that
    /// as many requests reach the next step together.
    /// </summary>
    public void GatherCreateCalls(int callers)
    {
        _gathering = callers;
        _gathered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public async Task<Result<ProviderUser>> CreateOrFindUserAsync(NewProviderUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        CreateCalls.Enqueue(user);
        if (_gathered is { } gathered)
        {
            if (Interlocked.Decrement(ref _gathering) == 0)
            {
                gathered.SetResult();
            }

            await gathered.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }

        if (CreateError(user) is { } error)
        {
            return error;
        }

        return Account(user.Email);
    }

    public async Task<Result> SendSetUpEmailAsync(string subject, TimeSpan lifespan, CancellationToken ct)
    {
        SendCalls.Enqueue((subject, lifespan));
        await WhenSending();
        return SendError(subject) is { } error ? Result.Failure(error) : Result.Success();
    }

    public async Task<Result> SetEnabledAsync(string subject, bool enabled, CancellationToken ct)
    {
        SetEnabledCalls.Enqueue((subject, enabled));
        await WhenSettingEnabled(enabled);
        return SetEnabledError(subject) is { } error ? Result.Failure(error) : Result.Success();
    }

    public Task<Result> EndSessionsAsync(string subject, CancellationToken ct)
    {
        EndSessionsCalls.Enqueue(subject);
        return Task.FromResult(EndSessionsError(subject) is { } error ? Result.Failure(error) : Result.Success());
    }

    // The account with this address, which the call creates if there's none.
    private ProviderUser Account(string email)
    {
        lock (_lock)
        {
            if (_accounts.TryGetValue(email, out var subject))
            {
                return new ProviderUser(subject, Created: false);
            }

            subject = Guid.NewGuid().ToString();
            _accounts.Add(email, subject);
            return new ProviderUser(subject, Created: true);
        }
    }
}
