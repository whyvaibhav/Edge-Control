import AppKit
import SwiftUI

struct MenuBarPanelView: View {
    @ObservedObject var settings: AppSettings
    @ObservedObject var live: LiveState
    @ObservedObject var updater: UpdateChecker

    var isWindow: Bool = false
    var onRefreshPermissions: () -> Void
    var onRefreshLevels: () -> Void
    var onOpenLoginSettings: (Bool) -> Void
    var onShowAccessibilityGuide: () -> Void = {}

    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        ZStack {
            if reduceTransparency {
                EdgeControlTheme.background(scheme)
            } else if settings.backdropStyle == .ribbons {
                SolidBackdrop()
            } else {
                WallpaperBackdrop()
            }

            Group {
                switch live.panelRoute {
                case .main:
                    mainContent
                case .settings:
                    SettingsView(
                        settings: settings,
                        live: live,
                        updater: updater,
                        onBack: { withMotion { live.panelRoute = .main } },
                        onOpenCorners: { withMotion { live.panelRoute = .corners } },
                        onRefreshPermissions: onRefreshPermissions,
                        onOpenLoginSettings: onOpenLoginSettings,
                        onShowAccessibilityGuide: onShowAccessibilityGuide
                    )
                case .corners:
                    CornerPickerView(
                        settings: settings,
                        onBack: { withMotion { live.panelRoute = .settings } }
                    )
                }
            }
            .padding(.horizontal, 14)
            .padding(.bottom, 14)
            .padding(.top, isWindow ? 32 : 14)
        }
        .frame(width: 344)
        .frame(
            minHeight: live.panelRoute == .main ? 420 : 590,
            maxHeight: max(420, min(660, (NSScreen.main?.visibleFrame.height ?? 800) - 32)),
            alignment: .top
        )
        .onAppear {
            onRefreshLevels()
        }
    }

    private var mainContent: some View {
        VStack(spacing: 11) {
            header
            if !live.accessibilityGranted && !settings.didSeePermissionIntro {
                permissionIntroCard
            }
            Group {
                TrackpadView(
                    settings: settings,
                    live: live,
                    onCorner: { withMotion { live.panelRoute = .corners } }
                )
                .frame(height: 252)
                VStack(spacing: 8) {
                    SliderRow(
                        title: "Sensitivity",
                        valueText: String(format: "%.1f×", settings.sensitivity),
                        value: $settings.sensitivity,
                        range: 0.5...4.0
                    )
                    if settings.slideToSeek {
                        SliderRow(
                            title: "Seek range",
                            valueText: "\(Int(round(settings.seekSecondsPerSwipe)))s",
                            value: $settings.seekSecondsPerSwipe,
                            range: 20...1000
                        )
                    }
                }
            }
            .opacity(settings.isEnabled ? 1.0 : 0.42)
            .allowsHitTesting(settings.isEnabled)
            footer
        }
    }

    private var permissionIntroCard: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Image(systemName: "hand.raised.fill")
                    .font(.system(size: 12))
                    .foregroundStyle(EdgeControlTheme.accent)
                Text("Optional Accessibility Access")
                    .font(.system(size: 11.5, weight: .semibold))
                Spacer()
            }
            Text("Volume & brightness work already. Enable Accessibility to freeze the cursor, post media keys, and show the native macOS HUD.")
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
            HStack(spacing: 8) {
                Button("Open Settings") {
                    settings.didSeePermissionIntro = true
                    onRefreshPermissions()
                }
                .controlSize(.small)
                Button("Later") {
                    withMotion {
                        settings.didSeePermissionIntro = true
                    }
                }
                .buttonStyle(.plain)
                .font(.system(size: 10.5, weight: .medium))
                .foregroundStyle(.secondary)
            }
        }
        .padding(10)
        .card(cornerRadius: 14)
    }

    private var header: some View {
        HStack(spacing: 8) {
            Text("Edge Control")
                .font(.system(size: 17, weight: .semibold))
            Spacer()
            Toggle("", isOn: $settings.isEnabled)
                .labelsHidden()
                .toggleStyle(AccentSwitchStyle())
                .fixedSize()
                .accessibilityLabel("Edge Control enabled")
                .help(settings.isEnabled ? "Pause Edge Control" : "Enable Edge Control")
        }
        .padding(.horizontal, 2)
    }

    private var footer: some View {
        HStack {
            footerButton(icon: "gearshape", title: "Settings") {
                withMotion { live.panelRoute = .settings }
            }
            Spacer()
            footerButton(icon: "power", title: "Quit") {
                NSApp.terminate(nil)
            }
        }
    }

    private func footerButton(icon: String, title: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Label(title, systemImage: icon)
                .font(.system(size: 12, weight: .medium))
                .padding(.horizontal, 12)
                .frame(height: 30)
                .card(cornerRadius: 8)
        }
        .buttonStyle(.plain)
    }
}
