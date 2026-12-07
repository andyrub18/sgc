using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Kernel;

public sealed class ErrorTests
{
    [Fact]
    public void Factories_SetTheKind()
    {
        Assert.Equal(ErrorKind.Invalid, Error.Invalid("a.b", "d").Kind);
        Assert.Equal(ErrorKind.NotFound, Error.NotFound("a.b", "d").Kind);
        Assert.Equal(ErrorKind.Conflict, Error.Conflict("a.b", "d").Kind);
        Assert.Equal(ErrorKind.Forbidden, Error.Forbidden("a.b", "d").Kind);
    }

    [Theory]
    [InlineData("documents.version.not_editable")]
    [InlineData("tenancy.tenant.not_found")]
    [InlineData("audit.chain2.broken")]
    public void Code_AcceptsLowercaseDotSeparatedSegments(string code)
    {
        Assert.Equal(code, Error.NotFound(code, "Description.").Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not_found")] // a single segment says nothing about where it comes from
    [InlineData("Documents.version")]
    [InlineData("documents..version")]
    [InlineData("documents.version.")]
    [InlineData("documents.not-editable")]
    [InlineData("documents.2fa")]
    [InlineData(" documents.version")]
    public void Code_RejectsOtherFormats(string code)
    {
        Assert.Throws<ArgumentException>(() => Error.NotFound(code, "Description."));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Description_IsRequired(string description)
    {
        Assert.Throws<ArgumentException>(() => Error.NotFound("a.b", description));
    }

    [Fact]
    public void Errors_WithTheSameValues_AreEqual()
    {
        Assert.Equal(Error.Conflict("a.b", "d"), Error.Conflict("a.b", "d"));
        Assert.NotEqual(Error.Conflict("a.b", "d"), Error.Invalid("a.b", "d"));
    }
}
