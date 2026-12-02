# Page-switch performance and cover aspect Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use
> superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use
> checkbox (`- [ ]`) syntax for tracking.

**Goal:** Reduce measured page-switch lag on the Avalonia UI thread and show
the immersive cover at its original aspect ratio.

**Architecture:** Keep C#/Avalonia. Five contained edits: (1) cover `Stretch`
XAML change; (2) cache the DataGrid scrollbar and use fast paths instead of
repeated full visual-tree walks, without breaking scroll restoration;
(3) instrument the single Dashboard section build site, staging only if a
real UI-thread block is measured; (4) serve local playlist names from a map
rebuilt in `LoadNavPlaylists`, with an off-thread miss path; (5) move the
`OnLoadingRow` 96 px thumbnail decode to `Task.Run` with a guarded dispatcher
write-back.

**Tech Stack:** .NET 10 / Avalonia 12.1.2 / C#; SDK
`/home/dwyane/.pip-tmp/opencode/dotnet/dotnet` (10.0.404).

**Spec:**
`docs/superpowers/specs/2026-12-02-page-switch-performance-and-cover-aspect-design.md`

## Global Constraints

- Local-only offline player: never add `HttpClient`, sockets, MCP, AI chat,
  or any network I/O.
- Never block the Avalonia UI thread with DB access, FFmpeg, device
  enumeration, or large cache I/O.
- Preserve `NavigationLoadOwnership`, `ContentLoadingLease`, top-level load
  tokens, dashboard build version/generation, and Back ownership guards.
- Keep compiled bindings and every `x:DataType` directive.
- No new visible strings: no localization changes required.
- XML documentation comments in English for any affected public/internal
  member.
- Markdown lines at or below 80 characters; use Prettier + markdownlint on
  `.md` files.

## Review Focus

- **Scroll-position restoration on Back / sidebar click / queue** — three
  `AttachContentDataGridVerticalScrollBar` callers read `.Value` synchronously
  (Navigation.cs:238-239, Queue.cs:451-453, Navigation.cs:808); the cached
  path must still set the field and never defer the walk. Covered by Task 2
  inspection steps.
- **Re-templated scrollbar after `ItemsSource` change** — a stale cached
  `ScrollBar` must be rejected via `IsAttachedToVisualTree`; covered by Task 2.
- **Playlist title correctness on first frame** — a cache miss must not show
  an empty title; covered by Task 4 (existing text/tag as transient title).
- **Playlist rename/create/delete staleness** — the name map must rebuild via
  `LoadNavPlaylists`; covered by Task 4 (all write paths call it).
- **Stale thumbnail assignment on a recycled row** — a decoded image must be
  assigned only if the row's `ThumbnailPath` still matches; covered by Task 5.

---

### Task 1: Immersive cover original aspect ratio

**Files:**
- Modify: `HyperFidel/MainWindow.axaml:2687-2689`
- Test: manual visual verification (build validates XAML/binding).

- [ ] **Step 1: Change the cover stretch mode**

In `LyricsView` column 0, change `LyricsCoverImage` from
`Stretch="UniformToFill"` to `Stretch="Uniform"`. Leave the outer shadow
`Border`, the inner 264x264 `Border` (`Background`, `CornerRadius="14"`,
`ClipToBounds="True"`), the `Source` binding, and the blurred backdrop at
line 2620 untouched. No code-behind references `LyricsCoverImage`.

- [ ] **Step 2: Build to validate XAML**

Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj`
Expected: 0 C# errors, 0 AXAML errors.

- [ ] **Step 3: Commit**

```bash
git add HyperFidel/MainWindow.axaml
git commit -m "fix: show immersive cover at original aspect ratio"
```

---

### Task 2: Cache DataGrid scrollbar and use fast paths

**Files:**
- Modify: `HyperFidel/MainWindow.AlphabetIndex.cs:268-288, 290-306, 308-361`
- Modify: `HyperFidel/MainWindow.xaml.cs` (field already at line 194) — no new
  field needed.
- Test: inspection + existing desktop test suite.

- [ ] **Step 1: Make the cached scrollbar authoritative in `Attach…`**

In `AttachContentDataGridVerticalScrollBar` (`AlphabetIndex.cs:268-288`):
before calling `GetVisualDescendants`, check that
`_contentDataGridVerticalScrollBar` is not null, `IsAttachedToVisualTree`,
and still matches orientation + `Name == "PART_VerticalScrollbar"`. If so,
skip the `GetVisualDescendants` walk and use the cached instance. Keep the
existing behavior of setting the field, logging, and calling
`UpdateContentDataGridPageSize()` and `UpdateActiveAlphabetButton()`. Keep the
method `void` and keep setting `_contentDataGridVerticalScrollBar` — the three
synchronous callers depend on the field, so no deferral or coalescing gate is
added.

- [ ] **Step 2: Derive row height from the cached average**

In `UpdateContentDataGridPageSize` (`AlphabetIndex.cs:290-306`): use
`_contentDataGridAverageRowHeight` when it is finite and > 0 instead of the
recursive `FindVisualChildren<DataGridRow>(ContentDataGrid)` walk. Fall back to
the recursive walk only once when no cached height exists, then cache it.
Preserve the large-change calculation (`ViewportSize - rowHeight`) unchanged.

- [ ] **Step 3: Keep the DataGrid fast path in `GetTopVisibleAlphabetRow`**

In `GetTopVisibleAlphabetRow` (`AlphabetIndex.cs:308-361`), verify the
DataGrid branch (scrollbar value / `_contentDataGridAverageRowHeight`) returns
before the per-row `TranslatePoint` loop (lines 333-358). Make no change to
the ListBox branch. Do not add a coalescing/deferred pass — the callers at
`Navigation.cs:238`, `Queue.cs:451`, `Navigation.cs:808` read `.Value` in the
same callback.

- [ ] **Step 4: Build and run desktop tests**

Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj`
Expected: 0 errors.
Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet test HyperFidel.Tests/HyperFidel.Tests.csproj`
Expected: PASS except the known pre-existing
`YearInReviewPdfExporterTests.TryWrite_WritesAPdfDocument` failure.

- [ ] **Step 5: Commit**

```bash
git add HyperFidel/MainWindow.AlphabetIndex.cs
git commit -m "perf: cache DataGrid scrollbar and avoid repeated tree walks"
```

---

### Task 3: Instrument Dashboard section builds; stage only if justified

**Files:**
- Modify: `HyperFidel/MainWindow.Dashboard.Refresh.cs:47-72`
- Modify: `HyperFidel/MainWindow.Dashboard.cs` (diagnostics log write)
- Test: manual measurement via app diagnostics log.

- [ ] **Step 1: Add per-section build timing**

In `PublishDashboardSection` (`Dashboard.Refresh.cs:51-72`), wrap only the
`build()` invocation (line 66) in a `Stopwatch`. After the build, append a
bounded, sanitized line to the existing dashboard diagnostics facility
(`DashboardPerformanceLog`) containing the section index and elapsed
milliseconds. Include no media names, paths, server URLs, API keys, or other
credentials. Keep the fingerprint guard, staging panel, and assignment
behavior unchanged.

- [ ] **Step 2: Measure before staging**

Run the app, switch to Dashboard, and read the dashboard diagnostics log.
Compare per-section build times. Decision rule: if no single section build
consumes a significant UI-thread slice (tens of ms), STOP — leave the
instrumentation as a cheap guard and do not add staging. If a section does,
proceed to Step 3.

- [ ] **Step 3 (conditional): Serialize section publications**

Introduce one shared sequential publish path used by every
`PublishDashboardSection` caller, including both the section 0 and section 3
publications in `RefreshSummaryAsync` (`Dashboard.cs:316-318`), so there is a
single owner and no double-publish race. Yield at
`DispatcherPriority.Background` only between sections, never inside one
`build()`. Recheck `CanPublish()` after each yield. Keep each section's
fingerprint comparison and failure isolation.

- [ ] **Step 4: Build and commit**

Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj`
Expected: 0 errors.
Commit the instrumentation (and, if Step 3 was justified, the staging) with:

```bash
git add HyperFidel/MainWindow.Dashboard.Refresh.cs HyperFidel/MainWindow.Dashboard.cs
git commit -m "perf: instrument Dashboard section builds"
```

---

### Task 4: Serve local playlist names from a map

**Files:**
- Modify: `HyperFidel/MainWindow.xaml.cs:208` (add field near
  `_hyperfidelPlaylistsByTag`)
- Modify: `HyperFidel/MainWindow.Sidebar.cs:51-102`
  (`LoadNavPlaylists` rebuild)
- Modify: `HyperFidel/MainWindow.Helpers.cs:87-97` (`GetPlaylistName`)
- Modify: `HyperFidel/MainWindow.ContentLoading.cs:134-150` (header arm)
- Test: manual verification + existing desktop tests.

- [ ] **Step 1: Add the local playlist-name map field**

In `MainWindow.xaml.cs`, add
`private readonly Dictionary<long, string> _localPlaylistNames = [];` next to
`_hyperfidelPlaylistsByTag` (line 208). Add a short English XML `<summary>`
comment.

- [ ] **Step 2: Rebuild the map in `LoadNavPlaylists`**

In `LoadNavPlaylists` (`Sidebar.cs:51-102`), clear `_localPlaylistNames` and
populate it from the same `db.GetAllPlaylists()` enumeration (line 84) as
`pl.Id -> pl.Name`. Because every local playlist write path calls
`LoadNavPlaylists` (11 call sites: Playlists.cs:354,668,929,964;
Settings.cs:888; Startup.cs:246; Similarity.cs:398; xaml.cs:476;
Queue.cs:706; TrackFilters.cs:320), the map invalidates automatically. No XML
comment needed for a private method body.

- [ ] **Step 2b: Verify every local write path rebuilds**

Grep confirms all 11 `LoadNavPlaylists()` call sites above. Confirm none of
the local create/rename/delete/import paths in `MainWindow.Playlists.cs`
mutate a playlist name without calling it. If one exists, add the call.

- [ ] **Step 3: Make `GetPlaylistName` read the map**

Rewrite `GetPlaylistName` (`Helpers.cs:87-97`) to parse the id and return
`_localPlaylistNames.TryGetValue(id, out var name) ? name : <transient>`. The
transient fallback must reuse existing text (e.g. the tag or the current
`ContentTitleTextBlock.Text`) — no new visible string. Keep the existing
`"Playlist"` literal fallback behavior from the current code if it is the
established transient title; do not introduce a localized string.

- [ ] **Step 4: Keep the header arm synchronous**

In `ContentLoading.cs:134-150`, leave the `Playlist:` arm calling
`GetPlaylistName(tag)` so the header stays synchronous. Do not add an
unawaitable `Task.Run` here. If an exact name on the first frame is required
and a miss occurs, schedule the off-thread read separately only through the
existing top-level load token / `CanPublish()` (line 157) guard, publishing
the resolved title only if the captured tag is still current. Given the map
is populated at startup before navigation, no async miss path is expected in
normal flow.

- [ ] **Step 5: Build and run desktop tests**

Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj`
Expected: 0 errors.
Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet test HyperFidel.Tests/HyperFidel.Tests.csproj`
Expected: PASS except the known pre-existing PDF failure.

- [ ] **Step 6: Commit**

```bash
git add HyperFidel/MainWindow.xaml.cs HyperFidel/MainWindow.Sidebar.cs HyperFidel/MainWindow.Helpers.cs HyperFidel/MainWindow.ContentLoading.cs
git commit -m "perf: serve local playlist names from an in-memory map"
```

---

### Task 5: Decode OnLoadingRow thumbnails off the UI thread

**Files:**
- Modify: `HyperFidel/MainWindow.Artwork.cs:392-406` and add one helper near
  `LoadArtworkAsync:364-390`.
- Test: existing desktop tests + manual visual check.

- [ ] **Step 1: Add an async local thumbnail loader**

In `MainWindow.Artwork.cs`, add
`private static Task LoadLocalThumbnailAsync(ContentRow row, string path)` that
mirrors `LoadArtworkAsync` (lines 364-390): decode via
`Task.Run(() => CreateArtworkImage(path, 96))`, catch to null, then
`Dispatcher.UIThread.InvokeAsync(..., DispatcherPriority.Background)` and
assign `row.Thumbnail = image` only if
`string.Equals(row.ThumbnailPath, path, StringComparison.OrdinalIgnoreCase)`.
Reset `row.ThumbnailLoadQueued` and set `row.ThumbnailLoadCompleted` on the
dispatcher before the guarded assignment.

- [ ] **Step 2: Queue instead of decode-synchronously in `EnsureThumbnailHydrated`**

In `EnsureThumbnailHydrated` (`Artwork.cs:392-406`), replace the local-path
branch `row.Thumbnail = CreateArtworkImage(row.ThumbnailPath, 96)` (line 405)
with: mark `row.ThumbnailLoadQueued = true` and call
`_ = LoadLocalThumbnailAsync(row, row.ThumbnailPath)`. Keep the remote-URL
branch (lines 396-403) unchanged and keep the null/empty branch (394-395).

- [ ] **Step 3: Build and run desktop tests**

Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj`
Expected: 0 errors.
Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet test HyperFidel.Tests/HyperFidel.Tests.csproj`
Expected: PASS except the known pre-existing PDF failure.

- [ ] **Step 4: Commit**

```bash
git add HyperFidel/MainWindow.Artwork.cs
git commit -m "perf: decode OnLoadingRow thumbnails off the UI thread"
```

---

### Task 6: Documentation and final verification

**Files:**
- Modify: `CHANGELOG.md` (Unreleased section).

- [ ] **Step 1: Update CHANGELOG under Unreleased**

Add concise entries for: page-switch performance (cached scrollbar / fast
paths, playlist-name map, off-thread thumbnails, Dashboard instrumentation),
and the immersive cover original-aspect fix. Follow the existing Markdown
style, lines at or below 80 characters. No localization change is needed.

- [ ] **Step 2: Final build and full verification**

Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj`
Expected: 0 C# errors, 0 AXAML errors.
Run: `/home/dwyane/.pip-tmp/opencode/dotnet/dotnet test HyperFidel.Tests/HyperFidel.Tests.csproj`
Expected: PASS except the known pre-existing
`YearInReviewPdfExporterTests.TryWrite_WritesAPdfDocument` failure.

- [ ] **Step 3: Commit**

```bash
git add CHANGELOG.md
git commit -m "docs: note page-switch performance and cover aspect fixes"
```
