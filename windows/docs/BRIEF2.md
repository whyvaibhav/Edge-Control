# Edge Control for Windows — BRIEF 2 (v2 feature round)

Read `docs/BRIEF.md` first (toolchain rules: **C# 5 only**, in-box `csc.exe`, XAML loaded at runtime, per-file
`XxxNative` P/Invoke classes, WinRT polled not awaited). This brief **overrides** BRIEF.md where they differ.

## Repo layout (changed!)
This is now a monorepo. The Windows app lives in `windows\` (your working dir for everything below):
`C:\Users\ttc4030\Desktop\Edge Control\windows\{src,ui,tests,docs,build.ps1,VERSION,app.manifest}`.
The macOS app is in `..\mac` — **never touch it**. Design reference images: `..\docs\reference\Image (2..5).jpg`
(macOS HUD + settings reference — look at them with the Read tool).
Build outputs go to `windows\build` and `windows\dist`. A user-run `EdgeControl.exe` in the old `..\dist`
may be running; never kill processes you did not start.

**csc quirk:** in Git Bash, pass source files with BACKSLASH relative paths (`'src\X.cs'`); forward-slash
paths are parsed as switches. Run from the `windows` directory.

## What changed in the product
1. **Custom macOS-style HUD** (replaces "no custom HUD"): top-middle of the screen, slides in from the top edge,
   stays 2.5 s (timer restarts on every update), slides out. Reference: `..\docs\reference\Image (3).jpg`,
   `(4).jpg`, `(2).jpg`. Windows' own volume flyout must NOT also appear (we now set volume through Core Audio,
   not VK_VOLUME keys).
2. Swap top & bottom (`Settings.SwapTopBottom`): media strip moves to the top edge (engine already done).
3. Sensitivity / Edge width / Seek range sliders at the TOP of the settings page (macOS-style filled pills).
4. Trackpad preview shows icons for what each zone does.
5. Custom corner actions: keyboard shortcut, open URL, open app.
6. Mechanical tick sound per step, never overlapping.
7. In-app updater that replaces the exe in place from GitHub Releases (no reinstall).
8. Settings page scrolling is far too fast → smooth and slow it down.

## Already done by the lead (do not edit): `src/Settings.cs`, `src/Contracts.cs`, `src/GestureEngine.cs`, `tests/`
Read Settings.cs/Contracts.cs now: new `Edge.Top`, `CornerAction.CustomShortcut/OpenApp/OpenUrl`, settings
`SwapTopBottom`, `HudEnabled`, `TickSoundEnabled`, `AutoCheckUpdates`, string fields `ShortcutTopLeft…`,
`UrlTopLeft…`, `AppTopLeft…` (+ `ShortcutFor/UrlFor/AppFor(Corner)`), and the contracts `HudIcon`, `HudKind`,
`HudInfo`, `IHudSink`, `ILevels`, and `IEdgeActions.Tick()`.
`GestureEngine` calls `actions.Tick()` once per volume/brightness step, per seek (every 70 ms), per skip,
per media tap, per corner action. It does NOT play sound itself.

## HUD visual spec (from the reference images, dark glass)
* Card fill ≈ `#E61C1C22` (90% opaque near-black, very slight blue/violet tint), 1 px inner border `#33FFFFFF`,
  soft drop shadow (blur ~24, y 8, 40% black). Text: title `#F2F2F5` semibold, secondary `#9A9AA5`.
* **Slider** 268×60, radius 16: row 1 = `Title` left (13 px, secondary), `ValueText` right (13 px, secondary);
  row 2 = LeftIcon (small), track (height 7, radius 3.5, fill `#EDEDF0` on `#4A4A52`), RightIcon; 16 small dots
  (3 px, `#6C6C75`) under the track at equal spacing.
* **Square** 120×120, radius 24: `Icon` ~36 px centered upper half, `Title` bold 15 px, `Subtitle` secondary 14 px.
* **Media** ~258×64, radius 20: Artwork 42×42 radius 10 (placeholder = gradient tile with music-note glyph when
  `Artwork` is null), `Title` bold 15 px (trim with ellipsis), `Subtitle` secondary 13 px, and on the right a
  rounded-square (36×36, radius 10, fill `#33FFFFFF`) containing `Icon`.
* **Seek** ~300×70, radius 20: Artwork 46×46, `Title` bold + `ValueText` right (secondary, semibold), row 2:
  `LeftText`, progress track (white fill), `RightText`.
* Position: horizontally centered on the **primary monitor work area** (or the monitor under the cursor),
  top = work-area top + 12 px. Window: topmost, no activation, click-through, not in Alt-Tab
  (`WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW|WS_EX_TRANSPARENT|WS_EX_TOPMOST`), `AllowsTransparency`, per-monitor DPI.
* Animation: slide in from above the screen top edge (translate Y from `-(height+shadow)` to 0, ~300 ms,
  cubic ease-out) + fade; dwell 2.5 s measured from the LAST `Show`; slide out ~240 ms ease-in then hide.
  A new `Show` with the same `Kind`+`Id` while visible updates in place (no re-animation) and restarts the timer;
  a different layout while visible swaps content immediately (re-center) without replaying the slide-in;
  a `Show` during slide-out reverses/re-enters.

## Module ownership + public APIs

### `src/Icons.cs` + `src/Hud.cs` (+ `ui/Hud.xaml` if you want, embedded as `EdgeControl.Hud.xaml`) — HUD agent
```csharp
public static class Icons {
  public const string FontFamily = "Segoe Fluent Icons, Segoe MDL2 Assets";
  public static string Glyph(HudIcon icon);          // one-char string; "" for None
  public static HudIcon ForAction(CornerAction a);   // icon for a corner action (None → HudIcon.None)
  public static HudIcon EdgeIcon(Edge e, bool volumeOnLeft)  // optional helper
}
public sealed class HudController : IHudSink {       // UI-thread affine; Show() is safe from ANY thread
  public HudController(Settings settings);           // honours settings.HudEnabled (false → Show is a no-op)
  public void Show(HudInfo info);
  public void HideNow();
  public void Dispose();
}
public static class HudSamples { public static IList<KeyValuePair<string, HudInfo>> All(); } // for previews
```
`HudSamples.All()` lists labelled sample frames for every layout/action (Volume 69%, Display Brightness 75%,
Mute, Playback Seek, Play, Pause, Next, Previous, Dark Mode, Lock Screen, Shortcut, URL, Open App, Task View …)
using placeholder artwork null.

### `src/SystemActions.cs` (+ new files you create: `src/AudioEndpoint.cs`, `src/TickSound.cs`) — SYSTEM agent
`SystemActions : IEdgeActions, ILevels, IDisposable`, same ctor `SystemActions(Settings)`, plus
`public IHudSink Hud { get; set; }` (may be null/changed at runtime). Details in the agent prompt.

### `src/SettingsWindow.cs`, `ui/SettingsWindow.xaml`, `src/Theme.cs` — UI agent
New controller signature:
```csharp
public SettingsWindowController(Settings settings, GestureEngine engine, Func<StatusInfo> status, Action quit,
                                IHudSink hud, ILevels levels, Updater updater)
```

### `src/Updater.cs`, `build.ps1`, `VERSION` handling — UPDATER agent
```csharp
public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Installing, Error }
public sealed class Updater {
  public const string Repo = "chahat-ji/Edge-Control";
  public Updater(Settings settings, Action quitApp);
  public static string CurrentVersion { get; }       // "1.3.10" from AssemblyInformationalVersion
  public UpdateState State { get; }  public string LatestVersion { get; }  public double Progress { get; } // 0..1
  public string Message { get; }                     // ready-to-show text, never null
  public event EventHandler Changed;                 // raised on any thread
  public void CheckAsync(bool userInitiated);        // ignored when busy
  public void InstallAsync();                        // only meaningful in Available; downloads, swaps, relaunches, calls quitApp
  public void StartBackgroundChecks();               // honours settings.AutoCheckUpdates: first check ~15 s after start, then every 6 h
  public static void CleanupOldFiles();              // delete leftovers from a previous update (call at startup)
}
```
The lead wires everything in `src/App.cs` (also handles `--after-update <pid>`). Do not edit App.cs / TrayIcon.cs /
TouchpadInput.cs.

## Verification rules for everyone
Compile with your files + stubs of the others in `%TEMP%` (never stubs in `src/`), then run throwaway harnesses
that live in `%TEMP%`. Do not trigger user-visible system actions (volume/brightness changes, lock, display off,
dark mode toggle, opening apps/URLs) on this machine — the user is working on it. Screenshots of your own windows
are fine and encouraged (DPI-aware capture: call `SetProcessDPIAware` first). Report back concisely.
