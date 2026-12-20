import SwiftUI
import UIKit

/// The pictures in memory, by their address: read from any thread (NSCache is), so that a view finds a picture already
/// there while it is drawn, without a frame of its placeholder.
final class ImageMemory: @unchecked Sendable {
    private let cache = NSCache<NSURL, UIImage>()

    init() { cache.totalCostLimit = 160 << 20 }

    func image(_ url: URL) -> UIImage? { cache.object(forKey: url as NSURL) }

    func keep(_ image: UIImage, for url: URL) {
        cache.setObject(image, forKey: url as NSURL, cost: Int(image.size.width * image.size.height * image.scale * image.scale * 4))
    }
}

/// Pictures of Jellyfin, decoded off the main thread at the size they are shown, and kept in memory a while (on disk
/// too, by the URL cache of `JellyfinClient.session`). Each picture is fetched and decoded on its own, several at once:
/// the actor only keeps track of who asks what (it decoded them one after the other before).
actor ImagePipeline {
    static let shared = ImagePipeline()
    static let memory = ImageMemory()
    private var running: [URL: Task<UIImage?, Never>] = [:]
    private var tints: [URL: ArtworkAccent.Tint] = [:]

    /// The picture at `url`, made `pixels` wide (the picture's own width when smaller). `authorization`: Jellyfin's
    /// header, for the few pictures Jellyfin serves only to an account (Discover's, through Mira's extension).
    func image(_ url: URL, pixels: CGFloat, authorization: String? = nil) async -> UIImage? {
        if let image = Self.memory.image(url) { return image }
        if let task = running[url] { return await task.value }
        let task = Task<UIImage?, Never> { await Self.fetch(url, pixels: pixels, authorization: authorization) }
        running[url] = task
        let image = await task.value
        running[url] = nil
        if let image { Self.memory.keep(image, for: url) }
        return image
    }

    /// Fetched on the way taken now (kept by its address as signed in), decoded at its size: off the actor.
    private static func fetch(_ url: URL, pixels: CGFloat, authorization: String?) async -> UIImage? {
        let address = await Way.shared.map(url)
        var request = URLRequest(url: address)
        if let authorization { request.setValue(authorization, forHTTPHeaderField: "Authorization") }
        guard let (data, response) = try? await JellyfinClient.session.data(for: request),
              (response as? HTTPURLResponse)?.statusCode == 200, let image = UIImage(data: data) else { return nil }
        guard image.size.width > pixels else { return await image.byPreparingForDisplay() ?? image }
        let target = CGSize(width: pixels, height: pixels * image.size.height / max(1, image.size.width))
        return await image.byPreparingThumbnail(ofSize: target) ?? image
    }
}

extension ImagePipeline {
    /// The tint of the picture at `url` (ArtworkAccent), read once from the picture as `image` makes it.
    func tint(_ url: URL, pixels: CGFloat) async -> ArtworkAccent.Tint? {
        if let tint = tints[url] { return tint }
        guard let image = await image(url, pixels: pixels) else { return nil }
        let tint = ArtworkAccent.of(image)
        if tints.count > 200 { tints.removeAll() }
        tints[url] = tint
        return tint
    }
}

/// A picture box: the blurred placeholder at once, the picture fading in once loaded (at once when already in
/// memory), or the title's name when Jellyfin has no picture.
struct RemoteImage: View {
    let url: URL?
    var blurHash: String?
    var label: String = ""
    var width: CGFloat
    /// Jellyfin's header, for a picture served only to an account (ImagePipeline).
    var authorization: String?

    @State private var image: UIImage?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.displayScale) private var displayScale

    var body: some View {
        // A picture already in memory is drawn with the view's first frame, never after a frame of its placeholder; the
        // one shown stays until another comes.
        let image = url.flatMap { ImagePipeline.memory.image($0) } ?? self.image
        ZStack {
            Palette.raised
            // The pictures say nothing to VoiceOver: a card says its title, a banner its name and facts (recette I13).
            if let placeholder = blurHash.flatMap(BlurHash.placeholder) {
                Image(uiImage: placeholder).resizable().accessibilityHidden(true)
            } else if url == nil, !label.isEmpty {
                Text(label)
                    .font(MiraFont.subheadline)
                    .foregroundStyle(Palette.muted)
                    .multilineTextAlignment(.center)
                    .padding(10)
            }
            if let image {
                Image(uiImage: image).resizable().scaledToFill().transition(.opacity).accessibilityHidden(true)
            }
        }
        .clipped()
        .task(id: url) {
            guard let url else { self.image = nil; return }
            if let cached = ImagePipeline.memory.image(url) { self.image = cached; return }
            let loaded = await ImagePipeline.shared.image(url, pixels: width * displayScale, authorization: authorization)
            withAnimation(reduceMotion ? nil : .easeOut(duration: 0.24)) { self.image = loaded }
        }
    }
}

/// BlurHash (blurha.sh, the placeholders Jellyfin keeps for each picture), decoded as the reference implementation does.
enum BlurHash {
    @MainActor private static var placeholders: [String: UIImage] = [:]

    /// A small picture of the hash, made once (a row scrolled back shows it again at once).
    @MainActor static func placeholder(_ hash: String) -> UIImage? {
        if let kept = placeholders[hash] { return kept }
        guard let made = Self.image(hash, size: CGSize(width: 24, height: 24)) else { return nil }
        if placeholders.count > 600 { placeholders.removeAll() }
        placeholders[hash] = made
        return made
    }

    static func image(_ hash: String, size: CGSize, punch: Float = 1) -> UIImage? {
        let characters = Array(hash)
        guard characters.count >= 6, let sizeFlag = decode83(characters[0...0]) else { return nil }
        let numY = sizeFlag / 9 + 1, numX = sizeFlag % 9 + 1
        guard characters.count == 4 + 2 * numX * numY, let quantisedMax = decode83(characters[1...1]) else { return nil }
        let maximum = Float(quantisedMax + 1) / 166
        var colours: [(Float, Float, Float)] = []
        for i in 0..<(numX * numY) {
            if i == 0 {
                guard let value = decode83(characters[2..<6]) else { return nil }
                colours.append((linear(value >> 16), linear((value >> 8) & 255), linear(value & 255)))
            } else {
                guard let value = decode83(characters[(4 + i * 2)..<(6 + i * 2)]) else { return nil }
                func ac(_ v: Int) -> Float { signPow((Float(v) - 9) / 9, 2) * maximum * punch }
                colours.append((ac(value / (19 * 19)), ac((value / 19) % 19), ac(value % 19)))
            }
        }
        let width = Int(size.width), height = Int(size.height)
        var pixels = [UInt8](repeating: 255, count: width * height * 4)
        for y in 0..<height {
            for x in 0..<width {
                var (r, g, b): (Float, Float, Float) = (0, 0, 0)
                for j in 0..<numY {
                    for i in 0..<numX {
                        let basis = cos(Float.pi * Float(x) * Float(i) / Float(width)) * cos(Float.pi * Float(y) * Float(j) / Float(height))
                        let colour = colours[i + j * numX]
                        r += colour.0 * basis; g += colour.1 * basis; b += colour.2 * basis
                    }
                }
                let offset = (y * width + x) * 4
                pixels[offset] = sRGB(r); pixels[offset + 1] = sRGB(g); pixels[offset + 2] = sRGB(b)
            }
        }
        guard let provider = CGDataProvider(data: Data(pixels) as CFData),
              let cgImage = CGImage(width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: width * 4,
                                    space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.noneSkipLast.rawValue),
                                    provider: provider, decode: nil, shouldInterpolate: true, intent: .defaultIntent) else { return nil }
        return UIImage(cgImage: cgImage)
    }

    private static let alphabet = Array("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz#$%*+,-.:;=?@[]^_{|}~")

    static func decode83(_ part: ArraySlice<Character>) -> Int? {
        var value = 0
        for character in part {
            guard let digit = alphabet.firstIndex(of: character) else { return nil }
            value = value * 83 + digit
        }
        return value
    }

    private static func linear(_ value: Int) -> Float {
        let v = Float(value) / 255
        return v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4)
    }

    private static func sRGB(_ value: Float) -> UInt8 {
        let v = max(0, min(1, value))
        return v <= 0.0031308 ? UInt8(v * 12.92 * 255 + 0.5) : UInt8((1.055 * pow(v, 1 / 2.4) - 0.055) * 255 + 0.5)
    }

    private static func signPow(_ value: Float, _ exponent: Float) -> Float { copysign(pow(abs(value), exponent), value) }
}
