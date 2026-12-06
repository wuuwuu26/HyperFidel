# Dark-Theme Floating Depth Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use
> superpowers:subagent-driven-development (recommended) or
> superpowers:executing-plans to implement this plan task-by-task. Steps use
> checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the dark theme read as layered floating surfaces instead of one
flat near-black plane, without changing layout behavior or the light theme
palette.

**Architecture:** A lit themed backdrop sits behind three floating frames: the
sidebar, the content area and a capsule transport bar. Frames get 10-pixel
insets, 18-pixel radii, a 1-pixel hairline and one wide soft shadow; dark frame
fills become translucent so the backdrop contributes depth, while light fills
stay opaque. Immersive lyrics removes the content frame chrome and restores it
on exit through one shared, unit-tested chrome helper.

**Tech Stack:** C# 13, .NET 10, Avalonia 12.1.4, XAML resource dictionaries,
xUnit.

**Spec:**
`docs/superpowers/specs/2026-12-06-dark-theme-floating-depth-design.md`

## Global Constraints

- Local-only offline player: no network, server, MCP or AI code.
- PCM playback must never write system or hardware volume.
- Keep light and dark theme resources switched through `ThemeManager.Apply`.
- No new visible strings, so no localization resource changes.
- English XML documentation for every new or changed type and member.
- Markdown at or below 80 columns, Prettier-formatted, markdownlint-clean.
- Frames are the only new elevation layer; individual views must not grow their
  own depth values.
- Immersive lyrics keeps its borderless full-screen presentation.

## Review Focus

- Minimum window (800x600): frames must not squeeze transport controls, clip the
  header, or push the queue/track list out of reach.
- Light theme: no dark backdrop or glow may show through; panels stay opaque.
- Immersive on and off: chrome is fully removed and exactly restored, and the
  window leaves fullscreen with sidebar and transport visible again.
- Dark-theme contrast: muted and secondary text must stay readable on the
  lighter translucent surfaces.
- Overlays: Settings, lyrics and the status toast must be clipped by the rounded
  frame, never paint square corners into the gutter.

---

### Task 1: Depth tokens and lit backdrop

**Files:**

- Modify: `HyperFidel/ThemeManager.cs` (both theme branches and new keys)
- Modify: `HyperFidel/App.axaml` (static design-time defaults)
- Modify: `HyperFidel/MainWindow.axaml` (root grid backdrop and glow layers)
- Test: `HyperFidel.Tests/FrameChromeTests.cs` is created in Task 2; this task
  is verified by build and a captured frame.

**Interfaces:**

- Consumes: existing `ThemeManager.Brush(string)` and
  `ThemeManager.Gradient(string, string)` helpers.
- Produces: resources `AppWindowBackdropBrush`, `AppBackdropGlowOpacity`,
  `AppFrameBorderBrush`; translucent dark values for `AppSidebarBrush`,
  `AppContentWellBrush`, `AppTransportSurfaceBrush`, `AppSurfaceBrush`. Task 2
  and Task 3 bind them.

- [ ] **Step 1: Add the new resources to `ThemeManager.Apply`**

In the dark branch add, next to the existing surface block:

```csharp
resources["AppWindowBackdropBrush"] = Gradient("#2A2111", "#0B0906", "#1C1408");
resources["AppBackdropGlowOpacity"] = 1d;
resources["AppFrameBorderBrush"] = Brush("#1FFFFFFF");
```

In the light branch add:

```csharp
resources["AppWindowBackdropBrush"] = Gradient("#EFE7D7", "#F7F1E4", "#E9E0CE");
resources["AppBackdropGlowOpacity"] = 0d;
resources["AppFrameBorderBrush"] = Brush("#12000000");
```

Extend the private `Gradient` helper with a three-stop overload
`Gradient(string top, string middle, string bottom)` that places the middle stop
at `0.55`; keep the existing two-stop overload delegating to it with a middle
equal to the average position so the other callers are untouched.

- [ ] **Step 2: Retune the dark depth fills**

Change only the dark values in `ThemeManager.Apply`:

| Key                        | New dark value                   |
| -------------------------- | -------------------------------- |
| `AppSidebarBrush`          | `#D90F0C08`                      |
| `AppContentBrush`          | `#CC12100A`                      |
| `AppSurfaceBrush`          | `#EB1D1811`                      |
| `AppContentWellBrush`      | `Gradient("#161109", "#0B0804")` |
| `AppHeaderSurfaceBrush`    | `Gradient("#1F1912", "#12100A")` |
| `AppTransportSurfaceBrush` | `Gradient("#1C1610", "#0B0804")` |

Leave every light value and every text/button/nav brush unchanged.

- [ ] **Step 3: Mirror the new keys in `App.axaml`**

Add static defaults beside the existing theme brushes:

```xml
<LinearGradientBrush x:Key="AppWindowBackdropBrush" StartPoint="0%,0%" EndPoint="100%,100%">
    <GradientStop Color="#2A2111" Offset="0"/>
    <GradientStop Color="#0B0906" Offset="0.55"/>
    <GradientStop Color="#1C1408" Offset="1"/>
</LinearGradientBrush>
<x:Double x:Key="AppBackdropGlowOpacity">1</x:Double>
<SolidColorBrush x:Key="AppFrameBorderBrush" Color="#1FFFFFFF"/>
```

Update the matching static defaults for `AppSidebarBrush`, `AppContentBrush`,
`AppSurfaceBrush`, `AppContentWellBrush`, `AppHeaderSurfaceBrush` and
`AppTransportSurfaceBrush` to the table values so the designer and the first
frame agree.

- [ ] **Step 4: Paint the themed backdrop and two glows**

Replace the hard-coded gradient on the root `Grid` in `MainWindow.axaml` with:

```xml
<Grid Background="{DynamicResource AppWindowBackdropBrush}">
```

Insert two decorative children directly after the row/column definitions, before
the sidebar:

```xml
<Border Grid.ColumnSpan="2" Grid.RowSpan="2" IsHitTestVisible="False"
        Opacity="{DynamicResource AppBackdropGlowOpacity}">
    <Border.Background>
        <RadialGradientBrush Center="12%,0%" GradientOrigin="12%,0%" RadiusX="58%" RadiusY="48%">
            <GradientStop Color="#2EE8C46A" Offset="0"/>
            <GradientStop Color="#00E8C46A" Offset="1"/>
        </RadialGradientBrush>
    </Border.Background>
</Border>
<Border Grid.ColumnSpan="2" Grid.RowSpan="2" IsHitTestVisible="False"
        Opacity="{DynamicResource AppBackdropGlowOpacity}">
    <Border.Background>
        <RadialGradientBrush Center="92%,100%" GradientOrigin="92%,100%" RadiusX="52%" RadiusY="44%">
            <GradientStop Color="#1AF0875D" Offset="0"/>
            <GradientStop Color="#00F0875D" Offset="1"/>
        </RadialGradientBrush>
    </Border.Background>
</Border>
```

- [ ] **Step 5: Build and capture a dark frame**

Run:

```bash
/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj
```

Expected: 0 warnings, 0 errors.

Launch with an isolated data root and capture the desktop to
`/home/dwyane/.pip-tmp/opencode/dark-backdrop.png`: create a temporary directory
with a `.legacy-data-migrated` file and a `settings.json` containing
`{"Theme":"Dark"}`, run `dotnet run --project HyperFidel/HyperFidel.csproj` in
the background, wait for the window, then capture with
`ffmpeg -f x11grab -video_size <screen> -i :0.0 -frames:v 1`.

Expected: the backdrop is visibly warmer at the top-left than the bottom-right;
the sidebar and content still render their normal text.

- [ ] **Step 6: Commit**

```bash
git add HyperFidel/ThemeManager.cs HyperFidel/App.axaml HyperFidel/MainWindow.axaml
git commit -m "feat: add a lit backdrop and layered dark-theme depth tokens"
```

---

### Task 2: Floating sidebar and content frame with immersive override

**Files:**

- Create: `HyperFidel/FrameChrome.cs`
- Create: `HyperFidel.Tests/FrameChromeTests.cs`
- Modify: `HyperFidel/MainWindow.axaml` (sidebar wrapper, content wrapper,
  header)
- Modify: `HyperFidel/MainWindow.Transport.cs:648-674` (immersive frame
  handling)

**Interfaces:**

- Consumes: `AppFrameBorderBrush`, `AppSidebarBrush`, `AppContentWellBrush` from
  Task 1.
- Produces: `FrameChrome.For(bool immersive)` returning a tuple of `Thickness`
  margin, `CornerRadius`, `Thickness` border thickness, and `BoxShadows` shadow;
  `ContentFrame` border in the window; `SidebarPanel` becomes a `Border` whose
  inner grid is unnamed.

- [ ] **Step 1: Write the failing chrome test**

Create `HyperFidel.Tests/FrameChromeTests.cs`:

```csharp
using Avalonia;
using HyperFidel;
using Xunit;

namespace HyperFidel.Tests;

/// <summary>Verifies the floating frame chrome and its immersive override.</summary>
public sealed class FrameChromeTests
{
    /// <summary>The normal frame is inset, rounded, bordered and shadowed.</summary>
    [Fact]
    public void For_Normal_KeepsFloatingChrome()
    {
        var chrome = FrameChrome.For(immersive: false);

        Assert.Equal(new Thickness(10, 12, 10, 12), chrome.Margin);
        Assert.Equal(new CornerRadius(18), chrome.CornerRadius);
        Assert.Equal(new Thickness(1), chrome.BorderThickness);
        Assert.True(chrome.Shadow.Count > 0);
    }

    /// <summary>Immersive playback removes every piece of frame chrome.</summary>
    [Fact]
    public void For_Immersive_RemovesAllChrome()
    {
        var chrome = FrameChrome.For(immersive: true);

        Assert.Equal(default, chrome.Margin);
        Assert.Equal(default, chrome.CornerRadius);
        Assert.Equal(default, chrome.BorderThickness);
        Assert.Equal(0, chrome.Shadow.Count);
    }
}
```

- [ ] **Step 2: Run the test to verify it fails**

Run:

```bash
/home/dwyane/.pip-tmp/opencode/dotnet/dotnet test \
  HyperFidel.Tests/HyperFidel.Tests.csproj --filter FrameChromeTests
```

Expected: build error, `FrameChrome` does not exist.

- [ ] **Step 3: Implement `FrameChrome`**

Create `HyperFidel/FrameChrome.cs` with an internal static class holding the
standard values as properties (`Margin`, `CornerRadius`, `BorderThickness`,
`Shadow`) and the `For(bool immersive)` method returning the default tuple when
immersive and the standard values otherwise. The shadow string is
`0 14 36 0 #66000000`. Document every member and parameter in English.

- [ ] **Step 4: Run the test to verify it passes**

Run the Step 2 command. Expected: 2 passed.

- [ ] **Step 5: Wrap the sidebar**

In `MainWindow.axaml`, replace the `Grid x:Name="SidebarPanel"` opening tag with
a `Border x:Name="SidebarPanel"` carrying:

- `Grid.Column="0" Grid.Row="0"`
- `Margin="10,12,0,12"`, `CornerRadius="18"`, `ClipToBounds="True"`
- `Background="{DynamicResource AppSidebarBrush}"`
- `BorderBrush="{DynamicResource AppFrameBorderBrush}"`, `BorderThickness="1"`
- `BoxShadow="0 14 36 0 #66000000"`

Move the existing row definitions and children into an unnamed inner `Grid` and
delete the 1-pixel `AppBevelHighlightBrush` border child. Re-indent the block by
four spaces so the file stays consistent. Code-behind only uses
`SidebarPanel.IsVisible`, so no C# change is needed.

- [ ] **Step 6: Wrap the content area**

Replace the `Grid x:Name="ContentPanel"` opening tag with a
`Border x:Name="ContentFrame"` carrying `Grid.Column="1" Grid.Row="0"`, the same
margin, radius, clip, hairline and shadow, and
`Background="{DynamicResource AppContentWellBrush}"`. Put the existing grid
inside it:

```xml
<Border x:Name="ContentFrame" ...>
    <Grid x:Name="ContentPanel">
        <!-- existing rows and children -->
    </Grid>
</Border>
```

Remove `Background` and the grid placement from `ContentPanel`. Re-indent by
four spaces.

- [ ] **Step 7: Flatten the header band**

On the content header `Border`, delete `BoxShadow="0 12 28 0 #B3000000"` and
keep the 1-pixel bottom hairline and padding. The frame now carries the
elevation.

- [ ] **Step 8: Make immersive mode move and clear the frame**

In `MainWindow.Transport.cs`, replace the two `Grid.SetColumn/SetColumnSpan`
pairs on `ContentPanel` with `ContentFrame`, and apply chrome in both branches:

```csharp
var chrome = FrameChrome.For(immersive);
ContentFrame.Margin = chrome.Margin;
ContentFrame.CornerRadius = chrome.CornerRadius;
ContentFrame.BorderThickness = chrome.BorderThickness;
ContentFrame.BoxShadow = chrome.Shadow;
```

Set these before `WindowState = WindowState.FullScreen` when entering and before
restoring the previous state when leaving.

- [ ] **Step 9: Build, test and capture**

Run:

```bash
/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj
```

```bash
/home/dwyane/.pip-tmp/opencode/dotnet/dotnet test \
  HyperFidel.Tests/HyperFidel.Tests.csproj --filter FrameChromeTests
```

Expected: 0 warnings, 2 passed.

Launch the app as in Task 1 Step 5 and capture
`/home/dwyane/.pip-tmp/opencode/dark-frames.png`. Expected: the sidebar and
content are separate rounded cards with a visible gutter; no 1-pixel bevel line;
the header sits inside the content card.

- [ ] **Step 10: Commit**

```bash
git add HyperFidel/FrameChrome.cs HyperFidel.Tests/FrameChromeTests.cs \
  HyperFidel/MainWindow.axaml HyperFidel/MainWindow.Transport.cs
git commit -m "feat: float the main sidebar and content frame"
```

---

### Task 3: Capsule transport and raised cards

**Files:**

- Modify: `HyperFidel/MainWindow.axaml:3015-3020` (transport border)
- Modify: `HyperFidel/MainWindow.Dashboard.Media.cs:538` (card shadow)
- Modify: `HyperFidel/MainWindow.Dashboard.Recommendations.cs:710` (card shadow)

**Interfaces:**

- Consumes: `AppTransportSurfaceBrush`, `AppTransportBorderBrush` from Task 1.
- Produces: no new API; visual only.

- [ ] **Step 1: Turn the transport into a capsule**

On `TransportBar`, add `Margin="10,0,10,12"`, `CornerRadius="18"` and
`ClipToBounds="True"`, change the border to `BorderThickness="1"` with
`BorderBrush="{DynamicResource AppTransportBorderBrush}"`, and replace the
shadow with `BoxShadow="0 -10 32 0 #73000000"`. Remove the top-only bevel.

- [ ] **Step 2: Align the card shadow strings**

Change both `BoxShadows.Parse("0 10 22 0 #A6000000")` occurrences to
`0 10 24 0 #8C000000` so recommendation and media cards sit on the same
elevation as other cards.

- [ ] **Step 3: Build and capture**

Build `HyperFidel/HyperFidel.csproj`; expected 0 warnings, 0 errors. Capture
`/home/dwyane/.pip-tmp/opencode/dark-capsule.png`. Expected: the transport is a
rounded bar separated from the window edge, the content card ends above it, and
the transport controls still fit at the default and 800x600 window sizes.

- [ ] **Step 4: Commit**

```bash
git add HyperFidel/MainWindow.axaml HyperFidel/MainWindow.Dashboard.Media.cs \
  HyperFidel/MainWindow.Dashboard.Recommendations.cs
git commit -m "feat: dock the transport as a floating capsule"
```

---

### Task 4: Documentation and full verification

**Files:**

- Modify: `CHANGELOG.md` (Unreleased, Changed)
- Modify: `docs/PROJECT-REFERENCE.md` (theme resource contract)
- Modify: `docs/FULL-FEATURE-REFERENCE.md` (theme description)
- Modify: `HyperFidel/AGENTS.md` (floating frame invariant)

**Interfaces:**

- Consumes: final values from Tasks 1-3.
- Produces: documentation only.

- [ ] **Step 1: Add the changelog entry**

Under `## [Unreleased]` → `### Changed`, add one entry describing the lit
backdrop, floating rounded sidebar and content frames, capsule transport, raised
cards, the unchanged light palette with shared geometry, and the borderless
immersive frame.

- [ ] **Step 2: Document the frame contract**

In `docs/PROJECT-REFERENCE.md`, extend the theme bullet (near line 2926) with
the frame insets (10,12,10,12), 18-pixel radius, hairline, shadow, dark
translucent fills, light opaque fills, and the immersive reset through
`FrameChrome`. In `docs/FULL-FEATURE-REFERENCE.md` update the theme bullet near
line 1195 with the same visible description.

- [ ] **Step 3: Record the invariant**

In `HyperFidel/AGENTS.md`, add one bullet near the artwork/theme invariants:
floating frames own the elevation; do not reintroduce full-width bevel lines,
acrylic, or per-view frame margins; immersive must zero and restore chrome
through `FrameChrome`.

- [ ] **Step 4: Format and lint the documents**

Run:

```bash
npx --yes prettier --prose-wrap always --print-width 80 --write \
  CHANGELOG.md docs/PROJECT-REFERENCE.md docs/FULL-FEATURE-REFERENCE.md \
  HyperFidel/AGENTS.md
npx --yes markdownlint-cli2 CHANGELOG.md docs/PROJECT-REFERENCE.md \
  docs/FULL-FEATURE-REFERENCE.md HyperFidel/AGENTS.md
```

Expected: Prettier rewrites only what it must, markdownlint reports 0 issues.

- [ ] **Step 5: Run the full verification suite**

```bash
/home/dwyane/.pip-tmp/opencode/dotnet/dotnet build HyperFidel/HyperFidel.csproj
/home/dwyane/.pip-tmp/opencode/dotnet/dotnet test HyperFidel.Tests/HyperFidel.Tests.csproj
/home/dwyane/.pip-tmp/opencode/dotnet/dotnet test HyperFidel.Core.Tests/HyperFidel.Core.Tests.csproj
node scripts/verify-localization.cjs
```

Expected: 0 warnings; all tests pass except the known pre-existing
`YearInReviewPdfExporterTests.TryWrite_WritesAPdfDocument` failure; localization
PASS for 7 locales.

- [ ] **Step 6: Check the light theme and immersive state**

Launch with `{"Theme":"Light"}` and capture
`/home/dwyane/.pip-tmp/opencode/light-frames.png`: panels stay opaque cream and
no glow or dark backdrop shows. Then toggle immersive lyrics from the running
app, confirm the content is borderless full screen, exit, and confirm margins,
radius, border, shadow, sidebar and transport return. Record the result in the
commit message.

- [ ] **Step 7: Commit**

```bash
git add CHANGELOG.md docs/PROJECT-REFERENCE.md docs/FULL-FEATURE-REFERENCE.md \
  HyperFidel/AGENTS.md
git commit -m "docs: document the floating dark-theme depth layering"
```

---

## Self-Review Notes

- Spec coverage: backdrop (Task 1), three frames (Tasks 2-3), cards (Task 3),
  immersive reset (Task 2), light-theme parity (Tasks 1 and 4), documentation
  (Task 4).
- The spec's "what is left to the builder" items are resolved by the token table
  and by the plan's capture steps.
- Screenshot checks are manual or ffmpeg-based because the UI smoke harness runs
  on Windows only; the chrome contract itself is unit-tested.
