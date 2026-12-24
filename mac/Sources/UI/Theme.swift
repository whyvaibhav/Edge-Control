import AppKit
import SwiftUI

/// Flat graphite surfaces and one accent. The trackpad is the only object with presence.
enum EdgeControlTheme {
    static let accent = Color(red: 0.258, green: 0.706, blue: 1.00) // #42B4FF

    static func background(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(red: 0.078, green: 0.082, blue: 0.090) : Color(red: 0.945, green: 0.949, blue: 0.957)
    }

    static func card(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.white.opacity(0.055) : Color.white
    }

    /// The trackpad slab, a step brighter than the cards around it.
    static func pad(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color(red: 0.150, green: 0.157, blue: 0.172) : Color.white
    }

    static func hairline(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.white.opacity(0.10) : Color.black.opacity(0.10)
    }

    static func well(_ scheme: ColorScheme) -> Color {
        scheme == .dark ? Color.white.opacity(0.10) : Color.black.opacity(0.09)
    }
}

struct CardModifier: ViewModifier {
    var cornerRadius: CGFloat
    @Environment(\.colorScheme) private var scheme

    func body(content: Content) -> some View {
        content.background(
            RoundedRectangle(cornerRadius: cornerRadius, style: .continuous)
                .fill(EdgeControlTheme.card(scheme))
        )
    }
}

extension View {
    func card(cornerRadius: CGFloat = 12) -> some View {
        modifier(CardModifier(cornerRadius: cornerRadius))
    }
}

struct SolidBackdrop: View {
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        EdgeControlTheme.background(scheme)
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
                withMotion(.easeInOut(duration: 0.16)) {
                    configuration.isOn.toggle()
                }
            } label: {
                Capsule()
                    .fill(configuration.isOn ? EdgeControlTheme.accent : Color.gray.opacity(0.42))
                    .frame(width: 34, height: 20)
                    .overlay(alignment: configuration.isOn ? .trailing : .leading) {
                        Circle()
                            .fill(Color.white)
                            .frame(width: 16, height: 16)
                            .padding(2)
                    }
            }
            .buttonStyle(.plain)
        }
        .accessibilityRepresentation {
            Toggle(isOn: configuration.$isOn) { configuration.label }
        }
    }
}

/// A named value with the system slider under it.
struct SliderRow: View {
    let title: String
    let valueText: String
    @Binding var value: Double
    let range: ClosedRange<Double>

    var body: some View {
        VStack(spacing: 2) {
            HStack {
                Text(title).font(.system(size: 12, weight: .medium))
                Spacer()
                Text(valueText)
                    .font(.system(size: 12).monospacedDigit())
                    .foregroundStyle(.secondary)
            }
            .accessibilityHidden(true)
            Slider(value: $value, in: range)
                .controlSize(.small)
                .tint(EdgeControlTheme.accent)
                .accessibilityLabel(title)
                .accessibilityValue(valueText)
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
        .card()
    }
}
