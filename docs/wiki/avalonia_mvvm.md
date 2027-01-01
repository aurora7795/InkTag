# Avalonia UI & MVVM Design

This page outlines the MVVM framework and code blueprints for the `InkTag.Gui` project.

---

## 🏗️ View-ViewModel Relationship

The desktop client follows the standard MVVM design pattern:

* **Views**:
  * `MainWindow.axaml`: Main workspace layout, top toolbar with neutral outline action buttons, segmented filter pill selector, spreadsheet DataGrid with theme-aware dirty row highlights, resizable details/bulk sidebar, and framed neutral status bar.
  * `BulkScrapeQueueWindow.axaml`: Staged batch review queue displaying side-by-side local vs matched cover thumbnails, colored status badges (`Saved`, `Matched`, `Review Needed`, `Error`), visual cover similarity badges (`94%`, `Text Only`, `No Local Cover`), structured confidence breakdown tooltips, inline candidate tweaking, auto-rename toggle, and batch archive updates.
  * `RenamePreviewWindow.axaml`: Live batch file renaming preview dialog with token template selection, collision warning badges, and single-click disk execution.
  * `SeriesSearchWizardWindow.axaml`: Search and interactive volume picker with publisher badges, aliases, descriptions, and dynamic visual match sorting (placing highest visual cover matches at the top). When opened from the bulk queue with several rows highlighted, it accepts a `bulkSelectionCount` and shows a green hint banner announcing that the chosen series will be applied to all highlighted rows, each matched to its own issue.
  * `ScraperMatchWindow.axaml`: Candidate matcher with cover image previews, confidence scores, visual similarity ordering (highest visual match at the top), and conflict resolution.
  * `ApiKeyRequiredWindow.axaml`: Modal prompt guiding users to configure their ComicVine API key, opening directly to the Scraping settings tab with auto-focus.
  * `SettingsWindow.axaml`: 4-tab modern configuration window (`General`, `Scraping`, `Komga`, `Advanced`) with dynamic theme selection live-preview and targeted tab focus.
  * `AboutWindow.axaml`, `ThirdPartyLicensesWindow.axaml`, `ErrorSummaryWindow.axaml`, `PromptWindow.axaml`: Utility and diagnostic dialogs.
* **ViewModels**:
  * `MainWindowViewModel`: Main controller managing collection state, scanning, saving, bulk tools, Komga library synchronization, and updates.
  * `BulkScrapeQueueViewModel` & `BulkScrapeItemViewModel`: Bulk auto-tag queue orchestrator, managing background item progression, visual thumbnail loading, `VisualMatchLabel`, `VisualMatchTooltip`, `ConfidenceTooltip`, and batch archive updates. `ConfidenceTooltip` renders a truthful score breakdown (✓ equal, ~ approximate, ✗ mismatched/penalized, ○ unknown per Series/Issue/Year/Cover line). `RematchUnmatchedWithSeriesAsync` re-matches all open unmatched/review items against a wizard-chosen series; `RematchSelectedItemsWithSeriesAsync` applies a chosen series to an explicit set of highlighted rows (each row resolves its own issue), overwriting previous candidates except on already-saved rows.
  * `RenamePreviewViewModel` & `RenameItemPreviewViewModel`: File rename preview manager with template presets, custom pattern testing, collision resolution, and batch disk execution.
  * `ComicItemViewModel`: File-level model wrapping `ComicInfo` with property validation and dirty tracking.
  * `SeriesItemViewModel`: Row model for a ComicVine volume result in the Series Search Wizard (`SeriesSearchWizardWindow.axaml.cs` holds the wizard flow itself — there is no dedicated wizard ViewModel).
  * `CandidateItemViewModel`: Row model for a ComicVine issue candidate with live perceptual dHash cover similarity and visual-match badge state (`ScraperMatchWindow.axaml.cs` holds the matcher flow).
  * `BulkEditRuleViewModel` & `BulkEditModels`: Multi-rule batch modifier.
* **Services & Styling**:
  * `App.axaml`: Defines semantic `ThemeDictionaries` (`AppBackgroundBrush`, `AppCardBrush`, `AppSurfaceBrush`, `AppBorderBrush`, `AppTextPrimaryBrush`, `AppTextSecondaryBrush`, `AppTextMutedBrush`, `AppInputBackgroundBrush`, `AppAccentBrush`) supporting `System Default`, `Dark Mode`, and `Light Mode`.
  * `ComicScannerService`: Bounded parallel directory scanner (`Parallel.ForEachAsync` with 2–8 workers, real-time `ScanProgressReport` callbacks reporting active files and sizes, unseekable virtual mount detection, and microsecond cancellation).
  * `ArchiveCoverService`: Asynchronous thumbnail extractor with size-capped LRU bitmap cache.
  * `LruImageCache`: Thread-safe size-bounded (default 60-item) LRU bitmap cache for scraper/wizard thumbnails. Evicted bitmaps are dropped for the GC to reclaim — they are **not** proactively disposed, because a bitmap can still be bound to a visible `Image` when it falls out of the cache (the v0.13.0 "Prevent Premature Bitmap Disposal" fix removed the earlier disposal call).
  * `UpdateService`: Dual-mode update manager (Velopack in-place + direct GitHub Releases API fallback) with thread-safe synchronized caching.
* **Custom Controls**:
  * `HuggingBadgePanel.cs`: Responsive horizontal layout panel for pairing flexible text blocks (with `CharacterEllipsis`) alongside trailing format badges (`CBR`, `CBR ➔ CBZ`), hugging the text when space is ample and preserving badges when space is constrained without fixed width limitations.
* **Converters**:
  * `IsDirtyToBrushConverter.cs`: Highlights rows with unsaved changes using theme-aware pastel mint (`#E6F4EA`) in Light Mode and deep emerald (`#1A3828`) in Dark Mode.

---

## 💾 ViewModel Specifications

### 1. `ComicItemViewModel` (Individual File Row)
* **Inheritance**: `ObservableValidator`
* **Purpose**: Manages the edit status and validation state of a single comic archive.
* **Key Fields & Validation Rules**:

| Property | Bindable Type | Validation Attribute | Description |
| :--- | :--- | :--- | :--- |
| `FileName` | `string` (read-only) | *None* | Archive file name |
| `IsDirty` | `bool` | *None* | Flags unsaved changes |
| `HasEmbeddedXml` | `bool` | *None* | True if archive physically contains `ComicInfo.xml` |
| `IsUntagged` | `bool` | *None* | True if archive lacks XML or has empty Series/Title |
| `StatusBadgeText` | `string` | *None* | `ERROR` > `UNTAGGED` > `MODIFIED` > `TAGGED` (first match wins) |
| `IsStatusError` / `IsStatusUntagged` / `IsStatusModified` / `IsStatusTagged` | `bool` | *None* | Mutually exclusive flags with the same precedence, bound by the Grid's **Status** column; excluded from dirty tracking |
| `Year` | `int?` | `[Range(1000, 9999)]` | Must be a 4-digit number |
| `Month` | `int?` | `[Range(1, 12)]` | Must be between 1 and 12 |
| `Volume` | `int?` | `[Range(0, int.MaxValue)]` | Must be positive |
| `Manga` | `bool` | *None* | Checked maps to `MangaDirection.Yes`, Unchecked to `MangaDirection.No` |

* **Validation Flow**:
  * Validated fields (`Volume`, `Year`, `Month`, `Day`) carry `[NotifyDataErrorInfo]`, so every setter call (typing in the grid, bulk edits) re-validates that property. Correcting or clearing the value clears the error. `ValidateAllProperties()` still runs on load.
  * `HasErrors` changes raise `MainWindowViewModel.CanSave`, and Save All skips rows with errors.
  * If validation fails, `HasErrors` becomes true, coloring DataGrid cells in red and disabling `SaveAllCommand`.
  * `IsDirty` becomes `true` when a property deviates from its baseline archive state.

### 2. `MainWindowViewModel` (Main Controller)
* **Inheritance**: `ViewModelBase` (inherits `ObservableObject`)
* **Core Collections**:
  * `Comics`: `ObservableCollection<ComicItemViewModel>` (source collection of all loaded comics).
  * `DisplayedComics`: `ObservableCollection<ComicItemViewModel>` (filtered collection bound to the DataGrid).
* **Filter & Search Controls**:
  * `FilterMode` (`ComicFilterMode`): Switches between `All`, `Untagged` (missing metadata), and `Modified` (unsaved changes).
  * `FilterSearchText`: Live quick-search filter across file name, series, title, writer, and publisher.
  * `FilterStatusText` & live counter badges (`AllFilterLabel`, `UntaggedFilterLabel`, `ModifiedFilterLabel`).
* **Key Observable Properties**:
  * `IsLoading` / `ProgressValue` / `ProgressText`: Real-time scan progress counter and dynamic streaming diagnostics.
  * `IsSlowShareWarningVisible` / `SlowShareWarningMessage`: Flags unseekable remote mounts (FTP/FUSE) and presents overlay advisory guidance.
* **Core Commands**:
  * `LoadDirectoryCommand`: Triggers directory scanning with bounded parallel concurrency, active file tracking, and live progress reporting.
  * `CancelScanCommand`: Aborts active folder scanning in milliseconds via stream-level `CancellationToken` checks while preserving whatever files were already parsed.
  * `SaveAllCommand`: Asynchronously writes all `IsDirty` items to disk using atomic repackaging.
  * `BulkApplyCommand`: Iterates selected grid items and applies sidebar-checked metadata fields.
  * `FindReplaceCommand`: Executes search-and-replace strings across target columns.
  * `RefreshGridCommand`: Re-scans active directory (`F5`). Asks first when rows have unsaved edits (see `ConfirmCanReloadAsync`).
  * `ConfirmCanReloadAsync(action)` / `ConfirmUnsavedChangesRequested`: Guard for every action that reloads the grid from disk (Refresh, Open Folder, Bulk Auto-Tag, batch rollback). With unsaved edits the view shows `PromptWindow` and the handler returns an `UnsavedChangesChoice` (`Save`, `Discard`, `Cancel`). Save proceeds only if every edit saved (`CanCloseAfterSave`); Cancel, or no handler attached, aborts and leaves the grid untouched. No prompt when nothing is unsaved.
  * `ToggleInspectorCommand`: Toggles visibility of the right-hand details/bulk inspector sidebar (`IsInspectorVisible`).
  * `ScrapeMetadataCommand`: Initiates ComicVine matching for selected items.
  * `SeriesSearchWizardCommand`: Opens interactive Series Search Wizard.
  * `InferMetadataFromFilenamesCommand`: Infers series, issue number, volume, and year from archive filenames.
  * `CheckForUpdatesCommand` & `ApplyUpdateCommand`: Queries and downloads GitHub updates.
  * `OpenLogsCommand`: Opens log directory in the system file manager.

---

### 3. `TaggingWorkspaceViewModel` (Review Queue)
Drives the in-window Tagging Workspace (`Views/TaggingWorkspaceView.axaml`), shown when `MainWindowViewModel.ActiveViewMode` is `TaggingWorkspace`.
* **Input**: a `MetadataScraperService` and the batch of `ComicItemViewModel`s to review.
* **State**: `CurrentIndex` / `ProgressText` ("Reviewing 12 of 47"), `Candidates` (ranked by match confidence), `SelectedCandidate`, `FieldDiffs` (`WorkspaceFieldDiffViewModel` rows with `IsSelected`), `MergeMode` (`FillMissing` ticks only empty local fields, `Overwrite` ticks every difference), `RemoveIntroPage`.
* **Page navigator**: `PageIndex`, `TotalPages`, `PageDisplayStatus` ("Page 2/5") and `HasMultiplePages` drive the prev/next buttons under the local cover (hidden for single-page archives). `PreviousPageCommand` / `NextPageCommand` load the page through `PageLoader` (default `ArchiveCoverService.LoadCoverWithHashAsync`), replace `LocalCover`, and recompute every candidate's `VisualSimilarity` and `MatchConfidence` against that page's hash, as in `ScraperMatchWindow`. Viewing a page after the first ticks `RemoveIntroPage`. Page count comes from `PageCounter` (`MetadataEditor.GetImageEntries`). Both delegates are public so tests need no real archive.
* **Commands**: `ApplyCommand` (applies checked fields, marks the comic dirty, stays), `ApplyAndNextCommand`, `SkipCommand`. Applying uses `MetadataScraperService.ApplyMetadata` with `SelectiveFields`; the archive is written later by Save All.
* **Keys** (handled in the view, ignored while a `TextBox` has focus): Enter = Apply & Next, Space / Esc = Skip.
* **Entry**: `MainWindowViewModel.TriggerTaggingWorkspaceCommand` (dashboard "Review Untagged Queue", Tools menu). The window checks the API key, then calls `OpenTaggingWorkspaceAsync` with the grid selection or `GetUntaggedReviewQueue()`. `CloseTaggingWorkspaceCommand` returns to Overview.
* **Related**: the single-book modal remains available; see [Metadata Editor](core_editor_api.md) for the stored fields.

## 🖥️ Layout Grid Specifications (`MainWindow.axaml`)

The main workspace area (`Grid.Row="2"`) uses a 3-column layout equipped with an interactive `GridSplitter`:

* **Column 0** (`Width="*"`, `MinWidth="400"`): Main DataGrid area containing virtualized spreadsheet rows with all 35 `ComicInfo` metadata fields. Includes a semi-transparent loading overlay and cancel button when `IsLoading == true`.
* **Column 1** (`Width="Auto"`): Vertical `GridSplitter` (`Width="6"`, `ResizeDirection="Columns"`). Allows interactive drag-resizing between `MinWidth="320"` and `MaxWidth="750"`.
* **Column 2** (`x:Name="InspectorColumn"`, `Width="360"`, `MinWidth="320"`): Collapsible details, bulk editing, and search & replace inspector panel (`Border` container).

```text
+------------------------------------------------------------------------------------------------------------------+
|  Top MenuBar: File  Edit  View  Tools  Help  (NativeMenu on macOS)                                              |
|  Toolbar: [📁 Open] [💾 Save All] [☑ Recursive] Path... [🌐 Scrape] [🧙 Series Wizard] [🔄 Refresh] [📋 Details]|
+----------------------------------------------------+---+---------------------------------------------------------+
|                                                    | G | Right Details Panel (Collapsible & Resizable):        |
| Left Column: Spreadsheet DataGrid                  | r |  - Tab 1: Metadata (Cover Art, 35 Metadata Fields)      |
| (Virtualized rows, dirty indicators,               | i |  - Tab 2: Bulk Tools (Multi-Field Apply, Find & Replace)|
|  semi-transparent loading overlay on scan)         | d |                                                         |
|                                                    | S |  Sidebar (TabControl):                                  |
|                                                    | p |  +---------------------------+                          |
|                                                    | l |  |  [Cover Image Thumbnail]  |                          |
|                                                    | i |  |  Title: [100 Bullets    ] |                          |
+----------------------------------------------------+---+---------------------------------------------------------+
| Status Bar: X files loaded | [ProgressBar] Scanning: 45/200 (22%) [✕ Cancel] | UpdateStatus | InkTag v0.13.0     |
+------------------------------------------------------------------------------------------------------------------+
```

## Responsive Layout Tiers

> **Terminology:** the user-facing names are **Library** (the left navigation panel, code name "Rail": `IsRailVisible`, `RailPane`) and **Details** (the right panel with Details / Bulk Edit / Bulk Tools tabs, code name "Inspector": `IsInspectorVisible`, `InspectorPane`). Code identifiers keep the old names because saved settings and tests depend on them.

`MainWindow` derives a `WindowWidthTier` (`WindowWidthTiers.FromWidth`) from its width and stores it on `MainWindowViewModel.WidthTier`:

| Tier | Width | Behavior |
|---|---|---|
| `Full` | ≥ 1300px | Everything inline with full labels. |
| `Compact` | 1000–1299px | Icon-only secondary toolbar buttons (`ShowToolbarLabels`), shortened recursive label (`RecursiveCheckBoxLabel`), two-row filter bar, inspector capped at its minimum width. |
| `Narrow` | < 1000px | Rail and Inspector are overlays driven by `IsRailOverlayOpen` / `IsInspectorOverlayOpen`. |

`IsRailVisible` / `IsInspectorVisible` remain the user's persisted preferences; views bind to `EffectiveRailVisible` / `EffectiveInspectorVisible`, which resolve to the preference in Full/Compact and to the overlay flags in Narrow. `ToggleRail` / `ToggleInspector` act on the overlay flags in Narrow, opening one closes the other, selecting a comic opens the inspector overlay, `CloseOverlays()` (bound to `Esc` in `MainWindow.OnKeyDown`) dismisses them, and leaving Narrow closes them. `MainWindow.ApplyLayout()` repositions `RailPane`, `InspectorPane` and `CenterPane` in `MainWorkspaceGrid` for each tier and flips the filter bar between one and two rows. Window `MinWidth` is 800. The spreadsheet freezes the first two columns (`FrozenColumnCount="2"`). Tests: [ResponsiveLayoutTests](testing.md).
