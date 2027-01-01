# InkTag

InkTag reads, matches and bulk-edits the `ComicInfo.xml` metadata inside comic book archives (`.cbz` and `.cbr`). It comes as a desktop app, a command-line tool, an MCP server for AI assistants, and a .NET library.

| Project | What it is |
| :--- | :--- |
| `InkTag.Core` | The library: metadata editing, ComicVine scraping, cover hashing, renaming, backups. |
| `InkTag.Gui` | The Avalonia desktop app for Windows, macOS and Linux. |
| `InkTag.Cli` | A command-line tool. Every command accepts `--json`. |
| `InkTag.Mcp` | A Model Context Protocol server over stdio. |

## Features

* Reads `.cbz` and `.cbr`. All writes produce a `.cbz`, so a `.cbr` is converted when you save it.
* Edits metadata in bulk, in a grid or with a JSON patch.
* Matches comics against ComicVine. You can compare the current and fetched values field by field and choose whether to fill missing fields only or overwrite them.
* Tags whole folders with a parallel queue. It groups files by series volume, ranks candidates by title and publication year, and checks the cover against the ComicVine cover with a perceptual hash (dHash).
* Lets you search for a series yourself and apply your choice to several rows at once.
* Renames files from their metadata using a template such as `{Series} #{Number:3} ({Year})`. Collisions are detected before anything is moved.
* Writes archives safely. Entries that would escape the archive folder are rejected, and each archive is rewritten beside the original and swapped into place.
* Snapshots `ComicInfo.xml` before every write. You can restore a single file or roll back a whole batch.
* Syncs with a Komga server.
* Updates itself through Velopack, with a GitHub Releases check for portable builds.

## Screenshots

![InkTag demo: overview, grid, details and cover wall](docs/images/inktag-demo.gif)

The Overview shows the health of a library at a glance and lists the comics that need attention.

![Overview](docs/images/inktag-overview.png)

The Grid edits metadata in bulk. Select a comic to edit its fields beside the cover.

![Grid and details panel](docs/images/inktag-grid.png)

The Cover Wall browses a library by cover art.

![Cover Wall](docs/images/inktag-coverwall.png)

The screenshots use a small made-up library of generated covers.

## Install

Download a build from the [GitHub Releases](https://github.com/aurora7795/inktag/releases) page.

The macOS builds are not notarized. After copying **InkTag.app** to `/Applications`, clear the quarantine flag:

```bash
xattr -cr /Applications/InkTag.app
```

Or open **System Settings > Privacy & Security** and click **Open Anyway**.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build InkTag.slnx
dotnet test
dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj
```

## Command line

Run the CLI from source like this:

```bash
dotnet run --project src/InkTag.Cli/InkTag.Cli.csproj -- <command> [options]
```

| Command | What it does |
| :--- | :--- |
| `read` | Shows the metadata of an archive. |
| `update` | Applies a JSON patch to one archive or a whole folder. |
| `scan` | Lists comics that are untagged or missing fields. |
| `cover` | Extracts the cover or another page. |
| `scrape` | Matches an archive against ComicVine and tags it. |
| `rename` | Renames files from their metadata. |
| `strip-intro` | Removes the first page (a scanner or provider title page). |
| `remove-page` | Removes a page by index. |
| `backup list`, `backup restore` | Lists or restores metadata snapshots. |
| `batch list`, `batch rollback` | Lists or rolls back a multi-file batch. |
| `schema` | Prints the JSON schema for ComicInfo. |
| `completion` | Generates shell completion scripts. |

Examples:

```bash
# Preview a patch without writing anything
... -- update comic.cbz --patch '{"Writer": "Alan Moore"}' --dry-run --json

# Find comics that lack a Writer, Series or Year
... -- scan /path/to/comics --missing "Writer,Series,Year" --json

# Rename a folder
... -- rename /path/to/comics --template "{Series} #{Number:3} ({Year})" --json
```

Run a command with `--help` for its full options.

## MCP server

The server uses the official `ModelContextProtocol` C# SDK. Add it to your MCP client (Claude Desktop, Claude Code, Cursor and others):

```json
{
  "mcpServers": {
    "inktag": {
      "command": "/Applications/InkTag.app/Contents/MacOS/InkTag.Mcp",
      "env": {
        "COMICVINE_API_KEY": "YOUR_COMICVINE_API_KEY",
        "INKTAG_ALLOWED_ROOT_PATHS": "/Users/you/Comics"
      }
    }
  }
}
```

The macOS app bundles the server at the path above. On Windows and Linux, point `command` at the standalone `InkTag.Mcp` download, or use `dotnet` with the arguments `run --project src/InkTag.Mcp/InkTag.Mcp.csproj` to run from source.

### Environment variables

| Variable | Description |
| :--- | :--- |
| `INKTAG_ALLOWED_ROOT_PATHS` | Limits the server to these folders. Separate paths with `:` on macOS and Linux, or `;` on Windows. Recommended. |
| `INKTAG_MCP_READ_ONLY` | Set to `true`, or start with `--read-only`, to block every tool that writes. |
| `COMICVINE_API_KEY` | Your ComicVine key. If it is not set, the key saved in the desktop app is used. |
| `KOMGA_SERVER_URL` | Address of your Komga server. |
| `KOMGA_API_KEY` | Komga API key. |
| `KOMGA_USER`, `KOMGA_EMAIL`, `KOMGA_PASSWORD` | Komga login, as an alternative to the API key. |

### Safety

Tools that change files default to `dryRun: true` and only preview. The caller has to pass `dryRun: false` to write. Every metadata write first saves a snapshot to the `InkTag/backups` folder inside your per-user application data folder (`~/.local/share` on macOS and Linux, `%LocalAppData%` on Windows).

### Tools

| Tool | Purpose |
| :--- | :--- |
| `read_comic_metadata` | Returns an archive's metadata as JSON. |
| `update_comic_metadata` | Applies a JSON patch to a file or folder. |
| `extract_cover_image` | Extracts the cover or a page, as a file or as an image for vision models. Never overwrites an existing file. |
| `remove_comic_page` | Removes a page and repacks the archive. |
| `scan_comics` | Finds untagged or incomplete archives. |
| `search_external_metadata` | Searches ComicVine volumes and issues. |
| `scrape_comic_metadata` | Matches one archive against ComicVine and tags it. |
| `bulk_scrape_directory` | Matches and tags a folder. |
| `rename_comic_files` | Renames files from a template. |
| `list_metadata_backups`, `restore_comic_backup` | Lists snapshots and restores one. A restore can itself be undone. |
| `list_batch_jobs`, `restore_batch_job` | Lists batches and rolls one back all-or-nothing. |
| `get_backup_provenance` | Shows the source hash, cover hash, matched thumbnail and field changes for a snapshot. |
| `check_komga_server`, `sync_komga_book_or_series`, `audit_komga_library` | Komga connection check, targeted refresh and collection sync, and a list of unreadable books. |
| `get_comic_schema` | Returns the JSON schema for ComicInfo. |

## Using the library

Reference `InkTag.Core` and call it directly:

```csharp
using InkTag.Core;
using InkTag.Core.Images;

var editor = new MetadataEditor();

// Edit every comic in a folder.
BulkEditReport report = editor.BulkEditMetadata("/path/to/comics", comic =>
{
    comic.Publisher = "Dark Horse";
    comic.LanguageISO = "en";
});

// Compare two covers. The score runs from 0.0 to 1.0.
ulong hashA = editor.GetCoverHash("/path/to/a.cbz");
ulong hashB = editor.GetCoverHash("/path/to/b.cbz");
bool sameCover = PerceptualHashService.IsVisualMatch(hashA, hashB, threshold: 0.90);
```

## Documentation

* [CHANGELOG.md](CHANGELOG.md) lists what changed in each release.
* [docs/wiki/](docs/wiki/index.md) describes the architecture and APIs.
* [Issues](https://github.com/aurora7795/inktag/issues) are the roadmap and the list of known problems.

## License

See [LICENSE](LICENSE). Third-party licenses are in [THIRD_PARTY_LICENSES.md](THIRD_PARTY_LICENSES.md).
