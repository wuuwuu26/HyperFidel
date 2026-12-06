# Dark-theme floating depth design (2026-12-06)

## Status

Awaiting owner approval. No product code has been changed yet.

The owner chose approach C (floating translucent layers) from the comparison
page that showed the current window against three treatments.

## Intent and why

The owner reports that the dark theme no longer feels three-dimensional. The
current window has depth tokens, but they cannot read: the content well, header
and transport are near-black and flush with the window edges, their large black
shadows disappear into the near-black backdrop, and the only separation between
surfaces is a 1-pixel warm line. The eye sees one flat plane with slightly
lighter rectangles on it.

The goal is a window whose layers are legible at a glance: a lit backdrop, a
recessed content well, panels that visibly float above it, and a transport that
reads as a separate object. The look stays the existing warm gold identity, and
nothing about layout, data or playback changes.

## Goals

- Make three levels readable in the dark theme at normal brightness: backdrop,
  floating frame, card.
- Turn the sidebar, the content area and the transport into rounded floating
  panels with soft, wide shadows and no hard full-width bevel lines.
- Make the transport a floating capsule that appears docked above the window
  edge, not glued to it.
- Keep the light theme coherent with the same geometry and its own palette.
- Keep every existing text contrast at or above today's values.
- Add no visible strings, so no localization resources change.
- Keep the change reversible through the existing theme resources.

## Non-goals

- No window transparency, acrylic, Mica or `TransparencyLevelHint`. Avalonia
  cannot guarantee backdrop blur on Linux, and a translucent window would show
  the desktop through a theme that must stay legible.
- No change to navigation, Dashboard sections, playback, audio backends, artwork
  rules, or the immersive lyrics content.
- No new animation or transition; reduced-motion behavior is untouched.
- No redesign of light theme colors beyond what shared geometry requires.
- No network, server, MCP or AI code.

## Anti-goals

- A treatment that makes text sit on a varying backdrop and lose legibility.
- "Glassmorphism" that depends on a blur the platform cannot provide.
- Depth that costs many extra layout passes or large per-frame shadow work.

## Constraints

- `HyperFidel/ThemeManager.cs` owns all theme brushes; `HyperFidel/App.axaml`
  holds the static design-time defaults and must define every new key.
- The window backdrop is painted by the root `Grid` in `MainWindow.axaml`; it is
  currently a hard-coded dark gradient that the light theme never sees because
  the panels are opaque.
- Immersive lyrics re-parents `ContentPanel` to span both columns
  (`MainWindow.Transport.cs`); the new frame must follow the same path and drop
  its margins in fullscreen.
- Markdown at 80 columns, English XML documentation for touched C# members, and
  `CHANGELOG.md`, `docs/PROJECT-REFERENCE.md`, `docs/FULL-FEATURE-REFERENCE.md`
  and `HyperFidel/AGENTS.md` updated with the behavior.
- Local-only, offline player; no new I/O.

## Approaches considered

| Approach                    | What it does                                                                               | Trade-off                                                                                            |
| --------------------------- | ------------------------------------------------------------------------------------------ | ---------------------------------------------------------------------------------------------------- |
| A. Raise contrast           | Lighter surfaces, tighter shadows, 1-pixel top highlight                                   | Smallest change, but still flat; panels remain flush                                                 |
| B. Physical layers          | Raised gradient cards, double bevel, inset well                                            | Strongest relief, heaviest visual change; bevels fight the flat artwork style                        |
| C. Floating layers (chosen) | Translucent panels on a lit backdrop, wide soft shadows, capsule transport, no hard bevels | Reads clearly as depth, uses existing palette, but needs a frame wrapper and an immersive-mode reset |

The owner picked C on the comparison page. A was rejected as too subtle for the
complaint; B was rejected because bevels make the artwork look like inset
hardware and fight the existing "physical cover" style.

## Design

### 1. A lit backdrop

The root grid background becomes `AppWindowBackdropBrush`, a themed diagonal
gradient instead of a hard-coded dark one:

- Dark: warm brown-black, slightly lighter than today's panels.
- Light: warm cream, slightly deeper than the white panels.

Two decorative radial glows sit above the gradient and below the panels. They
use `AppBackdropGlowOpacity` (1 in dark, 0 in light) so the light theme is
untouched without a second layout. They are `IsHitTestVisible="False"` and add
no animation.

### 2. Three floating frames

The sidebar becomes a `Border` named `SidebarPanel` with inner grid content:
10-pixel outer margins, 18-pixel radius, a 1-pixel `AppFrameBorderBrush`, the
existing `AppSidebarBrush`, and a wide soft shadow. The full-height 1-pixel
right bevel line is deleted; separation now comes from the shadow and the gap.

The content area gains a new `Border` named `ContentFrame` that wraps the
existing `ContentPanel` grid: 10-pixel margins, 18-pixel radius, clip to bounds,
`AppContentWellBrush`, the same 1-pixel border and shadow. `ContentPanel` keeps
its name and rows; only its own background and grid placement move to the frame.

The header keeps its hairline bottom border and padding but loses the 28-pixel
shadow band, because the frame now carries the elevation.

The transport becomes a capsule: 10-pixel side and bottom margins, 18-pixel
radius, one 1-pixel warm border on all sides, `AppTransportSurfaceBrush`, and an
upward soft shadow. The top highlight line is removed.

### 3. Cards read as the top layer

Card fills move slightly upward in the dark palette (`AppSurfaceBrush` and the
recommendation card shadow strings), so the order is implicit but consistent:
backdrop, frame, card, transport. Existing hover behavior and the gold
`coverFrame` rim are unchanged.

### 4. Theme tokens

New or changed `ThemeManager` resources (dark values shown; light keeps its
palette with opaque panels):

| Resource                   | Dark                                |
| -------------------------- | ----------------------------------- |
| `AppWindowBackdropBrush`   | `#241C0E` to `#0B0906` to `#1A1308` |
| `AppBackdropGlowOpacity`   | `1` (light `0`)                     |
| `AppSidebarBrush`          | `#D90F0C08`                         |
| `AppContentWellBrush`      | `#D9151108` to `#D90B0804`          |
| `AppTransportSurfaceBrush` | `#E61E1810` to `#E60C0905`          |
| `AppSurfaceBrush`          | `#EB1D1811`                         |
| `AppFrameBorderBrush`      | `#1FFFFFFF` (light `#12000000`)     |

Frame shadow: `0 14 36 0 #66000000`; transport shadow `0 -10 32 0 #73000000`.
Both are neutral black so they remain correct in the light theme.

### 5. Immersive lyrics

`SetLyricsImmersive(true)` sets the frame margin to zero, radius to zero, border
to zero and shadow to none while the content spans both columns; leaving
immersive restores all four. Lyrics content and background are unchanged.

## What is left to the builder

- Exact stops inside the ranges above, checked against rendered screenshots in
  both themes.
- Whether the glow layers are two borders or one combined brush, as long as the
  light theme shows none.
- Small shadow deltas on cards if screenshots show cards merging into the frame.
- Keeping the change inside the shared resources so individual views do not grow
  their own depth values.

## Verification

- Build `HyperFidel/HyperFidel.csproj` with zero warnings.
- Run `HyperFidel.Tests` and `HyperFidel.Core.Tests`; the known pre-existing
  `YearInReviewPdfExporterTests.TryWrite_WritesAPdfDocument` failure is not
  caused by this work.
- Capture headless frames with `HyperFidel.Ui.Smoke` and
  `HYPERFIDEL_SMOKE_RENDER_DIR` if the harness renders on Linux; otherwise run
  the app and inspect dark, light and immersive states by hand.
- Confirm text contrast on sidebar, header, card and transport backgrounds.
- Run `node scripts/verify-localization.cjs` (no string changes expected) and
  the Markdown format checks on edited documents.
