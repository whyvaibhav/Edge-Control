import Foundation

/// Pure rules that separate a deliberate edge slide from a palm or a resting hand.
public enum PalmFilter {
    /// Movement needed before a touch counts as a slide (fraction of the trackpad).
    public static let engageThreshold: Float = 0.03
    /// A touch that has not started moving by now is resting, not sliding.
    public static let restTimeout: TimeInterval = 1.0
    /// Touches landing this soon after a key press are treated as typing contact.
    public static let typingCooldown: TimeInterval = 0.5

    /// `limit` is the user's "palm size limit" (0.8 strict ... 3.5 relaxed).
    /// Axes are the contact ellipse in millimetres; zero means "unknown".
    public static func isPalm(size: Float, majorAxis: Float, minorAxis: Float, limit: Float) -> Bool {
        if size > limit { return true }
        let majorLimit = 14 + 2.5 * limit
        if majorAxis > majorLimit { return true }
        // The side of a hand is both long and narrow.
        return minorAxis > 0 && majorAxis > majorLimit * 0.75 && majorAxis / minorAxis > 2.0
    }

    /// A contact that has already shrunk well below its peak before moving far is a
    /// hand rolling off the trackpad, not the start of a slide.
    public static func isLiftingOff(size: Float, peak: Float) -> Bool {
        peak > 0 && size < peak * 0.7
    }

    /// True when an engaged slide has wandered well away from its edge.
    public static func hasLeftEdge(_ edge: TrackpadEdge, x: Float, y: Float, edgeWidth: Float) -> Bool {
        let distance: Float
        switch edge {
        case .left: distance = x
        case .right: distance = 1 - x
        case .bottom: distance = y
        case .top: distance = 1 - y
        }
        return distance > max(0.20, edgeWidth * 2.5)
    }
}
