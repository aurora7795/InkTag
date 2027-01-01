# Manual Testing & Verification Queue (`manual_testing.md`)

This file is the living ledger for tracking manual quality assurance activities, GUI inspections, hardware/OS-specific verifications, and smoke tests that need to be performed at the keyboard following code changes.

---

## 📖 Protocol & Lifecycle

1. **Agent Queueing Protocol**: Whenever an AI agent or developer implements a feature, bugfix, or refactoring that involves visual UI behavior, filesystem interactions, OS-specific features, or external network integrations, they **must** add an entry under [⏳ Pending Manual Verification](#-pending-manual-verification).
2. **User Keyboard Verification**: When the human tester/maintainer gets to the keyboard:
   - Follow the step-by-step checklist.
   - Check off completed steps (`- [x]`).
   - If issues or deviations are found, record observations under **Tester Notes** and reopen/create a tracking issue.
   - If all steps pass, move the entry to [✅ Completed Verifications](#-completed-verifications).

---

## ⏳ Pending Manual Verification

### [Issue #93]: Tagging Workspace page navigator
* **Branch / Commit:** `feat/issue-93-workspace-page-navigator`
* **Date Added:** 2027-01-01
* **Target Subsystems:** `InkTag.Gui` (`TaggingWorkspaceView`, `TaggingWorkspaceViewModel`)
* **Environment / OS:** macOS (and Windows if available).
* **Goal:** Verify the prev/next page controls show other archive pages and refresh candidate cover matching.

#### Manual Test Steps:
- [ ] **Step 1:** Open Tools > Tagging Workspace on a multi-page comic. Expected: ◀ Page 1/N ▶ appears under the cover; ◀ does nothing on page 1.
- [ ] **Step 2:** Click ▶ on a comic whose first page is an ad. Expected: the cover shows page 2, the label reads Page 2/N, "Remove intro page on apply" becomes ticked, and candidate cover-match percentages change.
- [ ] **Step 3:** Click ◀ back to page 1. Expected: original cover and percentages return.
- [ ] **Step 4:** Move to the next comic. Expected: navigator resets to page 1 of that comic; a single-page comic hides the navigator.

* **Expected Result:** Page switching is quick, and similarity badges reflect the page shown.
* **Tester Notes:**

### [GUI]: Tagging Workspace hidden outside its own view
* **Branch / Commit:** `fix/readme-screenshots`
* **Date Added:** 2026-12-30
* **Target Subsystems:** `InkTag.Gui` (`MainWindow.axaml`)
* **Environment / OS:** macOS (and Windows if available).
* **Goal:** Verify the Tagging Workspace panels no longer overlap the Overview, Grid and Cover Wall tabs, and still appear when opened.

#### Manual Test Steps:
- [ ] **Step 1 (Overview):** Open a folder and stay on Overview. Expected: no "Local comic", "Field changes", "ComicVine candidates" panels or Skip/Apply bar behind or over the dashboard.
- [ ] **Step 2 (Grid and Cover Wall):** Switch to Grid, then Cover Wall. Expected: only the grid or cover wall shows, with no stray workspace panels or bottom bar.
- [ ] **Step 3 (Workspace):** Open Tools > Tagging Workspace. Expected: the workspace appears as before, then leaving it hides it again.

#### Tester Notes:
*(Add observations here)*

### [GUI]: Tagging Workspace Review Queue (#44)
* **Branch / Commit:** `claude/project-thread-5zfw55`
* **Date Added:** 2026-12-26
* **Target Subsystems:** `InkTag.Gui` (`TaggingWorkspaceView`, `TaggingWorkspaceViewModel`, dashboard, Tools menu)
* **Environment / OS:** macOS (and Windows if available). Needs a ComicVine API key and a copy of a few untagged comics.
* **Goal:** Verify batch review works in-window with keyboard shortcuts and correct progress.

#### Manual Test Steps:
- [ ] **Step 1 (Enter from dashboard):** Open a folder with 3+ untagged comics, go to Overview and click "Review Untagged Queue". Expected: the workspace appears in the main window (no dialog) showing "Reviewing 1 of N", the local cover, candidates and a diff.
- [ ] **Step 2 (Merge mode):** Toggle Fill missing / Overwrite. Expected: checkboxes re-select (fill-missing ticks only empty local fields; overwrite ticks every difference).
- [ ] **Step 3 (Apply & Next):** Press Enter. Expected: the item advances, progress becomes "2 of N", and the earlier row is marked modified in the grid.
- [ ] **Step 4 (Skip):** Press Space, then on another item Esc. Expected: each skips without changing the comic.
- [ ] **Step 5 (Typing):** Click into a text box and press Space/Enter. Expected: keys type normally and do not skip or apply.
- [ ] **Step 6 (Finish and save):** Review to the end. Expected: "Done: X applied, Y skipped". Exit, then Save All and confirm the archives are tagged.
- [ ] **Step 7 (Tools menu):** Select two comics in the grid, use Tools > Tagging Workspace. Expected: only those two are reviewed.
- [ ] **Step 8 (Look):** Check layout at narrow and wide window sizes and in dark/light themes. Expected: readable, three columns, action bar always visible.

### [GUI]: Grid Validation Before Saving (#85)
* **Branch / Commit:** `claude/project-thread-t1xm3g`
* **Date Added:** 2026-12-25
* **Target Subsystems:** `InkTag.Gui` (`ComicItemViewModel`, DataGrid, Save All)
* **Environment / OS:** Any. Use a copy of a comic.
* **Goal:** Verify invalid Year/Month/Day/Volume typed into the grid block saving.

#### Manual Test Steps:
- [ ] **Step 1 (Invalid month):** Type `13` in a row's Month cell. Expected: the cell shows an error and Save All is disabled.
- [ ] **Step 2 (Correct it):** Change Month to `12`. Expected: the error clears and Save All is enabled.
- [ ] **Step 3 (Year and Day):** Repeat with Year `99` and Day `32`. Expected: same behaviour.
- [ ] **Step 4 (Mixed rows):** With one invalid row and one valid edited row, close the window and choose Save. Expected: the invalid row is not written and the window stays open.

### [Issue #69]: Duplicate Entry Names Keep Every Page
* **Branch / Commit:** `claude/project-thread-eg6efx`
* **Date Added:** 2026-12-25
* **Target Subsystems:** `InkTag.Core` (`ArchiveSecurity`), `InkTag.Gui`
* **Environment / OS:** Windows or macOS (case-insensitive filesystem) and Linux. Use copies of comics.
* **Goal:** Verify no page is lost when saving an archive with colliding entry names.

#### Manual Test Steps:
- [ ] **Step 1 (Exact duplicate):** Build a CBZ with two different images both named `001.jpg` (for example with a zip tool that allows duplicate names). Open it in InkTag and note the page count. Edit the title and save. Expected: the saved CBZ has the same number of images, one of them named `001 (2).jpg`.
- [ ] **Step 2 (Case-only duplicate, Windows/macOS):** Repeat with `001.jpg` and `001.JPG`. Expected: both pages survive the save.
- [ ] **Step 3 (Duplicate ComicInfo.xml):** Repeat with two `ComicInfo.xml` entries. Expected: the file opens, saves, and ends with a single `ComicInfo.xml`.

### [Unsaved Edits]: Prompt Before Reloading the Library
* **Branch / Commit:** `claude/project-thread-af2pa9`
* **Date Added:** 2026-12-25
* **Target Subsystems:** `InkTag.Gui` (`MainWindow`, `MainWindowViewModel`, `PromptWindow`)
* **Environment / OS:** Any. Use a folder of comic copies.
* **Goal:** Verify every reload path asks before discarding unsaved edits (#71).

#### Manual Test Steps:
- [ ] **Step 1 (Refresh, Cancel):** Open a folder, edit a Title (row shows `MODIFIED`), press F5, choose Cancel. Expected: the prompt says "before refreshing the grid"; the grid and your edit are untouched.
- [ ] **Step 2 (Refresh, Discard):** Press F5 again, choose Discard. Expected: the grid reloads and the edit is gone.
- [ ] **Step 3 (Refresh, Save):** Edit a Title, press F5, choose Save. Expected: it saves, then reloads showing the new title.
- [ ] **Step 4 (Open Folder):** Edit a row, use Open Folder and pick a folder. Expected: prompt first; Cancel keeps the current library open and the edit in place.
- [ ] **Step 5 (Bulk Auto-Tag):** Edit a row, click Bulk Auto-Tag. Expected: prompt appears before the queue window opens; Cancel opens no queue.
- [ ] **Step 6 (Rollback):** With an edit pending and a recent batch job, click Roll Back. Expected: prompt first; Cancel does not roll back.
- [ ] **Step 7 (No edits):** With no unsaved edits, repeat F5, Open Folder and Bulk Auto-Tag. Expected: no prompt.

**Tester Notes:**

---

### [Data Safety]: Close Prompt, Network Share Saves, Cover Images
* **Branch / Commit:** `fix/review-data-safety`
* **Date Added:** 2026-12-24
* **Target Subsystems:** `InkTag.Gui` (`MainWindow`), `InkTag.Core` (`ArchiveSwapService`), `InkTag.Mcp`
* **Environment / OS:** Any, with a network share, and an MCP client. Use copies of comics.
* **Goal:** Verify the behaviour automated tests can't reach.

#### Manual Test Steps:
- [ ] **Step 1 (Declined CBR prompt):** Edit a `.cbr`, close the window, choose Save, then decline the conversion. Expected: the window stays open, the row is still `MODIFIED`, and the status bar counts the unsaved comics.
- [ ] **Step 2 (Invalid row):** Use a comic whose `ComicInfo.xml` already has a Year of `10000`. Edit its title and edit another row, then close and choose Save. Expected: the other row saves and the window stays open.
- [ ] **Step 3 (Clean close):** Edit a row, close and choose Save. Expected: it saves and the window closes.
- [ ] **Step 4 (Network share):** Edit and save a comic on an SMB share, and on a GVFS FTP mount if available. Expected: it saves, with no `.bak` or `.inktag-tmp` files left behind.
- [ ] **Step 5 (Vision):** From an MCP client, call `extract_cover_image` with `returnBase64: true`. Expected: the model can describe the cover.

### [Scraper]: Publisher & Imprint from ComicVine Volume (provenance-gated)
* **Branch / Commit:** `feat/scrape-publisher-imprint`
* **Date Added:** 2026-12-22
* **Target Subsystems:** `InkTag.Core` (`ComicVineProvider`, `BulkScrapeQueueService`, `MetadataScraperService`) via Bulk Auto-Tag, Series Search Wizard and CLI `scrape`
* **Environment / OS:** Any (requires ComicVine API key)
* **Goal:** Verify that Publisher (e.g. *Altraverse*) is written **only for explicitly chosen volumes** (wizard/manual) and that fully automatic matches leave Publisher/Imprint untouched.

#### Manual Test Steps:
- [ ] **Step 1 (Manual → Publisher written):** Load `InkTag_Data/Solo Leveling`, pick the altraverse volume via the wizard, Apply/Save. Expected: `unzip -p '<file>.cbz' ComicInfo.xml | grep Publisher` shows `<Publisher>Altraverse</Publisher>`.
- [ ] **Step 2 (Auto → stays neutral):** Take a file with no Publisher, let the queue match it automatically (no wizard), Save without touching the row. Expected: Series/Number/Year are written, Publisher remains absent.
- [ ] **Step 3 (Rematch cascade):** Wizard pick with "Rematch remaining unmatched" active, then Save all. Expected: every rematched row gets the chosen volume's Publisher.
- [ ] **Step 4 (One-shot paths):** CLI `dotnet run --project src/InkTag.Cli/InkTag.Cli.csproj -- scrape "<some cbz>"`. Expected: automatic → no Publisher written; volume API call still only once per series per batch (cache).
- [ ] **Step 5 (Soft failure):** Optionally interrupt network mid-batch (or ignore). Expected: save still succeeds; log may show `volume publisher/imprint lookup failed …`; Publisher simply stays empty.

#### Tester Notes:
- 

### [Wizard/Confidence]: Anchor Row Rescoring + Honest Confidence Tooltip
* **Branch / Commit:** `feat/bulk-wizard-multi-row-series-apply`
* **Date Added:** 2026-12-22
* **Target Subsystems:** `InkTag.Gui` (`BulkScrapeQueueWindow`, `MainWindow`, `BulkScrapeItemViewModel`)
* **Environment / OS:** Any (requires ComicVine API key)
* **Goal:** Verify wizard-picked matches on the anchor row show correct (high) Confidence instead of ~50 %, and that the tooltip now honestly shows what the scorer compared (especially the Year line).

#### Manual Test Steps:
- [ ] **Step 1 (Anchor rescoring):** Load `InkTag_Data/Solo Leveling`, start the queue, open the wizard on row `08` (right-click → Series Search Wizard → pick the altraverse *Band 8* issue → Quick Apply). Expected: Confidence ≈ 90–100 % (not 50 %), status Matched. Same for row `07`.
- [ ] **Step 2 (Tooltip truth):** Hover the Confidence cell of a healthy row. Expected: `✓ Series: 'Solo Leveling' (file: 'Solo Leveling')`, `✓ Issue: #8 (file: '8')`, `✓ Year: 2023 = candidate 2023`, `✓ Cover Visual Match: …`.
- [ ] **Step 3 (Tooltip penalty visibility):** Find a row with a wrong year (e.g. an old mistagged file). Expected: tooltip line like `✗ Year: file 2022 vs candidate 2025 (SEVERE MISMATCH — confidence penalty applied)` — no more unconditional ✓.
- [ ] **Step 4 (Main-window wizard):** Single comic in the main grid → Tools menu → Series Search Wizard → Quick Apply. Expected: Details panel / confidence badge shows the re-scored high confidence, and saving writes correct metadata.
- [ ] **Step 5 (Regression):** Compare & Apply Fields path from the wizard still opens the diff dialog with the picked candidate.

#### Tester Notes:
- 

### [Bulk Auto-Tag]: Rematch Score Integrity (Confidence / Cover Match per Row) + Multi-Row Scope
* **Branch / Commit:** `feat/bulk-wizard-multi-row-series-apply`
* **Date Added:** 2026-12-22
* **Target Subsystems:** `InkTag.Core` (`BulkScrapeQueueService.RematchItemsWithSeriesCoreAsync`), `InkTag.Gui` (`BulkScrapeQueueWindow`, `SeriesSearchWizardWindow`)
* **Environment / OS:** Any (requires ComicVine API key)
* **Goal:** Verify rematch rows show their own per-row Confidence/Cover Match values again (previously all rows displayed the last-ranked item's scores, e.g. identical bogus 20 %), and that a multi-row wizard apply no longer re-tags the rest of the queue.

#### Manual Test Steps:
- [ ] **Step 1 (Reproduce old bug fixed):** Load `InkTag_Data/Attack on Titan`, run the queue, then highlight ~6 rows → right-click → **🧙 Series Search Wizard** → pick *Attack on Titan* (Carlsen "Band" volume) → Quick Apply. Expected: rows show **distinct, plausible** Confidence (mostly 95–100 %) and Cover Match values (e.g. Band 3/4 ≈ 98 %, Band 6 = 100 %) — not one identical value everywhere.
- [ ] **Step 2 (Volume 1 really different):** Expected: the Band 1 row's Cover Match is genuinely low (~55 %) because that file's cover differs; its Confidence should still be high (issue + year text match).
- [ ] **Step 3 (No queue-wide side effect):** With rows highlighted, the wizard must NOT show the "Rematch remaining unmatched comics in queue" checkbox, and after applying, rows of other series keep their previous status (no "Attack on Titan" candidates on e.g. Hadi Girl rows).
- [ ] **Step 4 (Single-row flow unchanged):** Open the wizard on a single row (no multi-selection). Expected: checkbox visible again, checked by default, queue-wide rematch fires as before.
- [ ] **Step 5 (Rematch without prior queue run):** Load a folder, do NOT click Start Queue, highlight several rows → wizard → apply. Expected: Cover Match badges/percentages are still computed (local cover hash generated on demand).

#### Tester Notes:
- 

### [Bulk Auto-Tag]: Series Search Wizard Applies to All Highlighted Rows
* **Branch / Commit:** `feat/bulk-wizard-multi-row-series-apply`
* **Date Added:** 2026-12-22
* **Target Subsystems:** `InkTag.Gui` (`BulkScrapeQueueWindow`, `SeriesSearchWizardWindow`, `BulkScrapeQueueViewModel`), `InkTag.Core` (`BulkScrapeQueueService.RematchSelectedItemsWithSeriesAsync`)
* **Environment / OS:** Any (requires ComicVine API key)
* **Goal:** Verify the Series Search Wizard now updates every highlighted queue row instead of only one.

#### Manual Test Steps:
- [ ] **Step 1 (Setup):** Open the folder with the Solo Leveling files (e.g. `InkTag_Data/Solo Leveling`) via **Bulk Auto-Tag** and start the queue so all rows are loaded.
- [ ] **Step 2 (Multi-select):** Highlight several rows of the same series (Ctrl/Shift click). Right-click → **🧙 Series Search Wizard...**
* Expected: the wizard's step 2 header shows a green hint like "⚡ N queue rows selected — this series will be applied to all of them, each matched to its own issue."
- [ ] **Step 3 (Apply):** Search the series, choose the volume (e.g. *Solo Leveling: Altaverse*), pick the issue that matches the highlighted anchor row, click **⚡ Quick Apply All**.
* Expected: the anchor row shows `Matched` with the picked issue; all other highlighted rows get re-evaluated against the same volume and each shows its own issue number (status bar: "Series '…' applied: X of Y selected row(s) matched.").
- [ ] **Step 4 (Per-issue correctness):** Spot-check 2–3 rows (e.g. file `#3` matched to issue #3, not #1). Rows without a parsable issue number may land in **Review Needed** — verify their candidate list comes from the chosen volume.
- [ ] **Step 5 (Saved rows untouched):** With at least one already **Saved** row still highlighted, repeat the wizard. Expected: the Saved row keeps its old metadata (status bar counts it as skipped/not eligible).
- [ ] **Step 6 (Regression — single row):** Open the wizard on a single (un-highlighted) row. Expected: no green banner, behavior identical to before (only that row updated; "Rematch remaining unmatched" checkbox unchanged).
- [ ] **Step 7 (Write):** Click **💾 Apply Matched to Comic Archives** and verify the written `ComicInfo.xml` of several files contains the chosen volume's series title and the correct per-file issue numbers.

#### Tester Notes:
- 

### [UI Review]: Grid Rename, Status Column, Distinct Icons, Accessible Names, De-duplicated Info
* **Branch / Commit:** `feat/ui-review-quick-fixes`
* **Date Added:** 2026-12-21
* **Target Subsystems:** `InkTag.Gui` (`MainWindow.axaml`, `ComicItemViewModel`)
* **Environment / OS:** Any
* **Goal:** Verify the UI review quick fixes.

#### Manual Test Steps:
- [ ] **Step 1 (Names):** Open a folder. Expected: the view tabs read Overview / Grid / Cover Wall, the View menu says Grid, and the Overview button says "Open Grid".
- [ ] **Step 2 (Status column):** In Grid view, with a mix of tagged and untagged files. Expected: first column is **Status** with `UNTAGGED` (red), `TAGGED` (green), `MODIFIED` (amber, after editing a tagged comic), `ERROR` (dark red, with the error as tooltip). Sorting the column groups by status. Editing a field flips TAGGED to MODIFIED immediately.
- [ ] **Step 3 (Icons):** Expected: Auto-Tag 🏷️, Bulk Auto-Tag 📚, Sync to Komga ☁️, Refresh 🔄, Library 🗂️, Details 📋, no two toolbar buttons share an icon. Overview Quick Actions use the same icons.
- [ ] **Step 4 (Accessible names):** With a screen reader (Orca / VoiceOver / Narrator) or an accessibility inspector, focus each toolbar button. Expected: announced as its name ("Auto-Tag", "Sync to Komga", "Library panel", ...), not as an emoji description.
- [ ] **Step 5 (No duplicate info):** Expected: the folder path appears once (view bar, not status bar). The "Showing X of Y comics" count appears once per view: filter bar in Grid, header in Overview, view bar in Cover Wall.

### [Layout]: Responsive Main Window (Full / Compact / Narrow)
* **Branch / Commit:** `feat/responsive-main-layout`
* **Date Added:** 2026-12-20
* **Target Subsystems:** `InkTag.Gui` (`MainWindow`, `MainWindowViewModel`, `WindowWidthTier`)
* **Environment / OS:** Linux / macOS / Windows (resize by dragging the window edge)
* **Goal:** Verify the toolbar, filter bar, Library and Details adapt cleanly at each width.

#### Manual Test Steps:
- [ ] **Step 1 (Full, ≥1300px):** Open a folder of comics and maximize. Expected: all toolbar labels visible, Library and Details inline, search box on the same row as the filter pills, no overlap with the "Showing X of Y" count.
- [ ] **Step 2 (Compact, 1000–1299px):** Drag narrower. Expected: toolbar buttons except Open Folder and Auto-Tag become icon-only with tooltips, the checkbox reads "Recursive", the search box drops to its own row, the Details panel is no wider than ~320px, nothing is clipped at the right edge.
- [ ] **Step 3 (Narrow, <1000px):** Drag narrower again. Expected: Library and Details disappear and the grid fills the window. Click the Library icon: the Library panel slides over the grid. Click a comic: the Details overlay opens and the Library panel closes. Press `Esc`: the overlay closes.
- [ ] **Step 4 (Preference preserved):** With the Library panel visible at Full width, shrink to Narrow, toggle overlays, then widen back. Expected: Library and Details return inline exactly as before, and overlays are closed.
- [ ] **Step 5 (Frozen columns):** In Grid, scroll the table horizontally. Expected: Untagged and File Name stay pinned.
- [ ] **Step 6 (Minimum size):** Shrink to the minimum (800px). Expected: toolbar still fully visible.

### [Discussion]: Batman Volume Resolution (Issues + TPBs)
* **Branch / Commit:** `fix/batman-volume-resolution`
* **Date Added:** 2026-12-20
* **Target Subsystems:** `InkTag.Core` (`ComicVineProvider`, `MetadataScraperService`), Scraper Match window
* **Environment / OS:** Any, with a valid ComicVine API key
* **Goal:** Verify the correct Batman volume/issue appears for single issues and TPBs.

#### Manual Test Steps:
- [ ] **Step 1 (Single issue with year):** Open a Batman (2016) issue named like `Batman 012 (2017).cbz`, run Scrape. Expected: candidate list includes `Batman #12` from the 2016 volume, ranked top.
- [ ] **Step 2 (No year):** Rename the file without a year and re-run. Expected: Batman issue #12 from a `Batman` volume still appears in candidates.
- [ ] **Step 3 (TPB):** Run Scrape on a Batman TPB (e.g. `Batman Vol 1 - I Am Gotham`). Expected: the TPB's volume appears in candidates, or is reachable via Series Search Wizard.
- [ ] **Step 4 (Regression):** Scrape a non-Batman comic (e.g. Avengers 1963 run). Expected: results unchanged.

### [Issues #49, #16, #62, #63]: Status Bar Cancel Anchor, Cover Wall Virtualization/Selection/Badges, & Velopack Updater
* **Branch / Commit:** `fix/issues-49-16-62-63-64`
* **Date Added:** 2026-12-03
* **Target Subsystems:** `InkTag.Gui` (`MainWindow`, `MainWindowViewModel`, `ComicItemViewModel`, `UpdateService`), `.github/workflows/release.yml`
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify fixed status bar cancel button position during scans, Cover Wall virtualization/active-card highlight/`Cover X%` badge, and Velopack in-place updates on tagged releases.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Fixed Cancel Button Position - #49):**
  1. Open a folder with 500+ comics to trigger a directory scan.
  2. Observe the `✕ Cancel` button in the bottom status bar while filenames stream rapidly in `ProgressText`.
  3. Verify `✕ Cancel` stays stationary immediately to the right of the progress bar and clicking it cancels the scan cleanly.
- [ ] **Step 2 (Verify Cover Wall Active Highlight, Confidence Badge, & Virtualization - #62, #63):**
  1. Switch to **🖼️ Cover Wall** on a large library (or 200+ comics) and scroll up/down rapidly.
  2. Verify scrolling is smooth, thumbnails load for visible rows without stalling, and dragging the **Card Size** slider (`120px–360px`) reflows columns cleanly.
  3. Click a card and verify it displays a clear accent border (`AppAccentBrush`, `2px`) that moves when selecting another card.
  4. Auto-tag a comic via **Auto-Tag** / **Series Search Wizard** / **Bulk Scrape** and verify the `Cover X%` badge appears on its Cover Wall card.
- [ ] **Step 3 (Verify Velopack In-Place Update on macOS & Linux AppImage - #16):**
  1. On a tagged release build (`v*.*.*`), launch the packaged `InkTag.app` (macOS) or `InkTag-Linux-x86_64.AppImage` (Linux) when a newer release exists.
  2. Click **Help → Check for Updates** and **Install & Restart Update**.
  3. Verify the update downloads and applies in-place with automatic restart rather than falling back to the browser.

* **Expected Result:** Status bar cancel button remains fixed, Cover Wall virtualizes smoothly with active highlight and `Cover X%` badges, and Velopack in-place updates succeed on tagged macOS/Linux builds.

### [Issues #41, #42, #43]: View/Rail Persistence, CLI Backup/Batch Subcommands, & Cover Wall Gallery
* **Branch / Commit:** `feat/issue-41-42-43-views-cover-wall-cli-backup`
* **Date Added:** 2026-12-03
* **Target Subsystems:** `InkTag.Core` (`AppSettings`), `InkTag.Gui` (`MainWindow`, `MainWindowViewModel`), `InkTag.Cli` (`CliApp`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify view mode and Library Rail persistence across restarts, Cover Wall visual gallery rendering/zoom/sorting/actions, and CLI backup/batch subcommands.

#### Manual Test Steps:
- [ ] **Step 1 (Verify View Mode & Rail State Persistence - #41):**
  1. Launch InkTag GUI, switch to **Cover Wall** (or **Grid**), and collapse the Library Navigation Rail.
  2. Quit and relaunch InkTag GUI.
  3. Verify the application opens directly in the previously selected view mode with the Library Rail collapsed.
- [ ] **Step 2 (Verify Cover Wall Gallery View - #43):**
  1. Open a comic folder and switch to **🖼️ Cover Wall** in the top tabbar.
  2. Verify cover thumbnails load asynchronously with `UNTAGGED` / `MODIFIED` / `CBR` status badges.
  3. Drag the **Card Size** zoom slider from `120px` to `360px` and verify cards resize smoothly.
  4. Change the **Sort** dropdown (`Series`, `IssueNumber`, `Publisher`, `UntaggedFirst`) and verify cards reorder.
  5. Click a card to verify it binds to the Inspector Drawer (`ActiveComic`), and test the per-card **Auto-Tag**, **Inspect**, and **Open** buttons.
- [ ] **Step 3 (Verify CLI Backup & Batch Subcommands - #42):**
  1. Run `inktag backup list --json` and `inktag batch list --json` against a directory with recent edits.
  2. Run `inktag backup restore <archivePath> --dry-run` and `inktag backup restore <archivePath>` to verify single-file restoration.
  3. Run `inktag batch rollback <batchJobId> --json` and verify `redoBatchJobId` is returned and can reverse the rollback.

* **Expected Result:** Layout preferences persist across restarts, Cover Wall renders and interacts smoothly with the rail and inspector, and CLI backup/batch commands work in both text and JSON modes.

### [Issues #54 & #56]: MCP & Core Security Hardening Verification
* **Branch / Commit:** `fix/issue-54-56-security-hardening`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Mcp` (`ComicTools.cs`), `InkTag.Core` (`ArchiveSecurity.cs`, `AppLogger.cs`, `AppSettings.cs`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify MCP read-only/workspace boundary enforcement, Komga connection check without credential leakage, and OS file manager opening of the log folder.

#### Manual Test Steps:
- [ ] **Step 1 (Verify `OpenLogFolder` via GUI/CLI):**
  1. Launch InkTag GUI and trigger "Open Log Folder" (e.g., from Settings or Help).
  2. Verify the OS file manager opens and highlights/shows the log file cleanly without shell errors.
- [ ] **Step 2 (Verify MCP `--read-only` & `INKTAG_ALLOWED_ROOT_PATHS`):**
  1. Start `InkTag.Mcp` with `--read-only` and `INKTAG_ALLOWED_ROOT_PATHS` pointing to a test comic directory.
  2. Verify `ExtractCoverImage` with `outputPath` is blocked, while `ExtractCoverImage` with `returnBase64: true` and no `outputPath` succeeds without leaving temp files on disk.
  3. Verify `SyncKomgaBookOrSeries` is blocked in read-only mode.
- [ ] **Step 3 (Verify `settings.json` POSIX Permissions on macOS/Linux):**
  1. Save settings in InkTag GUI and run `ls -l ~/.config/InkTag/settings.json` (or platform config dir).
  2. Verify permissions are `-rw-------` (`0600`).

* **Expected Result:** All boundary, read-only, and file-permission checks hold without regressions to normal workflows.
### [Issues #50, #51, #52]: GUI Settings Preservation, Scan/Cover Concurrency, & Bulk Scrape Lockup
* **Branch / Commit:** `fix/issue-50-51-52-gui-bugs`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Gui` (`SettingsWindow`, `MainWindowViewModel`, `BulkScrapeQueueViewModel`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify that testing Komga connection preserves existing settings on Cancel, selecting comics during a scan does not cancel the scan, and Bulk Scrape Apply with zero eligible items does not lock the UI.

#### Manual Test Steps:
- [ ] **Step 1 (Verify `TestKomga_Click` Preserves Settings on Cancel - #50):**
  1. Open Settings, ensure a ComicVine API key is configured, then enter a Komga URL and click **Test Connection**.
  2. Click **Cancel** to close Settings, then reopen Settings.
  3. Verify your ComicVine API key, theme, and previous Komga settings are intact.
- [ ] **Step 2 (Verify Scan vs. Cover Load Independence - #51):**
  1. Open a large comic folder to start a library scan.
  2. While scanning is in progress, click a comic row in the grid to load its cover in the inspector.
  3. Verify the library scan continues uninterrupted to completion.
- [ ] **Step 3 (Verify Bulk Scrape Empty Apply - #52):**
  1. Open Bulk Auto-Tag Queue and uncheck all matched items (or open with no matched items), then click **Apply**.
  2. Verify the status message updates and the **Start** / **Apply** buttons remain responsive (not stuck in a running state).

* **Expected Result:** Settings are preserved on Cancel, scans are not cancelled by row selection, and Bulk Scrape Queue buttons remain usable.
### [Issue #55]: MCP `ScrapeComicMetadata` Intro-Page Stripping & Async Cancellation
* **Branch / Commit:** `fix/issue-55-mcp-strip-and-async`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Mcp` (`ComicTools.cs`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify `ScrapeComicMetadata` with `stripIntroPage: true` on a `.cbr` file writes metadata to the converted `.cbz` and records the post-strip cover hash.

#### Manual Test Steps:
- [ ] **Step 1 (Verify `ScrapeComicMetadata` on `.cbr` with `stripIntroPage: true`):**
  1. Connect an MCP client to `InkTag.Mcp` and invoke `ScrapeComicMetadata` on a `.cbr` comic with a provider intro page (`stripIntroPage: true`, `dryRun: false`).
  2. Verify the `.cbr` is converted to `.cbz`, the intro page is removed, and the scraped `ComicInfo.xml` metadata is saved inside the `.cbz`.
  3. Inspect `GetBackupProvenance` for the backup and verify `coverDHash` corresponds to the real cover (post-strip page 0).

* **Expected Result:** Metadata is written to the converted `.cbz` and provenance reflects the true cover.
### [Issue #57]: CBR-to-CBZ Collision Protection & Nested Page Order
* **Branch / Commit:** `fix/issue-57-core-cbr-and-xml-fixes`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Core` (`ArchiveSwapService`, `ComicArchiveHandler`, `MetadataEditor`, `ComicInfoXmlSanitizer`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify `.cbr` editing does not overwrite a sibling `.cbz` file and nested chapter archives strip/preview pages in consistent order.

#### Manual Test Steps:
- [ ] **Step 1 (Verify `.cbr` + `.cbz` Sibling Collision Guard):**
  1. Place both `Issue 1.cbr` and `Issue 1.cbz` in the same folder.
  2. Attempt to edit/save metadata on `Issue 1.cbr`.
  3. Verify InkTag reports an error instead of deleting `Issue 1.cbz`.
- [ ] **Step 2 (Verify Nested Archive Page Ordering):**
  1. Open a `.cbz` with chapter subdirectories (`ch1/001.jpg`, `ch2/001.jpg`) and strip page 0.
  2. Verify `ch1/001.jpg` is removed rather than `ch2/001.jpg`.

* **Expected Result:** Pre-existing `.cbz` files are protected from silent deletion and nested archive page ordering is consistent.
### [Issue #58]: Bulk Scrape Multi-Year Series Clustering & Timeout Resilience
* **Branch / Commit:** `fix/issue-58-scrapers-concurrency-and-caching`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Core` (`RateLimitedHttpClient`, `ComicVineProvider`, `BulkScrapeQueueService`, `ScraperCacheService`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify bulk scraping a folder containing two series with the same name but different years resolves distinct volumes and does not hang on slow responses.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Multi-Year Series Clustering):**
  1. Place two comics with the same series title and different years (e.g. `Series (1986) #001.cbz` and `Series (2016) #001.cbz`) in a folder and run Bulk Auto-Tag.
  2. Verify each comic matches against its respective volume year instead of sharing the first volume's results.

* **Expected Result:** Distinct series years resolve independently and error responses are not cached.
### [Issue #59]: Komga Sync Exact Matching & Resource Cleanup
* **Branch / Commit:** `fix/issue-59-komga-escaping-and-disposal`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Core` (`KomgaClient`, `KomgaSyncService`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify Komga sync does not mis-tag unrelated books/series when no exact path or name match exists.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Unmatched Book/Series Does Not Target Wrong Item):**
  1. Sync a local comic whose filename/series is not present on Komga (or shares a partial substring with another book).
  2. Verify Komga sync reports not found rather than analyzing an unrelated book/series.

* **Expected Result:** Unmatched items report a clean failure without touching unrelated Komga entries.
### [Issue #60]: CLI Exit Codes & `stdout`/`stderr` Separation
* **Branch / Commit:** `fix/issue-60-cli-exit-codes-and-streams`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Cli` (`CliApp.cs`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify failed CLI commands return non-zero exit codes and route non-JSON errors to `stderr`.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Non-Zero Exit Code & `stderr` Routing):**
  1. Run `dotnet run --project src/InkTag.Cli -- remove-page <test.cbz> --index 999` and inspect `$?` (`$LASTEXITCODE` on Windows).
  2. Verify exit code is `1` and the error message is printed to `stderr` (not `stdout`).

* **Expected Result:** Failed operations exit with non-zero status and keep `stdout` clean.
### [Issue #53]: XAML Bindings, Modal Dialogs, & Update Status
* **Branch / Commit:** `fix/issue-53-gui-bindings-and-update-fallback`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Gui` (`MainWindow.axaml`, `ScraperMatchWindow.axaml`, `App.axaml.cs`, `UpdateService.cs`)
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify `Ctrl+A`/`Cmd+A` selects all rows, `Black & White` and `Bulk Manga` checkboxes toggle cleanly, and `ScraperMatchWindow` displays `MATCH` badge without binding errors.

#### Manual Test Steps:
- [ ] **Step 1 (Verify `Ctrl+A`/`Cmd+A` & Inspector/Bulk Checkboxes):**
  1. Open a folder in InkTag GUI, press `Ctrl+A` (`Cmd+A` on macOS), and verify all rows are selected.
  2. Toggle `Black & White` in the Inspector and `Set Manga Direction` -> `Manga (Right-to-Left)` in Bulk Tools; verify both mark/apply cleanly.

* **Expected Result:** No Avalonia binding errors in debug output and all controls update state as expected.
### [Issue #61]: Shared GUI Image Caches & File Discovery
* **Branch / Commit:** `refactor/issue-61-consolidate-caches-and-operations`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Gui` (`SharedImageResources`), `InkTag.Core` (`AgentOperations`), `InkTag.Cli`, `InkTag.Mcp`
* **Environment / OS:** macOS / Linux / Windows
* **Goal:** Verify cover thumbnails load cleanly across Scraper Match, Series Wizard, and Bulk Scrape Queue using the shared cache, and `rename` skips macOS `._*` files.

#### Manual Test Steps:
- [ ] **Step 1 (Verify GUI Cover & Thumbnail Caching):**
  1. Open Scraper Match, Series Search Wizard, and Bulk Scrape Queue on a folder of comics.
  2. Verify local covers and remote thumbnails display cleanly and quickly on repeat opens.

* **Expected Result:** No missing covers/thumbnails and no unbounded hash cache growth.
### [Issue #28]: Bulk Edit Tab Rule Add, Clear, & Apply Controls
* **Branch / Commit:** `fix/issue-28-bulk-edit-apply-rules`
* **Date Added:** 2026-11-26
* **Target Subsystems:** `InkTag.Gui` (`MainWindow.axaml`, `MainWindowViewModel.cs`)
* **Environment / OS:** Windows / macOS / Linux
* **Goal:** Verify users can add, clear, and apply `Bulk Edit` rules across selected or visible comic rows for any `ComicInfo` field.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Bulk Edit Rule Application):**
  1. Load a folder of comics in InkTag GUI and select 2 or more rows.
  2. Switch to the **Bulk Edit** tab, select a field (e.g. `Publisher` or `Imprint`), choose `Set`, and enter a value.
  3. Click **+ Add Rule** to add a second rule (e.g. `Year` -> `Set` -> `2024`).
  4. Click **Apply Rules**.
  5. Verify the selected rows update immediately in the grid and are marked `MODIFIED`.

* **Expected Result:** All configured rules apply to the selected rows (or all visible rows if none are selected).
* **Tester Notes:**

### [Issue #48]: Linux Context Menu Overlay and Blur Box Verification
* **Branch / Commit:** `fix/issue-48-linux-contextmenu-blur-box`
* **Date Added:** 2026-11-22
* **Target Subsystems:** `InkTag.Gui` (`Program.cs`, `App.axaml`, `MainWindow.axaml`, `BulkScrapeQueueWindow.axaml`)
* **Environment / OS:** Linux (X11 / KDE Plasma / XFCE / GNOME) & Cross-platform (macOS, Windows)
* **Goal:** Verify that right-clicking in the DataGrid table opens the context menu cleanly without any oversized dark blurred background box or compositor window shadow artifacts.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Context Menu on Linux):**
  1. Launch InkTag GUI on Linux (`dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj`).
  2. Open a folder containing comics so that the Grid populates.
  3. Right-click on any comic row in the DataGrid to open the context menu.
  4. Verify that the context menu appears cleanly directly beneath/at the cursor:
     - The menu items (Auto-Tag, Series Wizard, Bulk Auto-Tag, etc.) are visible and styled properly.
     - There is NO oversized dark blurred box extending behind or around the context menu.
     - No extraneous window-manager drop-shadow rectangles appear.
- [ ] **Step 2 (Verify Context Menu in Bulk Scrape Queue):**
  1. Open the Bulk Auto-Tag Queue window (`BulkScrapeQueueWindow`).
  2. Right-click on an item in the queue table.
  3. Verify that the context menu (Include, Exclude, Tweak Match, etc.) renders cleanly without background blur boxes or clipping.
- [ ] **Step 3 (Verify Non-Linux Regression Testing):**
  1. Run the application on Windows or macOS.
  2. Verify that context menus and flyout popups continue to open and behave normally.

* **Expected Result:** Context menus and popups render sharply without large blurred box artifacts or compositor shadow glitches on Linux.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #47]: Cover Hover Preview Sizing and Show Delay Verification
* **Branch / Commit:** `fix/issue-47-hover-cover-preview`
* **Date Added:** 2026-11-22
* **Target Subsystems:** `InkTag.Gui` (`BulkScrapeQueueWindow.axaml`, `BulkScrapeItemViewModel.cs`, `ScraperMatchWindow.axaml`, `SeriesSearchWizardWindow.axaml`), `InkTag.Core` (`BulkScrapeQueueService.cs`, `PerceptualHashService.cs`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows GUI)
* **Goal:** Verify that hovering over covers in the Bulk Auto-Tag Queue and scraper match windows shows a compact, non-disruptive preview tooltip with the artwork loaded, and that mouse movement over the table does not immediately fire intrusive popovers.

#### Manual Test Steps:
- [ ] **Step 1 (Verify ToolTip ShowDelay Behavior):**
  1. Launch InkTag GUI (`dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj`).
  2. Open a folder with several comic files and launch the Bulk Auto-Tag Queue (Ctrl+B or from the Overview Quick Actions).
  3. Rapidly glide the mouse cursor across the queue table across various columns (Status, Filename, ComicVine Match, Confidence, Covers).
  4. Verify that tooltips DO NOT pop up immediately during mouse transit (400ms delay prevents intrusive popovers).
- [ ] **Step 2 (Verify Compact Local and Remote Cover Tooltips):**
  1. Hover over the `Local Cover` thumbnail column for an item and hold the cursor steady for ~400ms.
  2. Verify the preview tooltip appears:
     - The cover artwork is visible (not blank or "No Cover Extracted" when a valid cover exists).
     - The tooltip image is compactly sized (height ~180px, width ~140px, container max ~180px) and does not dominate or occlude the majority of the window.
     - Filename and image dimensions/format are neatly formatted underneath the cover image.
  3. Once scraper results return, hover over the `Remote Cover` thumbnail:
     - Verify the remote cover tooltip is similarly compact (~180px height).
- [ ] **Step 3 (Verify Scraper Match & Series Search Wizard Hover Previews):**
  1. Open manual Scraper Match Window or Series Search Wizard Window.
  2. Hover over candidate cover images and verify the popover preview is cleanly scaled (~200px max height) with a 400ms delay.

* **Expected Result:** Cover hover tooltips appear smoothly without accidental triggering during cursor movement, load artwork reliably, and maintain a compact footprint that preserves visibility of the queue rows.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #38]: Library Health Dashboard & Navigation Rail Verification
* **Branch / Commit:** `feat/issue-38-library-health-dashboard`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Gui` (`MainWindow.axaml`, `MainWindowViewModel.cs`, `NavRailGroupViewModel.cs`, `ComicItemViewModel.cs`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows GUI)
* **Goal:** Verify that the new Health Dashboard provides high-level diagnostics (tagged %, untagged, errors, last batch job, quick actions) and that the Library Navigation Rail enables one-click filtering by smart lists, series, and publishers while preserving the full 35-column spreadsheet editor.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Empty State & Tab Navigation):**
  1. Launch InkTag GUI (`dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj`).
  2. Verify the application launches into the "📊 Overview" (Dashboard) tab showing the welcome card and an "Open Comic Folder..." button.
  3. Click "📑 Grid" in the top tabbar: verify it switches to the spreadsheet DataGrid with the Library Rail on the left and Inspector on the right.
  4. Click "📊 Overview": verify it switches back cleanly.
- [ ] **Step 2 (Verify Health Metric Tiles & Needs Attention):**
  1. Open a folder containing comic files (some tagged, some untagged, some modified, or with errors).
  2. Verify the 4 metric stat tiles display: Tagged (with percentage and progress bar), Untagged, Modified, and Read Errors.
  3. Verify the "Needs Attention" list shows files needing tagging or attention with appropriate status badges (`UNTAGGED`, `ERROR`, `MODIFIED`).
  4. Click the "Inspect →" button on any item in "Needs Attention": verify it switches to the Grid with that comic selected and the Inspector panel open.
  5. Click any stat tile (e.g. "Untagged"): verify it switches to the Grid with the filter set to Untagged.
- [ ] **Step 3 (Verify Library Rail & Browse Hierarchy):**
  1. In the Grid view, inspect the left rail (~220px).
  2. Click "Untagged" in the smart list: verify the grid filters to untagged comics.
  3. In the "Browse" section, switch between "Series" and "Publisher" tabs.
  4. Click a series (e.g. "Spawn"): verify the grid filters to that series and a breadcrumb banner appears above the grid (`Filter: Series: Spawn [✕ Clear]`).
  5. Click `[✕ Clear]`: verify the filter resets and all comics are shown again.
  6. Click the "Library" toggle button in the toolbar (or View -> Library): verify the rail collapses, and clicking again restores it.
- [ ] **Step 4 (Verify Quick Actions & Batch Rollback on Dashboard):**
  1. On the Overview tab, verify Quick Action buttons: Bulk Auto-Tag, Bulk Rename, and Sync to Komga.
  2. Verify the "Last Batch Job" card displays recent batch information (or "No recent batch jobs recorded" if empty) and provides a "Roll Back Batch" button.

* **Expected Result:** High-level library health diagnostics, fast one-click navigation by publisher/series, and seamless view toggling without spreadsheet regressions.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #21]: Atomic Batch Rollback & Redo Points Verification
* **Branch / Commit:** `feat/issue-21-atomic-batch-rollback`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (`MetadataBackupService.cs`, `ArchiveSwapService.cs`, `ComicArchiveHandler.cs`), `InkTag.Mcp` (`ComicTools.cs`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows)
* **Goal:** Verify that rolling back a multi-file batch job is truly atomic (staged swaps, pre-flight abort on error, zero partial rollbacks), supports automatic redo point creation, and self-heals interrupted operations via the recovery journal.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Batch Rollback & Redo Point via MCP or CLI):**
  1. Have 2 or 3 test CBZ files tagged in a single batch (e.g. batch ID `batch_manual_test_01`).
  2. Call `RestoreBatchJob("batch_manual_test_01")` via MCP or test code.
  3. Verify that all archives are restored to their pre-batch state and `redoBatchJobId` is returned in the response (e.g. `redo_batch_manual_test_01_<guid>`).
  4. Call `RestoreBatchJob(redoBatchJobId)` using the returned redo ID.
  5. Verify that all archives are reverted back to their edited state.
- [ ] **Step 2 (Verify Pre-Flight Abort Leaves Files Untouched):**
  1. Edit 2 CBZ files under a batch ID `batch_abort_test_02`.
  2. Intentionally delete or rename one of the files from disk.
  3. Call `RestoreBatchJob("batch_abort_test_02")`.
  4. Verify that the operation reports failure (`Failed > 0, Restored == 0`) and the surviving CBZ file remains completely untouched.
- [ ] **Step 3 (Verify Crash Recovery Journal Cleanup):**
  1. Check the InkTag backup directory (`~/.local/share/InkTag/backups/`).
  2. Verify no temporary staging folders (`staging_*`) or `.journal.json` files linger after a normal batch rollback.

* **Expected Result:** Multi-file rollbacks execute all-or-nothing, provide an instant redo option, and cleanly maintain filesystem state without leaving orphan files.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #29]: Nested Directory Preservation & Safe Repackaging Verification
* **Branch / Commit:** `fix/issue-29-archive-repack-structure`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (`ArchiveSwapService.cs`, `ComicArchiveHandler.cs`, `ArchiveSecurity.cs`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows)
* **Goal:** Verify that modifying metadata or removing pages from a CBZ archive containing nested subdirectories (e.g. `Chapter 1/01.jpg`) preserves directory structure without flattening files to root or losing pages.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Metadata Edit Preserves Folders):**
  1. Create a test CBZ containing subdirectories (e.g. `Chapter 1/01.jpg`, `Chapter 2/01.jpg`).
  2. Run metadata edit via CLI:
     ```bash
     dotnet run --project src/InkTag.Cli/InkTag.Cli.csproj -- read test_nested.cbz --set-title="Preserved Folders"
     ```
  3. Inspect the contents of `test_nested.cbz` using an archive utility or `unzip -l test_nested.cbz`.
  4. Verify that `Chapter 1/01.jpg` and `Chapter 2/01.jpg` remain in their respective subdirectories and are not flattened to root.
- [ ] **Step 2 (Verify Page Removal in Foldered Archive):**
  1. Run page removal on the foldered archive via CLI:
     ```bash
     dotnet run --project src/InkTag.Cli/InkTag.Cli.csproj -- remove-page test_nested.cbz 0
     ```
  2. Inspect the archive with `unzip -l test_nested.cbz`.
  3. Verify that only page 0 (`Chapter 1/01.jpg`) was removed, and remaining pages in `Chapter 2/` remain intact in their subdirectories.

* **Expected Result:** Nested directory structures are preserved throughout extraction and repacking cycles, and page removal accurately removes targeted pages across subdirectories.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #20]: Append-Oriented Backup Journal Verification
* **Branch / Commit:** `perf/issue-20-backup-manifest-journal`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (`MetadataBackupService.cs`), `InkTag.Mcp` (`ComicTools.cs`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows)
* **Goal:** Verify that modifying comic archives appends lightweight records to `backups_journal.jsonl` without constantly rewriting `backups_manifest.json`, and that querying or restoring backups seamlessly reconciles the journal.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Journal Creation on Archive Edit):**
  1. Locate the InkTag backups directory:
     - macOS/Linux: `~/.local/share/InkTag/backups/`
     - Windows: `%LOCALAPPDATA%\InkTag\backups\`
  2. Perform an edit or tag on a comic archive (via CLI `inntag read` or GUI save).
  3. Verify `backups_journal.jsonl` exists in the backups directory and contains a single-line JSON record for the touched comic.
- [ ] **Step 2 (Verify Manifest Compaction on Query):**
  1. List backups using MCP `list_comic_backups` or execute `MetadataBackupService.ListBackups`.
  2. Verify that `backups_journal.jsonl` is removed and its record has been compacted into `backups_manifest.json`.
  3. Verify the newly edited comic backup entry appears at the top of the list with full provenance metadata.

* **Expected Result:** Backup edits append to `backups_journal.jsonl` with zero write amplification, and read queries reconcile the journal into `backups_manifest.json`.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #22]: CLI System.CommandLine Migration Verification
* **Branch / Commit:** `refactor/issue-22-system-commandline`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Cli` (`CliApp.cs`, `Program.cs`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows)
* **Goal:** Verify that CLI commands support both `--option value` and standard `--option=value` syntax, while returning identical JSON payloads with `--json`.

#### Manual Test Steps:
- [ ] **Step 1 (Verify `--opt=value` parsing):**
  1. Open terminal and run:
     ```bash
     dotnet run --project src/InkTag.Cli/InkTag.Cli.csproj -- scan . --missing="Writer,Series" --json
     ```
  2. Verify output is clean, formatted JSON with `"success": true` and `"directory": "."`.
- [ ] **Step 2 (Verify Legacy Direct Path Invocation):**
  1. Create or point to a test comic file (e.g. `test.cbz`).
  2. Run direct path without `read`:
     ```bash
     dotnet run --project src/InkTag.Cli/InkTag.Cli.csproj -- test.cbz --json
     ```
  3. Verify output returns valid ComicInfo JSON metadata payload without parsing errors.

* **Expected Result:** Both `--option value` and `--option=value` work seamlessly, and JSON outputs match machine-readable contracts.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #33]: Bulk Scrape Memory Optimization & Cover Discard Verification
* **Branch / Commit:** `perf/issue-33-bulk-scrape-release-cover-bytes`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (`BulkScrapeQueueService.cs`), `InkTag.Gui` (`BulkScrapeItemViewModel.cs`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows)
* **Goal:** Verify that running a bulk scrape releases heavy in-memory cover byte buffers while retaining visual similarity tooltips and thumbnail displays in the GUI.

#### Manual Test Steps:
- [ ] **Step 1 (Bulk Scrape GUI Run):**
  1. Launch InkTag GUI (`dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj`).
  2. Load a folder containing multiple comic archives (.cbz).
  3. Start a Bulk Scrape operation.
  4. Observe the queue items during and after scraping:
     - Verify thumbnail images still render properly for scraped items.
     - Hover over visual match badges (percentage pills) and confirm tooltip text displays expected visual match percentage (not "No Local Cover").
     - Confirm memory usage remains stable and does not climb uncontrollably when queueing 50+ items.

* **Expected Result:** Cover byte buffers are discarded post-hashing to conserve memory, while UI thumbnails and visual match indicators display correctly.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #31]: Atomic State Persistence Verification
* **Branch / Commit:** `fix/issue-31-atomic-file-persistence`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (`AtomicFile.cs`, `AppSettings.cs`, `MetadataBackupService.cs`, `ScraperCacheService.cs`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows)
* **Goal:** Verify that modifying settings or performing metadata edits writes state via atomic temporary files without leaving leftover `.tmp-*` artifacts, and that corrupted JSON files log warnings instead of silently failing.

#### Manual Test Steps:
- [ ] **Step 1 (Verify Clean Atomic Write):**
  1. Launch InkTag GUI (`dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj`).
  2. Open **Settings**, toggle a setting (e.g. Theme or Debug logging), and click **Save**.
  3. Inspect `~/.config/InkTag/` (or OS config directory):
     - Confirm `settings.json` is updated with valid JSON.
     - Confirm no leftover `.tmp-*` files exist in the directory.
- [ ] **Step 2 (Verify Corrupt JSON Warning):**
  1. Open terminal and write corrupt content to `settings.json`:
     ```bash
     echo "NOT_JSON_DATA" > ~/.config/InkTag/settings.json
     ```
  2. Launch InkTag GUI or CLI.
  3. Inspect logs (`~/.local/share/InkTag/logs/InkTag.log`):
     - Confirm a warning line is present: `[WARN] Failed to read settings from '...'`.
     - Confirm application initializes default settings cleanly without crashing.

* **Expected Result:** Settings and manifests save atomically without temp remnants, and corrupt configurations trigger explicit diagnostic warnings.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #30]: Page-Strip Provenance & Non-Clobbering Backup Verification
* **Branch / Commit:** `fix/issue-30-page-strip-backup-provenance`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (`ComicArchiveHandler.cs`, `MetadataBackupService.cs`, Page Stripping)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows)
* **Goal:** Verify that stripping pages from an archive creates a listable backup entry in `backups_manifest.json` and does not delete or overwrite pre-existing `.bak` files on disk.

#### Manual Test Steps:
- [ ] **Step 1 (Setup Pre-Existing Backup):**
  1. Have or create a multi-page test CBZ (e.g. `test_comic.cbz`).
  2. Create a dummy file `test_comic.cbz.bak` with known text (e.g. `Precious user backup`).
- [ ] **Step 2 (Execute Page Stripping):**
  1. Strip page index 0 using the CLI or MCP tool:
     ```bash
     dotnet run --project src/InkTag.Cli/InkTag.Cli.csproj -- strip-intro test_comic.cbz --page 0
     ```
  2. Confirm command completes successfully.
- [ ] **Step 3 (Verify Non-Clobbering and Backup Entry):**
  1. Inspect `test_comic.cbz.bak`:
     Verify file exists and its content is still `Precious user backup` (not overwritten or deleted).
  2. Run list backups tool or inspect `~/.local/share/InkTag/backups/backups_manifest.json` (or OS equivalent):
     Verify an entry exists for `test_comic.cbz` with `OperationType: "RemoveArchivePages"` and change reason describing removed page.

* **Expected Result:** Page removal succeeds, user `.bak` file remains untouched, and metadata backup snapshot is recorded.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #37]: Warn on Unencrypted HTTP Komga Server URLs
* **Branch / Commit:** `fix/issue-37-komga-plaintext-http-warning`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (`KomgaClient.cs`, `CleanServerUrl`, `AppLogger`)
* **Environment / OS:** Cross-platform (macOS, Linux, Windows)
* **Goal:** Verify that entering a remote HTTP Komga URL logs a security warning advising the user to use HTTPS, while localhost/loopback connections do not trigger spurious warnings.

#### Manual Test Steps:
- [ ] **Step 1 (Test Remote HTTP Warning):**
  1. Open InkTag GUI (`dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj`) or use the CLI / MCP server.
  2. Open **Settings** and set Komga Server URL to `remote.komga.example:25600` or `http://remote.komga.example:25600`.
  3. Enter an API key and click **Test Connection** (or save).
  4. Inspect the application log (`~/.local/share/InkTag/logs/InkTag.log` on Linux/macOS or via Help $\rightarrow$ Open Logs):
     Verify the log contains:
     `[WARN] [Komga] Inferred unencrypted 'http://' scheme for remote host 'remote.komga.example'` (or `Using unencrypted HTTP...`).
- [ ] **Step 2 (Verify No Warning for Localhost):**
  1. Change Komga Server URL to `http://localhost:25600` or `http://127.0.0.1:25600`.
  2. Test connection or save.
  3. Verify that no plaintext warning is emitted in the log.

* **Expected Result:** Plaintext HTTP warnings are emitted only for non-loopback endpoints to prevent credential leakage.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #32]: Restrict Filesystem Permissions on settings.json (Unix 0600 / 0700)
* **Branch / Commit:** `fix/issue-32-settings-file-permissions`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (`AppSettingsService.cs`, Settings persistence)
* **Environment / OS:** macOS or Linux (Unix permissions)
* **Goal:** Verify that `~/.config/InkTag/settings.json` is saved with `0600` (`-rw-------`) and its directory with `0700` (`drwx------`) to prevent unauthorized local user access to ComicVine and Komga credentials.

#### Manual Test Steps:
- [ ] **Step 1 (Trigger Settings Save):**
  1. Launch InkTag GUI (`dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj`).
  2. Open `Settings` (from menu or toolbar).
  3. Enter or change a setting (e.g. enter dummy ComicVine API key or toggle Theme), then click **Save**.
- [ ] **Step 2 (Inspect Terminal Permissions):**
  1. In terminal, inspect the permissions:
     ```bash
     ls -la ~/.config/InkTag/settings.json
     ls -ld ~/.config/InkTag
     ```
  2. Verify `settings.json` has `-rw-------` permissions (mode `0600`).
  3. Verify `~/.config/InkTag` directory has `drwx------` permissions (mode `0700`).

* **Expected Result:** The configuration directory and file are restricted so that only the current user account has read/write permissions.
* **Tester Notes:**
  <!-- Record manual test observations here -->

---

### [Issue #35]: Windows Reserved Filenames & Trailing Dots Sanitization
* **Branch / Commit:** `fix/issue-35-windows-reserved-filenames` / `6fcaeb3`
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Core` (Renaming Engine) & `InkTag.Gui` (Batch Renamer Preview)
* **Environment / OS:** Windows 10/11 or macOS/Linux interacting with SMB network shares
* **Goal:** Verify that archives renamed with Windows reserved device names (`CON`, `PRN`, `AUX`, `NUL`, etc.) or trailing periods/spaces are safely sanitized and do not trigger OS filesystem errors or access denied crashes.

#### Manual Test Steps:
- [ ] **Step 1 (GUI Batch Renamer Preview):**
  1. Launch InkTag GUI (`dotnet run --project src/InkTag.Gui/InkTag.Gui.csproj`).
  2. Open a test folder with 1 or 2 sample `.cbz` files.
  3. Select a comic and edit its metadata:
     - Set `Series` to `"CON"`
     - Set `Title` to `"Special Edition."` (with trailing dot)
  4. Open the Rename Preview modal (`Tools` $\rightarrow$ `Batch Rename Files...`).
  5. Apply template `{Series}`:
     - Verify proposed filename is `_CON.cbz` (not `CON.cbz`).
  6. Apply template `{Series} - {Title}`:
     - Verify proposed filename is `_CON - Special Edition.cbz` (no double dot before `.cbz`).
- [ ] **Step 2 (Physical Rename on Disk):**
  1. Click **Apply Rename** in the preview dialog.
  2. Verify the file on disk successfully renames to `_CON - Special Edition.cbz`.
  3. Verify no exception dialog or crash occurs.
- [ ] **Step 3 (SMB Share Sanity Check - if available):**
  1. Repeat on a folder located on an SMB/CIFS network share.
  2. Confirm network filesystem accepts the renamed archive without I/O errors.

* **Expected Result:** Filenames are safely escaped with `_` prefix for reserved names and trailing periods are trimmed cleanly.
* **Tester Notes:** 
  <!-- Record manual test results or anomalies here -->

---

### [Issue #28]: Windows GUI Bulk Edit Verification on SMB Shares
* **Tracking Issue:** [#28](https://github.com/aurora7795/InkTag/issues/28)
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Gui` (`BulkEditViewModel`, `DataGrid`, `MainWindow`)
* **Environment / OS:** Windows 11 loaded via SMB network share
* **Goal:** Reproduce and verify reported issue #28 where applying values from the Bulk Edit menu does not set values in the GUI for SMB loaded folders.

#### Manual Test Steps:
- [ ] **Step 1 (Load via Network Mount):**
  1. On Windows 11, mount or browse to an SMB share containing `.cbz` / `.cbr` archives.
  2. Click **Open Folder** and select the network folder.
  3. Verify all files populate in the main DataGrid.
- [ ] **Step 2 (Multi-Select & Bulk Edit Sidebar):**
  1. Highlight 3-5 rows in the DataGrid.
  2. Switch to the right-hand inspector tab **Bulk Tools**.
  3. Check the checkbox for **Publisher** and enter `"Image Comics"`.
  4. Check the checkbox for **Genre** and enter `"Sci-Fi"`.
  5. Click **Apply to Selected**.
  6. Observe whether the DataGrid cells update immediately and row styling shows unsaved (`IsDirty`) state.
- [ ] **Step 3 (Save Batch):**
  1. Click **Save All** in the toolbar.
  2. Confirm progress bar advances and archives on SMB share are repacked without permissions failure.

* **Expected Result:** Bulk Edit applies checked fields to all selected items, reflecting in the grid and persisting to disk.
* **Tester Notes:**
  <!-- Record findings here to diagnose #28 -->

---

### [Issue #16]: Velopack In-Place Auto-Updater Check
* **Tracking Issue:** [#16](https://github.com/aurora7795/InkTag/issues/16)
* **Date Added:** 2026-11-19
* **Target Subsystems:** `InkTag.Gui` (`UpdateService.cs`, Velopack integration)
* **Environment / OS:** macOS (.app bundle) or Linux (AppImage)
* **Goal:** Verify behavior when checking for updates and clicking "Install & Restart".

#### Manual Test Steps:
- [ ] **Step 1 (Check for Updates):**
  1. Run the application from an installed bundle (or packaging build).
  2. Click `Help` $\rightarrow$ `Check for Updates...` (or use menu item).
  3. Observe whether an update dialog appears with release notes.
- [ ] **Step 2 (Action on Update):**
  1. If an update is detected, click **Install & Restart Update**.
  2. Note whether Velopack downloads and restarts in-place, or falls back to opening the GitHub release URL in the web browser.

* **Expected Result:** When installed mode is detected, Velopack applies update in-place; otherwise falls back gracefully to browser.
* **Tester Notes:**
  <!-- Record updater behavior here -->

### [Issue #70]: Running Batch Rollback Protected From Other Processes
* **Branch / Commit:** `claude/project-thread-hfufng`
* **Date Added:** 2026-12-25
* **Target Subsystems:** `InkTag.Core` (`MetadataBackupService`), `InkTag.Cli`, `InkTag.Gui`
* **Environment / OS:** Windows / macOS / Linux, using copies of comics
* **Goal:** Verify that starting a second InkTag process during a batch rollback leaves the rollback alone, and that crash recovery still works.

#### Manual Test Steps:
- [ ] **Step 1 (Live rollback):** Tag a few hundred copied comics as one batch, then start `restore_batch_job` (or the GUI rollback) on it. While it runs, start the CLI or GUI a few times. Expected: the rollback finishes with every comic restored, and the extra processes start normally.
- [ ] **Step 2 (Concurrent rollback):** While a rollback is running, run a second rollback of the same batch from another process. Expected: it reports "Another InkTag process is currently rolling back or recovering a batch" and changes nothing.
- [ ] **Step 3 (Crash recovery):** Start a rollback of a large batch and kill the process mid-run. Start InkTag again. Expected: the comics are put back to a consistent state and no `*.orig.bak.*` or `batch_rollback_*.journal.json` files remain.
* **Tester Notes:**
  <!-- Record observations here -->

---

## ✅ Completed Verifications

*(No completed manual testing entries yet — move items here as they are verified at the keyboard.)*

---

## 📝 Entry Template for New Issues

When adding a new activity, copy and paste this markdown block under **Pending Manual Verification**:

```markdown
### [Issue #<number>]: <Short Descriptive Title>
* **Branch / Commit:** `<branch-name>` / `<commit-hash>`
* **Date Added:** YYYY-MM-DD
* **Target Subsystems:** `InkTag.Gui` / `InkTag.Cli` / `InkTag.Mcp` / `InkTag.Core`
* **Environment / OS:** Windows / macOS / Linux / SMB
* **Goal:** <One-sentence summary of what this test verifies>

#### Manual Test Steps:
- [ ] **Step 1:** ...
- [ ] **Step 2:** ...
- [ ] **Step 3:** ...

* **Expected Result:** <What should happen when working properly>
* **Tester Notes:** <Observations, logs, or findings>
```
