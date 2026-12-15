using System.Text;
using Sgc.Shared.Infrastructure.Csv;

namespace Sgc.Shared.Tests.Csv;

/// <summary>
/// The CSV reader of the org chart's import (Phase 1 task B7): UTF-8 with or without a mark, <c>,</c> or <c>;</c> found from the header,
/// quoted fields, any line ending, and the header's columns, each refusal with a code and the line it's at.
/// </summary>
public sealed class CsvReaderTests
{
    private static readonly string[] _columns = ["code", "name", "parent_code"];

    [Fact]
    public void AFile_IsItsRows_ByTheHeadersNames_EachAtItsLine()
    {
        var result = Read("code,name,parent_code\nBNK,Banque,\nPV,Agence de Pétion-Ville,BNK\n");

        Assert.Empty(result.Errors);
        Assert.Equal(
            [(2, "BNK", "Banque", ""), (3, "PV", "Agence de Pétion-Ville", "BNK")],
            result.Rows.Select(row => (row.Line, row["code"], row["name"], row["parent_code"])));
    }

    [Fact]
    public void TheSeparator_IsTheOneTheHeaderHasMoreOf_SoAFileExcelSavedInFrench_Reads()
    {
        var result = Read("code;name;parent_code\r\nPV;Agence, Pétion-Ville;BNK\r\n");

        Assert.Equal([("PV", "Agence, Pétion-Ville", "BNK")], result.Rows.Select(row => (row["code"], row["name"], row["parent_code"])));
    }

    [Fact]
    public void AByteOrderMark_IsSkipped()
    {
        var result = CsvReader.Read([0xEF, 0xBB, 0xBF, .. "code,name,parent_code\nPV,Agence,\n"u8], _columns, maxRows: 10);

        Assert.Equal(["PV"], result.Rows.Select(row => row["code"]));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void EachLineEnding_EndsALine_AndAFinalOneIsOptional(string lineEnd)
    {
        var withFinal = Read($"code,name,parent_code{lineEnd}A,Un,{lineEnd}B,Deux,A{lineEnd}");
        var withoutFinal = Read($"code,name,parent_code{lineEnd}A,Un,{lineEnd}B,Deux,A");

        Assert.Equal([(2, "A"), (3, "B")], withFinal.Rows.Select(row => (row.Line, row["code"])));
        Assert.Equal([(2, "A"), (3, "B")], withoutFinal.Rows.Select(row => (row.Line, row["code"])));
    }

    [Fact]
    public void AQuotedField_HoldsTheSeparator_Quotes_AndLineBreaks_AndTheNextRowKeepsItsLine()
    {
        var result = Read("code,name,parent_code\nA,\"Direction \"\"Qualité\"\", siège\",\nB,\"Sur\r\ndeux lignes\",A\nC,\"\",\n");

        Assert.Empty(result.Errors);
        Assert.Equal(
            [(2, "A", "Direction \"Qualité\", siège"), (3, "B", "Sur\ndeux lignes"), (5, "C", "")],
            result.Rows.Select(row => (row.Line, row["code"], row["name"])));
    }

    [Fact]
    public void BlankLines_AreSkipped_AndCountedAsLines()
    {
        var result = Read("\ncode,name,parent_code\n\nA,Un,\n\n\nB,Deux,A\n\n");

        Assert.Equal([(4, "A"), (7, "B")], result.Rows.Select(row => (row.Line, row["code"])));
    }

    [Fact]
    public void TheHeadersNames_AreMatchedWithoutCaseOrSpaces_AndOtherColumnsAreKept()
    {
        var result = Read(" Code ;NAME;Parent_Code;comment\nPV;Agence;;à revoir\n");

        Assert.Equal([("PV", "Agence", "", "à revoir")], result.Rows.Select(row => (row["code"], row["name"], row["parent_code"], row["comment"])));
    }

    [Fact]
    public void ValuesAreReturnedAsTheFileHasThem_SpacesIncluded()
    {
        var result = Read("code,name,parent_code\n PV , Agence ,\n");

        Assert.Equal([(" PV ", " Agence ")], result.Rows.Select(row => (row["code"], row["name"])));
    }

    [Theory]
    [InlineData(new byte[] { 0x63, 0x6F, 0x64, 0x65, 0x0A, 0xE9, 0x0A })] // "code\n", then é in Windows-1252
    [InlineData(new byte[] { 0xFF, 0xFE, 0x63, 0x00, 0x6F, 0x00 })] // UTF-16 with its mark
    [InlineData(new byte[] { 0x63, 0x00, 0x6F, 0x00, 0x64, 0x00, 0x65, 0x00 })] // UTF-16 without one: NUL characters
    public void AFileThatIsntUtf8_IsRefused(byte[] content)
    {
        var result = CsvReader.Read(content, _columns, maxRows: 10);

        Assert.Equal([new CsvError(CsvErrors.NotUtf8, null, null)], result.Errors);
        Assert.Empty(result.Rows);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\r\n\n")]
    public void AFileWithoutAHeader_IsRefused(string text) =>
        Assert.Equal([new CsvError(CsvErrors.Empty, null, null)], Read(text).Errors);

    [Fact]
    public void AMissingColumn_IsRefused_AtTheHeadersLine()
    {
        var result = Read("\ncode,name\nPV,Agence\n");

        Assert.Equal([new CsvError(CsvErrors.MissingColumn, 2, "parent_code")], result.Errors);
        Assert.Empty(result.Rows);
    }

    [Fact]
    public void AColumnNamedTwice_WhateverTheCase_IsRefused()
    {
        var result = Read("code,name,parent_code,Name\nPV,Agence,,Autre\n");

        Assert.Equal([new CsvError(CsvErrors.DuplicateColumn, 1, "Name")], result.Errors);
        Assert.Empty(result.Rows);
    }

    [Fact]
    public void AQuoteNeverClosed_IsRefused_AtTheLineItOpens()
    {
        var result = Read("code,name,parent_code\nA,Un,\nB,\"Deux\nC,Trois,\n");

        Assert.Equal([new CsvError(CsvErrors.UnterminatedQuote, 3, null)], result.Errors);
        Assert.Empty(result.Rows);
    }

    [Theory]
    [InlineData("code,name,parent_code\nA,Un \"x\",\n", 2)]
    [InlineData("code,name,parent_code\nA,Un,\nB,\"Deux\"x,A\n", 3)]
    [InlineData("code,name,parent_code\nA, \"Un\",\n", 2)]
    public void AQuoteOutOfPlace_IsRefused_AtItsLine(string text, int line)
    {
        var result = Read(text);

        Assert.Equal([new CsvError(CsvErrors.MisplacedQuote, line, null)], result.Errors);
        Assert.Empty(result.Rows);
    }

    [Fact]
    public void ALineWithMoreOrFewerFieldsThanTheHeader_IsLeftOut_WithItsError_AndTheOthersAreRead()
    {
        var result = Read("code,name,parent_code\nA,Un,\nB,Deux, Pétion-Ville,A\nC,Trois\nD,Quatre,A\n");

        Assert.Equal([new CsvError(CsvErrors.FieldCount, 3, null), new CsvError(CsvErrors.FieldCount, 4, null)], result.Errors);
        Assert.Equal(["A", "D"], result.Rows.Select(row => row["code"]));
    }

    [Fact]
    public void MoreRowsThanTheLimit_AreRefused_AndTheLimitItselfIsRead()
    {
        var atLimit = new StringBuilder("code,name,parent_code\n");
        for (var index = 0; index < 3; index++)
        {
            atLimit.Append(CultureInvariant($"U{index},Unité {index},\n"));
        }

        Assert.Equal(3, CsvReader.Read(Encoding.UTF8.GetBytes(atLimit.ToString()), _columns, maxRows: 3).Rows.Count);
        Assert.Equal(
            [new CsvError(CsvErrors.TooManyRows, null, null)],
            CsvReader.Read(Encoding.UTF8.GetBytes(atLimit + "U3,Unité 3,\n"), _columns, maxRows: 3).Errors);
    }

    private static CsvReadResult Read(string text) => CsvReader.Read(Encoding.UTF8.GetBytes(text), _columns, maxRows: 10);

    private static string CultureInvariant(FormattableString text) => FormattableString.Invariant(text);
}
