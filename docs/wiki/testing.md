# Testing & Verification Guide

This page details the testing strategy and validation checklists for verifying the InkTag application.

---

## 🧪 Automated Testing Strategy

### 1. Unit & Integration Test Suite (`InkTag.Tests`)
* **Target Project**: `tests/InkTag.Tests/InkTag.Tests.csproj`
* **Test Classes & Coverage (249 Tests)**:
  * **`McpSecurityAndBackupTests` & `BatchRollbackAndProvenanceTests`**:
    * Automated pre-write `ComicInfo.xml` snapshot creation upon mutating tool invocation.
    * Strict read-only mode (`INKTAG_MCP_READ_ONLY=true` / `--read-only`) preventing all file modifications.
    * Batch rollback (`RestoreBatchJob`) restoring the files modified in a multi-file batch.
    * Journal recovery skipping a live rollback while another handle holds `rollback.lock`, then recovering once it is released.
    * Forensic provenance extraction (source SHA-256, cover dHash, matched thumbnail URL, diffs).
    * Snapshot retention management and manifest serialization.
  * **`DataSafetyRegressionTests`**: Unknown-field and legacy-tag preservation, rollback after renames and conversions, batch retention, restore ownership and undo, journal recovery, same-volume staging, and MCP cover-export and symlink sandboxing.
  * **`MatchingRegressionTests`**: Bulk volume choice, confidence ordering, issue number identity, and publisher lookup timeouts.
  * **`KomgaClientTests`**:
    * REST API authentication and connectivity verification against self-hosted Komga servers.
    * Series and book cache analysis, story arc to collections synchronization, and Docker/NAS path translation.
  * **`ComicBookInfoParserTests`**:
    * Parsing legacy ComicBookInfo JSON embedded in zip archive comments.
    * Upgrading legacy CBI properties to ComicInfo.xml v2.1 schema tags.
  * **`ThemeSettingsTests`**:
    * Dynamic runtime theme switching (`AppThemeMode.System`, `Dark`, `Light`) without app restarts.
    * Settings persistence and theme dictionary resolution.
  * **`BulkScrapeTests`**:
    * Queue initialization, filename parsing, and local cover extraction.
    * Smart series volume grouping, volume lifespan year scoring, on-demand candidate thumbnail hashing for issues > #50.
    * Candidate confidence ranking, issue number matching, and visual similarity badge / tooltip generation.
    * Metadata writing back to CBZ archives and auto-renaming archives on disk (`renameFiles: true`).
  * **`RenamingTests`**:
    * Standard template formatting, story title inclusion, numberless formatting, and decimal/fraction issue padding.
    * Illegal filesystem character sanitization, Windows reserved device name escaping (`CON`, `PRN`, `AUX`, `NUL`, `COM1-9`, `LPT1-9`, `CLOCK$`), trailing period/whitespace trimming, and graceful empty token/parenthesis collapsing.
    * Scanner tag handling: clearing scanner/release tags by default, and preserving tags when `{ScanInfo}` is requested.
    * Collision detection across batch files and against existing disk paths.
    * Atomic file renaming and batch execution.
  * **`MetadataEditorTests`**:
    * Deserialization of valid and invalid `ComicInfo.xml` schemas.
    * Validation of schemas against official XSD (`ComicInfo.xsd`), skipping missing files, and throwing on malformed XML.
    * Dynamic JSON patch application (`ApplyJsonPatch`), warning on unrecognized patch keys.
    * Property-level diff generation (`GetMetadataDiff`).
    * JSON Schema generation (`ExportJsonSchema`).
    * ZipSlip protection: verification that entry keys containing `../` traversal sequences cannot escape temporary directories.
    * Repacking safety: atomic swaps, rollback on failed edit callbacks, CBR to CBZ output conversion, and backup file cleanup.
    * In-memory fast-path: verifying direct in-memory `ZipArchive` metadata and cover extraction without temp disk files.
    * Network share concurrency: `OpenReadOptimized` allowing concurrent reads during external open file locks.
    * Parallel directory scanning: index-preserved alphabetical sorting, real-time `IProgress` callbacks, and clean cancellation.
    * Asynchronous API execution: `ReadMetadataAsync`, `EditMetadataAsync`, `BulkEditMetadataAsync`, `CancellationToken` cancellation, and progress reporting.
    * Custom domain exceptions: verifying `InkTagException`, `ComicArchiveException`, `ComicArchiveCorruptException`, and `MetadataXmlSanitizationException` inheritance and diagnostic context.
  * **`ScraperTests`**:
    * `PerceptualHashService`: 64-bit dHash generation and Hamming distance computation.
    * `ComicFilenameParser`: Smart extraction of series, volume, decimal issues, years, and 2-level ancestor directory traversal.
    * `ComicVineProvider`: Volume search parsing, HTML entity decoding, description fallbacks, volume lifespan scoring, and publication edition aliases.
  * **`VolumeRankingTests`**: `ComicVineProvider.RankVolumes` — exact/normalized title match beats newer differently-named volumes, year-less ranking by issue count, leading "The" and punctuation ignored, contains/any fallbacks.
  * **`ResponsiveLayoutTests`**: `WindowWidthTiers.FromWidth` thresholds, effective Rail/Inspector visibility per tier, overlay toggling and mutual exclusion in Narrow, persisted preferences untouched, selection opening the inspector overlay, and overlays closing on leaving Narrow.
  * **`ComicStatusFlagsTests`**: `ComicItemViewModel` status flags (`IsStatusError` / `IsStatusUntagged` / `IsStatusModified` / `IsStatusTagged`) are mutually exclusive, follow `StatusBadgeText` precedence, and changing them never marks the comic dirty.
    * ViewModels: Tooltip formatting, status badge resolution, and API key required dialog flows.
  * **`AgentOperationsTests`**:
    * Top-level vs. recursive directory scanning (`ScanDirectory`) and missing metadata field detection.
    * Single-file and directory metadata updates (`UpdatePath`) with dry-run diff previews and live bulk editing.
  * **`LruImageCacheTests` & `AppLoggerTests`**:
    * `LruImageCache` null/empty-key handling and capacity clamping (smoke coverage).
    * Thread-safe log writing to a custom path, `LogDebug` gating on `IsDebugEnabled`, and `AppSettings.EnableDebugLogging` synchronization.
  * **`UpdateServiceTests`**:
    * Version tag parsing (`TryParseVersion`) and dynamic `CurrentAppVersion` resolution from executing assembly metadata.

---

## 📋 Manual Quality Checklist

> [!NOTE]
> For active, issue-specific verification activities queued for testing at the keyboard, refer to the living [**Manual Testing Queue (`docs/manual_testing.md`)**](../manual_testing.md).

### Phase 1: Directory Operations & Scanner UX
1. **Open Directory**: Click *Open Folder*, pick a path with mixed folders and archives. Check that scanning runs in parallel on background threads with real-time numeric progress (`Scanning: X/Y files`).
2. **Cancel Scan**: Click `✕ Cancel` during a long scan. Confirm the scan stops immediately and retains whatever files were already processed.
3. **Recursive Scan**: Toggle the recursive scan checkbox, reload, and verify that archives located inside subfolders populate correctly.

### Phase 2: Metadata Editing & Scraping
1. **Inline Edit**: Double-click the `Series` cell of a loaded item, change it, and press Enter. Verify the cell background turns light yellow/indicates "unsaved".
2. **Input Validation**: Select a cell, type invalid data (e.g. Year = `"99"` or `"10000"`), and confirm:
   * A red outline appears around the cell.
   * A validation message is visible in tooltips.
   * The "Save All" button in the toolbar is disabled.
3. **Series Search Wizard**: Click *Series Wizard*, search for a volume (e.g. "100 Bullets"), verify publisher badges and description snippets display cleanly.

### Phase 3: Bulk Actions & Agent Tools
1. **Selection & Apply**: Highlight multiple rows in the DataGrid. In the sidebar's Bulk Edit tab, check the `Publisher` box, enter `"DC Comics"`, and click *Apply*. Verify that all selected rows update in memory.
2. **CLI JSON Execution**: Run `dotnet run --project src/InkTag.Cli/InkTag.Cli.csproj -- schema --json` and verify clean JSON output.
3. **MCP Stdio Communication**: Launch `dotnet run --project src/InkTag.Mcp/InkTag.Mcp.csproj` and test tool calls (`read_comic_metadata`, `update_comic_metadata`, `extract_cover_image`, `scan_comics`, `get_comic_schema`).

### Phase 4: Save & Safety
1. **Save Batch**: Click *Save All*. Verify saving runs in the background while updating the progress bar.
2. **Safety check**: Verify no backup `.bak` files are left in the source directory.
3. **Verify Integrity**: Open one of the saved `.cbz` files using a standard archive viewer, extract `ComicInfo.xml`, and check that the edited properties are present and serialized correctly.

## Continuous Integration

`.github/workflows/ci.yml` builds `InkTag.slnx` (Release) and runs `tests/InkTag.Tests` on `ubuntu-latest`, `windows-latest`, and `macos-latest` for every push to `main` and every pull request (`fail-fast: false`, so one OS failing doesn't hide the others; superseded runs on the same ref are cancelled). `release.yml` (version tags only) re-runs the tests per platform before packaging.
