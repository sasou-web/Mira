import Synchronization
import XCTest

/// The iPhone steps of the short recette (I1 to I14, /mnt/project-files/recette-courte of the project, tools/recette)
/// that the simulator can play instead of a person: each test is named after its step, and its captures begin with the
/// step's code (I3-…), which tools/recette/report.mjs puts beside the step. ios.yml runs them in a job of their own
/// (`recette`), beside the other UI tests. What only a real iPhone can tell (AltStore, the touch itself, the screen, 4G
/// and Wi-Fi, the lock screen) stays on the list a person goes through: tools/recette/steps.json says what.
final class RecetteTests: MiraUITestCase {
    static let earthfall = "e1".padding(toLength: 32, withPad: "0", startingAt: 0)
    static let manFromMars = "e2".padding(toLength: 32, withPad: "0", startingAt: 0)
    static let aloneInTheNight = "e3".padding(toLength: 32, withPad: "0", startingAt: 0)

    /// I2: a touch on a card of Continue watching resumes where it was left, the player and Jellyfin both told so.
    @MainActor
    func testI2ResumeWhereLeft() throws {
        let app = home()
        let left = try XCTUnwrap(leftAt(Self.sintel), "The stand-in Jellyfin has no place where Sintel was left")
        let card = app.buttons.matching(NSPredicate(format: "identifier == 'home.continue' AND label == 'Resume Sintel'")).firstMatch
        XCTAssertTrue(card.waitForExistence(timeout: 10), "Continue watching has no card to resume Sintel")
        clearSavePassword(app, over: card)
        for _ in 0..<3 where !card.isHittable { card.swipeLeft() }
        // Other tests may have played Sintel before this one: only this start counts.
        let before = reports("/Start", item: Self.sintel), touched = Date()
        card.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(waitForReport("/Start", item: Self.sintel, timeout: 30, after: before), "Jellyfin never heard that Sintel started")
        XCTAssertTrue(pause(app), "The player does not pause")
        // It played until the pause, which a busy simulator takes seconds to do: never further than the time that went by.
        let played = Date().timeIntervalSince(touched)
        let at = try XCTUnwrap(seconds(app), "The timeline says no time")
        XCTAssertTrue(at >= left - 3 && at <= left + played, "Resumed at \(at) s after \(played) s at most, left at \(left) s")
        let told = startedAt(Self.sintel)
        XCTAssertEqual(told ?? -100, left, accuracy: 3, "Jellyfin heard that it started at \(told.map { "\($0) s" } ?? "no time"), left at \(left) s")
        capture("I2-resume")
        closePlayer(app)
    }

    /// I3: the audio and the subtitles chosen in an episode go on to the next one, which starts by itself at the end.
    /// French here (the stand-in's other language), Japanese in the recette: the same rule (TrackNames.same).
    @MainActor
    func testI3NextEpisodeKeepsTracks() throws {
        mock("/Mock/ShortEpisodes")
        let app = home()
        openEpisode(app, 2)
        XCTAssertTrue(waitForReport("/Start", item: Self.manFromMars, timeout: 30), "Jellyfin never heard that episode 2 started")
        XCTAssertTrue(pause(app), "The player does not pause")
        choose(app, "French", in: "audio")
        XCTAssertTrue(waitFor({ self.playbackAsks().contains { $0["item"] as? String == Self.manFromMars && $0["audio"] as? Int == 2 } }, timeout: 20),
                      "Choosing French did not ask Jellyfin for the French audio: \(playbackAsks())")
        XCTAssertTrue(pause(app), "The player does not pause")
        choose(app, "French", in: "subtitles")
        settle()
        capture("I3-tracks")
        let play = app.buttons["player.play"]
        XCTAssertTrue(reveal(play, app), "The player shows no Play button")
        // Only what is asked from now on: the stand-in keeps every ask of the run (keeping a season asks for episode 3).
        let asked = playbackAsks().count
        if play.label == "Play" { play.tap() }
        // The clip lasts 10 s, as long as the episode: its end, then the next one, by itself.
        var next: [String: Any]?
        XCTAssertTrue(waitFor({
            next = self.playbackAsks().dropFirst(asked).last { $0["item"] as? String == Self.aloneInTheNight }
            return next != nil
        }, timeout: 60), "Episode 3 never started by itself after episode 2")
        XCTAssertEqual(next?["audio"] as? Int, 2, "Episode 3 did not keep the French audio: \(next ?? [:])")
        XCTAssertEqual(next?["subtitles"] as? Int, 3, "Episode 3 did not keep the French subtitles: \(next ?? [:])")
        XCTAssertTrue(waitForReport("/Start", item: Self.aloneInTheNight, timeout: 30), "Jellyfin never heard that episode 3 started")
        XCTAssertTrue(pause(app), "The player does not pause")
        capture("I3-next-episode")
        closePlayer(app)
    }

    /// I4: +10 s three times quickly is 30 s on, the bar never going back on its way; a double tap on each side; the
    /// sweeps of brightness and volume move nothing in the title; pinched; pulled down, the player shrinks over the tabs.
    @MainActor
    func testI4Gestures() throws {
        let app = home()
        openSintel(app)
        XCTAssertTrue(pause(app), "The player does not pause")
        let back = app.buttons["player.back10"], forward = app.buttons["player.forward10"]
        XCTAssertTrue(reveal(back, app), "The player has no Back 10 seconds")
        back.tap()
        back.tap()
        Thread.sleep(forTimeInterval: 1.5)
        let from = try XCTUnwrap(seconds(app), "The timeline says no time")
        XCTAssertTrue(forward.exists, "The player has no Forward 10 seconds")
        forward.tap()
        forward.tap()
        forward.tap()
        var seen: [Double] = []
        let deadline = Date().addingTimeInterval(4)
        while Date() < deadline {
            if let now = seconds(app) { seen.append(now) }
            Thread.sleep(forTimeInterval: 0.2)
        }
        let went = zip(seen, seen.dropFirst()).filter { $1 < $0 - 0.5 }
        XCTAssertTrue(went.isEmpty, "The bar went back on the way: \(seen)")
        XCTAssertEqual(seen.last ?? -100, from + 30, accuracy: 2, "Three times +10 s from \(from) s: \(seen)")
        capture("I4-plus-thirty")

        // A double tap on the right, then on the left: 10 s each way.
        let before = seconds(app) ?? 0
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.86, dy: 0.5)).doubleTap()
        XCTAssertTrue(waitFor({ (self.seconds(app) ?? 0) >= before + 8 }, timeout: 4), "A double tap on the right did not go 10 s on: \(seconds(app) ?? -1)")
        Thread.sleep(forTimeInterval: 1)
        let after = seconds(app) ?? 0
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.14, dy: 0.5)).doubleTap()
        XCTAssertTrue(waitFor({ (self.seconds(app) ?? 1000) <= after - 8 }, timeout: 4), "A double tap on the left did not go 10 s back: \(seconds(app) ?? -1)")
        Thread.sleep(forTimeInterval: 1.5)

        // Brightness on the left, volume on the right: the title stays where it is.
        let still = seconds(app) ?? 0
        sweep(app, from: CGVector(dx: 0.12, dy: 0.35), to: CGVector(dx: 0.12, dy: 0.75))
        capture("I4-brightness")
        sweep(app, from: CGVector(dx: 0.88, dy: 0.75), to: CGVector(dx: 0.88, dy: 0.35))
        capture("I4-volume")
        XCTAssertEqual(seconds(app) ?? -100, still, accuracy: 1.5, "A sweep of brightness or volume moved the title")
        XCTAssertTrue(app.buttons["player.play"].exists, "The player left after the sweeps")

        // Pinched open: the picture fills the screen (seen on the capture, nothing to read from it).
        app.windows.firstMatch.pinch(withScale: 2.5, velocity: 2)
        Thread.sleep(forTimeInterval: 1)
        capture("I4-pinched")
        app.windows.firstMatch.pinch(withScale: 0.4, velocity: -2)
        Thread.sleep(forTimeInterval: 1)

        // Pulled down from the middle: the bar over the tabs.
        sweep(app, from: CGVector(dx: 0.55, dy: 0.3), to: CGVector(dx: 0.55, dy: 0.95))
        XCUIDevice.shared.orientation = .portrait
        let bar = app.descendants(matching: .any)["mini"]
        XCTAssertTrue(bar.waitForExistence(timeout: 10), "Pulled down, the player did not shrink over the tabs")
        settle()
        capture("I4-pulled-down")
        let close = app.buttons["mini.close"]
        for _ in 0..<2 where !close.waitForExistence(timeout: 3) { app.swipeDown() }
        close.tap()
    }

    /// I5 and I6: an episode whose season « Sync the season » set (Windows or the Mac, kept on Jellyfin by Mira's
    /// extension): its subtitles chosen, they are 0.3 s earlier without a touch, Delay says so; then they show at their
    /// time, readable over the picture. Played from a copy kept here: the stand-in Jellyfin plays its files as they are,
    /// whose subtitles iOS's player draws by itself (Mira shifts only those it draws: a conversion's, a copy's); the
    /// same sync on a conversion is the real anime step's.
    @MainActor
    func testI6SeasonSyncedSubtitles() throws {
        mock("/Mock/SeasonSync")
        let app = home()
        openTab(app, "tab.shows")
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 15), "No card for Pioneer One")
        tapCard(app, series)
        keepSeason(app, shot: "I6-season-kept")
        let episode = app.buttons["episode.play.3"]
        XCTAssertTrue(episode.waitForExistence(timeout: 10), "Pioneer One's page has no episode 3")
        center(episode, app)
        episode.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(pause(app), "The player does not pause")
        choose(app, "French", in: "subtitles")
        Thread.sleep(forTimeInterval: 2)
        let tracks = app.buttons["player.tracks"]
        XCTAssertTrue(reveal(tracks, app), "The player has no Audio and subtitles")
        tracks.tap()
        // The delay's button, as a menu of iOS gives it: by its id, its label, or the delay it shows.
        let delay = app.buttons.matching(NSPredicate(format: "identifier == 'player.subtitleDelay' OR label BEGINSWITH 'Reset the subtitle delay'")).firstMatch
        XCTAssertTrue(delay.waitForExistence(timeout: 5), "No Subtitle delay in the menu with French subtitles: \(app.buttons.allElementsBoundByIndex.map(\.label))")
        // « Reset the subtitle delay (−0.3 s) »: what VoiceOver reads of the button showing « −0.3 s ».
        XCTAssertEqual(delay.label, "Reset the subtitle delay (−0.3 s)", "The season's sync was not applied: Delay says \(delay.label)")
        Thread.sleep(forTimeInterval: 1)
        capture("I6-delay")
        // iOS's own subtitle styles, a page further in the same menu.
        let look = app.buttons.matching(NSPredicate(format: "identifier == 'player.captionStyle' OR label == 'Subtitle look'")).firstMatch
        XCTAssertTrue(look.exists, "No Subtitle look in the menu with French subtitles")
        look.tap()
        Thread.sleep(forTimeInterval: 1.5)
        capture("I6-look")
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.08, dy: 0.5)).tap()
        Thread.sleep(forTimeInterval: 1)

        // From the start: « Bonjour, tout le monde. » (1 s to 4 s in the file, 0.7 s to 3.7 s once synced).
        let back = app.buttons["player.back10"]
        XCTAssertTrue(reveal(back, app), "The player has no Back 10 seconds")
        back.tap()
        let play = app.buttons["player.play"]
        if play.label == "Play" { play.tap() }
        let line = app.staticTexts["Bonjour, tout le monde."]
        XCTAssertTrue(line.waitForExistence(timeout: 8), "The subtitle line never showed at its time")
        capture("I5-subtitles")
        XCTAssertTrue(pause(app), "The player does not pause")
        closePlayer(app)
    }

    /// I8: Movies' filters « 4K » and « Audio · French » together, asked of Jellyfin as such, then Reset; back from a
    /// title, the grid is where it was left.
    @MainActor
    func testI8MoviesFilters() throws {
        let app = home()
        openTab(app, "tab.movies")
        XCTAssertTrue(app.staticTexts["8 movies"].waitForExistence(timeout: 15), "Movies does not count its 8 films")
        mock("/Mock/Grid")
        pick(app, chip: app.buttons["library.picture"], "4K")
        XCTAssertTrue(app.staticTexts["2 movies"].waitForExistence(timeout: 10), "« 4K » did not leave the two films in 4K")
        let audio = app.buttons.matching(NSPredicate(format: "label == 'Audio language'")).firstMatch
        for _ in 0..<4 where !onScreen(audio, app) { swipeChips(app, toward: audio) }
        pick(app, chip: audio, "French")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label == 'Audio · French'")).firstMatch.waitForExistence(timeout: 10),
                      "The chip does not say Audio · French")
        XCTAssertTrue(app.staticTexts["2 movies"].waitForExistence(timeout: 10), "« 4K » with « Audio · French »: not the two films")
        let asked = grid().last ?? [:]
        XCTAssertEqual(asked["is4K"] as? String, "true", "Jellyfin was not asked for 4K: \(asked)")
        XCTAssertTrue((asked["audioLanguages"] as? String)?.contains("fr") == true, "Jellyfin was not asked for French audio: \(asked)")
        settle()
        capture("I8-filters")
        let reset = app.buttons.matching(NSPredicate(format: "label == 'Reset'")).firstMatch
        for _ in 0..<4 where !onScreen(reset, app) { swipeChips(app, toward: reset) }
        XCTAssertTrue(onScreen(reset, app), "No Reset with two filters on: \(reset.exists ? "\(reset.frame)" : "none")")
        reset.tap()
        XCTAssertTrue(app.staticTexts["8 movies"].waitForExistence(timeout: 10), "Reset did not bring the 8 films back")

        // Scrolled down, a title opened, back: the same place.
        app.swipeUp()
        settle()
        let last = app.buttons["Sprite Fright, 2021"].firstMatch
        XCTAssertTrue(last.waitForExistence(timeout: 5) && last.isHittable, "Sprite Fright is not on screen once Movies scrolled")
        let place = last.frame
        tapCard(app, last)
        XCTAssertTrue(app.buttons["title.play"].waitForExistence(timeout: 10), "Sprite Fright's page did not open")
        app.navigationBars.buttons.firstMatch.tap()
        XCTAssertTrue(last.waitForExistence(timeout: 10), "Back from the title, Sprite Fright is gone")
        settle()
        XCTAssertEqual(last.frame.minY, place.minY, accuracy: 4, "Back from a title, the grid moved: \(place.minY) → \(last.frame.minY)")
        capture("I8-grid-kept")
    }

    /// I10: Mira sent to the background while a film plays, then brought back: the film where it was, playing on.
    @MainActor
    func testI10BackgroundAndBack() throws {
        let app = home()
        openSintel(app)
        let play = app.buttons["player.play"]
        let shown = reveal(play, app)
        XCTAssertTrue(shown && waitForLabel(play, "Pause", timeout: 15), "Sintel does not play: \(play.exists ? play.label : "no button"), at \(seconds(app).map { "\($0) s" } ?? "no time")")
        // Back to the start: the sound goes on in the background (the trailer lasts 52 s, resumed at 40 %), and it must
        // not reach its end while away.
        let back10 = app.buttons["player.back10"]
        // As many times as it takes: the film plays on between two touches, and a slow simulator leaves it far ahead.
        for _ in 0..<6 where (seconds(app) ?? 60) >= 10 && reveal(back10, app) { back10.tap() }
        Thread.sleep(forTimeInterval: 2)
        let before = try XCTUnwrap(seconds(app), "The timeline says no time")
        XCTAssertLessThan(before, 15, "Back 10 seconds did not bring Sintel near its start: \(before) s")
        print("MIRA-RECETTE background: left at \(before) s")
        XCUIDevice.shared.press(.home)
        Thread.sleep(forTimeInterval: 15)
        app.activate()
        XCTAssertTrue(reveal(play, app), "Back in Mira, the player is gone")
        let back = try XCTUnwrap(seconds(app), "The timeline says no time")
        XCTAssertGreaterThanOrEqual(back, before - 1, "Back in Mira, the film went back: \(before) → \(back) s")
        // Shown again first: the controls may have gone while the time was read.
        if reveal(play, app), play.label == "Play" { play.tap() }
        XCTAssertTrue(waitFor({ (self.seconds(app) ?? 0) >= back + 2 }, timeout: 10), "Back in Mira, the film does not play on")
        capture("I10-back")
        closePlayer(app)
    }

    /// I12: « Keep the season on this iPhone »: on its way until every episode is here, then here; Jellyfin away, an
    /// episode plays from « On this iPhone ».
    @MainActor
    func testI12KeepTheSeason() throws {
        let app = home()
        openTab(app, "tab.shows")
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 15), "No card for Pioneer One")
        tapCard(app, series)
        keepSeason(app, shot: "I12-season-kept")

        mock("/Mock/Down")
        // Back to the shows: scrolled, the series page folded the tabs into one pill; a page pulled back to its top
        // unfolds them.
        app.navigationBars.buttons.firstMatch.tap()
        for _ in 0..<4 where !app.buttons["tab.settings"].waitForExistence(timeout: 2) { app.swipeDown() }
        openSettings(app)
        let kept = app.buttons["settings.kept"]
        XCTAssertTrue(kept.waitForExistence(timeout: 10), "No On this iPhone row in Settings")
        kept.tap()
        let rows = app.buttons.matching(identifier: "kept.row")
        XCTAssertTrue(rows.element(boundBy: 2).waitForExistence(timeout: 10), "On this iPhone does not list the season's three episodes")
        settle()
        capture("I12-on-this-iphone")
        rows.matching(NSPredicate(format: "label CONTAINS 'Earthfall'")).firstMatch.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        let play = app.buttons["player.play"]
        XCTAssertTrue(reveal(play, app), "The episode kept opened no player")
        XCTAssertTrue(waitForLabel(play, "Pause", timeout: 15), "The episode kept does not play without Jellyfin: \(play.label)")
        capture("I12-plays-offline")
        closePlayer(app)
    }

    /// I13: what VoiceOver reads on Home, a title's page, the player and Settings: every element by a name of its own
    /// (Apple's audit « sufficient element description »), never « button » alone.
    @MainActor
    func testI13VoiceOverNames() throws {
        let app = home(extra: ["-mira-banner-still"])
        var found: [String] = []
        audit(app, [.sufficientElementDescription], at: "Home", into: &found)
        capture("I13-home")
        openTab(app, "tab.movies")
        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 15), "No card for Tears of Steel")
        tapCard(app, poster)
        XCTAssertTrue(app.buttons["title.play"].waitForExistence(timeout: 10), "The title page did not open")
        settle()
        audit(app, [.sufficientElementDescription], at: "Title page", into: &found)
        capture("I13-title")
        app.buttons["title.play"].tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(waitForReport("/Start", item: Self.tearsOfSteel, timeout: 30), "Jellyfin never heard that Tears of Steel started")
        XCTAssertTrue(pause(app), "The player does not pause")
        audit(app, [.sufficientElementDescription], at: "Player", into: &found)
        capture("I13-player")
        closePlayer(app)
        openSettings(app)
        settle()
        audit(app, [.sufficientElementDescription], at: "Settings", into: &found)
        capture("I13-settings")
        XCTAssertTrue(found.isEmpty, "VoiceOver would not read \(found.count) element(s) by a name: \(found.joined(separator: " | "))")
    }

    /// I14: the largest text iOS offers (Accessibility XXXL, in French, the longer language): Home, a title's page and
    /// Settings still read, nothing cut (Apple's audit « text clipped »).
    @MainActor
    func testI14LargestText() throws {
        let largest = ["-mira-banner-still", "-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityXXXL"]
        var app = launch(language: "fr", locale: "fr_FR", extra: largest)
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continuer à regarder"].waitForExistence(timeout: 20), "L'Accueil n'a pas montré Continuer à regarder")
        dismissSavePassword(app)
        // Opened again, still signed in: in the Mira that has just signed in, about one audit in four reports a text
        // cut in an element that is not on the screen (docs/PIEGES.md, « iPhone »).
        app = launch(language: "fr", locale: "fr_FR", extra: largest, reset: false)
        XCTAssertTrue(app.staticTexts["Continuer à regarder"].waitForExistence(timeout: 20), "Rouverte, Mira n'a pas montré l'Accueil")
        settle()
        var found: [String] = []
        audit(app, [.textClipped], at: "Accueil", into: &found)
        capture("I14-accueil")
        let settings = app.buttons["tab.settings"]
        XCTAssertTrue(settings.waitForExistence(timeout: 5), "Pas d'onglet Réglages en très grand texte")
        settings.tap()
        settle()
        audit(app, [.textClipped], at: "Réglages", into: &found)
        capture("I14-reglages")
        let films = app.buttons["tab.movies"]
        XCTAssertTrue(films.waitForExistence(timeout: 5), "Pas d'onglet Films en très grand texte")
        films.tap()
        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 15), "Tears of Steel absent des films")
        tapCard(app, poster)
        XCTAssertTrue(app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 10), "La fiche ne s'est pas ouverte")
        settle()
        // On a title's page at this size, XCTest's audit never ends (« failed to complete in time ») and leaves the app
        // unanswering for the next query: the page is checked by its width instead, which is what broke (its round
        // buttons pushed it off both edges).
        let screen = app.frame
        for id in ["title.play", "title.more"] {
            let element = app.buttons[id]
            XCTAssertTrue(element.waitForExistence(timeout: 5), "Pas de \(id) sur la fiche")
            if element.frame.minX < screen.minX || element.frame.maxX > screen.maxX {
                found.append("Fiche: \(id) hors de l'écran (\(element.frame), écran de \(screen.width))")
            }
        }
        // « … » grew on its own past the size its neighbours stop at: twice as large as Watched.
        let more = app.buttons["title.more"].frame, watched = app.buttons["title.watched"].frame
        if abs(more.height - watched.height) > 1 { found.append("Fiche: « … » de \(more.size), Vu de \(watched.size)") }
        capture("I14-fiche")
        XCTAssertTrue(found.isEmpty, "Texte coupé en très grand texte (\(found.count)) : \(found.joined(separator: " | "))")
    }

    // MARK: Helpers of the recette

    /// Mira signed in from nothing, on Home.
    @MainActor
    private func home(extra: [String] = []) -> XCUIApplication {
        let app = launch(language: "en", locale: "en_US", extra: extra)
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        return app
    }

    /// Sintel's page, then Play (it resumes where it was left, 40 % in), the player sideways.
    @MainActor
    private func openSintel(_ app: XCUIApplication) {
        openTab(app, "tab.movies")
        let sintel = app.buttons["Sintel, 2010"].firstMatch
        XCTAssertTrue(sintel.waitForExistence(timeout: 15), "No card for Sintel")
        tapCard(app, sintel)
        let start = app.buttons["title.play"]
        XCTAssertTrue(start.waitForExistence(timeout: 10), "Sintel's page has no Play")
        // This time's start: the stand-in Jellyfin still has those of the tests before, and of a first try.
        let before = reports("/Start", item: Self.sintel)
        start.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(waitForReport("/Start", item: Self.sintel, timeout: 30, after: before), "Jellyfin never heard that Sintel started")
    }

    /// Pioneer One's page, then the Play of this episode, the player sideways.
    @MainActor
    private func openEpisode(_ app: XCUIApplication, _ number: Int) {
        openTab(app, "tab.shows")
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 15), "No card for Pioneer One")
        tapCard(app, series)
        let episode = app.buttons["episode.play.\(number)"]
        for _ in 0..<5 where !(episode.exists && episode.isHittable) { app.swipeUp() }
        XCTAssertTrue(episode.exists, "Pioneer One's page has no episode \(number)")
        episode.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
    }

    /// « Keep the season on this iPhone » on the series page open, until the season is here: said on its way first.
    @MainActor
    private func keepSeason(_ app: XCUIApplication, shot: String) {
        let keep = app.buttons["series.keepSeason"]
        XCTAssertTrue(keep.waitForExistence(timeout: 10), "The series page has no Keep the season on this iPhone")
        // In the middle of the screen, the page still: a swipe threw it under the status bar (y = 40) or near the tabs,
        // where a touch lands on something else.
        center(keep, app)
        XCTAssertEqual(keep.label, "Keep the season on this iPhone")
        var said: [String] = [keep.label]
        for _ in 0..<3 where keep.label == "Keep the season on this iPhone" {
            tapWhenEnabled(keep, timeout: 20)
            _ = waitFor({ keep.label != "Keep the season on this iPhone" }, timeout: 4)
        }
        let done = waitFor({
            let now = keep.label
            if said.last != now { said.append(now) }
            return now == "The season is on this iPhone"
        }, timeout: 180)
        if !done { capture("\(shot)-not") }
        XCTAssertTrue(done, "The season never came to this iPhone: \(said), the button at \(keep.frame)")
        // « On its way » lasts as long as the copy: three clips of the stand-in come in less than a look.
        print("MIRA-RECETTE keep the season: \(said.joined(separator: " → "))")
        settle()
        capture(shot)
    }

    /// The page dragged slowly, a third of the screen at most each time, until `element` is in its middle third.
    @MainActor
    private func center(_ element: XCUIElement, _ app: XCUIApplication) {
        let height = app.frame.height, middle = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        for _ in 0..<8 {
            let y = element.frame.midY
            if y > height / 3, y < height * 2 / 3 { break }
            let move = max(-height / 3, min(height / 3, height / 2 - y))
            middle.press(forDuration: 0.05, thenDragTo: middle.withOffset(CGVector(dx: 0, dy: move)), withVelocity: .slow, thenHoldForDuration: 0.4)
            Thread.sleep(forTimeInterval: 0.8)
        }
        settle()
    }

    /// Whole on the screen, from side to side (isHittable throws for an element scrolled out of a row).
    @MainActor
    private func onScreen(_ element: XCUIElement, _ app: XCUIApplication) -> Bool {
        guard element.exists else { return false }
        let frame = element.frame, screen = app.frame
        return !frame.isEmpty && frame.minX >= 0 && frame.maxX <= screen.maxX && frame.minY >= 0 && frame.maxY <= screen.maxY
    }

    /// The library's row of filters dragged by itself (not the page under it) toward `chip`: to the left while the chip
    /// is past the right edge, to the right once a swipe threw it past the left one (x = −310 on 2026-12-20). The drag
    /// is slow and never more than the chip's distance, so that the row does not glide on.
    @MainActor
    private func swipeChips(_ app: XCUIApplication, toward chip: XCUIElement) {
        let row = app.buttons["library.picture"]
        guard row.exists, chip.exists else { return }
        let width = app.frame.width, y = row.frame.midY, origin = app.coordinate(withNormalizedOffset: .zero)
        let distance = width / 2 - chip.frame.midX
        let move = max(-width * 0.6, min(width * 0.6, distance))
        let start = move < 0 ? width * 0.8 : width * 0.2
        origin.withOffset(CGVector(dx: start, dy: y))
            .press(forDuration: 0.05, thenDragTo: origin.withOffset(CGVector(dx: start + move, dy: y)), withVelocity: .slow, thenHoldForDuration: 0.3)
        Thread.sleep(forTimeInterval: 1)
    }

    /// A track of the menu Audio and subtitles: `name` in its audio section, or in its subtitles' (the menu lists the
    /// audio first; Off before the subtitles).
    @MainActor
    private func choose(_ app: XCUIApplication, _ name: String, in section: String) {
        let tracks = app.buttons["player.tracks"]
        XCTAssertTrue(reveal(tracks, app), "The player has no Audio and subtitles")
        tracks.tap()
        let items = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name))
        XCTAssertTrue(items.firstMatch.waitForExistence(timeout: 5), "Audio and subtitles lists no \(name)")
        let all = items.allElementsBoundByIndex
        let item = section == "audio" ? all.first : all.count > 1 ? all[1] : all.first
        XCTAssertNotNil(item, "No \(name) among the \(section)")
        item?.tap()
        Thread.sleep(forTimeInterval: 1.5)
        // A menu left open (a choice that keeps it): closed by a tap beside it.
        if items.firstMatch.exists { app.coordinate(withNormalizedOffset: CGVector(dx: 0.08, dy: 0.5)).tap() }
    }

    /// A chip's menu of Movies' filters, then its choice.
    @MainActor
    private func pick(_ app: XCUIApplication, chip: XCUIElement, _ choice: String) {
        XCTAssertTrue(chip.waitForExistence(timeout: 10), "No chip \(chip.identifier)")
        chip.tap()
        let item = app.buttons.matching(NSPredicate(format: "label == %@", choice)).firstMatch
        XCTAssertTrue(item.waitForExistence(timeout: 5), "The chip's menu has no \(choice)")
        item.tap()
        settle()
    }

    /// A finger put down, moved quickly, lifted.
    @MainActor
    private func sweep(_ app: XCUIApplication, from: CGVector, to: CGVector) {
        let start = app.coordinate(withNormalizedOffset: from), end = app.coordinate(withNormalizedOffset: to)
        start.press(forDuration: 0.05, thenDragTo: end, withVelocity: .fast, thenHoldForDuration: 0.3)
        Thread.sleep(forTimeInterval: 0.8)
    }

    /// Where the stand-in Jellyfin keeps this title left, in seconds.
    private func leftAt(_ item: String) -> Double? {
        var request = URLRequest(url: URL(string: "http://\(Self.server)/Items/\(item)")!, timeoutInterval: 5)
        request.setValue("MediaBrowser Token=\"mock-token\"", forHTTPHeaderField: "Authorization")
        guard let data = fetch(request), let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let user = json["UserData"] as? [String: Any], let ticks = user["PlaybackPositionTicks"] as? Double else { return nil }
        return ticks / 10_000_000
    }

    /// Where the player told Jellyfin this title started (its last /Start report), in seconds.
    private func startedAt(_ item: String) -> Double? {
        guard let data = fetch(URLRequest(url: URL(string: "http://\(Self.server)/Mock/Reports")!)),
              let all = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]],
              let start = all.last(where: { $0["kind"] as? String == "/Start" && $0["item"] as? String == item }),
              let ticks = start["position"] as? Double else { return nil }
        return ticks / 10_000_000
    }

    /// The library grid's asks since /Mock/Grid was emptied, with their filters.
    private func grid() -> [[String: Any]] {
        guard let data = fetch(URLRequest(url: URL(string: "http://\(Self.server)/Mock/Grid")!)),
              let asks = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else { return [] }
        return asks
    }

    private func fetch(_ request: URLRequest) -> Data? {
        let answer = Fetched()
        let done = DispatchSemaphore(value: 0)
        URLSession.shared.dataTask(with: request) { data, _, _ in
            answer.data.withLock { $0 = data }
            done.signal()
        }.resume()
        _ = done.wait(timeout: .now() + 8)
        return answer.data.withLock { $0 }
    }

    /// Apple's accessibility audit of the screen as it is: what it finds is listed (where, what, which element), the
    /// test going on to the next screen; the caller fails once with everything.
    @MainActor
    private func audit(_ app: XCUIApplication, _ kinds: XCUIAccessibilityAuditType, at screen: String, into found: inout [String]) {
        var issues: [String] = []
        do {
            try app.performAccessibilityAudit(for: kinds) { issue in
                // The banner's overview: two lines at any size, on purpose (the title's page has it whole).
                if issue.auditType == .textClipped, issue.element?.identifier == "banner.overview" { return true }
                let element = issue.element.map { "\($0.elementType.rawValue) « \($0.label) » \($0.identifier)" } ?? "no element: \(issue.detailedDescription)"
                issues.append("\(screen): \(issue.compactDescription) — \(element)")
                return true
            }
        } catch {
            issues.append("\(screen): the audit failed: \(error)")
        }
        for issue in issues { print("MIRA-RECETTE-AUDIT \(issue)") }
        found += issues
    }
}

/// What a request answered, written from URLSession's queue.
private final class Fetched: Sendable {
    let data = Mutex<Data?>(nil)
}
