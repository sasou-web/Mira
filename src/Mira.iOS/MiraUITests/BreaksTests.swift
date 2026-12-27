import XCTest

/// What happens around a playback that does not go straight on: Jellyfin away for a moment (alone, paused meanwhile, or
/// in a group), « Are you still watching? » answered from the reduced player, a group or a party left for another or for
/// good, a link Mira cannot open. ios.yml runs them in the `recette` job, after RecetteTests: the build's own tests already
/// take most of its time.
final class BreaksTests: MiraUITestCase {
    static let spriteFright = "b8c7d0e9f2a31b4c5d6e7f8a9b0c1d2e"

    /// Jellyfin away while a film plays; paused meanwhile in the reduced player: back, the film waits paused where it was,
    /// and goes on at Play (it played on by itself before 2026-12-26, with nobody in front of it).
    @MainActor
    func testBreakPaused() throws {
        let app = home()
        openFilm(app, "Sprite Fright, 2021")
        start(app, Self.spriteFright)
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) >= 1 }, timeout: 20), "The film never started")
        // The stand-in's clip runs out after 10 s of a film of 10 min: a cut, and Jellyfin asked does not answer.
        mock("/Mock/Down")
        XCTAssertTrue(app.descendants(matching: .any)["player.waiting"].waitForExistence(timeout: 45), "Jellyfin away, the player does not say it waits")
        capture("B1-break")
        let minimize = app.buttons["player.minimize"]
        XCTAssertTrue(reveal(minimize, app), "The player shows no Reduce button")
        minimize.tap()
        XCUIDevice.shared.orientation = .portrait
        let play = app.buttons["mini.play"]
        XCTAssertTrue(play.waitForExistence(timeout: 10), "The reduced player has no Pause")
        XCTAssertEqual(play.label, "Pause", "The film is said paused while it waits for Jellyfin")
        play.tap()
        XCTAssertTrue(waitForLabel(play, "Play", timeout: 5), "Pause does nothing while Jellyfin is away")
        let asked = playbackAsks().count
        mock("/Mock/Up?whole=1")
        XCTAssertTrue(waitFor({ playbackAsks().count > asked }, timeout: 30), "Jellyfin back, the film is not asked again. \(lastAsked())")
        Thread.sleep(forTimeInterval: 6)
        XCTAssertEqual(play.label, "Play", "Paused while Jellyfin was away, the film plays on by itself")
        app.descendants(matching: .any)["mini"].tap()
        let big = app.buttons["player.play"]
        XCTAssertTrue(reveal(big, app), "The player did not come back")
        let left = try XCTUnwrap(seconds(app), "The timeline says no time")
        XCTAssertEqual(left, 10, accuracy: 3, "The film is not where Jellyfin left it")
        capture("B1-break-over")
        big.tap()
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) > left + 2 }, timeout: 30), "The film does not go on at Play")
        closePlayer(app)
    }

    /// The same in a group: back, this iPhone says it is paused, Jellyfin sends it where the others are, and it plays on
    /// with them (it stayed on its last picture before 2026-12-26: said to be playing, Jellyfin started the others only).
    @MainActor
    func testBreakInAGroup() throws {
        let app = home()
        openFilm(app, "Sprite Fright, 2021")
        makeGroup(app)
        let play = app.buttons["title.play"]
        for _ in 0..<4 where !(play.exists && play.isHittable) { app.swipeDown() }
        start(app, Self.spriteFright)
        let big = app.buttons["player.play"]
        XCTAssertTrue(reveal(big, app), "The player shows no Play button")
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) >= 1 }, timeout: 20), "The group's film never started")
        mock("/Mock/Down?socket=keep")
        XCTAssertTrue(app.descendants(matching: .any)["player.waiting"].waitForExistence(timeout: 45), "Jellyfin away, the player does not say it waits")
        mock("/Mock/Up?whole=1")
        XCTAssertTrue(reveal(big, app), "The player closed with the break")
        XCTAssertTrue(waitFor({ big.exists && big.label == "Pause" && (seconds(app) ?? 0) > 13 }, timeout: 40),
                      "Back in the group, the film does not play on: \(big.exists ? big.label : "no Play") at \(seconds(app) ?? -1) s. \(lastAsked())")
        let at = seconds(app) ?? 0
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) > at + 2 }, timeout: 15), "Said to be playing, the film stands still at \(at) s")
        capture("B2-break-group")
        closePlayer(app)
        leaveGroup(app)
    }

    /// A friend's group opened by its link while already in one: out of the first, into theirs. Jellyfin says both through
    /// the same socket, closed at the first before 2026-12-26 (« Jellyfin didn’t answer »).
    @MainActor
    func testGroupLinkFromAnother() throws {
        let app = home()
        openFilm(app, "Sprite Fright, 2021")
        makeGroup(app)
        mock("/Mock/OtherGroup")
        let joins = syncs("Join").count
        openLink(app, URL(string: "mira://ensemble/0a1b2c3d4e5f60718293a4b5c6d7e8f9?server="
            + "http://\(Self.server)".addingPercentEncoding(withAllowedCharacters: .alphanumerics)! + "&hote=Alex")!)
        let button = app.buttons["tab.group"]
        let alex = app.descendants(matching: .any).matching(NSPredicate(format: "identifier == 'group.person' AND label BEGINSWITH 'Alex'")).firstMatch
        XCTAssertTrue(waitFor({ syncs("Join").count > joins }, timeout: 15), "The link asked for no group. \(shown(app))")
        // Past the 6 s it waits for Jellyfin's word, then said out of both.
        Thread.sleep(forTimeInterval: 8)
        XCTAssertTrue(button.waitForExistence(timeout: 5), "The link left Mira in no group. \(lastAsked())")
        button.tap()
        XCTAssertTrue(alex.waitForExistence(timeout: 10), "The link did not join Alex's group. \(shown(app, ["Other", "Button"]))")
        settle()
        capture("B3-other-group")
        app.buttons["group.leave"].tap()
        XCTAssertTrue(button.waitForNonExistence(timeout: 15), "Leaving Alex's group did not take the button away")
    }

    /// A party's guest leaves the group from the player: out of the party, back to the sign-in, as from the party's page
    /// (Mira joined the group again a moment later before 2026-12-26).
    @MainActor
    func testPartyLeftFromThePlayer() throws {
        let app = launch(language: "en", locale: "en_US")
        XCTAssertTrue(app.textFields["login.address"].waitForExistence(timeout: 10), "No sign-in screen")
        // A link Mira cannot open, before any sign-in: said on this page (it waited, unseen, for the next sign-in before
        // 2026-12-26).
        app.open(URL(string: "mira://connect")!)
        let message = app.descendants(matching: .any)["login.message"]
        XCTAssertTrue(message.waitForExistence(timeout: 10), "A link that opens nothing says nothing on the sign-in screen")
        XCTAssertTrue(message.label.contains("can’t open this link"), "Not said: \(message.label)")
        capture("B4-bad-link")
        app.open(URL(string: "mira://party/samsam-party-link-0001?server=" + "http://\(Self.server)".addingPercentEncoding(withAllowedCharacters: .alphanumerics)!)!)
        let name = app.textFields["party.name"]
        XCTAssertTrue(name.waitForExistence(timeout: 15), "The party's screen did not open")
        focus(name)
        name.typeText("Léa")
        let joins = syncs("GuestJoin").count, logouts = syncs("GuestLogout").count
        // Sam's group is there, a film on it.
        mock("/Mock/PartyGroup?item=\(Self.sintel)")
        let before = reports("/Start", item: Self.sintel)
        app.buttons["party.join"].tap()
        XCTAssertTrue(waitForReport("/Start", item: Self.sintel, timeout: 40, after: before), "The group's film did not open on the guest's iPhone. \(lastAsked())")
        let options = app.buttons["player.more"]
        // Opened while the film plays, its chapters named: drawn again four times a second, this menu never came to rest
        // before 2026-12-27 (PlayerModel.chapterNow).
        XCTAssertTrue(reveal(options, app), "The player has no options")
        options.tap()
        let leave = app.buttons["Leave the group"]
        XCTAssertTrue(leave.waitForExistence(timeout: 5), "The player's options have no Leave the group")
        capture("B4-party-player")
        leave.tap()
        XCTAssertTrue(app.textFields["login.address"].waitForExistence(timeout: 15), "Leaving the group from the player did not leave the party. \(lastAsked())")
        XCTAssertTrue(waitFor({ syncs("GuestLogout").count > logouts }, timeout: 10), "The guest's session was not ended")
        Thread.sleep(forTimeInterval: 5)
        XCTAssertEqual(syncs("GuestJoin").count, joins + 1, "The guest joined the group again after leaving it")
    }

    /// « Are you still watching? » with the player reduced: its Play is the answer, the next episode starts (it played the
    /// episode just ended again before 2026-12-26).
    @MainActor
    func testStillWatchingReduced() throws {
        mock("/Mock/ShortEpisodes?more=2")
        let ids = ["e1", "f4", "f5"].map { $0.padding(toLength: 32, withPad: "0", startingAt: 0) }
        let starts = ids.map { reports("/Start", item: $0) }, ends = reports("/Stopped", item: ids[1])
        let app = home()
        openTab(app, "tab.shows")
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 15), "No card for Pioneer One")
        tapCard(app, series)
        let first = app.buttons["episode.play.1"]
        for _ in 0..<5 where !(first.exists && first.isHittable) { app.swipeUp() }
        XCTAssertTrue(first.exists, "Pioneer One's page has no episode 1")
        first.tap()
        XCTAssertTrue(waitForReport("/Start", item: ids[0], timeout: 30, after: starts[0]), "Jellyfin never heard that episode 1 started")
        // Paused while the player is reduced: from the last touch on, three episodes start by themselves.
        let big = app.buttons["player.play"]
        XCTAssertTrue(reveal(big, app), "The player shows no Play button")
        if big.label == "Pause" { big.tap() }
        let minimize = app.buttons["player.minimize"]
        XCTAssertTrue(reveal(minimize, app), "The player shows no Reduce button")
        minimize.tap()
        let play = app.buttons["mini.play"]
        XCTAssertTrue(play.waitForExistence(timeout: 10), "The reduced player has no Play")
        play.tap()
        XCTAssertTrue(waitForReport("/Start", item: ids[1], timeout: 120, after: starts[1]), "The episodes did not follow each other in the reduced player. \(lastAsked())")
        XCTAssertTrue(waitForReport("/Stopped", item: ids[1], timeout: 40, after: ends), "Episode 4 never ended")
        Thread.sleep(forTimeInterval: 5)
        XCTAssertEqual(reports("/Start", item: ids[2]), starts[2], "After three episodes with nothing touched, the next one did not wait")
        XCTAssertTrue(waitForLabel(play, "Play", timeout: 5), "The reduced player does not offer to play on: \(play.label)")
        capture("B5-still-watching-reduced")
        play.tap()
        XCTAssertTrue(waitForReport("/Start", item: ids[2], timeout: 20, after: starts[2]), "Play did not start the next episode. \(lastAsked())")
    }

    /// A title removed from Jellyfin since its card was drawn: its page says so, with nothing to ask again.
    @MainActor
    func testRemovedTitle() throws {
        let app = home()
        openTab(app, "tab.movies")
        let card = app.buttons["Sprite Fright, 2021"].firstMatch
        XCTAssertTrue(card.waitForExistence(timeout: 15), "No card for Sprite Fright")
        mock("/Mock/Gone?id=\(Self.spriteFright)")
        tapCard(app, card)
        XCTAssertTrue(app.staticTexts["This title is no longer on Jellyfin"].waitForExistence(timeout: 20), "A title removed from Jellyfin is not said. \(shown(app, ["StaticText"]))")
        XCTAssertFalse(app.buttons["Try again"].exists, "A title removed from Jellyfin can be asked again")
        settle()
        capture("B6-removed-title")
    }

    // MARK: Helpers

    @MainActor
    private func home() -> XCUIApplication {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        return app
    }

    @MainActor
    private func openFilm(_ app: XCUIApplication, _ name: String) {
        openTab(app, "tab.movies")
        let card = app.buttons[name].firstMatch
        XCTAssertTrue(card.waitForExistence(timeout: 15), "No card for \(name)")
        tapCard(app, card)
        XCTAssertTrue(app.buttons["title.play"].waitForExistence(timeout: 10), "\(name)'s page has no Play")
    }

    /// A link touched in another app while Mira runs: XCUIApplication.open starts Mira again, out of its group and its
    /// account. iOS may ask first whether to open it in Mira.
    @MainActor
    private func openLink(_ app: XCUIApplication, _ link: URL) {
        XCUIDevice.shared.system.open(link)
        let ask = XCUIApplication(bundleIdentifier: "com.apple.springboard").buttons["Open"]
        if ask.waitForExistence(timeout: 5) { ask.tap() }
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 15), "The link did not bring Mira back")
    }

    /// Play on the title's page, until Jellyfin hears of it, the player sideways.
    @MainActor
    private func start(_ app: XCUIApplication, _ item: String) {
        let before = reports("/Start", item: item)
        app.buttons["title.play"].tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(waitForReport("/Start", item: item, timeout: 30, after: before), "Jellyfin never heard that the film started. \(lastAsked())")
    }

    /// « Watch together » → « Create a group » from « … » of the title's page.
    @MainActor
    private func makeGroup(_ app: XCUIApplication) {
        app.buttons["title.more"].tap()
        let together = app.buttons.matching(NSPredicate(format: "identifier == 'title.together' OR label == 'Watch together'")).firstMatch
        XCTAssertTrue(together.waitForExistence(timeout: 5), "« … » has no Watch together")
        settle()
        together.tap()
        let create = app.buttons["together.create"]
        XCTAssertTrue(create.waitForExistence(timeout: 5), "Watch together has no Create a group")
        settle()
        create.tap()
        XCTAssertTrue(app.descendants(matching: .any)["together.group"].waitForExistence(timeout: 15), "Making a group did not show it on the title page")
    }

    @MainActor
    private func leaveGroup(_ app: XCUIApplication) {
        let button = app.buttons["tab.group"]
        XCTAssertTrue(button.waitForExistence(timeout: 5), "No group button over the tabs while in a group")
        button.tap()
        let leave = app.buttons["group.leave"]
        XCTAssertTrue(leave.waitForExistence(timeout: 5), "The group button did not open the group's sheet")
        leave.tap()
        XCTAssertTrue(button.waitForNonExistence(timeout: 15), "Leaving the group did not take its button away")
    }
}
