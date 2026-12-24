import AppKit
import SwiftUI
import UniformTypeIdentifiers

struct SettingsView: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject var live: LiveState
    @ObservedObject var updater: UpdateChecker

    var onBack: () -> Void
    var onOpenCorners: () -> Void
    var onRefreshPermissions: () -> Void
    var onOpenLoginSettings: (Bool) -> Void
    var onShowAccessibilityGuide: () -> Void = {}

    var body: some View {
        VStack(spacing: 8) {
            HStack {
                Button(action: onBack) {
                    Image(systemName: "chevron.left")
                        .font(.system(size: 12, weight: .semibold))
                        .frame(width: 28, height: 28)
                        .glassCard(cornerRadius: 999)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Back")

                Text("Settings")
                    .font(.system(size: 15, weight: .bold))
                Spacer()
                Text("v\(updater.currentVersion)")
                    .font(.system(size: 11, design: .rounded))
                    .foregroundStyle(.secondary)
            }

            Picker("Settings section", selection: $live.settingsTab) {
                ForEach(SettingsTab.allCases) { tab in
                    Text(tab.label).tag(tab)
                }
            }
            .pickerStyle(.segmented)
            .labelsHidden()

            if live.settingsTab != .app {
                InteractiveTrackpadMap(settings: settings, live: live)
            }

            ZStack(alignment: .top) {
                ScrollView(.vertical, showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 11) {
                        switch live.settingsTab {
                        case .edges:
                        // Top quick action: Configure corners
                        Button(action: onOpenCorners) {
                            HStack(spacing: 10) {
                                Circle()
                                    .fill(EdgeControlTheme.accent)
                                    .frame(width: 26, height: 26)
                                    .overlay(
                                        Image(systemName: "viewfinder")
                                            .font(.system(size: 11.5, weight: .semibold))
                                            .foregroundStyle(.white)
                                    )
                                VStack(alignment: .leading, spacing: 1) {
                                    Text("Configure corners")
                                        .font(.system(size: 12.5, weight: .semibold))
                                    Text("4 double-tap shortcuts")
                                        .font(.system(size: 11))
                                        .foregroundStyle(.secondary)
                                }
                                Spacer()
                                Image(systemName: "chevron.right")
                                    .font(.system(size: 11, weight: .semibold))
                                    .foregroundStyle(.secondary)
                            }
                            .padding(.horizontal, 12)
                            .padding(.vertical, 9)
                            .glassCard(cornerRadius: 14)
                        }
                        .buttonStyle(.plain)

                        CapsuleSlider(
                            icon: "arrow.left.and.right",
                            title: "Edge width",
                            valueText: "\(Int(round(settings.edgeWidthPercent)))%",
                            value: $settings.edgeWidthPercent,
                            range: 2...15
                        )
                        CapsuleSlider(
                            icon: "waveform.path.ecg",
                            title: "Sensitivity",
                            valueText: String(format: "%.1f×", settings.sensitivity),
                            value: $settings.sensitivity,
                            range: 0.5...4.0
                        )

                        sectionLabel("Edges")
                        VStack(spacing: 0) {
                            toggleRow(title: "Swap sides", subtitle: "Volume left, brightness right", isOn: $settings.swapSides)
                            divider
                            toggleRow(title: "Swap top & bottom", subtitle: "Media top, key light bottom", isOn: $settings.swapTopBottom)
                            divider
                            pickerRow(title: "Active area", subtitle: "Where a slide may start") {
                                Picker("", selection: $settings.activeAreaRaw) {
                                    ForEach(ActiveArea.allCases) { area in
                                        Text(area.label).tag(area.rawValue)
                                    }
                                }
                                .labelsHidden()
                                .frame(width: 118)
                            }
                            divider
                            toggleRow(title: "Left edge", subtitle: settings.swapSides ? "Volume" : "Brightness", isOn: $settings.leftEnabled)
                            divider
                            toggleRow(title: "Right edge", subtitle: settings.swapSides ? "Brightness" : "Volume", isOn: $settings.rightEnabled)
                            divider
                            toggleRow(title: "Top edge", subtitle: settings.swapTopBottom ? "Media strip" : "Keyboard backlight", isOn: $settings.topEnabled)
                            divider
                            toggleRow(title: "Bottom edge", subtitle: settings.swapTopBottom ? "Keyboard backlight" : "Media strip", isOn: $settings.bottomEnabled)
                        }
                        .glassCard(cornerRadius: 14)

                        case .touch:
                        sectionLabel("Palm Rejection")
                        VStack(spacing: 0) {
                            toggleRow(title: "Ignore resting palm", subtitle: "Skips large or flat contacts", isOn: $settings.palmRejectionEnabled)
                            divider
                            toggleRow(title: "Ignore while typing", subtitle: "Skips touches just after a key press", isOn: $settings.typingGuardEnabled)
                            divider
                            pickerRow(title: "Modifier guard", subtitle: "Require held key") {
                                Picker("", selection: $settings.modifierGuardRaw) {
                                    ForEach(ModifierGuard.allCases) { guardMode in
                                        Text(guardMode.label).tag(guardMode.rawValue)
                                    }
                                }
                                .labelsHidden()
                                .frame(width: 118)
                            }
                        }
                        .glassCard(cornerRadius: 14)
                        if settings.palmRejectionEnabled {
                            CapsuleSlider(
                                icon: "hand.raised.fill",
                                title: "Palm size limit",
                                valueText: settings.palmSizeThreshold < 1.3 ? "Strict" : settings.palmSizeThreshold <= 2.0 ? "Normal" : "Relaxed",
                                value: $settings.palmSizeThreshold,
                                range: 0.8...3.5
                            )
                            Text("Palm still triggering? Drag toward Strict.")
                                .font(.system(size: 11))
                                .foregroundStyle(.secondary)
                                .padding(.leading, 4)
                        }

                        sectionLabel("While Sliding")
                        VStack(spacing: 0) {
                            toggleRow(title: "Hold the pointer", subtitle: "It stays put and hidden", isOn: $settings.holdPointer)
                            divider
                            toggleRow(title: "Precise sliding", subtitle: "Half-step precision by default", isOn: $settings.preciseSliding)
                            divider
                            toggleRow(title: "Fine control", subtitle: "Hold ⇧⌥ for quarter steps", isOn: $settings.fineControlEnabled)
                            divider
                            pickerRow(title: "Haptics", subtitle: "Rate-limited Force Touch tick") {
                                Picker("", selection: $settings.hapticStrengthRaw) {
                                    ForEach(HapticStrength.allCases) { h in
                                        Text(h.label).tag(h.rawValue)
                                    }
                                }
                                .labelsHidden()
                                .frame(width: 100)
                            }
                            divider
                            toggleRow(title: "Rolling tick sound", subtitle: "Subtle iOS-style click on each step", isOn: $settings.tickSoundEnabled)
                        }
                        .glassCard(cornerRadius: 14)

                        case .app:
                        sectionLabel("Media & HUD")
                        VStack(spacing: 0) {
                            toggleRow(title: "Slide to seek", subtitle: "Scrub media edge instead of skip", isOn: $settings.slideToSeek)
                            if settings.slideToSeek {
                                CapsuleSlider(
                                    icon: "arrow.left.and.right",
                                    title: "Seek range",
                                    valueText: "\(Int(round(settings.seekSecondsPerSwipe)))s",
                                    value: $settings.seekSecondsPerSwipe,
                                    range: 20...1000
                                )
                                .padding(.horizontal, 8)
                                .padding(.bottom, 8)
                            }
                            if !SystemController.hasDeveloperTools {
                                divider
                                pickerRow(title: "Song details & seek", subtitle: "Needs Apple's Command Line Tools") {
                                    Button("Install…") { SystemController.installDeveloperTools() }
                                        .controlSize(.small)
                                }
                            }
                            divider
                            toggleRow(
                                title: "Double-tap play/pause",
                                subtitle: settings.swapTopBottom ? "Middle of top edge" : "Middle of bottom edge",
                                isOn: $settings.mediaDoubleTapMiddle
                            )
                            divider
                            toggleRow(title: "Corner double-taps", subtitle: "Enable all 4 corner shortcuts", isOn: $settings.cornersEnabled)
                            divider
                            pickerRow(title: "HUD style", subtitle: "Level overlay") {
                                Picker("", selection: $settings.hudStyleRaw) {
                                    ForEach(HUDStyle.allCases) { style in
                                        Text(style.label).tag(style.rawValue)
                                    }
                                }
                                .labelsHidden()
                                .frame(width: 118)
                            }
                            divider
                            pickerRow(title: "Appearance", subtitle: "Light or dark panel") {
                                Picker("", selection: $settings.appearanceModeRaw) {
                                    ForEach(AppearanceMode.allCases) { mode in
                                        Text(mode.label).tag(mode.rawValue)
                                    }
                                }
                                .labelsHidden()
                                .frame(width: 100)
                            }
                            divider
                            pickerRow(title: "Backdrop", subtitle: "Panel background") {
                                Picker("", selection: $settings.backdropStyleRaw) {
                                    ForEach(BackdropStyle.allCases) { bg in
                                        Text(bg.label).tag(bg.rawValue)
                                    }
                                }
                                .labelsHidden()
                                .frame(width: 100)
                            }
                        }
                        .glassCard(cornerRadius: 14)

                        sectionLabel("General & Software Update")
                        VStack(spacing: 0) {
                            toggleRow(title: "Show in menu bar", subtitle: "Hide icon; reopen app to configure", isOn: $settings.showMenuBarIcon)
                            divider
                            toggleRow(
                                title: "Open at login",
                                subtitle: "Launch silently in background",
                                isOn: Binding(
                                    get: { settings.openAtLogin },
                                    set: { val in
                                        settings.openAtLogin = val
                                        onOpenLoginSettings(val)
                                    }
                                )
                            )
                            divider
                            toggleRow(title: "Automatic updates", subtitle: "Check for new versions on launch", isOn: $settings.autoCheckUpdates)
                            divider
                            HStack {
                                VStack(alignment: .leading, spacing: 1) {
                                    Text("Edge Control v\(updater.currentVersion)")
                                        .font(.system(size: 12, weight: .medium))
                                    updateStatusView
                                }
                                Spacer()
                                updateActionButton
                            }
                            .padding(.horizontal, 12)
                            .padding(.vertical, 9)
                            divider
                            HStack {
                                VStack(alignment: .leading, spacing: 1) {
                                    Text("Accessibility")
                                        .font(.system(size: 12, weight: .medium))
                                    Text(live.accessibilityGranted ? "Granted" : "Needed for pointer freeze & native HUD")
                                        .font(.system(size: 11))
                                        .foregroundStyle(.secondary)
                                }
                                Spacer()
                                Button("Guide") {
                                    onShowAccessibilityGuide()
                                }
                                .controlSize(.small)
                                Button(live.accessibilityGranted ? "Open" : "Grant") {
                                    onRefreshPermissions()
                                }
                                .controlSize(.small)
                            }
                            .padding(.horizontal, 12)
                            .padding(.vertical, 9)
                        }
                        .glassCard(cornerRadius: 14)

                        // Developer credits footer
                        VStack(spacing: 4) {
                            Text("Based on Edge Control by Chahat · MIT licence")
                                .font(.system(size: 11, weight: .medium))
                                .foregroundStyle(.secondary)
                            Link("GitHub — whyvaibhav/Edge-Control", destination: URL(string: "https://github.com/whyvaibhav/Edge-Control")!)
                                .font(.system(size: 10.5, weight: .semibold))
                                .foregroundStyle(EdgeControlTheme.accent)
                        }
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 10)
                        }
                    }
                    .padding(.top, 10)
                    .padding(.bottom, 8)
                }

                // Smooth fade separating the trackpad preview and scrolling menu
                SettingsTopFade()
            }
        }
    }

    @ViewBuilder
    private var updateStatusView: some View {
        switch updater.status {
        case .idle:
            Text("Up to date checks enabled").font(.system(size: 11)).foregroundStyle(.secondary)
        case .checking:
            Text("Checking for updates…").font(.system(size: 11)).foregroundStyle(.secondary)
        case .upToDate(let v):
            Text("You're up to date (v\(v))").font(.system(size: 11)).foregroundStyle(.green)
        case .available(let v, _, _, _, _):
            Text("Version \(v) is available").font(.system(size: 10, weight: .semibold)).foregroundStyle(EdgeControlTheme.accent)
        case .downloading(let v, let p):
            Text("Downloading \(v)… \(Int(p * 100))%").font(.system(size: 11)).foregroundStyle(.secondary)
        case .installing(let v):
            Text("Installing \(v) & relaunching…").font(.system(size: 10, weight: .semibold)).foregroundStyle(EdgeControlTheme.accent)
        case .downloaded:
            Text("Downloaded — opened in Finder").font(.system(size: 11)).foregroundStyle(.green)
        case .error(let msg):
            Text(msg).font(.system(size: 11)).foregroundStyle(.secondary)
        }
    }

    @ViewBuilder
    private var updateActionButton: some View {
        switch updater.status {
        case .available(let version, let zipURL, let dmgURL, let sha256, let pageURL):
            Button("Update") {
                Task {
                    await updater.downloadAndInstall(
                        version: version,
                        zipURL: zipURL,
                        dmgURL: dmgURL,
                        expectedSHA256: sha256,
                        fallbackPageURL: pageURL
                    )
                }
            }
            .controlSize(.small)
        case .checking, .downloading, .installing:
            ProgressView()
                .controlSize(.small)
        default:
            Button("Check") {
                Task { await updater.checkForUpdates(silent: false) }
            }
            .controlSize(.small)
        }
    }

    private func sectionLabel(_ title: String) -> some View {
        Text(title)
            .font(.system(size: 11, weight: .semibold))
            .foregroundStyle(.secondary)
            .padding(.leading, 4)
    }

    private var divider: some View {
        Divider().opacity(0.25).padding(.horizontal, 12)
    }

    private func toggleRow(title: String, subtitle: String, isOn: Binding<Bool>) -> some View {
        Toggle(isOn: isOn) {
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.system(size: 12, weight: .medium))
                Text(subtitle).font(.system(size: 11)).foregroundStyle(.secondary)
            }
        }
        .toggleStyle(AccentSwitchStyle())
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    private func pickerRow<Content: View>(title: String, subtitle: String, @ViewBuilder content: () -> Content) -> some View {
        HStack {
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.system(size: 12, weight: .medium))
                Text(subtitle).font(.system(size: 11)).foregroundStyle(.secondary)
            }
            Spacer()
            content()
                .accessibilityLabel(title)
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }
}

struct CornerPickerView: View {
    @ObservedObject var settings: AppSettings
    var onBack: () -> Void

    var body: some View {
        VStack(spacing: 10) {
            HStack {
                Button(action: onBack) {
                    Image(systemName: "chevron.left")
                        .font(.system(size: 12, weight: .semibold))
                        .frame(width: 28, height: 28)
                        .glassCard(cornerRadius: 999)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Back")

                Text("Corner Double-Taps")
                    .font(.system(size: 15, weight: .bold))
                Spacer()
            }

            Text("Double-tap any trackpad corner to trigger built-in actions, custom keyboard shortcuts, apps, or URLs.")
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .leading)

            ScrollView(.vertical, showsIndicators: false) {
                VStack(spacing: 10) {
                    ForEach(TrackpadCorner.allCases) { corner in
                        cornerCard(corner)
                    }
                }
                .padding(.bottom, 8)
            }
        }
    }

    private func cornerCard(_ corner: TrackpadCorner) -> some View {
        let current = settings.action(for: corner)
        return VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 8) {
                Image(systemName: current.symbolName)
                    .font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(EdgeControlTheme.accent)
                    .frame(width: 22)

                Text(corner.label.uppercased())
                    .font(.system(size: 10, weight: .bold))
                    .foregroundStyle(.secondary)

                Spacer()

                Picker("\(corner.label) action", selection: Binding(
                    get: { settings.action(for: corner) },
                    set: { settings.setAction($0, for: corner) }
                )) {
                    ForEach(CornerAction.allCases) { action in
                        Text(action.label).tag(action)
                    }
                }
                .labelsHidden()
                .frame(width: 132)
            }

            switch current {
            case .customShortcut:
                ShortcutRecorderRow(settings: settings, corner: corner)

            case .openApp:
                AppPickerRow(
                    appPath: settings.customAppPath(for: corner),
                    onPick: { chooseApp(for: corner) },
                    onClear: { settings.setCustomAppPath(nil, for: corner) }
                )

            case .openURL:
                HStack(spacing: 6) {
                    Image(systemName: "globe")
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                    TextField(
                        "https://example.com",
                        text: Binding(
                            get: { settings.customURL(for: corner) },
                            set: { settings.setCustomURL($0, for: corner) }
                        )
                    )
                    .textFieldStyle(.roundedBorder)
                    .font(.system(size: 11))
                }

            default:
                EmptyView()
            }
        }
        .padding(11)
        .frame(maxWidth: .infinity, alignment: .leading)
        .glassCard(cornerRadius: 14)
    }

    private func chooseApp(for corner: TrackpadCorner) {
        let panel = NSOpenPanel()
        panel.title = "Choose Application"
        panel.canChooseFiles = true
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.allowedContentTypes = [.application]
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        if panel.runModal() == .OK, let url = panel.url {
            settings.setCustomAppPath(url.path, for: corner)
        }
    }
}

private final class SlotKeyListener: ObservableObject {
    @Published var listeningSlot: Int?
    private var keyMonitor: Any?
    private var flagsMonitor: Any?

    func start(slot: Int, onToken: @escaping (String) -> Void) {
        stop()
        listeningSlot = slot

        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            if event.keyCode == 53 && event.modifierFlags.intersection([.command, .control, .option, .shift]).isEmpty {
                self?.stop()
                return nil
            }
            if let match = ShortcutKeyToken.mainKeys.first(where: { $0.keyCode == event.keyCode }) {
                onToken(match.id)
                self?.stop()
                return nil
            }
            return event
        }

        flagsMonitor = NSEvent.addLocalMonitorForEvents(matching: .flagsChanged) { [weak self] event in
            let flags = event.modifierFlags
            let id: String?
            if event.keyCode == 55 || event.keyCode == 54 {
                id = flags.contains(.command) ? "cmd" : nil
            } else if event.keyCode == 56 || event.keyCode == 60 {
                id = flags.contains(.shift) ? "shift" : nil
            } else if event.keyCode == 58 || event.keyCode == 61 {
                id = flags.contains(.option) ? "opt" : nil
            } else if event.keyCode == 59 || event.keyCode == 62 {
                id = flags.contains(.control) ? "ctrl" : nil
            } else {
                id = nil
            }
            if let id {
                onToken(id)
                self?.stop()
            }
            return event
        }
    }

    func stop() {
        listeningSlot = nil
        if let keyMonitor {
            NSEvent.removeMonitor(keyMonitor)
            self.keyMonitor = nil
        }
        if let flagsMonitor {
            NSEvent.removeMonitor(flagsMonitor)
            self.flagsMonitor = nil
        }
    }

    deinit {
        stop()
    }
}

private struct ShortcutRecorderRow: View {
    @ObservedObject var settings: AppSettings
    let corner: TrackpadCorner
    @ObservedObject private var listener = SlotKeyListener()

    private func updateSlot(_ index: Int, tokenID: String) {
        var ids = settings.shortcutSlotIDs(for: corner)
        ids[index] = tokenID
        settings.setShortcutSlotIDs(ids, for: corner)
    }

    var body: some View {
        let ids = settings.shortcutSlotIDs(for: corner)
        let saved = settings.customShortcut(for: corner)

        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 5) {
                ForEach(0..<3, id: \.self) { idx in
                    VStack(spacing: 3) {
                        Picker("", selection: Binding(
                            get: { ids[idx] },
                            set: { updateSlot(idx, tokenID: $0) }
                        )) {
                            Text("None").tag(ShortcutKeyToken.none.id)
                            Divider()
                            ForEach(ShortcutKeyToken.modifiers) { tok in
                                Text(tok.label).tag(tok.id)
                            }
                            Divider()
                            ForEach(ShortcutKeyToken.mainKeys) { tok in
                                Text(tok.label).tag(tok.id)
                            }
                        }
                        .labelsHidden()
                        .controlSize(.small)
                        .frame(maxWidth: .infinity)

                        Button {
                            if listener.listeningSlot == idx {
                                listener.stop()
                            } else {
                                listener.start(slot: idx) { tokenID in
                                    updateSlot(idx, tokenID: tokenID)
                                }
                            }
                        } label: {
                            Text(listener.listeningSlot == idx ? "Press key…" : "Detect")
                                .font(.system(size: 9.5, weight: .semibold))
                                .foregroundStyle(listener.listeningSlot == idx ? Color.red : .secondary)
                                .frame(maxWidth: .infinity)
                                .padding(.vertical, 2)
                                .background(
                                    RoundedRectangle(cornerRadius: 5, style: .continuous)
                                        .fill(listener.listeningSlot == idx ? Color.red.opacity(0.14) : Color.primary.opacity(0.06))
                                )
                        }
                        .buttonStyle(.plain)
                    }
                }
            }

            HStack(spacing: 6) {
                Text(saved != nil ? "Shortcut: \(saved!.displayString)" : "Pick up to 3 keys (modifiers + 1 key)")
                    .font(.system(size: 10.5, weight: saved != nil ? .semibold : .regular, design: .rounded))
                    .foregroundStyle(saved != nil ? EdgeControlTheme.accent : .secondary)
                    .lineLimit(1)

                Spacer(minLength: 0)

                if ids.contains(where: { $0 != ShortcutKeyToken.none.id }) {
                    Button {
                        listener.stop()
                        settings.setShortcutSlotIDs(
                            [ShortcutKeyToken.none.id, ShortcutKeyToken.none.id, ShortcutKeyToken.none.id],
                            for: corner
                        )
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.system(size: 12.5))
                            .foregroundStyle(.secondary)
                    }
                    .buttonStyle(.plain)
                    .help("Clear shortcut")
                    .accessibilityLabel("Clear shortcut")
                }
            }
        }
        .onDisappear {
            listener.stop()
        }
    }
}

private struct AppPickerRow: View {
    let appPath: String?
    var onPick: () -> Void
    var onClear: () -> Void

    var body: some View {
        HStack(spacing: 8) {
            if let path = appPath {
                Image(nsImage: NSWorkspace.shared.icon(forFile: path))
                    .resizable()
                    .frame(width: 20, height: 20)
                Text(URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent)
                    .font(.system(size: 11.5, weight: .medium))
                    .lineLimit(1)
            } else {
                Image(systemName: "app.dashed")
                    .font(.system(size: 14))
                    .foregroundStyle(.secondary)
                Text("No app selected")
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
            }

            Spacer()

            Button("Choose…", action: onPick)
                .controlSize(.small)

            if appPath != nil {
                Button(action: onClear) {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 13))
                        .foregroundStyle(.secondary)
                }
                .buttonStyle(.plain)
                .help("Clear app")
                .accessibilityLabel("Clear app")
            }
        }
    }
}
