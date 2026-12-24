import Foundation
import SwiftUI

public enum TrackpadEdge: String, CaseIterable, Identifiable {
    case left
    case right
    case top
    case bottom

    public var id: String { rawValue }
}

public enum TrackpadCorner: String, CaseIterable, Identifiable {
    case topLeft
    case topRight
    case bottomLeft
    case bottomRight

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .topLeft: return "Top left"
        case .topRight: return "Top right"
        case .bottomLeft: return "Bottom left"
        case .bottomRight: return "Bottom right"
        }
    }
}

public enum CornerAction: String, CaseIterable, Identifiable {
    case doNothing
    case mute
    case missionControl
    case appExpose
    case showDesktop
    case launchpad
    case lockScreen
    case screenSaver
    case toggleDarkMode
    case screenshotSelection
    case playPause
    case customShortcut
    case openApp
    case openURL

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .doNothing: return "Do nothing"
        case .mute: return "Mute sound"
        case .missionControl: return "Mission Control"
        case .appExpose: return "App Exposé"
        case .showDesktop: return "Show desktop"
        case .launchpad: return "Launchpad"
        case .lockScreen: return "Lock screen"
        case .screenSaver: return "Screen saver"
        case .toggleDarkMode: return "Dark mode"
        case .screenshotSelection: return "Screenshot"
        case .playPause: return "Play / Pause"
        case .customShortcut: return "Shortcut"
        case .openApp: return "Open app"
        case .openURL: return "Open URL"
        }
    }

    public var symbolName: String {
        switch self {
        case .doNothing: return "circle.dashed"
        case .mute: return "speaker.slash"
        case .missionControl: return "squares.leading.rectangle"
        case .appExpose: return "rectangle.3.group"
        case .showDesktop: return "menubar.dock.rectangle"
        case .launchpad: return "square.grid.3x3"
        case .lockScreen: return "lock"
        case .screenSaver: return "moon.stars"
        case .toggleDarkMode: return "circle.lefthalf.filled"
        case .screenshotSelection: return "camera.viewfinder"
        case .playPause: return "playpause"
        case .customShortcut: return "command"
        case .openApp: return "app.badge"
        case .openURL: return "link"
        }
    }
}

public struct ShortcutKeyToken: Hashable, Identifiable {
    public let id: String
    public let label: String
    public let symbol: String
    public let keyCode: UInt16?
    public let modifierFlag: UInt64?

    public var isModifier: Bool { modifierFlag != nil }

    public static let none = ShortcutKeyToken(id: "none", label: "None", symbol: "", keyCode: nil, modifierFlag: nil)

    public static let modifiers: [ShortcutKeyToken] = [
        ShortcutKeyToken(id: "ctrl", label: "⌃ Control", symbol: "⌃", keyCode: nil, modifierFlag: CGEventFlags.maskControl.rawValue),
        ShortcutKeyToken(id: "opt", label: "⌥ Option", symbol: "⌥", keyCode: nil, modifierFlag: CGEventFlags.maskAlternate.rawValue),
        ShortcutKeyToken(id: "shift", label: "⇧ Shift", symbol: "⇧", keyCode: nil, modifierFlag: CGEventFlags.maskShift.rawValue),
        ShortcutKeyToken(id: "cmd", label: "⌘ Command", symbol: "⌘", keyCode: nil, modifierFlag: CGEventFlags.maskCommand.rawValue)
    ]

    public static let mainKeys: [ShortcutKeyToken] = [
        // Letters
        ShortcutKeyToken(id: "a", label: "A", symbol: "A", keyCode: 0, modifierFlag: nil),
        ShortcutKeyToken(id: "b", label: "B", symbol: "B", keyCode: 11, modifierFlag: nil),
        ShortcutKeyToken(id: "c", label: "C", symbol: "C", keyCode: 8, modifierFlag: nil),
        ShortcutKeyToken(id: "d", label: "D", symbol: "D", keyCode: 2, modifierFlag: nil),
        ShortcutKeyToken(id: "e", label: "E", symbol: "E", keyCode: 14, modifierFlag: nil),
        ShortcutKeyToken(id: "f", label: "F", symbol: "F", keyCode: 3, modifierFlag: nil),
        ShortcutKeyToken(id: "g", label: "G", symbol: "G", keyCode: 5, modifierFlag: nil),
        ShortcutKeyToken(id: "h", label: "H", symbol: "H", keyCode: 4, modifierFlag: nil),
        ShortcutKeyToken(id: "i", label: "I", symbol: "I", keyCode: 34, modifierFlag: nil),
        ShortcutKeyToken(id: "j", label: "J", symbol: "J", keyCode: 38, modifierFlag: nil),
        ShortcutKeyToken(id: "k", label: "K", symbol: "K", keyCode: 40, modifierFlag: nil),
        ShortcutKeyToken(id: "l", label: "L", symbol: "L", keyCode: 37, modifierFlag: nil),
        ShortcutKeyToken(id: "m", label: "M", symbol: "M", keyCode: 46, modifierFlag: nil),
        ShortcutKeyToken(id: "n", label: "N", symbol: "N", keyCode: 45, modifierFlag: nil),
        ShortcutKeyToken(id: "o", label: "O", symbol: "O", keyCode: 31, modifierFlag: nil),
        ShortcutKeyToken(id: "p", label: "P", symbol: "P", keyCode: 35, modifierFlag: nil),
        ShortcutKeyToken(id: "q", label: "Q", symbol: "Q", keyCode: 12, modifierFlag: nil),
        ShortcutKeyToken(id: "r", label: "R", symbol: "R", keyCode: 15, modifierFlag: nil),
        ShortcutKeyToken(id: "s", label: "S", symbol: "S", keyCode: 1, modifierFlag: nil),
        ShortcutKeyToken(id: "t", label: "T", symbol: "T", keyCode: 17, modifierFlag: nil),
        ShortcutKeyToken(id: "u", label: "U", symbol: "U", keyCode: 32, modifierFlag: nil),
        ShortcutKeyToken(id: "v", label: "V", symbol: "V", keyCode: 9, modifierFlag: nil),
        ShortcutKeyToken(id: "w", label: "W", symbol: "W", keyCode: 13, modifierFlag: nil),
        ShortcutKeyToken(id: "x", label: "X", symbol: "X", keyCode: 7, modifierFlag: nil),
        ShortcutKeyToken(id: "y", label: "Y", symbol: "Y", keyCode: 16, modifierFlag: nil),
        ShortcutKeyToken(id: "z", label: "Z", symbol: "Z", keyCode: 6, modifierFlag: nil),
        // Digits
        ShortcutKeyToken(id: "0", label: "0", symbol: "0", keyCode: 29, modifierFlag: nil),
        ShortcutKeyToken(id: "1", label: "1", symbol: "1", keyCode: 18, modifierFlag: nil),
        ShortcutKeyToken(id: "2", label: "2", symbol: "2", keyCode: 19, modifierFlag: nil),
        ShortcutKeyToken(id: "3", label: "3", symbol: "3", keyCode: 20, modifierFlag: nil),
        ShortcutKeyToken(id: "4", label: "4", symbol: "4", keyCode: 21, modifierFlag: nil),
        ShortcutKeyToken(id: "5", label: "5", symbol: "5", keyCode: 23, modifierFlag: nil),
        ShortcutKeyToken(id: "6", label: "6", symbol: "6", keyCode: 22, modifierFlag: nil),
        ShortcutKeyToken(id: "7", label: "7", symbol: "7", keyCode: 26, modifierFlag: nil),
        ShortcutKeyToken(id: "8", label: "8", symbol: "8", keyCode: 28, modifierFlag: nil),
        ShortcutKeyToken(id: "9", label: "9", symbol: "9", keyCode: 25, modifierFlag: nil),
        // Function keys
        ShortcutKeyToken(id: "f1", label: "F1", symbol: "F1", keyCode: 122, modifierFlag: nil),
        ShortcutKeyToken(id: "f2", label: "F2", symbol: "F2", keyCode: 120, modifierFlag: nil),
        ShortcutKeyToken(id: "f3", label: "F3", symbol: "F3", keyCode: 99, modifierFlag: nil),
        ShortcutKeyToken(id: "f4", label: "F4", symbol: "F4", keyCode: 118, modifierFlag: nil),
        ShortcutKeyToken(id: "f5", label: "F5", symbol: "F5", keyCode: 96, modifierFlag: nil),
        ShortcutKeyToken(id: "f6", label: "F6", symbol: "F6", keyCode: 97, modifierFlag: nil),
        ShortcutKeyToken(id: "f7", label: "F7", symbol: "F7", keyCode: 98, modifierFlag: nil),
        ShortcutKeyToken(id: "f8", label: "F8", symbol: "F8", keyCode: 100, modifierFlag: nil),
        ShortcutKeyToken(id: "f9", label: "F9", symbol: "F9", keyCode: 101, modifierFlag: nil),
        ShortcutKeyToken(id: "f10", label: "F10", symbol: "F10", keyCode: 109, modifierFlag: nil),
        ShortcutKeyToken(id: "f11", label: "F11", symbol: "F11", keyCode: 103, modifierFlag: nil),
        ShortcutKeyToken(id: "f12", label: "F12", symbol: "F12", keyCode: 111, modifierFlag: nil),
        // Navigation & special
        ShortcutKeyToken(id: "space", label: "Space", symbol: "Space", keyCode: 49, modifierFlag: nil),
        ShortcutKeyToken(id: "return", label: "↩ Return", symbol: "↩", keyCode: 36, modifierFlag: nil),
        ShortcutKeyToken(id: "tab", label: "⇥ Tab", symbol: "⇥", keyCode: 48, modifierFlag: nil),
        ShortcutKeyToken(id: "delete", label: "⌫ Delete", symbol: "⌫", keyCode: 51, modifierFlag: nil),
        ShortcutKeyToken(id: "esc", label: "⎋ Esc", symbol: "⎋", keyCode: 53, modifierFlag: nil),
        ShortcutKeyToken(id: "left", label: "← Left", symbol: "←", keyCode: 123, modifierFlag: nil),
        ShortcutKeyToken(id: "right", label: "→ Right", symbol: "→", keyCode: 124, modifierFlag: nil),
        ShortcutKeyToken(id: "down", label: "↓ Down", symbol: "↓", keyCode: 125, modifierFlag: nil),
        ShortcutKeyToken(id: "up", label: "↑ Up", symbol: "↑", keyCode: 126, modifierFlag: nil),
        // Punctuation
        ShortcutKeyToken(id: "minus", label: "- Minus", symbol: "-", keyCode: 27, modifierFlag: nil),
        ShortcutKeyToken(id: "equal", label: "= Equal", symbol: "=", keyCode: 24, modifierFlag: nil),
        ShortcutKeyToken(id: "lbracket", label: "[ Bracket", symbol: "[", keyCode: 33, modifierFlag: nil),
        ShortcutKeyToken(id: "rbracket", label: "] Bracket", symbol: "]", keyCode: 30, modifierFlag: nil),
        ShortcutKeyToken(id: "semicolon", label: "; Semicolon", symbol: ";", keyCode: 41, modifierFlag: nil),
        ShortcutKeyToken(id: "quote", label: "' Quote", symbol: "'", keyCode: 39, modifierFlag: nil),
        ShortcutKeyToken(id: "comma", label: ", Comma", symbol: ",", keyCode: 43, modifierFlag: nil),
        ShortcutKeyToken(id: "period", label: ". Period", symbol: ".", keyCode: 47, modifierFlag: nil),
        ShortcutKeyToken(id: "slash", label: "/ Slash", symbol: "/", keyCode: 44, modifierFlag: nil)
    ]

    public static var allOptions: [ShortcutKeyToken] {
        [none] + modifiers + mainKeys
    }

    public static func token(forID id: String) -> ShortcutKeyToken {
        allOptions.first { $0.id == id } ?? none
    }
}

public struct CustomShortcut: Codable, Equatable {
    public var keyCode: UInt16
    public var modifiers: UInt64
    public var displayString: String

    public init(keyCode: UInt16, modifiers: UInt64, displayString: String) {
        self.keyCode = keyCode
        self.modifiers = modifiers
        self.displayString = displayString
    }

    /// Builds a CustomShortcut from up to 3 sequentially chosen key tokens.
    public static func from(tokens: [ShortcutKeyToken]) -> CustomShortcut? {
        let active = tokens.prefix(3).filter { $0.id != ShortcutKeyToken.none.id }
        guard !active.isEmpty else { return nil }

        var flags: CGEventFlags = []
        var mainKey: ShortcutKeyToken?

        for token in active {
            if let mod = token.modifierFlag {
                flags.insert(CGEventFlags(rawValue: mod))
            } else if mainKey == nil, token.keyCode != nil {
                mainKey = token
            }
        }

        guard let key = mainKey, let keyCode = key.keyCode else { return nil }

        var parts: [String] = []
        if flags.contains(.maskControl) { parts.append("⌃") }
        if flags.contains(.maskAlternate) { parts.append("⌥") }
        if flags.contains(.maskShift) { parts.append("⇧") }
        if flags.contains(.maskCommand) { parts.append("⌘") }
        parts.append(key.symbol)

        return CustomShortcut(
            keyCode: keyCode,
            modifiers: flags.rawValue,
            displayString: parts.joined()
        )
    }

    /// Converts a saved CustomShortcut back into up to 3 token IDs for the slot pickers.
    public func toTokenIDs() -> [String] {
        var ids: [String] = []
        let flags = CGEventFlags(rawValue: modifiers)
        if flags.contains(.maskControl) { ids.append("ctrl") }
        if flags.contains(.maskAlternate) { ids.append("opt") }
        if flags.contains(.maskShift) { ids.append("shift") }
        if flags.contains(.maskCommand) { ids.append("cmd") }
        if let keyToken = ShortcutKeyToken.mainKeys.first(where: { $0.keyCode == keyCode }) {
            ids.append(keyToken.id)
        }
        var padded = Array(ids.prefix(3))
        while padded.count < 3 {
            padded.append(ShortcutKeyToken.none.id)
        }
        return padded
    }
}

public enum HapticStrength: String, CaseIterable, Identifiable {
    case off
    case light
    case medium
    case strong

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .off: return "Off"
        case .light: return "Light"
        case .medium: return "Medium"
        case .strong: return "Strong"
        }
    }
}

public enum ActiveArea: String, CaseIterable, Identifiable {
    case whole
    case bottomThreeQuarters
    case bottomHalf
    case bottomQuarter

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .whole: return "Whole edge"
        case .bottomThreeQuarters: return "Bottom ¾"
        case .bottomHalf: return "Bottom ½"
        case .bottomQuarter: return "Bottom ¼"
        }
    }

    /// Maximum normalized Y (0 = bottom, 1 = top) where a vertical edge slide can start.
    public var maxStartY: Float {
        switch self {
        case .whole: return 1.0
        case .bottomThreeQuarters: return 0.75
        case .bottomHalf: return 0.50
        case .bottomQuarter: return 0.25
        }
    }
}

public enum ModifierGuard: String, CaseIterable, Identifiable {
    case none
    case fn
    case option
    case fnOrOption

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .none: return "None"
        case .fn: return "Fn"
        case .option: return "⌥ Option"
        case .fnOrOption: return "Fn or ⌥"
        }
    }
}

public enum HUDStyle: String, CaseIterable, Identifiable {
    case liquidGlass
    case native

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .liquidGlass: return "Liquid glass"
        case .native: return "Native macOS"
        }
    }
}

public enum AppearanceMode: String, CaseIterable, Identifiable {
    case dark
    case light
    case system

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .dark: return "Dark"
        case .light: return "Light"
        case .system: return "System"
        }
    }

    public var colorScheme: ColorScheme? {
        switch self {
        case .dark: return .dark
        case .light: return .light
        case .system: return nil
        }
    }
}

public enum BackdropStyle: String, CaseIterable, Identifiable {
    case ribbons
    case wallpaper

    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .ribbons: return "Ribbons"
        case .wallpaper: return "Wallpaper"
        }
    }
}

public final class AppSettings: ObservableObject {
    public static let shared = AppSettings()

    // Master toggle
    @AppStorage("isEnabled") public var isEnabled = true

    // Edges
    @AppStorage("leftEnabled") public var leftEnabled = true
    @AppStorage("rightEnabled") public var rightEnabled = true
    @AppStorage("topEnabled") public var topEnabled = true
    @AppStorage("bottomEnabled") public var bottomEnabled = true

    @AppStorage("edgeWidthPercent") public var edgeWidthPercent = 6.0
    @AppStorage("sensitivity") public var sensitivity = 2.0
    @AppStorage("swapSides") public var swapSides = false
    @AppStorage("swapTopBottom") public var swapTopBottom = false
    @AppStorage("activeArea") public var activeAreaRaw = ActiveArea.whole.rawValue
    @AppStorage("modifierGuard") public var modifierGuardRaw = ModifierGuard.none.rawValue

    // While sliding
    @AppStorage("holdPointer") public var holdPointer = true
    @AppStorage("fineControlEnabled") public var fineControlEnabled = true
    @AppStorage("preciseSliding") public var preciseSliding = false
    @AppStorage("hapticStrength") public var hapticStrengthRaw = HapticStrength.strong.rawValue
    @AppStorage("tickSoundEnabled") public var tickSoundEnabled = true

    // Palm & touch area
    @AppStorage("palmRejectionEnabled") public var palmRejectionEnabled = true
    @AppStorage("palmSizeThreshold") public var palmSizeThreshold = 2.0
    @AppStorage("typingGuardEnabled") public var typingGuardEnabled = true
    @AppStorage("lastHapticStrength") public var lastHapticStrengthRaw = HapticStrength.strong.rawValue

    // Media strip
    @AppStorage("slideToSeek") public var slideToSeek = false
    @AppStorage("seekSecondsPerSwipe") public var seekSecondsPerSwipe = 120.0
    @AppStorage("mediaDoubleTapMiddle") public var mediaDoubleTapMiddle = true

    // Corners
    @AppStorage("cornersEnabled") public var cornersEnabled = true
    @AppStorage("cornerTopLeft") public var cornerTopLeftRaw = CornerAction.missionControl.rawValue
    @AppStorage("cornerTopRight") public var cornerTopRightRaw = CornerAction.mute.rawValue
    @AppStorage("cornerBottomLeft") public var cornerBottomLeftRaw = CornerAction.lockScreen.rawValue
    @AppStorage("cornerBottomRight") public var cornerBottomRightRaw = CornerAction.playPause.rawValue

    // HUD & Appearance
    @AppStorage("hudStyle") public var hudStyleRaw = HUDStyle.native.rawValue
    @AppStorage("appearanceMode") public var appearanceModeRaw = AppearanceMode.dark.rawValue
    @AppStorage("backdropStyle") public var backdropStyleRaw = BackdropStyle.ribbons.rawValue

    // General & Updater
    @AppStorage("showMenuBarIcon") public var showMenuBarIcon = true
    @AppStorage("openAtLogin") public var openAtLogin = false
    @AppStorage("autoCheckUpdates") public var autoCheckUpdates = true
    @AppStorage("didSeePermissionIntro") public var didSeePermissionIntro = false
    @AppStorage("lastSeenAccessibilityGuideBuild") public var lastSeenAccessibilityGuideBuild = ""

    public static var currentBuildID: String {
        let short = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0"
        let build = Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "0"
        return "\(short)-\(build)"
    }

    public var activeArea: ActiveArea {
        get { ActiveArea(rawValue: activeAreaRaw) ?? .whole }
        set { activeAreaRaw = newValue.rawValue; objectWillChange.send() }
    }

    public var modifierGuard: ModifierGuard {
        get { ModifierGuard(rawValue: modifierGuardRaw) ?? .none }
        set { modifierGuardRaw = newValue.rawValue; objectWillChange.send() }
    }

    public var hapticStrength: HapticStrength {
        get { HapticStrength(rawValue: hapticStrengthRaw) ?? .strong }
        set { hapticStrengthRaw = newValue.rawValue; objectWillChange.send() }
    }

    /// Quick on/off that remembers the chosen strength.
    public func toggleHaptics() {
        if hapticStrength == .off {
            hapticStrength = HapticStrength(rawValue: lastHapticStrengthRaw) ?? .strong
        } else {
            lastHapticStrengthRaw = hapticStrengthRaw
            hapticStrength = .off
        }
    }

    public var hudStyle: HUDStyle {
        get { HUDStyle(rawValue: hudStyleRaw) ?? .native }
        set { hudStyleRaw = newValue.rawValue; objectWillChange.send() }
    }

    public var appearanceMode: AppearanceMode {
        get { AppearanceMode(rawValue: appearanceModeRaw) ?? .dark }
        set { appearanceModeRaw = newValue.rawValue; objectWillChange.send() }
    }

    public var backdropStyle: BackdropStyle {
        get { BackdropStyle(rawValue: backdropStyleRaw) ?? .ribbons }
        set { backdropStyleRaw = newValue.rawValue; objectWillChange.send() }
    }

    public func action(for corner: TrackpadCorner) -> CornerAction {
        let raw: String
        switch corner {
        case .topLeft: raw = cornerTopLeftRaw
        case .topRight: raw = cornerTopRightRaw
        case .bottomLeft: raw = cornerBottomLeftRaw
        case .bottomRight: raw = cornerBottomRightRaw
        }
        return CornerAction(rawValue: raw) ?? .doNothing
    }

    public func setAction(_ action: CornerAction, for corner: TrackpadCorner) {
        switch corner {
        case .topLeft: cornerTopLeftRaw = action.rawValue
        case .topRight: cornerTopRightRaw = action.rawValue
        case .bottomLeft: cornerBottomLeftRaw = action.rawValue
        case .bottomRight: cornerBottomRightRaw = action.rawValue
        }
        objectWillChange.send()
    }

    // MARK: - Per-corner Custom Action Configs

    public func shortcutSlotIDs(for corner: TrackpadCorner) -> [String] {
        let key = "cornerShortcutSlots_\(corner.rawValue)"
        if let saved = UserDefaults.standard.stringArray(forKey: key), saved.count == 3 {
            return saved
        }
        return customShortcut(for: corner)?.toTokenIDs()
            ?? [ShortcutKeyToken.none.id, ShortcutKeyToken.none.id, ShortcutKeyToken.none.id]
    }

    public func setShortcutSlotIDs(_ ids: [String], for corner: TrackpadCorner) {
        var padded = Array(ids.prefix(3))
        while padded.count < 3 {
            padded.append(ShortcutKeyToken.none.id)
        }
        UserDefaults.standard.set(padded, forKey: "cornerShortcutSlots_\(corner.rawValue)")
        let tokens = padded.map { ShortcutKeyToken.token(forID: $0) }
        setCustomShortcut(CustomShortcut.from(tokens: tokens), for: corner)
    }

    public func customShortcut(for corner: TrackpadCorner) -> CustomShortcut? {
        let key = "cornerShortcutData_\(corner.rawValue)"
        guard let data = UserDefaults.standard.data(forKey: key) else { return nil }
        return try? JSONDecoder().decode(CustomShortcut.self, from: data)
    }

    public func setCustomShortcut(_ shortcut: CustomShortcut?, for corner: TrackpadCorner) {
        let key = "cornerShortcutData_\(corner.rawValue)"
        if let shortcut, let data = try? JSONEncoder().encode(shortcut) {
            UserDefaults.standard.set(data, forKey: key)
        } else {
            UserDefaults.standard.removeObject(forKey: key)
        }
        objectWillChange.send()
    }

    public func customAppPath(for corner: TrackpadCorner) -> String? {
        let key = "cornerAppPath_\(corner.rawValue)"
        let val = UserDefaults.standard.string(forKey: key)?.trimmingCharacters(in: .whitespacesAndNewlines)
        return (val?.isEmpty == false) ? val : nil
    }

    public func setCustomAppPath(_ path: String?, for corner: TrackpadCorner) {
        let key = "cornerAppPath_\(corner.rawValue)"
        if let path, !path.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            UserDefaults.standard.set(path, forKey: key)
        } else {
            UserDefaults.standard.removeObject(forKey: key)
        }
        objectWillChange.send()
    }

    public func customURL(for corner: TrackpadCorner) -> String {
        let key = "cornerURLString_\(corner.rawValue)"
        return UserDefaults.standard.string(forKey: key) ?? ""
    }

    public func setCustomURL(_ raw: String, for corner: TrackpadCorner) {
        let key = "cornerURLString_\(corner.rawValue)"
        UserDefaults.standard.set(raw, forKey: key)
        objectWillChange.send()
    }

    private static let allowedURLSchemes: Set<String> = ["https", "http", "mailto", "tel", "shortcuts"]

    public static func normalizeURLString(_ raw: String) -> URL? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        if trimmed.contains(":") {
            guard let url = URL(string: trimmed),
                  let scheme = url.scheme?.lowercased(),
                  allowedURLSchemes.contains(scheme) else {
                return nil
            }
            return url
        }
        guard let url = URL(string: "https://\(trimmed)"),
              let scheme = url.scheme?.lowercased(),
              scheme == "https" else {
            return nil
        }
        return url
    }

    public func cornerDisplaySubtitle(for corner: TrackpadCorner) -> String {
        switch action(for: corner) {
        case .customShortcut:
            return customShortcut(for: corner)?.displayString ?? "Unset"
        case .openApp:
            if let path = customAppPath(for: corner) {
                return URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent
            }
            return "Unset"
        case .openURL:
            let raw = customURL(for: corner)
            if let url = Self.normalizeURLString(raw) {
                return url.host ?? url.absoluteString
            }
            return "Unset"
        default:
            return action(for: corner).label
        }
    }

    public init() {}
}

public enum PanelRoute {
    case main
    case settings
    case corners
}

public enum SettingsTab: String, CaseIterable, Identifiable {
    case edges, touch, app

    public var id: String { rawValue }
    public var label: String { rawValue.capitalized }
}

public final class LiveState: ObservableObject {
    public static let shared = LiveState()

    @Published public var panelRoute: PanelRoute = .main
    @Published public var settingsTab: SettingsTab = .edges

    @Published public var accessibilityGranted = false
    @Published public var volumeLevel: Double = 0.5
    @Published public var isMuted = false
    @Published public var brightnessLevel: Double = 0.6
    @Published public var keyLightLevel: Double = 0.4
    @Published public var keyLightAvailable = true
    @Published public var activeEdge: TrackpadEdge?
    @Published public var activeStatusText = "Slide an edge"
    @Published public var connectedTrackpadCount = 0

    public init() {}
}
