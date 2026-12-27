import XCTest

/// Throwaway: a long session of Mira for iPhone on the simulator, against the stand-in Jellyfin. Each round is marked with
/// the time, so that the memory measured beside it (soak.sh) can be read round by round. Not for main.
final class SoakTests: MiraUITestCase {
    /// A kept title opened 12 times with Jellyfin away, the picture never touched: it must play by itself. Twice on 2026-12-27
    /// a test found one paused at 1 s, after `reveal` had touched the middle of a picture whose controls were late.
    @MainActor
    func testSoak0Kept() throws {
        mock("/Mock/Up?whole=1")
        let app = signedIn()
        openPage(app, "tab.movies", "Tears of Steel, 2012")
        let keep = app.buttons["title.keep"]
        XCTAssertTrue(keep.waitForExistence(timeout: 10), "No Keep on this iPhone")
        keep.tap()
        XCTAssertTrue(waitForLabel(keep, "On this iPhone", timeout: 90), "Never kept: \(keep.label)")
        back(app)
        openSettings(app)
        let kept = app.buttons["settings.kept"]
        for _ in 0..<10 where !(kept.exists && kept.isHittable && kept.frame.minY > 150) { app.swipeDown() }
        settle()
        kept.tap()
        let row = app.buttons.matching(identifier: "kept.row").firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 15), "The kept title is not listed")
        mock("/Mock/Down")
        var still = 0
        for round in 1...12 {
            row.tap()
            if round % 2 == 1 { XCUIDevice.shared.orientation = .landscapeLeft }
            let play = app.buttons["player.play"], off = app.buttons["player.back10"], since = Date()
            let shown = play.waitForExistence(timeout: 40), took = Int(Date().timeIntervalSince(since))
            let plays = shown && waitForLabel(play, "Pause", timeout: 20), at = seconds(app) ?? -1
            let on = plays && waitFor({ (self.seconds(app) ?? -1) > max(at, 0) + 1 }, timeout: 20)
            if !on { still += 1; capture("soak-kept-\(round)") }
            mark("kept \(round): \(on ? "plays" : "STILL"), controls after \(took) s, at \(at) → \(seconds(app) ?? -1), button \(play.exists ? play.label : "none")")
            for _ in 0..<6 where (seconds(app) ?? 0) > 4 && off.exists { off.tap() }
            closePlayer(app)
            XCUIDevice.shared.orientation = .portrait
            XCTAssertTrue(row.waitForExistence(timeout: 15), "Round \(round): back to the kept titles")
            settle()
        }
        mock("/Mock/Up")
        XCTAssertEqual(still, 0, "\(still) openings of 12 did not play by themselves")
    }

    /// Tabs, titles opened and left, a person's page, a search: 30 rounds.
    @MainActor
    func testSoak1Pages() throws {
        let app = signedIn()
        for round in 1...30 {
            mark("pages \(round)")
            openPage(app, "tab.movies", "Sintel, 2010")
            back(app)
            openTab(app, "tab.shows")
            let series = app.buttons["Pioneer One, 2010"].firstMatch
            XCTAssertTrue(series.waitForExistence(timeout: 15), "Round \(round): no card for Pioneer One")
            series.tap()
            XCTAssertTrue(app.buttons["episode.play.1"].waitForExistence(timeout: 15), "Round \(round): the series did not open")
            app.swipeUp()
            back(app)
            openPage(app, "tab.movies", "Tears of Steel, 2012")
            app.swipeUp(); app.swipeUp()
            back(app)
            openTab(app, "tab.settings")
            openTab(app, "tab.home")
            XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 15), "Round \(round): Home lost its rows")
            if round == 3 || round == 30 { heap("pages-\(round)") }
        }
    }

    /// Sintel opened, played, moved in, reduced and closed: 30 rounds.
    @MainActor
    func testSoak2Plays() throws {
        let app = signedIn()
        for round in 1...30 {
            mark("plays \(round)")
            play(app, round)
            let on = app.buttons["player.forward10"], off = app.buttons["player.back10"]
            if reveal(on, app) { on.tap() }
            if reveal(off, app) { off.tap(); off.tap() }
            Thread.sleep(forTimeInterval: 2)
            closePlayer(app)
            back(app)
            if round == 3 || round == 30 { heap("plays-\(round)") }
        }
    }

    /// Mira left for another app while a film plays, then opened again: 15 rounds in the same film.
    @MainActor
    func testSoak3Background() throws {
        let app = signedIn()
        play(app, 0)
        let button = app.buttons["player.play"], off = app.buttons["player.back10"]
        for round in 1...15 {
            mark("background \(round)")
            for _ in 0..<6 where (seconds(app) ?? 60) >= 12 && reveal(off, app) { off.tap() }
            XCUIDevice.shared.press(.home)
            Thread.sleep(forTimeInterval: round % 5 == 0 ? 20 : 4)
            app.activate()
            XCTAssertTrue(reveal(button, app), "Round \(round): back in Mira, the player is gone")
            if button.label == "Play" { button.tap() }
            let at = seconds(app) ?? 0
            XCTAssertTrue(waitFor({ (self.seconds(app) ?? 0) > at }, timeout: 15), "Round \(round): the film does not play on")
        }
        closePlayer(app)
    }

    /// Jellyfin gone, then back: while pages are looked at (10 rounds), then while a film plays (6 rounds).
    @MainActor
    func testSoak4Outages() throws {
        let app = signedIn()
        for round in 1...10 {
            mark("outage pages \(round)")
            mock("/Mock/Down")
            openTab(app, "tab.movies")
            let card = app.buttons["Sintel, 2010"].firstMatch
            if card.waitForExistence(timeout: 5) { card.tap() }
            Thread.sleep(forTimeInterval: 4)
            if round == 1 { capture("soak-title-away") }
            mock("/Mock/Up")
            let start = app.buttons["title.play"], since = Date()
            let came = waitFor({ start.exists && start.isEnabled }, timeout: 60)
            if !came { capture("soak-not-back-\(round)") }
            mark("outage pages \(round): Play \(came ? "there" : "MISSING") \(Int(Date().timeIntervalSince(since))) s after Jellyfin came back")
            back(app)
            openTab(app, "tab.home")
        }
        for round in 1...6 {
            mark("outage film \(round)")
            play(app, round)
            mock("/Mock/Down")
            Thread.sleep(forTimeInterval: 6)
            let on = app.buttons["player.forward10"]
            if reveal(on, app) { on.tap() }
            Thread.sleep(forTimeInterval: 6)
            if round == 1 { capture("soak-film-away") }
            mock("/Mock/Up")
            let at = seconds(app) ?? 0, since = Date()
            let button = app.buttons["player.play"]
            let on2 = waitFor({ (self.seconds(app) ?? 0) > at + 1 || self.seconds(app) == nil }, timeout: 40)
            mark("outage film \(round): \(on2 ? "goes on" : "STILL") \(Int(Date().timeIntervalSince(since))) s after, at \(at) → \(seconds(app) ?? -1), button \(button.exists ? button.label : "none")")
            if app.buttons["player.minimize"].exists || reveal(app.buttons["player.minimize"], app) { closePlayer(app) }
            XCUIDevice.shared.orientation = .portrait
            back(app)
        }
    }

    // MARK: Helpers

    @MainActor
    private func signedIn() -> XCUIApplication {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        return app
    }

    @MainActor
    private func openPage(_ app: XCUIApplication, _ tab: String, _ title: String) {
        openTab(app, tab)
        let card = app.buttons[title].firstMatch
        XCTAssertTrue(card.waitForExistence(timeout: 15), "No card for \(title)")
        for _ in 0..<3 where !card.isHittable { app.swipeDown() }
        tapCard(app, card)
        XCTAssertTrue(app.buttons["title.play"].waitForExistence(timeout: 15), "\(title) did not open")
    }

    @MainActor
    private func play(_ app: XCUIApplication, _ round: Int) {
        openPage(app, "tab.movies", "Sintel, 2010")
        let before = reports("/Start", item: Self.sintel)
        app.buttons["title.play"].tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(waitForReport("/Start", item: Self.sintel, timeout: 30, after: before), "Round \(round): Jellyfin never heard that Sintel started")
    }

    /// The page's own back button, the page before it back.
    @MainActor
    private func back(_ app: XCUIApplication) {
        let button = app.navigationBars.buttons.element(boundBy: 0)
        if button.waitForExistence(timeout: 5), button.isHittable { button.tap() } else {
            let edge = app.coordinate(withNormalizedOffset: CGVector(dx: 0.0, dy: 0.5))
            edge.press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.8, dy: 0.5)))
        }
        Thread.sleep(forTimeInterval: 0.6)
    }

    private func mark(_ what: String) {
        FileHandle.standardOutput.write(Data("MIRA-SOAK \(Int(Date().timeIntervalSince1970)) \(what)\n".utf8))
    }

    /// Time for soak.sh to count the live objects.
    private func heap(_ name: String) {
        mark("heap \(name)")
        Thread.sleep(forTimeInterval: 25)
    }
}
