using Microsoft.AspNetCore.Http;

namespace Resourcefull.AspNetCore;

/// <summary>
/// What <c>Results.SharedUpload</c> does once a file is stored, and where it sends a browser that posted a form.
/// </summary>
public sealed class SharedUploadOptions
{
    /// <summary>
    /// Called once for each file stored, after the file is stored and before the answer is sent. If it throws, the file
    /// stays stored, the exception propagates, and a form's remaining files aren't stored.
    /// </summary>
    public Func<ResourceUploadCompletedContext, Task>? OnStored { get; init; }

    /// <summary>
    /// Where to send a browser that posted a form, once the form is stored or refused: return the URL of a page of your
    /// application, which the browser is sent to with 303 See Other in place of the JSON answer. It's also called for a
    /// form posted to a link that has expired or isn't valid. A page that sends the form with <c>fetch</c> still gets JSON,
    /// since its request's <c>Sec-Fetch-Mode</c> isn't <c>navigate</c>, and so does a client that isn't a browser, which
    /// sends neither <c>Sec-Fetch-Mode</c> nor an <c>Accept</c> that asks for HTML. <see langword="null"/>, the default,
    /// answers every form with JSON.
    /// </summary>
    public Func<SharedUploadFormOutcome, string>? FormRedirect { get; init; }
}

/// <summary>
/// How a form posted to an upload link went, given to <see cref="SharedUploadOptions.FormRedirect"/>.
/// </summary>
public sealed class SharedUploadFormOutcome
{
    internal SharedUploadFormOutcome(HttpContext httpContext, int statusCode, IReadOnlyList<string> stored, string? refusedFile,
        string? reason)
    {
        HttpContext = httpContext;
        StatusCode = statusCode;
        Stored = stored;
        RefusedFile = refusedFile;
        Reason = reason;
    }

    /// <summary>The request that posted the form.</summary>
    public HttpContext HttpContext { get; }

    /// <summary>
    /// The status code the form would have been answered with: 201 Created when every file was stored, or the refusal's,
    /// such as 413 Content Too Large for a file over the link's limit, 410 Gone for a link that has expired, or 404 Not
    /// Found for one that isn't valid.
    /// </summary>
    public int StatusCode { get; }

    /// <summary>The files stored, by their names in the form, in the order the form sent them.</summary>
    public IReadOnlyList<string> Stored { get; }

    /// <summary>The name in the form of the file refused; <see langword="null"/> when none was, or the refusal names no file.</summary>
    public string? RefusedFile { get; }

    /// <summary>
    /// Why the form was refused: the <c>title</c> the JSON answer would have had, or, for a link that has expired or isn't
    /// valid, a sentence saying so; <see langword="null"/> when every file was stored. It can hold a file's name from the
    /// form and your upload inspector's reason, so encode it before putting it in a URL or a page.
    /// </summary>
    public string? Reason { get; }
}
