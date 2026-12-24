import SwiftUI

/// The trackpad drawn as the control surface: each edge is the control it performs,
/// each corner is its shortcut. `compact` shows the edge strips for Settings instead.
struct TrackpadView: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject var live: LiveState
    var compact = false
    var onCorner: () -> Void = {}

    @Environment(\.colorScheme) private var scheme

    private var mediaIsTop: Bool { settings.swapTopBottom }
    private var leftIsVolume: Bool { settings.swapSides }

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            let h = geo.size.height
            ZStack {
                RoundedRectangle(cornerRadius: 22, style: .continuous)
                    .fill(EdgeControlTheme.pad(scheme))
                RoundedRectangle(cornerRadius: 22, style: .continuous)
                    .strokeBorder(EdgeControlTheme.hairline(scheme), lineWidth: 1)

                if compact {
                    edgeStrips(width: w, height: h)
                } else {
                    sideTrack(volume: leftIsVolume, enabled: settings.leftEnabled, active: live.activeEdge == .left)
                        .frame(width: 32, height: h - 100)
                        .position(x: 23, y: h / 2)
                    sideTrack(volume: !leftIsVolume, enabled: settings.rightEnabled, active: live.activeEdge == .right)
                        .frame(width: 32, height: h - 100)
                        .position(x: w - 23, y: h / 2)

                    horizontalEdge(media: mediaIsTop, enabled: settings.topEnabled)
                        .frame(width: w - 108, height: 32)
                        .position(x: w / 2, y: 23)
                    horizontalEdge(media: !mediaIsTop, enabled: settings.bottomEnabled)
                        .frame(width: w - 108, height: 32)
                        .position(x: w / 2, y: h - 23)

                    readout
                        .frame(width: w - 100)
                        .position(x: w / 2, y: h / 2)

                    if settings.cornersEnabled {
                        cornerButton(.topLeft).position(x: 23, y: 23)
                        cornerButton(.topRight).position(x: w - 23, y: 23)
                        cornerButton(.bottomLeft).position(x: 23, y: h - 23)
                        cornerButton(.bottomRight).position(x: w - 23, y: h - 23)
                    }
                }
            }
        }
    }

    // MARK: - Centre

    @ViewBuilder
    private var readout: some View {
        if !settings.isEnabled {
            Text("Paused")
                .font(.system(size: 22, weight: .semibold))
                .foregroundStyle(.secondary)
        } else if let edge = live.activeEdge, let level = level(for: edge) {
            VStack(spacing: 0) {
                Text("\(percent(level.value))%")
                    .font(.system(size: 46, weight: .semibold).monospacedDigit())
                Text(level.name)
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
            }
        } else {
            VStack(spacing: 12) {
                HStack(spacing: 24) {
                    idleLevel(volume: leftIsVolume)
                    idleLevel(volume: !leftIsVolume)
                }
                Text("Slide an edge")
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
            }
        }
    }

    private func idleLevel(volume: Bool) -> some View {
        let value = volume ? live.volumeLevel : live.brightnessLevel
        return VStack(spacing: 2) {
            Text("\(percent(value))")
                .font(.system(size: 30, weight: .semibold).monospacedDigit())
            Text(volume ? "Volume" : "Brightness")
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(volume ? "Volume" : "Brightness") \(percent(value)) percent")
    }

    private func level(for edge: TrackpadEdge) -> (name: String, value: Double)? {
        switch edge {
        case .left, .right:
            let volume = (edge == .left) == leftIsVolume
            return volume ? ("Volume", live.volumeLevel) : ("Brightness", live.brightnessLevel)
        case .top, .bottom:
            return (edge == .top) == mediaIsTop ? nil : ("Key light", live.keyLightLevel)
        }
    }

    private func percent(_ value: Double) -> Int {
        Int(round(max(0, min(1, value)) * 100))
    }

    // MARK: - Edges

    private func sideTrack(volume: Bool, enabled: Bool, active: Bool) -> some View {
        let value = max(0, min(1, volume ? live.volumeLevel : live.brightnessLevel))
        let name = volume ? "Volume" : "Brightness"
        return VStack(spacing: 6) {
            GeometryReader { geo in
                let h = max(1, geo.size.height)
                ZStack(alignment: .bottom) {
                    Capsule().fill(EdgeControlTheme.well(scheme))
                    Capsule()
                        .fill(EdgeControlTheme.accent)
                        .frame(height: max(6, h * value))
                }
                .frame(width: active ? 10 : 6)
                .frame(maxWidth: .infinity)
                .contentShape(Rectangle())
                .gesture(
                    DragGesture(minimumDistance: 0).onChanged { g in
                        set(volume: volume, to: 1 - max(0, min(1, g.location.y / h)))
                    }
                )
            }
            Image(systemName: volume ? "speaker.wave.2.fill" : "sun.max.fill")
                .font(.system(size: 10, weight: .semibold))
                .foregroundStyle(.secondary)
                .frame(height: 12)
        }
        .opacity(enabled ? 1 : 0.3)
        .sliderAccessibility(label: name, value: "\(percent(value)) percent") { direction in
            set(volume: volume, to: max(0, min(1, value + direction / 16)))
        }
    }

    private func set(volume: Bool, to newValue: Double) {
        if volume {
            SystemController.shared.setVolume(newValue)
            live.volumeLevel = newValue
        } else {
            let delta = newValue - live.brightnessLevel
            live.brightnessLevel = SystemController.shared.adjustBrightness(by: delta, postMediaKey: false)
        }
    }

    @ViewBuilder
    private func horizontalEdge(media: Bool, enabled: Bool) -> some View {
        Group {
            if media {
                HStack(spacing: 8) {
                    mediaButton("backward.fill", "Previous track") { SystemController.shared.skipTrack(forward: false) }
                    mediaButton("playpause.fill", "Play or pause") { SystemController.shared.playPause() }
                    mediaButton("forward.fill", "Next track") { SystemController.shared.skipTrack(forward: true) }
                }
            } else {
                HStack(spacing: 8) {
                    Image(systemName: "light.max")
                        .font(.system(size: 11, weight: .semibold))
                        .foregroundStyle(.secondary)
                    GeometryReader { geo in
                        ZStack(alignment: .leading) {
                            Capsule().fill(EdgeControlTheme.well(scheme))
                            Capsule()
                                .fill(EdgeControlTheme.accent)
                                .frame(width: max(6, geo.size.width * max(0, min(1, live.keyLightLevel))))
                        }
                        .frame(height: 6)
                        .frame(maxHeight: .infinity)
                    }
                }
                .accessibilityElement(children: .ignore)
                .accessibilityLabel("Keyboard light \(percent(live.keyLightLevel)) percent")
            }
        }
        .opacity(enabled ? 1 : 0.3)
    }

    private func mediaButton(_ symbol: String, _ label: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 13))
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help(label)
        .accessibilityLabel(label)
    }

    private func cornerButton(_ corner: TrackpadCorner) -> some View {
        let action = settings.action(for: corner)
        return Button(action: onCorner) {
            Image(systemName: action.symbolName)
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(action == .doNothing ? Color.secondary : Color.primary)
                .frame(width: 30, height: 30)
                .background(Circle().fill(EdgeControlTheme.well(scheme).opacity(0.7)))
        }
        .buttonStyle(.plain)
        .help("\(corner.label): \(action.label)")
        .accessibilityLabel("\(corner.label) corner")
        .accessibilityValue(action.label)
    }

    // MARK: - Settings preview

    private func edgeStrips(width w: CGFloat, height h: CGFloat) -> some View {
        // Strips are drawn to the same fraction of the pad that the engine uses.
        let fraction = CGFloat(settings.edgeWidthPercent / 100)
        let x = w * fraction
        let y = h * fraction
        let side = h * CGFloat(settings.activeArea.maxStartY)
        let on = EdgeControlTheme.accent.opacity(0.55)
        let off = EdgeControlTheme.well(scheme)
        return ZStack {
            Rectangle().fill(settings.leftEnabled ? on : off)
                .frame(width: x, height: side).position(x: x / 2, y: h - side / 2)
            Rectangle().fill(settings.rightEnabled ? on : off)
                .frame(width: x, height: side).position(x: w - x / 2, y: h - side / 2)
            Rectangle().fill(settings.topEnabled ? on : off)
                .frame(width: w, height: y).position(x: w / 2, y: y / 2)
            Rectangle().fill(settings.bottomEnabled ? on : off)
                .frame(width: w, height: y).position(x: w / 2, y: h - y / 2)
            Text("Slides start in the blue strips")
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
        }
        .clipShape(RoundedRectangle(cornerRadius: 22, style: .continuous))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Edge strips, \(Int(round(settings.edgeWidthPercent))) percent of the trackpad")
    }
}
