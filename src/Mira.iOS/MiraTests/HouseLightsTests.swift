import Foundation
import Testing
import UIKit
@testable import Mira

/// A playback opening on the title's picture: Artwork.waiting as Core's HouseLightsTests, and what is over the video.
@Suite("La salle s'éteint")
@MainActor
struct HouseLightsTests {
    private let address = URL(string: "http://nas:8096/Items/f/Images/Backdrop/0")!

    @Test("L'image qui attend la vidéo : jamais celle de l'épisode à venir")
    func waiting() {
        var film = Item(id: "f", type: "Movie")
        #expect(Artwork.waiting(film) == nil)
        film.backdropImageTags = ["b"]
        #expect(Artwork.waiting(film) == Artwork(itemId: "f", type: "Backdrop", tag: "b"))
        var episode = Item(id: "e", type: "Episode")
        episode.backdropImageTags = ["own"]
        episode.imageTags = ["Primary": "still"]
        #expect(Artwork.waiting(episode) == nil)
        episode.parentBackdropItemId = "s"
        episode.parentBackdropImageTags = ["series"]
        #expect(Artwork.waiting(episode) == Artwork(itemId: "s", type: "Backdrop", tag: "series"))
    }

    @Test("L'image baissée pendant l'attente, puis plus rien sur la vidéo")
    func downThenUp() async throws {
        let lights = HouseLights()
        #expect(lights.lower(address, over: false, still: false) { _ in UIImage() })
        #expect(lights.black == 1 && !lights.lit && lights.waiting && !lights.attached)
        try await until { lights.lit }
        #expect(lights.image != nil && lights.black == 1)
        lights.attach()
        lights.raise()
        #expect(!lights.lit && lights.black == 1, "The video shows through the picture")
        try await until { lights.black == 0 }
        #expect(lights.image == nil && !lights.waiting)
    }

    @Test("Vidéo prête avant l'image, autre titre demandé, « Réduire les animations »")
    func outOfOrder() async throws {
        let lights = HouseLights()
        lights.lower(address, over: false, still: false) { _ in
            try? await Task.sleep(for: .milliseconds(150))
            return UIImage()
        }
        lights.raise()
        try await until { lights.black == 0 }
        try await Task.sleep(for: .milliseconds(250))
        #expect(lights.image == nil && !lights.lit, "A late picture came over the video")

        lights.lower(address, over: false, still: false) { _ in UIImage() }
        try await until { lights.lit }
        lights.raise()
        lights.lower(address, over: true, still: false) { _ in UIImage() }
        #expect(lights.black == 1 && !lights.lit && lights.waiting)
        try await until { lights.lit }
        #expect(lights.black == 1, "The title before raised the lights of the next one")

        #expect(!lights.lower(address, over: true, still: true) { _ in UIImage() })
        #expect(lights.black == 0 && !lights.lit && !lights.waiting && lights.image == nil)
        #expect(!lights.lower(nil, over: false, still: false) { _ in UIImage() })
        #expect(lights.black == 0)
    }

    private func until(_ condition: () -> Bool) async throws {
        for _ in 0..<200 where !condition() { try await Task.sleep(for: .milliseconds(20)) }
        #expect(condition())
    }
}
