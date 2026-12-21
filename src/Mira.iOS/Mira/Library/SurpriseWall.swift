import CoreGraphics
import Foundation

/// The wall's grid: how many columns and rows, a poster's size, the gap between two.
struct WallGrid: Hashable, Sendable {
    let count: Int, columns: Int, rows: Int
    let width: Double, height: Double, gap: Double

    var across: Double { Double(columns) * width + Double(columns - 1) * gap }
    var down: Double { Double(rows) * height + Double(rows - 1) * gap }

    /// The middle of a seat, from the wall's own middle; a last row with fewer posters is centred.
    func seat(_ seat: Int) -> CGPoint {
        let row = seat / columns
        let inRow = min(columns, count - row * columns)
        return CGPoint(x: (Double(seat % columns) - Double(inRow - 1) / 2) * (width + gap), y: (Double(row) - Double(rows - 1) / 2) * (height + gap))
    }

    /// How far a seat is from the wall's middle, 0 to 1 at its corner.
    func far(_ seat: Int) -> Double {
        let at = self.seat(seat), corner = (across * across + down * down).squareRoot() / 2
        return corner <= 0 ? 0 : min(1, (at.x * at.x + at.y * at.y).squareRoot() / corner)
    }
}

/// Who sits where: the drawn title's seat is empty (nil) until it is known; the losers in the order they go out.
struct WallSeating: Hashable, Sendable {
    var seats: [SurpriseDraw?]
    let drawn: Int
    /// The seat of the title shown before, which closes back to it; nil on a first draw.
    let before: Int?
    let out: [Int]
}

/// « Surprise me »'s draw as a wall of posters, Core's SurpriseWall ported (decision of 2026-12-21, mock-up C « Le mur »;
/// cases checked by MiraTests): every title of the draw is there, once; they go out in waves, then one by one, down to
/// the last, whose picture opens from its place. Times in seconds.
enum SurpriseWall {
    /// Posters on the wall at most; a poster's height over its width; its widest, however few they are.
    static let most = 30
    static let shape = 163.0 / 110, widest = 220.0

    /// The title before closes in `close`, its words gone in `wordsOut`.
    static let close = 0.3, wordsOut = 0.11
    /// A poster comes in `come`, the farthest `spread` after the middle one; goes out in `dim`, down to `dimmed`.
    static let come = 0.22, spread = 0.16, dim = 0.17, dimmed = 0.1
    /// The last poster grows this much over `growth`, is ringed, holds, then its picture opens.
    static let grown = 0.12, growth = 0.3, ringed = 0.14, hold = 0.13, open = 0.42
    /// The words come this long after the picture starts to open, one after another.
    static let wordsAfter = 0.19, wordsApart = 0.04, wordFade = 0.22, wordRise = 0.3
    /// The most the lit wall waits for its posters, and for the drawn title's large picture.
    static let postersWait = 1.2, pictureWait = 4.0

    /// How long the wall stays lit at least, then takes to go out.
    static func lit(again: Bool) -> Double { again ? close : 0.38 }
    static func span(_ count: Int, again: Bool) -> Double { count < 2 ? 0 : again ? 0.62 : 0.82 }

    /// When each poster goes out, from the start of the going out: in waves, then one by one (the drawn one never).
    static func outAt(_ seating: WallSeating, span: Double) -> [Double?] {
        var times = [Double?](repeating: nil, count: seating.seats.count)
        for (k, seat) in seating.out.enumerated() {
            times[seat] = span * (1 - log(Double(seating.out.count - k)) / log(Double(seating.seats.count)))
        }
        return times
    }

    /// The grid that makes `count` posters the largest in the room given, the fullest rows when two are as large.
    static func grid(_ count: Int, across: Double, down: Double, gap: Double = 8) -> WallGrid {
        let count = max(1, count)
        var best: WallGrid?
        for columns in 1...count {
            let rows = (count + columns - 1) / columns
            let wide = (across - Double(columns - 1) * gap) / Double(columns)
            let high = (down - Double(rows - 1) * gap) / Double(rows) / shape
            let width = max(1, min(widest, min(wide, high)))
            if let kept = best {
                let larger = width > kept.width + 0.5
                let fuller = width > kept.width - 0.5 && columns * rows < kept.columns * kept.rows
                guard larger || fuller else { continue }
            }
            best = WallGrid(count: count, columns: columns, rows: rows, width: width, height: width * shape, gap: gap)
        }
        return best ?? WallGrid(count: 1, columns: 1, rows: 1, width: widest, height: widest * shape, gap: gap)
    }

    /// The grid in the room between the filters and the words, and how far under the room's top it starts: a little above
    /// the middle, and low enough for a poster of the first row to grow without going under the filters.
    static func place(_ count: Int, across: Double, down: Double, gap: Double = 8) -> (grid: WallGrid, top: Double) {
        func rise(_ grid: WallGrid) -> Double { grid.height * grown / 2 + 4 }
        var grid = Self.grid(count, across: across, down: down, gap: gap)
        if down - grid.down < rise(grid) { grid = Self.grid(count, across: across, down: down - rise(grid), gap: gap) }
        return (grid, max(rise(grid), (down - grid.down) / 4))
    }

    /// The titles to try, in order. Any length: one, drawn at once. Under 2 hr: a film whose length the page does not know
    /// is tried only until its own page is read, so they follow one another up to the first one known to be short.
    static func candidates<G: RandomNumberGenerator>(_ pool: [SurpriseDraw], _ page: DiscoverPage, _ length: SurpriseLength, recent: [Int], using random: inout G) -> [SurpriseDraw] {
        var tried: [SurpriseDraw] = []
        var aside = Set<Int>()
        let known = Surprise.knownShort(page)
        while tried.count < Surprise.tries {
            guard let next = Surprise.draw(pool.filter { !aside.contains($0.title.key) }, recent: recent, using: &random) else { break }
            tried.append(next)
            aside.insert(next.title.key)
            if length == .any || known.contains(next.title.key) { break }
        }
        return tried
    }

    /// The wall of a draw: `reel`'s titles at random (none of the candidates: the drawn one has its seat, a film too long is
    /// never shown under « Under 2 hr »), the title shown `before`, `most` at most, each once. A title before that is no
    /// longer in the draw (refused, another filter) goes out first.
    static func seating<G: RandomNumberGenerator>(_ reel: [SurpriseDraw], candidates: [SurpriseDraw], before: SurpriseDraw?, using random: inout G) -> WallSeating {
        var apart = Set(candidates.map(\.title.key))
        if let before { apart.insert(before.title.key) }
        let others = reel.filter { apart.insert($0.title.key).inserted }.shuffled(using: &random)
        let ordered = others.filter { $0.title.poster != nil } + others.filter { $0.title.poster == nil }
        var seats: [SurpriseDraw?] = ordered.prefix(most - (before == nil ? 1 : 2)).map { $0 }
        if let before { seats.insert(before, at: Int.random(in: 0...seats.count, using: &random)) }
        let drawn = Int.random(in: 0...seats.count, using: &random)
        seats.insert(nil, at: drawn)
        let from = before.flatMap { shown in seats.firstIndex(where: { $0?.title.key == shown.title.key }) }
        var out = seats.indices.filter { $0 != drawn }.shuffled(using: &random)
        if let from, let before, !reel.contains(where: { $0.title.key == before.title.key }) {
            out.removeAll { $0 == from }
            out.insert(from, at: 0)
        }
        return WallSeating(seats: seats, drawn: drawn, before: from, out: out)
    }
}
