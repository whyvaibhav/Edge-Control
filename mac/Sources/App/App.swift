import AppKit
import ApplicationServices
import Combine
import SwiftUI

@main
enum EdgeControlMain {
    static func main() {
        let app = NSApplication.shared
        let delegate = AppDelegate()
        app.delegate = delegate
        app.run()
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private let settings = AppSettings.shared
    private let live = LiveState.shared
    private let cursorLocker = CursorLocker()
    private let system = SystemController.shared
    private let hud = EdgeHUDController()
    let updater = UpdateChecker()

    private lazy var gestureEngine = GestureEngine(
        settings: settings,
        cursorLocker: cursorLocker,
        system: system,
        live: live,
        hud: hud
    )

    private var bridge: MultitouchBridge?
    private var trackpadWatcher: TrackpadWatcher?
    private var wakeObserver: NSObjectProtocol?
    private var statusItem: NSStatusItem?
    private var popover: NSPopover?
    private var controlWindow: NSWindow?
    private var accessibilityGuideWindow: NSWindow?
    private var settingsCancellable: AnyCancellable?
    private var lastShowMenuBarIcon = true

    func applicationDidFinishLaunching(_ notification: Notification) {
        Self.importOriginalSettings()
        NSApp.setActivationPolicy(.accessory)

        // Check Accessibility silently on launch (no abrupt system popup).
        // Users see a friendly in-app explainer with an "Open System Settings" button.
        setupMainMenu()
        checkAccessibility(prompt: false)
        refreshLevels()
        setupStatusItem()
        startTrackpadTracking()

        lastShowMenuBarIcon = settings.showMenuBarIcon
        settingsCancellable = settings.objectWillChange
            .receive(on: DispatchQueue.main)
            .sink { [weak self] _ in
                self?.syncStatusItemVisibility()
            }

        wakeObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didWakeNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            self?.bridge?.restart()
            self?.refreshLevels()
        }

        trackpadWatcher = TrackpadWatcher { [weak self] in
            // Give the new device a moment to finish starting before listing it.
            DispatchQueue.main.asyncAfter(deadline: .now() + 1) {
                self?.bridge?.restart()
            }
        }

        // Open Control Window automatically on first launch so user sees it immediately
        if !settings.didSeePermissionIntro || !settings.showMenuBarIcon {
            showControlWindow()
        }

        // Auto-show the animated Accessibility Guide once after each update when Accessibility is off.
        let buildID = AppSettings.currentBuildID
        if !AXIsProcessTrusted() && settings.lastSeenAccessibilityGuideBuild != buildID {
            settings.lastSeenAccessibilityGuideBuild = buildID
            showAccessibilityGuide()
        }

        if settings.autoCheckUpdates {
            Task { await updater.checkForUpdates(silent: true) }
        }
    }

    /// Carries preferences over from the original app's bundle identifier, once.
    private static func importOriginalSettings() {
        let defaults = UserDefaults.standard
        guard !defaults.bool(forKey: "didImportOriginalSettings") else { return }
        let old = defaults.persistentDomain(forName: "com.local.edgecontrol") ?? [:]
        for (key, value) in old where defaults.object(forKey: key) == nil {
            defaults.set(value, forKey: key)
        }
        defaults.set(true, forKey: "didImportOriginalSettings")
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        showControlWindow()
        return true
    }

    func applicationWillTerminate(_ notification: Notification) {
        cursorLocker.unlock()
        system.stopSeekHelper()
        bridge?.stop()
        if let wakeObserver {
            NSWorkspace.shared.notificationCenter.removeObserver(wakeObserver)
        }
    }

    private func setupMainMenu() {
        let mainMenu = NSMenu()
        let editMenuItem = NSMenuItem()
        let editMenu = NSMenu(title: "Edit")
        editMenu.addItem(withTitle: "Undo", action: Selector(("undo:")), keyEquivalent: "z")
        editMenu.addItem(withTitle: "Redo", action: Selector(("redo:")), keyEquivalent: "Z")
        editMenu.addItem(.separator())
        editMenu.addItem(withTitle: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        editMenu.addItem(withTitle: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        editMenu.addItem(withTitle: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        editMenu.addItem(withTitle: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        editMenuItem.submenu = editMenu
        mainMenu.addItem(editMenuItem)
        NSApp.mainMenu = mainMenu
    }

    // MARK: - Reliable AppKit Menu Bar Icon + Popover

    private func setupStatusItem() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let button = item.button {
            let img = NSImage(systemSymbolName: "rectangle.inset.filled", accessibilityDescription: "Edge Control")
            img?.isTemplate = true
            button.image = img
            button.toolTip = "Edge Control"
            button.target = self
            button.action = #selector(togglePopover(_:))
        }
        item.isVisible = settings.showMenuBarIcon
        statusItem = item

        let pop = NSPopover()
        pop.behavior = .transient
        pop.animates = true
        let hosting = NSHostingController(rootView: makePanelView(isWindow: false))
        if #available(macOS 13.0, *) {
            hosting.sizingOptions = .preferredContentSize
        }
        pop.contentViewController = hosting
        popover = pop
    }

    private func syncStatusItemVisibility() {
        let shouldShow = settings.showMenuBarIcon
        guard shouldShow != lastShowMenuBarIcon || statusItem == nil else { return }
        lastShowMenuBarIcon = shouldShow
        if statusItem == nil {
            setupStatusItem()
        }
        statusItem?.isVisible = shouldShow
        if !shouldShow {
            popover?.performClose(nil)
        }
    }

    @objc private func togglePopover(_ sender: AnyObject?) {
        guard let pop = popover, let button = statusItem?.button else { return }
        if pop.isShown {
            pop.performClose(sender)
        } else {
            checkAccessibility(prompt: false)
            refreshLevels()
            pop.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
            clampPopoverToScreen()
            DispatchQueue.main.async { [weak self] in
                self?.clampPopoverToScreen()
            }
            NSApp.activate(ignoringOtherApps: true)
        }
    }

    private func clampPopoverToScreen() {
        guard let popWindow = popover?.contentViewController?.view.window,
              let screen = statusItem?.button?.window?.screen ?? popWindow.screen ?? NSScreen.main else {
            return
        }
        let visible = screen.visibleFrame
        var frame = popWindow.frame
        let maxHeight = visible.height - 16
        if frame.height > maxHeight {
            frame.size.height = maxHeight
        }
        if frame.maxY > visible.maxY {
            frame.origin.y = visible.maxY - frame.height
        }
        if frame.minY < visible.minY {
            frame.origin.y = visible.minY
        }
        if frame.maxX > visible.maxX {
            frame.origin.x = visible.maxX - frame.width
        }
        if frame.minX < visible.minX {
            frame.origin.x = visible.minX
        }
        if frame != popWindow.frame {
            popWindow.setFrame(frame, display: true, animate: false)
        }
    }

    private func clampWindowToScreen(_ window: NSWindow) {
        guard let screen = window.screen ?? NSScreen.main else { return }
        let visible = screen.visibleFrame
        var frame = window.frame
        if frame.height > visible.height - 24 {
            frame.size.height = visible.height - 24
        }
        if frame.maxY > visible.maxY {
            frame.origin.y = visible.maxY - frame.height
        }
        if frame.minY < visible.minY {
            frame.origin.y = visible.minY
        }
        if frame != window.frame {
            window.setFrame(frame, display: true, animate: false)
        }
    }

    // MARK: - Standard Draggable, Minimizable, Background-Capable Control Window

    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if sender === accessibilityGuideWindow {
            checkAccessibility(prompt: false)
            sender.orderOut(nil)
            sender.contentViewController = nil
            accessibilityGuideWindow = nil
            return false
        }
        // Hide control window instead of quitting so Edge Control keeps running in background
        sender.orderOut(nil)
        return false
    }

    func showControlWindow() {
        popover?.performClose(nil)
        checkAccessibility(prompt: false)
        refreshLevels()

        if let window = controlWindow {
            window.level = .normal
            window.deminiaturize(nil)
            clampWindowToScreen(window)
            window.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            return
        }

        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 350, height: 590),
            styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        window.title = "Edge Control"
        window.titleVisibility = .visible
        window.titlebarAppearsTransparent = true
        window.level = .normal
        window.isOpaque = true
        window.backgroundColor = NSColor(red: 0.06, green: 0.07, blue: 0.10, alpha: 1.0)
        window.hasShadow = true
        window.isMovable = true
        window.isMovableByWindowBackground = true
        window.isReleasedWhenClosed = false
        window.delegate = self

        let hosting = NSHostingController(rootView: makePanelView(isWindow: true))
        if #available(macOS 13.0, *) {
            hosting.sizingOptions = .preferredContentSize
        }
        window.contentViewController = hosting
        window.layoutIfNeeded()
        window.center()
        clampWindowToScreen(window)
        controlWindow = window

        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    private func makePanelView(isWindow: Bool) -> some View {
        MenuBarPanelView(
            settings: settings,
            live: live,
            updater: updater,
            isWindow: isWindow,
            onRefreshPermissions: { [weak self] in self?.openAccessibilitySettings() },
            onRefreshLevels: { [weak self] in self?.refreshLevels() },
            onOpenLoginSettings: { [weak self] in self?.setOpenAtLogin($0) },
            onShowAccessibilityGuide: { [weak self] in self?.showAccessibilityGuide() }
        )
        .preferredColorScheme(settings.appearanceMode.colorScheme)
    }

    func showAccessibilityGuide() {
        popover?.performClose(nil)
        if let win = accessibilityGuideWindow {
            win.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            return
        }

        let win = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 600, height: 470),
            styleMask: [.titled, .closable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        win.title = "Device Control Access Guide"
        win.titleVisibility = .hidden
        win.titlebarAppearsTransparent = true
        win.isMovableByWindowBackground = true
        win.isReleasedWhenClosed = false
        win.delegate = self
        win.level = .floating
        win.backgroundColor = NSColor(red: 0.09, green: 0.10, blue: 0.13, alpha: 1.0)

        let view = AccessibilityGuideView(
            onOpenSettings: { [weak self] in
                self?.openAccessibilitySettings()
            },
            onClose: { [weak self] in
                self?.checkAccessibility(prompt: false)
                self?.accessibilityGuideWindow?.orderOut(nil)
                self?.accessibilityGuideWindow?.contentViewController = nil
                self?.accessibilityGuideWindow = nil
            }
        )
        let hosting = NSHostingController(rootView: view)
        if #available(macOS 13.0, *) {
            hosting.sizingOptions = .preferredContentSize
        }
        win.contentViewController = hosting
        win.layoutIfNeeded()
        win.center()
        accessibilityGuideWindow = win
        win.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    // MARK: - Permissions & Hardware

    func checkAccessibility(prompt: Bool) {
        let trusted: Bool
        if prompt {
            let options = [kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary
            trusted = AXIsProcessTrustedWithOptions(options)
        } else {
            trusted = AXIsProcessTrusted()
        }
        DispatchQueue.main.async {
            self.live.accessibilityGranted = trusted
        }
    }

    func openAccessibilitySettings() {
        checkAccessibility(prompt: true)
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility") {
            NSWorkspace.shared.open(url)
        }
    }

    func refreshLevels() {
        let vol = system.readVolume()
        let muted = system.readMuted()
        let bri = system.readBrightness()
        let key = system.readKeyLight()

        DispatchQueue.main.async {
            self.live.volumeLevel = vol
            self.live.isMuted = muted
            self.live.brightnessLevel = bri
            if let key {
                self.live.keyLightLevel = key
                self.live.keyLightAvailable = true
            } else {
                self.live.keyLightAvailable = false
            }
        }
    }

    func setOpenAtLogin(_ enabled: Bool) {
        let ok = LoginItemHelper.setEnabled(enabled)
        if !ok {
            DispatchQueue.main.async {
                self.settings.openAtLogin = LoginItemHelper.isEnabled
            }
        }
    }

    private func startTrackpadTracking() {
        let mt = MultitouchBridge { [weak self] touches, count in
            self?.gestureEngine.processFrame(touches: touches, count: count)
        }
        bridge = mt
        let started = mt.start()
        DispatchQueue.main.async {
            self.live.connectedTrackpadCount = started
        }
    }
}
