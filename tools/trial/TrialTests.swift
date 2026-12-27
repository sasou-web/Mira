import XCTest

/// Throwaway, never on main: what a person has on the iPhone, made by the published Mira, then looked for by another version
/// installed over it (tools/trial/ios.sh puts this same file in both). Each thing found is a line « MIRA-TRIAL … ».
final class TrialTests: MiraUITestCase {
    static let switches = ["settings.resume", "settings.autoNext", "settings.stillWatching", "settings.autoSkip", "settings.hideSpoilers", "settings.showMissingEpisodes"]

    @MainActor
    func testMake() throws {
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
        for _ in 0..<8 where !(app.buttons["settings.kept"].exists && app.buttons["settings.kept"].isHittable) { app.swipeDown() }
        app.buttons["settings.kept"].tap()
        let row = app.buttons.matching(identifier: "kept.row").matching(NSPredicate(format: "label CONTAINS 'Tears of Steel'")).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 10), "The kept film is not listed: \(shown(app))")
        settle()
        capture("trial-kept")
        row.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        let play = app.buttons["player.play"]
        XCTAssertTrue(reveal(play, app), "The copy opened no player")
        XCTAssertTrue(waitForLabel(play, "Pause", timeout: 15), "The copy does not play without Jellyfin")
        print("MIRA-TRIAL kept film plays without Jellyfin")
        capture("trial-player")
        closePlayer(app)
        mock("/Mock/Up")
    }

    /// The account, the switches and the kept titles, as Settings shows them.
    @MainActor
    private func say(_ app: XCUIApplication) throws {
        for _ in 0..<8 where !(app.buttons["settings.kept"].exists && app.buttons["settings.kept"].isHittable) { app.swipeDown() }
        print("MIRA-TRIAL account: \(app.descendants(matching: .any).matching(NSPredicate(format: "label ==[c] 'ogsas'")).firstMatch.exists)")
        app.buttons["settings.kept"].tap()
        XCTAssertTrue(app.navigationBars["On this iPhone"].waitForExistence(timeout: 10), "On this iPhone did not open")
        settle()
        for row in app.buttons.matching(identifier: "kept.row").allElementsBoundByIndex { print("MIRA-TRIAL kept: \(row.label)") }
        app.navigationBars.buttons.firstMatch.tap()
        XCTAssertTrue(app.navigationBars["Settings"].waitForExistence(timeout: 10), "Back to Settings")
        for id in Self.switches { print("MIRA-TRIAL \(id): \(try find(app, id).value as? String ?? "nothing")") }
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
