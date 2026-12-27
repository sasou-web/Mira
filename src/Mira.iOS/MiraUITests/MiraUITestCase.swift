import Synchronization
import XCTest

/// What the UI tests share (MiraUITests, RecetteTests): the stand-in Jellyfin of tools/ios/mock-jellyfin.mjs that ios.yml
/// starts, launching Mira, signing in, the player's controls, the stand-in's reports, and the captures ios.yml takes out
/// of the results. No test of its own.
class MiraUITestCase: XCTestCase {
    static let server = "127.0.0.1:18097"

    override func setUp() {
        continueAfterFailure = false
    }

    /// The stand-in Jellyfin answering again as usual after each test: one stopped by a failure may leave it slow or
    /// away for the next. Nothing said when it isn't there (gallery.yml's real Jellyfin).
    override func tearDown() {
        var request = URLRequest(url: URL(string: "http://\(Self.server)/Mock/Up")!, timeoutInterval: 3)
        request.httpMethod = "POST"
        let done = DispatchSemaphore(value: 0)
        URLSession.shared.dataTask(with: request) { _, _, _ in done.signal() }.resume()
        _ = done.wait(timeout: .now() + 4)
    }

    func waitFor(_ condition: () -> Bool, timeout: TimeInterval) -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        while Date() < deadline {
            if condition() { return true }
            Thread.sleep(forTimeInterval: 0.5)
        }
        return false
    }

    /// Reduces Mira's player to the bar over the tabs, then closes it there.
    @MainActor
    func closePlayer(_ app: XCUIApplication) {
        // Paused first: the clip of the stand-in Jellyfin lasts 10 s for a title of 12 min, and a title that ends before
        // 90 % is a cut, which closes the player with « Can't play this title ».
        pause(app)
        let minimize = app.buttons["player.minimize"]
        XCTAssertTrue(reveal(minimize, app), "The player shows no Reduce button")
        minimize.tap()
        XCUIDevice.shared.orientation = .portrait
        settle()
        let bar = app.descendants(matching: .any)["mini"]
        XCTAssertTrue(bar.waitForExistence(timeout: 10), "Reducing the player showed no bar over the tabs")
        let close = app.buttons["mini.close"]
        for _ in 0..<2 where !close.waitForExistence(timeout: 3) { app.swipeDown() }
        XCTAssertTrue(close.waitForExistence(timeout: 5), "The reduced player has no close button")
        close.tap()
    }

    /// The controls hide while the title plays: a tap on the picture brings them back, `element` with them.
    @MainActor
    func reveal(_ element: XCUIElement, _ app: XCUIApplication) -> Bool {
        for _ in 0..<3 {
            if element.waitForExistence(timeout: 1.5) { return true }
            tapPicture(app)
        }
        return element.waitForExistence(timeout: 2)
    }

    /// The player paused, its controls up. One look at the button gives what it says and where it is, and the touch goes
    /// there: a film that waits for its picture puts its wheel in the button's place, and on a slow Mac that came between
    /// finding the button and `play.tap()`, which ended the test (testArriving, 2026-12-27).
    @MainActor @discardableResult
    func pause(_ app: XCUIApplication, timeout: TimeInterval = 10) -> Bool {
        let play = app.buttons["player.play"], end = Date().addingTimeInterval(timeout)
        repeat {
            guard reveal(play, app), let seen = try? play.snapshot(), seen.frame.midX.isFinite, !seen.frame.isEmpty else { continue }
            if seen.label != "Pause" { return true }
            app.coordinate(withNormalizedOffset: .zero).withOffset(CGVector(dx: seen.frame.midX, dy: seen.frame.midY)).tap()
            if waitForLabel(play, "Play", timeout: 5) { return true }
        } while Date() < end
        return false
    }

    /// The player plays: its button says « Pause ». Asked again with the controls back when they went away in between, as
    /// they do on a slow Mac (`play.label` then ends the test on « No matches found », not on what was expected).
    @MainActor
    func plays(_ app: XCUIApplication, timeout: TimeInterval = 20) -> Bool {
        let play = app.buttons["player.play"], end = Date().addingTimeInterval(timeout)
        repeat {
            if reveal(play, app), waitForLabel(play, "Pause", timeout: 2) { return true }
        } while Date() < end
        return false
    }

    /// Where the player's timeline is, in seconds (its value, « 1:23 »).
    @MainActor
    func seconds(_ app: XCUIApplication) -> Double? {
        let timeline = app.descendants(matching: .any)["player.timeline"]
        guard timeline.exists, let value = timeline.value as? String else { return nil }
        let parts = value.split(separator: ":").compactMap { Double($0) }
        guard parts.count >= 2 else { return nil }
        return parts.reduce(0) { $0 * 60 + $1 }
    }

    /// A tap in the middle of the picture, with the controls hidden: they come back.
    @MainActor
    func tapPicture(_ app: XCUIApplication) {
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5)).tap()
    }

    /// Mira opened (closed first if it runs), from nothing (`reset`: no account, nothing kept) or as it was left.
    @MainActor
    func launch(language: String, locale: String, extra: [String] = [], reset: Bool = true) -> XCUIApplication {
        let app = XCUIApplication()
        // The player's controls stay up: they hide 4 s after a touch, less than XCTest may take between finding a
        // button and tapping it while a video plays.
        app.launchArguments = (reset ? ["-mira-reset"] : []) + ["-mira-controls-stay", "-AppleLanguages", "(\(language))", "-AppleLocale", locale] + extra
        app.launch()
        return app
    }

    @MainActor
    func signIn(_ app: XCUIApplication, password: String) {
        let address = app.textFields["login.address"]
        XCTAssertTrue(address.waitForExistence(timeout: 10))
        enter(Self.server, into: address)
        tapWhenEnabled(app.buttons["login.continue"], else: signInShows(app))
        signInAccount(app, password: password)
    }

    /// The account's form, once the server is found.
    @MainActor
    func signInAccount(_ app: XCUIApplication, user: String = "ogsas", password: String) {
        let username = app.textFields["login.username"]
        XCTAssertTrue(username.waitForExistence(timeout: 15), "The server was not found: \(signInShows(app))")
        focus(username)
        // Return goes on to the password, as a person would.
        username.typeText(user + "\n")
        let field = app.secureTextFields["login.password"]
        focus(field)
        field.typeText(password)
        tapWhenEnabled(app.buttons["login.signin"])
    }

    /// What the sign-in shows, for the message of a test it stopped: the address as typed, Continue, every text.
    @MainActor
    func signInShows(_ app: XCUIApplication) -> String {
        let address = app.textFields["login.address"], next = app.buttons["login.continue"]
        let texts = app.staticTexts.allElementsBoundByIndex.prefix(12).map(\.label).joined(separator: " | ")
        return "address « \(address.exists ? address.value as? String ?? "" : "no field") », "
            + "Continue \(next.exists ? (next.isEnabled ? "enabled" : "disabled") : "gone"), texts: \(texts)"
    }

    /// Gives a field the keyboard: a tap can land while the form still scrolls clear of the keyboard and miss.
    @MainActor
    func focus(_ field: XCUIElement) {
        let focused = NSPredicate(format: "hasKeyboardFocus == true")
        for _ in 0..<3 {
            if focused.evaluate(with: field) { return }
            field.tap()
            if XCTWaiter().wait(for: [XCTNSPredicateExpectation(predicate: focused, object: field)], timeout: 2) == .completed { return }
        }
        XCTFail("\(field.identifier) never got the keyboard")
    }

    /// Types a text in an empty field, again if none of it arrived: the first keys of a new simulator can be lost, its
    /// keyboard still coming up (docs/PIEGES.md, « iPhone »). A text cut short is left as it is, for the test to fail on.
    @MainActor
    func enter(_ text: String, into field: XCUIElement) {
        // An empty field gives its placeholder as its value.
        let typed = { () -> Int in
            guard let value = field.value as? String, value != field.placeholderValue else { return 0 }
            return value.count
        }
        for turn in 0..<3 {
            focus(field)
            field.typeText(text)
            if waitFor({ typed() > 0 }, timeout: 8) {
                guard turn > 0 else { return }
                // Late, not lost: the keys of the turn before may come too, and the address was there twice (2026-12-27).
                settle()
                let there = typed()
                guard there > text.count else { return }
                field.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: there) + text)
                return
            }
            print("MIRA-RECETTE typed again: nothing reached \(field.identifier)")
        }
    }

    /// A button that SwiftUI enables from what was just typed: on a slow runner, the typed text reaches the view's state
    /// after XCTest's next tap, which then lands on a button still disabled and does nothing (« Create » of a collection).
    @MainActor
    func tapWhenEnabled(_ button: XCUIElement, timeout: TimeInterval = 10, else shown: @autoclosure () -> String = "") {
        if button.exists, button.isEnabled { return button.tap() }
        let enabled = NSPredicate(format: "exists == true AND isEnabled == true")
        XCTAssertEqual(XCTWaiter().wait(for: [XCTNSPredicateExpectation(predicate: enabled, object: button)], timeout: timeout), .completed,
                       "\(button.identifier) never became enabled \(shown())")
        button.tap()
    }

    /// iOS offers to save the password after a sign-in, over Home, from 2 to more than 6 seconds later on a busy
    /// runner: waited for long enough that no later tap lands on it, then until it has left, for a tap while it leaves
    /// never reaches Mira (the Settings tab, touched less than a second after « Not Now », never opened them).
    @MainActor
    func dismissSavePassword(_ app: XCUIApplication, timeout: TimeInterval = 20) {
        let button = app.buttons.matching(NSPredicate(format: "label IN %@", ["Not Now", "Pas maintenant"])).firstMatch
        guard button.waitForExistence(timeout: timeout) else { return }
        button.tap()
        XCTAssertTrue(button.waitForNonExistence(timeout: 10), "« Save Password? » stayed over Mira")
    }

    /// testGallery's tabs: touched once the bar is still (folded by a page, it unfolds with a spring, and a tab touched
    /// during it landed on its neighbour), and again until the tab is the open one.
    @MainActor
    func openTab(_ app: XCUIApplication, _ id: String) {
        let tab = app.buttons[id]
        // A page may have folded the bar: the tab is missing then, and asking whether it is selected fails the test.
        for _ in 0..<3 where !(tab.exists && tab.isSelected) {
            for _ in 0..<2 where !(tab.exists && tab.isHittable) { app.swipeDown() }
            settle()
            if tab.exists { tab.tap() }
            _ = waitFor({ tab.exists && tab.isSelected }, timeout: 3)
        }
        XCTAssertTrue(tab.exists && tab.isSelected, "\(id) did not open")
    }

    /// A card's touch, once « Save Password? » is out of its way: iOS may show it more than 20 s after Home.
    @MainActor
    func tapCard(_ app: XCUIApplication, _ card: XCUIElement) {
        clearSavePassword(app, over: card)
        card.tap()
    }

    /// « Save Password? » out of this element's way: in Mira, or shown by iOS outside Mira on some runs (Springboard's
    /// « Not Now » then: every run on the iOS 26.5 simulator of 2026-12-03, over Continue watching).
    @MainActor
    func clearSavePassword(_ app: XCUIApplication, over element: XCUIElement) {
        if !element.isHittable { dismissSavePassword(app, timeout: 5) }
        if !element.isHittable {
            let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
            let notNow = springboard.buttons.matching(NSPredicate(format: "label IN %@", ["Not Now", "Pas maintenant"])).firstMatch
            if notNow.waitForExistence(timeout: 5) { notNow.tap() }
            _ = waitFor({ element.isHittable }, timeout: 10)
        }
    }

    static let tearsOfSteel = "b2e1d4c3f6a75b8e9d0c1f2e3a4b5c6d"
    static let sintel = "a1f0c3d2e5b64a7f8c9d0e1f2a3b4c5d"

    /// Waits for the stand-in Jellyfin to have received this report of the player (/Start, /Progress, /Stopped) about
    /// this title, more than `after` of them (the stand-in keeps them from one test to the next: each test plays its own
    /// title, or counts those of the tests before).
    func waitForReport(_ kind: String, item: String, timeout: TimeInterval, after: Int = 0) -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        while Date() < deadline {
            if reports(kind, item: item) > after { return true }
            Thread.sleep(forTimeInterval: 0.5)
        }
        return false
    }

    /// What the stand-in Jellyfin was asked to play (PlaybackInfo), in order: the title, the file named, the tracks.
    func playbackAsks() -> [[String: Any]] {
        guard let data = try? Data(contentsOf: URL(string: "http://\(Self.server)/Mock/PlaybackInfo")!),
              let asks = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else { return [] }
        return asks
    }

    /// How many reports of this kind about this title the stand-in Jellyfin has received.
    func reports(_ kind: String, item: String) -> Int {
        guard let data = try? Data(contentsOf: URL(string: "http://\(Self.server)/Mock/Reports")!),
              let reports = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else { return 0 }
        return reports.count { $0["kind"] as? String == kind && $0["item"] as? String == item }
    }

    /// Tells the stand-in Tailscale network something (POST /mira/…: the Jellyfin PC off or on), and checks it was done.
    func bench(_ control: String, _ command: String) {
        var request = URLRequest(url: URL(string: control + command)!)
        request.httpMethod = "POST"
        let answer = Answer()
        let done = DispatchSemaphore(value: 0)
        URLSession.shared.dataTask(with: request) { _, response, _ in
            answer.status.withLock { $0 = (response as? HTTPURLResponse)?.statusCode ?? 0 }
            done.signal()
        }.resume()
        _ = done.wait(timeout: .now() + 10)
        XCTAssertEqual(answer.status.withLock { $0 }, 204, "The stand-in Tailscale network did not take \(command)")
    }

    /// Waits for an element to say this.
    @MainActor
    func waitForLabel(_ element: XCUIElement, _ label: String, timeout: TimeInterval) -> Bool {
        let said = XCTNSPredicateExpectation(predicate: NSPredicate(format: "label == %@", label), object: element)
        return XCTWaiter().wait(for: [said], timeout: timeout) == .completed
    }

    /// Tells the stand-in Jellyfin something (POST /Mock/…: the host opens their group), and checks it was done.
    func mock(_ path: String) {
        bench("http://\(Self.server)", path)
    }

    /// Waits for the stand-in Jellyfin to have received this request of « Watch together » (SyncPlay/<what>).
    func waitForSync(_ what: String, timeout: TimeInterval) -> Bool {
        waitFor({ !syncs(what).isEmpty }, timeout: timeout)
    }

    /// What the stand-in Jellyfin was asked for the group under this name, in order, by every test so far.
    func syncs(_ what: String) -> [[String: Any]] {
        guard let data = try? Data(contentsOf: URL(string: "http://\(Self.server)/Mock/SyncPlay")!),
              let answer = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let requests = answer["requests"] as? [[String: Any]] else { return [] }
        return requests.filter { $0["what"] as? String == what }.map { $0["body"] as? [String: Any] ?? [:] }
    }

    /// Pictures fade in from the server: a moment before a capture.
    /// Settings is a long list, drawn as it scrolls: Sign out, at the bottom, exists only once scrolled to.
    @MainActor
    func signOutButton(_ app: XCUIApplication) -> XCUIElement {
        let button = app.buttons["settings.signout"]
        for _ in 0..<8 where !(button.exists && button.isHittable) { app.swipeUp() }
        return button
    }

    func settle() { Thread.sleep(forTimeInterval: 2.5) }

    /// Waits for the picture at the top of Home's banner to be the picture itself: its blurred placeholder (a BlurHash
    /// of 24 × 24 drawn over the whole width) has almost no difference from one pixel to the next, a backdrop has
    /// plenty. Measured under the status bar, above the title's logo, where the banner's fade is clear.
    @MainActor
    func waitForSharpBanner(timeout: TimeInterval) -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        var detail = 0.0
        while Date() < deadline {
            if let picture = XCUIScreen.main.screenshot().image.cgImage {
                detail = Self.detail(picture, from: 0.08, to: 0.3)
                if detail > 2 { return true }
            }
            Thread.sleep(forTimeInterval: 1)
        }
        print("Banner's detail: \(detail)")
        return false
    }

    /// The mean difference of brightness between neighbouring pixels (0 to 255) of a band of `picture`, given in
    /// fractions of its height, drawn at half its size.
    static func detail(_ picture: CGImage, from top: Double, to bottom: Double) -> Double {
        let width = picture.width / 2, height = picture.height / 2
        var pixels = [UInt8](repeating: 0, count: width * height)
        let drawn = pixels.withUnsafeMutableBytes { buffer -> Bool in
            guard let context = CGContext(data: buffer.baseAddress, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width,
                                          space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return false }
            context.interpolationQuality = .medium
            context.draw(picture, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        guard drawn, width > 1 else { return 0 }
        // Rows from the top of the picture (the context's memory starts at its top row).
        let first = Int(Double(height) * top), last = Int(Double(height) * bottom)
        var total = 0, count = 0
        for y in first..<max(first, last) {
            let row = y * width
            for x in 1..<width {
                total += abs(Int(pixels[row + x]) - Int(pixels[row + x - 1]))
                count += 1
            }
        }
        return count == 0 ? 0 : Double(total) / Double(count)
    }

    /// Settings from the tab bar, in English; when they don't open, a capture (70-settings-missed) and what holds the
    /// screen (Mira's alerts, sheets, bars and buttons, SpringBoard's alerts) say why.
    @MainActor
    func openSettings(_ app: XCUIApplication) {
        let settings = app.buttons["tab.settings"]
        XCTAssertTrue(settings.waitForExistence(timeout: 5), "No Settings tab")
        // Mira just opened again: its opening covers the tabs until Home is drawn, longer when Jellyfin's address has
        // changed, and takes the touch (testHome's first try, lost 3 times in 30 until 2026-12-27).
        XCTAssertTrue(app.descendants(matching: .any)["opening"].waitForNonExistence(timeout: 20), "Mira's opening never left")
        settings.tap()
        guard !app.navigationBars["Settings"].waitForExistence(timeout: 10) else { return }
        capture("70-settings-missed")
        XCTFail("Settings did not open. \(shown(app))")
    }

    /// What is on screen, for a failure: Mira's elements of these kinds, then what iOS shows over it.
    @MainActor
    func shown(_ app: XCUIApplication, _ kinds: [String] = ["Alert", "Sheet", "NavigationBar", "Button", "Keyboard"]) -> String {
        let lines = { (tree: String, kinds: [String]) in
            tree.split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }
                .filter { line in kinds.contains { line.hasPrefix($0) } }
                .prefix(80).joined(separator: " | ")
        }
        let mira = lines(app.debugDescription, kinds)
        let springboard = lines(XCUIApplication(bundleIdentifier: "com.apple.springboard").debugDescription, ["Alert", "Sheet", "Button"])
        return "Mira: \(mira) ### SpringBoard: \(springboard)"
    }

    /// The last requests the stand-in Jellyfin received, for a failure.
    func lastAsked() -> String {
        guard let data = try? Data(contentsOf: URL(string: "http://\(Self.server)/Mock/Asked")!),
              let asked = try? JSONSerialization.jsonObject(with: data) as? [String] else { return "" }
        return asked.joined(separator: " | ")
    }

    @MainActor
    func capture(_ name: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}

/// What a request answered, written from URLSession's queue.
private final class Answer: Sendable {
    let status = Mutex(0)
}
