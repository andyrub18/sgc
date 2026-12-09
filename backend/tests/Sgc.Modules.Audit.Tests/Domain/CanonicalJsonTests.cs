using System.Text;
using System.Text.Json;
using Sgc.Modules.Audit.Domain;

namespace Sgc.Modules.Audit.Tests.Domain;

/// <summary>The canonical form of RFC 8785 (JSON Canonicalization Scheme), checked against the RFC's own examples (ADR-0014, task F3).</summary>
public sealed class CanonicalJsonTests
{
    // RFC 8785, section 3.2.2: the sample parsed, then canonicalized (section 3.2.3).
    private const string RfcSample =
        """
        {
          "numbers": [333333333.33333329, 1E30, 4.50,
                      2e-3, 0.000000000000000000000000001],
          "string": "\u20ac$\u000F\u000aA'\u0042\u0022\u005c\\\"\/",
          "literals": [null, true, false]
        }
        """;

    [Fact]
    public void TheRfcSample_GivesTheRfcsCanonicalForm()
    {
        Assert.Equal(
            """{"literals":[null,true,false],"numbers":[333333333.3333333,1e+30,4.5,0.002,1e-27],"string":"€$\u000f\nA'B\"\\\\\"/"}""",
            Encoding.UTF8.GetString(CanonicalJson.Canonicalize(RfcSample)));
    }

    [Fact]
    public void TheRfcSample_GivesTheRfcsBytes()
    {
        // RFC 8785, section 3.2.4.
        const string expected =
            "7b226c69746572616c73223a5b6e756c6c2c7472"
            + "75652c66616c73655d2c226e756d62657273223a"
            + "5b3333333333333333332e333333333333332c31"
            + "652b33302c342e352c302e3030322c31652d3237"
            + "5d2c22737472696e67223a22e282ac245c753030"
            + "30665c6e4127425c225c5c5c5c5c222f227d";

        Assert.Equal(expected, Convert.ToHexStringLower(CanonicalJson.Canonicalize(RfcSample)));
    }

    [Fact]
    public void Keys_AreSortedByTheirUtf16CodeUnits()
    {
        // RFC 8785, section 3.2.3: the emoji (U+D83D U+DE00) comes before U+FB33, although its code point is higher.
        const string json =
            """
            {
              "\u20ac": "Euro Sign",
              "\r": "Carriage Return",
              "\ufb33": "Hebrew Letter Dalet With Dagesh",
              "1": "One",
              "\ud83d\ude00": "Emoji: Grinning Face",
              "\u0080": "Control",
              "\u00f6": "Latin Small Letter O With Diaeresis"
            }
            """;

        using var canonical = System.Text.Json.JsonDocument.Parse(CanonicalJson.Canonicalize(json));

        Assert.Equal(
            [
                "Carriage Return", "One", "Control", "Latin Small Letter O With Diaeresis", "Euro Sign", "Emoji: Grinning Face",
                "Hebrew Letter Dalet With Dagesh",
            ],
            canonical.RootElement.EnumerateObject().Select(member => member.Value.GetString()));
    }

    [Fact]
    public void NestedObjects_AreSortedToo_AndArraysKeepTheirOrder()
    {
        Assert.Equal(
            """{"a":[{"x":1,"y":2},3,{"b":null,"c":[]}],"b":{}}""",
            Encoding.UTF8.GetString(CanonicalJson.Canonicalize("""{ "b": {}, "a": [ { "y": 2, "x": 1 }, 3, { "c": [ ], "b": null } ] }""")));
    }

    // RFC 8785, appendix B: every sample but NaN and Infinity, which are refused below.
    [Theory]
    [InlineData("0000000000000000", "0")]
    [InlineData("8000000000000000", "0")]
    [InlineData("0000000000000001", "5e-324")]
    [InlineData("8000000000000001", "-5e-324")]
    [InlineData("7fefffffffffffff", "1.7976931348623157e+308")]
    [InlineData("ffefffffffffffff", "-1.7976931348623157e+308")]
    [InlineData("4340000000000000", "9007199254740992")]
    [InlineData("c340000000000000", "-9007199254740992")]
    [InlineData("4430000000000000", "295147905179352830000")]
    [InlineData("44b52d02c7e14af5", "9.999999999999997e+22")]
    [InlineData("44b52d02c7e14af6", "1e+23")]
    [InlineData("44b52d02c7e14af7", "1.0000000000000001e+23")]
    [InlineData("444b1ae4d6e2ef4e", "999999999999999700000")]
    [InlineData("444b1ae4d6e2ef4f", "999999999999999900000")]
    [InlineData("444b1ae4d6e2ef50", "1e+21")]
    [InlineData("3eb0c6f7a0b5ed8c", "9.999999999999997e-7")]
    [InlineData("3eb0c6f7a0b5ed8d", "0.000001")]
    [InlineData("41b3de4355555553", "333333333.3333332")]
    [InlineData("41b3de4355555554", "333333333.33333325")]
    [InlineData("41b3de4355555555", "333333333.3333333")]
    [InlineData("41b3de4355555556", "333333333.3333334")]
    [InlineData("41b3de4355555557", "333333333.33333343")]
    [InlineData("becbf647612f3696", "-0.0000033333333333333333")]
    [InlineData("43143ff3c1cb0959", "1424953923781206.2")]
    public void Numbers_AreWrittenAsJavaScriptWritesThem(string ieee754, string expected)
    {
        Assert.Equal(expected, CanonicalJson.FormatNumber(BitConverter.Int64BitsToDouble(Convert.ToInt64(ieee754, 16))));
    }

    [Theory]
    [InlineData(1e21, "1e+21")]
    [InlineData(1e20, "100000000000000000000")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(1.5e-7, "1.5e-7")]
    [InlineData(123.456, "123.456")]
    [InlineData(-42, "-42")]
    [InlineData(0.1, "0.1")]
    [InlineData(1.0, "1")]
    public void Numbers_SwitchToAnExponentWhereJavaScriptDoes(double value, string expected)
    {
        Assert.Equal(expected, CanonicalJson.FormatNumber(value));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NaNAndInfinity_AreRefused(double value)
    {
        Assert.Throws<ArgumentException>(() => CanonicalJson.FormatNumber(value));
    }

    [Fact]
    public void Strings_EscapeOnlyQuotesBackslashesAndControlCharacters()
    {
        var writer = new CanonicalJson();

        writer.WriteString("\"\\/\b\t\n\f\r\u0000\u0001\u001f \u007f\u0080é\u2028\u2029€😀");

        Assert.Equal("\"\\\"\\\\/\\b\\t\\n\\f\\r\\u0000\\u0001\\u001f \u007f\u0080é\u2028\u2029€😀\"", Encoding.UTF8.GetString(writer.ToUtf8()));
    }

    [Fact]
    public void TheSameValues_GiveTheSameBytes_WhateverTheirSpacingKeyOrderAndEscapes()
    {
        var first = CanonicalJson.Canonicalize("""{"name":"Banque Acme","count":10,"rate":0.5,"tags":["a","é"]}""");
        var second = CanonicalJson.Canonicalize("""{ "tags" : [ "a", "\u00e9" ], "rate": 5e-1, "count": 1.0E1, "name": "Banque\u0020Acme" }""");

        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData("""{"a":1,"a":2}""")] // jsonb would keep the last
    [InlineData("""{"a":{"b":1,"b":1}}""")]
    [InlineData("""{"a":"\udead"}""")] // a lone surrogate
    [InlineData("""{"\ud83d":1}""")]
    [InlineData("""{"a":1e400}""")] // beyond a double
    [InlineData("""{"a":""")] // not JSON
    public void WhatRfc8785Refuses_IsRefused(string json)
    {
        Assert.Throws<ArgumentException>(() => CanonicalJson.Canonicalize(json));
    }

    [Fact]
    public void ANumberWithMoreDigitsThanADoubleKeeps_IsRounded_AsRfc8785Does()
    {
        var canonical = CanonicalJson.Canonicalize("""{"a":9007199254740993,"b":0.1000000000000000055511151231257827}""");

        Assert.Equal("""{"a":9007199254740992,"b":0.1}""", Encoding.UTF8.GetString(canonical));
    }

    [Theory]
    [InlineData("9007199254740993")] // 2^53 + 1
    [InlineData("-9007199254740993")]
    [InlineData("123456789012345678901234567890")]
    [InlineData("2.0000000000000001")]
    [InlineData("0.1000000000000000055511151231257827")]
    [InlineData("333333333.33333329")] // the RFC's sample, written with more digits than its double keeps
    [InlineData("4.9406564584124654e-324")]
    [InlineData("1e-400")] // a double reads it as 0
    [InlineData("1e400")]
    public void WithExactNumbers_ANumberWithDigitsADoubleDoesntKeep_IsRefused(string number)
    {
        Assert.Throws<ArgumentException>(() => WriteExactly(number));
    }

    [Theory]
    [InlineData("1.0", "1")]
    [InlineData("1.50", "1.5")]
    [InlineData("15e-1", "1.5")]
    [InlineData("-123.4560e-2", "-1.23456")]
    [InlineData("1e2", "100")]
    [InlineData("0.00100", "0.001")]
    [InlineData("2e-3", "0.002")]
    [InlineData("-0", "0")]
    [InlineData("-0.0e5", "0")]
    [InlineData("0.30000000000000004", "0.30000000000000004")]
    [InlineData("9007199254740992", "9007199254740992")]
    [InlineData("-9007199254740992", "-9007199254740992")]
    [InlineData("1E30", "1e+30")]
    [InlineData("0.000000000000000000000000001", "1e-27")]
    [InlineData("5e-324", "5e-324")]
    [InlineData("1.7976931348623157e308", "1.7976931348623157e+308")]
    public void WithExactNumbers_TheSameNumberWrittenOtherwise_IsAccepted(string number, string expected)
    {
        Assert.Equal($$"""{"a":{{expected}}}""", WriteExactly(number));
    }

    [Fact]
    public void ALoneSurrogateInAString_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => new CanonicalJson().WriteString("a\ud800b"));
        Assert.Throws<ArgumentException>(() => new CanonicalJson().WriteString("a\udc00"));
    }

    private static string WriteExactly(string number)
    {
        using var document = JsonDocument.Parse($$"""{"a":{{number}}}""");
        var writer = new CanonicalJson { ExactNumbers = true };
        writer.WriteValue(document.RootElement);
        return Encoding.UTF8.GetString(writer.ToUtf8());
    }
}
