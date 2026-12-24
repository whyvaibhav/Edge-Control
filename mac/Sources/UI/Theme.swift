import AppKit
import SwiftUI

/// Edge Control palette: Sky/Electric Blue accent, Brightness Blue, Mint Emerald Volume, Soft Ice Key Light.
enum EdgeControlTheme {
    static let accent = Color(red: 0.258, green: 0.706, blue: 1.00)           // Sky Electric Blue #42B4FF
    static let brightnessTop = Color(red: 0.36, green: 0.78, blue: 1.00)     // Sky Blue #5CC8FF
    static let brightnessBottom = Color(red: 0.18, green: 0.49, blue: 0.96)  // Cobalt #2F7CF6
    static let volumeTop = Color(red: 0.20, green: 0.83, blue: 0.60)         // Mint Emerald #34D399
    static let volumeBottom = Color(red: 0.02, green: 0.59, blue: 0.41)      // Deep Emerald #059669
    static let keyLight = Color(red: 0.72, green: 0.88, blue: 1.00)          // Soft Ice Blue #B8E0FF

    static let obsidian = Color(red: 0.06, green: 0.07, blue: 0.10)
    static let cardDark = Color.white.opacity(0.075)
    static let cardLight = Color.black.opacity(0.055)
    static let strokeDark = Color.white.opacity(0.14)
    static let strokeLight = Color.black.opacity(0.10)
}

struct GlassCardModifier: ViewModifier {
    var cornerRadius: CGFloat = 16
    @Environment(\.colorScheme) private var scheme

    func body(content: Content) -> some View {
        content
            .background(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .fill(scheme == .dark ? EdgeControlTheme.cardDark : EdgeControlTheme.cardLight)
            )
            .overlay(
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .strokeBorder(scheme == .dark ? EdgeControlTheme.strokeDark : EdgeControlTheme.strokeLight, lineWidth: 0.8)
            )
    }
}

extension View {
    func glassCard(cornerRadius: CGFloat = 16) -> some View {
        modifier(GlassCardModifier(cornerRadius: cornerRadius))
    }
}

/// Zero-asset flowing indigo/blue/emerald ribbons backdrop.
struct RibbonsBackdrop: View {
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        ZStack {
            (scheme == .dark ? EdgeControlTheme.obsidian : Color(red: 0.95, green: 0.96, blue: 0.98))

            RadialGradient(
                colors: [
                    Color(red: 0.10, green: 0.32, blue: 0.58).opacity(scheme == .dark ? 0.52 : 0.22),
                    .clear
                ],
                center: .topLeading,
                startRadius: 10,
                endRadius: 270
            )

            RadialGradient(
                colors: [
                    Color(red: 0.06, green: 0.38, blue: 0.36).opacity(scheme == .dark ? 0.50 : 0.20),
                    .clear
                ],
                center: .bottomTrailing,
                startRadius: 10,
                endRadius: 280
            )

            RadialGradient(
                colors: [
                    Color(red: 0.14, green: 0.32, blue: 0.56).opacity(scheme == .dark ? 0.34 : 0.14),
                    .clear
                ],
                center: .center,
                startRadius: 20,
                endRadius: 220
            )
        }
    }
}

struct WallpaperBackdrop: NSViewRepresentable {
    func makeNSView(context: Context) -> NSVisualEffectView {
        let v = NSVisualEffectView()
        v.material = .hudWindow
        v.blendingMode = .behindWindow
        v.state = .active
        return v
    }

    func updateNSView(_ nsView: NSVisualEffectView, context: Context) {}
}

struct AccentSwitchStyle: ToggleStyle {
    func makeBody(configuration: Configuration) -> some View {
        HStack {
            configuration.label
            Spacer()
            Button {
                withAnimation(.easeInOut(duration: 0.16)) {
                    configuration.isOn.toggle()
                }
            } label: {
                Capsule()
                    .fill(configuration.isOn ? EdgeControlTheme.accent : Color.gray.opacity(0.42))
                    .frame(width: 36, height: 21)
                    .overlay(alignment: configuration.isOn ? .trailing : .leading) {
                        Circle()
                            .fill(Color.white)
                            .frame(width: 17, height: 17)
                            .padding(2)
                            .shadow(color: .black.opacity(0.25), radius: 1, y: 1)
                    }
            }
            .buttonStyle(.plain)
        }
        .accessibilityRepresentation {
            Toggle(isOn: configuration.$isOn) { configuration.label }
        }
    }
}

/// Interactive vertical glass slider matching the Edge Control UI.
struct VerticalGlassSlider: View {
    let value: Double
    let icon: String
    let topColor: Color
    let bottomColor: Color
    let enabled: Bool
    let active: Bool
    let label: String
    var onChange: (Double) -> Void

    @Environment(\.colorScheme) private var scheme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let clamped = max(0, min(1, value))
        VStack(spacing: 5) {
            Text("\(Int(round(clamped * 100)))")
                .font(.system(size: 10, weight: .bold, design: .rounded))
                .foregroundStyle(active ? topColor : .secondary)

            GeometryReader { geo in
                let h = max(1, geo.size.height)
                let fillH = max(12, h * clamped)
                ZStack(alignment: .bottom) {
                    Capsule()
                        .fill(scheme == .dark ? Color.white.opacity(0.08) : Color.black.opacity(0.07))
                    Capsule()
                        .fill(
                            LinearGradient(
                                colors: [topColor, bottomColor],
                                startPoint: .top,
                                endPoint: .bottom
                            )
                        )
                        .frame(height: fillH)
                        .shadow(color: topColor.opacity(active ? 0.55 : 0.25), radius: active ? 8 : 3)
                        .overlay(alignment: .top) {
                            Capsule()
                                .fill(Color.white.opacity(0.92))
                                .frame(width: 12, height: 3)
                                .padding(.top, 5)
                        }
                    Capsule()
                        .strokeBorder(scheme == .dark ? Color.white.opacity(0.16) : Color.black.opacity(0.10), lineWidth: 0.7)
                }
                .contentShape(Capsule())
                .gesture(
                    DragGesture(minimumDistance: 0)
                        .onChanged { gesture in
                            let pct = 1.0 - max(0, min(1, gesture.location.y / h))
                            onChange(pct)
                        }
                )
            }
            .frame(width: 26)

            Image(systemName: icon)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(enabled ? topColor : .secondary)
        }
        .opacity(enabled ? 1 : 0.35)
        .sliderAccessibility(label: label, value: "\(Int(round(clamped * 100))) percent") { direction in
            onChange(max(0, min(1, clamped + direction / 16)))
        }
        .scaleEffect(
            x: reduceMotion ? 1 : (active && (clamped >= 0.999 || clamped <= 0.001)) ? 0.92 : (active ? 1.04 : 1.0),
            y: reduceMotion ? 1 : (active && (clamped >= 0.999 || clamped <= 0.001)) ? 1.08 : (active ? 1.04 : 1.0),
            anchor: clamped <= 0.001 ? .top : .bottom
        )
        .animation(.spring(response: 0.24, dampingFraction: 0.46), value: active && (clamped >= 0.999 || clamped <= 0.001))
        .animation(.easeOut(duration: 0.12), value: active)
    }
}

/// Full-width scrubbable capsule slider for Sensitivity, Edge Width, and Palm Size.
struct CapsuleSlider: View {
    let icon: String
    let title: String
    let valueText: String
    @Binding var value: Double
    let range: ClosedRange<Double>

    @Environment(\.colorScheme) private var scheme

    private var normalized: Double {
        let span = range.upperBound - range.lowerBound
        guard span > 0 else { return 0 }
        return max(0, min(1, (value - range.lowerBound) / span))
    }

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            let fillW = max(14, w * normalized)
            ZStack(alignment: .leading) {
                Capsule()
                    .fill(scheme == .dark ? Color.white.opacity(0.08) : Color.black.opacity(0.06))
                // Tinted fill plus a solid underline keeps the labels readable at any value.
                Capsule()
                    .fill(EdgeControlTheme.accent.opacity(scheme == .dark ? 0.30 : 0.26))
                    .frame(width: fillW)
                    .overlay(alignment: .bottom) {
                        Capsule()
                            .fill(EdgeControlTheme.accent)
                            .frame(height: 3)
                            .padding(.horizontal, 12)
                            .padding(.bottom, 2)
                    }
                Capsule()
                    .strokeBorder(scheme == .dark ? Color.white.opacity(0.18) : Color.black.opacity(0.10), lineWidth: 0.8)

                HStack(spacing: 10) {
                    Image(systemName: icon)
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(.primary)
                    Text(title)
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(.primary)
                    Spacer()
                    Text(valueText)
                        .font(.system(size: 11, weight: .bold, design: .rounded))
                        .foregroundStyle(.primary)
                }
                .padding(.horizontal, 13)
            }
            .contentShape(Capsule())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { gesture in
                        let pct = max(0, min(1, gesture.location.x / max(1, w)))
                        value = range.lowerBound + pct * (range.upperBound - range.lowerBound)
                    }
            )
        }
        .frame(height: 34)
        .sliderAccessibility(label: title, value: valueText) { direction in
            let span = range.upperBound - range.lowerBound
            value = max(range.lowerBound, min(range.upperBound, value + direction * span / 20))
        }
    }
}

/// Unified trackpad preview shown in Settings:
/// - Exact same frosted glass fill as Home (no harsh black background).
/// - Slimmer, evenly margined sliders on all 4 edges with non-overflowing 0-100 readouts.
/// - Matching glass corner icons in all 4 corners.
/// - Continuous seamless blue inner edge glow scaling from 2% to 15% width.
struct InteractiveTrackpadMap: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject var live: LiveState
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        let edgeFrac = max(0.02, min(0.15, settings.edgeWidthPercent / 100.0))
        let glowStroke = CGFloat(5 + edgeFrac * 135)
        let leftIsVolume = settings.swapSides

        let normPalm = max(0, min(1, (settings.palmSizeThreshold - 0.8) / (3.5 - 0.8)))
        let palmDiameter: CGFloat = 18 + CGFloat(normPalm) * 38

        ZStack {
            // Same frosted glass fill as the Home trackpad card
            RoundedRectangle(cornerRadius: 20, style: .continuous)
                .fill(scheme == .dark ? EdgeControlTheme.cardDark : EdgeControlTheme.cardLight)

            // Continuous seamless bright blue inner glow around all 4 edges
            RoundedRectangle(cornerRadius: 20, style: .continuous)
                .strokeBorder(
                    EdgeControlTheme.accent.opacity(0.95),
                    lineWidth: glowStroke
                )
                .blur(radius: max(5, glowStroke * 0.45))
                .opacity(0.88)
                .clipShape(RoundedRectangle(cornerRadius: 20, style: .continuous))

            // Crisp outer hairline border
            RoundedRectangle(cornerRadius: 20, style: .continuous)
                .strokeBorder(scheme == .dark ? EdgeControlTheme.strokeDark : EdgeControlTheme.strokeLight, lineWidth: 0.9)

            // Uniform 10 pt margin layout matching Home, with slimmer bars & corner icons
            HStack(alignment: .center, spacing: 8) {
                // Left column: Top-Left corner + Left vertical slider + Bottom-Left corner
                VStack(spacing: 4) {
                    if settings.cornersEnabled {
                        cornerBadge(for: .topLeft)
                    }
                    compactVerticalSlider(
                        value: leftIsVolume ? live.volumeLevel : live.brightnessLevel,
                        icon: leftIsVolume ? "speaker.wave.2.fill" : "sun.max.fill",
                        topColor: leftIsVolume ? EdgeControlTheme.volumeTop : EdgeControlTheme.brightnessTop,
                        bottomColor: leftIsVolume ? EdgeControlTheme.volumeBottom : EdgeControlTheme.brightnessBottom,
                        enabled: settings.leftEnabled
                    )
                    if settings.cornersEnabled {
                        cornerBadge(for: .bottomLeft)
                    }
                }
                .frame(width: 24)

                // Center column: Top & Bottom bars (swappable) + palm circle
                VStack(spacing: 0) {
                    if settings.swapTopBottom {
                        compactMediaBar(enabled: settings.topEnabled)
                    } else {
                        compactKeyLightBar(enabled: settings.topEnabled)
                    }

                    Spacer(minLength: 4)

                    if settings.palmRejectionEnabled {
                        Circle()
                            .fill(EdgeControlTheme.accent.opacity(0.16))
                            .overlay(
                                Circle()
                                    .strokeBorder(Color.white.opacity(0.75), style: StrokeStyle(lineWidth: 1.0, dash: [3, 2]))
                            )
                            .frame(width: palmDiameter, height: palmDiameter)
                            .animation(.easeOut(duration: 0.14), value: palmDiameter)
                    } else {
                        Text("\(Int(round(settings.edgeWidthPercent)))% · \(settings.activeArea.label)")
                            .font(.system(size: 9.5, weight: .semibold, design: .rounded))
                            .foregroundStyle(.secondary)
                    }

                    Spacer(minLength: 4)

                    if settings.swapTopBottom {
                        compactKeyLightBar(enabled: settings.bottomEnabled)
                    } else {
                        compactMediaBar(enabled: settings.bottomEnabled)
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)

                // Right column: Top-Right corner + Right vertical slider + Bottom-Right corner
                VStack(spacing: 4) {
                    if settings.cornersEnabled {
                        cornerBadge(for: .topRight)
                    }
                    compactVerticalSlider(
                        value: leftIsVolume ? live.brightnessLevel : live.volumeLevel,
                        icon: leftIsVolume ? "sun.max.fill" : "speaker.wave.2.fill",
                        topColor: leftIsVolume ? EdgeControlTheme.brightnessTop : EdgeControlTheme.volumeTop,
                        bottomColor: leftIsVolume ? EdgeControlTheme.brightnessBottom : EdgeControlTheme.volumeBottom,
                        enabled: settings.rightEnabled
                    )
                    if settings.cornersEnabled {
                        cornerBadge(for: .bottomRight)
                    }
                }
                .frame(width: 24)
            }
            .padding(10)
        }
        .aspectRatio(5.0 / 3.0, contentMode: .fit)
        .frame(maxWidth: .infinity)
        .clipShape(RoundedRectangle(cornerRadius: 20, style: .continuous))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Trackpad layout preview")
    }

    private func compactKeyLightBar(enabled: Bool) -> some View {
        HStack(spacing: 5) {
            Image(systemName: "light.max")
                .font(.system(size: 8.5, weight: .semibold))
            Text("Key light")
                .font(.system(size: 9.5, weight: .medium))
            Spacer()
            Text("\(Int(round(live.keyLightLevel * 100)))%")
                .font(.system(size: 8.5, weight: .bold, design: .rounded))
                .foregroundStyle(.white)
                .lineLimit(1)
                .fixedSize()
        }
        .foregroundStyle(enabled ? Color.white : Color.white.opacity(0.45))
        .shadow(color: .black.opacity(0.55), radius: 2, y: 1)
        .padding(.horizontal, 10)
        .frame(maxWidth: .infinity)
        .frame(height: 22)
        .background(Capsule().fill(Color.black.opacity(0.40)))
        .overlay(Capsule().strokeBorder(Color.white.opacity(0.22), lineWidth: 0.75))
    }

    private func compactMediaBar(enabled: Bool) -> some View {
        HStack(spacing: 0) {
            Spacer()
            Image(systemName: "backward.fill").font(.system(size: 8))
            Spacer()
            Image(systemName: "play.fill").font(.system(size: 8.5))
            Spacer()
            Image(systemName: "forward.fill").font(.system(size: 8))
            Spacer()
        }
        .foregroundStyle(enabled ? Color.white : Color.white.opacity(0.45))
        .shadow(color: .black.opacity(0.55), radius: 2, y: 1)
        .frame(maxWidth: .infinity)
        .frame(height: 22)
        .background(Capsule().fill(Color.black.opacity(0.40)))
        .overlay(Capsule().strokeBorder(Color.white.opacity(0.22), lineWidth: 0.75))
    }

    private func compactVerticalSlider(
        value: Double,
        icon: String,
        topColor: Color,
        bottomColor: Color,
        enabled: Bool
    ) -> some View {
        let clamped = max(0, min(1, value))
        return VStack(spacing: 3) {
            Text("\(Int(round(clamped * 100)))")
                .font(.system(size: 9, weight: .bold, design: .rounded))
                .foregroundStyle(.white)
                .shadow(color: .black.opacity(0.75), radius: 2, y: 1)
                .lineLimit(1)
                .minimumScaleFactor(0.7)
                .frame(width: 24)

            GeometryReader { geo in
                let h = max(1, geo.size.height)
                let fillH = max(8, h * clamped)
                ZStack(alignment: .bottom) {
                    Capsule()
                        .fill(scheme == .dark ? Color.white.opacity(0.08) : Color.black.opacity(0.07))
                    Capsule()
                        .fill(
                            LinearGradient(
                                colors: [topColor, bottomColor],
                                startPoint: .top,
                                endPoint: .bottom
                            )
                        )
                        .frame(height: fillH)
                        .overlay(alignment: .top) {
                            Capsule()
                                .fill(Color.white.opacity(0.92))
                                .frame(width: 8, height: 2)
                                .padding(.top, 3)
                        }
                    Capsule()
                        .strokeBorder(scheme == .dark ? Color.white.opacity(0.16) : Color.black.opacity(0.10), lineWidth: 0.6)
                }
            }
            .frame(width: 17)

            Image(systemName: icon)
                .font(.system(size: 8.5, weight: .semibold))
                .foregroundStyle(enabled ? topColor : .secondary)
                .shadow(color: .black.opacity(0.7), radius: 2, y: 1)
        }
        .opacity(enabled ? 1 : 0.35)
    }

    private func cornerBadge(for corner: TrackpadCorner) -> some View {
        let action = settings.action(for: corner)
        return RoundedRectangle(cornerRadius: 6.5, style: .continuous)
            .fill(Color.black.opacity(action == .doNothing ? 0.32 : 0.48))
            .overlay(
                RoundedRectangle(cornerRadius: 6.5, style: .continuous)
                    .strokeBorder(Color.white.opacity(action == .doNothing ? 0.20 : 0.36), lineWidth: 0.75)
            )
            .shadow(color: .black.opacity(0.35), radius: 3, y: 1)
            .frame(width: 22, height: 22)
            .overlay(
                Image(systemName: action.symbolName)
                    .font(.system(size: 9, weight: .semibold))
                    .foregroundStyle(action == .doNothing ? Color.white.opacity(0.55) : Color.white)
                    .shadow(color: .black.opacity(0.6), radius: 1.5, y: 1)
            )
    }
}

/// Smooth translucent fade separating the pinned trackpad preview from the scrolling Settings list.
struct SettingsTopFade: View {
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        LinearGradient(
            colors: [
                (scheme == .dark ? EdgeControlTheme.obsidian : Color(red: 0.95, green: 0.96, blue: 0.98)).opacity(0.85),
                .clear
            ],
            startPoint: .top,
            endPoint: .bottom
        )
        .frame(height: 18)
        .allowsHitTesting(false)
    }
}
