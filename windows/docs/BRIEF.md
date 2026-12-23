# Edge Control for Windows — build brief (shared by all contributors)

> **Historical (round 1).** Read [BRIEF2.md](BRIEF2.md) too: it overrides this file. In particular the
> "no custom HUD" rule below is obsolete (the app now has a macOS-style HUD), and paths are now under `windows\`.

We are porting the macOS app https://github.com/chahat-ji/Edge-Control (a reference clone is at
`C:\Users\ttc4030\AppData\Local\Temp\edgecontrol-ref`, Swift sources under `Sources/`) to Windows.
The Windows app turns the edges and corners of a **Windows Precision Touchpad** into controls:

| Zone | Gesture | Action |
|---|---|---|
| Left edge (6% strip) | slide up/down | Brightness (Volume when `SwapSides`) |
| Right edge | slide up/down | Volume (Brightness when `SwapSides`) |
| Bottom edge = media strip | slide left/right | Seek (`SlideToSeek`), else fast swipe = next/prev track |
| Bottom edge | tap left third / right third | Previous / next track |
| Bottom edge | (double-)tap middle third | Play / pause |
| 4 corners (14% squares) | double-tap | Configurable `CornerAction` |

Out of scope: keyboard backlight, top edge, haptics, tick sounds, custom HUD.
**UI rule: no custom HUD.** We only use Windows' own native feedback (volume keys show the native
volume flyout, media keys show the native media flyout). Anything Windows has no native UI for
(brightness via WMI, seek) simply has no on-screen feedback.

## Toolchain — hard constraints
- No .NET SDK on this machine. We compile with the in-box compiler:
  `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` → **C# 5 only**, .NET Framework 4.8.
  - NOT allowed: string interpolation `$""`, `?.`, `??=`, `nameof`, expression-bodied members (`=>` on
    members), auto-property initializers, `out var`, tuples, pattern matching, local functions,
    `using static`, `default` literal, `throw` expressions. Lambdas, LINQ, generics, `async/await` ARE fine.
- WPF assemblies: `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\{WindowsBase,PresentationCore,PresentationFramework}.dll`, plus `System.Xaml.dll`.
- XAML cannot be compiled (no BAML). Load XAML at runtime with `System.Windows.Markup.XamlReader.Load`
  from an embedded resource. No event handlers or x:Class in XAML — wire everything in code.
- WinRT works by referencing `C:\Windows\System32\WinMetadata\Windows.Foundation.winmd`,
  `C:\Windows\System32\WinMetadata\Windows.Media.winmd` and
  `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.dll`. **Do not use `AsTask()` /
  `await` on WinRT operations** (the needed `System.Runtime.WindowsRuntime` overloads don't resolve);
  instead poll `op.Status` until it is not `AsyncStatus.Started`, then call `op.GetResults()`.
  Verified working: `GlobalSystemMediaTransportControlsSessionManager.RequestAsync()`.
- Namespace for everything: `EdgeControl`.
- **P/Invoke isolation:** there is no shared Native.cs. Every file declares its own
  `internal static class <Unique>Native { ... }` (e.g. `InputNative`, `SysNative`, `TrayNative`,
  `ThemeNative`) so files never collide. Don't declare top-level types other than those assigned to you.
- Shared contracts already exist and must not be edited: `src/Settings.cs` (enums `Corner`, `Edge`,
  `CornerAction`, class `CornerActions`, class `Settings`) and `src/Contracts.cs` (`TouchContact`,
  `IEdgeActions`, `Clock`, `StatusInfo`). Read them first.
- Target machine for testing has no touchpad (Hyper-V VM) — code must degrade gracefully
  (no exceptions when there is no touchpad, no brightness WMI, no media session).

## Compile check
Each contributor must make their files compile. Example (Git Bash; adjust file list):
```
FW=/c/Windows/Microsoft.NET/Framework64/v4.0.30319
"$FW/csc.exe" -nologo -target:library -out:"$TEMP/check.dll" \
  -r:"$FW/WPF/WindowsBase.dll" -r:"$FW/WPF/PresentationCore.dll" -r:"$FW/WPF/PresentationFramework.dll" \
  -r:"$FW/System.Xaml.dll" -r:"$FW/System.Management.dll" -r:"$FW/System.Runtime.dll" \
  -r:"C:/Windows/System32/WinMetadata/Windows.Foundation.winmd" -r:"C:/Windows/System32/WinMetadata/Windows.Media.winmd" \
  src/Settings.cs src/Contracts.cs src/YourFile.cs
```
If you depend on another module's public API (listed below) that isn't written yet, put a throwaway
stub in `%TEMP%` for the compile check — never in `src/`.

## Public API of each module (the contract between files)

### src/GestureEngine.cs (engine agent)
```csharp
public sealed class GestureEngine {
  public const float CornerZone = 0.14f;
  public GestureEngine(Settings settings, IEdgeActions actions);
  public void ProcessFrame(IList<TouchContact> contacts, bool physicalButtonDown, double now); // input thread
  public void Reset();                     // end any active touch (disabled / device removed)
  public bool IsTracking { get; }          // a touch that began in an edge/corner zone is active
  public bool CursorFrozen { get; }        // engaged slide && settings.FreezeCursor
  public bool ShouldSuppressClick(double now);
  // live snapshot for the UI preview (written on input thread, read on UI thread)
  public volatile bool PreviewTouching; public volatile float PreviewX, PreviewY;
  public volatile int PreviewEdge;         // (int)Edge of active gesture, 0 = none
  public volatile string ActivityText;     // e.g. "Volume up", "Seek +12.0s", "Task View"; null = idle
  public static Corner? ClassifyCorner(float x, float y, float zone);
  public static Edge ClassifyEdge(float x, float y, float edgeWidth, bool left, bool right, bool bottom);
  public static bool IsMovingAlongEdge(Edge edge, float dx, float dy);
}
```

### src/TouchpadInput.cs (input agent)
```csharp
public sealed class InputHost : IDisposable {
  public InputHost(Settings settings, GestureEngine engine);
  public void Start();                 // spins up the dedicated input thread
  public void ApplySettings();         // thread-safe; re-evaluates whether the mouse hook is installed
  public int TouchpadCount { get; }    // precision touchpads detected
  public event EventHandler DevicesChanged;   // raised on the input thread
  public void Dispose();
}
```

### src/SystemActions.cs (system agent)
```csharp
public sealed class SystemActions : IEdgeActions, IDisposable {
  public SystemActions(Settings settings);
  public bool? BrightnessSupported { get; }     // null until probed
  public bool? MediaSessionSupported { get; }   // null until probed
  public event EventHandler CapabilitiesChanged; // raised on a worker thread
  public void Dispose();
}
```

### src/SettingsWindow.cs + ui/SettingsWindow.xaml + src/Theme.cs (UI agent)
```csharp
public sealed class SettingsWindowController {
  public SettingsWindowController(Settings settings, GestureEngine engine, Func<StatusInfo> status, Action quit);
  public void Show();            // UI thread; creates on first call, restores + activates
  public void RefreshStatus();   // UI thread
  public void CloseForExit();    // really close (app exiting)
}
public static class Theme {      // reusable by tray menu
  public static bool IsDarkMode();          // HKCU ...\Themes\Personalize AppsUseLightTheme == 0
}
```
XAML is embedded with logical name `EdgeControl.SettingsWindow.xaml`.
The controller calls `settings.NotifyChanged()` after every user edit (App persists + applies).

### src/App.cs + src/TrayIcon.cs + build.ps1 + app.manifest + README.md (shell agent)
Entry point `EdgeControl.Program.Main`, single instance, tray icon, startup-with-Windows,
persistence (debounced `Settings.Save(Settings.DefaultPath)`), build script producing `dist/EdgeControl.exe`
and running `tests/`.
