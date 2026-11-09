# Troubleshooting

Errors that come from using Resourcefull's API. For problems in the database itself, such as a full transaction log,
running out of connections or timeouts, see [Running SQL Server](providers/sql-server-operations.md#when-something-goes-wrong).

## `InvalidOperationException: No provider configured.`

`AddResourcefull` needs exactly one provider: call `UseSqlServer`, `UseInMemory` or `UseProvider` inside it. Calling
two throws `Provider has already been configured.`

## `ResourceConflictException` on upload

The name already exists and the upload is create-only, which is the default. Set
`Mode = ResourceWriteMode.Replace` to replace the resource, and turn on [versioning](versioning.md) to keep the
version it replaces too.

## `ResourceContainerNotFoundException` on upload

The container doesn't exist. `GetContainerClient` doesn't create or check it; use
`CreateContainerIfNotExistsAsync` once, for example at startup or before the first upload.

## `ResourceContentLengthMismatchException`

The upload declared a `Headers.ContentLength` that differs from the bytes its stream supplied, and nothing was stored.
Usually the stream wasn't at the start (rewind it with `stream.Position = 0`), or a request body was cut short.

## An upload stored zero bytes

Uploads read from the stream's current position. A `MemoryStream` you've just written is positioned at its end, so
rewind it first. Otherwise the upload stores an empty version, which with `Replace` replaces the existing content.
Resourcefull logs a warning and sets `resourcefull.content_at_end` on the upload's [span](telemetry.md) when a stream
that can seek is at its end and isn't empty. A stream that can't seek, such as a network stream, gets neither.

## `ArgumentException` for a name that looks fine

Names can't start or end with whitespace, and are limited to 128 characters for a container and 256 for a resource. A
name read from a file or a form often carries a trailing newline or space. See [Names](names.md).

## `IOException` while reading a download

With SQL Server, the version was deleted while it was being read, so its content ended early. Read the current version
again.

## Scripts carry on after an error

Run them with `sqlcmd -b`, which stops at the first error. In SSMS, use SQLCMD mode with `:on error exit` at the top.
