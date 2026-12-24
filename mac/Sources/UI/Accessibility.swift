import AppKit
import SwiftUI

/// Animates only when the user has not asked macOS to reduce motion.
func withMotion(_ animation: Animation = .easeInOut(duration: 0.18), _ body: () -> Void) {
    if NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
        body()
    } else {
        withAnimation(animation, body)
    }
}

extension View {
    /// Exposes a hand-drawn slider to VoiceOver and the keyboard.
    func sliderAccessibility(label: String, value: String, step: @escaping (Double) -> Void) -> some View {
        self
            .focusable()
            .onMoveCommand { direction in
                switch direction {
                case .up, .right: step(1)
                case .down, .left: step(-1)
                @unknown default: break
                }
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(label)
            .accessibilityValue(value)
            .accessibilityAdjustableAction { direction in
                switch direction {
                case .increment: step(1)
                case .decrement: step(-1)
                @unknown default: break
                }
            }
    }
}
