using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Sgc.Shared.Infrastructure.Csv;

/// <summary>
/// The CSV files a form uploads (<c>.claude/rules/backend.md</c>, File uploads): the org chart's import (Phase 1 tasks B7 and B8) and the invitations'
/// (D7), which take the same people file, so under the same limits.
/// </summary>
public static class CsvUpload
{
    /// <summary>A file's most bytes (the Phase 1 spec's 2 MB). The request's validator checks it, with a code on the file's field.</summary>
    public const int MaxFileLength = 2 * 1024 * 1024;

    /// <summary>A file's most rows, its header line aside.</summary>
    public const int MaxRows = 5_000;

    /// <summary>
    /// Makes an endpoint of an API group take a form with files, in a request of at most <paramref name="maxRequestLength"/> bytes:
    /// the files at their largest, and the form's other parts.
    /// </summary>
    /// <remarks>
    /// The group's <c>X-CSRF</c> filter is the CSRF defense of every endpoint in it (ADR-0006), so the form needs no antiforgery token on top.
    /// The server refuses a longer request (413), so every section of the form stays in memory: nothing is ever buffered to disk, and the image's
    /// file system is read-only. A section over the form's limit would get a bare 400, so the validator checks each file.
    /// </remarks>
    public static RouteHandlerBuilder TakesFiles(this RouteHandlerBuilder endpoint, int maxRequestLength) =>
        endpoint
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(maxRequestLength))
            .WithFormOptions(multipartBodyLengthLimit: maxRequestLength, memoryBufferThreshold: maxRequestLength)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

    /// <summary>The bytes of <paramref name="file"/>, which the validator kept under <see cref="MaxFileLength"/>, so they fit an array.</summary>
    public static async Task<byte[]> ReadAsync(IFormFile file, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
