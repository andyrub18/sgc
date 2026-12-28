using Sgc.Modules.Identity.Contracts;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.Users;
using Sgc.Shared.Infrastructure.Http;
using Sgc.Shared.Infrastructure.Validation;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Identity.Tests.Features;

/// <summary>The users list's cursor and statuses, and the search it shares with the lookup (Phase 1 task D6). The integration tests run them in Postgres.</summary>
public sealed class UsersTests
{
    [Theory]
    [InlineData("Marie Joseph")]
    [InlineData("Marie\tJoseph")]
    [InlineData("𝒜da")]
    public void ACursor_ReadsBack(string name)
    {
        var id = UserId.New();

        Assert.True(ListUsers.TryParseCursor(ListUsers.Cursor(id, name), out var user, out var displayName));
        Assert.Equal((id, name), (user, displayName));
    }

    [Fact]
    public void TheCursorOfTheLongestName_FitsInACursor()
    {
        // Three bytes a character in UTF-8, the most: the length PageCursor's comment gives.
        var name = new string('ⴰ', User.DisplayNameMaxLength);

        var cursor = ListUsers.Cursor(UserId.New(), name);

        Assert.Equal(848, cursor.Length);
        Assert.InRange(cursor.Length, 1, PageCursor.MaxLength);
        Assert.True(ListUsers.TryParseCursor(cursor, out _, out var displayName));
        Assert.Equal(name, displayName);
    }

    [Fact]
    public void ACursorNoListWrote_IsRefused()
    {
        var id = Guid.CreateVersion7().ToString("D");

        Assert.All(
            [
                "not a cursor",
                PageCursor.Encode(id),
                PageCursor.Encode("Marie Joseph"),
                PageCursor.Encode($"{Guid.Empty:D}Marie"),
                PageCursor.Encode($"{id}Marie\0"),
                PageCursor.Encode(id + new string('a', User.DisplayNameMaxLength + 1)),
            ],
            cursor => Assert.False(ListUsers.TryParseCursor(cursor, out _, out _), cursor));
    }

    [Fact]
    public void AStatus_IsReadAsJsonWritesIt_AndNothingElse()
    {
        foreach (var status in Enum.GetValues<UserStatus>())
        {
            Assert.True(ListUsers.TryParseStatus(status.ToString().ToLowerInvariant(), out var parsed), $"{status} has no text.");
            Assert.Equal(status, parsed);
        }

        Assert.All(["Active", "1", "", " active", null], text => Assert.False(ListUsers.TryParseStatus(text, out _), text));
    }

    [Theory]
    [InlineData(null, false, InvitationState.Unknown)]
    [InlineData(null, true, InvitationState.Sent)]
    [InlineData(0, false, InvitationState.Sending)]
    [InlineData(599, false, InvitationState.Sending)]
    [InlineData(600, false, InvitationState.NotSent)]
    [InlineData(5, true, InvitationState.Sent)]
    [InlineData(600, true, InvitationState.Sent)]
    public void AnInvitationsEmail_MayStillLeave_ForTenMinutes(int? secondsSinceTheRequest, bool sent, object state)
    {
        var now = new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero);
        DateTimeOffset? requestedAt = secondsSinceTheRequest is { } seconds ? now.AddSeconds(-seconds) : null;
        DateTimeOffset? emailSentAt = sent ? now : null;

        var invitation = PendingInvitation.Of(UserStatus.Invited, requestedAt, emailSentAt, now);

        Assert.Equal(new PendingInvitation((InvitationState)state, requestedAt, emailSentAt), invitation);
        Assert.Null(PendingInvitation.Of(UserStatus.Active, requestedAt, emailSentAt, now));
        Assert.Null(PendingInvitation.Of(UserStatus.Deactivated, requestedAt, emailSentAt, now));
    }

    [Fact]
    public void ASearchsWords_AreEachOnce_InTheOrderTyped() =>
        Assert.Equal(["Joseph", "marie", "jean-p"], UserSearch.Words("  Joseph marie\u00a0 JOSEPH  jean-p "));

    [Theory]
    [InlineData(null, null)]
    [InlineData("ma", null)]
    [InlineData(" m ", ValidationCodes.Length)]
    [InlineData("a b c d e f g h i j", null)]
    [InlineData("a b c d e f g h i j k", ValidationCodes.Length)]
    [InlineData("a A a A a A a A a A a A", null)]
    [InlineData("ma\nrie", ValidationCodes.Format)]
    public void ASearch_HasItsLength_OnOneLine_AndAtMost10Words(string? search, string? code)
    {
        var errors = new ValidationErrors();

        UserSearch.Validate(errors, "Search", search, minLength: 2);

        Assert.Equal(code, errors.Codes.GetValueOrDefault("search"));
    }
}
