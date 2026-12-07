using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Kernel;

public sealed class ResultTests
{
    private static readonly Error _notEditable = Error.Conflict("documents.version.not_editable", "Only a draft can be edited.");

    [Fact]
    public void Success_HasNoError()
    {
        var result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Null(result.Error);
    }

    [Fact]
    public void AnError_ConvertsToAFailure()
    {
        Result result = _notEditable;

        Assert.True(result.IsFailure);
        Assert.Same(_notEditable, result.Error);
    }

    [Fact]
    public void AValue_ConvertsToASuccess()
    {
        Result<int> result = 42;

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
        Assert.Null(result.Error);
    }

    [Fact]
    public void AFailedResult_HasAnError_ButNoValue()
    {
        Result<int> result = _notEditable;

        Assert.True(result.IsFailure);
        Assert.Same(_notEditable, result.Error);
        var error = Assert.Throws<InvalidOperationException>(() => result.Value);
        Assert.Contains(_notEditable.Code, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Factories_MatchTheConversions()
    {
        Assert.Equal("draft", Result.Success("draft").Value);
        Assert.Same(_notEditable, Result.Failure<string>(_notEditable).Error);
        Assert.Same(_notEditable, Result.Failure(_notEditable).Error);
    }

    [Fact]
    public void AFailure_NeedsAnError()
    {
        Assert.Throws<ArgumentNullException>(() => Result.Failure(null!));
        Assert.Throws<ArgumentNullException>(() => Result.Failure<int>(null!));
    }
}
