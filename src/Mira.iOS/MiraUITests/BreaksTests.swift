import XCTest

/// What happens around a playback that does not go straight on: Jellyfin away for a moment (alone, paused meanwhile, or
/// in a group), « Are you still watching? » answered from the reduced player, a group or a party left for another or for
/// good, subtitles added while a group watches, a link Mira cannot open. ios.yml runs them in the `recette` job, after
/// RecetteTests: the build's own tests already take most of its time.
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
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) > left + 2 }, timeout: 30), "The film does not go on at Play, at \(seconds(app) ?? -1) s. \(lastAsked())")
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

    /// A subtitle file someone adds to the film while the group watches it: offered over the picture, shown by a touch,
    /// without leaving the film; deleted, it goes and says so.
    @MainActor
    func testSubtitlesAddedInAGroup() throws {
        let app = home()
        openFilm(app, "Sprite Fright, 2021")
        makeGroup(app)
        let play = app.buttons["title.play"]
        for _ in 0..<4 where !(play.exists && play.isHittable) { app.swipeDown() }
        start(app, Self.spriteFright)
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) >= 1 }, timeout: 20), "The group's film never started")
        XCTAssertTrue(pause(app), "The player does not pause")
        let asked = playbackAsks().count
        mock("/Mock/Subtitles?id=\(Self.spriteFright)")
        let show = app.buttons["player.subtitles.show"]
        XCTAssertTrue(show.waitForExistence(timeout: 10), "Subtitles added while the film plays are not offered. \(lastAsked())")
        XCTAssertTrue(app.staticTexts["New subtitles: Spanish · SRT"].exists, "Not said: \(app.staticTexts.allElementsBoundByIndex.map(\.label))")
        capture("B5-new-subtitles")
        show.tap()
        let line = app.staticTexts["Hola a todos."]
        XCTAssertTrue(line.waitForExistence(timeout: 10), "« Show them » does not show the new subtitles. \(lastAsked())")
        XCTAssertEqual(playbackAsks().count, asked, "The film was opened again for a file beside it")
        capture("B5-new-subtitles-shown")
        mock("/Mock/Subtitles?id=\(Self.spriteFright)&gone=1")
        XCTAssertTrue(app.staticTexts["These subtitles were just deleted from the server."].waitForExistence(timeout: 10), "The subtitles deleted, nothing says so")
        XCTAssertTrue(line.waitForNonExistence(timeout: 5), "The deleted subtitles still show")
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
        mock("/Mock/ShortEpisodes?more=5")
        let ids = ["e1", "e2", "e3", "f4", "f5", "f6", "f7", "f8"].map { $0.padding(toLength: 32, withPad: "0", startingAt: 0) }
        let starts = ids.map { reports("/Start", item: $0) }, ends = ids.map { reports("/Stopped", item: $0) }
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
        XCTAssertTrue(pause(app), "The player does not pause")
        let minimize = app.buttons["player.minimize"]
        XCTAssertTrue(reveal(minimize, app), "The player shows no Reduce button")
        minimize.tap()
        let play = app.buttons["mini.play"]
        XCTAssertTrue(play.waitForExistence(timeout: 10), "The reduced player has no Play")
        // An episode lasts 10 s: on a slow Mac the first one is over before the pause (2026-12-27: 24 s to reach it), so
        // the three are counted from the one paused here.
        XCTAssertTrue(waitFor({
            if play.label == "Pause" { play.tap() }
            Thread.sleep(forTimeInterval: 2)
            return play.label == "Play"
        }, timeout: 30), "The reduced player does not pause: \(play.label)")
        let paused = ids.indices.last { reports("/Start", item: ids[$0]) > starts[$0] } ?? 0
        guard paused + 4 < ids.count else { return XCTFail("Episode \(paused + 1) was already playing when the player was paused") }
        let last = paused + 3, held = paused + 4
        play.tap()
        XCTAssertTrue(waitForReport("/Start", item: ids[last], timeout: 120, after: starts[last]), "The episodes did not follow each other in the reduced player. \(lastAsked())")
        XCTAssertTrue(waitForReport("/Stopped", item: ids[last], timeout: 40, after: ends[last]), "Episode \(last + 1) never ended")
        Thread.sleep(forTimeInterval: 5)
        XCTAssertEqual(reports("/Start", item: ids[held]), starts[held], "After three episodes with nothing touched, the next one did not wait")
        XCTAssertTrue(waitForLabel(play, "Play", timeout: 5), "The reduced player does not offer to play on: \(play.label)")
        capture("B5-still-watching-reduced")
        play.tap()
        XCTAssertTrue(waitForReport("/Start", item: ids[held], timeout: 20, after: starts[held]), "Play did not start the next episode. \(lastAsked())")
    }

    /// A film still coming, played up to what has arrived: a jump back plays again from there, paused meanwhile or not
    /// (Apple's player, held by the segment that is not there, stood still), and paused while it waits, it stays paused once
    /// the rest has come (it started again by itself).
    @MainActor
    func testArrivingPaused() throws {
        XCUIApplication().terminate()
        let app = home()
        mock("/Mock/Arriving")
        openTab(app, "tab.movies")
        let film = app.buttons["arriving." + String(repeating: "a1", count: 20)]
        XCTAssertTrue(film.waitForExistence(timeout: 25), "Movies has no film still coming")
        film.tap()
        let sheet = app.buttons["arriving.play"]
        XCTAssertTrue(sheet.waitForExistence(timeout: 5), "Its poster opened no sheet")
        sheet.tap()
        let back = app.buttons["player.back10"], play = app.buttons["player.play"], small = app.buttons["mini.play"]
        let note = app.descendants(matching: .any)["player.note"], minimize = app.buttons["player.minimize"]
        XCTAssertTrue(back.waitForExistence(timeout: 30), "Its player never opened. \(lastAsked())")
        XCTAssertTrue(note.waitForExistence(timeout: 45), "Nothing said the rest isn't here, at \(seconds(app) ?? -1) s")
        Thread.sleep(forTimeInterval: 10)
        let edge = try XCTUnwrap(seconds(app), "The timeline says no time")
        XCTAssertTrue(reveal(back, app), "The player shows no Back 10 seconds")
        back.tap()
        XCTAssertTrue(waitFor({ (seconds(app) ?? edge) < edge - 5 }, timeout: 5), "Back 10 seconds does nothing while the rest is waited for, at \(seconds(app) ?? -1) s")
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) >= edge - 2 }, timeout: 40), "It does not play again from there, at \(seconds(app) ?? -1) s. \(lastAsked())")
        XCTAssertTrue(note.waitForExistence(timeout: 20), "At the end of what has arrived again, nothing says so")

        // Paused there (in the reduced player: the big one shows its wheel), then back: still paused, and Play plays.
        pauseReduced()
        app.descendants(matching: .any)["mini"].tap()
        XCTAssertTrue(reveal(back, app), "The player did not come back")
        back.tap()
        XCTAssertTrue(waitFor({ (seconds(app) ?? edge) < edge - 5 }, timeout: 5), "Back 10 seconds does nothing while paused, at \(seconds(app) ?? -1) s")
        Thread.sleep(forTimeInterval: 5)
        XCTAssertTrue(reveal(play, app), "The player shows no Play")
        XCTAssertEqual(play.label, "Play", "Paused, it plays by itself after a jump back")
        play.tap()
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) >= edge - 2 }, timeout: 40), "Back while paused, then Play: it does not play, at \(seconds(app) ?? -1) s. \(lastAsked())")
        XCTAssertTrue(note.waitForExistence(timeout: 20), "At the end of what has arrived a third time, nothing says so")

        // Paused there, the rest comes: still paused.
        pauseReduced()
        mock("/Mock/Arrived?seconds=999")
        Thread.sleep(forTimeInterval: 15)
        XCTAssertEqual(small.label, "Play", "Paused while it waited, the film plays on by itself")
        app.descendants(matching: .any)["mini"].tap()
        XCTAssertTrue(reveal(play, app), "The player did not come back")
        let left = try XCTUnwrap(seconds(app), "The timeline says no time")
        XCTAssertEqual(left, edge, accuracy: 3, "The film is not where it was paused")
        play.tap()
        XCTAssertTrue(waitFor({ (seconds(app) ?? 0) > left + 2 }, timeout: 30), "The film does not go on at Play, at \(seconds(app) ?? -1) s. \(lastAsked())")
        closePlayer(app)

        func pauseReduced() {
            XCTAssertTrue(reveal(minimize, app), "The player shows no Reduce button")
            minimize.tap()
            XCTAssertTrue(small.waitForExistence(timeout: 10), "The reduced player has no Pause")
            XCTAssertEqual(small.label, "Pause")
            small.tap()
            XCTAssertTrue(waitForLabel(small, "Play", timeout: 5), "Pause does nothing while the rest is waited for")
        }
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

    /// The administrator renamed the account on Jellyfin: its session stays good, and Mira learns the new name (B1-20).
    @MainActor
    func testRenamedAccount() throws {
        let app = home()
        mock("/Mock/Rename?name=Alicia")
        app.terminate()
        app.launchArguments.removeAll { $0 == "-mira-reset" }
        app.launch()
        XCTAssertTrue(app.buttons["tab.settings"].waitForExistence(timeout: 20), "Mira opened again did not reach the library")
        openSettings(app)
        XCTAssertTrue(app.descendants(matching: .any)["Alicia"].firstMatch.waitForExistence(timeout: 15), "Settings keeps the name of before. \(shown(app, ["StaticText", "Other"]))")
    }

    /// Jellyfin keeps « Comédie » beside « Comedy »: one line in the filters, asked under both names (C6-O2).
    @MainActor
    func testOneLinePerGenre() throws {
        let app = home()
        openTab(app, "tab.movies")
        let chip = app.buttons["Genre"].firstMatch
        XCTAssertTrue(chip.waitForExistence(timeout: 15), "Movies has no Genre filter")
        chip.tap()
        let comedy = app.buttons.matching(NSPredicate(format: "label == 'Comedy'"))
        XCTAssertTrue(comedy.firstMatch.waitForExistence(timeout: 10), "The Genre filter has no Comedy")
        XCTAssertFalse(app.buttons["Comédie"].exists, "« Comédie » beside « Comedy »")
        settle()
        capture("B7-one-line-per-genre")
        comedy.firstMatch.tap()
        XCTAssertTrue(app.staticTexts["3 movies"].waitForExistence(timeout: 10), "« Comedy » leaves out the film filed under « Comédie »")
        XCTAssertTrue(app.buttons["Sprite Fright, 2021"].firstMatch.exists, "The film filed under « Comédie » is not there")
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
