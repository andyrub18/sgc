using System.Text;
using Sgc.Modules.Identity.Domain;
using Sgc.Modules.Identity.Features.Invitations;
using Sgc.Modules.Tenancy.Contracts;
using Sgc.Shared.Infrastructure.Csv;
using Sgc.Shared.Infrastructure.Validation;

namespace Sgc.Modules.Identity.Tests.Features;

/// <summary>Whom a people file invites, and its errors by line and column (Phase 1 task D7). The endpoint is in the integration tests.</summary>
public sealed class PeopleFileTests
{
    [Fact]
    public void Read_InvitesEachPerson_WithTheirCellsTrimmed_AndTheLanguageWhateverItsCase()
    {
        var file = Read(
            """
             ada@demo.test , Ada , Lovelace , EN
            Jean.Pierre@demo.test,Jean,Pierre,
            """);

        Assert.Empty(file.Errors);
        Assert.Equal(
            [
                new PersonToInvite(2, new Invitation("ada@demo.test", "Ada", "Lovelace", "en")),
                new PersonToInvite(3, new Invitation("Jean.Pierre@demo.test", "Jean", "Pierre", null)), // the tenant's default language
            ],
            file.ToInvite);
        Assert.Equal(0, file.AlreadyUsers);
    }

    [Fact]
    public void Read_ReadsAUserOnce_AndNeitherTheirNamesNorTheirLanguage()
    {
        var file = Read(
            """
            MARIE@demo.test,,,
            marie@demo.test,<Marie>,Joseph,de
            ada@demo.test,Ada,Lovelace,fr
            """,
            users: "marie@demo.test");

        Assert.Empty(file.Errors);
        Assert.Equal(1, file.AlreadyUsers);
        Assert.Equal("ada@demo.test", Assert.Single(file.ToInvite).Invitation.Email);
    }

    [Fact]
    public void Read_InvitesAPersonOnSeveralLinesOnce_FromTheirFirstLine_WhenTheOthersSayTheSameOrNothing()
    {
        var file = Read(
            """
            ada@demo.test,Ada,Lovelace,en
            jean@demo.test,Jean,Pierre,fr
            ADA@Demo.test,Ada,Lovelace,EN
            ada@demo.test,,,
            """);

        Assert.Empty(file.Errors);
        Assert.Equal(
            [
                new PersonToInvite(2, new Invitation("ada@demo.test", "Ada", "Lovelace", "en")),
                new PersonToInvite(3, new Invitation("jean@demo.test", "Jean", "Pierre", "fr")),
            ],
            file.ToInvite);
    }

    [Fact]
    public void Read_RefusesALaterLineThatSaysSomethingElse_AndTheirInvitation()
    {
        var file = Read(
            """
            ada@demo.test,Ada,Lovelace,
            ada@demo.test,ada,King,en
            jean@demo.test,Jean,Pierre,fr
            """);

        Assert.Equal(
            [
                new InvitationImportError(3, "first_name", IdentityErrors.InvitationConflictingLine),
                new InvitationImportError(3, "last_name", IdentityErrors.InvitationConflictingLine),
                new InvitationImportError(3, "language", IdentityErrors.InvitationConflictingLine),
            ],
            file.Errors);
        Assert.Equal("jean@demo.test", Assert.Single(file.ToInvite).Invitation.Email);
    }

    [Fact]
    public void Read_ReportsALaterLinesLanguage_AsTheFirstLinesWouldBe()
    {
        var file = Read(
            """
            ada@demo.test,Ada,Lovelace,fr
            ada@demo.test,,,de
            ada@demo.test,,,ht
            """);

        Assert.Equal(
            [
                new InvitationImportError(3, "language", IdentityErrors.InvitationLanguageNotSupported),
                new InvitationImportError(4, "language", IdentityErrors.InvitationLanguageNotEnabled.Code),
            ],
            file.Errors);
    }

    [Theory]
    [InlineData(",Ada,Lovelace,", "email", ValidationCodes.Required)]
    [InlineData("ada,Ada,Lovelace,", "email", ValidationCodes.Format)]
    [InlineData("adé@demo.test,Ada,Lovelace,", "email", ValidationCodes.Format)]
    [InlineData("ada@demo.test,,Lovelace,", "first_name", ValidationCodes.Required)]
    [InlineData("ada@demo.test,Ada, ,", "last_name", ValidationCodes.Required)]
    [InlineData("ada@demo.test,Ada <A>,Lovelace,", "first_name", ValidationCodes.Format)]
    [InlineData("ada@demo.test,Ada,Lovelace,de", "language", "identity.invitation.language_not_supported")]
    [InlineData("ada@demo.test,Ada,Lovelace,ht", "language", "identity.invitation.language_not_enabled")]
    public void Read_RefusesWhatAnInvitationByHandRefuses_WithTheLineAndTheColumn(string line, string column, string code)
    {
        var file = Read(line);

        Assert.Equal([new InvitationImportError(2, column, code)], file.Errors);
        Assert.Empty(file.ToInvite);
    }

    [Fact]
    public void Read_ReportsEveryErrorOfALine_InTheOrderOfTheColumns()
    {
        var file = Read(
            $"""
            ,,,de
            {new string('a', 256)},{new string('A', 101)},,
            """);

        Assert.Equal(
            [
                new InvitationImportError(2, "email", ValidationCodes.Required),
                new InvitationImportError(2, "first_name", ValidationCodes.Required),
                new InvitationImportError(2, "last_name", ValidationCodes.Required),
                new InvitationImportError(2, "language", IdentityErrors.InvitationLanguageNotSupported),
                new InvitationImportError(3, "email", ValidationCodes.Length),
                new InvitationImportError(3, "first_name", ValidationCodes.Length),
                new InvitationImportError(3, "last_name", ValidationCodes.Required),
            ],
            file.Errors);
    }

    [Fact]
    public void Read_ReportsAMissingNameOnTheFirstLineOnly()
    {
        var file = Read(
            """
            ada@demo.test,,Lovelace,
            ada@demo.test,Ada,Lovelace,
            """);

        Assert.Equal([new InvitationImportError(2, "first_name", ValidationCodes.Required)], file.Errors);
        Assert.Empty(file.ToInvite);
    }

    [Fact]
    public void Addresses_AreTheValidOnes_EachOnce()
    {
        var rows = Rows(
            """
             ada@demo.test ,,,
            ADA@demo.test,,,
            ada,,,
            ,,,
            jean@demo.test,,,
            """);

        Assert.Equal(["ada@demo.test", "jean@demo.test"], PeopleFile.Addresses(rows));
    }

    // A tenant that enables French, its default, and English.
    private static PeopleFile Read(string lines, params string[] users) =>
        PeopleFile.Read(Rows(lines), email => users.Contains(email, StringComparer.OrdinalIgnoreCase), new TenantLocales("fr", ["fr", "en"]));

    private static IReadOnlyList<CsvRow> Rows(string lines)
    {
        var read = CsvReader.Read(Encoding.UTF8.GetBytes($"email,first_name,last_name,language\n{lines}"), PeopleFile.Columns.ToArray(), CsvUpload.MaxRows);
        Assert.Empty(read.Errors);
        return read.Rows;
    }
}
