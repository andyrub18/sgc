namespace Sgc.Modules.Organization.Contracts;

/// <summary>One file of a committed import of the org chart (Phase 1 task B7): which file it was, and what its rows did.</summary>
/// <param name="Sha256">The file's SHA-256, as 64 lowercase hex digits: whoever kept the file can show it's the one imported.</param>
/// <param name="Created">How many of its rows created a unit or a position.</param>
/// <param name="Updated">How many changed an existing one.</param>
/// <param name="Unchanged">How many matched an existing one and changed nothing.</param>
public sealed record ImportedFile(string Sha256, int Created, int Updated, int Unchanged);
