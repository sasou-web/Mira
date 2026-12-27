import XCTest

/// Throwaway, never on main: what a person has on the iPhone, made by the published Mira, then looked for by another version
/// installed over it (tools/trial/ios.sh puts this same file in both). Each thing found is a line « MIRA-TRIAL … ».
final class TrialTests: MiraUITestCase {
    static let switches = ["settings.resume", "settings.autoNext", "settings.stillWatching", "settings.autoSkip", "settings.hideSpoilers", "settings.showMissingEpisodes"]

    @MainActor
    func testMake() throws {
        // Every film as long as Sintel's trailer: a 10 s clip ends before a slow Mac has looked at its player.
        mock("/Mock/Up?whole=1")
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        for name in ["Tears of Steel, 2012", "Cosmos Laundromat, 2015"] {
            openTab(app, "tab.movies")
            let card = app.buttons[name].firstMatch
            XCTAssertTrue(card.waitForExistence(timeout: 15), "No card for \(name)")
            tapCard(app, card)
            let keep = app.buttons["title.keep"]
            XCTAssertTrue(keep.waitForExistence(timeout: 10), "\(name): no Keep on this iPhone")
            keep.tap()
            XCTAssertTrue(waitForLabel(keep, "On this iPhone", timeout: 90), "\(name) was never kept: \(keep.label)")
        }
        openSettings(app)
        for id in ["settings.autoNext", "settings.autoSkip", "settings.hideSpoilers"] {
            let row = try find(app, id), before = row.value as? String
            row.switches.firstMatch.exists ? row.switches.firstMatch.tap() : row.coordinate(withNormalizedOffset: CGVector(dx: 0.92, dy: 0.5)).tap()
            XCTAssertTrue(waitFor({ (row.value as? String) != before }, timeout: 5), "\(id) stayed \(before ?? "nothing")")
        }
        settle()
        try say(app)
    }

    @MainActor
    func testLook() throws {
        mock("/Mock/Up?whole=1")
        let app = launch(language: "en", locale: "en_US", reset: false)
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 30), "Not signed in by itself: \(shown(app))")
        settle()
        capture("trial-home")
        let alerts = app.alerts.allElementsBoundByIndex.map(\.label)
        print("MIRA-TRIAL alerts: \(alerts)")
        openSettings(app)
        try say(app)
        capture("trial-settings")
        // Jellyfin away: the copy kept by the other version plays from this iPhone.
        mock("/Mock/Down")
        openKept(app)
        let row = app.buttons.matching(identifier: "kept.row").matching(NSPredicate(format: "label CONTAINS 'Tears of Steel'")).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 10), "The kept film is not listed: \(shown(app))")
        settle()
        capture("trial-kept")
        row.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        let play = app.buttons["player.play"], end = Date().addingTimeInterval(30)
        var playing = false
        repeat { playing = reveal(play, app) && waitForLabel(play, "Pause", timeout: 2) } while !playing && Date() < end
        let at = seconds(app) ?? -1
        capture("trial-player")
        XCTAssertTrue(playing, "The copy does not play without Jellyfin, at \(at) s: \(shown(app))")
        XCTAssertTrue(waitFor({ self.reveal(play, app) && (self.seconds(app) ?? -1) > max(at, 0) + 2 }, timeout: 20), "The copy stands still at \(at) s")
        print("MIRA-TRIAL kept film plays without Jellyfin")
        closePlayer(app)
        mock("/Mock/Up")
    }

    /// The account, the switches and the kept titles, as Settings shows them.
    @MainActor
    private func say(_ app: XCUIApplication) throws {
        for _ in 0..<6 { app.swipeDown() }
        print("MIRA-TRIAL account: \(app.descendants(matching: .any).matching(NSPredicate(format: "label ==[c] 'ogsas'")).firstMatch.exists)")
        openKept(app)
        settle()
        for row in app.buttons.matching(identifier: "kept.row").allElementsBoundByIndex { print("MIRA-TRIAL kept: \(row.label)") }
        app.navigationBars["On this iPhone"].buttons.firstMatch.tap()
        XCTAssertTrue(app.navigationBars["Settings"].waitForExistence(timeout: 10), "Back to Settings")
        for id in Self.switches { print("MIRA-TRIAL \(id): \(try find(app, id).value as? String ?? "nothing")") }
    }

    /// « On this iPhone », its row clear of the bar at the top (touched under it, it opened nothing).
    @MainActor
    private func openKept(_ app: XCUIApplication) {
        let row = app.buttons["settings.kept"]
        for _ in 0..<3 {
            for _ in 0..<10 where !(row.exists && row.isHittable && row.frame.minY > 150) { app.swipeDown() }
            settle()
            row.tap()
            if app.navigationBars["On this iPhone"].waitForExistence(timeout: 10) { return }
        }
        XCTFail("On this iPhone did not open: \(shown(app))")
    }

    @MainActor
    private func find(_ app: XCUIApplication, _ id: String) throws -> XCUIElement {
        let row = app.switches[id].firstMatch
        for _ in 0..<10 where !(row.exists && row.isHittable) { app.swipeUp(velocity: .slow) }
        for _ in 0..<14 where !(row.exists && row.isHittable) { app.swipeDown(velocity: .slow) }
        XCTAssertTrue(row.exists, "No \(id) in Settings")
        return row
    }
}
