using Microsoft.AspNetCore.Http;

namespace Resourcefull.AspNetCore;

/// <summary>
/// Adds <c>Results.Resource</c>, which sends a download as a <see cref="ResourceHttpResult"/>, or looks a resource up
/// and sends it, ranges included, as a <see cref="ResourceLookupHttpResult"/>.
/// </summary>
public static class ResourcefullResults
{
    extension(Results)
    {
        /// <summary>
        /// Sends a download with its headers, answering conditional and <c>HEAD</c> requests. See
        /// <see cref="ResourceHttpResult"/>.
        /// </summary>
        /// <param name="download">What <see cref="IResourceContainerClient.DownloadStreamingAsync"/> returned.</param>
        /// <param name="options">How to present it; <see langword="null"/> offers it as a download under its name.</param>
        /// <returns>The result, which disposes the download stream once it's sent.</returns>
        public static IResult Resource(ResourceDownloadResult download, ResourceResultOptions? options = null) =>
            new ResourceHttpResult(download, options);

        /// <summary>
        /// Looks up a resource and sends it with its headers, answering conditional, <c>HEAD</c> and range requests,
        /// with 404 when it doesn't exist. See <see cref="ResourceLookupHttpResult"/>.
        /// </summary>
        /// <param name="container">The container the resource is in.</param>
        /// <param name="resourceName">The name of the resource to send.</param>
        /// <param name="versionId">The version to send; <see langword="null"/> sends the current one.</param>
        /// <param name="options">How to present it; <see langword="null"/> offers it as a download under its name.</param>
        /// <returns>The result, which opens the download when it runs and disposes it once it's sent.</returns>
        public static IResult Resource(IResourceContainerClient container, string resourceName, string? versionId = null,
            ResourceResultOptions? options = null) =>
            new ResourceLookupHttpResult(container, resourceName, options, versionId);

        /// <summary>
        /// Sends the resource a signed download link grants, to whoever holds the link, without authentication. See
        /// <see cref="SharedDownloadHttpResult"/>, and <see cref="IResourceLinkSigner.CreateDownloadTokenAsync"/> to make links.
        /// </summary>
        /// <param name="resources">The client to read the resource through.</param>
        /// <param name="token">The token from the link's URL.</param>
        /// <returns>The result, which checks the token when it runs.</returns>
        public static IResult SharedDownload(IResourceServiceClient resources, string token) =>
            new SharedDownloadHttpResult(resources, token);

        /// <summary>
        /// Stores the request's body through a signed upload link, for whoever holds the link, without authentication.
        /// See <see cref="SharedUploadHttpResult"/>, and <see cref="IResourceLinkSigner.CreateUploadTokenAsync"/> to make links.
        /// </summary>
        /// <param name="resources">The client to store the upload through.</param>
        /// <param name="token">The token from the link's URL.</param>
        /// <param name="resourceName">
        /// The name the holder gave, from the URL, for a link with a prefix; <see langword="null"/> or empty for a link to
        /// one name.
        /// </param>
        /// <returns>The result, which checks the token and stores the body when it runs.</returns>
        public static IResult SharedUpload(IResourceServiceClient resources, string token, string? resourceName = null) =>
            new SharedUploadHttpResult(resources, token, resourceName);

        /// <summary>
        /// Stores the request's body through a signed upload link, as
        /// <see cref="SharedUpload(IResourceServiceClient, string, string?)"/> does, and calls <paramref name="onStored"/>
        /// once for each file stored. See <see cref="SharedUploadHttpResult"/>.
        /// </summary>
        /// <param name="resources">The client to store the upload through.</param>
        /// <param name="token">The token from the link's URL.</param>
        /// <param name="onStored">Called after each file is stored, before the answer is sent.</param>
        /// <param name="resourceName">
        /// The name the holder gave, from the URL, for a link with a prefix; <see langword="null"/> or empty for a link to
        /// one name.
        /// </param>
        /// <returns>The result, which checks the token and stores the body when it runs.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="onStored"/> is null.</exception>
        public static IResult SharedUpload(IResourceServiceClient resources, string token, Func<ResourceUploadCompletedContext, Task> onStored,
            string? resourceName = null)
        {
            ArgumentNullException.ThrowIfNull(onStored);
            return new SharedUploadHttpResult(resources, token, resourceName, onStored);
        }

        /// <summary>
        /// Stores the request's body through a signed upload link, as
        /// <see cref="SharedUpload(IResourceServiceClient, string, string?)"/> does, with <paramref name="options"/>: a
        /// callback for each file stored, and where to send a browser that posted a form. See <see cref="SharedUploadHttpResult"/>.
        /// </summary>
        /// <param name="resources">The client to store the upload through.</param>
        /// <param name="token">The token from the link's URL.</param>
        /// <param name="options">What to do once a file is stored, and once a form is stored or refused.</param>
        /// <param name="resourceName">
        /// The name the holder gave, from the URL, for a link with a prefix; <see langword="null"/> or empty for a link to
        /// one name.
        /// </param>
        /// <returns>The result, which checks the token and stores the body when it runs.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
        public static IResult SharedUpload(IResourceServiceClient resources, string token, SharedUploadOptions options,
            string? resourceName = null)
        {
            ArgumentNullException.ThrowIfNull(options);
            return new SharedUploadHttpResult(resources, token, resourceName, options.OnStored, options.FormRedirect);
        }
    }
}

/// <summary>
/// Adds <c>TypedResults.Resource</c>, which sends a download as a <see cref="ResourceHttpResult"/>, or looks a resource
/// up and sends it, ranges included, as a <see cref="ResourceLookupHttpResult"/>.
/// </summary>
public static class ResourcefullTypedResults
{
    extension(TypedResults)
    {
        /// <inheritdoc cref="ResourcefullResults.Resource(ResourceDownloadResult, ResourceResultOptions?)"/>
        public static ResourceHttpResult Resource(ResourceDownloadResult download, ResourceResultOptions? options = null) =>
            new(download, options);

        /// <inheritdoc cref="ResourcefullResults.Resource(IResourceContainerClient, string, string?, ResourceResultOptions?)"/>
        public static ResourceLookupHttpResult Resource(IResourceContainerClient container, string resourceName,
            string? versionId = null, ResourceResultOptions? options = null) =>
            new(container, resourceName, options, versionId);

        /// <inheritdoc cref="ResourcefullResults.SharedDownload(IResourceServiceClient, string)"/>
        public static SharedDownloadHttpResult SharedDownload(IResourceServiceClient resources, string token) =>
            new(resources, token);

        /// <inheritdoc cref="ResourcefullResults.SharedUpload(IResourceServiceClient, string, string?)"/>
        public static SharedUploadHttpResult SharedUpload(IResourceServiceClient resources, string token, string? resourceName = null) =>
            new(resources, token, resourceName);

        /// <inheritdoc cref="ResourcefullResults.SharedUpload(IResourceServiceClient, string, Func{ResourceUploadCompletedContext, Task}, string?)"/>
        public static SharedUploadHttpResult SharedUpload(IResourceServiceClient resources, string token, Func<ResourceUploadCompletedContext, Task> onStored,
            string? resourceName = null)
        {
            ArgumentNullException.ThrowIfNull(onStored);
            return new SharedUploadHttpResult(resources, token, resourceName, onStored);
        }

        /// <inheritdoc cref="ResourcefullResults.SharedUpload(IResourceServiceClient, string, SharedUploadOptions, string?)"/>
        public static SharedUploadHttpResult SharedUpload(IResourceServiceClient resources, string token, SharedUploadOptions options,
            string? resourceName = null)
        {
            ArgumentNullException.ThrowIfNull(options);
            return new SharedUploadHttpResult(resources, token, resourceName, options.OnStored, options.FormRedirect);
        }
    }
}
