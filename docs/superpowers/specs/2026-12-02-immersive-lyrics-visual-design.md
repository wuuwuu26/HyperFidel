# Immersive Lyrics Visual Design (2026-12-02)

## Status

Awaiting owner approval. No product code has been changed yet.

## Intent and why

The immersive playback (fullscreen lyrics) page mixes three visual styles:

- the cover sits in a gold-rimmed "HIFI card" with a nested dark frame;
- the lyrics are borderless floating text with a large font jump;
- the top buttons and the output-quality strip each use a third style.

The owner asked to unify the art style. The owner chose **B — minimal
immersive**: remove the card borders entirely, keep only the album art,
soft shadow, translucent typography and a blurred cover backdrop.

## Goal

A single, calm visual language on the immersive page: an artwork-forward,
borderless, typography-led fullscreen view where nothing competes with the
lyrics.

## Non-goals

- No change to playback, queue, lyrics loading or encoding behavior.
- No change to the non-immersive lyrics page or other views.
- No new visible strings; existing localized labels stay as-is.
- No new assets or dependencies.

## Constraints

- Keep Avalonia compiled bindings and existing `x:DataType` directives.
- Keep all transport/close/refresh button handlers and automation names.
- Use existing theme tokens (`AppAccentBrush`, text brushes, blur, motion
  helpers); do not hard-code new colors where a token exists.
- Respect `ReduceMotion` through `MotionPreferences` as today.
- Markdown: lines at or below 80 characters.

## Approaches considered

1. **Keep as-is** — rejected: the owner explicitly asked for unification.
2. **A — unified glass cards** — give the cover and lyrics the same
   gold-rimmed translucent card. Rejected by the owner.
3. **B — minimal immersive** — chosen: remove all card borders, keep the
   artwork with a soft shadow, unify the top buttons, and let typography and
   the blurred backdrop carry the design.

## Design (chosen: B)

Confined to `MainWindow.axaml` `LyricsView` (about lines 2612-2828) plus any
supporting styles it references. No code-behind behavior changes.

### Cover column (`Grid.Column="0"`)

- Remove the outer `LyricsHifiPanelBrush` border, the
  `CardHoverGradientBrush` rim, the nested `GenreCloudNodeBorderBrush`
  frame and the black `#080706` padding box.
- Keep `HYPERFIDEL` brand text, the cover `Image`, title, artist and album
  text with their existing bindings.
- The cover becomes a borderless rounded `Image` with a soft `BoxShadow`
  (no accent rim), sitting directly on the blurred backdrop.
- Keep the 330 px column width and center alignment; remove the card
  `Padding`/`CornerRadius` and excess inner gaps.

### Output-quality strip

- Replace the dark `#0E0D0A` bordered card with plain text: a muted
  "output quality" caption and the existing `LyricsFormatTextBlock` value
  in accent color, no border or background.
- Keep the existing bindings and labels.

### Top action buttons

- Unify the three buttons to one style: the same translucent rounded
  control with a subtle border and muted-to-accent foreground. The immersive
  toggle keeps its localized text label; refresh and close keep `↻` / `×`.
- Keep all three `Click` handlers, tooltips and automation names.

### Lyrics list

- Keep the borderless list and left alignment.
- Softens the selected-line jump: active line grows from 19 to about 23 px
  (instead of 26) and keeps bold + full opacity; add a subtle text shadow
  so the active line stays legible over the artwork.
- Keep word-level `sung` highlighting in accent color and the smooth
  scroll/word transitions via `MotionPreferences`.

### Backdrop

- Keep the blurred `LyricsBackgroundImage` and the gradient veil; slightly
  deepen the veil toward the text side so lyrics stay readable. No new
  animations.

## What is left to the builder (after approval)

- Apply the above XAML edits, build `HyperFidel.csproj`, and run the
  desktop tests.
- Update `CHANGELOG.md` under **Unreleased** for the visual change.
- No localization changes are expected; verify the parity script still
  passes if any label is touched.
