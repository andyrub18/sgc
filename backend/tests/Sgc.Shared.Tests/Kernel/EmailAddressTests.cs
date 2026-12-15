using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Kernel;

/// <summary>The shape of an email address (Phase 1 task B8), which the import's people file and the invitations check alike.</summary>
public sealed class EmailAddressTests
{
    [Theory]
    [InlineData("marie.joseph@demo.test")]
    [InlineData("Marie.Joseph@Demo.Test")]
    [InlineData("j+rh@banque.ht")]
    [InlineData("a@b.c")]
    [InlineData("o'neil@mail.example.org")]
    [InlineData("rosé@exemple.fr")]
    public void IsValid_ForTheShapeOfAnAddress(string address)
    {
        Assert.True(EmailAddress.IsValid(address));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("marie")]
    [InlineData("@demo.test")]
    [InlineData("marie@")]
    [InlineData("marie@demo")]
    [InlineData("marie@@demo.test")]
    [InlineData("marie@joseph@demo.test")]
    [InlineData("marie@demo..test")]
    [InlineData("marie@.demo.test")]
    [InlineData("marie@demo.test.")]
    [InlineData(" marie@demo.test")]
    [InlineData("marie joseph@demo.test")]
    [InlineData("Marie Joseph <marie@demo.test>")]
    [InlineData("marie@demo.test\n")]
    [InlineData("marie\u0000@demo.test")]
    public void IsInvalid_OtherwiseOrWithASpaceOrAControlCharacter(string? address)
    {
        Assert.False(EmailAddress.IsValid(address));
    }

    [Theory]
    [InlineData("Marie.Joseph@Demo.TEST", "marie.joseph@demo.test")]
    [InlineData("marie.joseph@demo.test", "marie.joseph@demo.test")]
    [InlineData("Émile.ROSÉ@Exemple.fr", "Émile.rosÉ@exemple.fr")]
    [InlineData("", "")]
    public void Fold_LowersTheAsciiLettersOnly_AsPostgresLowerDoesUnderTheCCollation(string address, string folded)
    {
        Assert.Equal(folded, EmailAddress.Fold(address));
    }

    [Fact]
    public void Comparer_IsTheSameAddressWhateverTheCaseOfItsAsciiLetters_AndOtherLettersAsTheyAre()
    {
        var comparer = EmailAddress.Comparer;

        Assert.True(comparer.Equals("Marie.Joseph@Demo.TEST", "marie.joseph@demo.test"));
        Assert.Equal(comparer.GetHashCode("Marie.Joseph@Demo.TEST"), comparer.GetHashCode("marie.joseph@demo.test"));
        Assert.True(comparer.Equals("élise@DEMO.test", "élise@demo.test"));
        Assert.False(comparer.Equals("élise@demo.test", "Élise@demo.test"));
        Assert.False(comparer.Equals("marie@demo.test", "marie@demo.tes"));
        Assert.False(comparer.Equals("marie@demo.test", null));
        Assert.True(comparer.Equals(null, null));
    }

    [Fact]
    public void IsInvalid_OverTheLimitsOfSmtp()
    {
        var local = new string('a', 64);
        var domain = string.Join('.', Enumerable.Repeat(new string('b', 63), 4)); // 255 characters

        Assert.True(EmailAddress.IsValid($"{local}@{domain}"));
        Assert.Equal(EmailAddress.MaxLength, $"{local}@{domain}".Length);
        Assert.False(EmailAddress.IsValid($"a{local}@demo.test"));
        Assert.False(EmailAddress.IsValid($"{local}@b{domain}"));
    }
}
