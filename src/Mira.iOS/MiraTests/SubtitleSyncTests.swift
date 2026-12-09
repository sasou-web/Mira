import Foundation
import Testing
@testable import Mira

@Suite("Sous-titres : « Sync automatically »")
struct SubtitleSyncTests {
    private func answer(_ json: String) throws -> SubtitleSyncAnswer {
        try JSON.decoder.decode(SubtitleSyncAnswer.self, from: Data(json.utf8))
    }

    @Test("La réponse de l'extension se lit, décalage et vitesse compris")
    func readsTheExtensionsAnswer() throws {
        let found = try answer(#"{"confident":true,"changes":true,"shift":1.42,"ratio":1.0427,"kind":"audio","confidence":0.8,"reason":null}"#)
        #expect(found.confident && found.changes)
        #expect(found.shift == 1.42 && found.ratio == 1.0427 && found.kind == "audio")
        #expect(SubtitleSync.moves(found))
        let said = SubtitleSync.said(found)
        #expect(said.moved && said.text.contains("1"))
    }

    @Test("Moins d'un dixième de seconde, même vitesse : rien ne bouge ; sans certitude non plus")
    func smallOrUnsureMovesNothing() throws {
        let tiny = try answer(#"{"confident":true,"changes":false,"shift":0.04,"ratio":1,"kind":"track","confidence":0.9}"#)
        #expect(!SubtitleSync.moves(tiny))
        #expect(!SubtitleSync.said(tiny).moved)
        let unsure = try answer(#"{"confident":false,"changes":false,"shift":3,"ratio":1,"reason":"no-speech"}"#)
        #expect(!SubtitleSync.moves(unsure))
        #expect(!SubtitleSync.said(unsure).moved)
        let noLines = try answer(#"{"confident":false,"changes":false,"shift":0,"ratio":1,"reason":"no-lines"}"#)
        #expect(SubtitleSync.said(noLines).text != SubtitleSync.said(unsure).text)
    }

    @Test("Une autre vitesse seule suffit à bouger les lignes")
    func speedAloneMoves() throws {
        let stretched = try answer(#"{"confident":true,"changes":true,"shift":0,"ratio":0.95904,"kind":"track"}"#)
        #expect(SubtitleSync.moves(stretched))
        #expect(SubtitleSync.said(stretched).moved)
        #expect(SubtitleSync.moved(stretched) != SubtitleSync.moved(try answer(#"{"confident":true,"changes":true,"shift":-2,"ratio":1}"#)))
    }

    @Test("Dit depuis le décalage déjà mis avec Delay")
    func saidFromDelay() throws {
        let found = try answer(#"{"confident":true,"changes":true,"shift":-1.2,"ratio":1}"#)
        #expect(SubtitleSync.said(found, delay: 2, speed: 1).moved)
        #expect(SubtitleSync.moved(found, delay: 2, speed: 1) == SubtitleSync.moved(try answer(#"{"confident":true,"changes":true,"shift":-3.2,"ratio":1}"#)))
        #expect(!SubtitleSync.said(found, delay: -1.2, speed: 1).moved)
    }
}
