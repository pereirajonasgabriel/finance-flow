using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace FinanceFlow.Api;

/// <summary>
/// Reads one file field of a <c>multipart/form-data</c> request directly from the request body.
/// </summary>
/// <remarks>
/// Unlike <see cref="IFormFile"/> binding, which buffers the whole form (in memory, then in a temporary file
/// above 64 KB), this walks the multipart sections as they arrive and hands over the file section's stream,
/// so the upload is never stored.
/// </remarks>
internal static class MultipartFileReader
{
    private const string MalformedBody = "The multipart/form-data request body is malformed.";

    /// <summary>
    /// Finds the file section named <paramref name="fieldName"/> and passes its name and content stream to
    /// <paramref name="processAsync"/>. The stream must be read before the callback returns.
    /// </summary>
    /// <returns>
    /// The callback's result, or <see langword="null"/> with an error message when the request is not
    /// <c>multipart/form-data</c>, is malformed, or has no such file.
    /// </returns>
    public static async Task<(TResult? Result, string? Error)> ReadFileAsync<TResult>(
        HttpRequest request,
        string fieldName,
        Func<string, Stream, Task<TResult>> processAsync,
        CancellationToken cancellationToken)
    {
        var missingFile = $"Upload the file as multipart/form-data in a field named \"{fieldName}\".";

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
            || !contentType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(contentType.Boundary) is not { Length: > 0 } boundary)
        {
            return (default, missingFile);
        }

        var reader = new MultipartReader(boundary.Value!, request.Body);

        try
        {
            // Sections before the file (other form fields) are skipped and drained by the reader.
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                if (ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                    && disposition.IsFileDisposition()
                    && HeaderUtilities.RemoveQuotes(disposition.Name).Equals(fieldName, StringComparison.Ordinal))
                {
                    var fileName = HeaderUtilities.RemoveQuotes(
                        disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value ?? string.Empty;

                    return (await processAsync(fileName, section.Body), null);
                }
            }
        }
        catch (InvalidDataException)
        {
            // Raised by the multipart reader for a body that does not match its boundary.
            return (default, MalformedBody);
        }
        catch (IOException exception) when (exception is not BadHttpRequestException && !cancellationToken.IsCancellationRequested)
        {
            // The body ended before the closing boundary (truncated upload). Kestrel's own request errors
            // (BadHttpRequestException, such as a body over the server limit) keep their status codes.
            return (default, MalformedBody);
        }

        return (default, missingFile);
    }
}
