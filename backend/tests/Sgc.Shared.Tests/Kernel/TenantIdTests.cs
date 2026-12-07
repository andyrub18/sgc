using Sgc.Shared.Kernel;

namespace Sgc.Shared.Tests.Kernel;

public sealed class TenantIdTests
{
    [Fact]
    public void New_CreatesATimeOrderedVersion7Guid()
    {
        Assert.Equal(7, TenantId.New().Value.Version);
    }

    [Fact]
    public void New_CreatesADifferentIdEachTime()
    {
        Assert.NotEqual(TenantId.New(), TenantId.New());
    }

    [Fact]
    public void From_KeepsTheValue_AndToStringShowsOnlyTheGuid()
    {
        var value = Guid.CreateVersion7();

        var id = TenantId.From(value);

        Assert.Equal(value, id.Value);
        Assert.Equal(value.ToString(), id.ToString());
    }

    [Fact]
    public void From_RejectsAnEmptyGuid()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TenantId.From(Guid.Empty));
    }

    [Fact]
    public void Constructor_RejectsAnEmptyGuid()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TenantId(Guid.Empty));
    }
}
