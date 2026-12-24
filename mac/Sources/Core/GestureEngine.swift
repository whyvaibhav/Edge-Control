import AppKit
import Foundation

public struct TouchSample {
    public let id: Int32
    public let x: Float
    public let y: Float
    public let state: MTTouchState
    public var size: Float = 0
}

/// Core single-finger edge, media strip, and corner double-tap recognizer.
/// - Zero main-thread dispatches on idle/ignored frames (0% lag).
/// - Strict edge-start locking: only fresh `makeTouch` landings inside an edge zone can trigger.
/// - Direction-along-edge gating: dragging inward cancels the touch instead of triggering.
/// - Rate-limited crisp ticks (~32 ms cooldown) so fast slides feel like distinct picker-wheel detents.
public final class GestureEngine {
    private let settings: AppSettings
    private let cursorLocker: CursorLocker
    private let system: SystemController
    private let live: LiveState
    private let hud: EdgeHUDController

    // Active single-finger gesture state
    private var trackedID: Int32 = -1
    private var ignoredID: Int32 = -1
    private var activeEdge: TrackpadEdge?
    private var peakSize: Float = 0
    private var didStep = false
    private var startX: Float = 0
    private var startY: Float = 0
    private var lastX: Float = 0
    private var lastY: Float = 0
    private var touchStartTime: TimeInterval = 0
    private var deltaAccumulator: Float = 0
    private var lastTickTime: TimeInterval = 0
    private var engagedSlide = false
    private var didSkipThisTouch = false
    private var didLockCursor = false
    private var didHitLimitThisTouch = false
    private var seekTotalSeconds: Double = 0
    private var lastKnownPlaying = false
    private var lastAccessibilityTrusted: Bool?
    private var lastKeyLightLevel: Double = 0.4

    // Double-tap tracking (corners + bottom media middle)
    private var lastCornerTap: (corner: TrackpadCorner, time: TimeInterval)?
    private var lastMediaMiddleTapTime: TimeInterval = 0

    public static let cornerZone: Float = 0.14
    private static let doubleTapInterval: TimeInterval = 0.40
    private static let tapMoveTolerance: Float = 0.06
    private static let mediaSwipeThreshold: Float = 0.14
    private static let minTickInterval: TimeInterval = 0.032

    public init(
        settings: AppSettings,
        cursorLocker: CursorLocker,
        system: SystemController,
        live: LiveState,
        hud: EdgeHUDController
    ) {
        self.settings = settings
        self.cursorLocker = cursorLocker
        self.system = system
        self.live = live
        self.hud = hud
    }

    // MARK: - Pure Testable Helpers

    public static func classifyCorner(x: Float, y: Float, zone: Float = cornerZone) -> TrackpadCorner? {
        let inLeft = x <= zone
        let inRight = x >= 1.0 - zone
        let inBottom = y <= zone
        let inTop = y >= 1.0 - zone

        if inLeft && inTop { return .topLeft }
        if inRight && inTop { return .topRight }
        if inLeft && inBottom { return .bottomLeft }
        if inRight && inBottom { return .bottomRight }
        return nil
    }

    public static func classifyEdge(
        x: Float,
        y: Float,
        edgeWidth: Float,
        activeArea: ActiveArea,
        leftEnabled: Bool,
        rightEnabled: Bool,
        topEnabled: Bool,
        bottomEnabled: Bool
    ) -> TrackpadEdge? {
        let w = max(0.02, min(0.15, edgeWidth))
        if leftEnabled && x <= w && y <= activeArea.maxStartY {
            return .left
        }
        if rightEnabled && x >= 1.0 - w && y <= activeArea.maxStartY {
            return .right
        }
        if topEnabled && y >= 1.0 - w {
            return .top
        }
        if bottomEnabled && y <= w {
            return .bottom
        }
        return nil
    }

    public static func isMovingAlongEdge(_ edge: TrackpadEdge, dx: Float, dy: Float) -> Bool {
        let adx = abs(dx)
        let ady = abs(dy)
        switch edge {
        case .left, .right:
            return ady >= adx * 1.35
        case .top, .bottom:
            return adx >= ady * 1.35
        }
    }

    public static func stepMultiplier(
        preciseSliding: Bool,
        fineControlEnabled: Bool,
        shiftHeld: Bool,
        optionHeld: Bool
    ) -> Float {
        if preciseSliding { return 0.5 }
        if fineControlEnabled && shiftHeld && optionHeld { return 0.25 }
        return 1.0
    }

    private static func currentModifierFlags() -> NSEvent.ModifierFlags {
        let cgFlags = CGEventSource.flagsState(.hidSystemState)
        var out: NSEvent.ModifierFlags = []
        if cgFlags.contains(.maskSecondaryFn) { out.insert(.function) }
        if cgFlags.contains(.maskAlternate) { out.insert(.option) }
        if cgFlags.contains(.maskShift) { out.insert(.shift) }
        if cgFlags.contains(.maskCommand) { out.insert(.command) }
        if cgFlags.contains(.maskControl) { out.insert(.control) }
        return out
    }

    public static func passesModifierGuard(_ guardMode: ModifierGuard, flags: NSEvent.ModifierFlags) -> Bool {
        switch guardMode {
        case .none: return true
        case .fn: return flags.contains(.function)
        case .option: return flags.contains(.option)
        case .fnOrOption: return flags.contains(.function) || flags.contains(.option)
        }
    }

    // MARK: - Live Multitouch Entry Point

    public func processFrame(touches: UnsafePointer<MTContact>?, count: Int32) {
        guard settings.isEnabled else {
            if trackedID != -1 { endCurrentTouch() }
            ignoredID = -1
            return
        }
        guard let touches, count > 0 else {
            if trackedID != -1 { endCurrentTouch() }
            ignoredID = -1
            return
        }

        // Count actively touching fingers on stack (zero heap allocation)
        var touchingCount: Int32 = 0
        var activeIndex: Int32 = -1
        for i in 0..<Int(count) {
            let st = MTTouchState(rawValue: touches[i].state) ?? .notTracking
            if st.isTouching {
                touchingCount += 1
                activeIndex = Int32(i)
            }
        }

        // Palm rejection: ignore multi-finger touches
        if touchingCount > 1 {
            if trackedID != -1 {
                endCurrentTouch()
            }
            ignoredID = -1
            return
        }

        // Finger lifted
        if touchingCount == 0 {
            ignoredID = -1
            if trackedID != -1 {
                handleTouchUp()
            }
            return
        }

        let c = touches[Int(activeIndex)]
        let id = c.identifier
        let state = MTTouchState(rawValue: c.state) ?? .notTracking

        // Ignore touches already disqualified (started outside edge or exceeded palm size)
        if id == ignoredID {
            return
        }

        // Palm size rejection (checked at touch-down and continuously)
        if settings.palmRejectionEnabled && PalmFilter.isPalm(
            size: c.size,
            majorAxis: c.majorAxis,
            minorAxis: c.minorAxis,
            limit: Float(settings.palmSizeThreshold)
        ) {
            if trackedID != -1 { endCurrentTouch() }
            ignoredID = id
            return
        }

        let sample = TouchSample(
            id: id,
            x: c.normalized.position.x,
            y: c.normalized.position.y,
            state: state,
            size: c.size
        )

        if trackedID == -1 {
            // Only start a gesture on a FRESH touch-down inside an edge or corner zone.
            // Prevents fingers dragged in from the center of the trackpad from triggering.
            guard sample.state == .makeTouch else {
                ignoredID = id
                return
            }
            beginTouch(sample)
        } else if sample.id == trackedID {
            continueTouch(sample)
        } else {
            endCurrentTouch()
            if sample.state == .makeTouch {
                beginTouch(sample)
            } else {
                ignoredID = id
            }
        }
    }

    private func beginTouch(_ t: TouchSample) {
        let now = ProcessInfo.processInfo.systemUptime
        let edgeWidth = Float(settings.edgeWidthPercent / 100.0)

        let edge = Self.classifyEdge(
            x: t.x,
            y: t.y,
            edgeWidth: edgeWidth,
            activeArea: settings.activeArea,
            leftEnabled: settings.leftEnabled,
            rightEnabled: settings.rightEnabled,
            topEnabled: settings.topEnabled,
            bottomEnabled: settings.bottomEnabled
        )

        let corner = settings.cornersEnabled ? Self.classifyCorner(x: t.x, y: t.y) : nil
        guard edge != nil || corner != nil else {
            ignoredID = t.id
            return
        }

        if settings.typingGuardEnabled,
           CGEventSource.secondsSinceLastEventType(.hidSystemState, eventType: .keyDown) < PalmFilter.typingCooldown {
            ignoredID = t.id
            return
        }

        trackedID = t.id
        peakSize = t.size
        didStep = false
        activeEdge = edge
        startX = t.x
        startY = t.y
        lastX = t.x
        lastY = t.y
        touchStartTime = now
        deltaAccumulator = 0
        engagedSlide = false
        didSkipThisTouch = false
        didHitLimitThisTouch = false
        seekTotalSeconds = 0

        let mediaEdge: TrackpadEdge = settings.swapTopBottom ? .top : .bottom
        if edge == mediaEdge {
            system.refreshNowPlaying()
        }
    }

    private func continueTouch(_ t: TouchSample) {
        let dx = t.x - lastX
        let dy = t.y - lastY
        lastX = t.x
        lastY = t.y
        peakSize = max(peakSize, t.size)

        guard let edge = activeEdge else { return }

        let totalDX = t.x - startX
        let totalDY = t.y - startY

        if !engagedSlide {
            let movement = max(abs(totalDX), abs(totalDY))
            if ProcessInfo.processInfo.systemUptime - touchStartTime > PalmFilter.restTimeout {
                ignoredID = trackedID
                endCurrentTouch()
                return
            }
            guard movement >= PalmFilter.engageThreshold else { return }

            let flags = Self.currentModifierFlags()
            guard Self.passesModifierGuard(settings.modifierGuard, flags: flags) else {
                ignoredID = trackedID
                endCurrentTouch()
                return
            }

            engagedSlide = true
            lastCornerTap = nil
            if settings.holdPointer {
                cursorLocker.lock(hideCursor: true)
                didLockCursor = true
            }
        }

        // Until the first step, watch for a hand rolling off. Afterwards a real
        // slide is under way and its pressure is free to vary.
        if !didStep && settings.palmRejectionEnabled && PalmFilter.isLiftingOff(size: t.size, peak: peakSize) {
            ignoredID = trackedID
            endCurrentTouch()
            return
        }

        if PalmFilter.hasLeftEdge(edge, x: t.x, y: t.y, edgeWidth: Float(settings.edgeWidthPercent / 100.0)) {
            ignoredID = trackedID
            endCurrentTouch()
            return
        }

        let flags = Self.currentModifierFlags()
        let precision = Self.stepMultiplier(
            preciseSliding: settings.preciseSliding,
            fineControlEnabled: settings.fineControlEnabled,
            shiftHeld: flags.contains(.shift),
            optionHeld: flags.contains(.option)
        )

        // Sensitivity directly controls drag distance required per step (0.5x = slow/wide, 4.0x = fast/responsive)
        let baseStep: Float = Float(0.11 / max(0.4, settings.sensitivity))

        switch edge {
        case .left:
            deltaAccumulator += dy
            processRateLimitedStep(deltaThreshold: baseStep) { up in
                let isVolume = settings.swapSides
                self.adjustControl(isVolume: isVolume, up: up, precision: precision, edge: .left)
            }

        case .right:
            deltaAccumulator += dy
            processRateLimitedStep(deltaThreshold: baseStep) { up in
                let isVolume = !settings.swapSides
                self.adjustControl(isVolume: isVolume, up: up, precision: precision, edge: .right)
            }

        case .top:
            if settings.swapTopBottom {
                handleMediaSlide(dx: dx, totalDX: totalDX, precision: precision, edge: .top)
            } else {
                deltaAccumulator += dx
                processRateLimitedStep(deltaThreshold: baseStep) { up in
                    self.adjustKeyLight(up: up, precision: precision, edge: .top)
                }
            }

        case .bottom:
            if settings.swapTopBottom {
                deltaAccumulator += dx
                processRateLimitedStep(deltaThreshold: baseStep) { up in
                    self.adjustKeyLight(up: up, precision: precision, edge: .bottom)
                }
            } else {
                handleMediaSlide(dx: dx, totalDX: totalDX, precision: precision, edge: .bottom)
            }
        }
    }

    private func handleTouchUp() {
        let now = ProcessInfo.processInfo.systemUptime
        let moved = max(abs(lastX - startX), abs(lastY - startY))
        let elapsed = now - touchStartTime

        if !engagedSlide && moved <= Self.tapMoveTolerance && elapsed < 0.30 {
            if settings.cornersEnabled, let corner = Self.classifyCorner(x: startX, y: startY) {
                if let prev = lastCornerTap, prev.corner == corner, now - prev.time <= Self.doubleTapInterval {
                    lastCornerTap = nil
                    let action = settings.action(for: corner)
                    if action != .doNothing {
                        let useNative = shouldUseNativeOSD()
                        let ok = system.executeCornerAction(
                            action,
                            corner: corner,
                            settings: settings,
                            postMediaKey: useNative
                        )
                        fireFeedbackTick()
                        handleCornerFeedback(action: action, corner: corner, succeeded: ok, useNative: useNative)
                    }
                } else {
                    lastCornerTap = (corner, now)
                }
            } else if activeEdge == (settings.swapTopBottom ? .top : .bottom),
                      (settings.swapTopBottom ? settings.topEnabled : settings.bottomEnabled) {
                handleMediaStripTap(x: startX, now: now, edge: settings.swapTopBottom ? .top : .bottom)
            }
        }

        endCurrentTouch()
    }

    public static func formatSeekOffset(_ seconds: Double) -> String {
        let sign = seconds >= 0 ? "+" : "-"
        let absSec = abs(seconds)
        if absSec >= 60 {
            let mins = Int(absSec) / 60
            let rem = Int(round(absSec)) % 60
            return String(format: "%@%dm %02ds", sign, mins, rem)
        }
        return String(format: "%@%.1fs", sign, absSec)
    }

    public static func formatClock(_ seconds: Double) -> String {
        let clamped = max(0, Int(round(seconds)))
        return String(format: "%d:%02d", clamped / 60, clamped % 60)
    }

    private func handleMediaSlide(dx: Float, totalDX: Float, precision: Float, edge: TrackpadEdge) {
        if settings.slideToSeek {
            guard abs(dx) > 0.0005 else { return }
            let rangeSeconds = max(20.0, min(1000.0, settings.seekSecondsPerSwipe))
            let deltaSeconds = Double(dx) * rangeSeconds * Double(precision)
            seekTotalSeconds += deltaSeconds
            system.seekMedia(deltaSeconds: deltaSeconds)

            let now = ProcessInfo.processInfo.systemUptime
            if now - lastTickTime >= 0.07 {
                lastTickTime = now
                fireFeedbackTick()
                let snap = system.latestNowPlaying
                let totalText = Self.formatSeekOffset(seekTotalSeconds)
                let normalized: Double
                let elapsedStr: String
                let durationStr: String
                if snap.duration > 0 {
                    normalized = max(0.0, min(1.0, snap.elapsed / snap.duration))
                    elapsedStr = Self.formatClock(snap.elapsed)
                    durationStr = Self.formatClock(snap.duration)
                } else {
                    normalized = max(0.0, min(1.0, 0.5 + (seekTotalSeconds / rangeSeconds) * 0.5))
                    elapsedStr = ""
                    durationStr = ""
                }
                let cardTitle = snap.title.isEmpty ? "Seek" : snap.title
                notifyHUD(
                    edge: edge,
                    label: cardTitle,
                    value: normalized,
                    symbol: seekTotalSeconds >= 0 ? "forward.fill" : "backward.fill",
                    kind: .seek,
                    actionText: totalText,
                    artist: snap.artist,
                    artwork: snap.artwork,
                    elapsedText: elapsedStr,
                    durationText: durationStr
                )
            }
        } else if !didSkipThisTouch {
            if abs(totalDX) >= Self.mediaSwipeThreshold {
                didSkipThisTouch = true
                let forward = totalDX > 0
                system.skipTrack(forward: forward)
                fireFeedbackTick()
                let snap = system.latestNowPlaying
                notifyHUD(
                    edge: edge,
                    label: snap.title.isEmpty ? (forward ? "Next" : "Previous") : snap.title,
                    value: forward ? 1.0 : 0.0,
                    symbol: forward ? "forward.fill" : "backward.fill",
                    kind: .media,
                    actionText: forward ? "Next" : "Previous",
                    artist: snap.artist,
                    artwork: snap.artwork
                )
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
                    self?.system.refreshNowPlaying()
                }
            }
        }
    }

    private func handleMediaStripTap(x: Float, now: TimeInterval, edge: TrackpadEdge) {
        if x < 0.34 {
            system.skipTrack(forward: false)
            fireFeedbackTick()
            let snap = system.latestNowPlaying
            notifyHUD(
                edge: edge,
                label: snap.title.isEmpty ? "Previous" : snap.title,
                value: 0.0,
                symbol: "backward.fill",
                kind: .media,
                actionText: "Previous",
                artist: snap.artist,
                artwork: snap.artwork
            )
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
                self?.system.refreshNowPlaying()
            }
        } else if x > 0.66 {
            system.skipTrack(forward: true)
            fireFeedbackTick()
            let snap = system.latestNowPlaying
            notifyHUD(
                edge: edge,
                label: snap.title.isEmpty ? "Next" : snap.title,
                value: 1.0,
                symbol: "forward.fill",
                kind: .media,
                actionText: "Next",
                artist: snap.artist,
                artwork: snap.artwork
            )
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
                self?.system.refreshNowPlaying()
            }
        } else {
            if settings.mediaDoubleTapMiddle {
                if now - lastMediaMiddleTapTime <= Self.doubleTapInterval {
                    lastMediaMiddleTapTime = 0
                    fireFeedbackTick()
                    triggerPlayPauseHUD(edge: edge, performToggle: true)
                } else {
                    lastMediaMiddleTapTime = now
                }
            } else {
                fireFeedbackTick()
                triggerPlayPauseHUD(edge: edge, performToggle: true)
            }
        }
    }

    private func triggerPlayPauseHUD(edge: TrackpadEdge?, performToggle: Bool) {
        let showSnap: (NowPlayingSnapshot) -> Void = { [weak self] snap in
            guard let self else { return }
            self.lastKnownPlaying = snap.isPlaying
            let label = snap.title.isEmpty ? (snap.isPlaying ? "Playing" : "Paused") : snap.title
            self.notifyHUD(
                edge: edge,
                label: label,
                value: snap.isPlaying ? 1.0 : 0.0,
                symbol: snap.isPlaying ? "play.fill" : "pause.fill",
                kind: .media,
                actionText: snap.isPlaying ? "Playing" : "Paused",
                artist: snap.artist,
                artwork: snap.artwork
            )
        }

        if performToggle {
            system.togglePlayPause(fallbackIsPlaying: lastKnownPlaying) { snap in
                showSnap(snap)
            }
        } else {
            system.fetchNowPlaying(fallbackIsPlaying: lastKnownPlaying) { snap in
                showSnap(snap)
            }
        }
    }

    private func endCurrentTouch() {
        if settings.slideToSeek && engagedSlide && activeEdge == (settings.swapTopBottom ? .top : .bottom) {
            system.endSeek()
        }
        if didLockCursor {
            cursorLocker.unlock()
            didLockCursor = false
        }
        trackedID = -1
        activeEdge = nil
        engagedSlide = false
        didSkipThisTouch = false
        didHitLimitThisTouch = false
        seekTotalSeconds = 0
        deltaAccumulator = 0

        DispatchQueue.main.async {
            if self.live.activeEdge != nil || self.live.activeStatusText != "Slide an edge" {
                self.live.activeEdge = nil
                self.live.activeStatusText = "Slide an edge"
            }
        }
    }

    /// Fires at most one step per cooldown window so fast slides produce crisp, distinct ticks
    /// (like an iOS picker wheel) instead of overlapping pulses.
    private func processRateLimitedStep(deltaThreshold: Float, apply: (Bool) -> Void) {
        let t = max(0.008, deltaThreshold)
        guard abs(deltaAccumulator) >= t else { return }

        let now = ProcessInfo.processInfo.systemUptime
        guard now - lastTickTime >= Self.minTickInterval else {
            // Clamp excess delta so ticks don't queue up and burst after cooldown
            deltaAccumulator = max(-t, min(t, deltaAccumulator))
            return
        }

        let up = deltaAccumulator > 0
        deltaAccumulator = 0
        lastTickTime = now
        didStep = true
        apply(up)
    }

    private func fireFeedbackTick() {
        system.performHaptic(settings.hapticStrength)
        if settings.tickSoundEnabled {
            system.playTickSound(strength: settings.hapticStrength)
        }
    }

    private func shouldUseNativeOSD() -> Bool {
        let trusted = AXIsProcessTrusted()
        if trusted != lastAccessibilityTrusted {
            lastAccessibilityTrusted = trusted
            DispatchQueue.main.async {
                self.live.accessibilityGranted = trusted
            }
        }
        return settings.hudStyle == .native && trusted
    }

    private func handleCornerFeedback(action: CornerAction, corner: TrackpadCorner, succeeded: Bool, useNative: Bool) {
        switch action {
        case .mute:
            if useNative {
                DispatchQueue.main.async {
                    self.live.activeStatusText = "Mute toggled"
                }
                return
            }
            let muted = system.readMuted()
            let label = muted ? "Muted" : "Unmuted"
            let symbol = muted ? "speaker.slash.fill" : "speaker.wave.2.fill"
            let vol = system.readVolume()
            DispatchQueue.main.async {
                self.live.isMuted = muted
                self.live.activeStatusText = label
            }
            hud.show(
                edge: .top,
                title: label,
                symbol: symbol,
                value: muted ? 0.0 : vol,
                kind: .mute,
                actionText: muted ? "0%" : "\(Int(round(vol * 100)))%"
            )

        case .screenshotSelection:
            // Keep screen unobstructed so the macOS Screenshot UI is completely clear.
            DispatchQueue.main.async {
                self.live.activeStatusText = "Screenshot"
            }

        case .customShortcut:
            let display = settings.customShortcut(for: corner)?.displayString ?? "No Shortcut"
            let status: String
            if succeeded {
                status = "Shortcut"
            } else if !AXIsProcessTrusted() {
                status = "Needs Accessibility"
            } else {
                status = "Not Set"
            }
            notifyHUD(edge: nil, label: display, value: 1.0, symbol: "command", kind: .media, actionText: status)

        case .openApp:
            let name: String
            if let path = settings.customAppPath(for: corner) {
                name = URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent
            } else {
                name = "No App"
            }
            notifyHUD(edge: nil, label: name, value: 1.0, symbol: "app.badge", kind: .media, actionText: succeeded ? "Opened" : "Not Found")

        case .openURL:
            let subtitle = settings.cornerDisplaySubtitle(for: corner)
            let label = subtitle == "Unset" ? "No URL" : subtitle
            notifyHUD(edge: nil, label: label, value: 1.0, symbol: "link", kind: .media, actionText: succeeded ? "Opened URL" : "Invalid URL")

        case .toggleDarkMode:
            notifyHUD(edge: nil, label: "Appearance", value: 1.0, symbol: "circle.lefthalf.filled", kind: .media, actionText: "Toggled")

        case .lockScreen:
            notifyHUD(edge: nil, label: "Screen", value: 1.0, symbol: "lock.fill", kind: .media, actionText: "Locked")

        case .playPause:
            triggerPlayPauseHUD(edge: nil, performToggle: false)

        default:
            notifyHUD(edge: nil, label: action.label, value: 1.0, symbol: action.symbolName, kind: .media, actionText: "Done")
        }
    }

    private func adjustControl(isVolume: Bool, up: Bool, precision: Float, edge: TrackpadEdge) {
        let wantsNative = shouldUseNativeOSD()
        let quarterStep = precision < 0.99
        let delta = (up ? 1.0 : -1.0) * (1.0 / 16.0) * Double(precision)

        if isVolume {
            let prev = system.readVolume()
            let newLevel = system.adjustVolume(by: delta, postMediaKey: wantsNative, quarterStep: quarterStep)
            let hitLimit = abs(newLevel - prev) < 0.001 && (newLevel <= 0.001 || newLevel >= 0.999)
            if hitLimit {
                if !didHitLimitThisTouch {
                    didHitLimitThisTouch = true
                    system.performLimitHaptic()
                }
            } else {
                didHitLimitThisTouch = false
                fireFeedbackTick()
            }
            let pct = Int(round(newLevel * 100))
            DispatchQueue.main.async {
                self.live.volumeLevel = newLevel
                self.live.isMuted = newLevel <= 0.001
                self.live.activeEdge = edge
                self.live.activeStatusText = "Volume \(pct)%"
            }
            if !wantsNative {
                let deviceName = system.defaultOutputDeviceName()
                hud.show(
                    edge: edge,
                    title: deviceName,
                    symbol: newLevel <= 0.001 ? "speaker.slash.fill" : "speaker.wave.2.fill",
                    value: newLevel,
                    kind: .volume
                )
            }
        } else {
            let prev = system.readBrightness()
            let newLevel = system.adjustBrightness(by: delta, postMediaKey: wantsNative, quarterStep: quarterStep)
            let hitLimit = abs(newLevel - prev) < 0.001 && (newLevel <= 0.001 || newLevel >= 0.999)
            if hitLimit {
                if !didHitLimitThisTouch {
                    didHitLimitThisTouch = true
                    system.performLimitHaptic()
                }
            } else {
                didHitLimitThisTouch = false
                fireFeedbackTick()
            }
            let pct = Int(round(newLevel * 100))
            DispatchQueue.main.async {
                self.live.brightnessLevel = newLevel
                self.live.activeEdge = edge
                self.live.activeStatusText = "Brightness \(pct)%"
            }
            if !wantsNative {
                hud.show(edge: edge, title: "Display", symbol: "sun.max.fill", value: newLevel, kind: .brightness)
            }
        }
    }

    private func adjustKeyLight(up: Bool, precision: Float, edge: TrackpadEdge) {
        let wantsNative = shouldUseNativeOSD()
        let quarterStep = precision < 0.99
        let delta = (up ? 1.0 : -1.0) * (1.0 / 16.0) * Double(precision)
        let prev = system.readKeyLight() ?? lastKeyLightLevel
        let newLevel = system.adjustKeyLight(by: delta, postMediaKey: wantsNative, quarterStep: quarterStep)
        lastKeyLightLevel = newLevel
        let hitLimit = abs(newLevel - prev) < 0.001 && (newLevel <= 0.001 || newLevel >= 0.999)
        if hitLimit {
            if !didHitLimitThisTouch {
                didHitLimitThisTouch = true
                system.performLimitHaptic()
            }
        } else {
            didHitLimitThisTouch = false
            fireFeedbackTick()
        }
        let pct = Int(round(newLevel * 100))

        DispatchQueue.main.async {
            self.live.keyLightLevel = newLevel
            self.live.activeEdge = edge
            self.live.activeStatusText = "Key light \(pct)%"
        }
        if !wantsNative {
            hud.show(edge: edge, title: "Keyboard Backlight", symbol: "light.max", value: newLevel, kind: .keyLight)
        }
    }

    private func notifyHUD(
        edge: TrackpadEdge?,
        label: String,
        value: Double,
        symbol: String? = nil,
        kind: HUDKind = .media,
        actionText: String = "",
        artist: String = "",
        artwork: NSImage? = nil,
        elapsedText: String = "",
        durationText: String = ""
    ) {
        DispatchQueue.main.async {
            self.live.activeEdge = edge
            self.live.activeStatusText = label
        }
        guard settings.hudStyle == .liquidGlass || kind == .media || kind == .seek else { return }
        hud.show(
            edge: edge ?? .top,
            title: label,
            symbol: symbol ?? "sparkles",
            value: value,
            kind: kind,
            actionText: actionText,
            artist: artist,
            artwork: artwork,
            elapsedText: elapsedText,
            durationText: durationText
        )
    }
}
