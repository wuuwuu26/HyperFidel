# Immersive Lyrics Visual Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans
> to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Unify the immersive fullscreen lyrics page into one calm,
borderless "minimal immersive" visual style.

**Architecture:** All edits are confined to the `LyricsView` Grid in
`MainWindow.axaml` (about lines 2612-2828) and the theme brushes it
references in `App.axaml`. No code-behind behavior changes; the existing
bindings, Click handlers and automation names stay untouched.

**Tech Stack:** Avalonia 12.1.4 AXAML, compiled bindings, theme
`DynamicResource`/`StaticResource` brushes.

**Spec:** `docs/superpowers/specs/2026-12-02-immersive-lyrics-visual-design.md`

## Global Constraints

- Use existing theme tokens; do not hard-code colors where a token exists.
- Keep Avalonia compiled bindings and every `x:DataType` directive.
- Keep all top-button `Click` handlers, tooltips and automation names.
- No new visible strings; do not touch localization.
- No new assets or dependencies.
- Markdown lines at or below 80 characters; follow MD032 (blank line
  around lists).
- Update `CHANGELOG.md` under **Unreleased**.

## Review Focus

- The `LyricsCoverImage` binding `Source` from `LyricsBackgroundImage` stays
  intact — a reviewer should see the cover still render after removing its
  border chain. Covered by a build (binding paths resolve) and a manual
  visual check.
- The `LyricsListBox` keeps `x:DataType="local:LyricLineViewModel"` and the
  `lyricWord`/`sung` styles — compiled bindings must still build. Covered
  by the desktop build (0 AXN warnings).
- Top buttons keep all three Click handlers (`ImmersiveLyricsButton_OnClick`,
  `RefreshLyricsButton_OnClick`, `CloseLyricsButton_OnClick`). Covered by a
  grep assertion before commit.
- Motion preference: no new animation is introduced. Covered by inspection.
- Reduced-motion and non-immersive lyrics page are unchanged. Covered by
  scope review.

---

### Task 1: Apply the minimal-immersive XAML and document it

**Files:**
- Modify: `HyperFidel/MainWindow.axaml:2612-2828` (`LyricsView`)
- Modify: `CHANGELOG.md` (Unreleased)
- Test: static grep assertions + `dotnet build HyperFidel/HyperFidel.csproj`

**Interfaces:**
- Consumes: theme tokens in `HyperFidel/App.axaml` (`AppAccentBrush`,
  `AppPrimaryTextBrush`, `AppSecondaryTextBrush`, `AppMutedTextBrush`).
- Produces: no new named interfaces; unchanged binding paths and handlers.

- [ ] **Step 1: Restyle the cover column to a borderless artwork**

In `LyricsView` `Grid.Column="0"`, remove the outer border whose
`Background="{StaticResource LyricsHifiPanelBrush}"`,
`BorderBrush="{StaticResource CardHoverGradientBrush}"`, and its nested
black `#080706` frame. Keep the `HYPERFIDEL` brand text, the
`Image x:Name="LyricsCoverImage"` with
`Source="{Binding Source, ElementName=LyricsBackgroundImage}"`, and the
title/artist/album TextBlocks bound to `NowPlaying*Block`. Make the cover a
rounded `Border` (`CornerRadius="14"`, `ClipToBounds="True"`) with only a
soft `BoxShadow` (no `BorderBrush`), sitting directly on the backdrop. Keep
the 330 px column width and centered alignment.

- [ ] **Step 2: Flatten the output-quality strip**

Replace the `#0E0D0A` bordered `Border` (with
`GenreCloudBreadcrumbBorderBrush`) around `L_OutputQuality` and
`LyricsFormatTextBlock` with a plain `StackPanel`: muted caption using
`AppMutedTextBrush`, and `LyricsFormatTextBlock` value in
`AppAccentBrush`. Keep both existing bindings/labels, no background or
border.

- [ ] **Step 3: Unify the three top action buttons**

Give `LyricsImmersiveButton`, the refresh button and the close button one
shared look: `Theme="{StaticResource HeaderFilterButtonTheme}"` with a
subtle translucent look and accent-to-muted foreground. Keep each button's
`Click` handler, `ToolTip.Tip` and the text/`↻`/`×` content unchanged.

- [ ] **Step 4: Soften the selected lyric line**

In the `ListBox.ItemContainerTheme`, change the `:selected` `FontSize`
from `26` to `23`, keep `FontWeight="Bold"` and `Opacity="1"`, and add a
subtle `TextBlock` text shadow on the active line only if an existing
theme shadow resource exists; otherwise skip the shadow rather than adding
a new resource. Keep word-level `lyricWord.sung` accent highlighting.

- [ ] **Step 5: Deepen the backdrop veil on the text side**

In the gradient `Border` overlay over `LyricsBackgroundImage`, keep the
existing `LinearGradientBrush` but bias the final stop darker (for example
`#F208111E`) so lyrics stay readable. Do not add animations.

- [ ] **Step 6: Verify build and handler/bindings integrity**

Run: `dotnet build HyperFidel/HyperFidel.csproj -c Debug`
Expected: 0 CS errors, 0 AXN warnings.

Then run:
`grep -nE 'ImmersiveLyricsButton_OnClick|RefreshLyricsButton_OnClick|CloseLyricsButton_OnClick' HyperFidel/MainWindow.axaml | wc -l`
Expected: 3 (all handlers retained).

- [ ] **Step 7: Update CHANGELOG**

Add an entry under `## [Unreleased]` / `### Changed` describing the unified
minimal immersive lyrics style. Keep lines at or below 80 characters.

- [ ] **Step 8: Commit**

```bash
git add HyperFidel/MainWindow.axaml CHANGELOG.md
git commit -m "style(lyrics): unify immersive playback into minimal style"
```
