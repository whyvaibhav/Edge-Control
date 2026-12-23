import Darwin
import Foundation
import IOKit

public struct MTPoint {
    public var x: Float
    public var y: Float
}

public struct MTVector {
    public var position: MTPoint
    public var velocity: MTPoint
}

public struct MTContact {
    public var frame: Int32
    public var timestamp: Double
    public var identifier: Int32
    public var state: Int32
    public var foo3: Int32
    public var foo4: Int32
    public var normalized: MTVector
    public var size: Float
    public var zero1: Int32
    public var angle: Float
    public var majorAxis: Float
    public var minorAxis: Float
    public var mm: MTVector
    public var zero2: Int32
    public var zero3: Int32
    public var unk2: Float
}

public enum MTTouchState: Int32 {
    case notTracking = 0
    case startInRange = 1
    case hoverInRange = 2
    case makeTouch = 3
    case touching = 4
    case breakTouch = 5
    case lingerInRange = 6
    case outOfRange = 7

    public var isTouching: Bool {
        self == .makeTouch || self == .touching
    }
}

/// Lightweight, zero-allocation wrapper around Apple's private MultitouchSupport.framework,
/// including direct Force Touch actuator haptic firing that works even in background menu bar apps.
public final class MultitouchBridge {
    public typealias FrameHandler = (UnsafePointer<MTContact>?, Int32) -> Void

    private typealias MTDeviceCreateListFn = @convention(c) () -> Unmanaged<CFArray>?
    private typealias MTDeviceGetDeviceIDFn = @convention(c) (UnsafeMutableRawPointer, UnsafeMutablePointer<UInt64>) -> Int32
    private typealias MTRegisterCallbackFn = @convention(c) (UnsafeMutableRawPointer, @convention(c) (UnsafeMutableRawPointer?, UnsafeMutableRawPointer?, Int32, Double, Int32) -> Int32) -> Void
    private typealias MTUnregisterCallbackFn = @convention(c) (UnsafeMutableRawPointer, @convention(c) (UnsafeMutableRawPointer?, UnsafeMutableRawPointer?, Int32, Double, Int32) -> Int32) -> Void
    private typealias MTDeviceStartFn = @convention(c) (UnsafeMutableRawPointer, Int32) -> Void
    private typealias MTDeviceStopFn = @convention(c) (UnsafeMutableRawPointer) -> Void

    private typealias MTActuatorCreateFromDeviceIDFn = @convention(c) (UInt64) -> Unmanaged<AnyObject>?
    private typealias MTActuatorOpenFn = @convention(c) (AnyObject) -> Int32
    private typealias MTActuatorCloseFn = @convention(c) (AnyObject) -> Int32
    private typealias MTActuatorActuateFn = @convention(c) (AnyObject, Int32, UInt32, Float, Float) -> Int32

    private static let frameworkPath = "/System/Library/PrivateFrameworks/MultitouchSupport.framework/MultitouchSupport"
    private static let stateLock = NSLock()
    private static var activeHandler: FrameHandler?
    private static var activeHandlerOwner: ObjectIdentifier?
    private static var actuatorHandle: UnsafeMutableRawPointer?
    private static var actuators: [AnyObject] = []
    private static var fnActuatorCreate: MTActuatorCreateFromDeviceIDFn?
    private static var fnActuatorOpen: MTActuatorOpenFn?
    private static var fnActuatorClose: MTActuatorCloseFn?
    private static var fnActuatorActuate: MTActuatorActuateFn?
    private static var fnGetDeviceID: MTDeviceGetDeviceIDFn?

    private var handle: UnsafeMutableRawPointer?
    private var devices: [UnsafeMutableRawPointer] = []
    private let handler: FrameHandler

    private var fnCreateList: MTDeviceCreateListFn?
    private var fnRegister: MTRegisterCallbackFn?
    private var fnUnregister: MTUnregisterCallbackFn?
    private var fnStart: MTDeviceStartFn?
    private var fnStop: MTDeviceStopFn?

    public init(handler: @escaping FrameHandler) {
        self.handler = handler
        loadSymbols()
    }

    deinit {
        stop()
        // Intentionally do not dlclose MultitouchSupport.framework (dyld shared cache
        // system library) so late background frame callbacks cannot jump into unmapped code.
    }

    private func loadSymbols() {
        guard let h = dlopen(Self.frameworkPath, RTLD_LAZY) else { return }
        handle = h
        if let sym = dlsym(h, "MTDeviceCreateList") {
            fnCreateList = unsafeBitCast(sym, to: MTDeviceCreateListFn.self)
        }
        if let sym = dlsym(h, "MTRegisterContactFrameCallback") {
            fnRegister = unsafeBitCast(sym, to: MTRegisterCallbackFn.self)
        }
        if let sym = dlsym(h, "MTUnregisterContactFrameCallback") {
            fnUnregister = unsafeBitCast(sym, to: MTUnregisterCallbackFn.self)
        }
        if let sym = dlsym(h, "MTDeviceStart") {
            fnStart = unsafeBitCast(sym, to: MTDeviceStartFn.self)
        }
        if let sym = dlsym(h, "MTDeviceStop") {
            fnStop = unsafeBitCast(sym, to: MTDeviceStopFn.self)
        }

        Self.stateLock.lock()
        Self.actuatorHandle = h
        if let sym = dlsym(h, "MTDeviceGetDeviceID") {
            Self.fnGetDeviceID = unsafeBitCast(sym, to: MTDeviceGetDeviceIDFn.self)
        }
        if let sym = dlsym(h, "MTActuatorCreateFromDeviceID") {
            Self.fnActuatorCreate = unsafeBitCast(sym, to: MTActuatorCreateFromDeviceIDFn.self)
        }
        if let sym = dlsym(h, "MTActuatorOpen") {
            Self.fnActuatorOpen = unsafeBitCast(sym, to: MTActuatorOpenFn.self)
        }
        if let sym = dlsym(h, "MTActuatorClose") {
            Self.fnActuatorClose = unsafeBitCast(sym, to: MTActuatorCloseFn.self)
        }
        if let sym = dlsym(h, "MTActuatorActuate") {
            Self.fnActuatorActuate = unsafeBitCast(sym, to: MTActuatorActuateFn.self)
        }
        Self.stateLock.unlock()
    }

    @discardableResult
    public func start() -> Int {
        stop()
        guard let fnCreateList, let fnRegister, let fnStart else { return 0 }
        guard let list = fnCreateList()?.takeRetainedValue() else { return 0 }

        Self.stateLock.lock()
        Self.activeHandler = handler
        Self.activeHandlerOwner = ObjectIdentifier(self)
        let getID = Self.fnGetDeviceID
        let createActuator = Self.fnActuatorCreate
        let openActuator = Self.fnActuatorOpen
        Self.stateLock.unlock()

        let count = CFArrayGetCount(list)
        devices.reserveCapacity(count)
        var openedActuators: [AnyObject] = []

        for i in 0..<count {
            guard let ptr = CFArrayGetValueAtIndex(list, i) else { continue }
            let dev = UnsafeMutableRawPointer(mutating: ptr)
            fnRegister(dev, Self.cCallback)
            fnStart(dev, 0)
            devices.append(dev)

            // Attach Force Touch actuator for reliable background haptics
            if let getID, let createActuator, let openActuator {
                var devID: UInt64 = 0
                if getID(dev, &devID) == 0, devID != 0,
                   let actuator = createActuator(devID)?.takeRetainedValue() {
                    if openActuator(actuator) == 0 {
                        openedActuators.append(actuator)
                    }
                }
            }
        }

        if !openedActuators.isEmpty {
            Self.stateLock.lock()
            Self.actuators.append(contentsOf: openedActuators)
            Self.stateLock.unlock()
        }
        return devices.count
    }

    public func stop() {
        let ownerID = ObjectIdentifier(self)
        Self.stateLock.lock()
        if Self.activeHandlerOwner == ownerID {
            Self.activeHandler = nil
            Self.activeHandlerOwner = nil
        }
        let closingActuators = Self.actuators
        Self.actuators.removeAll(keepingCapacity: true)
        let closeFn = Self.fnActuatorClose
        Self.stateLock.unlock()

        for act in closingActuators {
            _ = closeFn?(act)
        }

        guard !devices.isEmpty else { return }
        for dev in devices {
            fnUnregister?(dev, Self.cCallback)
            fnStop?(dev)
        }
        devices.removeAll(keepingCapacity: true)
    }

    @discardableResult
    public func restart() -> Int {
        start()
    }

    /// Fires a real Force Touch actuator pulse even when Edge Control is in the background.
    /// Returns true if at least one actuator fired.
    @discardableResult
    public static func fireHaptic(actuationID: Int32) -> Bool {
        stateLock.lock()
        defer { stateLock.unlock() }
        guard let actuate = fnActuatorActuate, !actuators.isEmpty else { return false }
        var fired = false
        for act in actuators {
            if actuate(act, actuationID, 0, 0, 0) == 0 {
                fired = true
            }
        }
        return fired
    }

    private static let cCallback: @convention(c) (
        UnsafeMutableRawPointer?,
        UnsafeMutableRawPointer?,
        Int32,
        Double,
        Int32
    ) -> Int32 = { _, data, numFingers, _, _ in
        stateLock.lock()
        let handler = activeHandler
        stateLock.unlock()
        guard let handler else { return 0 }
        let contacts = data?.assumingMemoryBound(to: MTContact.self)
        handler(contacts, numFingers)
        return 0
    }
}

/// Calls `onConnect` when a multitouch device (such as a Magic Trackpad) appears.
public final class TrackpadWatcher {
    private let onConnect: () -> Void
    private var port: IONotificationPortRef?
    private var iterator: io_iterator_t = 0

    public init(onConnect: @escaping () -> Void) {
        self.onConnect = onConnect
        guard let port = IONotificationPortCreate(kIOMainPortDefault) else { return }
        self.port = port
        IONotificationPortSetDispatchQueue(port, .main)
        let result = IOServiceAddMatchingNotification(
            port,
            kIOFirstMatchNotification,
            IOServiceMatching("AppleMultitouchDevice"),
            { refcon, iterator in
                guard let refcon else { return }
                let watcher = Unmanaged<TrackpadWatcher>.fromOpaque(refcon).takeUnretainedValue()
                if TrackpadWatcher.drain(iterator) { watcher.onConnect() }
            },
            Unmanaged.passUnretained(self).toOpaque(),
            &iterator
        )
        // Draining arms the notification; devices already present are handled at start.
        if result == KERN_SUCCESS { _ = Self.drain(iterator) }
    }

    deinit {
        if iterator != 0 { IOObjectRelease(iterator) }
        if let port { IONotificationPortDestroy(port) }
    }

    private static func drain(_ iterator: io_iterator_t) -> Bool {
        var found = false
        while case let service = IOIteratorNext(iterator), service != 0 {
            IOObjectRelease(service)
            found = true
        }
        return found
    }
}
