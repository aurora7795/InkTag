# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [Unreleased]

### Added
- **Tagging Workspace**: An in-window review loop (Layout Exploration D) for tagging a batch without modal dialogs. It shows the local cover and parsed filename query, ranked ComicVine candidates with match confidence, and a field-by-field diff with per-field checkboxes and a fill-missing / overwrite toggle. A bottom bar tracks progress ("Reviewing 12 of 47") with Skip, Apply and Apply & Next; Enter applies and advances, Space or Esc skips. Open it from the dashboard's "Review Untagged Queue" or Tools > Tagging Workspace; it reviews the grid selection, or all untagged comics when nothing is selected. Applied rows are marked modified and saved with Save All. Resolves [#44](https://github.com/aurora7795/inktag/issues/44).

### Changed
- **README Screenshots and Demo**: The README now shows the Overview, Grid, Details panel and Cover Wall, with a short animated demo, all taken from a sample library of generated covers (`docs/images/`).
- **README Rewritten**: The README now matches v0.18.0 and drops the marketing wording, emoji and duplicated roadmap history. It lists every CLI command and MCP tool, the Komga login variables, and the per-platform backup location, and fixes the library example. The roadmap moved to GitHub Issues ([#90](https://github.com/aurora7795/InkTag/issues/90)).

### Fixed
- **Flaky Backup and Rollback Tests**: `AgentOperationsTests`, `ArchiveRepackStructureTests`, `CoreBugFixTests` and `DuplicateEntryTests` write archives through `MetadataEditor`, which records backups in the process-global backup directory and takes the shared rollback lock. They ran in parallel with the tests that redirect that directory, so a stray backup or lock handle could break the batch-list and rollback-lock tests intermittently. They are now in the `ProcessStateTests` collection. Resolves [#98](https://github.com/aurora7795/inktag/issues/98).
- **Tagging Workspace Showing Through Other Views**: On the Overview, Grid and Cover Wall tabs the hidden Tagging Workspace panels ("Local comic", "Field changes", "ComicVine candidates", and the bottom action bar) were drawn on top of the page. The visibility binding was being resolved against the workspace view model, so it never hid; it now sits on a wrapper panel in `MainWindow.axaml`.
- **Grid Values Not Validated Before Saving**: Year, Month, Day and Volume are now validated on every edit, not just on load. An invalid value such as Year `99` or Month `13` sets the row's error state, disables Save All, and is cleared once corrected. Resolves [#85](https://github.com/aurora7795/InkTag/issues/85).
- **Page Lost From Archives With Duplicate Entry Names**: Saving metadata or removing pages no longer drops an image when an archive holds two entries with the same name, or names differing only in case. The extra entries are kept under unique names (`001 (2).jpg`). Duplicate `ComicInfo.xml` entries are still tolerated. Resolves [#69](https://github.com/aurora7795/InkTag/issues/69).
- **Running Rollback Protected From Other Processes**: A second InkTag process (GUI, CLI or MCP server) starting up while a batch rollback was mid-swap treated its live journal as crash debris and could revert files the first process was still swapping. `RestoreBatchJob` and journal recovery now hold an exclusive `rollback.lock` file in the backup directory; recovery is skipped while another process holds it, and `RestoreBatchJob` fails with a clear message instead of racing. The operating system releases the lock when its holder exits, so recovery after a real crash is unchanged. Resolves [#70](https://github.com/aurora7795/InkTag/issues/70).
- **Unsaved Edits Survive Reloads**: Refresh Grid (F5), Open Folder, Bulk Auto-Tag and Roll Back Last Batch now ask whether to save, discard or cancel when rows have unsaved edits, instead of silently discarding them. Cancel leaves the grid untouched; Bulk Auto-Tag prompts before the queue opens so tagging works from saved data. Resolves [#71](https://github.com/aurora7795/inktag/issues/71).

---

## [0.18.0] - 2026-12-24

### Added
- **CI Workflow**: Added `.github/workflows/ci.yml` to build `InkTag.slnx` and run the unit tests on Ubuntu, Windows, and macOS for every push to `main` and every pull request, so platform-specific test failures surface before a release tag is pushed.
- **Batch IDs for Directory Updates**: Directory-wide metadata updates (CLI `update`, MCP `update_comic_metadata`) now run as a batch and return a `BatchJobId`, so they can be rolled back in one go. Resolves [#74](https://github.com/aurora7795/InkTag/issues/74).
- **Publisher & Imprint written for user-chosen volume matches**: ComicVine stores publisher/imprint on the volume and returns them as `null` in issue detail payloads, so saved archives never received a Publisher — even when the wizard clearly showed one. `ComicVineProvider.FetchComicMetadataAsync` now enriches every issue detail with the volume's `publisher.name`/`imprint.name` (cached under `cv_volume_*`, one extra API hit per volume per batch, fails soft). Writing is provenance-gated (`BulkScrapeQueueItem.VolumeUserChosen`): the fields are only saved when the user explicitly picked the volume (Series Search Wizard, "Rematch unmatched" with a chosen series, or manual candidate confirmation), because automatic ranking cannot distinguish publisher editions — licensed reprints frequently share near-identical cover art, so an automatic match may confidently land on the wrong edition. Fully automatic paths (queue `ProcessQueueAsync`, CLI `scrape`, MCP auto-scrape) leave Publisher/Imprint untouched.

### Changed
- **Backup Retention**: The 1,000-snapshot limit no longer splits a batch. Older snapshots stay while any snapshot from the same batch is within the limit. Resolves [#74](https://github.com/aurora7795/InkTag/issues/74).
- **Restores Are Undoable**: `RestoreBackup` snapshots the current state first (`RestoreUndo`). A restore without an ID ignores those undo points, so repeating it is harmless. Resolves [#77](https://github.com/aurora7795/InkTag/issues/77).
- **Issue Number Matching**: Signs, words and fractions are now significant: `-1`, `Annual 1` and `½` no longer match issue `1`. `Annual 1` still matches issue 1 of a volume titled "Annual". Resolves [#80](https://github.com/aurora7795/InkTag/issues/80).

### Fixed
- **Unsaved Edits Lost on Close**: Choosing Save when closing no longer discards edits if the CBR prompt is declined, the save is cancelled, or rows fail validation. The window stays open instead. Resolves [#72](https://github.com/aurora7795/InkTag/issues/72).
- **Unknown ComicInfo Fields Deleted on Save**: Elements InkTag doesn't model (e.g. `Translator`, `GTIN`, `StoryArcNumber`) are now preserved by every write. Resolves [#73](https://github.com/aurora7795/InkTag/issues/73).
- **Rollback After Conversion or Rename**: Backups follow archives that InkTag renames or converts from CBR to CBZ. Previously one such file blocked its whole batch from rolling back. Resolves [#74](https://github.com/aurora7795/InkTag/issues/74).
- **Crash-Safe Archive Swaps**: Replacement archives are staged beside the comic and renamed into place, rather than copied from the system temp folder. An interruption can no longer leave a partial comic on another drive or network share. Resolves [#75](https://github.com/aurora7795/InkTag/issues/75).
- **Legacy Tags Lost**: ComicBookInfo tags in a zip comment now survive page removal, edits to comics that also have `ComicInfo.xml`, and backup restores. Resolves [#76](https://github.com/aurora7795/InkTag/issues/76).
- **Restoring Untagged Comics**: Restoring a comic that had no metadata removes `ComicInfo.xml` instead of leaving an empty one. Resolves [#76](https://github.com/aurora7795/InkTag/issues/76).
- **Rollback Recovery on Unmounted Drives**: An interrupted rollback keeps its recovery journal until every file is accounted for. Resolves [#78](https://github.com/aurora7795/InkTag/issues/78).
- **Bulk Auto-Tag Picking Lookalike Series**: Bulk matching now ranks volumes like single-file search, so "Batman" no longer resolves to a newer "Batman Beyond". Resolves [#79](https://github.com/aurora7795/InkTag/issues/79).
- **Cover Match Scoring**: A similar cover can no longer auto-apply the wrong issue number or an incompatible year, and a good cover match never lowers confidence. Resolves [#80](https://github.com/aurora7795/InkTag/issues/80).
- **MCP Bulk Failures**: Failed files are reported with their path and error instead of `{}`. The CLI also lists them. Resolves [#81](https://github.com/aurora7795/InkTag/issues/81).
- **MCP Cover Images**: `extract_cover_image` returns a real MCP image block instead of base64 inside text. Resolves [#81](https://github.com/aurora7795/InkTag/issues/81).
- **Case-Only Rename Collisions**: On case-sensitive filesystems, a colliding rename no longer leaves the file under a temporary name. Resolves [#82](https://github.com/aurora7795/InkTag/issues/82).
- **Rematched Rows Saving the Previous Issue's Metadata**: Matching a Bulk Auto-Tag row to a different issue now clears its cached metadata. Previously, a row rematched after a failed save wrote the old issue's details. Resolves [#83](https://github.com/aurora7795/InkTag/issues/83).
- **Wizard Anchor Rows Adopted the Wizard's Context-Free Confidence**: A manually picked issue applied from the Series Search Wizard showed ~50 % Confidence (and thus Review Needed / odd green-red badges) in the queue even when Series, Issue and cover all matched perfectly. Wizard candidates are scored against the series-only search query (no issue number, no local cover hash yet), freezing `MatchConfidence` around 0.5; the anchor row adopted that stale value verbatim. Both adoption points (Bulk Auto-Tag context menu in `BulkScrapeQueueWindow` and the standalone wizard in `MainWindow`) now re-score the selected result against the target row's own parsed query + local cover hash before assigning it — the same thing `ScraperMatchWindow` had always done correctly.
- **Honest Confidence Tooltip**: The tooltip rendered `✓ Series` for any non-empty string and `✓ Year`/`✓ Cover Date` unconditionally, so rows like "50 % but everything ✓" were unexplainable. The Series and Year lines now actually compare file query vs candidate (✓ equal, ~ close/contains/within-volume-run, ✗ mismatch, ○ unknown), show both sides' values (e.g. `file 2022 vs candidate 2023`), and explicitly flag when the severe year-mismatch penalty was applied.
- **Series Search Wizard now applies to all highlighted Bulk Auto-Tag rows**: Choosing a series (e.g. *Solo Leveling - Altaverse*) via the queue context menu previously updated only the single row the menu was opened on. Now all highlighted rows are updated: the anchor row receives the exact issue picked in the wizard, and every other highlighted row is matched to its own issue within the chosen volume (parsed issue number + cover similarity ranking), overwriting previous candidates. Already-saved rows are never touched, the wizard shows a hint banner with the affected row count, and with a multi-row selection the queue-wide "Rematch remaining unmatched" side effect no longer fires (the selection is the scope). Single-row flows keep the checkbox exactly as before (`BulkScrapeQueueService.RematchSelectedItemsWithSeriesAsync`, `BulkScrapeQueueViewModel.RematchSelectedItemsWithSeriesAsync`, `BulkScrapeQueueWindow.ContextSeriesWizard_Click`).
- **Clobbered Confidence & Cover Match scores after Rematch**: Both rematch pipelines shared one mutable ComicVine candidate object list across queue items, so ranking row *N* overwrote `MatchConfidence`/`VisualSimilarity` on candidates already assigned to rows *1…N-1*. Every re-matched row displayed the *last* ranked item's scores (e.g. an identical bogus 20 % across the whole selection while the matches were actually 95–100 %). Ranked results are now cloned per item (mirroring the main `ProcessQueueAsync` pipeline), so each row keeps its own scores. Rematch additionally computes the local cover dHash on demand when the main queue pipeline never ran for an item, restoring visual confirmation in that case (`BulkScrapeQueueService.RematchItemsWithSeriesCoreAsync`).

### Security
- **MCP Cover Export Could Overwrite Files**: `extract_cover_image` now refuses existing files, non-image extensions and pages that aren't images. Previously a crafted comic could replace any file inside the allowed roots.
- **MCP Sandbox Symlink Bypass**: Symlinked parent directories are now resolved before the allowed-roots check, and directory tools skip files that resolve outside the roots.
- **Restore From Another Comic's Backup**: A snapshot can only be restored to the comic it came from. Resolves [#77](https://github.com/aurora7795/InkTag/issues/77).

---

## [0.17.0] - 2026-12-21

### Changed
- **UI Review Quick Fixes**: Renamed the "Library Grid" view to **Grid** (it clashed with the **Library** panel), replaced the Grid's "Untagged" checkbox column (a ✓ meant *untagged*) with a **Status** badge column (`ERROR` / `UNTAGGED` / `MODIFIED` / `TAGGED`, sortable), gave every toolbar button a distinct icon (Auto-Tag 🏷️, Sync to Komga ☁️, Library 🗂️) and matched the Overview quick actions, added `AutomationProperties.Name` to the icon-capable toolbar buttons so screen readers announce names instead of emoji, and removed duplicated info (folder path no longer repeated in the status bar; the comic count now appears once per view).
- **Renamed "Rail" to "Library" and "Inspector" to "Details" in the UI**: Toolbar toggles, View menu entries, and tooltips now say **Library** and **Details** instead of the design-jargon "Rail" and "Inspector". Code identifiers and saved settings are unchanged.
- **Responsive Main Window Layout (3 width tiers)**: `MainWindow` now adapts to its width. **Full** (≥1300px) is unchanged. **Compact** (1000–1299px) makes secondary toolbar buttons icon-only (tooltips kept; **Open Folder** and **Auto-Tag** keep labels), shortens the recursive checkbox, wraps the filter bar to two rows (fixing the search box overlapping the "Showing X of Y comics" count), and caps the inspector at its minimum width. **Narrow** (<1000px) auto-collapses the Library Rail and Inspector into transient overlays (Rail/Inspector toggles open them, selecting a comic opens the inspector, `Esc` closes them) without touching the saved `IsRailVisible` preference. The Untagged and File Name columns are now frozen, the Untagged column no longer clips its header, and the window `MinWidth` drops from 950 to 800.

### Fixed
- **ComicVine Volume Resolution for Popular Series (Batman)**: Volume search now requests 100 results per page (up to 3 pages) instead of ComicVine's default 10, issue search requests 50 instead of 10, and volume selection ranks exact/normalized title matches before start year (previously the newest volume with a start year at or before the file's year won, even if it was "Batman Family"). Volume-first resolution no longer requires a year, so TPBs and undated files resolve too, up to 3 matching volumes are searched, and candidate confidence is recalculated after the volume start year is known. Reported in GitHub Discussions.
- **Flaky `CliBackupAndBatchTests` (shared global backup directory)**: `BulkScrapeTests`, `GuiViewModelBugFixTests` and `MetadataEditorTests` write backups with generated batch ids but weren't in the `ProcessStateTests` xUnit collection, so they could land batches in the static custom backup directory another test had set (`batchCount` 2 instead of 1). They now run serialized with the other backup-dir tests. `InkTagVersion_ResolvesValidSemverString` also asserts semver shape instead of a pinned version, so release bumps no longer break it.

---

## [0.16.0] - 2026-12-06

### Added
- **CLI Shell Autocompletion (`completion` subcommand)**: Added `inktag completion <bash|zsh|fish|powershell>` (`CompletionGenerator`) to generate shell autocompletion scripts covering subcommands, options, and `.cbz`/`.cbr` file arguments. Resolves [#46](https://github.com/aurora7795/InkTag/issues/46).
- **Cover Wall Active-Card Highlight & Match Confidence Badge**: Added reactive `IsActive` border highlighting (`AppAccentBrush`) on the selected Cover Wall card and surfaced `LastMatchConfidence` as a `Cover X%` badge after single-issue, series-wizard, or bulk auto-tagging. Resolves [#63](https://github.com/aurora7795/InkTag/issues/63).
- **CLI Backup & Batch Rollback Subcommands**: Added `backup list [archivePath] [--limit <n>]`, `backup restore <archivePath> [--id <snapshotId>] [--dry-run]`, `batch list [--limit <n>]`, and `batch rollback <batchJobId>` subcommands to `InkTag.Cli` with standard and `--json` outputs, provenance metadata, and `redoBatchJobId` support. Resolves [#42](https://github.com/aurora7795/InkTag/issues/42).
- **GUI View Mode & Rail State Persistence**: Added `LastActiveViewMode` and `IsRailVisible` to `AppSettings` and wired `MainWindowViewModel` to restore and persist the user's active view mode and Library Navigation Rail visibility across sessions. Resolves [#41](https://github.com/aurora7795/InkTag/issues/41).
- **Cover Wall Visual Gallery View (Exploration B)**: Added `🖼️ Cover Wall` as a 3rd view mode in `MainWindow` alongside Overview and Library Grid, featuring cached cover thumbnails, status ribbons (`UNTAGGED`, `MODIFIED`, `CBR`, `ERROR`), a card size zoom slider (`120px–360px`), quick sorting (`Default`, `Series`, `IssueNumber`, `Publisher`, `UntaggedFirst`), per-card quick actions (`Auto-Tag`, `Inspect`, `Open`), and seamless Library Rail & Inspector Drawer integration. Resolves [#43](https://github.com/aurora7795/InkTag/issues/43).

### Changed
- **Cover Wall Virtualization & Viewport-Aware Thumbnail Loading**: Replaced the non-virtualized `WrapPanel` in Cover Wall with row-chunked `CoverWallRows` inside a `VirtualizingStackPanel` (`ContainerPrepared` / `ContainerClearing`) and bounded per-item `CancellationTokenSource` thumbnail loading, preventing visual tree bloat and 200-entry LRU cache thrashing on large libraries. Resolves [#62](https://github.com/aurora7795/InkTag/issues/62).
- **Test Isolation in `BulkEditRulesViewModelTests`**: Passed an isolated temporary `AppSettingsService` to `MainWindowViewModel` in `BulkEditRulesViewModelTests` so unit tests do not read or mutate `~/.config/InkTag/settings.json`. Resolves [#64](https://github.com/aurora7795/InkTag/issues/64).

### Fixed
- **Cover Wall `ReflectionBinding` & macOS `NativeMenuItem` Toggles**: Removed `(vm:MainWindowViewModel)` casts in `MainWindow.axaml` Cover Wall `DataTemplate` bindings that caused a runtime startup crash, and wired `ToggleRecursiveCommand`, `ToggleRailCommand`, and `ToggleInspectorCommand` onto the macOS `NativeMenuItem` View menu entries.
- **Status Bar Scan Cancel Button Anchor**: Moved the `✕ Cancel` button immediately after the fixed-width `ProgressBar` and before the dynamic `ProgressText` in `MainWindow.axaml` so it remains stationary during rapid directory scans. Resolves [#49](https://github.com/aurora7795/InkTag/issues/49).
- **Velopack In-Place Updates on macOS & Linux AppImage**: Updated `.github/workflows/release.yml` to distribute the Velopack-packaged `InkTag.app` (from `vpk pack` `*Portable.zip`) and `vpk pack`-generated Linux `.AppImage` with valid `sq.version` nuspec metadata and updater binaries, and updated `UpdateService.IsInstalledMode` to treat `UpdateManager.IsInstalled` as authoritative when a manager is present. Resolves [#16](https://github.com/aurora7795/InkTag/issues/16).

---

## [0.15.0] - 2026-11-27

### Added
- **Library Health Dashboard & Navigation Rail**: Implemented layout directions A and C (`docs/design/README.md`) in `InkTag.Gui`. Added an Overview Health Dashboard featuring 4 metric diagnostic tiles (% Tagged, Untagged, Modified, and Read/Archive Errors), a "Needs Attention" issue queue with direct row inspection, primary quick action shortcuts (Bulk Auto-Tag, Bulk Rename, Komga Sync), and recent batch job status with instant one-click rollback. Introduced a collapsible ~220px Library Navigation Rail with persistent smart lists and alphabetical browse hierarchy for Publishers and Series, allowing users to drill into specific series with one click and breadcrumb resets while preserving full 35-column spreadsheet editing and inspector capabilities. Resolves [#38](https://github.com/aurora7795/InkTag/issues/38).
- **Atomic Batch Rollback & Redo Points**: Refactored `MetadataBackupService.RestoreBatchJob` from a sequential, best-effort loop into a two-phase atomic operation. Rollbacks execute pre-flight validation across all target archives and stage replacement CBZs in an isolated directory via `ArchiveSwapService.StageMetadataXml` before touching target archives. An on-disk recovery journal (`batch_rollback_<batchJobId>_<guid>.journal.json`) guards the swap phase with in-process rollback and automatic crash recovery (`RecoverPendingBatchJournals`) on startup. Completing a batch rollback automatically generates a redo point (`redo_<batchJobId>_<guid>`), exposed in MCP tool responses via `redoBatchJobId`, allowing users and AI agents to reverse rollbacks. Resolves [#21](https://github.com/aurora7795/InkTag/issues/21).
- **Manual Testing Queue (`manual_testing.md`)**: Established [`docs/manual_testing.md`](docs/manual_testing.md) (with root symlink [`manual_testing.md`](manual_testing.md)) as the persistent QA ledger for tracking issue-specific manual testing activities and verification steps before hands-on keyboard testing.
- **GitHub Issue Capture & Tracking Protocols**: Updated repository guidelines (`.agents/AGENTS.md`, `CLAUDE.md`, `.agents/skills/planner.md`, `.agents/skills/audit.md`, `.agents/workflows/build_cycle.md`) establishing GitHub Issues as the canonical backlog for all pending work, technical debt, and deferred items.
- **GitHub Issue Templates**: Added structured issue templates under `.github/ISSUE_TEMPLATE/` (`bug_report.md`, `feature_request.md`, `deferred_work.md`) and established repository labels for `deferred` and `tech-debt`.
- **Backlog Population (#29–#38)**: Audited existing review reports (`docs/review-remediation-plan-2026-09-01.md`) and design explorations (`docs/design/README.md`) to file 10 comprehensive GitHub Issues covering archive repack integrity (#29), page-strip provenance (#30), atomic persistence (#31), secrets permissions (#32), bulk scrape memory (#33), image cache reclamation (#34), Windows filename sanitization (#35), scraper series alias extraction (#36), Komga HTTP warning (#37), and GUI health dashboard / navigation rail (#38).

### Changed
- **Consolidated GUI Image/Hash Caches & Shared Comic File Discovery**: Introduced `SharedImageResources` in `InkTag.Gui` to share a single `ArchiveCoverService`, `RemoteThumbnailCache` (`120` entries), `ThumbnailHttpClient`, and bounded `500`-entry perceptual hash cache across `SeriesItemViewModel`, `CandidateItemViewModel`, `BulkScrapeItemViewModel`, `MainWindow`, `ScraperMatchWindow`, and `SeriesSearchWizardWindow`. Extracted `AgentOperations.CollectComicFiles` (backed by `MetadataEditor.IsSupportedComicFile`) and adopted it in `CliApp` and `ComicTools` to eliminate duplicated extension filters and ensure macOS `._*` AppleDouble files are excluded. Resolves [#61](https://github.com/aurora7795/InkTag/issues/61).
- **Bulk Scrape Hover Tooltip ShowDelay**: Increased `ToolTip.ShowDelay` across `BulkScrapeQueueWindow`, `ScraperMatchWindow`, and `SeriesSearchWizardWindow` columns (Status, Filename, CBR Badges, Parsed Queries, Match Confidence, Local & Remote Covers) from an aggressive 100ms to standard 400ms, eliminating disruptive flickering popovers during incidental mouse transit across the table. Resolves [#47](https://github.com/aurora7795/InkTag/issues/47).
- **Append-Oriented Backup Journal**: Refactored `MetadataBackupService` to log backup mutations into an append-oriented journal (`backups_journal.jsonl`) rather than reading, deserializing, and atomically rewriting the entire 1,000-entry manifest (`backups_manifest.json`) on every single archive edit. Compaction is triggered automatically once 50 uncompacted entries accumulate (or via `Flush()` / `CompactJournal()` and any manifest query/restore), eliminating $O(n)$ full-file rewrite thrashing during large batch auto-tagging runs while preserving atomic guarantees, crash safety, and full provenance fidelity. Resolves [#20](https://github.com/aurora7795/InkTag/issues/20).
- **Dynamic Assembly Version Resolution**: Introduced `InkTagVersion.Current` resolving the application version dynamically from assembly metadata (`AssemblyInformationalVersion` / `AssemblyName.Version`), replacing an obsolete `"0.12.0"` fallback literal in `ComicVineProvider.GenerateTaggingNote` to guarantee accurate provenance tagging notes across CLI, GUI, and MCP hosts. Resolves [#39](https://github.com/aurora7795/InkTag/issues/39).
- **CLI System.CommandLine Migration**: Migrated `InkTag.Cli` from an 800+ line hand-rolled argument parser to Microsoft's `System.CommandLine`, enabling standard `--option=value` syntax, typed argument binding, and POSIX flag handling across all subcommands while preserving byte-identical `--json` output contracts and legacy direct-path invocations. Added end-to-end integration test coverage across all CLI subcommands in `CliAppTests`. Resolves [#22](https://github.com/aurora7795/InkTag/issues/22).
- **Release Cover Bytes in Bulk Scrape Queue**: Added `BulkScrapeOptions.DiscardCoverBytesAfterHash` (default `true`) to null out `LocalCoverBytes` and `TrueCoverBytes` on queue items once perceptual dHash computation and candidate evaluation finish. Updated `BulkScrapeItemViewModel` to evaluate `LocalCoverHash` so visual match labels and tooltips accurately distinguish missing local covers from discarded byte buffers, freeing large amounts of memory and reducing GC heap pressure during batch processing. Resolves [#33](https://github.com/aurora7795/InkTag/issues/33).
- **Persistent Logging Stream**: Refactored `AppLogger` to hold an open `StreamWriter` with `AutoFlush` and memory-tracked file size checks, replacing per-line `File.AppendAllText` and filesystem metadata stat calls to eliminate I/O lock contention during multi-threaded batch operations. Resolves [#19](https://github.com/aurora7795/InkTag/issues/19).
- **Series Alias Resolver**: Extracted franchise-specific title expansion rules (e.g. Buffy series and season patterns) out of `MetadataScraperService` into a dedicated `SeriesAliasResolver` class with test coverage for title permutations and subtitle expansions. Resolves [#36](https://github.com/aurora7795/InkTag/issues/36).
- **Image Cache Documentation**: Updated `LruImageCache` class and method XML documentation to accurately reflect its reference-dropping bounded cache design and explain why explicit bitmap disposal was removed in v0.13.0 to prevent layout pass native crashes. Resolves [#34](https://github.com/aurora7795/InkTag/issues/34).

### Security
- **MCP SSRF, Workspace Boundary, and Read-Only Hardening**: Hardened `InkTag.Mcp` (`ComicTools`) against SSRF and credential forwarding in `CheckKomgaServer` (disallowing cloud metadata hosts, non-HTTP(S) schemes, and forwarding stored Komga credentials to overridden URLs), enforced `ValidatePathAccess` on `RestoreBatchJob` and path filtering on `ListMetadataBackups` / `ListBatchJobs`, enforced `EnsureWriteAccess` on disk-writing `ExtractCoverImage` calls and `SyncKomgaBookOrSeries` mutations, resolved symlinks via `ArchiveSecurity.ResolveRealPath`, rejected empty/whitespace paths, and removed internal `allowedRoots` disclosure from error messages. Resolves [#54](https://github.com/aurora7795/InkTag/issues/54).
- **Archive Extraction, XML, Renamer, and Settings Hardening**: Added `ArchiveSecurity.SafeExtractArchive` and `CopyStreamWithLimit` to reject symlink/reparse-point archive entries and enforce entry-count (`10,000`), per-entry (`256 MiB` / `16 MiB` metadata), and total uncompressed size (`2 GiB`) limits across `ArchiveSwapService` and `ComicArchiveHandler`. Added `DtdProcessing.Ignore` and `XmlResolver = null` to `ComicInfoXmlSanitizer.ValidateXml`, switched `AppLogger.OpenLogFolder` to `ProcessStartInfo.ArgumentList`, enforced filename-only containment in `ComicFileRenamer.RenameFile`, validated backup/snapshot paths in `MetadataBackupService`, and applied `0600` permissions on staged temp files in `AtomicFile.WriteAllText` before `File.Move` to eliminate the settings permission TOCTOU window. Resolves [#56](https://github.com/aurora7795/InkTag/issues/56).
- **Komga Plaintext Credential Warning**: `KomgaClient.CleanServerUrl` now detects unencrypted `http://` configurations for remote/non-loopback servers and emits an explicit `AppLogger.LogWarning`, notifying users that API keys and authentication credentials are being transmitted in plaintext and recommending HTTPS. Resolves [#37](https://github.com/aurora7795/InkTag/issues/37).
- **Restrict File Permissions on Settings**: `AppSettingsService.SaveSettings` now enforces POSIX permissions `0600` (`UserRead | UserWrite`) on `settings.json` and `0700` (`UserRead | UserWrite | UserExecute`) on the containing configuration directory on Linux and macOS, preventing local multi-user exposure of stored ComicVine and Komga credentials. Resolves [#32](https://github.com/aurora7795/InkTag/issues/32).

### Fixed
- **Komga Test Connection Settings Overwrite**: Fixed `SettingsWindow.TestKomga_Click` constructing a blank `AppSettings` and calling `SaveSettings` to disk, which wiped persisted ComicVine API keys, themes, and other settings even when cancelling the dialog. Now instantiates `KomgaClient` directly with in-memory credentials. Resolves [#50](https://github.com/aurora7795/InkTag/issues/50).
- **Library Scan vs. Cover Load CTS Collision**: Decoupled `MainWindowViewModel.TriggerActiveComicCoverLoad` from `_scanCts` by introducing a dedicated `_coverLoadCts`, disposing replaced `CancellationTokenSource` instances, catching non-cancellation exceptions in `TriggerActiveComicCoverLoad`, and implementing `IDisposable` on `MainWindowViewModel` and `BulkScrapeQueueViewModel`. Resolves [#51](https://github.com/aurora7795/InkTag/issues/51).
- **Bulk Scrape `IsRunning` Lockup & Status Badge Notifications**: Fixed `BulkScrapeQueueViewModel.ApplyMatchedAsync` returning early before `try/finally` when no eligible items were selected (which left `IsRunning` permanently `true`), synchronized `_isExtractingFallback` in `BulkScrapeItemViewModel` using `Interlocked`, and added `PropertyChanged` notifications for `ComicItemViewModel.StatusBadgeText`. Resolves [#52](https://github.com/aurora7795/InkTag/issues/52).
- **MCP `ScrapeComicMetadata` Converted Path, Async/Cancellation, & Dry-Run Bounds**: Fixed `ComicTools.ScrapeComicMetadata` discarding the converted `.cbz` path returned by `StripFirstPage`, recomputed `coverDHash` on the post-strip cover, converted `SearchExternalMetadata`, `ScrapeComicMetadata`, and `BulkScrapeDirectory` from `.GetAwaiter().GetResult()` to `async Task<string>` with `CancellationToken` support, added explicit merge-mode validation, and validated `pageIndex` bounds in `RemoveComicPage` dry-run previews. Resolves [#55](https://github.com/aurora7795/InkTag/issues/55).
- **CBR-to-CBZ Collision Protection, Page Sort Consistency, & XML/Patch Edge Cases**: Prevented `ArchiveSwapService` and `ComicArchiveHandler.RemoveArchivePages` from silently deleting a pre-existing `.cbz` when converting a `.cbr` of the same stem; unified `GetImageEntries` and `ExtractCoverImageBytes` page sorting to use normalized relative paths (`Replace('\\', '/')`) matching `RemoveArchivePages` and filtered Windows `'\'` directory entries; cleared read-only attributes on `ComicInfo.xml` before overwriting; added `decimal` support to `MetadataEditor.ApplyJsonPatch` (`CommunityRating`); and preserved valid UTF-16 surrogate pairs in `ComicInfoXmlSanitizer.SanitizeComicInfoXml`. Resolves [#57](https://github.com/aurora7795/InkTag/issues/57).
- **Sequential Archive Fallback, XML Entities/CDATA, Swap Cleanup, & Selective Notes**: Bounded `ExtractCoverImageBytes` sequential fallback to retain only `pageIndex + 1` sorted entries in RAM instead of buffering entire archives; added `ComicBookInfo.json` detection to `ReadMetadata` sequential fallback; moved `.bak` swap cleanup into `finally` in `ArchiveSwapService.EditMetadata`; added XML entity unescaping and CDATA stripping to `ComicInfoXmlSanitizer.FallbackParseComicInfoXml`; and fixed `MetadataScraperService.ApplyMetadata` `SelectiveFields` mode skipping `Notes` when attribution is disabled. Related to [#57](https://github.com/aurora7795/InkTag/issues/57) and [#58](https://github.com/aurora7795/InkTag/issues/58).
- **Scraper Concurrency, Caching, & Normalization Fixes**: Added a per-request timeout CTS (`RequestTimeout = 30s`) and guaranteed `HttpResponseMessage` disposal on errors in `RateLimitedHttpClient`; prevented `ComicVineProvider` from caching non-success (`status_code != 1`) payloads, preserved `"0"` in `NormalizeIssueNumber`, and used `CultureInfo.InvariantCulture` in `CalculateConfidence`; keyed `BulkScrapeQueueService` `volumeCache` by both series and year while cloning `ComicSearchResult` instances per item to eliminate concurrent mutation races; and guarded `ScraperCacheService.ScheduleDebouncedSave` against `ObjectDisposedException`. Resolves [#58](https://github.com/aurora7795/InkTag/issues/58).
- **Komga URL Escaping, Blind Fallback Removal, & Resource Disposal**: Escaped `bookId`, `seriesId`, `collectionId`, and `libraryId` with `Uri.EscapeDataString` in `KomgaClient`; removed blind `page.Content[0]` fallbacks in `FindBookByFilePathAsync` and `FindSeriesByPathOrNameAsync` so unmatched lookups return `null` instead of targeting the wrong book/series; disposed `StringContent` and `HttpRequestMessage` in `UpdateSeriesStatusAsync` and `SyncStoryArcCollectionAsync`; and implemented `IDisposable` on `KomgaSyncService` while deduplicating its collection sync loop. Resolves [#59](https://github.com/aurora7795/InkTag/issues/59).
- **CLI Exit Code Propagation & `stdout`/`stderr` Separation**: Updated `CliApp` commands (`update`, `strip-intro`, `remove-page`, `scrape`, and `rename`) to return non-zero exit codes and accurate `success` JSON flags on failures; routed failure messages to `errWriter` instead of `outWriter`; avoided mutating `Console.ForegroundColor` when custom `TextWriter`s are injected; wired `InvocationConfiguration` to `outWriter`/`errWriter`; validated `remove-page` dry-run bounds; and synchronized `scrape` progress output. Resolves [#60](https://github.com/aurora7795/InkTag/issues/60).
- **CLI Argument Preprocessing & MCP `RestoreComicBackup` Message**: Scoped `CliApp.PreprocessArgs` to `args[0]` so option values are never misclassified as legacy positional paths, routed empty-args `CliApp` invocations to `PrintHelp`, and updated `ComicTools.RestoreComicBackup` to reflect `restored` in its status message. Related to [#60](https://github.com/aurora7795/InkTag/issues/60) and [#55](https://github.com/aurora7795/InkTag/issues/55).
- **Broken XAML Bindings, Dialog Awaiting, & Update Fallback Status**: Wired `MainWindowViewModel.SelectAllCommand` to `ComicsGrid.SelectAll()`, added `ComicItemViewModel.IsBlackAndWhite` boolean wrapper for the inspector checkbox, replaced the broken `MangaOptions` `ComboBox` with a `CheckBox` bound to `BulkManga`, fixed `ScraperMatchWindow` `MATCH` badge visibility binding, awaited `ShowDialog` calls in `App.axaml.cs`, and updated `UpdateService.CheckGitHubReleasesFallbackAsync` to report `UpdateStatusKind.Failed` on non-2xx GitHub API responses instead of `UpToDate`. Resolves [#53](https://github.com/aurora7795/InkTag/issues/53).
- **GUI Async Guards, Background Offloading, & Version Fallback**: Offloaded `RollbackLastBatchAsync` and `SettingsWindow.ClearCache_Click` to background threads; guarded background Komga auto-sync in `SaveAllAsync` with `try/catch`; awaited `ShowDialog` calls in `MainWindow.OpenAbout_Click` and `AboutWindow.OpenThirdPartyLicensesClick`; removed duplicated reset lines in `SettingsWindow.ResetDefaults_Click`; and updated `UpdateService` version fallback to use `InkTagVersion.Current`. Related to [#53](https://github.com/aurora7795/InkTag/issues/53).
- **Bulk Edit Tab Rule Execution Controls**: Added `+ Add Rule`, `Clear`, and `Apply Rules` buttons to the "Bulk Edit" tab in `MainWindow.axaml` and implemented `MainWindowViewModel.ApplyBulkRulesCommand` so users can apply any `ComicInfo` field rule to selected (or all visible) comics. Resolves [#28](https://github.com/aurora7795/InkTag/issues/28).
- **Linux Context Menu Blur & Shadow Artifacts**: Enabled `OverlayPopups = true` in `X11PlatformOptions` inside `Program.cs` and set `WindowManagerAddShadowHint = False` globally for `Popup` and `ContextMenu` in `App.axaml`. On Linux desktop environments (such as KDE Plasma / KWin and compositors like picom), separate native X11 popup windows caused the window manager to apply oversized blur shaders and rectangular drop shadows behind context menus. Rendering popups within the window's visual overlay tree eliminates extraneous compositor-driven blurred boxes and ensures pixel-perfect popup presentation across platforms. Resolves [#48](https://github.com/aurora7795/InkTag/issues/48).
- **Bulk Scrape Cover Preview Hover Sizing & Missing Artwork**: Resized oversized hover preview tooltips in `BulkScrapeQueueWindow`, `ScraperMatchWindow`, and `SeriesSearchWizardWindow` from up to 375px tall down to a compact 180–200px max height (`Height="180"`, `MaxWidth="140"`), preventing intrusive popovers from occluding the queue table. Decoupled thumbnail generation from raw cover byte buffers by adding `LocalThumbnailBytes` to `BulkScrapeQueueItem` and `PerceptualHashService.CreateThumbnail` (downscaled SkiaSharp JPEG buffer), fixing a race condition where `DiscardCoverBytesAfterHash` cleared cover buffers before the UI thread could instantiate the preview bitmap and left an enormous empty "No Cover Extracted" tooltip. Added background lazy-fallback cover extraction in `BulkScrapeItemViewModel` if thumbnails are missing. Resolves [#47](https://github.com/aurora7795/InkTag/issues/47).
- **Preserve Nested Directory Hierarchies in Archive Repackaging**: Enabled `ExtractFullPath = true` during archive unpacking in `ArchiveSwapService` and `ComicArchiveHandler.RemoveArchivePages`, preserving relative folder structures (e.g. multi-chapter or scan subdirectories) during edit/repack cycles and preventing silent file flattening or page collisions. Updated `RemoveArchivePages` to recursively enumerate image files and locate `ComicInfo.xml` in subfolders, renumbering and relocating it to root in accordance with the ComicInfo schema. Introduced `ArchiveSecurity` pre-extraction validation to reject rooted paths and parent directory traversal (`..`) prior to extraction, paired with post-extraction containment verification. Resolves [#29](https://github.com/aurora7795/InkTag/issues/29).
- **Oversized Image Decompression Bomb Guard**: `PerceptualHashService.ComputeDHash` now inspects image codec header dimensions before decoding pixel buffers, safely aborting and logging a warning if an image exceeds a 40 Megapixel ceiling (`MaxPixelCount = 40_000_000`) to prevent memory exhaustion from untrusted archive payloads. Resolves [#40](https://github.com/aurora7795/InkTag/issues/40).
- **Atomic State Persistence**: Introduced `AtomicFile.WriteAllText` (`src/InkTag.Core/IO/AtomicFile.cs`) which stages content to temporary sibling files before atomically swapping with `File.Move(..., overwrite: true)`. Applied across `AppSettingsService`, `MetadataBackupService`, and `ScraperCacheService` to prevent partial/truncated JSON writes on sudden process termination or power loss, and added warning logs for corrupted file ingestion. Resolves [#31](https://github.com/aurora7795/InkTag/issues/31).
- **Page Stripping Provenance & Non-Clobbering Backups**: `ComicArchiveHandler.RemoveArchivePages` now captures pre-mutation metadata snapshots in `MetadataBackupService` before swapping files and uses unique GUID-suffixed temporary backup filenames (`.orig.bak.<guid>`), eliminating risk of deleting or overwriting pre-existing user `.bak` files on disk. Resolves [#30](https://github.com/aurora7795/InkTag/issues/30).
- **Windows Reserved Filename Sanitization**: `ComicFileRenamer.SanitizeFilename` now escapes Windows reserved device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`, `CLOCK$`) with an underscore prefix (e.g. `_CON.cbz`) and trims trailing periods and whitespace, preventing runtime I/O exceptions on Windows and SMB storage mounts. Resolves [#35](https://github.com/aurora7795/InkTag/issues/35).


---

## [0.14.1] - 2026-10-11

### Fixed
- **Release Build Failure**: `v0.14.0` could not be released because `SixLabors.ImageSharp` 4.x fails Release builds without a license key. Replacing ImageSharp (below) restores the Release workflow; `0.14.0` was never published, so `0.14.1` carries everything from `0.14.0` as well.

### Changed
- **Image Library Migration (ImageSharp ➔ SkiaSharp)**: `PerceptualHashService` now decodes covers with SkiaSharp (MIT) and reduces them to the 9x8 dHash grid by exact area-averaged luminance, replacing `SixLabors.ImageSharp`. ImageSharp 4.x requires a commercial/community license key for Release builds (which broke the `v0.14.0` release workflow), and its security fixes only exist in 4.x. Cover-match similarity is as robust as before (same-cover re-scales stay within the match threshold, no false matches across different covers), but hash values are not bit-identical to previous versions, so `CoverDHash` values stored in older metadata backups are not directly comparable.

### Security
- **Removed Vulnerable Dependency**: Dropped `SixLabors.ImageSharp`, eliminating its open high/moderate advisories (`NU1903`) from the dependency tree.

---

## [0.14.0] - 2026-10-11

### Added
- **Bulk Auto-Tag Column Sorting**: Click the `Include`, `Status`, `Archive File / Detected Query`, `ComicVine Match`, `Confidence`, or `Cover Match` headers in the Bulk Scrape queue to sort the table (click again to reverse). Cover thumbnail and `Action` columns are not sortable.

### Changed
- **Avalonia 12 Upgrade**: Upgraded `Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent` to 12.1.4, `Avalonia.Controls.DataGrid` to 12.1.2, and `Tmds.DBus.Protocol` to 0.95.1 (required by Avalonia 12's Linux backend). Kept reflection bindings as the default via `AvaloniaUseCompiledBindingsByDefault=false`, and replaced the obsolete `TextBox.Watermark` with `PlaceholderText`.
- **Package Updates**: Bumped `SharpCompress` to 0.50.5, `Velopack` to 1.2.161, `Microsoft.Extensions.Hosting` to 10.0.12, and `ModelContextProtocol` to 2.2.0.

### Fixed
- **File Name Column Width**: The main grid `File Name` column now uses the full column width (the name previously clipped at a fixed 155px) and keeps the CBR badge right-aligned.

### Security
- **Dependency Vulnerability Fixes**: Upgraded `SixLabors.ImageSharp` from 3.1.7 to 4.1.3, resolving three high-severity and three moderate-severity advisories flagged by NuGet audit (`NU1903`).

---

## [0.13.1] - 2026-09-15

### Added
- **Review Remediation Plan**: Added [`docs/review-remediation-plan-2026-09-01.md`](docs/review-remediation-plan-2026-09-01.md) — a phased, branch-mapped implementation plan for the findings of the `main` @ `79cb9f5` whole-codebase review (3 high, 8 medium, 9 low), covering MCP safety, stdio-stream purity, `HttpClient` lifecycle, archive-repack structure preservation, and on-disk persistence durability. Phases 1–3 are complete (see below).

### Fixed
- **MCP `remove_comic_page` Read-Only Bypass**: `RemoveComicPage` now calls `EnsureWriteAccess()` before removing a page and defaults to `dryRun = true`, matching every other mutating MCP tool. Previously it committed by default and could delete pages / repack archives even when the server was started in strict read-only mode (`INKTAG_MCP_READ_ONLY=true` / `--read-only`).
- **MCP stdio Protocol Stream Corruption**: `AppLogger` now writes console diagnostics to `stderr` instead of `stdout`, and `InkTag.Mcp` forces the host logging pipeline to stderr (`LogToStandardErrorThreshold`). The MCP server previously emitted initialization banners and warning/error log lines onto `stdout`, interleaving plain text into the JSON-RPC message stream. The `InkTag.Cli` `--json` output is likewise no longer polluted by Core log lines.
- **Scraper `HttpClient` Socket Exhaustion**: Introduced `InkTag.Core.Net.SharedHttpClient`, a process-wide pooled `HttpClient` (`SocketsHttpHandler`, 2-minute `PooledConnectionLifetime`). `RateLimitedHttpClient`, `MetadataScraperService` cover-thumbnail downloads, and `BulkScrapeQueueService` now use it instead of allocating a new `HttpClient` per candidate / per service instance, which under a large bulk scrape could exhaust sockets and ephemeral ports. Per-request time limits are enforced with linked `CancellationTokenSource`s.
- **Scraper Cache Lost on One-Shot Runs**: `MetadataScraperService` and `ComicVineProvider` are now `IDisposable` and flush the ComicVine response cache synchronously on dispose. Previously the 7-day disk cache was only written by a 2-second debounce timer, so a single `inktag scrape` command or MCP scrape tool call exited before the write fired and never persisted anything. The CLI `scrape` command and the `search_external_metadata`, `scrape_comic_metadata`, and `bulk_scrape_directory` MCP tools now dispose the service.
- **Stale Untagged Count After Save All**: `MainWindowViewModel.SaveAllAsync` now recomputes the untagged / modified counts and re-applies the active filter once every saved item has flipped to `HasEmbeddedXml = true` / `IsDirty = false`, mirroring the refresh the bulk auto-tag apply path already performs. Previously, after auto-tagging a comic and clicking **Save All**, the `Untagged (N)` label and filter could remain stale because it relied solely on per-item `PropertyChanged` notifications.
- **README Accuracy Pass**: Corrected inaccurate claims in `README.md` — test count (94 → 211), required SDK (`10.0 / 9.0 / 8.0` → `10.0` only, matching the `net10.0` target), a non-existent `Ctrl+M` hotkey, "reading and writing `.cbr`" (writes always repack to `.cbz`), the missing `remove_comic_page` / `strip-intro` / `remove-page` commands, MCP tool parameter names (`filePath`/`directoryPath` → `path`/`directory`), the "atomically" claim on `restore_batch_job` ([#21](https://github.com/aurora7795/InkTag/issues/21)), and the `check_komga_server` / `audit_komga_library` descriptions. Also dropped "Komga" from the *Upcoming* roadmap (already shipped in v0.11.1).
- **Wiki Accuracy Pass** (`docs/wiki/`, `.agents/skills/comic-metadata-curator/SKILL.md`): Reconciled the Layer 2 wiki with the current code — test count (184 → 211), MCP tool count (14 → 18, with the missing `remove_comic_page` / `check_komga_server` / `sync_komga_book_or_series` / `audit_komga_library` entries added), stale `MetadataBackupService` / `PerceptualHashService` / `KomgaSyncService` / cover-extraction method signatures, non-existent GUI ViewModel names (`ScraperMatchViewModel` etc.), the `LruImageCache` "auto-disposes evicted bitmaps" claim (disposal was removed in v0.13.0), `restore_comic_backup` parameter (`timestamp` → `backupId`), the "atomic" batch-rollback wording, and the missing `strip-intro` / `remove-page` CLI subcommands.
- **Auto-Update Always Fell Back to Browser on macOS/Linux**: `UpdateService.CheckForUpdatesAsync` now gates on `IsInstalledMode(manager)` instead of Velopack's own `manager.IsInstalled`, matching the check already used by `DownloadAndApplyUpdateAsync`. `manager.IsInstalled` only recognizes a Squirrel-style Windows install, so on a properly installed macOS `.app` bundle or Linux AppImage the check step always took the "portable" branch and queried the GitHub Releases API directly, which only returns a release page URL and never a Velopack `UpdateInfo`. That meant the apply step's in-place-update path — despite already being correctly gated on `IsInstalledMode` — was unreachable on those platforms, since it requires a non-null `UpdateInfo` to run, so the user was always sent to the browser to download a new build manually.
- **Komga Connection False Negatives on Transient Network Blips**: `KomgaClient.TestConnectionAsync` and the internal `GetJsonSafeAsync<T>` helper (backing `GetLibrariesAsync`, `FindBookByFilePathAsync`, `FindSeriesByPathOrNameAsync`, `GetUntaggedOrErrorBooksAsync`) now retry up to 2 additional times, 750ms apart, on a transient network exception (`HttpRequestException`, `SocketException`, or `IOException` wrapping a `SocketException`) before giving up. Previously a single-shot failure like a momentary "No route to host" on the machine hosting `InkTag.Mcp` (e.g. its network stack not yet warm right after the MCP process starts) was surfaced immediately as `connected: false` from `check_komga_server`, even though the very next attempt would succeed against the same reachable server.
- **Scrape Applied Metadata Twice with Divergent Merge Modes**: `MetadataScraperService.AutoScrapeComicAsync` no longer mutates the caller's `ComicInfo`. It returns the raw fetched issue metadata on the new `ScrapeResult.FetchedMetadata`, and the single `ApplyMetadata` call at write time owns the merge mode. Previously `AutoScrapeComicAsync` pre-applied the fetched data under `Settings.DefaultMergeMode`, then the CLI `scrape` command / MCP `scrape_comic_metadata` tool re-applied the already-merged object under the user's `mode`, so `mode: "overwrite"` was partially ignored and `<Notes>` attribution could be merged twice. The unused `ScrapeResult.TargetComic` property was removed.

---

## [0.13.0] - 2026-08-29

### Added
- **Provider/Scanner Title Page Detection & Fallback Matching**: Multi-tier perceptual cover hashing evaluating Page 1 when Page 0 visual similarity drops below 70% or confidence threshold, matching comic covers obscured by scanner credits or provider intro advertisements.
- **Natural Numeric Image Entry Sorting**: High-performance zero-allocation `NaturalStringComparer` for natural numeric sorting of archive image entries (`00_intro.jpg`, `01_cover.jpg`, `page1.jpg`, `page2.jpg`, `page10.jpg`).
- **Atomic Archive Page Stripping & Removal**: Clean removal of provider intro pages (`StripFirstPage`, `RemoveArchivePages`) with temp extraction, ZipSlip path validation, ComicInfo.xml `PageCount` decrement and `Pages` collection renumbering, archive repack, and `.bak` safety rollback.
- **Bulk Auto-Tag CBR ➔ CBZ Indicators & Badges**: Displayed dynamic amber `CBR ➔ CBZ` badges in the `Archive File / Detected Query` column of the Bulk Scrape queue with explanatory conversion tooltips.
- **Bulk Auto-Tag Pre-Save Confirmation Dialog**: Added `BulkApplyConfirmWindow` which prompts the user before applying bulk metadata changes whenever CBR repacking or automated file renaming (`AlsoRenameFiles`) is enabled, showing a live summary of all converted and renamed files.
- **CLI Commands & Flags**:
  - Added `strip-intro <file|dir> [--dry-run]` to strip provider/scanner intro pages from archives.
  - Added `remove-page <file> --index <n> [--dry-run]` to remove specific pages by 0-based index.
  - Added `--page <n>` option to `cover` command to extract arbitrary page images.
  - Added `--cover-page <n>` and `--strip-intro-page` options to `scrape` command.
- **MCP Server Tools & Enhancements**:
  - Added `remove_comic_page` tool for AI agent page removal with dry-run support.
  - Enhanced `extract_cover_image` with `pageIndex` parameter.
  - Enhanced `scrape_and_apply_metadata` and `bulk_scrape_and_apply` with `detectIntroPage`, `coverPageIndex`, and `stripIntroPages` options.
- **GUI Scraper Match Page Switcher & Stripping**:
  - Interactive page navigation (`◀ Page X/Y ▶`) in `ScraperMatchWindow` with live visual similarity re-ranking against candidate covers.
  - Added `[x] Remove provider intro page on apply` checkbox in `ScraperMatchWindow`.
  - Added `Page 2 Cover` badge on bulk scrape queue items where cover was matched on page 2.
  - Added `[x] Strip Detected Intro Pages` checkbox in `BulkScrapeQueueWindow` toolbar.
  - Added multi-page cover bitmap and perceptual hash caching in `ArchiveCoverService`.
- **Full-Series Background Cover Matching & Unified Issue List in Series Wizard**:
  - Automatically scans across all issues/pages in a selected series in the background (up to 500 issues per volume) with early-exit upon discovering $\ge 90\%$ visual similarity, eliminating manual pagination when matching covers for later issues in long runs.
  - Replaces rigid page buttons in Step 2 with a unified, continuous scrollable issue list that dynamically sorts and pins high-confidence visual matches ($\ge 70\%$) at the top with the ⭐ **Top Visual Match** badge and automatically selects $\ge 85\%$ matches.
  - Added a quick real-time filter box in Step 2 to search/filter issues by number or title across the entire series.
  - Added live local comic cover preview thumbnails in the Step 2 header and bottom action bar with side-by-side comparison (`[Local Cover] vs [Selected Candidate]`) and hover-to-zoom tooltips.
  - Added `[x] Rematch remaining unmatched comics in queue` checkbox in `SeriesSearchWizardWindow` when launched from the bulk auto-tag queue, automatically re-matching all remaining unmatched, low-confidence, or error queue items against the selected series volume.
  - Added direct `🧙 Series Search Wizard...` context menu option in `BulkScrapeQueueWindow`.
  - Added full-content hover tooltips (`ToolTip.ShowDelay="100"`) across all text fields in `BulkScrapeQueueWindow` (including Archive File Name, Detected Query, Matched Series Title, and Matched Issue Title), allowing users to immediately inspect full untruncated strings on hover.
  - Added native support for **Chronological & Reading-Order Pack filenames** (e.g., `YYYYMMDD - Franchise, Season X #Y - Arc Title, Part Z.cbz` and `YYYY-MM-DD - Series #X - Story.cbz`):
    - Automatically strips 8-digit ISO dates (`YYYYMMDD - ` / `YYYY-MM-DD - `) and extracts the 4-digit release year.
    - Accurately decomposes franchise season-arc structures (e.g. `Angel, Season 5 #14 - Smile Time, Part II` $\rightarrow$ `Angel: Smile Time #2`, `Buffy, Season 0 #1 - The Origin, Part I` $\rightarrow$ `Buffy: The Origin #1`).
    - Converts Roman numeral part designations (`Part I`, `Part II`, `Part III`, etc.) to issue numbers.
    - Expands series volume searches in ComicVine scraper with arc aliases and franchise parent volumes.

### Fixed
- **Dynamic File Name Column Layout with Hugging Format Badges**: Replaced fixed-width truncation in the DataGrid `File Name` column with `HuggingBadgePanel`, allowing filename text to expand dynamically as the column is resized while keeping format badges (`CBR`, `CBR ➔ CBZ`) hugging the right side of the text and gracefully truncating long filenames with ellipsis only when column boundaries are reached.
- **Bulk Scrape Queue Window Layout & Minimum Size Enforcement**: Enforced responsive minimum window dimensions (`MinWidth="1160"`, `MinHeight="580"`) and refactored the bottom actions bar layout into auto-sized control columns with an elastic spacer, preventing the `Strip Detected Intro Pages` checkbox and adjacent controls from getting compressed or bunched together on narrower window widths.
- **Inspector ScrollBar Viewport Padding**: Added right viewport padding (`Padding="0,0,12,0"`) to `ScrollViewer` containers across the sidebar tabs (`Details`, `Bulk Edit`, `Bulk Tools`), preventing textboxes and input controls from colliding with or sitting proudly beneath the vertical scrollbar.
- **DataGrid Column Header MinWidth Constraints**: Configured explicit `MinWidth` constraints and adjusted default widths across all 35 DataGrid columns in `MainWindow.axaml` and `BulkScrapeQueueWindow.axaml`, ensuring column headers (e.g. `Black & White`, `Age Rating`, `Language ISO`, `Page Count`, `Untagged`, `Manga (RTL)`) are never truncated on initial load or during interactive column resizing.
- **Prevent Premature Bitmap Disposal During Cache Eviction**: Removed aggressive manual `.Dispose()` invocations on evicted image cache items in `ArchiveCoverService` and `LruImageCache`, preventing UI layout passes (`Image.MeasureOverride`) from encountering disposed unmanaged handles during browsing and resizing.
- **Bulk Scrape Queue & Rename Error Tooltips**: Added interactive hover tooltips (`ToolTip.Tip="{Binding StatusTooltip}"`) on status badges in `BulkScrapeQueueWindow` and `RenamePreviewWindow`, surfacing the exact error or collision message when hovering over `Error` or `Collision` badges.
- **Dynamic Single vs Bulk Auto-Tag Control Enabling**: Automatically disables the singular `Auto-Tag` toolbar button, context menu items, and Tools menu commands whenever multiple items are selected in the main comic DataGrid with a helpful tooltip redirecting to `Bulk Auto-Tag`, and re-enables singular auto-tagging when exactly 1 item is chosen.
- **Bulk Auto-Tag Retry for Errored Items**: Fixed an issue in `BulkScrapeQueueViewModel` where clicking `Apply Matched to Comic Archives` a second time failed to attempt saving remaining errored items due to an overly restrictive status filter. Errored items with matched candidates remain selected and are now properly re-evaluated and retried on subsequent apply clicks.

---

## [0.12.3] - 2026-08-24

### Added
- **CBR ➔ CBZ Conversion Transparency & Pre-Save Notices**:
  - **Dynamic In-Grid Format Badges**: Added responsive format pill badges in the DataGrid `File Name` column displaying a subtle gray `CBR` badge on unmodified CBR files that dynamically transitions to an amber `CBR ➔ CBZ` conversion badge when modified (`IsDirty`).
  - **Comprehensive Explanatory Tooltips**: Added informative tooltips explaining why CBR (RAR) files are repacked into modern, open-standard CBZ (ZIP) files upon saving.
  - **Inspector Details Notice**: Displays the format badge and conversion reminder in the File Information sidebar panel.
  - **Pre-Save Confirmation Dialog**: Added `CbrConversionConfirmWindow` modal displaying a list of all affected CBR files prior to saving, with a "Do not ask again" preference checkbox.
  - **Configuration Setting**: Added `ConfirmCbrToCbzConversion` setting to `AppSettings` and the Settings GUI window under General preferences.
- **Core Refactoring & Modernization (Code Review Implementation)**:
  - **Modularized Core Services**: Extracted `ComicInfoXmlSanitizer` (XML sanitization, coercion, and validation), `ArchiveSwapService` (atomic swap, rollback safety, integrity validation), and `ComicArchiveHandler` (multi-tiered ZIP seek, non-seekable streams, SharpCompress fallback). `MetadataEditor` acts as a unified façade maintaining 100% backward compatibility.
  - **Custom Domain Exception Hierarchy**: Added `InkTagException` base class and specialized domain exceptions (`ComicArchiveException`, `ComicArchiveCorruptException`, `MetadataXmlSanitizationException`, `UnsafeArchiveEntryException`) under `InkTag.Core.Exceptions`.
  - **Native Async API Overloads**: Implemented `ReadMetadataAsync`, `EditMetadataAsync`, `BulkEditMetadataAsync`, `ExtractCoverImageBytesAsync`, and `GetCoverHashAsync` with `CancellationToken` propagation and progress reporting.
  - **Comprehensive XML Documentation**: Added standard `/// <summary>` docstrings across all public schema properties in [`ComicInfo.cs`](file:///home/aurora7795/AntiGravProjects/InkTag/src/InkTag.Core/ComicInfo.cs).

### Changed
- **Save Status Bar Progress Reporting**: `MainWindowViewModel.SaveAllAsync` now explicitly reports CBR ➔ CBZ conversion counts during batch saves (e.g. `Saving (1/3): Issue.cbr (CBR ➔ CBZ)...`) and in the final completion message.
- **Cached `XmlSerializer` Instances**: `ComicInfoXmlSanitizer` now caches static `XmlSerializer` instances, eliminating runtime dictionary lookups and heap allocations per read/write cycle.
- **Lazy Directory File Enumeration**: Replaced `Directory.GetFiles` with `Directory.EnumerateFiles` across `MetadataEditor`, `AgentOperations`, and `ComicScannerService` to stream file paths lazily and eliminate large upfront array allocations when processing massive comic libraries.
- **Asynchronous GUI & MCP Adoption**: Updated `ArchiveCoverService` and `ComicScannerService` to consume non-blocking async methods.

### Fixed
- **Bulk Auto-Tag Queue Button Label**: Fixed misleading `"Saving..."` label on the bottom action button while the queue is actively searching and matching covers on ComicVine. It now clearly displays `"Searching & Matching..."` during the search phase and `"Saving to Archives..."` during the write phase.
- **Top Control Bar Overflow in Bulk Queue**: Resolved control clipping where the Cancel button overflowed the top card by adopting a responsive 3-column layout and compact spacing.
- **ViewModel Path-Change False-Dirty Trigger**: Fixed a bug where updating a comic's path (`.cbr` $\rightarrow$ `.cbz` or file renaming) triggered property change notifications that erroneously marked `IsDirty = true`.
- **Bulk Scrape CBR $\rightarrow$ CBZ Path Synchronization**: Ensured `BulkScrapeQueueService` immediately updates item paths to `.cbz` after conversion so subsequent file renaming and in-place main grid reloads reference the correct file.

---

## [0.12.2] - 2026-08-22

### Added
- **Informative Bulk Scrape Cover Match Badges & Tooltips**:
  - Added dedicated status badges in the **Cover Match** column for non-visual states (`Text Only`, `No Local Cover`, `No Remote Cover`) alongside perceptual dHash percentages (e.g. `94%`).
  - Added comprehensive explanatory tooltips for both the **Confidence** column (structured breakdown of series title, issue #, year validity, and visual score) and **Cover Match** column.

### Changed
- **Volume Lifespan Year Scoring**:
  - Scraper confidence calculation now recognizes that issue publication years within a series volume's lifespan (e.g. *The Avengers #63 (1969)* in *The Avengers (1963)* volume) are valid, preventing false-negative 30% mismatch penalties and restoring confidence to 95%+.
- **On-Demand Targeted Cover Hashing**:
  - Bulk queue processing now dynamically downloads thumbnails and computes dHash fingerprints on-demand for candidate issues being matched, ensuring comics beyond issue #50 receive complete visual cover comparison scores.

### Fixed
- **API Key Prompt Settings Navigation**:
  - Opening Settings from the "API Key Required" prompt dialog now immediately switches to the **🔍 Scraping** tab and automatically focuses the ComicVine API key input field.

---

## [0.12.1] - 2026-08-22

### Added
- **Batch-Level Transaction Rollbacks**:
  - Assigns a unique `BatchJobId` (e.g. `batch_20260822_123456_a4f910`) to multi-file operations across Core, GUI, and MCP.
  - New MCP tools `ListBatchJobs` and `RestoreBatchJob` enabling atomic, single-command rollback of entire multi-file batches.
- **Rich Metadata Provenance & Forensic Audit Trail**:
  - Captures pre-write SHA-256 source hash, 64-bit cover visual `dHash`, remote matched thumbnail URL, match confidence, visual similarity score, change reason, and property-level diffs in the backup manifest.
  - New MCP tool `GetBackupProvenance` to inspect complete forensic provenance for any snapshot.
  - Enhanced embedded `ComicInfo.xml` `<Notes>` attribution tag with cover match similarity percentages (e.g. `[Cover Match 97%]`).
- **MCP Strict Read-Only Mode (`INKTAG_MCP_READ_ONLY=true` / `--read-only`)**:
  - Adds environment variable and command-line flag enforcement to prevent all file modifications, renames, and archive writes during audit and indexing agent sessions.
  - Returns explicit `UnauthorizedAccessException` error messages when write operations are attempted.
- **Automated Pre-Write Metadata Backups & Disaster Recovery**:
  - Automatic timestamped snapshotting of `ComicInfo.xml` prior to any archive modification or metadata write across Core (`EditMetadata`, `UpdateMetadataXml`), GUI, CLI, and MCP.
  - Backups are stored cleanly in the user's isolated application data directory (`~/.local/share/InkTag/backups/`) with automatic retention cleanup.
  - New MCP tools `ListMetadataBackups` and `RestoreComicBackup` to query history and instantly rollback comic archives to earlier metadata states.

### Changed
- **Safe-by-Default Dry-Runs for MCP Mutating Tools**:
  - Mutating tools (`UpdateComicMetadata`, `RenameComicFiles`, `ScrapeComicMetadata`, `BulkScrapeDirectory`) now default to `dryRun = true`, requiring AI agents to explicitly pass `dryRun = false` to commit disk changes.

---

## [0.12.0] - 2026-08-22

### Added
- **Light Mode, Dark Mode & System Default Theme Support**:
  - Added configurable `ThemeMode` (`System`, `Dark`, `Light`) in `AppSettings` with instant, dynamic runtime theme switching without application restarts.
  - Added **Appearance & Theme** card in the General Settings tab with real-time live preview on dropdown selection and rollback on Cancel.
  - Added quick **View > Theme** submenu (`System Default`, `Dark Mode`, `Light Mode`) to both the desktop menu bar and macOS native menus.
  - Created complete semantic `ThemeDictionaries` for Avalonia (`AppBackgroundBrush`, `AppCardBrush`, `AppSurfaceBrush`, `AppBorderBrush`, `AppTextPrimaryBrush`, `AppTextSecondaryBrush`, `AppTextMutedBrush`, `AppInputBackgroundBrush`, `AppAccentBrush`, etc.).
  - Added theme-aware dirty row highlighting with soft pastel mint (`#E6F4EA`) in Light Mode and deep emerald (`#1A3828`) in Dark Mode.
  - Refactored all modal dialogs (`SettingsWindow`, `AboutWindow`, `ScraperMatchWindow`, `BulkScrapeQueueWindow`, `RenamePreviewWindow`, `SeriesSearchWizardWindow`, `PromptWindow`, `ApiKeyRequiredWindow`, `ErrorSummaryWindow`, `ThirdPartyLicensesWindow`) to adapt seamlessly across themes.

### Changed
- **Targeted UI Polish & Visual Harmony**:
  - **Unified Toolbar Actions**: Converted utility tools (`Save All`, `Auto-Tag`, `Bulk Auto-Tag`, `Sync to Komga`, `Refresh`, `Inspector`) to clean neutral outline buttons with subtle borders, reserving solid accent highlights strictly for the primary action (`Open Folder...`).
  - **Segmented Filter Pill Control**: Encapsulated `All`, `Untagged`, and `Modified` filters into a unified segmented pill group with clean active highlight fill and neutral typography.
  - **Soft Neutral Framed Status Bar**: Transformed the bottom status bar from solid saturated blue into a framed soft neutral (`#F8FAFC` in Light Mode with `#64748B` slate text; `#18181B` in Dark Mode with `#94A3B8` text) with slim accent progress tracking.
- **Scraper & Queue DataGrid Fixes**:
  - Re-added dedicated **Status** badge column in Bulk Auto-Tag Queue DataGrid displaying real-time colored status badges (`Matched`, `Review Needed`, `Unmatched`, `Error`).
  - Fixed property bindings for candidate thumbnails, series titles, confidence percentages, and visual match indicators in single and bulk match dialogs.
  - Normalized consecutive whitespace in `ComicVineProvider.CleanString` to ensure high-confidence matching for series titles with non-standard spacing.

---

## [0.11.1] - 2026-08-22

### Added
- **Standardized Tagging Notes Attribution**: Automatically generate standard attribution notes in the `<Notes>` metadata field when scraping from ComicVine (`Tagged with InkTag <version> using info from Comic Vine on YYYY-MM-DD HH:MM:SS. [Issue ID <id>] [Volume ID <volId>]`). Smartly preserves user custom comments and previous notes, with a toggle in **Settings > Scraping**.
- **Interactive DataGrid Column Resizing**: Enabled user column width resizing on the main spreadsheet (`CanUserResizeColumns="True"`) and widened compact date columns (`Month`, `Day`, `Year`) to prevent header clipping.
- **Modern Tabbed Settings Interface**: Re-architected the Settings dialog into 4 focused categories (`⚙️ General`, `🔍 Scraping`, `🌐 Komga Server`, and `🛠️ Diagnostics & Advanced`) using rounded card containers.
- **Session Tab Persistence**: Settings window remembers the active tab across opens during the application session.
- **Diagnostics & Log Utilities**: Added direct "Open Logs Directory" action and "Reset to Defaults" button in the Advanced settings tab.
- **Komga Media Server REST API Integration**: Direct REST API integration with self-hosted Komga servers (`KomgaClient`, `KomgaSyncService`).
- **Targeted Sub-Second Cache Invalidation**: Automatic and manual targeted book/series analysis (`POST /api/v1/books/{id}/analyze`, `POST /api/v1/series/{id}/analyze`) updating web and mobile readers instantly without full-library rescans.
- **StoryArc & SeriesGroup to Komga Collection Sync**: Automatic creation and synchronization of Komga Collections from `<StoryArc>` and `<SeriesGroup>` tags.
- **Smart Path Translation**: Relative hierarchy resolution across Komga library roots with support for optional local-to-server path prefix mapping (`KomgaPathMappings`).
- **Komga Desktop GUI Controls**: Added dedicated Komga server configuration in Settings with live connectivity testing, "Sync to Komga" toolbar button, menu items, and DataGrid context menu integration.
- **Komga MCP Server Tools**: Exposed `CheckKomgaServer`, `SyncKomgaBookOrSeries`, and `AuditKomgaLibrary` for AI agent remote server management.

### Fixed
- **MacOS Application Settings Menu**: Added `Settings...` (`Cmd+,`) to the macOS Application menu (`InkTag Desktop`) and `Tools` NativeMenu.
- **Komga URL & Auth Redirect Resilience**: Automatically normalize server base URLs (stripping `/login`, `/dashboard`), pass `X-Requested-With` headers to prevent HTML redirect loops, and handle API authentication errors gracefully.
- **MacOS Logs Directory Revealer**: Fixed Finder log folder opening on macOS by invoking `/usr/bin/open` with direct file reveal (`-R`) arguments.
- **Series Wizard Issue Pluralization**: Display "1 Issue" (or "1 total issue") instead of "1 Issues" when a series contains only a single issue.

---

## [0.11.0] - 2026-08-21

### Added
- **Legacy ComicBookInfo (CBI) Ingestion**: Support for reading legacy ComicBookInfo JSON embedded in ZIP archive comments and internal `ComicBookInfo.json` files.
- **Automated Upgrade to ComicInfo.xml v2.1**: Ingests CBI metadata and upgrades archives to modern, schema-compliant `ComicInfo.xml v2.1` upon saving.
- **Dual-Format Merging**: Prioritizes `ComicInfo.xml` when present, while backfilling missing/empty fields from legacy CBI comments.
- **CBI Setting Toggle**: Added `ClearLegacyZipCommentsOnUpgrade` in Settings (default `true`) to strip obsolete ZIP comments on upgrade.
- **Hierarchical Path Inference**: Multi-level ancestor folder walking in `ComicFilenameParser` to resolve Series, Year, and Volume from folder structures like `Batman (2016)/Vol 1/001.cbz` with category directory filtering.
- **MCP Path Sandboxing**: Strict security root sandboxing (`AllowedRootPaths` / `INKTAG_ALLOWED_ROOT_PATHS`) confining AI agent tool access to safe workspace directories.
- **Rate-Limit Backoff**: Automatic exponential backoff retry (HTTP 420 / 429) in `RateLimitedHttpClient` with `Retry-After` header support.
- **Scraper Cache Write Debouncing**: 2-second debounced dirty buffer flush in `ScraperCacheService` to prevent O(n²) disk serialization.

### Changed
- **Recursive Scan Default**: "Scan Subfolders Recursively" is now enabled by default on application launch.
- **Filter-Aware Bulk Actions**: Bulk Auto-Tag, Batch Rename, and Inspector bulk edits operate strictly on filtered items (`DisplayedComics`) when filtering by Untagged or search queries.

---

## [0.10.3] - 2026-08-21

### Fixed
- **Windows Path Parsing in MCP**: Fixed path separator normalization and splitting for Windows runners during MCP root validation.
- **Test Isolation**: Isolated unit test temporary directories to prevent filesystem collisions on CI runners.

---

## [0.10.2] - 2026-08-21

### Fixed
- **Scraper Match Window**: Fixed Quick Apply All workflow to properly retrieve and apply selected online metadata.
- **MacOS AppleDouble Filtering**: Ignored macOS `._*` resource fork files and hidden files during directory scanning.
- **Status Bar Layout**: Moved active folder path display from top toolbar to bottom status bar for cleaner UI spacing.

---

## [0.10.1] - 2026-08-21

### Changed
- **Memory & Performance Optimizations**: Applied independent code review improvements across memory allocations, diagnostic logging, and test coverage.
- **Deep Copy Isolation**: Verified deep copy cloning of `PageCollection` and `Page[]` arrays in `ComicInfo.Clone()`.

---

## [0.10.0] - 2026-08-21

### Added
- **Bulk Auto-Tag Queue Pipeline**: Streaming parallel identification queue with cover visual hashing (`dHash`), series volume clustering, and duplicate protection.
- **Template-Based File Renamer**: `ComicFileRenamer` engine supporting tokenized renaming templates (`{Series} #{Number:3} ({Year})`) with collision prevention across Core, GUI, CLI, and MCP.

---

## [0.9.1] - 2026-08-20

### Fixed
- **Malformed XML Auto-Recovery**: Resilient handling of malformed, unordered, or corrupted `ComicInfo.xml` during metadata edit operations, guaranteeing XML schema compliance upon repack.

---

## [0.9.0] - 2026-08-19

### Added
- **Network Share Resilience**: Real-time detection of slow virtual remote shares (GVFS, FTP, SSHFS, SMB).
- **Sequential Streaming Fallback**: Non-seeking forward-only stream fallback for network mounts.
- **Live Scan Diagnostics & Instant Cancellation**: Real-time file processing feedback with sub-10ms cancellation response.

---

## [0.8.0] - 2026-08-16

### Added
- **Perceptual Cover Hashing**: 64-bit `dHash` image fingerprinting with Hamming distance visual similarity scoring.
- **Visual Match Indicators**: Visual match confidence badges (`👁 XX% Match`) in Scraper search results.
- **Series Search Wizard**: Two-step volume and issue search wizard with natural numerical ordering (`1, 2... 10, 11`).

---

## [0.7.0] - 2026-08-15

### Added
- **ComicVine Scraper Integration**: Primary online scraper provider with response caching, rate limiting, and field-by-field diff comparison.
- **Scraper Merge Policies**: Selective merge modes (`FillMissingOnly`, `OverwriteAll`).

---

## [0.6.0] - 2026-08-08

### Changed
- **Official MCP C# SDK**: Migrated MCP server implementation to the official `ModelContextProtocol` C# SDK (`v2.1.0`).
- **Security Dependency Update**: Updated `Tmds.DBus.Protocol` dependency.

---

## [0.5.4] - 2026-08-04

### Added
- **Full 35-Column DataGrid**: Comprehensive ComicInfo v2.1 field representation with column reordering, resizing, and sorting.
- **GitHub CLI Workflow Integration**: Established agent rules for issue tracking via `gh` CLI.

---

## [0.5.3] - 2026-08-04

### Added
- **Resizable Inspector Panel**: Interactive splitter for the right-hand Inspector pane.
### Fixed
- **Linux AppImage Auto-Update**: Resolved Velopack updater path resolution on Linux AppImage environments.

---

## [0.5.2] - 2026-08-03

### Fixed
- **Inspector Panel Layout**: Correctly collapse inspector panel on toggle and expand DataGrid table to fill available workspace width.

---

## [0.5.1] - 2026-08-03

### Fixed
- **Linux AppImage Startup**: Resolved `TypeLoadException` in DBus communication during AppImage initialization.

---

## [0.5.0] - 2026-08-03

### Added
- **Context-Sensitive Inspector Panel**: Dynamic right-hand inspector panel for single and multi-file metadata auditing.

---

## [0.4.4] - 2026-08-02

### Fixed
- **MacOS Velopack Version Tracking**: Write `sq.version` to `MacOS` directory and check `manager.IsInstalled` for in-place updates.

---

## [0.4.3] - 2026-08-02

### Changed
- Minor packaging and updater stability improvements.

---

## [0.4.2] - 2026-08-02

### Changed
- Minor UI performance enhancements.

---

## [0.4.1] - 2026-08-02

### Fixed
- **MacOS Silent Auto-Update**: Fixed background update application within macOS `.app` bundles.

---

## [0.4.0] - 2026-08-01

### Added
- **Cross-Platform MenuBar**: Avalonia MenuBar and macOS NativeMenu integration with standard hotkeys.

---

## [0.3.1] - 2026-08-01

### Added
- **GitHub API Fallback**: Direct GitHub API release checking for portable builds and Linux AppImages.

---

## [0.3.0] - 2026-08-01

### Changed
- **Major Code Review Refactor**: Addressed 15 architectural, performance, and type-safety findings across Core and GUI.

---

## [0.2.3] - 2026-08-01

### Added
- GitHub Releases fallback update checking on macOS and standalone builds.

---

## [0.2.2] - 2026-08-01

### Fixed
- Velopack metadata bundling for macOS `.dmg` and Linux AppImage.

---

## [0.2.1] - 2026-08-01

### Added
- **Application Logging (`AppLogger`)**: Rolling file logging system and in-app diagnostics log viewer.

---

## [0.2.0] - 2026-08-01

### Added
- **Native macOS Menu Integration**: Custom macOS application menu with 'About InkTag Desktop' dialog.

---

## [0.1.8] - 2026-08-01

### Fixed
- Passed `.icns` icon file to macOS Velopack pack step.

---

## [0.1.7] - 2026-07-31

### Fixed
- Updated `GithubSource` parameters in `UpdateService`.

---

## [0.1.5] - 2026-07-31

### Fixed
- Refactored archive parsing from streaming reader to random-access `ArchiveFactory.OpenArchive` for RAR/CBR reliability.

---

## [0.1.4] - 2026-07-31

### Fixed
- Updated desktop application display name to InkTag Desktop across all platforms.

---

## [0.1.3] - 2026-07-31

### Fixed
- Cleaned git submodules to resolve CI checkout issues.

---

## [0.1.2] - 2026-07-31

### Added
- Standalone self-contained `InkTag.Mcp` binary packages for Windows, macOS, and Linux.

---

## [0.1.1] - 2026-07-31

### Fixed
- Resolved git shallow clone errors on CI runners.

---

## [0.1.0] - 2026-07-31

### Added
- Initial release of InkTag (.NET Core library, Avalonia GUI, CLI, and MCP Server).
- Core ComicInfo v2.1 XML serialization and in-memory archive processing.
