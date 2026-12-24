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
                scheme == .dark ? EdgeControlTheme.obsidian : Color.white
            } else if settings.backdropStyle == .ribbons {
                RibbonsBackdrop()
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
            minHeight: live.panelRoute == .settings ? 590 : 480,
            maxHeight: max(480, min(660, (NSScreen.main?.visibleFrame.height ?? 800) - 32)),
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
                trackpadCard
                quickTileGrid
                VStack(spacing: 8) {
                    CapsuleSlider(
                        icon: "waveform.path.ecg",
                        title: "Sensitivity",
                        valueText: String(format: "%.1f×", settings.sensitivity),
                        value: $settings.sensitivity,
                        range: 0.5...4.0
                    )
                    if settings.slideToSeek {
                        CapsuleSlider(
                            icon: "arrow.left.and.right",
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
            .animation(.easeInOut(duration: 0.18), value: settings.isEnabled)
            footer
        }
    }

    private var permissionIntroCard: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Image(systemName: "hand.raised.shield.fill")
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
        .glassCard(cornerRadius: 14)
    }

    private var header: some View {
        HStack(spacing: 8) {
            Image(systemName: "rectangle.inset.filled")
                .font(.system(size: 16, weight: .semibold))
                .foregroundStyle(settings.isEnabled ? EdgeControlTheme.accent : .secondary)
            Text("Edge Control")
                .font(.system(size: 15, weight: .bold))
            Spacer()

            HStack(spacing: 5) {
                Circle()
                    .fill(settings.isEnabled ? Color.green : Color.gray)
                    .frame(width: 7, height: 7)
                Text(settings.isEnabled ? "Ready" : "Paused")
                    .font(.system(size: 10.5, weight: .semibold))
            }
            .padding(.horizontal, 9)
            .padding(.vertical, 5)
            .glassCard(cornerRadius: 999)

            Toggle("", isOn: $settings.isEnabled)
                .labelsHidden()
                .toggleStyle(AccentSwitchStyle())
                .fixedSize()
                .accessibilityLabel("Edge Control enabled")
                .help(settings.isEnabled ? "Pause Edge Control" : "Enable Edge Control")
        }
    }

    private var trackpadCard: some View {
        let leftIsVolume = settings.swapSides

        return HStack(spacing: 12) {
            VerticalGlassSlider(
                value: leftIsVolume ? live.volumeLevel : live.brightnessLevel,
                icon: leftIsVolume ? "speaker.wave.2.fill" : "sun.max.fill",
                topColor: leftIsVolume ? EdgeControlTheme.volumeTop : EdgeControlTheme.brightnessTop,
                bottomColor: leftIsVolume ? EdgeControlTheme.volumeBottom : EdgeControlTheme.brightnessBottom,
                enabled: settings.leftEnabled,
                active: live.activeEdge == .left,
                label: leftIsVolume ? "Volume" : "Brightness"
            ) { newVal in
                if leftIsVolume {
                    SystemController.shared.setVolume(newVal)
                    live.volumeLevel = newVal
                } else {
                    let delta = newVal - live.brightnessLevel
                    live.brightnessLevel = SystemController.shared.adjustBrightness(by: delta, postMediaKey: false)
                }
            }

            VStack(spacing: 10) {
                if settings.swapTopBottom {
                    mediaStripPill(enabled: settings.topEnabled)
                    Spacer()
                    Text(settings.isEnabled ? live.activeStatusText : "Edge Control is paused")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                    Spacer()
                    keyLightPill(enabled: settings.bottomEnabled)
                } else {
                    keyLightPill(enabled: settings.topEnabled)
                    Spacer()
                    Text(settings.isEnabled ? live.activeStatusText : "Edge Control is paused")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                    Spacer()
                    mediaStripPill(enabled: settings.bottomEnabled)
                }
            }

            VerticalGlassSlider(
                value: leftIsVolume ? live.brightnessLevel : live.volumeLevel,
                icon: leftIsVolume ? "sun.max.fill" : "speaker.wave.2.fill",
                topColor: leftIsVolume ? EdgeControlTheme.brightnessTop : EdgeControlTheme.volumeTop,
                bottomColor: leftIsVolume ? EdgeControlTheme.brightnessBottom : EdgeControlTheme.volumeBottom,
                enabled: settings.rightEnabled,
                active: live.activeEdge == .right,
                label: leftIsVolume ? "Brightness" : "Volume"
            ) { newVal in
                if leftIsVolume {
                    let delta = newVal - live.brightnessLevel
                    live.brightnessLevel = SystemController.shared.adjustBrightness(by: delta, postMediaKey: false)
                } else {
                    SystemController.shared.setVolume(newVal)
                    live.volumeLevel = newVal
                }
            }
        }
        .padding(12)
        .frame(height: 174)
        .glassCard(cornerRadius: 20)
    }

    private func keyLightPill(enabled: Bool) -> some View {
        HStack(spacing: 6) {
            Image(systemName: "light.max")
                .font(.system(size: 11, weight: .semibold))
            Text("Key light")
                .font(.system(size: 11, weight: .medium))
            Spacer()
            Text("\(Int(round(live.keyLightLevel * 100)))%")
                .font(.system(size: 10, weight: .semibold, design: .rounded))
                .foregroundStyle(EdgeControlTheme.keyLight)
        }
        .foregroundStyle(enabled ? .primary : .secondary)
        .padding(.horizontal, 10)
        .frame(height: 28)
        .glassCard(cornerRadius: 999)
        .opacity(enabled ? 1 : 0.45)
    }

    private func mediaStripPill(enabled: Bool) -> some View {
        HStack(spacing: 18) {
            Button { SystemController.shared.skipTrack(forward: false) } label: {
                Image(systemName: "backward.fill").font(.system(size: 11))
            }
            .accessibilityLabel("Previous track")
            Button { SystemController.shared.playPause() } label: {
                Image(systemName: "play.fill").font(.system(size: 11))
            }
            .accessibilityLabel("Play or pause")
            Button { SystemController.shared.skipTrack(forward: true) } label: {
                Image(systemName: "forward.fill").font(.system(size: 11))
            }
            .accessibilityLabel("Next track")
        }
        .buttonStyle(.plain)
        .foregroundStyle(enabled ? .primary : .secondary)
        .frame(maxWidth: .infinity)
        .frame(height: 30)
        .glassCard(cornerRadius: 999)
        .opacity(enabled ? 1 : 0.45)
    }

    private var quickTileGrid: some View {
        let mediaIsTop = settings.swapTopBottom
        let mediaEnabled = mediaIsTop ? settings.topEnabled : settings.bottomEnabled
        let keyLightEnabled = mediaIsTop ? settings.bottomEnabled : settings.topEnabled

        return LazyVGrid(columns: [GridItem(.flexible(), spacing: 8), GridItem(.flexible(), spacing: 8)], spacing: 8) {
            quickTile(
                icon: "waveform",
                title: "Haptics",
                subtitle: settings.hapticStrength.label,
                isOn: settings.hapticStrength != .off
            ) {
                settings.toggleHaptics()
                SystemController.shared.performHaptic(settings.hapticStrength)
            }

            quickTile(
                icon: "viewfinder",
                title: "Corners",
                subtitle: {
                    guard settings.cornersEnabled else { return "Off" }
                    let active = TrackpadCorner.allCases.filter { settings.action(for: $0) != .doNothing }.count
                    return active == 0 ? "None set" : "\(active) configured"
                }(),
                isOn: settings.cornersEnabled,
                opensScreen: true
            ) {
                withMotion { live.panelRoute = .corners }
            }

            quickTile(
                icon: "forward.fill",
                title: "Media",
                subtitle: mediaEnabled ? (mediaIsTop ? "Top edge" : "Bottom edge") : "Off",
                isOn: mediaEnabled
            ) {
                if mediaIsTop {
                    settings.topEnabled.toggle()
                } else {
                    settings.bottomEnabled.toggle()
                }
            }

            quickTile(
                icon: "keyboard.badge.ellipsis",
                title: "Key light",
                subtitle: keyLightEnabled ? (mediaIsTop ? "Bottom edge" : "Top edge") : "Off",
                isOn: keyLightEnabled
            ) {
                if mediaIsTop {
                    settings.bottomEnabled.toggle()
                } else {
                    settings.topEnabled.toggle()
                }
            }
        }
    }

    private func quickTile(
        icon: String,
        title: String,
        subtitle: String,
        isOn: Bool,
        opensScreen: Bool = false,
        action: @escaping () -> Void
    ) -> some View {
        Button(action: action) {
            HStack(spacing: 8) {
                Circle()
                    .fill(isOn ? EdgeControlTheme.accent : Color.gray.opacity(0.35))
                    .frame(width: 28, height: 28)
                    .overlay(
                        Image(systemName: icon)
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(.white)
                    )
                VStack(alignment: .leading, spacing: 1) {
                    Text(title)
                        .font(.system(size: 12, weight: .semibold))
                        .lineLimit(1)
                    Text(subtitle)
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                Spacer(minLength: 0)
                if opensScreen {
                    Image(systemName: "chevron.right")
                        .font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(.secondary)
                }
            }
            .padding(.horizontal, 9)
            .padding(.vertical, 9)
            .glassCard(cornerRadius: 15)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(title)
        .accessibilityValue(subtitle)
        .accessibilityHint(opensScreen ? "Opens corner settings" : "Turns \(title) \(isOn ? "off" : "on")")
    }

    private var footer: some View {
        HStack(spacing: 8) {
            footerCircleButton(icon: "slider.horizontal.3", label: "Settings") {
                withMotion { live.panelRoute = .settings }
            }

            Spacer()

            Button {
                NSApp.terminate(nil)
            } label: {
                HStack(spacing: 5) {
                    Image(systemName: "power")
                        .font(.system(size: 11, weight: .semibold))
                    Text("Quit")
                        .font(.system(size: 11, weight: .semibold))
                }
                .padding(.horizontal, 12)
                .frame(height: 30)
                .glassCard(cornerRadius: 999)
            }
            .buttonStyle(.plain)
            .help("Quit Edge Control")
        }
    }

    private func footerCircleButton(icon: String, label: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: icon)
                .font(.system(size: 12, weight: .semibold))
                .frame(width: 32, height: 32)
                .glassCard(cornerRadius: 999)
        }
        .buttonStyle(.plain)
        .help(label)
        .accessibilityLabel(label)
    }
}
