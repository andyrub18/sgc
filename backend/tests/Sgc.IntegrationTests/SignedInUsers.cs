using Sgc.Modules.Identity.Domain;

namespace Sgc.IntegrationTests;

/// <summary>Users a test saves itself, as they are after the identity provider signed them in.</summary>
internal static class SignedInUsers
{
    /// <summary>
    /// A user the provider signed in once, at <paramref name="at"/>: created active, as a development account is (Phase 1 task D1), since a sign-in
    /// never creates one (D4). Saving them publishes their <c>UserSignedIn</c>, a first sign-in, as the sign-in itself does, which the audit log records.
    /// </summary>
    public static User Create(string issuer, string subject, string? email, string? name, DateTimeOffset at)
    {
        var user = User.CreateActive(issuer, subject, email: null, name: null);
        Assert.True(user.SignIn(email, name, at).IsSuccess);
        return user;
    }
}
