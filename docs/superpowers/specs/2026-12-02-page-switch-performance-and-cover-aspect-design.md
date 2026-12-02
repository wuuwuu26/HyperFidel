# Page-switch performance and immersive cover aspect design (2026-12-02)

## Status

Awaiting owner approval. No product code has been changed yet.

Revised after an independent builder review: the Dashboard staging change is
now measurement-first; the attach coalescing gate was removed because it would
break scroll-position restoration; the playlist-name cache is grounded in a
concrete structure.

## Intent and why

The owner reported that switching pages feels laggy and asked whether a Rust
rewrite would help. Recon of the running app's own diagnostics showed the cost
is UI-tree traversal and data-section construction on the Avalonia UI thread,
not CPU-bound computation. A full Rust rewrite (74k lines, 260 C# files,
24 AXAML views, a custom WASAPI/ASIO/ALSA/DSD audio stack, seven-language
localization) is months of work and does not address these hot spots. The owner
chose to keep C#/Avalonia and fix the measured causes.

A second, independent request: on the immersive lyrics page the cover is
cropped to a square; the owner wants it shown at its original aspect ratio.

## Goals

- Cut the repeated full visual-tree walks that run on every page switch.
- Spread Dashboard's four section control-tree builds across frames so a
  switch does not block the UI thread in one 245 ms chunk.
- Move synchronous SQLite and thumbnail decode work off the UI thread.
- Show the immersive cover at its original aspect ratio without changing the
  approved minimal-immersive look (borderless, soft shadow, rounded corners).
- Keep all playback, queue, navigation ownership, and localization behavior
  unchanged; add no visible strings and no new assets.

## Non-goals

- No Rust migration, no language or GUI-framework change.
- No change to audio backends, PCM volume rules, or DSD/DoP behavior.
- No change to the blurred `LyricsBackgroundImage` backdrop or gradient veil.
- No new network code; the player stays local-only and offline.

## Constraints

- Keep compiled bindings and all `x:DataType` directives.
- Preserve `NavigationLoadOwnership`, `ContentLoadingLease`, top-level load
  tokens, dashboard build version/generation, and Back ownership guards.
- Dashboard already yields once to `DispatcherPriority.Background` before
  source admission and publishes its four sections independently; the fix must
  extend that pattern, not replace or duplicate it.
- Do not block the UI thread with DB access, FFmpeg, or large cache I/O.
- XML documentation in English for any affected public/internal members.
- Markdown lines at or below 80 characters.

## Evidence (owner's machine, 2026-12-02)

| Switch | Time | Dominant cause |
| --- | --- | --- |
| Playlist:2 (first open) | 279 ms | first DataGrid layout + visual-tree build |
| Dashboard | 245 ms | 4 SQLite phases; `dashboard-performance.log` 231 ms total |
| GenreCloud | 158 ms | three full visual-tree walks in ~160 ms |
| Tracks (warm) | 23 ms | plain bind path — already fast |

`Tracks` proves the binding path itself is fast once the grid is laid out.

## Approaches considered

1. **Full Rust rewrite** — rejected: months of work, would require replacing
   the audio stack, UI, and seven-language resources, and would not address
   Avalonia-tree or SQLite-phase costs.
2. **A — visual-tree hot spots only** — cache the scrollbar/row lookups and
   suppress repeated walks. Low risk, concentrated change, but leaves the
   Dashboard and sync-IO costs.
3. **B — Dashboard staged rendering only** — yield between section builds.
   Medium risk, clashes with the existing independent-publish model if done
   naively, and leaves the tree-walk and sync-IO costs.
4. **C — all three (chosen by owner, revised after review)** — A + a
   measurement-first Dashboard step + move the UI-thread SQLite playlist-name
   lookup and 96 px thumbnail decode off-thread. A builder review showed the
   original Dashboard staging premise was false (the 231 ms is off-thread
   wall-clock, not a UI-thread block), so that step now instruments the single
   synchronous build site first and adds staging only if a real UI-thread
   block is measured.

## Design

### 1. Cover aspect ratio (`HyperFidel/MainWindow.axaml`)

In `LyricsView` column 0 (around lines 2680-2691), keep the outer shadow
`Border` and the inner 264x264 rounded, `ClipToBounds` `Border`. Change only
`LyricsCoverImage.Stretch` from `UniformToFill` to `Uniform`. The source bitmap
(`LyricsBackgroundImage.Source`) already preserves aspect ratio through
`Bitmap.DecodeToWidth`, and `ArtworkCache.TryWriteThumbnail` scales by the
longest edge, so no cache or provider change is needed. Square covers look
unchanged; non-square covers are letterboxed inside the frame on the existing
placeholder brush. No layout shift: the frame stays 264x264.

### 2. Visual-tree walks (`MainWindow.AlphabetIndex.cs`, `MainWindow.Helpers.cs`)

`AttachContentDataGridVerticalScrollBar` currently calls `GetVisualDescendants`
on the whole DataGrid, then `UpdateContentDataGridPageSize` recursively walks
all `DataGridRow`s, then `UpdateActiveAlphabetButton` walks them again with
`TranslatePoint`. It fires from window-open, every sidebar click (navigation
capture), restore, and queue.

- Cache the found `ScrollBar` in `_contentDataGridVerticalScrollBar`. If the
  cached reference is still connected (`IsAttachedToVisualTree`) and its
  orientation/name match, reuse it and skip `GetVisualDescendants`.
- Derive row height from the cached `_contentDataGridAverageRowHeight` (already
  updated from a single realized row) instead of a recursive `FindVisualChildren`
  walk; keep the recursive walk only as a one-time fallback when no cached
  height exists.
- `GetTopVisibleAlphabetRow` already has a fast path using scrollbar value /
  cached row height for DataGrids; make that path the default and remove the
  per-row `TranslatePoint` loop for the DataGrid case. Keep the visual loop for
  artwork ListBoxes, which have no scrollbar/row-height fast path.
- Do **not** coalesce/defer `AttachContentDataGridVerticalScrollBar` itself:
  three of its four callers (`Navigation.cs:238`, `Queue.cs:451`,
  `Navigation.cs:808`) synchronously read the returned `ScrollBar.Value` in the
  same callback, so deferring the walk would break Back/sidebar/queue scroll
  restoration. Make `Attach…` return the `ScrollBar` synchronously (reusing the
  cache), and let only the cached-reuse fast path eliminate the redundant walk.

### 3. Dashboard — measurement first (`MainWindow.Dashboard.cs`,
`MainWindow.Dashboard.Refresh.cs`)

The builder review showed the 231 ms in `DashboardBuildMetrics` is wall-clock
from start to settle, dominated by four off-thread SQLite phases
(`Dashboard.cs:258-280`); the UI thread is already responsive. Naively adding
a `Background` yield after each independent `PublishDashboardSection` would
not serialize the publications and would race with `RefreshSummaryAsync`,
which publishes both section 0 and section 3 (`Dashboard.cs:316-318`).

Step 1 — instrument the single synchronous build site,
`PublishDashboardSection` (`Dashboard.Refresh.cs:51-72`). Time only the
`build()` invocation (line 66) per section index and append a bounded,
sanitized summary to a dashboard diagnostics log (section index + elapsed ms;
no media names, paths, URLs, or credentials). This reuses the existing
`DashboardPerformanceLog` conventions and stays off any network path.

Step 2 — run the app and read the new per-section timings. Only if a single
section build is measured to block the UI thread for a significant slice
(e.g. tens of ms) add staging. If so, introduce a shared sequential publish
queue with a `Background` yield **between** sections (never inside one
build), routing all `PublishDashboardSection` callers — including both
section 0 and section 3 from `RefreshSummaryAsync` — through it so there is a
single owner and no double-publish race. If no significant UI-thread block is
measured, skip staging entirely and close this step with the instrumentation
left in place as a cheap guard.

### 4. Sync SQLite / decode off the UI thread

- `GetPlaylistName` (`MainWindow.Helpers.cs:87-97`) opens SQLite synchronously
  on the UI thread during `LoadTopLevelViewAsync` header setup (call site
  `ContentLoading.cs:134-150`). Add a `Dictionary<long, string>` local
  playlist-name map populated during the sidebar rebuild
  (`MainWindow.Sidebar.cs:84-102`, which already calls `db.GetAllPlaylists()`),
  and look up by the parsed ID. Invalidate it at every local playlist write
  (`MainWindow.Playlists.cs:695, 891, 946`). On a miss, set a transient title
  from the existing `ContentTitleTextBlock` text or the tag (no new visible
  string), schedule a `Task.Run` name read, and publish the result only if the
  captured top-level load token / tag is still current
  (`CanPublish()` equivalent at `ContentLoading.cs:157`). The existing
  `_hyperfidelPlaylistsByTag` is remote-only and is not reused here.
- `EnsureThumbnailHydrated` (`MainWindow.Artwork.cs:392-406`) calls
  `CreateArtworkImage(path, 96)` synchronously when a local thumbnail column
  is visible. Replace with the same queued pattern as `LoadArtworkAsync`:
  mark `ThumbnailLoadQueued`, decode in `Task.Run`, and assign on the dispatcher
  at Background priority only if the row's `ThumbnailPath` still matches.
  Reuse `LoadRemoteThumbnailAsync` for URLs. This removes file open + decode
  from `OnLoadingRow`.

  Note: `EnsureArtworkHydrated` (`Artwork.cs:142-150`) does the same synchronous
  96 px decode from History, startup, Dashboard, AlbumDetail and ArtistInfo
  paths. This change is scoped to `OnLoadingRow` only; converting those other
  callers is out of scope for this doc.

### 5. Verification

- `dotnet build HyperFidel/HyperFidel.csproj` with the local SDK
  (`/home/dwyane/.pip-tmp/opencode/dotnet/dotnet`, version 10.0.404).
- `dotnet test HyperFidel.Tests/HyperFidel.Tests.csproj`; the known pre-existing
  `YearInReviewPdfExporterTests` PDF-size failure is unrelated and stays as-is.
- Re-run the app and compare `ui-diagnostics-latest.log` / Dashboard log
  timings before and after for the same four switches.
- No localization strings change, so no new translations; run the parity script
  only if any label is touched.
- Update `CHANGELOG.md` under Unreleased for the performance and cover fixes.

## What is left to the builder (after approval)

- Invoke the writing-plans skill and produce an implementation plan.
- Implement the four changes, build, test, and measure.
- Keep every ownership guard and compiled binding intact.
