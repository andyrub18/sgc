using System.Numerics;
using Sgc.Modules.Audit.Domain;
using Sgc.Modules.Audit.Features.AppendFact;
using Sgc.Shared.Kernel;

namespace Sgc.Modules.Audit.Tests.Features;

/// <summary>A fact's details as an entry stores them (task F2b, ADR-0022, ADR-0023).</summary>
public sealed class AuditDataTests
{
    [Fact]
    public void NoDetails_AreAnEmptyObject()
    {
        Assert.Equal("{}", AuditData.Serialize(null));
    }

    [Fact]
    public void Names_AreCamelCase_IdsAreUuidStrings_AndEnumsAreTheirCamelCaseNames()
    {
        var owner = UserId.New();

        var data = AuditData.Serialize(new { FirstSignIn = true, Owner = owner, Day = DayOfWeek.Monday });

        Assert.Equal($$"""{"firstSignIn":true,"owner":"{{owner}}","day":"monday"}""", data);
    }

    [Fact]
    public void WideNumbers_AreStrings_WhateverTheirValue()
    {
        var data = AuditData.Serialize(new
        {
            Small = 5L,
            Large = 9007199254740993L,
            Unsigned = ulong.MaxValue,
            Amount = 1250.00m,
            Wide = Int128.MaxValue,
            UWide = UInt128.One,
            Huge = BigInteger.Pow(10, 30),
            Optional = (long?)7,
            Missing = (long?)null,
        });

        Assert.Equal(
            """{"small":"5","large":"9007199254740993","unsigned":"18446744073709551615","amount":"1250.00","wide":"170141183460469231731687303715884105727","uWide":"1","huge":"1000000000000000000000000000000","optional":"7","missing":null}""",
            data);
    }

    [Fact]
    public void SmallerIntegersAndFloatingPointNumbers_StayNumbers()
    {
        var data = AuditData.Serialize(new { Count = 10, Short = (short)-3, Unsigned = uint.MaxValue, Ratio = 0.1, Single = 0.1f, Third = 1.0 / 3 });

        Assert.Equal("""{"count":10,"short":-3,"unsigned":4294967295,"ratio":0.1,"single":0.1,"third":0.3333333333333333}""", data);
    }

    [Fact]
    public void WhatItWrites_TheChainAccepts_EvenAProductionSizedId()
    {
        // The rule goes by type, so a test with a small id and production with a large one write the same way (ADR-0023).
        var data = AuditData.Serialize(new { Id = long.MaxValue, Amount = 0.1m + 0.2m, Ratio = 1.0 / 3, Single = 16777217f, Big = UInt128.MaxValue, Count = int.MinValue });

        var entry = AuditEntry.Chain(null, AuditEntryId.New(), TenantId.New(), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, "a.b.c", data);

        Assert.Equal(data, entry.Data);
    }

    [Fact]
    public void WideNumbersAsKeys_AreStringsToo()
    {
        Assert.Equal("""{"9007199254740993":"x"}""", AuditData.Serialize(new Dictionary<long, string> { [9007199254740993] = "x" }));
    }

    [Fact]
    public void NulCharacters_AreRemoved_FromStringsAndNames_WhichJsonbRefuses()
    {
        var data = AuditData.Serialize(new Dictionary<string, object> { ["na\0me"] = "va\0lue", ["list"] = new List<string> { "\0" } });

        Assert.Equal("""{"name":"value","list":[""]}""", data);
    }

    [Theory]
    [InlineData(5)]
    [InlineData("text")]
    [InlineData(true)]
    public void DetailsThatArentAnObject_AreRefused(object data)
    {
        Assert.Throws<ArgumentException>(() => AuditData.Serialize(data));
        Assert.Throws<ArgumentException>(() => AuditData.Serialize(new[] { data }));
    }

    [Fact]
    public void ANumberJsonCantWrite_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => AuditData.Serialize(new { Ratio = double.NaN }));
    }
}
