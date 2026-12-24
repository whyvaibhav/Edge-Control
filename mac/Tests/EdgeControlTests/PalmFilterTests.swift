import XCTest
@testable import EdgeControl

final class PalmFilterTests: XCTestCase {
    func testFingertipPasses() {
        XCTAssertFalse(PalmFilter.isPalm(size: 0.7, majorAxis: 9, minorAxis: 8, limit: 1.6))
    }

    func testLargeOrFlatContactsAreRejected() {
        XCTAssertTrue(PalmFilter.isPalm(size: 2.1, majorAxis: 10, minorAxis: 9, limit: 1.6))
        XCTAssertTrue(PalmFilter.isPalm(size: 1.0, majorAxis: 22, minorAxis: 14, limit: 1.6))
        XCTAssertTrue(PalmFilter.isPalm(size: 1.0, majorAxis: 16, minorAxis: 6, limit: 1.6))
    }

    func testStrictLimitRejectsMore() {
        XCTAssertFalse(PalmFilter.isPalm(size: 1.2, majorAxis: 17, minorAxis: 12, limit: 1.6))
        XCTAssertTrue(PalmFilter.isPalm(size: 1.2, majorAxis: 17, minorAxis: 12, limit: 0.8))
    }

    func testUnknownAxesFallBackToSize() {
        XCTAssertFalse(PalmFilter.isPalm(size: 1.0, majorAxis: 0, minorAxis: 0, limit: 1.6))
    }

    func testShrinkingContactIsLiftingOff() {
        XCTAssertTrue(PalmFilter.isLiftingOff(size: 0.44, peak: 0.78))
        XCTAssertFalse(PalmFilter.isLiftingOff(size: 0.65, peak: 0.70))
        XCTAssertFalse(PalmFilter.isLiftingOff(size: 0, peak: 0))
    }

    func testDriftingInwardLeavesEdge() {
        XCTAssertFalse(PalmFilter.hasLeftEdge(.left, x: 0.08, y: 0.5, edgeWidth: 0.06))
        XCTAssertTrue(PalmFilter.hasLeftEdge(.left, x: 0.30, y: 0.5, edgeWidth: 0.06))
        XCTAssertTrue(PalmFilter.hasLeftEdge(.top, x: 0.5, y: 0.6, edgeWidth: 0.06))
        XCTAssertFalse(PalmFilter.hasLeftEdge(.right, x: 0.95, y: 0.5, edgeWidth: 0.06))
    }
}
