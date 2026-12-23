import AppKit
import QuartzCore
import SwiftUI

public enum HUDKind {
    case volume
    case brightness
    case keyLight
    case seek
    case mute
    case media
}

private final class HUDModel: ObservableObject {
    @Published var title = "Volume"
    @Published var artist = ""
    @Published var actionText = ""
    @Published var symbol = "speaker.wave.2.fill"
    @Published var value: Double = 0.5
    @Published var kind: HUDKind = .volume
    @Published var artwork: NSImage?
    @Published var elapsedText = ""
    @Published var durationText = ""
    @Published var genieProgress: CGFloat = 0 // 0 = hidden in menu bar, 1 = fully expanded

    var isMediaThumbnailCard: Bool {
        (kind == .media) && (artwork != nil || !artist.isEmpty)
    }

    var isSeekThumbnailCard: Bool {
        (kind == .seek) && (artwork != nil || !artist.isEmpty || !elapsedText.isEmpty)
    }

    var isSlider: Bool {
        switch kind {
        case .volume, .brightness, .keyLight, .seek:
            return true
        case .mute, .media:
            return false
        }
    }
}

/// GPU-accelerated macOS Dock genie-inspired warp anchored at the top-middle edge.
/// Combines a trapezoid pinch (narrowing the card toward the menu bar), vertical stretch,
/// upward pull, and smooth opacity fade.
private struct GenieWarpEffect: GeometryEffect {
    var progress: CGFloat // 0 = collapsed into top edge, 1 = resting state

    var animatableData: CGFloat {
        get { progress }
        set { progress = newValue }
    }

    func effectValue(size: CGSize) -> ProjectionTransform {
        let p = max(0.0, min(1.0, progress))
        let inv = 1.0 - p

        // Smooth S-curve feel for the pinch and scale
        let scaleX = 0.28 + 0.72 * pow(p, 0.72)
        let scaleY = 0.14 + 0.86 * p
        let translateY = -inv * (size.height * 0.65 + 24.0)

        var t = CATransform3DIdentity
        // Subtle 3D perspective so the bottom edge sweeps forward/back as it pinches upward
        t.m34 = -1.0 / 520.0

        // Move pivot to top-center
        t = CATransform3DTranslate(t, size.width * 0.5, 0, 0)
        // Tilt slightly like pulling into the menu bar
        t = CATransform3DRotate(t, inv * 0.34, 1, 0, 0)
        // Pull up toward the menu bar and pinch horizontally/vertically
        t = CATransform3DTranslate(t, 0, translateY, 0)
        t = CATransform3DScale(t, scaleX, scaleY, 1.0)
        // Restore pivot
        t = CATransform3DTranslate(t, -size.width * 0.5, 0, 0)

        return ProjectionTransform(t)
    }
}

/// Reusable click-through floating NSPanel anchored at top-middle, modeled after native macOS overlays.
/// All HUD layouts are scaled +25% for readability with a 2.5s auto-hide timer and genie-style in/out motion.
public final class EdgeHUDController {
    private static let visibleDuration: TimeInterval = 2.5
    private static let showDuration: TimeInterval = 0.34
    private static let hideDuration: TimeInterval = 0.28
    private static let panelInset: CGFloat = 24

    private var panel: NSPanel?
    private let model = HUDModel()
    private var hideWorkItem: DispatchWorkItem?
    private var orderOutWorkItem: DispatchWorkItem?
    private var presentationGeneration: UInt64 = 0

    public init() {}

    public static func topMiddleOrigin(for size: NSSize, in visibleFrame: NSRect, topPadding: CGFloat = 14) -> CGPoint {
        CGPoint(
            x: visibleFrame.midX - size.width / 2,
            y: visibleFrame.maxY - size.height - topPadding
        )
    }

    public func show(
        edge: TrackpadEdge,
        title: String,
        symbol: String,
        value: Double,
        kind: HUDKind,
        actionText: String = "",
        artist: String = "",
        artwork: NSImage? = nil,
        elapsedText: String = "",
        durationText: String = ""
    ) {
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.presentationGeneration &+= 1
            let gen = self.presentationGeneration

            self.hideWorkItem?.cancel()
            self.orderOutWorkItem?.cancel()

            self.model.title = title
            self.model.symbol = symbol
            self.model.value = max(0, min(1, value))
            self.model.kind = kind
            self.model.actionText = actionText
            self.model.artist = artist
            self.model.artwork = artwork
            self.model.elapsedText = elapsedText
            self.model.durationText = durationText

            // +25% larger dimensions across all HUD layouts
            let cardSize: NSSize
            if self.model.isSeekThumbnailCard {
                cardSize = NSSize(width: 375, height: 85)
            } else if self.model.isMediaThumbnailCard {
                cardSize = NSSize(width: 322, height: 80)
            } else if self.model.isSlider {
                cardSize = NSSize(width: 335, height: 75)
            } else {
                cardSize = NSSize(width: 155, height: 155)
            }

            let panelSize = NSSize(
                width: cardSize.width + Self.panelInset * 2,
                height: cardSize.height + Self.panelInset * 2
            )

            let panel = self.ensurePanel(size: panelSize)
            if panel.frame.size != panelSize {
                panel.setContentSize(panelSize)
            }
            self.positionTopMiddle(panel: panel)

            if !panel.isVisible {
                self.model.genieProgress = 0
                panel.alphaValue = 1
                panel.orderFrontRegardless()
            }

            withAnimation(.timingCurve(0.18, 0.92, 0.24, 1.0, duration: Self.showDuration)) {
                self.model.genieProgress = 1
            }

            let hideItem = DispatchWorkItem { [weak self, weak panel] in
                guard let self, let panel, self.presentationGeneration == gen else { return }

                withAnimation(.timingCurve(0.55, 0.0, 0.85, 0.35, duration: Self.hideDuration)) {
                    self.model.genieProgress = 0
                }

                let outItem = DispatchWorkItem { [weak self, weak panel] in
                    guard let self, let panel, self.presentationGeneration == gen else { return }
                    panel.orderOut(nil)
                    self.orderOutWorkItem = nil
                    self.hideWorkItem = nil
                }
                self.orderOutWorkItem = outItem
                DispatchQueue.main.asyncAfter(deadline: .now() + Self.hideDuration + 0.03, execute: outItem)
            }
            self.hideWorkItem = hideItem
            DispatchQueue.main.asyncAfter(deadline: .now() + Self.visibleDuration, execute: hideItem)
        }
    }

    private func ensurePanel(size: NSSize) -> NSPanel {
        if let panel { return panel }

        let p = NSPanel(
            contentRect: NSRect(origin: .zero, size: size),
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )
        p.isFloatingPanel = true
        p.level = .statusBar
        p.backgroundColor = .clear
        p.isOpaque = false
        p.hasShadow = false // SwiftUI draws the crisp shadow so it warps smoothly with the genie effect
        p.ignoresMouseEvents = true
        p.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle]
        p.contentView = NSHostingView(rootView: EdgeHUDView(model: model, inset: Self.panelInset))
        panel = p
        return p
    }

    private func positionTopMiddle(panel: NSPanel) {
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first(where: { $0.frame.contains(mouse) })
            ?? NSScreen.main
            ?? NSScreen.screens.first
        guard let screen else { return }
        // Compensate for transparent panel inset so the card rests cleanly 14 pt below the menu bar.
        let origin = Self.topMiddleOrigin(for: panel.frame.size, in: screen.visibleFrame, topPadding: 14 - Self.panelInset)
        panel.setFrameOrigin(origin)
    }
}

private struct HUDVisualEffectBackground: NSViewRepresentable {
    var cornerRadius: CGFloat

    func makeNSView(context: Context) -> NSVisualEffectView {
        let v = NSVisualEffectView()
        v.material = .hudWindow
        v.blendingMode = .behindWindow
        v.state = .active
        v.wantsLayer = true
        v.layer?.cornerRadius = cornerRadius
        v.layer?.cornerCurve = .continuous
        v.layer?.masksToBounds = true
        return v
    }

    func updateNSView(_ nsView: NSVisualEffectView, context: Context) {
        nsView.layer?.cornerRadius = cornerRadius
    }
}

private struct EdgeHUDView: View {
    @ObservedObject var model: HUDModel
    let inset: CGFloat
    @Environment(\.colorScheme) private var scheme

    private var cornerRadius: CGFloat {
        (model.isSlider || model.isMediaThumbnailCard || model.isSeekThumbnailCard) ? 20 : 30
    }

    private var primaryColor: Color {
        scheme == .dark ? Color.white.opacity(0.92) : Color.black.opacity(0.88)
    }

    private var secondaryColor: Color {
        scheme == .dark ? Color.white.opacity(0.56) : Color.black.opacity(0.54)
    }

    private var trackColor: Color {
        scheme == .dark ? Color.white.opacity(0.16) : Color.black.opacity(0.12)
    }

    private var dotColor: Color {
        scheme == .dark ? Color.white.opacity(0.24) : Color.black.opacity(0.22)
    }

    private var borderColor: Color {
        scheme == .dark ? Color.white.opacity(0.15) : Color.black.opacity(0.10)
    }

    private var tintOverlay: Color {
        scheme == .dark ? Color(white: 0.11).opacity(0.45) : Color(white: 0.96).opacity(0.45)
    }

    private var minSymbol: String {
        switch model.kind {
        case .volume: return "speaker.fill"
        case .brightness: return "sun.min.fill"
        case .keyLight: return "light.min"
        case .seek: return "backward.fill"
        default: return model.symbol
        }
    }

    private var maxSymbol: String {
        switch model.kind {
        case .volume: return "speaker.wave.3.fill"
        case .brightness: return "sun.max.fill"
        case .keyLight: return "light.max"
        case .seek: return "forward.fill"
        default: return model.symbol
        }
    }

    var body: some View {
        Group {
            if model.isSeekThumbnailCard {
                seekThumbnailBody
            } else if model.isMediaThumbnailCard {
                mediaThumbnailBody
            } else if model.isSlider {
                sliderBody
            } else {
                squareBody
            }
        }
        .background(
            ZStack {
                HUDVisualEffectBackground(cornerRadius: cornerRadius)
                RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                    .fill(tintOverlay)
            }
        )
        .overlay(
            RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                .strokeBorder(borderColor, lineWidth: 0.9)
        )
        .clipShape(RoundedRectangle(cornerRadius: cornerRadius, style: .continuous))
        .shadow(color: .black.opacity(scheme == .dark ? 0.42 : 0.18), radius: 14, y: 6)
        .modifier(GenieWarpEffect(progress: model.genieProgress))
        .opacity(Double(min(1.0, model.genieProgress * 1.45)))
        .padding(inset)
    }

    @ViewBuilder
    private func artworkView(size: CGFloat) -> some View {
        if let img = model.artwork {
            Image(nsImage: img)
                .resizable()
                .aspectRatio(contentMode: .fill)
                .frame(width: size, height: size)
                .clipShape(RoundedRectangle(cornerRadius: 12.5, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 12.5, style: .continuous)
                        .strokeBorder(Color.white.opacity(0.16), lineWidth: 0.75)
                )
        } else {
            RoundedRectangle(cornerRadius: 12.5, style: .continuous)
                .fill(Color.primary.opacity(0.12))
                .frame(width: size, height: size)
                .overlay(
                    Image(systemName: "music.note")
                        .font(.system(size: size * 0.42, weight: .semibold))
                        .foregroundStyle(secondaryColor)
                )
        }
    }

    private var seekThumbnailBody: some View {
        HStack(spacing: 15) {
            artworkView(size: 58)

            VStack(alignment: .leading, spacing: 10) {
                HStack(alignment: .firstTextBaseline, spacing: 10) {
                    Text(model.title)
                        .font(.system(size: 15, weight: .semibold))
                        .foregroundStyle(primaryColor)
                        .lineLimit(1)
                    Spacer(minLength: 0)
                    Text(model.actionText)
                        .font(.system(size: 13.5, weight: .semibold, design: .rounded))
                        .foregroundStyle(secondaryColor)
                        .monospacedDigit()
                }

                HStack(spacing: 9) {
                    if !model.elapsedText.isEmpty {
                        Text(model.elapsedText)
                            .font(.system(size: 12.5, weight: .medium, design: .rounded))
                            .foregroundStyle(secondaryColor)
                            .monospacedDigit()
                    }
                    GeometryReader { geo in
                        let w = max(1, geo.size.width)
                        ZStack(alignment: .leading) {
                            Capsule().fill(trackColor)
                            Capsule()
                                .fill(primaryColor)
                                .frame(width: model.value <= 0.001 ? 0 : max(6, w * model.value))
                        }
                    }
                    .frame(height: 5.5)
                    if !model.durationText.isEmpty {
                        Text(model.durationText)
                            .font(.system(size: 12.5, weight: .medium, design: .rounded))
                            .foregroundStyle(secondaryColor)
                            .monospacedDigit()
                    }
                }
            }
        }
        .padding(.horizontal, 15)
        .padding(.vertical, 12.5)
        .frame(width: 375, height: 85)
    }

    private var mediaThumbnailBody: some View {
        HStack(spacing: 15) {
            artworkView(size: 52)

            VStack(alignment: .leading, spacing: 3) {
                Text(model.title)
                    .font(.system(size: 15.5, weight: .semibold))
                    .foregroundStyle(primaryColor)
                    .lineLimit(1)
                let sub = model.artist.isEmpty ? model.actionText : (model.actionText.isEmpty ? model.artist : "\(model.artist) · \(model.actionText)")
                Text(sub)
                    .font(.system(size: 13.5, weight: .medium))
                    .foregroundStyle(secondaryColor)
                    .lineLimit(1)
            }

            Spacer(minLength: 0)

            RoundedRectangle(cornerRadius: 12.5, style: .continuous)
                .fill(scheme == .dark ? Color.white.opacity(0.10) : Color.black.opacity(0.07))
                .frame(width: 40, height: 40)
                .overlay(
                    Image(systemName: model.symbol)
                        .font(.system(size: 17.5, weight: .semibold))
                        .foregroundStyle(primaryColor)
                )
        }
        .padding(.horizontal, 15)
        .padding(.vertical, 12.5)
        .frame(width: 322, height: 80)
    }

    private var sliderBody: some View {
        VStack(spacing: 10) {
            HStack {
                Text(model.title)
                    .font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(secondaryColor)
                    .lineLimit(1)
                Spacer()
                if !model.actionText.isEmpty {
                    Text(model.actionText)
                        .font(.system(size: 13.5, weight: .medium, design: .rounded))
                        .foregroundStyle(secondaryColor)
                        .monospacedDigit()
                } else {
                    Text("\(Int(round(model.value * 100)))%")
                        .font(.system(size: 13.5, weight: .medium, design: .rounded))
                        .foregroundStyle(secondaryColor)
                        .monospacedDigit()
                }
            }

            HStack(spacing: 12.5) {
                Image(systemName: minSymbol)
                    .font(.system(size: model.kind == .seek ? 11 : 13.5, weight: .semibold))
                    .foregroundStyle(secondaryColor)
                    .frame(width: 17.5)

                VStack(spacing: 5) {
                    GeometryReader { geo in
                        let w = max(1, geo.size.width)
                        ZStack(alignment: .leading) {
                            Capsule().fill(trackColor)
                            Capsule()
                                .fill(primaryColor)
                                .frame(width: model.value <= 0.001 ? 0 : max(6, w * model.value))
                        }
                    }
                    .frame(height: 6)

                    if model.kind != .seek {
                        HStack(spacing: 0) {
                            ForEach(0..<16, id: \.self) { idx in
                                Circle()
                                    .fill(dotColor)
                                    .frame(width: 3.1, height: 3.1)
                                if idx < 15 {
                                    Spacer(minLength: 0)
                                }
                            }
                        }
                        .padding(.horizontal, 1.5)
                    }
                }

                Image(systemName: maxSymbol)
                    .font(.system(size: model.kind == .seek ? 11 : 16, weight: .semibold))
                    .foregroundStyle(secondaryColor)
                    .frame(width: 20)
            }
        }
        .padding(.horizontal, 20)
        .padding(.vertical, 12.5)
        .frame(width: 335, height: 75)
    }

    private var squareBody: some View {
        let isMutedState = (model.kind == .mute && model.value <= 0.001)
        return VStack(spacing: 7.5) {
            Spacer(minLength: 2)

            Image(systemName: model.symbol)
                .font(.system(size: 45, weight: .semibold))
                .foregroundStyle(primaryColor)
                .symbolRenderingMode(.hierarchical)

            Spacer(minLength: 2)

            Text(model.title)
                .font(.system(size: 15, weight: .semibold))
                .foregroundStyle(primaryColor)
                .lineLimit(1)
                .minimumScaleFactor(0.75)

            if isMutedState {
                HStack(spacing: 0) {
                    ForEach(0..<16, id: \.self) { idx in
                        RoundedRectangle(cornerRadius: 1.25, style: .continuous)
                            .fill(dotColor)
                            .frame(width: 5.5, height: 5.5)
                        if idx < 15 {
                            Spacer(minLength: 0)
                        }
                    }
                }
                .padding(.horizontal, 2.5)
                .padding(.top, 2.5)
            } else if !model.actionText.isEmpty {
                Text(model.actionText)
                    .font(.system(size: 13.5, weight: .medium))
                    .foregroundStyle(secondaryColor)
                    .lineLimit(1)
                    .minimumScaleFactor(0.75)
            }
        }
        .padding(.horizontal, 15)
        .padding(.vertical, 16)
        .frame(width: 155, height: 155)
    }
}
