namespace Sgc.Shared.Kernel;

/// <summary>The kind of an expected failure. The API maps each kind to an HTTP status.</summary>
public enum ErrorKind
{
    /// <summary>The input breaks a rule (400).</summary>
    Invalid,

    /// <summary>The resource doesn't exist, or the caller may not know that it exists (404).</summary>
    NotFound,

    /// <summary>The resource's current state doesn't allow the operation (409).</summary>
    Conflict,

    /// <summary>The caller may see the resource but may not do this to it (403).</summary>
    Forbidden,
}
