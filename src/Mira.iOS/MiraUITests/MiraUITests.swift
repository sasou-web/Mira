import Synchronization
import XCTest

/// The app on the simulator against the stand-in Jellyfin of tools/ios/mock-jellyfin.mjs (ios.yml starts it): sign in,
/// Home, a title, playing it, Settings, sign out, in English then in French; and Built-in Tailscale, from the sign-in
/// screen to a title played through it, on the stand-in Tailscale network of src/Mira.Tailscale (cmd/mira-testnet). Each
/// screen is captured (the attachments ios.yml takes out of the results), the only way to see the app without an iPhone.
final class MiraUITests: MiraUITestCase {
    @MainActor
    func testEnglish() throws {
        let app = launch(language: "en", locale: "en_US")
        capture("01-login")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        settle()
        capture("02-home")
        // Continue watching: a touch resumes (a Resume button), its page and From the beginning in the long press.
        let resume = app.buttons.matching(NSPredicate(format: "identifier == 'home.continue' AND label == 'Resume Pioneer One'")).firstMatch
        XCTAssertTrue(resume.waitForExistence(timeout: 10), "Continue watching's card is not a Resume button")
        clearSavePassword(app, over: resume)
        resume.press(forDuration: 1.2)
        let show = app.buttons.matching(NSPredicate(format: "identifier == 'menu.page' OR label == 'View show'")).firstMatch
        XCTAssertTrue(show.waitForExistence(timeout: 5), "The long press of an episode has no View show")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "identifier == 'menu.fromStart' OR label == 'Play from the beginning'")).firstMatch.exists,
                      "The long press has no Play from the beginning")
        show.tap()
        XCTAssertTrue(app.buttons["overview.more"].waitForExistence(timeout: 10), "View show did not open Pioneer One's page")
        app.navigationBars.buttons.firstMatch.tap()
        XCTAssertTrue(resume.waitForExistence(timeout: 10), "Home did not come back")
        settle()
        app.swipeUp()
        settle()
        capture("03-home-rows")

        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 10), "No card for Tears of Steel")
        tapCard(app, poster)
        XCTAssertTrue(app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 10), "The title page did not open")
        settle()
        capture("04-title")
        XCTAssertTrue(app.buttons["title.play"].exists, "No Play button on the title page")

        // Play: Mira's player over the app, sideways, the file as it is; Jellyfin hears where it is, then where it
        // stopped, once the player reduced over the tabs is closed.
        app.buttons["title.play"].tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        // Paused as soon as it plays, as in testTailscale: the stand-in's clip lasts 10 s, and on a slow simulator the
        // Start report, the wait and the capture took longer, so the clip ended first (a cut closes the player: “The
        // player shows no Reduce button”, 0.9.21 and PR #832); the taps meant for its picture then fall on the title
        // page, and the retry began with the film already a favorite.
        let pause = app.buttons["player.play"]
        let playing = NSPredicate(format: "label == %@", "Pause")
        XCTAssertTrue(XCTWaiter().wait(for: [XCTNSPredicateExpectation(predicate: playing, object: pause)], timeout: 30) == .completed, "The player never played")
        pause.tap()
        XCTAssertTrue(waitForReport("/Start", item: Self.tearsOfSteel, timeout: 30), "Jellyfin never heard that playback started")
        Thread.sleep(forTimeInterval: 1.5)
        capture("05-player")
        closePlayer(app)
        XCTAssertTrue(waitForReport("/Stopped", item: Self.tearsOfSteel, timeout: 20), "Jellyfin never heard that playback stopped")
        XCTAssertTrue(app.buttons["title.play"].waitForExistence(timeout: 10), "Closing the player did not lead back to the title page")
        // Favorite, then not: Jellyfin is told each time, and the page reads it back. Only its glyph changes: the button
        // keeps its size and Play its place.
        let favorite = app.buttons["title.favorite"]
        XCTAssertTrue(favorite.waitForExistence(timeout: 5), "The title page has no Favorite")
        settle()
        let (playFrame, favoriteFrame) = (app.buttons["title.play"].frame, favorite.frame)
        favorite.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "identifier == 'title.favorite' AND label == 'In favorites'")).firstMatch.waitForExistence(timeout: 10),
                      "Favorite did not stick")
        settle()
        capture("04b-title-favorite")
        XCTAssertEqual(favorite.frame, favoriteFrame, "Favorite changed its size or its place")
        XCTAssertEqual(app.buttons["title.play"].frame, playFrame, "Favorite moved Play")
        favorite.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "identifier == 'title.favorite' AND label == 'Favorite'")).firstMatch.waitForExistence(timeout: 10),
                      "Taking the title out of favorites did not stick")

        // Watch together, from « … »: a group made here, the title put on for it from Play; Jellyfin's socket tells the
        // player when to start, and it says it is ready; then out of the group.
        let titleMore = app.buttons["title.more"]
        XCTAssertTrue(titleMore.waitForExistence(timeout: 5), "The title page has no « … »")
        titleMore.tap()
        // A menu's item, by its identifier or, if iOS does not pass it on, by its name.
        let together = app.buttons.matching(NSPredicate(format: "identifier == 'title.together' OR label == 'Watch together'")).firstMatch
        XCTAssertTrue(together.waitForExistence(timeout: 5), "« … » has no Watch together")
        settle()
        capture("05a-title-more")
        together.tap()
        let create = app.buttons["together.create"]
        XCTAssertTrue(create.waitForExistence(timeout: 5), "Watch together has no Create a group")
        settle()
        capture("05a-together-sheet")
        create.tap()
        let group = app.descendants(matching: .any)["together.group"]
        XCTAssertTrue(group.waitForExistence(timeout: 15), "Making a group did not show it on the title page")
        settle()
        capture("05b-together")
        // The group's button over the tabs, on every page while in a group: its sheet says who is in it, Invite, Leave.
        let groupButton = app.buttons["tab.group"]
        XCTAssertTrue(groupButton.waitForExistence(timeout: 5), "No group button over the tabs while in a group")
        groupButton.tap()
        let groupLeave = app.buttons["group.leave"]
        XCTAssertTrue(groupLeave.waitForExistence(timeout: 5), "The group button did not open the group's sheet")
        // Friends come, each with their Mira: an older one said, then this iPhone's own when a newer one is there.
        let sam = app.descendants(matching: .any).matching(NSPredicate(format: "identifier == 'group.person' AND label == 'Sam, Mira 0.0.9, older'")).firstMatch
        let update = app.descendants(matching: .any)["group.update"]
        mock("/Mock/GroupFriends")
        XCTAssertTrue(sam.waitForExistence(timeout: 10), "The group's sheet does not say who has an older Mira")
        XCTAssertTrue(app.descendants(matching: .any).matching(NSPredicate(format: "identifier == 'group.person' AND label == 'Léa, Jellyfin Web'")).firstMatch.exists, "Someone without Mira is not said by their app")
        XCTAssertFalse(update.exists, "This iPhone's Mira is said to be older while it is the newest")
        settle()
        capture("05b-group-sheet")
        mock("/Mock/GroupFriends?newer=1")
        XCTAssertTrue(update.waitForExistence(timeout: 10), "An older Mira on this iPhone is not said")
        settle()
        capture("05b-group-sheet-older")
        app.buttons["group.close"].tap()
        XCTAssertTrue(groupLeave.waitForNonExistence(timeout: 5), "The group's sheet did not close")
        let play = app.buttons["title.play"]
        for _ in 0..<4 where !play.isHittable { app.swipeDown() }
        XCTAssertEqual(play.label, "Start for the group")
        play.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(waitForSync("SetNewQueue", timeout: 30), "Play did not put the title on for the group")
        XCTAssertTrue(waitForSync("Ready", timeout: 30), "The player never told the group it was ready")
        Thread.sleep(forTimeInterval: 2.5)
        capture("05c-together-player")
        closePlayer(app)
        XCTAssertTrue(waitForSync("SetIgnoreWait", timeout: 20), "Closing the player did not tell the group to go on without it")
        let leave = app.buttons["together.leave"]
        for _ in 0..<4 where !leave.isHittable { app.swipeUp() }
        XCTAssertTrue(leave.waitForExistence(timeout: 10), "No Leave the group")
        leave.tap()
        XCTAssertTrue(group.waitForNonExistence(timeout: 15), "Leaving the group did not take it off the title page")
        XCTAssertTrue(groupButton.waitForNonExistence(timeout: 10), "The group button stays over the tabs after leaving the group")
        app.navigationBars.buttons.firstMatch.tap()

        // A series: Play for its next episode, then its episodes, each with a Play of its own.
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 10), "No card for Pioneer One")
        tapCard(app, series)
        // Its summary comes from Jellyfin in HTML: shown as text, cut at four lines, « More » opens it.
        let more = app.buttons["overview.more"]
        XCTAssertTrue(more.waitForExistence(timeout: 10), "A long summary is not cut with More")
        XCTAssertEqual(app.staticTexts.containing(NSPredicate(format: "label CONTAINS '<br>' OR label CONTAINS '&nbsp;'")).count, 0,
                       "The summary shows its HTML")
        settle()
        capture("06a-series-summary")
        more.tap()
        XCTAssertTrue(more.waitForNonExistence(timeout: 5), "More stays once the summary is open")
        // The episodes come after the summary, drawn as they scroll into view.
        let third = app.buttons["episode.play.3"]
        for _ in 0..<4 where !third.waitForExistence(timeout: 4) { app.swipeUp() }
        settle()
        capture("06-series")
        XCTAssertTrue(third.exists, "The series page lists no episodes")
        // « La pastille »: the chip « Extras » after the seasons shows the bonus videos by kind in place of the episodes.
        let extrasChip = app.buttons["series.chip.extras"]
        for _ in 0..<4 where !(extrasChip.exists && extrasChip.isHittable) { app.swipeDown() }
        XCTAssertTrue(extrasChip.waitForExistence(timeout: 5), "No chip « Extras » after the seasons")
        extrasChip.tap()
        XCTAssertTrue(app.descendants(matching: .any)["series.extras"].waitForExistence(timeout: 5), "« Extras » does not show the bonus videos")
        XCTAssertFalse(app.buttons["episode.play.1"].exists, "The episodes stay under « Extras »")
        settle()
        capture("06b-series-extras")
        app.navigationBars.buttons.firstMatch.tap()

        // Scrolling down Home folded Mira's tab bar to its Home tab; back at the top, it shows every tab again.
        app.swipeDown()
        app.swipeDown()
        let movies = app.buttons["tab.movies"]
        XCTAssertTrue(movies.waitForExistence(timeout: 5), "The tab bar did not unfold back at the top of Home")
        movies.tap()

        // Movies: every film in a grid, then only the favorites.
        XCTAssertTrue(app.staticTexts["8 movies"].waitForExistence(timeout: 15), "Movies does not count the 8 films")
        XCTAssertTrue(app.buttons["Sprite Fright, 2021"].waitForExistence(timeout: 5), "Movies shows no grid of films")
        settle()
        capture("07-movies")
        // Scrolled: no header over the posters, only the sort button.
        app.swipeUp()
        settle()
        capture("07b-movies-scrolled")
        app.swipeDown()
        app.swipeDown()
        app.buttons["library.favorites"].tap()
        XCTAssertTrue(app.staticTexts["3 movies"].waitForExistence(timeout: 10), "Favorites does not keep only the 3 favorite films")
        // « Random » (point 19): the title page of a film drawn among the page's, its favorites here.
        let random = app.buttons["library.random"]
        XCTAssertTrue(random.waitForExistence(timeout: 5) && random.isEnabled, "Movies has no Random button")
        capture("07c-movies-random")
        random.tap()
        XCTAssertTrue(app.buttons["title.play"].waitForExistence(timeout: 10), "Random did not open a title page")
        // Back from a title page, the grid stays as it was: no page asked again from the first title (audit I1-1,
        // SwiftUI runs `.task` again at each appearance).
        settle()
        mock("/Mock/Grid")
        app.navigationBars.buttons.firstMatch.tap()
        XCTAssertTrue(app.staticTexts["3 movies"].waitForExistence(timeout: 10), "Back from Random did not lead to the favorite films")
        settle()
        let asked = (try? String(contentsOf: URL(string: "http://\(Self.server)/Mock/Grid")!, encoding: .utf8)) ?? "nothing"
        XCTAssertEqual(asked, "[]", "Back from a title page, Movies asked its grid again")
        // The next page that fails is said under the grid, and Try again asks it again (Windows' _moreFailed): the
        // stand-in gives pages of 2, the second answering 503 once.
        mock("/Mock/Pages?size=2")
        app.buttons["library.favorites"].tap()
        let retry = app.buttons["library.more.retry"]
        XCTAssertTrue(retry.waitForExistence(timeout: 15), "A next page that failed says nothing")
        settle()
        capture("07d-movies-next-failed")
        retry.tap()
        XCTAssertTrue(retry.waitForNonExistence(timeout: 10), "Try again did not ask the next page again")
        let posters = app.buttons.matching(NSPredicate(format: "label MATCHES '.*, [0-9]{4}'"))
        XCTAssertTrue(posters.count > 2, "Try again added no titles: \(posters.count)")
        mock("/Mock/Pages?size=0")

        // Search: an episode found by its own name.
        app.buttons["tab.search"].tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 10), "Search has no search field")
        field.tap()
        field.typeText("man")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label CONTAINS 'The Man from Mars'")).firstMatch.waitForExistence(timeout: 15),
                      "Search did not find The Man from Mars")
        settle()
        capture("08-search")
        field.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: 3) + "tears")
        // Out of the search field: the tab bar comes back in place of the keyboard (scrolling the results puts it away).
        field.typeText("\n")
        let settings = app.buttons["tab.settings"]
        if !settings.waitForExistence(timeout: 3) { app.swipeDown() }
        if !settings.waitForExistence(timeout: 5) {
            capture("08-search-left")
            XCTFail("No Settings tab; buttons: \(app.buttons.allElementsBoundByIndex.map { "\($0.label)|\($0.identifier)|\($0.frame)" })")
        }
        // A result marked from its long press says it at once, on the results already there.
        let result = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(result.waitForExistence(timeout: 15), "Search did not find Tears of Steel")
        for (menu, value) in [("Mark as watched", "Watched"), ("Mark as unwatched", "")] {
            result.press(forDuration: 1.2)
            let mark = app.buttons[menu].firstMatch
            XCTAssertTrue(mark.waitForExistence(timeout: 5), "The long press of a result has no \(menu)")
            mark.tap()
            XCTAssertTrue(waitFor({ result.exists && (result.value as? String ?? "") == value }, timeout: 10),
                          "« \(menu) » changed nothing in Search: \(result.value ?? "no value")")
        }
        settings.tap()
        XCTAssertTrue(app.navigationBars["Settings"].waitForExistence(timeout: 10), "Settings did not open")
        settle()
        capture("09-settings")
        // Privacy: every connection out, with Built-in Tailscale's switch (PrivacyView).
        let privacy = app.buttons["settings.privacy"]
        for _ in 0..<8 where !(privacy.exists && privacy.isHittable) { app.swipeUp(velocity: .slow) }
        XCTAssertTrue(privacy.waitForExistence(timeout: 5), "No Privacy row in Settings")
        settle()
        capture("09a-settings-general")
        privacy.tap()
        XCTAssertTrue(app.navigationBars["Privacy"].waitForExistence(timeout: 10), "Privacy did not open")
        XCTAssertTrue(app.switches["privacy.tailscale"].waitForExistence(timeout: 5), "No Built-in Tailscale switch in Privacy")
        settle()
        capture("09c-privacy")
        app.navigationBars["Privacy"].buttons.firstMatch.tap()
        XCTAssertTrue(app.navigationBars["Settings"].waitForExistence(timeout: 10), "Privacy did not lead back to Settings")
        // The rest of the list, in the order of Windows and Mac: Playback & subtitles, then Home & library.
        for (id, shot) in [("settings.subtitles", "09d-settings-playback"), ("settings.showMissingEpisodes", "09e-settings-library")] {
            let line = app.descendants(matching: .any)[id].firstMatch
            for _ in 0..<8 where !(line.exists && line.isHittable) { app.swipeUp(velocity: .slow) }
            XCTAssertTrue(line.exists, "\(id) is not in Settings, further down than Privacy")
            settle()
            capture(shot)
        }
        let signOut = signOutButton(app)
        XCTAssertTrue(signOut.exists, "No Sign out at the bottom of Settings")
        capture("09b-settings-bottom")
        signOut.tap()
        // The dialog's button, by its identifier or, if iOS does not pass it on, by its name.
        let confirm = app.buttons.matching(NSPredicate(format: "identifier == 'settings.signout.confirm' OR (label == 'Sign out' AND identifier != 'settings.signout')")).firstMatch
        XCTAssertTrue(confirm.waitForExistence(timeout: 5), "No confirmation to sign out")
        confirm.tap()
        XCTAssertTrue(app.textFields["login.address"].waitForExistence(timeout: 10), "Signing out did not lead back to the sign-in screen")
    }

    @MainActor
    func testFrench() throws {
        let app = launch(language: "fr", locale: "fr_FR")
        capture("11-connexion")
        signIn(app, password: "faux")
        XCTAssertTrue(app.staticTexts["Nom d’utilisateur ou mot de passe incorrect."].waitForExistence(timeout: 10), "No message for a wrong password")
        capture("12-mot-de-passe-faux")
        let password = app.secureTextFields["login.password"]
        focus(password)
        // The wrong password may still be in the field (iOS clears a secure field only when it gets the keyboard back).
        password.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: 12) + "mira\n")
        XCTAssertTrue(app.staticTexts["Continuer à regarder"].waitForExistence(timeout: 20), "L'Accueil n'a pas montré Continuer à regarder")
        dismissSavePassword(app)
        settle()
        capture("13-accueil")
        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 10), "Pas de carte pour Tears of Steel")
        tapCard(app, poster)
        XCTAssertTrue(app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 10), "La fiche ne s'est pas ouverte")
        settle()
        capture("13b-fiche")
        app.swipeUp()
        settle()
        capture("13c-fiche-suite")
        app.navigationBars.buttons.firstMatch.tap()
        app.swipeDown()
        app.buttons["tab.settings"].tap()
        XCTAssertTrue(app.navigationBars["Réglages"].waitForExistence(timeout: 10), "Les Réglages ne se sont pas ouverts")
        settle()
        capture("14-reglages")
        XCTAssertTrue(signOutButton(app).exists, "Pas de Se déconnecter en bas des Réglages")
        capture("14b-reglages-bas")
    }

    /// A series' seasons answered after its page (as a real Jellyfin may, the page asking its item and next episode
    /// together): the season of the next episode is still chosen, its episodes listed (none at all before 2026-12-05).
    @MainActor
    func testSeriesSeasonsLate() throws {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        mock("/Mock/LateSeasons?ms=3000")
        app.buttons["tab.shows"].tap()
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 15), "No card for Pioneer One")
        tapCard(app, series)
        let first = app.buttons["episode.play.1"]
        for _ in 0..<4 where !first.waitForExistence(timeout: 4) { app.swipeUp() }
        XCTAssertTrue(first.exists, "Seasons answered after the page: no episodes")

        // Its page opened with Jellyfin away, then Jellyfin back: its episodes too, not its title alone.
        app.navigationBars.buttons.firstMatch.tap()
        XCTAssertTrue(series.waitForExistence(timeout: 10), "Shows did not come back")
        mock("/Mock/Down")
        tapCard(app, series)
        let again = app.buttons["Try again"].firstMatch
        XCTAssertTrue(again.waitForExistence(timeout: 30), "A series' page opened with Jellyfin away does not say so")
        XCTAssertFalse(first.exists, "Episodes listed with Jellyfin away")
        capture("13d-series-away")
        mock("/Mock/Up")
        // The page asks again on its own once a way to Jellyfin is found, within a few seconds; else « Try again ».
        if !again.waitForNonExistence(timeout: 15) { again.tap() }
        for _ in 0..<4 where !first.waitForExistence(timeout: 4) { app.swipeUp() }
        XCTAssertTrue(first.exists, "Jellyfin back, the page came back without its episodes")
    }

    /// « Keep on this iPhone »: a film kept as its file (Tears of Steel), another as Jellyfin's conversion (Cosmos
    /// Laundromat, an MKV for the stand-in: its HLS segments put end to end), a third in two files (Elephants Dream);
    /// then Jellyfin away, « On this iPhone » plays the copy, and the third's two files one after the other; Jellyfin
    /// back, it hears where the copy was left.
    @MainActor
    func testKeep() throws {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        let movies = app.buttons["tab.movies"]
        // Elephants Dream is in two files (as Jellyfin puts « cd1 » and « cd2 » together): its second one is kept with it.
        for (name, shot) in [("Tears of Steel, 2012", "61-keep-file"), ("Cosmos Laundromat, 2015", "62-keep-converted"), ("Elephants Dream, 2006", "62b-keep-parts")] {
            XCTAssertTrue(movies.waitForExistence(timeout: 5), "No Movies tab")
            movies.tap()
            let card = app.buttons[name].firstMatch
            // From the page of the film before: a touch that finds the bar folded only unfolds it, the next goes back to
            // the grid. The capture says which it was (first try lost once in 30, 2026-12-27).
            if !card.waitForExistence(timeout: 8) {
                capture("60z-keep-tab-again")
                movies.tap()
            }
            XCTAssertTrue(card.waitForExistence(timeout: 15), "No card for \(name). \(shown(app))")
            tapCard(app, card)
            let keep = app.buttons["title.keep"]
            XCTAssertTrue(keep.waitForExistence(timeout: 10), "\(name): no Keep on this iPhone")
            XCTAssertEqual(keep.label, "Keep on this iPhone")
            // Jellyfin away just as the film's subtitles are asked: they are asked again (the copy said it was kept
            // without them before 2026-12-25).
            let hiccup = name.hasPrefix("Cosmos")
            if hiccup { mock("/Mock/SubtitleHiccup") }
            keep.tap()
            XCTAssertTrue(waitForLabel(keep, "On this iPhone", timeout: 90), "\(name) was never kept: \(keep.label)")
            if hiccup {
                let given = (try? String(contentsOf: URL(string: "http://\(Self.server)/Mock/SubtitleHiccup")!, encoding: .utf8)) ?? "nothing"
                XCTAssertEqual(given, #"{"given":1}"#, "\(name) is kept without its subtitles")
            }
            settle()
            capture(shot)
        }

        // Jellyfin away (a PC switched off, far from home): the copy plays from this iPhone.
        mock("/Mock/Down")
        let before = reports("/UserData", item: Self.tearsOfSteel)
        app.buttons["tab.settings"].tap()
        let kept = app.buttons["settings.kept"]
        XCTAssertTrue(kept.waitForExistence(timeout: 10), "No On this iPhone row in Settings")
        kept.tap()
        XCTAssertTrue(app.navigationBars["On this iPhone"].waitForExistence(timeout: 10), "On this iPhone did not open")
        let rows = app.buttons.matching(identifier: "kept.row")
        XCTAssertTrue(rows.element(boundBy: 2).waitForExistence(timeout: 5), "On this iPhone does not list the three films")
        settle()
        capture("63-kept-list")
        rows.matching(NSPredicate(format: "label CONTAINS 'Tears of Steel'")).firstMatch.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        let play = app.buttons["player.play"]
        XCTAssertTrue(reveal(play, app), "The copy opened no player")
        XCTAssertTrue(plays(app), "The copy does not play without Jellyfin")
        Thread.sleep(forTimeInterval: 1.5)
        capture("64-kept-player")
        closePlayer(app)

        // The film in two files, still without Jellyfin: its first file to its end (the clip lasts 10 s), then its second.
        let parted = rows.matching(NSPredicate(format: "label CONTAINS 'Elephants Dream'")).firstMatch
        XCTAssertTrue(parted.waitForExistence(timeout: 10), "On this iPhone does not list the film in two files")
        parted.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        let second = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS 'Part 2 of 2'")).firstMatch
        XCTAssertTrue(second.waitForExistence(timeout: 45), "The film's second file did not play after its first without Jellyfin")
        XCTAssertTrue(plays(app), "The second file kept does not play")
        capture("64b-kept-parts")
        closePlayer(app)

        // Jellyfin back: told where the copy was left, once Mira comes back on screen.
        mock("/Mock/Up")
        XCUIDevice.shared.press(.home)
        Thread.sleep(forTimeInterval: 2)
        app.activate()
        XCTAssertTrue(waitForReport("/UserData", item: Self.tearsOfSteel, timeout: 40, after: before), "Jellyfin never heard where the copy was left")
    }

    /// An administrator on a Jellyfin without Mira's extension, as most are: « Downloads » could only
    /// say the extension is out of date (Jellyfin answers 404 at Mira/torlink), so Settings offers it only where the
    /// extension answers; « Watching now » needs nothing but Jellyfin.
    @MainActor
    func testAdministration() throws {
        mock("/Mock/Admin")
        var app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        openSettings(app)
        // The section's first row and its footer both drawn: any row between them is too (a list draws what it shows).
        var now = app.buttons["settings.now"]
        var footer = app.staticTexts.matching(NSPredicate(format: "label == 'More in Mira for Windows and Mac.'")).firstMatch
        for _ in 0..<8 where !(now.exists && footer.exists) { app.swipeUp(velocity: .slow) }
        XCTAssertTrue(now.exists && footer.exists, "An administrator has no Server section")
        XCTAssertFalse(app.buttons["settings.downloads"].exists, "Downloads offered by a Jellyfin without Mira's extension")
        settle()
        capture("71-administration")

        // The extension installed on Jellyfin: offered the next time Settings opens.
        mock("/Mock/Extension")
        app = launch(language: "en", locale: "en_US", reset: false)
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        openSettings(app)
        now = app.buttons["settings.now"]
        footer = app.staticTexts.matching(NSPredicate(format: "label == 'More in Mira for Windows and Mac.'")).firstMatch
        for _ in 0..<8 where !(now.exists && footer.exists) { app.swipeUp(velocity: .slow) }
        XCTAssertTrue(app.buttons["settings.downloads"].exists, "Downloads not offered with Mira's extension")
        settle()
        capture("72-administration-extension")
    }

    /// « Watch it while it downloads » (/Mock/Arriving): a film still coming first in Movies, its sheet, « Play », and
    /// Apple's player over it: it stops where the film does, says so, goes on once the rest is there, and closed, says the
    /// film still comes, with « Stop and delete ». In Shows, a season paused: its episodes in the sheet. The film is the
    /// player's, cut as Mira's extension cuts one (tools/ios/live.sh), so this is also where Apple's player is seen to wait
    /// for a segment that comes late.
    @MainActor
    func testArriving() throws {
        // Tried again after a failure: the Mira of the first try, still open, asks the server PC to play its film again, and
        // that would be read below as this one's.
        XCUIApplication().terminate()
        mock("/Mock/Arriving")
        let log = { (try? String(contentsOf: URL(string: "http://\(Self.server)/Mock/ArrivingLog")!, encoding: .utf8)) ?? "nothing" }
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)

        openTab(app, "tab.shows")
        let season = app.buttons["arriving." + String(repeating: "b2", count: 20)]
        XCTAssertTrue(season.waitForExistence(timeout: 20), "Shows has no season still coming")
        XCTAssertEqual(season.label, "Caminandes, Season 1 · paused")
        season.tap()
        let play = app.buttons["arriving.play"], pause = app.buttons["arriving.pause"]
        XCTAssertTrue(play.waitForExistence(timeout: 5), "Its poster opened no sheet")
        XCTAssertEqual(pause.label, "Resume")
        pause.tap()
        XCTAssertTrue(waitForLabel(pause, "Pause", timeout: 10), "« Resume » changed nothing: \(log())")
        play.tap()
        XCTAssertTrue(app.buttons["arriving.episode.3"].waitForExistence(timeout: 5), "A season asks for no episode")
        XCTAssertFalse(app.buttons["arriving.episode.4"].exists, "Its files say three episodes: more are offered")
        settle()
        capture("73-arriving-episodes")
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.08)).tap()
        XCTAssertTrue(waitFor({ !app.buttons["arriving.episode.3"].exists }, timeout: 5), "A tap above the sheet did not close it")
        XCTAssertFalse(log().contains("POST live"), "Nothing was played, and the server PC was asked: \(log())")

        openTab(app, "tab.movies")
        let film = app.buttons["arriving." + String(repeating: "a1", count: 20)]
        XCTAssertTrue(film.waitForExistence(timeout: 20), "Movies has no film still coming")
        XCTAssertEqual(film.label, "The Daily Dweebs, 2017 · arriving")
        settle()
        capture("74-arriving-movies")
        film.tap()
        XCTAssertTrue(play.waitForExistence(timeout: 5), "Its poster opened no sheet")
        settle()
        capture("75-arriving-sheet")
        play.tap()
        XCTAssertTrue(app.buttons["arriving.cancel"].waitForExistence(timeout: 4), "The sheet did not wait for its start: \(log())")
        capture("76-arriving-wait")

        // Its player, once the sheet is gone: up to the 14 s that have come, then it waits and says so.
        let button = app.buttons["player.play"]
        XCTAssertTrue(button.waitForExistence(timeout: 20), "Its player never opened: \(log()). \(shown(app)) ### Asked: \(lastAsked())")
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(waitFor({ (self.seconds(app) ?? 0) >= 2 }, timeout: 30), "It never played; at \(seconds(app) ?? -1) s, asked: \(log())")
        let note = app.descendants(matching: .any)["player.note"]
        XCTAssertTrue(note.waitForExistence(timeout: 30), "Nothing said the rest isn't here, at \(seconds(app) ?? -1) s")
        XCTAssertTrue(note.label.hasPrefix("Not here yet"), note.label)
        let edge = seconds(app) ?? 0
        XCTAssertTrue(edge < 15, "It played past what had come: \(edge) s")
        capture("77-arriving-not-here")
        // Late as a slow download makes it: longer than Apple's player waits for the first byte of a segment.
        Thread.sleep(forTimeInterval: 20)
        mock("/Mock/Arrived?seconds=999")
        XCTAssertTrue(waitFor({ (self.seconds(app) ?? 0) >= edge + 3 }, timeout: 45), "It did not go on once the rest was there, at \(seconds(app) ?? -1) s")
        XCTAssertFalse(note.exists, "« Not here yet » stayed")

        // Closed on the way, the film all there: nothing left to say or to stop.
        closePlayer(app)
        XCTAssertFalse(app.buttons["Stop and delete"].waitForExistence(timeout: 2), "« Stop and delete » offered for a film that is all there")

        // Played again while it comes, closed: it goes on, and « Stop and delete » is asked of the server PC.
        mock("/Mock/Arriving")
        XCTAssertTrue(film.waitForExistence(timeout: 25), "Movies lost its film still coming")
        film.tap()
        XCTAssertTrue(play.waitForExistence(timeout: 5), "Its poster opened no sheet")
        play.tap()
        XCTAssertTrue(button.waitForExistence(timeout: 20), "Its player never opened again: \(log())")
        XCTAssertTrue(waitFor({ (self.seconds(app) ?? 0) >= 1 }, timeout: 30), "It never played again")
        closePlayer(app)
        let stop = app.buttons["Stop and delete"]
        XCTAssertTrue(stop.waitForExistence(timeout: 5), "Closed on the way, nothing says it still comes")
        capture("78-arriving-closed")
        stop.tap()
        XCTAssertTrue(waitFor({ log().contains("live/live1/delete") }, timeout: 5), "« Stop and delete » asked nothing of the server PC: \(log())")
    }

    /// « Discover » at the top of Movies, once the server's extension has it (/Mock/Discover): the film at its top named
    /// by its row, the rest of the saga Sintel and Spring are in, the genre's and what comes out; a film's page with its
    /// trailer; no « Get » for an account that may not download, and why. Pictures only with the account's token.
    @MainActor
    func testDiscover() throws {
        mock("/Mock/Discover")
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        // Touched once the bar is still, and again until Movies is open: a tab touched during the bar's spring landed on
        // its neighbour, and Movies never asked for Discover (« the app asked: [] », 2026-12-10).
        openTab(app, "tab.movies")
        let entry = app.descendants(matching: .any)["discover.entry"]
        let asked = { (try? String(contentsOf: URL(string: "http://\(Self.server)/Mock/DiscoverLog")!, encoding: .utf8)) ?? "nothing" }
        XCTAssertTrue(entry.waitForExistence(timeout: 15), "Movies has no Discover line, with an extension that has it; the app asked: \(asked())")
        settle()
        capture("58-movies-discover")

        entry.tap()
        // « La une »: the week's pick (the best known film of the library's saga), its why, the tabs, the blocks.
        let name = app.staticTexts["discover.name"]
        XCTAssertTrue(name.waitForExistence(timeout: 20), "Discover showed no pick of the week")
        XCTAssertEqual(name.label, "Charge")
        let kicker = app.descendants(matching: .any)["discover.kicker"]
        XCTAssertTrue(kicker.exists && kicker.label.contains("BLENDER OPEN MOVIES"), "The pick doesn't say why it was picked: \(kicker.label)")
        XCTAssertTrue(app.staticTexts["discover.week"].exists, "No week under Discover's name")
        XCTAssertTrue(app.descendants(matching: .any)["discover.saga"].exists, "No saga to complete beside the pick")
        XCTAssertTrue(app.descendants(matching: .any)["discover.trending"].exists, "No number one of the week beside the pick")
        XCTAssertTrue(app.descendants(matching: .any)["discover.top.1"].waitForExistence(timeout: 10), "No Top 10")
        XCTAssertTrue(app.descendants(matching: .any)["discover.card.9302"].waitForExistence(timeout: 10), "The genre's row isn't offered")
        XCTAssertTrue(app.descendants(matching: .any)["discover.coming"].exists, "Nothing says what comes out")
        XCTAssertFalse(app.descendants(matching: .any)["discover.card.45745"].exists, "A film the library has is offered")
        XCTAssertFalse(app.descendants(matching: .any)["discover.get"].exists, "Get offered to an account that may not download")
        settle()
        capture("58b-discover")
        app.swipeUp()
        settle()
        capture("58d-discover-more")
        app.swipeDown()
        app.swipeDown()

        // The Shows tab: the stand-in has no show to offer, the page says so; All brings the blocks back.
        let shows = app.segmentedControls.buttons["Shows"]
        XCTAssertTrue(shows.waitForExistence(timeout: 5), "No Shows tab")
        shows.tap()
        XCTAssertTrue(app.descendants(matching: .any)["discover.state"].waitForExistence(timeout: 5), "An empty tab says nothing")
        app.segmentedControls.buttons["All"].tap()
        XCTAssertTrue(app.staticTexts["discover.name"].waitForExistence(timeout: 5), "All doesn't bring the pick back")

        // « Surprise me »: a title drawn on the wall of posters, another one (the earlier draws appear), back to the page.
        let surprise = app.descendants(matching: .any)["discover.surprise"]
        XCTAssertTrue(surprise.waitForExistence(timeout: 5), "No Surprise me in Discover's bar")
        surprise.tap()
        // The wall's posters go out for about two seconds and keep the app busy: a query waits for them, by then the title
        // is drawn. The picture is taken past the push, without a query, while the wall still shows.
        Thread.sleep(forTimeInterval: 0.6)
        capture("58e-surprise-draw")
        let drawn = app.staticTexts["surprise.name"]
        XCTAssertTrue(drawn.waitForExistence(timeout: 15), "Surprise me drew nothing")
        let first = drawn.label
        settle()
        capture("58f-surprise")
        app.descendants(matching: .any)["surprise.another"].tap()
        XCTAssertTrue(app.descendants(matching: .any)["surprise.earlier"].waitForExistence(timeout: 15), "Another one shows no earlier draws")
        XCTAssertNotEqual(app.staticTexts["surprise.name"].label, first, "Another one drew the same title")
        app.navigationBars.buttons.element(boundBy: 0).tap()
        XCTAssertTrue(app.staticTexts["discover.name"].waitForExistence(timeout: 5), "Back from Surprise me doesn't show the page")

        app.descendants(matching: .any)["discover.more"].tap()
        XCTAssertTrue(app.descendants(matching: .any)["discover.trailer"].waitForExistence(timeout: 15), "A film's page has no trailer")
        XCTAssertTrue(app.staticTexts["An old man defends his oil station."].exists, "A film's page has no tagline")
        XCTAssertTrue(app.staticTexts["discover.note"].exists, "Nothing says why Get isn't there")
        settle()
        capture("58c-discover-film")
    }

    /// « Anime lists », once the server's extension has them (/Mock/Lists; no site is asked anything): the page before a
    /// list is connected, then with both; « My list » in Discover, an entry changed from it and sent once; its line on a
    /// title's page, and a film Mira could not tell, linked by hand.
    @MainActor
    func testAnimeLists() throws {
        mock("/Mock/Lists?state=none")
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        let any = { (id: String) in app.descendants(matching: .any)[id].firstMatch }
        let changed = { (what: String) -> Bool in
            let log = (try? String(contentsOf: URL(string: "http://\(Self.server)/Mock/ListsLog")!, encoding: .utf8)) ?? ""
            return log.contains(what)
        }

        // Settings → Anime lists, nothing connected.
        openSettings(app)
        let row = app.buttons["settings.anime"]
        for _ in 0..<8 where !(row.exists && row.isHittable) { app.swipeUp(velocity: .slow) }
        XCTAssertTrue(row.exists, "No Anime lists in Settings")
        row.tap()
        XCTAssertTrue(app.buttons["anime.connect.anilist"].waitForExistence(timeout: 10) && app.buttons["anime.connect.mal"].exists, "A site can't be connected")
        settle()
        capture("90-anime-lists-none")

        // Both connected (on another device), read again as the page shows again.
        mock("/Mock/Lists")
        app.navigationBars.buttons.element(boundBy: 0).tap()
        XCTAssertTrue(row.waitForExistence(timeout: 5), "Back from Anime lists doesn't show Settings")
        row.tap()
        XCTAssertTrue(app.buttons["anime.site.anilist"].waitForExistence(timeout: 10) && app.buttons["anime.site.mal"].exists, "The lists connected aren't shown")
        XCTAssertTrue(any("anime.tick").exists, "No switch for ticking")
        settle()
        capture("90b-anime-lists")
        let undo = app.buttons["anime.undo"].firstMatch
        for _ in 0..<5 where !(undo.exists && undo.isHittable) { app.swipeUp(velocity: .slow) }
        settle()
        capture("90c-anime-lists-sent")
        undo.tap()
        XCTAssertTrue(waitFor({ changed("/journal/s1/undo") }, timeout: 8), "Undo asked nothing of the server")

        // Discover → « My list ».
        openTab(app, "tab.movies")
        let entry = any("discover.entry")
        XCTAssertTrue(entry.waitForExistence(timeout: 15), "Movies has no Discover line")
        entry.tap()
        let tab = app.segmentedControls.buttons["My list"]
        XCTAssertTrue(tab.waitForExistence(timeout: 20), "Discover has no My list")
        tab.tap()
        XCTAssertTrue(app.staticTexts["list.name"].waitForExistence(timeout: 15), "My list has nothing to go on with")
        XCTAssertEqual(app.staticTexts["list.name"].label, "Pioneer One")
        XCTAssertTrue(app.buttons["list.play"].exists && any("list.row.ready").exists, "Nothing is ready to watch")
        settle()
        capture("91-my-list")
        app.swipeUp()
        settle()
        XCTAssertTrue(any("list.row.toGet").exists && any("list.row.next").exists, "Nothing to get, nothing that comes next")
        capture("91b-my-list-more")
        app.swipeDown()
        app.swipeDown()

        // The entry: one episode more, one point more, sent together once the sheet closes.
        app.buttons["list.place"].tap()
        XCTAssertTrue(app.buttons["anime.done"].waitForExistence(timeout: 5), "The entry didn't open")
        settle()
        capture("92-my-list-entry")
        let more = { (id: String) in
            let named = app.buttons[id + "-Increment"]
            return named.exists ? named : app.steppers[id].buttons.element(boundBy: 1)
        }
        more("anime.episodes").tap()
        more("anime.score").tap()
        app.buttons["anime.done"].tap()
        XCTAssertTrue(waitFor({ changed("\"progress\":2") && changed("\"score\":90") }, timeout: 8), "The change wasn't sent")
        XCTAssertTrue(waitFor({ app.buttons["list.place"].label.contains("2 of 6") }, timeout: 8), "My list still says \(app.buttons["list.place"].label)")

        // A title's page: its line, the entry, « Not this one? ».
        any("list.card.103").tap()
        let line = any("title.anime")
        XCTAssertTrue(line.waitForExistence(timeout: 15), "The title's page has no My list line")
        settle()
        capture("93-title-my-list")
        line.tap()
        XCTAssertTrue(app.buttons["anime.wrong"].waitForExistence(timeout: 5), "The line doesn't open its entry")
        app.buttons["anime.wrong"].tap()
        XCTAssertTrue(any("anime.choice.103").waitForExistence(timeout: 10), "The search found nothing")
        settle()
        capture("93b-which-anime")
        app.navigationBars.buttons.element(boundBy: 0).tap()
        XCTAssertTrue(app.buttons["anime.done"].waitForExistence(timeout: 5), "Back from the search doesn't show the entry")
        app.buttons["anime.done"].tap()

        // A film Mira could not tell: linked from Settings.
        openTab(app, "tab.settings")
        let unsure = app.buttons["anime.unsure"].firstMatch
        XCTAssertTrue(waitFor({ app.navigationBars["Anime lists"].exists || row.exists }, timeout: 8), "Settings didn't show")
        if !app.navigationBars["Anime lists"].exists { row.tap() }
        // Above where the page was left, or below its top when it opened again: looked for both ways.
        for turn in 0..<12 where !(unsure.exists && unsure.isHittable) {
            if turn < 5 { app.swipeDown(velocity: .slow) } else { app.swipeUp(velocity: .slow) }
        }
        XCTAssertTrue(unsure.exists, "No season to link")
        unsure.tap()
        XCTAssertTrue(any("anime.choice.108").waitForExistence(timeout: 10), "The search found nothing for the film in doubt")
        any("anime.choice.108").tap()
        app.buttons["anime.link"].tap()
        XCTAssertTrue(waitFor({ changed("PUT /link") }, timeout: 8), "Link asked nothing of the server")
        XCTAssertTrue(waitFor({ !unsure.exists }, timeout: 8), "The film linked is still to link")
    }

    /// The largest text a person may choose short of the accessibility sizes' last ones, in French (the longer
    /// language): every screen still reads, nothing cut.
    @MainActor
    func testLargeText() throws {
        let app = launch(language: "fr", locale: "fr_FR", extra: ["-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityL"])
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continuer à regarder"].waitForExistence(timeout: 20), "L'Accueil n'a pas montré Continuer à regarder")
        dismissSavePassword(app)
        settle()
        capture("21-accueil-grand")
        // The tabs first: once a page has scrolled, the tab bar keeps only the current tab.
        let settings = app.buttons["tab.settings"]
        XCTAssertTrue(settings.waitForExistence(timeout: 5), "Pas d'onglet Réglages en grand texte")
        settings.tap()
        settle()
        capture("24-reglages-grand")
        let films = app.buttons["tab.movies"]
        XCTAssertTrue(films.waitForExistence(timeout: 5), "Pas d'onglet Films en grand texte")
        films.tap()
        settle()
        capture("23-films-grand")
        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 10), "Tears of Steel absent des films")
        tapCard(app, poster)
        XCTAssertTrue(app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 10), "La fiche ne s'est pas ouverte")
        settle()
        capture("22-fiche-grand")
        app.swipeUp()
        settle()
        capture("22b-fiche-grand-suite")
    }

    /// Mira's own player, sideways, on Sintel (its trailer when ios.yml could fetch it, with its trickplay pictures):
    /// the controls, the menus, a double tap, what a finger holds, the padlock, then reduced over the tabs and closed.
    @MainActor
    func testPlayer() throws {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        let movies = app.buttons["tab.movies"]
        XCTAssertTrue(movies.waitForExistence(timeout: 5), "No Movies tab")
        movies.tap()
        let sintel = app.buttons["Sintel, 2010"].firstMatch
        XCTAssertTrue(sintel.waitForExistence(timeout: 15), "No card for Sintel")
        tapCard(app, sintel)
        let start = app.buttons["title.play"]
        XCTAssertTrue(start.waitForExistence(timeout: 10), "Sintel's page has no Play")
        start.tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        XCTAssertTrue(waitForReport("/Start", item: Self.sintel, timeout: 30), "Jellyfin never heard that Sintel started")
        Thread.sleep(forTimeInterval: 2)

        // Paused, the controls stay.
        XCTAssertTrue(pause(app), "The player does not pause")
        settle()
        capture("31-player")

        // Quality and the sleep timer; then audio and subtitles: Apple's menus, in glass.
        for (button, name) in [("player.more", "32-player-menu"), ("player.tracks", "33-player-tracks")] {
            let menu = app.buttons[button]
            XCTAssertTrue(menu.waitForExistence(timeout: 5), "No \(button) in the player")
            menu.tap()
            Thread.sleep(forTimeInterval: 1.5)
            capture(name)
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.08, dy: 0.5)).tap()
            Thread.sleep(forTimeInterval: 1)
        }

        // A double tap on the right: 10 s forward, its pill on that side.
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.86, dy: 0.5)).doubleTap()
        capture("34-player-skip")
        Thread.sleep(forTimeInterval: 1.5)

        // What a finger holds: the timeline and its thumbnail, the volume, twice as fast, the padlock.
        let showcase = app.buttons["player.showcase"]
        XCTAssertTrue(showcase.exists, "No showcase button in a debug build")
        for name in ["35-player-scrub", "36-player-volume", "37-player-fast", "38-player-locked"] {
            showcase.tap()
            Thread.sleep(forTimeInterval: name == "35-player-scrub" ? 2.5 : 1)
            capture(name)
        }
        showcase.tap()

        // Reduced: the bar over the tabs, upright; a tap opens the player again.
        let minimize = app.buttons["player.minimize"]
        XCTAssertTrue(minimize.waitForExistence(timeout: 5), "No Reduce in the player")
        minimize.tap()
        XCUIDevice.shared.orientation = .portrait
        let bar = app.descendants(matching: .any)["mini"]
        XCTAssertTrue(bar.waitForExistence(timeout: 10), "Reducing the player showed no bar over the tabs")
        settle()
        capture("39-player-reduced")
        // A group made here while Sintel plays under its page takes it; left, then another made: that one too (it stayed
        // empty before 2026-12-25, the player still tied to the first).
        for turn in ["first", "second"] {
            let put = syncs("SetNewQueue").count
            app.buttons["title.more"].tap()
            let together = app.buttons.matching(NSPredicate(format: "identifier == 'title.together' OR label == 'Watch together'")).firstMatch
            XCTAssertTrue(together.waitForExistence(timeout: 5), "« … » has no Watch together")
            settle()
            together.tap()
            let create = app.buttons["together.create"]
            XCTAssertTrue(create.waitForExistence(timeout: 5), "Watch together opened nothing for the \(turn) group. \(shown(app, ["Sheet", "Button"]))")
            settle()
            create.tap()
            let group = app.descendants(matching: .any)["together.group"]
            XCTAssertTrue(group.waitForExistence(timeout: 15), "Making the \(turn) group did not show it on the title page")
            XCTAssertTrue(waitFor({ syncs("SetNewQueue").count > put }, timeout: 15), "The \(turn) group made while Sintel plays stays empty")
            XCTAssertEqual(syncs("SetNewQueue").last?["PlayingQueue"] as? [String], [Self.sintel])
            let leave = app.buttons["together.leave"]
            for _ in 0..<4 where !(leave.exists && leave.isHittable) { app.swipeUp() }
            leave.tap()
            XCTAssertTrue(group.waitForNonExistence(timeout: 15), "Leaving the \(turn) group did not take it off the title page")
            for _ in 0..<4 where !(start.exists && start.isHittable) { app.swipeDown() }
        }
        // Home scrolled down: the tab bar folds to its open tab, the reduced player beside it; back at the top, over it.
        app.buttons["tab.home"].tap()
        app.swipeUp()
        settle()
        XCTAssertTrue(bar.exists, "The reduced player left as the tab bar folded")
        capture("39b-player-folded")
        let close = app.buttons["mini.close"]
        for _ in 0..<3 where !close.waitForExistence(timeout: 3) { app.swipeDown() }
        close.tap()
        XCTAssertTrue(waitForReport("/Stopped", item: Self.sintel, timeout: 20), "Closing the bar did not stop Sintel")
    }

    /// Another tab opened while Home reads its first page, just after signing in, then Home again: read again. Its reading
    /// stops with the page, and it stayed grey for good before 2026-12-25.
    @MainActor
    func testHomeLeftWhileLoading() throws {
        let app = launch(language: "en", locale: "en_US")
        mock("/Mock/Slow?ms=15000")
        signIn(app, password: "mira")
        XCTAssertTrue(app.buttons["tab.movies"].waitForExistence(timeout: 40), "Signing in never led to the tabs")
        dismissSavePassword(app, timeout: 8)
        XCTAssertFalse(app.staticTexts["Continue watching"].exists, "Home was read before its tab was left: nothing to see here")
        openTab(app, "tab.movies")
        mock("/Mock/Up")
        openTab(app, "tab.home")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home stays grey once left while it loaded")
    }

    /// Home's banner plays what it shows with the tracks Mira chose, as a title's page does. Home's lists come without the
    /// titles' files (Jellyfin gives them only when asked), and Jellyfin reads the tracks asked only for the file named
    /// (12.1): the banner's Resume named none, and Jellyfin played its own audio under the one Mira's menu showed.
    @MainActor
    func testResumeFromBanner() throws {
        let app = launch(language: "fr", locale: "fr_FR")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continuer à regarder"].waitForExistence(timeout: 20), "L'Accueil n'a pas montré Continuer à regarder")
        dismissSavePassword(app)
        // The slide on screen, whichever the banner turned to: each plays a title of Home's lists. The banner turns every
        // 9 s and each slide has its button at the same place: touched where it is now (a button found before a turn is
        // another slide's at the touch), and again if the touch fell during a turn or under a late « Save Password? ».
        // Found by its frame, never by isHittable: asked of a slide beside the screen, XCTest fails the test (« Failed to
        // determine hittability … Activation point invalid »), and the banner has turned by now (CI, 2026-11-12).
        let buttons = app.buttons.matching(identifier: "banner.play")
        XCTAssertTrue(buttons.firstMatch.waitForExistence(timeout: 10), "Pas de Reprendre dans le bandeau")
        let screen = app.windows.firstMatch.frame
        let before = playbackAsks().count
        var asked: [[String: Any]] = []
        for _ in 0..<3 where asked.isEmpty {
            dismissSavePassword(app, timeout: 1)
            if let shown = buttons.allElementsBoundByIndex.first(where: { screen.contains(CGPoint(x: $0.frame.midX, y: $0.frame.midY)) }) {
                let frame = shown.frame
                app.coordinate(withNormalizedOffset: .zero).withOffset(CGVector(dx: frame.midX, dy: frame.midY)).tap()
            }
            let deadline = Date().addingTimeInterval(15)
            while asked.isEmpty, Date() < deadline {
                asked = Array(playbackAsks().dropFirst(before))
                if asked.isEmpty { Thread.sleep(forTimeInterval: 0.5) }
            }
        }
        let first = try XCTUnwrap(asked.first, "Jellyfin ne s'est jamais vu demander quoi lire")
        let title = first["item"] as? String ?? "?"
        XCTAssertEqual(first["source"] as? String, title, "Le bandeau n'a pas nommé le fichier de \(title) : Jellyfin lit alors ses propres pistes")
        XCTAssertNotNil(first["audio"] as? Int, "Aucune piste audio demandée pour \(title)")
        // Left as it is, not reduced and closed: the banner resumes minutes into the stand-in's clip of 10 s, which ends
        // at once (a cut: « Lecture impossible », no Reduce button). The next test launches Mira anew.
    }

    /// Mira's opening (App/Opening.swift), as Mira opens every day, signed in: Jellyfin slow to answer, the opening gives
    /// way to Home once drawn; Jellyfin away (every connection cut, a PC switched off), it gives way at once to the Home
    /// kept from the last time, which says it can't reach Jellyfin; Jellyfin back, Retry brings Home. Then the starts in
    /// trouble, as Windows' and the Mac's --start-check: Jellyfin that never answers, the opening gives way to the Home
    /// kept at its limit; the session refused, the sign-in screen. Each time, how long the main thread was held at most
    /// (FreezeWatch), held to its budget by ios.yml.
    @MainActor
    func testOpening() throws {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)

        mock("/Mock/Slow?ms=1500")
        var started = Date()
        let slow = launch(language: "en", locale: "en_US", reset: false)
        // XCTest may wait for the app to be idle, the opening gone: said, for what the timings mean.
        let opening = slow.descendants(matching: .any)["opening"]
        print("MIRA-OPENING slow: launched after \(Date().timeIntervalSince(started)) s, opening shown: \(opening.exists)")
        XCTAssertTrue(opening.waitForNonExistence(timeout: 20), "The opening never gave way to Home")
        print("MIRA-OPENING slow: gone after \(Date().timeIntervalSince(started)) s")
        XCTAssertTrue(slow.staticTexts["Continue watching"].exists, "The opening gave way to no Home")
        print("MIRA-OPENING slow: main thread held at most \(held(slow)) ms")
        XCTAssertFalse(slow.buttons["Retry"].exists, "Home says Jellyfin can't be reached though it answered")
        settle()
        capture("51-opening-home")

        mock("/Mock/Down")
        started = Date()
        let away = launch(language: "en", locale: "en_US", reset: false)
        XCTAssertTrue(away.descendants(matching: .any)["opening"].waitForNonExistence(timeout: 20), "The opening never left with Jellyfin away")
        print("MIRA-OPENING away: gone after \(Date().timeIntervalSince(started)) s")
        let retry = away.buttons["Retry"]
        XCTAssertTrue(retry.waitForExistence(timeout: 30), "The Home kept from before does not say Jellyfin can't be reached")
        XCTAssertTrue(away.staticTexts["Continue watching"].exists, "The Home kept from before is not shown")
        print("MIRA-OPENING away: main thread held at most \(held(away)) ms")
        settle()
        capture("52-opening-away")

        mock("/Mock/Up")
        // Home may already have tried again on its own (Jellyfin back between the two lines): then nothing to tap.
        if retry.exists { retry.tap() }
        XCTAssertTrue(retry.waitForNonExistence(timeout: 20), "Retry did not bring Home back from Jellyfin")

        // Jellyfin that takes the connection and never answers (a PC asleep, a server stuck): the opening gives way to
        // the Home kept from before at its limit (OpeningPlan.longest), never later.
        mock("/Mock/Slow?ms=60000")
        started = Date()
        let silent = launch(language: "en", locale: "en_US", reset: false)
        XCTAssertTrue(silent.descendants(matching: .any)["opening"].waitForNonExistence(timeout: 30), "The opening never left with Jellyfin not answering")
        print("MIRA-OPENING silent: gone after \(Date().timeIntervalSince(started)) s")
        XCTAssertTrue(silent.staticTexts["Continue watching"].exists, "The Home kept from before is not shown while Jellyfin doesn't answer")
        print("MIRA-OPENING silent: main thread held at most \(held(silent)) ms")
        capture("52b-opening-silent")

        // The session refused at the start (signed out from Jellyfin's dashboard): the sign-in screen, saying why. Last:
        // the session is gone.
        mock("/Mock/Revoke")
        started = Date()
        let refused = launch(language: "en", locale: "en_US", reset: false)
        XCTAssertTrue(refused.textFields["login.address"].waitForExistence(timeout: 30), "A session refused at the start did not bring the sign-in screen")
        print("MIRA-OPENING refused: sign-in after \(Date().timeIntervalSince(started)) s")
        print("MIRA-OPENING refused: main thread held at most \(held(refused)) ms")
    }

    /// The main thread's longest wait since this launch of Mira (FreezeWatch, said by Debug builds), in milliseconds.
    @MainActor
    private func held(_ app: XCUIApplication) -> String {
        let element = app.staticTexts["debug.stall"]
        return element.waitForExistence(timeout: 5) ? element.label : "?"
    }

    /// Jellyfin forgets the session (signed out from its dashboard, the device removed): the next screen that asks it
    /// something, here the recap in Settings, brings back the sign-in screen saying why, never « Wrong username or
    /// password. » under a screen that keeps a dead session; signing in again brings Home back.
    @MainActor
    func testSessionEnded() throws {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        let settings = app.buttons["tab.settings"]
        XCTAssertTrue(settings.waitForExistence(timeout: 5), "No Settings tab")
        settings.tap()
        XCTAssertTrue(app.navigationBars["Settings"].waitForExistence(timeout: 10), "Settings did not open")
        mock("/Mock/Revoke")
        let recap = app.buttons["settings.report"].firstMatch
        XCTAssertTrue(recap.waitForExistence(timeout: 5), "No Your recap in Settings")
        recap.tap()
        let address = app.textFields["login.address"]
        if !address.waitForExistence(timeout: 15) {
            capture("53-session-ended-kept")
            XCTFail("A request refused for the session did not end it: \(app.staticTexts.allElementsBoundByIndex.map(\.label))")
            return
        }
        let why = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS 'session on Jellyfin has ended'")).firstMatch
        XCTAssertTrue(why.waitForExistence(timeout: 5), "The sign-in screen does not say the session ended")
        XCTAssertFalse(app.staticTexts["Wrong username or password."].exists, "An ended session is said as a wrong password")
        settle()
        capture("53-session-ended")
        app.buttons["login.continue"].tap()
        signInAccount(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Signing in again did not bring Home back")
        dismissSavePassword(app)

        // Ended again while a film plays: the film stays, the sign-in screen comes once its player is reduced. Sintel, whose
        // trailer lasts, and paused first: at the end of the others' 10 s clip the stream is asked for again, which a
        // session ended closes.
        app.buttons["tab.movies"].tap()
        let film = app.buttons["Sintel, 2010"].firstMatch
        XCTAssertTrue(film.waitForExistence(timeout: 15), "No card for Sintel")
        tapCard(app, film)
        let start = app.buttons["title.play"]
        XCTAssertTrue(start.waitForExistence(timeout: 10), "Sintel's page has no Play")
        let before = reports("/Start", item: Self.sintel)
        start.tap()
        // Paused before anything else: it starts at 40 %, so half a minute is left of it, and a slow Mac took longer than
        // that to turn the iPhone, ask Jellyfin and find the button (2026-12-27: over, its player had closed).
        let play = app.buttons["player.play"]
        XCTAssertTrue(play.waitForExistence(timeout: 20), "The player shows no Play button")
        XCTAssertTrue(pause(app), "Sintel does not pause")
        XCTAssertTrue(waitForReport("/Start", item: Self.sintel, timeout: 30, after: before), "Jellyfin never heard that Sintel started")
        XCTAssertTrue(pause(app), "Sintel does not stay paused")
        XCUIDevice.shared.orientation = .landscapeLeft
        settle()
        mock("/Mock/Revoke")
        // Paused too, Jellyfin is told every 10 s where the film is: it refuses.
        let closed = address.waitForExistence(timeout: 12)
        capture("53b-session-ended-film")
        XCTAssertFalse(closed, "The session ended in the middle of the film closed its player")
        XCTAssertTrue(reveal(play, app), "The player went with the session")
        let minimize = app.buttons["player.minimize"]
        XCTAssertTrue(reveal(minimize, app), "The player shows no Reduce button")
        minimize.tap()
        XCUIDevice.shared.orientation = .portrait
        XCTAssertTrue(address.waitForExistence(timeout: 15), "The session ended during the film is not said once its player is reduced")
        XCTAssertTrue(why.waitForExistence(timeout: 5), "The sign-in screen does not say the session ended during the film")
    }

    /// The film of Mira's opening (ios.yml's film: testOpeningFilm records the simulator meanwhile; skipped otherwise):
    /// opened with Jellyfin slow, quick, then away and back, between the marks ios.yml cuts the film at.
    @MainActor
    func testOpeningFilm() throws {
        guard ProcessInfo.processInfo.environment["MIRA_FILM"] == "1" else { throw XCTSkip("Only for ios.yml's film") }
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        settle()
        // From the Home Screen each time, as a person opens Mira: Jellyfin slow, then quick.
        @MainActor func fromHomeScreen() -> XCUIApplication {
            XCUIDevice.shared.press(.home)
            Thread.sleep(forTimeInterval: 1.2)
            return launch(language: "en", locale: "en_US", reset: false)
        }
        XCUIDevice.shared.press(.home)
        Thread.sleep(forTimeInterval: 1)
        mock("/Mock/Mark?name=film-start")
        for answer in ["/Mock/Slow?ms=1200", "/Mock/Up"] {
            mock(answer)
            let opened = fromHomeScreen()
            XCTAssertTrue(opened.descendants(matching: .any)["opening"].waitForNonExistence(timeout: 20), "The opening never gave way to Home")
            Thread.sleep(forTimeInterval: 2.5)
        }
        // Jellyfin away, then back: Retry.
        mock("/Mock/Down")
        let away = fromHomeScreen()
        let retry = away.buttons["Retry"]
        XCTAssertTrue(retry.waitForExistence(timeout: 30), "Home does not say Jellyfin can't be reached")
        Thread.sleep(forTimeInterval: 2.5)
        mock("/Mock/Up")
        // Home may already have tried again on its own (Jellyfin back between the two lines): then nothing to tap.
        if retry.exists { retry.tap() }
        XCTAssertTrue(retry.waitForNonExistence(timeout: 20), "Retry did not bring Home back from Jellyfin")
        Thread.sleep(forTimeInterval: 2)
        mock("/Mock/Mark?name=film-end")
    }

    /// The film of the seasons' pill (« La gelée », ios.yml's film: testSeasonsFilm; skipped otherwise): Pioneer One's
    /// chips touched one after the other, Jellyfin quick, then slow (the season before stays, dimmed, until the next).
    @MainActor
    func testSeasonsFilm() throws {
        guard ProcessInfo.processInfo.environment["MIRA_FILM"] == "1" else { throw XCTSkip("Only for ios.yml's film") }
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 10), "No card for Pioneer One")
        tapCard(app, series)
        let first = app.buttons["Season 1"]
        let extras = app.buttons["series.chip.extras"]
        XCTAssertTrue(extras.waitForExistence(timeout: 10), "No chip « Extras » after the seasons")
        app.swipeUp()
        for _ in 0..<4 where !(extras.exists && extras.isHittable) { app.swipeDown() }
        XCTAssertTrue(first.exists && first.isHittable, "No chip « Season 1 »")
        settle()
        mock("/Mock/Mark?name=film-start")
        Thread.sleep(forTimeInterval: 0.8)
        for answer in ["/Mock/Up", "/Mock/Slow?ms=900"] {
            mock(answer)
            for chip in [extras, first, extras, first] {
                chip.tap()
                Thread.sleep(forTimeInterval: 1.6)
            }
        }
        mock("/Mock/Up")
        XCTAssertTrue(app.buttons["episode.play.1"].waitForExistence(timeout: 10), "Season 1's episodes did not come back")
        mock("/Mock/Mark?name=film-end")
    }

    /// The film of « Surprise me »'s wall (« Le mur », ios.yml's film: testSurpriseFilm; skipped otherwise): a first draw,
    /// another one, the first one opened again from the earlier draws, one refused.
    @MainActor
    func testSurpriseFilm() throws {
        guard ProcessInfo.processInfo.environment["MIRA_FILM"] == "1" else { throw XCTSkip("Only for ios.yml's film") }
        mock("/Mock/Discover")
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        openTab(app, "tab.movies")
        let entry = app.descendants(matching: .any)["discover.entry"]
        XCTAssertTrue(entry.waitForExistence(timeout: 15), "Movies has no Discover line")
        entry.tap()
        XCTAssertTrue(app.staticTexts["discover.name"].waitForExistence(timeout: 20), "Discover showed no pick of the week")
        let surprise = app.descendants(matching: .any)["discover.surprise"]
        XCTAssertTrue(surprise.waitForExistence(timeout: 5), "No Surprise me in Discover's bar")
        settle()
        mock("/Mock/Mark?name=film-start")
        surprise.tap()
        XCTAssertTrue(app.staticTexts["surprise.name"].waitForExistence(timeout: 15), "Surprise me drew nothing")
        Thread.sleep(forTimeInterval: 1)
        app.descendants(matching: .any)["surprise.another"].tap()
        let earlier = app.descendants(matching: .any)["surprise.earlier"]
        XCTAssertTrue(earlier.waitForExistence(timeout: 15), "Another one shows no earlier draws")
        Thread.sleep(forTimeInterval: 1)
        earlier.buttons.element(boundBy: 0).tap()
        Thread.sleep(forTimeInterval: 2)
        app.descendants(matching: .any)["surprise.refuse"].tap()
        XCTAssertTrue(app.staticTexts["surprise.name"].waitForExistence(timeout: 15), "Not my kind drew nothing")
        Thread.sleep(forTimeInterval: 1)
        mock("/Mock/Mark?name=film-end")
    }

    /// A friend's party on another Jellyfin, with no account on this iPhone: its link opened in Mira asks the first
    /// name, makes this iPhone the party's guest (the stand-in's /Mira/guest), waits for the host's group, joins it as
    /// soon as the host opens it, then leaves it, back to the sign-in.
    @MainActor
    func testParty() throws {
        let app = launch(language: "en", locale: "en_US")
        XCTAssertTrue(app.textFields["login.address"].waitForExistence(timeout: 10), "No sign-in screen")
        let link = "mira://party/samsam-party-link-0001?server=" + "http://\(Self.server)".addingPercentEncoding(withAllowedCharacters: .alphanumerics)!
        app.open(URL(string: link)!)
        let heading = app.staticTexts["party.heading"]
        XCTAssertTrue(heading.waitForExistence(timeout: 15), "The party's screen did not open")
        XCTAssertTrue(waitForLabel(heading, "Join Sam’s party", timeout: 10), "The host is not named: \(heading.label)")
        let name = app.textFields["party.name"]
        focus(name)
        name.typeText("Léa")
        settle()
        capture("47-party-name")
        app.buttons["party.join"].tap()
        XCTAssertTrue(waitForLabel(heading, "Sam hasn’t started movie night yet", timeout: 15), "Not waiting for the host: \(heading.label)")
        capture("48-party-waiting")
        // The party ends and the host sends another link: the same screen offers to join the new one.
        mock("/Mock/PartyAgain")
        XCTAssertTrue(waitForLabel(heading, "This link’s party is over", timeout: 20), "The party's end is not said: \(heading.label)")
        app.open(URL(string: link.replacingOccurrences(of: "link-0001", with: "link-0002"))!)
        XCTAssertTrue(waitForLabel(heading, "Join Sam’s party", timeout: 15), "The new link is not offered: \(heading.label)")
        let next = app.buttons["party.join"]
        XCTAssertTrue(next.waitForExistence(timeout: 5), "The new link has no Join")
        capture("48b-party-again")
        tapWhenEnabled(next)
        XCTAssertTrue(waitForLabel(heading, "Sam hasn’t started movie night yet", timeout: 15), "Not waiting for the host again: \(heading.label)")
        // The host opens their group: this iPhone joins it within a few seconds.
        mock("/Mock/PartyGroup")
        XCTAssertTrue(waitForSync("GuestJoin", timeout: 20), "The guest never joined the host's group")
        XCTAssertTrue(waitForLabel(heading, "You’re in Sam’s party", timeout: 15), "Not in the group: \(heading.label)")
        XCTAssertTrue(app.descendants(matching: .any)["party.members"].waitForExistence(timeout: 5), "The group's members are not shown")
        settle()
        capture("49-party-in")
        app.buttons["party.leave"].tap()
        XCTAssertTrue(waitForSync("GuestLeave", timeout: 15), "The guest never left the group")
        XCTAssertTrue(waitForSync("GuestLogout", timeout: 15), "The guest's session was not ended")
        XCTAssertTrue(app.textFields["login.address"].waitForExistence(timeout: 10), "Leaving the party did not bring the sign-in back")
    }

    /// A person's page: from a title's cast and crew (its director first, an actor credited twice shown once), their
    /// photo, birth and titles; one of them opens its page; Search finds the person by their name too.
    @MainActor
    func testPerson() throws {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 10), "No card for Tears of Steel")
        tapCard(app, poster)
        XCTAssertTrue(app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 10), "The title page did not open")
        let director = app.buttons["title.person.0"], actor = app.buttons["title.person.1"]
        XCTAssertTrue(director.waitForExistence(timeout: 10), "The title page has no cast and crew")
        for _ in 0..<5 where !actor.isHittable { app.swipeUp() }
        XCTAssertTrue(director.label.hasPrefix("Ian Hubert"), "The director is not first: \(director.label)")
        XCTAssertEqual(actor.label, "Derek de Lint, Thom")
        XCTAssertEqual(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Derek de Lint'")).count, 1, "An actor credited twice shows twice")
        settle()
        capture("55-title-credits")

        actor.tap()
        let name = app.staticTexts["person.name"]
        XCTAssertTrue(name.waitForExistence(timeout: 10), "The person's page did not open")
        XCTAssertEqual(name.label, "Derek de Lint")
        XCTAssertTrue(app.staticTexts["Born July 15, 1950 · The Hague, Netherlands"].waitForExistence(timeout: 10), "No birth under the name")
        let title = app.descendants(matching: .any)["person.titles"].buttons["Tears of Steel, 2012"]
        XCTAssertTrue(title.waitForExistence(timeout: 10), "The person's page does not list their film")
        settle()
        capture("56-person")
        title.tap()
        XCTAssertTrue(app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 10), "A title of the person's page did not open")

        // The tab bar folded by the scrolling: back up, it unfolds.
        for _ in 0..<3 { app.swipeDown() }
        app.buttons["tab.search"].tap()
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 10), "Search has no search field")
        field.tap()
        field.typeText("derek")
        let found = app.descendants(matching: .any)["search.people"].buttons["Derek de Lint"]
        XCTAssertTrue(found.waitForExistence(timeout: 15), "Search did not find Derek de Lint")
        settle()
        capture("57-search-people")
        found.tap()
        XCTAssertTrue(name.waitForExistence(timeout: 10), "The person found by Search did not open their page")
    }

    /// The rows under a title's page, as Windows has them: a film of a saga (its collection, its studio, its bonus video,
    /// more like it; the collection's name opens its page), then a series (more like it). Named so that testTailscale
    /// stays the last test.
    @MainActor
    func testRowsUnderATitle() throws {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 10), "No card for Tears of Steel")
        tapCard(app, poster)
        XCTAssertTrue(app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 10), "The title page did not open")
        let saga = app.descendants(matching: .any)["title.row.collection"]
        XCTAssertTrue(saga.waitForExistence(timeout: 15), "The film's page has no row for its collection")
        for name in ["Sintel, 2010", "Cosmos Laundromat, 2015", "Elephants Dream, 2006"] {
            XCTAssertTrue(saga.buttons[name].exists, "The collection's row has no \(name)")
        }
        XCTAssertFalse(saga.buttons["Tears of Steel, 2012"].exists, "The collection's row shows the film itself")
        let studio = app.descendants(matching: .any)["title.row.studio"]
        XCTAssertTrue(studio.exists && app.staticTexts["More from Blender Studio"].exists, "No « More from Blender Studio »")
        XCTAssertFalse(studio.buttons["Sintel, 2010"].exists, "The studio's row repeats a title of the collection")
        XCTAssertTrue(app.descendants(matching: .any)["title.row.extras"].exists, "The film's bonus video has no row")
        let similar = app.descendants(matching: .any)["title.row.similar"]
        XCTAssertTrue(similar.exists && app.staticTexts["More like this"].exists, "No « More like this »")
        XCTAssertFalse(similar.buttons["Sintel, 2010"].exists, "« More like this » repeats a title of the collection")
        for _ in 0..<4 where !saga.isHittable { app.swipeUp() }
        settle()
        capture("65-title-rows")
        app.swipeUp()
        settle()
        capture("65b-title-rows-end")
        // The collection's name: its page.
        for _ in 0..<4 where !saga.isHittable { app.swipeDown() }
        let heading = saga.buttons["Blender Open Movies"]
        XCTAssertTrue(heading.exists, "The collection's name is not a link")
        heading.tap()
        XCTAssertTrue(app.descendants(matching: .any)["shelf.play"].waitForExistence(timeout: 10), "The collection's name did not open its page")
        app.navigationBars.buttons.firstMatch.tap()
        app.navigationBars.buttons.firstMatch.tap()

        // A series: no collection nor studio, more like it.
        for _ in 0..<4 { app.swipeDown() }
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 10), "No card for Pioneer One")
        tapCard(app, series)
        let like = app.descendants(matching: .any)["title.row.similar"]
        XCTAssertTrue(like.waitForExistence(timeout: 15), "The series' page has no « More like this »")
        XCTAssertFalse(app.descendants(matching: .any)["title.row.collection"].exists, "A series in no collection has a collection row")
        for _ in 0..<6 where !like.isHittable { app.swipeUp() }
        settle()
        capture("65c-title-rows-series")
    }

    /// A series' missing and coming episodes (TheTVDB's virtual episodes, from the stand-in Jellyfin), then a film put in
    /// a collection there already and in a new one, from « … » of its page.
    @MainActor
    func testSeriesCalendarAndCollections() throws {
        let app = launch(language: "en", locale: "en_US")
        signIn(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Home never showed Continue watching")
        dismissSavePassword(app)
        // Home's Collections row, shown on the iPhone too (the stand-in's « Movie nights »), its title opening every
        // collection (« See all », point 16), as on Windows and Mac.
        let collections = app.buttons["home.seeAll.collections"]
        XCTAssertTrue(collections.waitForExistence(timeout: 10), "Home has no Collections row, or its title opens nothing")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Movie nights'")).firstMatch.exists, "Home's Collections row has no Movie nights")
        XCTAssertFalse(app.buttons["home.seeAll.favorites"].exists, "Your favorites offers See all while it shows every favorite")
        collections.tap()
        XCTAssertTrue(app.staticTexts["2 collections"].waitForExistence(timeout: 10), "See all of Collections does not count them")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Blender Open Movies'")).firstMatch.exists, "See all of Collections does not list Blender Open Movies")
        settle()
        capture("59-all-collections")
        app.navigationBars.buttons.firstMatch.tap()
        XCTAssertTrue(collections.waitForExistence(timeout: 10), "Back from every collection did not return to Home")
        let series = app.buttons["Pioneer One, 2010"].firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 10), "No card for Pioneer One")
        tapCard(app, series)
        // TheTVDB's episodes « à leur place » (EpisodeShelf), in the grid of tiles: the missing one a gap tile after the
        // third episode, the coming one a hollow tile after it, nothing above the seasons.
        let missing = app.buttons["series.shelf.missing"]
        for _ in 0..<5 where !(missing.exists && missing.isHittable) { app.swipeUp() }
        XCTAssertTrue(missing.waitForExistence(timeout: 10), "The series page says nothing of its missing episode")
        XCTAssertTrue(missing.label.hasPrefix("E4 · not in your library · aired"), "Not the missing episode: \(missing.label)")
        let coming = app.descendants(matching: .any)["series.shelf.coming"]
        XCTAssertTrue(coming.exists && coming.label.contains("The Sun Never Sets"), "The coming episode is not at its place: \(coming.label)")
        XCTAssertFalse(app.buttons["series.calendar"].exists, "The old card above the episodes is still there")
        // A single missing episode: its name on the tile, nothing to open (the same episode twice otherwise).
        XCTAssertTrue(app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS 'Triangle'")).firstMatch.exists, "The tile does not name the missing episode")
        missing.tap()
        XCTAssertFalse(app.descendants(matching: .any)["series.shelf.entry"].waitForExistence(timeout: 2), "A single missing episode opened into a second tile")
        settle()
        capture("60-series-calendar")
        // An account that shows missing episodes in Jellyfin (the stand-in lists them so unless asked isMissing=false):
        // never rows to play (they play nothing), nor Jellyfin's own season of missing episodes.
        XCTAssertFalse(app.buttons["Season 2"].exists, "Jellyfin's season of missing episodes only is offered")
        let third = app.buttons["episode.play.3"]
        for _ in 0..<5 where !(third.exists && third.isHittable) { app.swipeDown() }
        XCTAssertTrue(third.exists, "The series page lists no third episode")
        XCTAssertFalse(app.buttons["episode.play.4"].exists || app.buttons["episode.play.5"].exists, "A missing episode is listed to play")
        // The season the library has none of: among the seasons, a calm card once chosen.
        let absent = app.buttons["Season 2 · not in library"]
        for _ in 0..<5 where !(absent.exists && absent.isHittable) { app.swipeDown() }
        XCTAssertTrue(absent.waitForExistence(timeout: 5), "The season the library has none of is not among the seasons")
        absent.tap()
        let card = app.descendants(matching: .any)["series.absentSeason"]
        XCTAssertTrue(card.waitForExistence(timeout: 5), "No card for the season the library has none of")
        XCTAssertTrue(app.staticTexts["Season 2 isn’t in your library"].exists, "The card does not say which season")
        XCTAssertFalse(app.buttons["episode.play.1"].exists, "Episodes of another season are listed under the absent one")
        settle()
        capture("60b-series-absent-season")
        app.navigationBars.buttons.firstMatch.tap()

        for _ in 0..<3 { app.swipeDown() }
        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 10), "No card for Tears of Steel")
        tapCard(app, poster)
        let more = app.buttons["title.more"]
        XCTAssertTrue(more.waitForExistence(timeout: 10), "The title page has no « … »")
        more.tap()
        let add = app.buttons.matching(NSPredicate(format: "identifier == 'title.collection' OR label == 'Add to a collection…'")).firstMatch
        XCTAssertTrue(add.waitForExistence(timeout: 5), "« … » has no Add to a collection")
        add.tap()
        let existing = app.buttons["collection.row.Movie nights"]
        XCTAssertTrue(existing.waitForExistence(timeout: 10), "The sheet does not list the collection already there")
        existing.tap()
        let status = app.staticTexts["collection.status"]
        XCTAssertTrue(status.waitForExistence(timeout: 10), "Nothing said once the film was added")
        XCTAssertEqual(status.label, "Added to “Movie nights”.")
        let name = "Shorts \(Int(Date().timeIntervalSince1970))"
        let field = app.textFields["collection.name"]
        focus(field)
        field.typeText(name)
        tapWhenEnabled(app.buttons["collection.create"])
        XCTAssertTrue(app.buttons["collection.row.\(name)"].waitForExistence(timeout: 10), "The new collection is not in the list")
        // A longer list (the stand-in's saga holds Tears of Steel too) can push what is said below the sheet's fold.
        let said = app.staticTexts.matching(NSPredicate(format: "label == %@", "Collection “\(name)” created with “Tears of Steel”.")).firstMatch
        for _ in 0..<3 where !said.waitForExistence(timeout: 2) { app.swipeUp() }
        XCTAssertTrue(said.waitForExistence(timeout: 5), "The new collection is not said")
        // The name of a collection there already is refused before Jellyfin sees it.
        focus(field)
        field.typeText("movie NIGHTS")
        tapWhenEnabled(app.buttons["collection.create"])
        XCTAssertTrue(app.staticTexts.matching(NSPredicate(format: "label == %@", "This name is already taken by the collection “Movie nights”.")).firstMatch.waitForExistence(timeout: 5),
                      "A name taken was not refused")
        settle()
        capture("61-collections")
        // View collection: the page of the one just filled, in the tab the sheet was over.
        let view = app.buttons["collection.view"]
        XCTAssertTrue(view.waitForExistence(timeout: 5), "No View collection once the film was added")
        for _ in 0..<3 where !view.isHittable { app.swipeUp() }
        view.tap()
        XCTAssertTrue(field.waitForNonExistence(timeout: 5), "View collection did not close the sheet")
        XCTAssertTrue(app.descendants(matching: .any)["shelf.play"].waitForExistence(timeout: 10), "View collection did not open its page")
        XCTAssertTrue(app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS 'Tears of Steel'")).firstMatch.waitForExistence(timeout: 10),
                      "The collection's page does not list Tears of Steel")
        settle()
        capture("61b-collection-page")

        // Search finds a collection by its name, and opens its page.
        for _ in 0..<2 where !app.buttons["tab.search"].exists { app.swipeDown() }
        app.buttons["tab.search"].tap()
        let search = app.searchFields.firstMatch
        XCTAssertTrue(search.waitForExistence(timeout: 10), "Search has no search field")
        search.tap()
        search.typeText("Movie nights")
        let found = app.descendants(matching: .any)["search.collections"]
        XCTAssertTrue(found.waitForExistence(timeout: 15), "Search did not find the collection Movie nights")
        let shelf = found.buttons.firstMatch
        XCTAssertTrue(shelf.waitForExistence(timeout: 5), "The collection found has no card")
        shelf.tap()
        XCTAssertTrue(app.descendants(matching: .any)["shelf.play"].waitForExistence(timeout: 10), "The collection found did not open its page")
        settle()
        capture("61c-search-collection")

        // Search finds a studio too, and opens its titles (StudioView).
        app.navigationBars.buttons.firstMatch.tap()
        XCTAssertTrue(search.waitForExistence(timeout: 10), "Back from the collection, no search field")
        search.tap()
        let clear = search.buttons.firstMatch
        if clear.exists { clear.tap() }
        search.typeText("Blender")
        let studios = app.descendants(matching: .any)["search.studios"]
        XCTAssertTrue(studios.waitForExistence(timeout: 15), "Search did not find the studio Blender Studio")
        let studio = studios.buttons.firstMatch
        XCTAssertTrue(studio.waitForExistence(timeout: 5), "The studio found has no button")
        studio.tap()
        let titles = app.descendants(matching: .any)["studio.titles"]
        XCTAssertTrue(titles.waitForExistence(timeout: 10), "The studio found did not open its titles")
        XCTAssertTrue(titles.buttons.matching(NSPredicate(format: "label CONTAINS 'Tears of Steel'")).firstMatch.waitForExistence(timeout: 10),
                      "The studio's page does not list Tears of Steel")
        settle()
        capture("61d-search-studio")

        // Its next page fails: said under the titles with Try again, as Movies (the page stopped there before 2026-12-26).
        app.navigationBars.buttons.firstMatch.tap()
        XCTAssertTrue(studio.waitForExistence(timeout: 10), "Back from the studio, its button is gone")
        mock("/Mock/Pages?size=2")
        studio.tap()
        let retry = app.buttons["studio.more.retry"]
        XCTAssertTrue(retry.waitForExistence(timeout: 15), "A studio's next page that failed says nothing")
        settle()
        capture("61e-studio-next-failed")
        retry.tap()
        XCTAssertTrue(retry.waitForNonExistence(timeout: 10), "Try again did not ask the studio's next page again")
        XCTAssertTrue(waitFor({ titles.buttons.matching(NSPredicate(format: "label MATCHES '.*, [0-9]{4}'")).count > 2 }, timeout: 10), "Try again added no titles")
    }

    /// The README's and the site's captures of the app (gallery.yml, never ios.yml: skipped without MIRA_GALLERY_SERVER):
    /// signed in to a real Jellyfin 12.1 whose library is the README's demonstration one (tools/banner/media.sh, set up
    /// by tools/gallery/setup.mjs), in the language asked for: Home, the films, a film's page, a series' episodes, and a
    /// group made on the film's page. Named iphone-<screen>, the names gallery.yml keeps.
    @MainActor
    func testGallery() throws {
        let environment = ProcessInfo.processInfo.environment
        guard let server = environment["MIRA_GALLERY_SERVER"], !server.isEmpty else { throw XCTSkip("Only for gallery.yml") }
        let french = environment["MIRA_GALLERY_LANGUAGE"] == "fr"
        // No size on the pages: the library's placeholder videos weigh a few megabytes.
        let app = launch(language: french ? "fr" : "en", locale: french ? "fr_FR" : "en_US", extra: ["-mira-no-sizes"])
        let address = app.textFields["login.address"]
        XCTAssertTrue(address.waitForExistence(timeout: 10), "No sign-in screen")
        focus(address)
        address.typeText(server)
        app.buttons["login.continue"].tap()
        // Jellyfin just set up is sometimes slow to answer (« The server was not found » on 2 runs of 5): what the
        // sign-in said in the log, then Continue once more.
        if !app.textFields["login.username"].waitForExistence(timeout: 20) {
            capture("iphone-login-failed")
            if app.buttons["login.continue"].exists { app.buttons["login.continue"].tap() }
            _ = app.textFields["login.username"].waitForExistence(timeout: 40)
        }
        signInAccount(app, user: environment["MIRA_GALLERY_USER"] ?? "", password: environment["MIRA_GALLERY_PASSWORD"] ?? "")
        // Jellyfin just set up still works on its library: Home may take a while (failed in 30 s on a run of 2026-12-05).
        if !app.staticTexts[french ? "Continuer à regarder" : "Continue watching"].waitForExistence(timeout: 90) { capture("iphone-home-failed") }
        XCTAssertTrue(app.staticTexts[french ? "Continuer à regarder" : "Continue watching"].exists, "Home never showed Continue watching")
        dismissSavePassword(app)
        // The posters and backdrops come from the server, at their size in pixels: longer than the stand-in's. The
        // banner's picture waited for (once captured with its blurred placeholder, the README's first picture).
        Thread.sleep(forTimeInterval: 5)
        XCTAssertTrue(waitForSharpBanner(timeout: 60), "Home's banner still shows its blurred placeholder")
        capture("iphone-home")

        openTab(app, "tab.movies")
        // Any film of the library's first ones, whatever the order.
        let films = NSPredicate(format: "label BEGINSWITH 'Coco' OR label BEGINSWITH 'Dune' OR label BEGINSWITH 'Arrival' OR label BEGINSWITH 'Akira' OR label BEGINSWITH '5 Centimeters'")
        XCTAssertTrue(app.buttons.matching(films).firstMatch.waitForExistence(timeout: 30), "Movies shows no grid of films")
        Thread.sleep(forTimeInterval: 5)
        capture("iphone-movies")

        openTab(app, "tab.home")
        // The film resumed on Home (MIRA_GALLERY_FILM, the start of its name), the one Windows and Mac capture too.
        let filmName = environment["MIRA_GALLERY_FILM"].flatMap { $0.isEmpty ? nil : $0 } ?? "Spider-Man: Across the Spider-Verse"
        // Its Continue watching card plays at a touch: its page is in the long press.
        let film = app.buttons.matching(NSPredicate(format: "identifier == 'home.continue' AND label CONTAINS %@", filmName)).firstMatch
        XCTAssertTrue(film.waitForExistence(timeout: 10), "No card for \(filmName) on Home")
        clearSavePassword(app, over: film)
        film.press(forDuration: 1.2)
        let details = app.buttons.matching(NSPredicate(format: "identifier == 'menu.page' OR label IN %@", ["View details", "Voir la fiche"])).firstMatch
        XCTAssertTrue(details.waitForExistence(timeout: 5), "The long press of \(filmName) has no View details")
        details.tap()
        XCTAssertTrue(app.descendants(matching: .any)["title.name"].waitForExistence(timeout: 10), "The film's page did not open")
        Thread.sleep(forTimeInterval: 5)
        capture("iphone-film")
        // Watch together, from « … »: the group on the film's page, as a friend's invitation finds it.
        app.buttons["title.more"].tap()
        let together = app.buttons.matching(NSPredicate(format: "identifier == 'title.together' OR label == %@", french ? "Regarder ensemble" : "Watch together")).firstMatch
        XCTAssertTrue(together.waitForExistence(timeout: 5), "« … » has no Watch together")
        together.tap()
        let create = app.buttons["together.create"]
        XCTAssertTrue(create.waitForExistence(timeout: 5), "Watch together has no Create a group")
        create.tap()
        XCTAssertTrue(app.descendants(matching: .any)["together.group"].waitForExistence(timeout: 15), "Making a group did not show it on the film's page")
        settle()
        capture("iphone-together")
        let leave = app.buttons["together.leave"]
        for _ in 0..<4 where !leave.isHittable { app.swipeUp() }
        if leave.exists { leave.tap() }
        app.navigationBars.buttons.firstMatch.tap()

        // A series from Shows, scrolled to its episodes, the third one started. The bar folded by the film's page
        // unfolds with a spring: a tab touched during it could land on its neighbour (Movies, on the 2026-12-04 runs),
        // so Shows is touched once still, and again until it is the open tab.
        openTab(app, "tab.shows")
        // In Shows' grid: Home's Continue watching names Arcane too.
        let series = app.descendants(matching: .any)["library.grid"].buttons.matching(NSPredicate(format: "label BEGINSWITH 'Arcane'")).firstMatch
        XCTAssertTrue(series.waitForExistence(timeout: 15), "No card for Arcane")
        // Further down the grid than the first screen, or under the tab bar: brought up before it is touched.
        // (Arcane's card was under the bar on the 2026-12-05 runs: its middle touched Shows), so its poster's top is touched.
        settle()
        clearSavePassword(app, over: series)
        for _ in 0..<4 where series.frame.minY > app.frame.maxY - 220 { app.swipeUp(velocity: .slow) }
        settle()
        series.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.15)).tap()
        // Its own page: Home's tab may still hold the film's (another title.name).
        let named = app.descendants(matching: .any).matching(NSPredicate(format: "identifier == 'title.name' AND label CONTAINS 'Arcane'")).firstMatch
        if !named.waitForExistence(timeout: 10) {
            capture("iphone-series-open-failed")
            series.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.15)).tap()
        }
        XCTAssertTrue(named.waitForExistence(timeout: 10), "Arcane's page did not open: \(series.frame) in \(app.frame)")
        let third = app.buttons["episode.play.3"]
        // Slow swipes: since a title page goes on with its collection, studio and similar rows, a fast one could carry
        // the episodes past the screen between two looks; one swipe back down if it did.
        // The page's trail, for a failure: whether it is still there, and its episodes, after each swipe.
        var trail = "opened \(named.exists) seasons \(app.descendants(matching: .any)["series.seasons"].exists)"
        for i in 0..<10 where !(third.exists && third.isHittable) {
            app.swipeUp(velocity: .slow)
            trail += "; up\(i) page \(named.exists) count \(app.descendants(matching: .any)["series.seasonSize"].exists) tiles \(app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH 'episode.play.'")).count)"
        }
        for i in 0..<6 where !(third.exists && third.isHittable) {
            app.swipeDown(velocity: .slow)
            trail += "; down\(i) page \(named.exists) tiles \(app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH 'episode.play.'")).count)"
        }
        if !third.exists {
            XCTFail("Trail of Arcane's page: " + trail)
            // What the page shows instead, in the log (MIRA-PREVIEW) and in the failure: its identifiers and labels.
            capture("iphone-series-failed")
            let shown = app.descendants(matching: .any).allElementsBoundByIndex.prefix(400)
                .map { "\($0.elementType.rawValue):\($0.identifier)=\($0.label.prefix(40))" }
                .filter { !$0.hasSuffix(":=") }
            print("MIRA-SERIES-PAGE " + shown.joined(separator: " | "))
            XCTFail("Arcane's page lists no episodes: " + shown.joined(separator: " | "))
            return
        }
        Thread.sleep(forTimeInterval: 5)
        capture("iphone-series")
    }

    /// « Le foyer » (the stand-in's /Mira/home): an expired home link says so and lets nothing be typed; then, at home,
    /// the address typed finds a server with a home, which asks only its password (a wrong one said), then « Who's
    /// watching? »; Lina's PIN, wrong then right, opens her profile and Home; Settings switches to Sam without a PIN;
    /// The box gives Jellyfin's PC another address on the way: the switch goes on, and so does « Who's watching? » once
    /// the profile's session has ended (the home was still asked at its first address, no profile opened any more).
    /// Mira opened again goes straight to Sam's profile; Settings → Family for an administrator; « Leave this home » tells the home and comes back to the sign-in.
    @MainActor
    func testHome() throws {
        mock("/Mock/Home")
        let app = launch(language: "en", locale: "en_US")
        XCTAssertTrue(app.textFields["login.address"].waitForExistence(timeout: 10), "No sign-in screen")
        // A link of 1970: expired.
        let expired = #"{"v":1,"name":"Alex","id":"b6c2f1a0d4e94c0a9f3e2d1c0b9a8f7e","url":"http://100.88.12.34:8096","key":"tskey-auth-test0123456789","until":1000}"#
        let data = Data(expired.utf8).base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
        app.open(URL(string: "mira://home#" + data)!)
        let said = app.descendants(matching: .any)["family.said"]
        XCTAssertTrue(app.descendants(matching: .any)["family.join"].waitForExistence(timeout: 10), "A home link opened no join card")
        XCTAssertTrue(said.waitForExistence(timeout: 5) && said.label.contains("expired"), "An expired link is not said: \(said.label)")
        XCTAssertFalse(app.buttons["family.continue"].isEnabled, "An expired link can still be joined")
        settle()
        capture("80-home-link-expired")
        app.buttons["family.own"].tap()

        // At home: the address typed, the home found there.
        let address = app.textFields["login.address"]
        XCTAssertTrue(address.waitForExistence(timeout: 10), "« I have my own account » did not bring the sign-in back")
        enter(Self.server, into: address)
        tapWhenEnabled(app.buttons["login.continue"], else: signInShows(app))
        XCTAssertTrue(app.descendants(matching: .any)["family.join"].waitForExistence(timeout: 15), "The server's home was not offered")
        let password = app.secureTextFields["family.password"]
        XCTAssertTrue(password.waitForExistence(timeout: 5), "No home password field")
        focus(password)
        password.typeText("not-the-one")
        app.buttons["family.continue"].tap()
        XCTAssertTrue(said.waitForExistence(timeout: 10), "A wrong home password is not said")
        settle()
        capture("81-home-join")
        focus(password)
        password.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: 12) + "family-home")
        app.buttons["family.continue"].tap()
        let hall = app.staticTexts["family.hall"]
        XCTAssertTrue(hall.waitForExistence(timeout: 15), "Joining did not open « Who's watching? »")
        dismissSavePassword(app, timeout: 4)
        settle()
        capture("82-home-hall")

        // Lina's PIN: wrong, then right.
        app.buttons["family.profile.Lina"].tap()
        let pin = app.textFields["family.pin"]
        XCTAssertTrue(pin.waitForExistence(timeout: 10), "Lina's PIN was not asked")
        app.typeText("1111")
        XCTAssertTrue(said.waitForExistence(timeout: 10) && said.label.contains("4 tries left"), "A wrong PIN is not said: \(said.label)")
        settle()
        capture("83-home-pin")
        app.typeText("2580")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 20), "Lina's profile did not open Home")
        XCTAssertTrue(homeLog().contains { $0["what"] as? String == "open" && $0["profile"] as? String == "Lina" && $0["pin"] as? String == "sent" }, "The PIN never went to the home")

        // Settings: the switch, to Sam (an administrator from here, for Settings → Family below: read when Settings open).
        mock("/Mock/Admin")
        openSettings(app)
        let switching = app.buttons["settings.switch"]
        for _ in 0..<6 where !(switching.exists && switching.isHittable) { app.swipeUp() }
        XCTAssertTrue(switching.waitForExistence(timeout: 5), "Settings offer no Switch profile in a home")
        mock("/Mock/Moved")
        switching.tap()
        let sam = app.buttons["switch.Sam"]
        XCTAssertTrue(sam.waitForExistence(timeout: 10), "The switch sheet does not list Sam")
        settle()
        capture("84-home-switch")
        sam.tap()
        XCTAssertTrue(waitFor({ self.homeLog().contains { $0["what"] as? String == "open" && $0["profile"] as? String == "Sam" } }, timeout: 15), "Sam's profile was never opened")

        // Mira opened again: Sam's profile straight away, no « Who's watching? » (HomeStart, « Tout droit sur le dernier profil »).
        settle()
        app.terminate()
        app.launchArguments.removeAll { $0 == "-mira-reset" }
        app.launch()
        XCTAssertTrue(app.buttons["tab.settings"].waitForExistence(timeout: 20), "Mira opened again did not reach the library")
        XCTAssertFalse(app.staticTexts["family.hall"].exists, "Mira opened again on « Who's watching? », not on the last profile")
        openSettings(app)

        // His session ended, Jellyfin still at its other address: « Who's watching? » opens him again.
        mock("/Mock/Revoke")
        let recap = app.buttons["settings.report"].firstMatch
        XCTAssertTrue(recap.waitForExistence(timeout: 5), "No Your recap in Settings")
        recap.tap()
        XCTAssertTrue(hall.waitForExistence(timeout: 15), "A profile's session ended did not bring « Who's watching? » back")
        app.buttons["family.profile.Sam"].tap()
        if !app.staticTexts["Continue watching"].waitForExistence(timeout: 20) {
            capture("84-home-again-failed")
            XCTFail("Sam's profile did not open from « Who's watching? »: \(said.exists ? said.label : "nothing said"). \(shown(app, ["Alert", "Sheet", "NavigationBar", "StaticText", "Button"])) ### Asked: \(lastAsked())")
            return
        }
        openSettings(app)

        // Settings → Family, as an administrator.
        // In the Server section, further down; pulled down first, which reads the account again.
        let homeRow = app.buttons["settings.home"]
        for _ in 0..<3 where !(homeRow.exists && homeRow.isHittable) {
            for _ in 0..<3 { app.swipeDown() }
            settle()
            for _ in 0..<8 where !(homeRow.exists && homeRow.isHittable) { app.swipeUp(velocity: .slow) }
        }
        XCTAssertTrue(homeRow.exists, "Settings offer no Home to an administrator")
        homeRow.tap()
        // The profiles come after the password and the link: a list only has what is on screen.
        let lina = app.descendants(matching: .any)["home.offer.Lina"]
        XCTAssertTrue(app.descendants(matching: .any)["home.password"].waitForExistence(timeout: 15) || lina.exists, "Settings → Family did not load")
        for _ in 0..<8 where !lina.exists { app.swipeUp(velocity: .slow) }
        XCTAssertTrue(lina.waitForExistence(timeout: 5), "Settings → Family lists no profiles")
        settle()
        capture("85-home-settings")
        app.navigationBars.buttons.firstMatch.tap()

        // Leaving the home: told, then the sign-in.
        for _ in 0..<6 where !(switching.exists && switching.isHittable) { app.swipeUp() }
        switching.tap()
        let leave = app.buttons["switch.leave"]
        XCTAssertTrue(leave.waitForExistence(timeout: 10), "The switch sheet has no Leave this home")
        leave.tap()
        let confirm = app.buttons.matching(identifier: "switch.leave.confirm").firstMatch
        XCTAssertTrue(confirm.waitForExistence(timeout: 5), "Leaving is not asked first")
        confirm.tap()
        XCTAssertTrue(app.textFields["login.address"].waitForExistence(timeout: 20), "Leaving the home did not bring the sign-in back")
        XCTAssertTrue(homeLog().contains { $0["what"] as? String == "leave" }, "The home never heard this iPhone leave")
        settle()
        capture("86-home-left")
    }

    /// The home turned off by its administrator while this iPhone is on « Who's watching? »: a profile touched brings the
    /// usual sign-in, which says why, on the account's step (its server is known); no home password asked for a home that has none.
    @MainActor
    func testHomeTurnedOff() throws {
        mock("/Mock/Home")
        let app = launch(language: "en", locale: "en_US")
        let address = app.textFields["login.address"]
        XCTAssertTrue(address.waitForExistence(timeout: 10), "No sign-in screen")
        enter(Self.server, into: address)
        tapWhenEnabled(app.buttons["login.continue"], else: signInShows(app))
        let password = app.secureTextFields["family.password"]
        XCTAssertTrue(password.waitForExistence(timeout: 15), "The server's home was not offered")
        focus(password)
        password.typeText("family-home")
        app.buttons["family.continue"].tap()
        XCTAssertTrue(app.staticTexts["family.hall"].waitForExistence(timeout: 15), "Joining did not open « Who's watching? »")
        dismissSavePassword(app, timeout: 4)
        mock("/Mock/HomeOff")
        app.buttons["family.profile.Sam"].tap()
        let said = app.descendants(matching: .any)["login.message"]
        XCTAssertTrue(said.waitForExistence(timeout: 15) && said.label.contains("turned off"), "The home turned off is not said. \(shown(app, ["StaticText", "Button", "TextField"]))")
        XCTAssertFalse(app.descendants(matching: .any)["family.join"].exists, "The password of a home that is off is asked")
        XCTAssertTrue(app.textFields["login.username"].exists, "The sign-in no longer has its server: \(signInShows(app))")
        settle()
        capture("87-home-turned-off")
    }

    /// What the stand-in's home was asked (join, open, leave), in order.
    private func homeLog() -> [[String: Any]] {
        guard let data = try? Data(contentsOf: URL(string: "http://\(Self.server)/Mock/HomeLog")!),
              let log = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else { return [] }
        return log
    }


    /// Built-in Tailscale from end to end (ios.yml starts the stand-in Tailscale network, whose « Jellyfin PC » puts the
    /// stand-in Jellyfin on it, and passes its address in MIRA_TS_CONTROL): turned on from the sign-in screen, signed in
    /// once on its page, Jellyfin found on the network, then the account, Home and a title played; every request through
    /// the node and its relay (`-mira-way-builtin`: never straight to the stand-in Jellyfin, though it is on this Mac).
    /// Then the PC switched off and on again, as Settings tells it. Last of the tests (by name): ios.yml reads its node's
    /// log in the app's folder, which the next test's reset would delete.
    @MainActor
    func testTailscale() throws {
        guard let control = ProcessInfo.processInfo.environment["MIRA_TS_CONTROL"], !control.isEmpty else {
            throw XCTSkip("No stand-in Tailscale network (MIRA_TS_CONTROL)")
        }
        let app = launch(language: "en", locale: "en_US", extra: ["-mira-tailscale-control", control, "-mira-way-builtin"])
        let entry = app.buttons["login.tailscale"]
        XCTAssertTrue(entry.waitForExistence(timeout: 10), "The sign-in screen offers no Built-in Tailscale")
        entry.tap()
        let turnOn = app.buttons["tailscale.turnOn"]
        XCTAssertTrue(turnOn.waitForExistence(timeout: 10), "Built-in Tailscale's sheet has no Turn on")
        settle()
        capture("41-tailscale")
        turnOn.tap()
        // Tailscale's page over Mira, the stand-in network's signing this iPhone in as it opens, closed by Mira once the
        // node runs. iOS asks first only for a page that shares Safari's cookies, which Mira's never does.
        let consent = XCUIApplication(bundleIdentifier: "com.apple.springboard").buttons["Continue"]
        if consent.waitForExistence(timeout: 3) { consent.tap() }
        let found = app.buttons["tailscale.server.0"]
        if !found.waitForExistence(timeout: 60) {
            capture("42-tailscale-not-found")
            // Looked for before the PC showed online: looked for again, as a person would.
            let again = app.buttons["Look again"]
            if again.exists { again.tap() }
            XCTAssertTrue(found.waitForExistence(timeout: 30), "Jellyfin was never found on the Tailscale network")
        }
        XCTAssertTrue(app.descendants(matching: .any)["tailscale.connected"].exists, "The sheet does not say Mira is connected to Tailscale")
        settle()
        capture("42-tailscale-found")
        // The server's row can sit under the bottom of the screen, below the outage note: brought up before the tap,
        // which would otherwise land on the screen's edge and open nothing.
        let screen = app.windows.firstMatch.frame
        for _ in 0..<4 where !(found.isHittable && found.frame.maxY < screen.maxY - 40) { app.swipeUp() }
        found.tap()
        signInAccount(app, password: "mira")
        XCTAssertTrue(app.staticTexts["Continue watching"].waitForExistence(timeout: 30), "Home never showed Continue watching through Built-in Tailscale")
        dismissSavePassword(app)
        settle()
        capture("43-tailscale-home")

        // A title played through the relay: Mira's player reads the file from it. Tears of Steel played in testEnglish
        // already: the reports of this play are those after the ones counted now.
        let started = reports("/Start", item: Self.tearsOfSteel), stopped = reports("/Stopped", item: Self.tearsOfSteel)
        let poster = app.buttons["Tears of Steel, 2012"].firstMatch
        XCTAssertTrue(poster.waitForExistence(timeout: 10), "No card for Tears of Steel")
        tapCard(app, poster)
        let play = app.buttons["title.play"]
        XCTAssertTrue(play.waitForExistence(timeout: 15), "The title page did not open")
        play.tap()
        // Paused as soon as it plays: the stand-in's clip lasts 10 s for a title of 12 min, and through the relay the
        // Start report could come late enough that the clip ended first (a cut: « Can't play this title », no Reduce
        // button; main, 2026-11-08). Jellyfin is told Start once the item is ready, paused or not.
        let pause = app.buttons["player.play"]
        let playing = NSPredicate(format: "label == %@", "Pause")
        XCTAssertTrue(XCTWaiter().wait(for: [XCTNSPredicateExpectation(predicate: playing, object: pause)], timeout: 45) == .completed, "The player never played through Built-in Tailscale")
        pause.tap()
        XCTAssertTrue(waitForReport("/Start", item: Self.tearsOfSteel, timeout: 45, after: started), "Jellyfin never heard through Built-in Tailscale that playback started")
        capture("44-tailscale-player")
        closePlayer(app)
        XCTAssertTrue(waitForReport("/Stopped", item: Self.tearsOfSteel, timeout: 20, after: stopped), "Jellyfin never heard through Built-in Tailscale that playback stopped")
        XCTAssertTrue(play.waitForExistence(timeout: 10), "Closing the player did not lead back to the title page")
        app.navigationBars.buttons.firstMatch.tap()

        // Settings: the way taken, the network, the PC; switched off, then on again. Home scrolled to the card folded
        // Mira's tab bar to its Home tab: scrolling back up unfolds it.
        let settings = app.buttons["tab.settings"]
        if !settings.waitForExistence(timeout: 3) { app.swipeDown() }
        XCTAssertTrue(settings.waitForExistence(timeout: 5), "No Settings tab")
        settings.tap()
        let way = app.descendants(matching: .any)["settings.way"]
        for _ in 0..<4 where !(way.exists && way.isHittable) { app.swipeUp() }
        XCTAssertTrue(way.waitForExistence(timeout: 10), "Settings does not say how Mira reaches Jellyfin")
        XCTAssertTrue(way.label.contains("Through Built-in Tailscale"), "The way to Jellyfin: \(way.label)")
        // The PC's row is above the way, past the outage setting and Sign out: scrolled to the way, the list may have
        // left it off screen, where a lazy list doesn't draw it. Back up a little until it is there.
        let online = app.staticTexts["PC with Jellyfin online"]
        for _ in 0..<4 where !online.waitForExistence(timeout: 3) { app.swipeDown(velocity: .slow) }
        XCTAssertTrue(online.waitForExistence(timeout: 15), "Settings does not show the PC with Jellyfin online")
        settle()
        capture("45-tailscale-settings")
        bench(control, "/mira/jellyfin?online=0")
        XCTAssertTrue(app.staticTexts["PC with Jellyfin offline"].waitForExistence(timeout: 45), "Settings never said the PC with Jellyfin is offline")
        settle()
        capture("46-tailscale-pc-off")
        bench(control, "/mira/jellyfin?online=1")
        XCTAssertTrue(app.staticTexts["PC with Jellyfin online"].waitForExistence(timeout: 45), "Settings never said the PC with Jellyfin is back online")
    }
}
