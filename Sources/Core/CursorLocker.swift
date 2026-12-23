import AppKit
import CoreGraphics

/// On-demand cursor lock & hide during active edge slides.
/// Installs/enables the CGEventTap only while locked to keep idle CPU overhead at zero.
/// All cursor display and run-loop mutations execute on the main thread, and shared state
/// is guarded by `lockQueue`.
public final class CursorLocker {
    private var eventTap: CFMachPort?
    private var runLoopSource: CFRunLoopSource?
    private var anchorPoint: CGPoint = .zero
    private var isLocked = false
    private var cursorHidden = false
    private let lockQueue = NSLock()

    public init() {}

    deinit {
        tearDown()
    }

    public func lock(hideCursor: Bool = true) {
        if Thread.isMainThread {
            lockOnMain(hideCursor: hideCursor)
        } else {
            DispatchQueue.main.async { [weak self] in
                self?.lockOnMain(hideCursor: hideCursor)
            }
        }
    }

    public func unlock() {
        if Thread.isMainThread {
            unlockOnMain()
        } else {
            DispatchQueue.main.async { [weak self] in
                self?.unlockOnMain()
            }
        }
    }

    private func lockOnMain(hideCursor: Bool) {
        lockQueue.lock()
        guard !isLocked else {
            lockQueue.unlock()
            return
        }
        if let event = CGEvent(source: nil) {
            anchorPoint = event.location
        }
        ensureTapExistsLocked()
        guard let tap = eventTap else {
            // Do not hide the cursor if Accessibility is unavailable and we cannot freeze it.
            lockQueue.unlock()
            return
        }
        isLocked = true
        let shouldHide = hideCursor && !cursorHidden
        if shouldHide {
            cursorHidden = true
        }
        lockQueue.unlock()

        CGEvent.tapEnable(tap: tap, enable: true)
        if shouldHide {
            CGDisplayHideCursor(CGMainDisplayID())
        }
    }

    private func unlockOnMain() {
        lockQueue.lock()
        guard isLocked else {
            lockQueue.unlock()
            return
        }
        isLocked = false
        let tap = eventTap
        let anchor = anchorPoint
        let shouldShow = cursorHidden
        cursorHidden = false
        lockQueue.unlock()

        if let tap {
            CGEvent.tapEnable(tap: tap, enable: false)
        }
        if shouldShow {
            CGDisplayShowCursor(CGMainDisplayID())
        }
        CGWarpMouseCursorPosition(anchor)
    }

    private func ensureTapExistsLocked() {
        guard eventTap == nil else { return }
        let mask: CGEventMask = (1 << CGEventType.mouseMoved.rawValue) | (1 << CGEventType.leftMouseDragged.rawValue)
        let refcon = Unmanaged.passUnretained(self).toOpaque()

        guard let tap = CGEvent.tapCreate(
            tap: .cghidEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: mask,
            callback: { _, type, event, refcon -> Unmanaged<CGEvent>? in
                guard let refcon else { return Unmanaged.passUnretained(event) }
                let locker = Unmanaged<CursorLocker>.fromOpaque(refcon).takeUnretainedValue()

                locker.lockQueue.lock()
                let locked = locker.isLocked
                let anchor = locker.anchorPoint
                let currentTap = locker.eventTap
                locker.lockQueue.unlock()

                if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
                    if locked, let currentTap {
                        CGEvent.tapEnable(tap: currentTap, enable: true)
                    }
                    return Unmanaged.passUnretained(event)
                }
                if locked {
                    CGWarpMouseCursorPosition(anchor)
                    return nil
                }
                return Unmanaged.passUnretained(event)
            },
            userInfo: refcon
        ) else {
            return
        }

        eventTap = tap
        let source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, tap, 0)
        runLoopSource = source
        if let source {
            CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        }
    }

    private func tearDown() {
        lockQueue.lock()
        let shouldShow = cursorHidden
        cursorHidden = false
        isLocked = false
        let tap = eventTap
        eventTap = nil
        let source = runLoopSource
        runLoopSource = nil
        lockQueue.unlock()

        if shouldShow {
            CGDisplayShowCursor(CGMainDisplayID())
        }
        if let tap {
            CGEvent.tapEnable(tap: tap, enable: false)
            CFMachPortInvalidate(tap)
        }
        if let source {
            CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes)
        }
    }
}
