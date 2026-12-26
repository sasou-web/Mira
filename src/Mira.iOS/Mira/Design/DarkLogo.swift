import Foundation

/// A title's logo nearly black (Swing Girls, Les Bronzés, Dr. Strangelove) vanished on the black under the banner's and
/// the page's words: its dark parts are lightened, their colour kept, the rest as drawn. FilmFront.DarkLogo and LiftDark
/// of Core, with their values (ogsas, 2026-12-10: « C · Sombre éclairci, couleur gardée »); pixels in RGBA, premultiplied.
enum DarkLogo {
    /// A pixel darker than this (relative luminance, under 2:1 over black) nearly vanishes.
    static let darkPixel = 0.05
    /// The share of nearly black pixels, among the opaque ones, from which a logo is lightened.
    static let share = 0.35
    /// The OKLab lightness a nearly black pixel with a colour is lifted to; one without a colour, to an off-white.
    static let liftedLight = 0.66
    static let liftedGrey = 0.9

    /// Whether a logo is lightened: enough of its opaque pixels (alpha at least half) are nearly black.
    static func isDark(_ pixels: [UInt8]) -> Bool { darkShare(pixels) >= share }

    static func darkShare(_ pixels: [UInt8]) -> Double {
        var opaque = 0, dark = 0
        for i in stride(from: 0, to: pixels.count - 3, by: 4) where pixels[i + 3] >= 128 {
            let k = 1 / Double(pixels[i + 3])
            opaque += 1
            if luminance(min(1, Double(pixels[i]) * k), min(1, Double(pixels[i + 1]) * k), min(1, Double(pixels[i + 2]) * k)) < darkPixel { dark += 1 }
        }
        return opaque == 0 ? 0 : Double(dark) / Double(opaque)
    }

    /// The nearly black pixels lightened in OKLab, their hue, chroma and alpha kept; every other pixel as drawn.
    static func lift(_ pixels: inout [UInt8]) {
        for i in stride(from: 0, to: pixels.count - 3, by: 4) where pixels[i + 3] > 0 {
            let alpha = Double(pixels[i + 3]), k = 1 / alpha
            let r = min(1, Double(pixels[i]) * k), g = min(1, Double(pixels[i + 1]) * k), b = min(1, Double(pixels[i + 2]) * k)
            guard luminance(r, g, b) < darkPixel else { continue }
            let from = okLab(linear(r), linear(g), linear(b))
            let grey = min(1, max(0, (0.06 - (from.a * from.a + from.b * from.b).squareRoot()) / 0.04))
            let to = rgb(max(from.light, liftedLight + (liftedGrey - liftedLight) * grey), from.a, from.b)
            pixels[i] = UInt8((gamma(to.r) * alpha).rounded())
            pixels[i + 1] = UInt8((gamma(to.g) * alpha).rounded())
            pixels[i + 2] = UInt8((gamma(to.b) * alpha).rounded())
        }
    }

    private static func okLab(_ r: Double, _ g: Double, _ b: Double) -> (light: Double, a: Double, b: Double) {
        let l = cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
        let m = cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
        let s = cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s)
    }

    private static func rgb(_ light: Double, _ a: Double, _ b: Double) -> (r: Double, g: Double, b: Double) {
        func cube(_ x: Double) -> Double { x * x * x }
        let l = cube(light + 0.3963377774 * a + 0.2158037573 * b)
        let m = cube(light - 0.1055613458 * a - 0.0638541728 * b)
        let s = cube(light - 0.0894841775 * a - 1.2914855480 * b)
        return (4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
                -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s)
    }

    private static func gamma(_ value: Double) -> Double {
        let c = min(1, max(0, value))
        return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1 / 2.4) - 0.055
    }

    private static func luminance(_ r: Double, _ g: Double, _ b: Double) -> Double { 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b) }
    private static func linear(_ c: Double) -> Double { c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4) }
}
