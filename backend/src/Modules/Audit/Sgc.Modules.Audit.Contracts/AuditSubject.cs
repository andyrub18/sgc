namespace Sgc.Modules.Audit.Contracts;

/// <summary>What an audit fact happened to (<see cref="IAuditFact.Subject"/>).</summary>
/// <remarks>
/// The type and the id are keys the code defines, never user input: cut, they would name something else, so a fact with a type or an id longer than
/// 100 characters goes to the dead letters, as one with a NUL character does. A name goes in <see cref="Display"/>, which the audit log cuts to fit.
/// </remarks>
/// <param name="Type">The kind of thing, lowercase, such as <c>tenant</c>, <c>user</c> or <c>document</c>: at most 100 characters.</param>
/// <param name="Id">Its id, as a lowercase UUID string, or another key the code defines: at most 100 characters.</param>
/// <param name="Display">Its name when it happened, so the entry still reads the same after a rename: cut to 300 characters, without NUL characters.</param>
public sealed record AuditSubject(string Type, string Id, string? Display = null);
