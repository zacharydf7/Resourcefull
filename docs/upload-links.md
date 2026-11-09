# Receiving files through links

Sometimes you need files from someone who can't sign in to your application: a customer sending photos for an
insurance claim, a new hire sending their documents, a supplier sending an invoice. A **signed upload link** is a URL
that lets whoever has it upload files, without signing in, until a time you choose. You decide where the files go,
how large they may be and what types they may have; the link can't be used for anything else.

Upload links work like [download links](sharing-links.md), and are set up the same way: read that page first if you
haven't. Both kinds are sealed with your application's Data Protection keys, so the advice in
[Shared links in production](sharing-links-in-production.md) applies to upload links too.

## Setting it up

Upload links are part of the `Resourcefull.AspNetCore` package, and use the same registration as download links:

```csharp
using Resourcefull.AspNetCore;

builder.Services.AddResourcefull(options => options.UseSqlServer(connectionString));
builder.Services.AddResourcefullLinks();
```

For a store added with `AddKeyedResourcefull`, pass its name, as for download links: see
[Several stores](several-stores.md#signed-links).

### 1. Add an endpoint that creates links

This is your application's endpoint, so you decide who may ask for a link. Here, a signed-in claims handler gets a
link that lets a customer upload up to 20 MiB per file, of images and PDFs, into the claim's own folder, for a week:

```csharp
app.MapPost("/claims/{claimId:int}/upload-link", async (int claimId, IResourceLinkSigner links, CancellationToken cancellationToken) =>
{
    string? token = await links.CreateUploadTokenAsync(new ResourceUploadLink("claims")
    {
        NamePrefix = $"{claimId}/",
        MaxSize = ResourceSize.Megabytes(20),
        AllowedContentTypes = ["image/*", "application/pdf"],
        ExpiresIn = TimeSpan.FromDays(7)
    }, cancellationToken);

    // The token is null if the container doesn't exist.
    return token is null ? Results.NotFound() : Results.Ok(new { url = $"https://example.com/upload/{token}" });
}).RequireAuthorization("ClaimsHandlers");
```

### 2. Add the endpoint that receives uploads

This endpoint must **not** require sign-in, because the people uploading can't sign in. The `{**name}` part of the
route is the file's name, for a link with a prefix; a link to one name leaves it off. It takes `PUT`, for a file sent
as the request's body, and `POST`, for a file sent from an HTML form:

```csharp
app.MapMethods("/upload/{token}/{**name}", ["PUT", "POST"],
    (string token, string? name, IResourceServiceClient resources) => Results.SharedUpload(resources, token, name));
```

### 3. Upload from the browser

The file is sent as the body of a `PUT` request. From a web page, `fetch` does that, and sends the file's type and
length for you:

```javascript
const file = document.querySelector("input[type=file]").files[0];
const response = await fetch(`${uploadUrl}/${encodeURIComponent(file.name)}`, { method: "PUT", body: file });
```

`encodeURIComponent` keeps a name like `scan 1.pdf` intact in the URL. It also encodes `/`, so to upload into a folder
under the prefix, encode each part of the name and keep the slashes between them: with the prefix `1042/`, sending
`scans/form.pdf` stores `1042/scans/form.pdf`.

Serve the page that holds the link with `Referrer-Policy: no-referrer`, so the link isn't passed on to other websites
the page loads from or links to.

### Or from a plain HTML form

A form needs no JavaScript at all. Post it to the link's URL, with no file name after the token: each file is stored
under the name it has on the person's computer, after the link's prefix, with the type the browser gives it.

```html
<form method="post" enctype="multipart/form-data" action="https://example.com/upload/{token}">
  <input type="file" name="files" multiple>
  <button>Send</button>
</form>
```

- **A link with a prefix** stores every file in the form. With the prefix `1042/`, a form with `photo.jpg` and
  `form.pdf` stores `1042/photo.jpg` and `1042/form.pdf`.
- **A link to one name** takes a form with one file, and stores it under the link's name, whatever the file is
  called. Leave `multiple` off its file input.
- **The form's other fields are ignored**, and so is a file input left empty.
- **Files are stored in the order the form sends them, and the first one refused stops the upload.** The files stored
  before it stay, and the response says which they are, so the person can send the rest again.

Each file is checked against the link as a `PUT` is: its type against `AllowedContentTypes`, and its size against
`MaxSize`. A form doesn't say how large each file is, so a file is read until it reaches `MaxSize`, and refused if it
goes past it.

The response is JSON. When every file is stored, it's **201 Created**, listing each file by the name the form sent and
its `ETag`:

```json
{ "stored": [{ "name": "photo.jpg", "etag": "\"sha256:…\"" }, { "name": "form.pdf", "etag": "\"sha256:…\"" }] }
```

When a file is refused, the response has the status code from [the table below](#what-people-see-when-they-upload),
with [problem details](https://www.rfc-editor.org/rfc/rfc9457) that name the refused file in `file` and list the files
stored before it in `stored`.

Without JavaScript, the browser shows the person this JSON as it is. To show a page of your own instead, give
`Results.SharedUpload` a `FormRedirect` that returns your page's URL for how the form went. The browser is sent there
with 303 See Other:

```csharp
app.MapMethods("/upload/{token}/{**name}", ["PUT", "POST"], (string token, string? name, IResourceServiceClient resources) =>
    Results.SharedUpload(resources, token, new SharedUploadOptions
    {
        FormRedirect = outcome => outcome.Reason is null
            ? "/claims/uploaded?count=" + outcome.Stored.Count
            : "/claims/upload-failed?status=" + outcome.StatusCode
    }, name));
```

`FormRedirect` gets a `SharedUploadFormOutcome`, which holds:

- `HttpContext`: the request that posted the form.
- `StatusCode`: what the form would have been answered with, such as 201 when every file was stored, or 415 for a file
  of a type the link doesn't accept.
- `Stored`: the names of the files stored, as the form sent them.
- `RefusedFile`: the name of the file refused, if any.
- `Reason`: why the form was refused, or `null` when every file was stored.

A form posted to a link that has expired or isn't valid is sent to your page too, with a `StatusCode` of 410 or 404.
The file names come from the form, and `Reason` can hold one of them or your
[upload inspector's](upload-inspection.md) reason, so encode them before you put them in a URL or a page. Better still,
have your page pick its message from the `StatusCode`, as the example does: anyone can change text carried in a URL and
send that URL to someone else.

Only a form the browser posts itself is redirected. A page that sends the form with `fetch` still gets the JSON, because
the browser marks its request with a `Sec-Fetch-Mode` other than `navigate`. So does a client that isn't a browser, such
as `HttpClient` or curl, which sends no `Sec-Fetch-Mode` and doesn't ask for HTML. That way, one endpoint can serve a plain
form and a page that builds on it with script:

```javascript
const response = await fetch(form.action, { method: "POST", body: new FormData(form) });
```

## What a link can do

`ResourceUploadLink` describes the link you're creating:

| Property | Default | What it does |
|---|---|---|
| `ResourceName` | | The one name uploads go to. Set this or `NamePrefix`, not both. |
| `NamePrefix` | | What every name starts with: the person uploading picks the rest. Set this or `ResourceName`, not both. |
| `ExpiresIn` | one hour | How long the link works, from when it's created. |
| `MaxSize` | no limit | How large one upload may be, such as `ResourceSize.Megabytes(20)`. |
| `AllowedContentTypes` | any type | The types an upload may have, such as `application/pdf`, or `image/*` for every image type. |
| `Mode` | `Create` | `Create` refuses a name that already has a file, so the link can't overwrite anything. `Replace` stores the upload as the name's new version. |

**A link with a prefix can upload any number of files** under it until it expires, each under a name the person
uploading picks. End the prefix with `/`: with `NamePrefix = "1042"`, someone could also upload
`10421/photo.jpg`, into claim 10421's folder.

**With `Create`, nothing is ever overwritten.** That's the safe choice for a link you hand to someone outside your
organization. Use `Replace` for a link to one name that should take a corrected file, such as "upload your signed
contract", and turn on [versioning](versioning.md) if you want to keep what it replaced.

**Your container's [policies](container-policies.md) still apply** on top of the link's limits: the link can narrow
what the container accepts, but never widen it.

The link's own checks come before the file is read, so an upload the link refuses is never read or stored. With
`MaxSize`, the request must say its length (`Content-Length`) up front, which browsers and most HTTP clients do for a
file. The upload is then held to that length: a body cut short stores nothing.

## What people see when they upload

| The request | They get |
|---|---|
| is stored | **201 Created**, or **200 OK** when a `Replace` link replaced a file, with the file's `ETag`. The response has no body, so the person uploading learns nothing about your store beyond what they sent. A form gets **201 Created** with a JSON body listing the files it stored, by the names it sent them under. |
| uses a link that has expired | **410 Gone** |
| uses a link that was changed, made up, or sealed with keys this application no longer has, or a download link's token | **404 Not Found** |
| names a file the link doesn't cover: a name for a link to one name, no name for a link with a prefix, or any name for a form | **404 Not Found** |
| uses a link whose container no longer exists | **404 Not Found** |
| has no `Content-Length`, for a link with `MaxSize` | **411 Length Required** |
| is larger than `MaxSize` | **413 Content Too Large** |
| has a type the link doesn't allow | **415 Unsupported Media Type** |
| uses a `Create` link whose name already has a file | **409 Conflict** |
| breaks a container policy | **413**, **415**, **409** or **403**, the codes the [exception handler](aspnet-core/status-codes.md) gives |
| names a file the [name rules](names.md) refuse, such as one ending in a space, or has a body shorter or longer than its `Content-Length` | **400 Bad Request** |
| is refused by your [upload inspector](upload-inspection.md) | **422 Unprocessable Content**, with the inspector's reason |
| is a form with no file, with more than one for a link to one name, or that can't be read, such as one cut short | **400 Bad Request** |
| is a form larger than your server accepts: ASP.NET Core's limit on a request's size, 30,000,000 bytes unless you change it | **413 Content Too Large** |

When the store refuses an upload (the row for a missing container, and the rows from 409 Conflict down), the
response has a message of its own rather than the exception's, which would name the container and could say how
full it is. The request's preconditions (`If-Match`, `If-None-Match`) are ignored: the link's `Mode` decides whether
an existing file is replaced. With a [`FormRedirect`](#or-from-a-plain-html-form), a form the browser posts itself gets
**303 See Other** to your page instead, with the status code from this table in the outcome.

## Large files: resumable uploads

A `PUT` sends the whole file in one request, so when the connection drops partway, the person uploading starts again
from zero. For large files, such as videos or a 4 GB archive sent over hotel Wi-Fi, map the
[resumable upload endpoints](aspnet-core/resumable-uploads.md) for links too. The page then sends the file with a tus
client such as Uppy or tus-js-client, which carries on from what has arrived after a dropped connection, a reload, or
the next morning:

```csharp
app.MapResourcefullUploadLinks("/upload-links");
```

Like the `PUT` endpoint, these endpoints must **not** require sign-in. A tus client's address for a link is the path
you mapped, followed by `/` and the link's token. So the endpoint that creates links hands out
`https://example.com/upload-links/{token}`, and the page passes that to the client as its `endpoint`:

```javascript
import Uppy from "@uppy/core";
import Dashboard from "@uppy/dashboard";
import Tus from "@uppy/tus";

new Uppy()
  .use(Dashboard, { inline: true, target: "#files" })
  .use(Tus, { endpoint: uploadUrl, chunkSize: 50 * 1024 * 1024 });
```

Each file is checked against the link when its upload starts, before any of it is sent:

- **Its name.** tus clients send the file's name as `filename`: Uppy does that for you, and with tus-js-client, put it
  in `metadata`. A link with a prefix stores the file under the prefix followed by that name. A link to one name stores
  it under that name, whatever the client sends.
- **Its type.** The `filetype` the client sends is checked against `AllowedContentTypes`, and the file is stored with
  it.
- **Its size.** The length the client declares is checked against `MaxSize`. The client can't send more than it
  declared. Unlike a `PUT`, a resumable upload isn't held to ASP.NET Core's limit on how large a request can be, so for
  a link without `MaxSize`, only the container's [policies](container-policies.md) limit it. To limit every upload
  through these endpoints, set their own `MaxSize`, as in the example below.
- **Any file already under its name.** A `Create` link refuses the upload, and a `Replace` link replaces that file
  once the upload finishes.

A link can start as many uploads as it could store files with `PUT`: any number under a prefix. A `Create` link to
one name can start several, but only the first to finish is stored; the others get **409 Conflict** when they finish.

**A link's expiry stops new uploads, not those under way.** An upload started before the link expires can be resumed
and finished after, so a link that expires an hour into a 4 GB upload doesn't waste it. With [`UseExpiry`](expiry.md),
an upload nothing has been appended to for a day is deleted, as any unfinished upload is. Without it, an unfinished
upload stays until it's finished or canceled.

**An upload's URL works for whoever has it**, since the link is the permission: it isn't tied to a signed-in user, as
it is with `MapResourcefullUploads`.

When an upload starts, people see:

| The upload | They get |
|---|---|
| uses a link that has expired | **410 Gone** |
| uses a link that was changed, made up, or sealed with keys this application no longer has, or a download link's token | **404 Not Found** |
| has no `filename`, for a link with a prefix, or has a `filetype` that isn't a media type | **400 Bad Request** |
| is larger than `MaxSize` | **413 Content Too Large** |
| has a type the link doesn't allow, or none, for a link that limits types | **415 Unsupported Media Type** |
| sends an `Upload-Metadata` longer than 4,096 characters, when `OnCompletedAsync` is set | **400 Bad Request** |
| uses a `Create` link whose name already has a file | **409 Conflict** |

After that, an upload through a link works as any resumable upload does: see
[When an upload is finished](aspnet-core/resumable-uploads.md#when-an-upload-is-finished). What the store refuses gets
the same messages as with `PUT`, which don't name the container.

To run code once a file is stored, such as telling the claims handler it arrived, set `OnCompletedAsync`. `MaxSize`
limits every upload through the endpoints, whatever the link. For a store added with `AddKeyedResourcefull`, set
`StoreName`, and add its signed links with `AddResourcefullLinks(storeName)`:

```csharp
app.MapResourcefullUploadLinks("/upload-links", new ResourceUploadLinkEndpointOptions
{
    OnCompletedAsync = completed => claims.FileReceivedAsync(completed.Version.Name),
    MaxSize = ResourceSize.Gigabytes(10)
});
```

For a page on another origin, add CORS as for the other resumable upload endpoints: see
[Pages on other origins](aspnet-core/resumable-uploads.md#pages-on-other-origins).

## Pages on other origins

When the page is on a different origin than your application, a browser sends an `OPTIONS` request to ask permission
before each `fetch` `PUT`, and hides the `ETag` of the answer unless it's told not to. `WithResourcefullUploadHeaders`
adds to a CORS policy what uploads need, and `RequireCors` applies the policy to the endpoint, so that `OPTIONS` request
gets an answer:

```csharp
builder.Services.AddCors(cors => cors.AddPolicy("uploads", policy => policy
    .WithOrigins("https://app.example.com")
    .WithResourcefullUploadHeaders()));

app.UseCors();
app.MapMethods("/upload/{token}/{**name}", ["PUT", "POST"],
    (string token, string? name, IResourceServiceClient resources) => Results.SharedUpload(resources, token, name))
    .RequireCors("uploads");
```

A plain HTML form on another origin needs none of this, since a browser posts it without asking first. A page that sends
a form with `fetch` and reads the answer does need the policy.

## Running code once a file is stored

To run code after each file a `PUT` or a form stores, pass a callback to `Results.SharedUpload`:

```csharp
app.MapMethods("/upload/{token}/{**name}", ["PUT", "POST"], (string token, string? name, IResourceServiceClient resources) =>
    Results.SharedUpload(resources, token, stored => claims.FileReceivedAsync(stored.Link!.NamePrefix, stored.Version.Name), name));
```

It gets the same `ResourceUploadCompletedContext` as `OnCompletedAsync`: the request, the stored `Version`, the `Link`,
and `ClientMetadata`, which for a form holds the file's name in the form, as `filename`, and for a body sent with `PUT` or
`POST` is empty. It's called once for each file stored, so a form's refused file doesn't get a call. If it throws, the
file stays stored, the exception propagates as it would from any endpoint, and a form's remaining files aren't stored.
To pass a callback and a [`FormRedirect`](#or-from-a-plain-html-form) together, set `OnStored` in `SharedUploadOptions`.

## Checking a token yourself

For an endpoint of your own, such as a page that shows the person uploading which types and sizes the link accepts,
`IResourceLinkSigner.CheckUpload` says whether a token is `Valid`, `Expired` or `Invalid`, and what it allows.
`SignedResourceUploadLink.NameFor` gives the name an upload would be stored as.

## Telemetry

Each request that uses an upload link gets `resourcefull.link` on its span: `valid`, `expired` or `invalid`, as a
download link's does. A stored file records the usual `upload` operation. For a resumable upload, only the request
that starts it gets `resourcefull.link`, since that's the one that checks the link. Every request of the upload also gets
`resourcefull.tus`, as described in [Resumable uploads](aspnet-core/resumable-uploads.md#telemetry). When a
`FormRedirect` sends the browser on to your page, the request gets `resourcefull.form_status` on its span and its
`http.server.request.duration` metric: the status code the form would have been answered with, such as 201 or 415,
which the 303 hides. See [Telemetry](telemetry.md).
