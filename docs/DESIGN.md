# Mira's design system

The rules every screen follows, on Windows (the reference), the Mac and the iPhone. The values live in one file,
`tests/fixtures/design-tokens.json`; each app keeps its own native file, and `tests/Mira.Core.Tests/DesignTokenTests.cs`
fails the day one of them drifts. Why each rule was chosen: `docs/DECISIONS.md` → “Interface (Windows, Mac)”.

## Where the tokens live

| | Windows | Mac | iPhone |
| --- | --- | --- | --- |
| Colours | `Themes/Cinema.xaml` (`{StaticResource X}`, code: `Palette.Get("X")`) | `App.axaml` (`{StaticResource X}`) and `Views/Ui.cs` (`Ui.X`) | `Design/Theme.swift` (`Palette.x`) |
| Radii | `Cinema.xaml` `RadiusSmall`… (code: `Palette.Small`…) | `App.axaml` `RadiusSmall`… and `Ui.RadiusSmall`… | `Theme.swift` `Radius.small`… |
| Motion | `Views/Motion.cs` | `Views/Motion.cs` | `Design/Motion.swift` |
| Type | Nunito, `tools/fonts.py` | the same font files | Nunito through `MiraFont` |

A new token: add it to `design-tokens.json` first (its value, and its name on each app or `null`), then to each app.
A value kept different on purpose goes in `exceptions` with its reason (none today).

## Colours

- **Black first.** `Bg` is pure black #000 on the three apps (an OLED screen switches its pixels off). Surfaces rise in
  neutral greys: `Surface` #111111, `Field` #121212, `Raised` #1C1C1C, `Raised2` #242424.
- **Neutral greys only.** Every grey has R = G = B. A blue or warm tint is refused by the test “gris neutres”, which
  reads the three apps' code; the warm `WarningSurface` #1C1A16 is the one exception.
- **Inks.** `Text` #F5F5F5 for titles, `TextBody` #E0E0E0 for reading, then `TextSecondary`, `TextTertiary`, `Muted`,
  `Faint` (small text). Each reads at 4.5:1 on every background (tested). `Dim` #757575 is for glyphs beside a field,
  **never text**.
- **The accent is white.** `Accent` #F5F5F5 with `OnAccent` #121212 on it. A white button means the main action.
- **States.** `Success` #86C6A2, `Warning` #D5B787 (with `WarningText`), `Danger` #F3AD99 (the one alert red, the iPhone's too; iOS's `.destructive` buttons keep the system red), each with a `…Surface` and a
  `…Line` for a banner or a badge. No other red, green or yellow in the code.
- **Layers.** `Hairline`, `HairlineStrong`, `Wash` (white at low opacity over a picture), `Menu`, `Pill`, `Sheet`,
  `Scrim`, `SheetScrim`.
- **Never a hard-coded colour** except in gradients, content (demo, posters, brand) and animations. On the Mac, a test
  refuses a token's value written by hand in `src/Mira.Mac/Views`.

## Shape

- **Six radii.** `Small` 6 (a field, a key cap), `Control` 10 (a button, a row), `Card` 12 (a poster, a card), `Menu`
  14, `Popover` 16, `Sheet` 20 (a sheet, a window). A pill's radius is half its height.
- **Flat.** One plain fill and, when there is one, an even 1 px edge. No gradient, no sheen, no lit edge.
- **Squircle corners.** Corners ease into the sides instead of an arc meeting them at a crease: the same outline on
  Windows and the Mac (`SquircleShape` in Core, drawn by `Views/Squircle.cs` of each app; a capsule keeps round ends).
  On the Mac, a rounded surface is a `Squircle` (Border's properties), and every button's face is cut to the shape
  (`Squircle.ShapeButtons`); a surface with a shadow stays a `Border` (Avalonia draws the shadow around a plain
  rounded rectangle), and so do bars of 3 px and less. The iPhone draws SwiftUI's `.continuous` corners.
- **Two shadows** (`shadows` of the tokens), falling straight down: a popover's (blur 28, down 7, 60 % black: the
  filters, the tray menu, the mini player) and a pill's (blur 8, down 1.5, 45 %: a badge over a picture). Windows:
  `ShadowPopover`/`ShadowPill` in `Cinema.xaml` (`Palette.ShadowPopover`…), Mac: `Ui.ShadowPopover`/`Ui.ShadowPill`.
  No other recipe (tested), but the play-state badge's glow over the video and a subtitle sample's outline.

- **Spacing scale** (`spacing` of the tokens): margins and paddings in steps of 4 up to 24, then 32, 40, 48…; 0 to 2
  for a hairline. The screens written before the scale (about 1,400 values off it on Windows, 700 on the Mac) are fixed
  one by one when they are touched, never in one sweep: a new value off the scale fails a test, and a fixed screen
  lowers the ceiling written in the tokens.

## Motion

- **Four durations.** `Quick` 140 ms (a press, a small change), `Normal` 200 ms (a fade, something appearing), `Slow`
  300 ms (a page, a sheet), `Banner` 400 ms (the banner, the opening). An element rises `Rise` 12 px as it comes in,
  unless it says otherwise (a sheet's card 16, a title's page 14).
- **Two curves.** `Enter` (exponential out: answers at once, settles softly), `Exit` (cubic in: leaves quickly).
  Pointer feedback uses `Soft`/`EaseOut`.
- **One bounce.** What slides from one place to another by itself may go a little past it and come back once: the pill of
  a switch (`JellyPill`) and the mini player against the edge (`MiniSlide`, 2.8 Hz, damping 0.72, 14 units past at most,
  still in 0.45 s). Always a spring of Core's `Spring`, moved and never sized, turned round at its speed. Nothing else
  bounces: a page, a menu, a sheet and a button do not.
- **A page of the rail replaced by another** (Windows and Mac; `PageCrossing` in Core holds every value). The new
  page replaces the old one at once, opaque, never through black; its rows below the top leave together from 15, 22
  and 29 units lower and land in 290, 340 and 390 ms (`EaseOut`; past the third, as the third), from the first frame
  that shows the page, on a clock that moves at most 20 ms a frame (a long first frame never eats the movement). The
  top of the page never moves. No crossfade with the old page: its still cost too much on Windows (decision of
  2026-12-10). Windows' full pages (Discover, Downloads) follow it too: never faded in over the library, which would show
  through. Reduce motion: the page changes at once. The iPhone's tabs stay iOS's.
- **A title's page opens at once** (Windows and Mac; Core's `TitleOpening` holds every value). The whole page is there
  from its first frame, opaque, on its picture; only its words come, a line every 30 ms, each in 240 ms, from 10 px
  lower. Back: gone at once. Nothing travels from the card to the page (two such movements refused, decision of
  2026-12-25). The iPhone keeps iOS's zoom from the poster.
- **A playback opens on the title's picture** (Core's `HouseLights` holds every value; the iPhone's `HouseLights.swift`
  ports the picture). The lights go down as in a cinema: the words leave, the picture fills the window at 42 % of its
  light, the title's name on it while the video is waited for. The picture goes to black (150 ms), then the video rises
  (320 ms): never the two one through the other, and no black flash on the way in. An episode never shows a picture of
  its own there. Reduce motion: the player at once.
- **« Surprise me » draws on a wall** (Core's `SurpriseRun` holds every value; Windows and Mac draw it frame by frame,
  the iPhone's `SurpriseWall.swift` ports the times). At most 30 posters, each title once, light up from the middle (220 ms,
  the farthest 160 ms later); they go out to 10 % in waves, then one by one, in 820 ms (620 ms for another draw); the last
  grows by 12 %, is ringed, holds 130 ms; its picture opens from its place in 420 ms (`EaseOut`) while its poster goes to
  « Earlier draws »; the words follow, 40 ms apart. No blur, no glow, never two pictures through one another: the one that
  moves is opaque. An earlier draw opens from its small poster, without a wall. Reduce motion: the title at once.
- **Reduce motion is obeyed everywhere.** Windows: `Motion.Reduced` (Mira's setting or Windows'). Mac: `MacMotion.Reduced`
  (macOS's). iPhone: go through `.motion(_:value:)`, `.transition(.arrive(from:))`, `.grow` and `withMotion` instead of
  `.animation`, `.move` and `withAnimation`: with Reduce Motion an animation becomes none and a slide a fade.
- **Still buttons.** Hover and press change colour only (a wash of 11 % and 19 % of the button's own ink), never size
  or position. Filters and the Settings | Help switch open without animation.

## Components

- **Buttons.** Primary = white (`Accent`/`OnAccent`); default = `Raised2`; quiet = transparent; danger only for an act
  that cannot be undone (“Move to Recycle Bin”). Radius `Control`. Disabled at 0.35 opacity.
- **Fields and lists.** `Field` fill, `FieldEdge` #666666 edge (3:1 on a settings row; `Line` stays for separators and
  cards), radius `Small`, 14 px text; pointer over: `Faint` edge; typing or open: `Raised` fill and `FieldFocus` edge
  (= `Text`); disabled 0.4.
- **Switch.** Track 42 × 24 (`SwitchTrack` #666666 off, `Accent` on), knob 17 (`Text` off, `OnAccent` on) travelling 17 px.
- **Poster card.** 1 : 1.48, radius `Card`, title 15 ExtraBold, details 12; progress = a 4 px capsule 10 px from the picture's
  edges (8 on a poster), `ProgressTrack` under `Accent`, at least 4 px of fill.
- **Loading.** The screen's own shape in grey, breathing slowly (opacity 1 ↔ 0.45), still with reduce motion; a lone
  spinner only at the foot of a list loading more.
- **Notices.** Only an error, what the screen does not show, or a notice with a button (“Undo”, “Restart”): never to
  repeat what just changed on screen. What Mira says on its own and can wait (an update ready, a firewall rule) is a
  reminder (`SetReminder`, `Remind`): never over a screen, Settings or a film.
- **The capsule (Windows, Mac).** A notice is a white capsule (`Accent`, `Danger` for an error, ink `OnAccent`) in the middle of
  the window's top, 10 px down, 36 px high, 640 px wide at most: icon 17, text 14 Bold, a dark button, a cross. It goes under
  “Offline” rather than over it, comes down in `Normal` and leaves the way it came. Its time runs only while someone is there:
  Mira in front, and the mouse or a key moved since it came (`NoticeClock`, `NoticePlace`). Never at the bottom, never dark.
- **Touch (iPhone).** Every target answers a 44 pt touch, even when drawn smaller.

## Type

Nunito everywhere, self-hosted, four weights (Regular, SemiBold, Bold, ExtraBold). Text sizes follow the system's text
size on Windows and the iPhone (`MiraFont` takes a text style).

On Windows and the Mac every text size is a step of one scale: **11, 12, 13, 14, 16, 18, 24, 32, 44** (`type.steps` of
`tests/fixtures/design-tokens.json`, checked by a test). Only a poster's title goes above 44 (53 on the banner, 60 on
the shelf and on a title about to play, 68 on a title's page). A fixed line height keeps its ratio to its size, rounded to the pixel (summary 16/26,
card title 16/22). The player's files still carry their own sizes, left for their own pass; the iPhone keeps
`MiraFont` and iOS's scale.

## Signatures

The opening differs on purpose (ogsas, 2026-12-04): Windows and the Mac blink (“clin d’œil”), the iPhone writes the
“m” with a pen. Two signatures, one per idiom: do not unify them.

## Gallery of components

Every component in every state is drawn on one page and read against its tokens: Windows' public gallery
(`30-components.png`), the Mac's self-check (`00-components.png`), probes in Core's `ComponentGallery`. A new
component or state gets its row there and, when its colour is a token, a probe.

## Before you change the look

A visible change starts with 3 or 4 mockups in `/mnt/project-files/<topic>/`; ogsas chooses, then the code. A small
fix (a value off by a pixel, a token not used) is done directly. Windows first, then the Mac screen by screen, then the
iPhone in its native idiom (native glass and symbols stay).
