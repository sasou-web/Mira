import XCTest

/// The presentation video's iPhone screens (presentation.yml, temporary, never merged): Mira on a real Jellyfin 12.1
/// holding the README's library and Charge. Each part alone: one that fails leaves the others their pictures.
final class PresentationTests: MiraUITestCase {
    @MainActor
    func testShots() throws {
        let environment = ProcessInfo.processInfo.environment
        guard let server = environment["MIRA_SHOTS_SERVER"], !server.isEmpty else { throw XCTSkip("Only for presentation.yml") }
        continueAfterFailure = true
        let app = launch(language: "en", locale: "en_US", extra: ["-mira-no-sizes", "-mira-banner-still"])
        let address = app.textFields["login.address"]
        guard address.waitForExistence(timeout: 20) else { XCTFail("No sign-in screen"); return }
        focus(address)
        address.typeText(server)
        app.buttons["login.continue"].tap()
        if !app.textFields["login.username"].waitForExistence(timeout: 30) {
            shot("login-stuck")
            if app.buttons["login.continue"].exists { app.buttons["login.continue"].tap() }
            _ = app.textFields["login.username"].waitForExistence(timeout: 60)
        }
        signInAccount(app, user: "Alex", password: "mira-demo")
        guard app.staticTexts["Continue watching"].waitForExistence(timeout: 90) else { shot("home-missing"); XCTFail("No Home"); return }
        dismissSavePassword(app, timeout: 25)
        _ = waitForSharpBanner(timeout: 60)
        rest(4)
        shot("home-00"); drags(app, "home", 5); top(app)

        // Charge: kept on this iPhone, then played sideways.
        openTab(app, "tab.movies"); rest(4); shot("movies-00"); drags(app, "movies", 3); top(app)
        if open(app, "Charge") {
            rest(4); shot("charge-00")
            let keep = app.buttons["title.keep"]
            if keep.waitForExistence(timeout: 8), keep.isHittable {
                keep.tap()
                for i in 0..<4 { rest(0.5); shot("charge-keeping-\(i)") }
                if waitForLabel(keep, "On this iPhone", timeout: 120) { rest(1.5); shot("charge-kept") }
            }
            let start = app.buttons["title.play"]
            if start.waitForExistence(timeout: 10) {
                start.tap()
                XCUIDevice.shared.orientation = .landscapeLeft
                rest(7)
                let play = app.buttons["player.play"]
                if reveal(play, app) {
                    shot("player-00")
                    if play.label == "Pause" { play.tap() }
                    rest(2); shot("player-paused")
                    let tracks = app.buttons["player.tracks"]
                    if tracks.waitForExistence(timeout: 5) {
                        tracks.tap(); rest(1.5); shot("player-tracks")
                        app.coordinate(withNormalizedOffset: CGVector(dx: 0.08, dy: 0.5)).tap(); rest(1)
                    }
                    let showcase = app.buttons["player.showcase"]
                    if showcase.exists {
                        for name in ["player-scrub", "player-volume", "player-fast", "player-locked"] { showcase.tap(); rest(name == "player-scrub" ? 3 : 1.2); shot(name) }
                        showcase.tap(); rest(1)
                    }
                    let minimize = app.buttons["player.minimize"]
                    if reveal(minimize, app) {
                        minimize.tap(); XCUIDevice.shared.orientation = .portrait; rest(3.5); shot("mini-00")
                        let close = app.buttons["mini.close"]
                        for _ in 0..<3 where !close.waitForExistence(timeout: 3) { app.swipeDown() }
                        if close.exists { close.tap() }
                        rest(2)
                    }
                }
                XCUIDevice.shared.orientation = .portrait; rest(2)
            }
            top(app); back(app)
        }

        // Films' pages.
        for (name, key) in [("Akira", "akira"), ("Blade Runner 2049", "blade"), ("Spider-Man: Across", "verse")] {
            openTab(app, "tab.movies"); rest(1); top(app)
            guard open(app, name) else { continue }
            rest(5); shot("\(key)-00")
            if key == "blade" { drags(app, key, 2); top(app); together(app) }
            back(app)
        }

        // Shows: a series, its episodes, the season to keep.
        openTab(app, "tab.shows"); rest(3); shot("shows-00")
        if open(app, "Arcane") {
            rest(5); shot("arcane-00"); drags(app, "arcane", 5); top(app)
            let keep = app.buttons["series.keepSeason"]
            for _ in 0..<8 where !(keep.exists && keep.isHittable) { nudge(app, by: 0.25); rest(0.6) }
            if keep.exists, keep.isHittable { rest(1); shot("arcane-keep"); keep.tap(); for i in 0..<4 { rest(0.8); shot("arcane-keeping-\(i)") } }
            top(app); back(app)
        }

        openTab(app, "tab.search"); rest(2.5); shot("search-00")
        for (i, c) in "blade".enumerated() { app.typeText(String(c)); shot("search-0\(i + 1)") }
        rest(4); shot("search-final")
        app.typeText("\n"); rest(2); shot("search-final2")

        openTab(app, "tab.settings"); rest(3); shot("settings-00")
        for (row, name) in [("settings.tailscale", "tailscale"), ("settings.kept", "kept")] {
            let button = app.descendants(matching: .any)[row]
            for _ in 0..<10 where !(button.exists && button.isHittable) { nudge(app, by: 0.35); rest(0.6) }
            guard button.exists, button.isHittable else { continue }
            button.tap(); rest(3); shot("\(name)-00"); back(app); top(app)
        }
    }

    /// Watch together from « … »: the group on the film's page.
    @MainActor
    private func together(_ app: XCUIApplication) {
        let more = app.buttons["title.more"]
        guard more.waitForExistence(timeout: 5), more.isHittable else { return }
        more.tap(); rest(1.5); shot("blade-more")
        let entry = app.buttons.matching(NSPredicate(format: "identifier == 'title.together' OR label == 'Watch together'")).firstMatch
        guard entry.waitForExistence(timeout: 5) else { app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.2)).tap(); return }
        entry.tap(); rest(1.5); shot("blade-together-sheet")
        let create = app.buttons["together.create"]
        guard create.waitForExistence(timeout: 5) else { app.swipeDown(); return }
        create.tap()
        if app.descendants(matching: .any)["together.group"].waitForExistence(timeout: 15) { rest(2.5); shot("blade-together") }
        let leave = app.buttons["together.leave"]
        for _ in 0..<4 where !(leave.exists && leave.isHittable) { app.swipeUp() }
        if leave.exists { leave.tap(); rest(1.5) }
        top(app)
    }
    /// A title's page, from the grid shown, brought up before it is touched.
    @MainActor
    private func open(_ app: XCUIApplication, _ name: String) -> Bool {
        let grid = app.descendants(matching: .any)["library.grid"]
        let card = grid.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name)).firstMatch
        for _ in 0..<12 where !(card.exists && card.isHittable && card.frame.minY < app.frame.maxY - 260) { nudge(app, by: 0.3); rest(0.7) }
        guard card.exists else { shot("no-" + name.prefix(5).lowercased()); return false }
        clearSavePassword(app, over: card)
        card.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.2)).tap()
        return app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 12)
    }
    @MainActor
    private func back(_ app: XCUIApplication) {
        let button = app.navigationBars.buttons.firstMatch
        if button.exists, button.isHittable { button.tap(); rest(1.5) }
    }
    @MainActor
    private func drags(_ app: XCUIApplication, _ page: String, _ count: Int) {
        for i in 1...count {
            let from = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.7))
            let to = from.withOffset(CGVector(dx: 0, dy: -0.28 * app.frame.height))
            from.press(forDuration: 0.08, thenDragTo: to, withVelocity: XCUIGestureVelocity(220), thenHoldForDuration: 0.7)
            rest(1.6)
            shot(String(format: "%@-%02d", page, i))
        }
    }
    @MainActor
    private func top(_ app: XCUIApplication) {
        for _ in 0..<3 { nudge(app, by: -1.4, fast: true) }
        rest(0.8)
    }
    /// A finger's drag: positive = toward the end of the page.
    @MainActor
    private func nudge(_ app: XCUIApplication, by fraction: Double, fast: Bool = false) {
        let from = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: fraction > 0 ? 0.78 : 0.3))
        let to = from.withOffset(CGVector(dx: 0, dy: -fraction * app.frame.height * 0.6))
        from.press(forDuration: 0.05, thenDragTo: to, withVelocity: fast ? .fast : XCUIGestureVelocity(600), thenHoldForDuration: 0.05)
    }
    @MainActor
    private func shot(_ name: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = "shot-" + name
        attachment.lifetime = .keepAlways
        add(attachment)
        print("MIRA-SHOT \(name) \(Int(Date().timeIntervalSince1970 * 1000))")
    }
    private func rest(_ seconds: Double) { Thread.sleep(forTimeInterval: seconds) }
}
