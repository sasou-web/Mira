<p align="center">
  <img src="screenshots/readme/header-fr.jpg" alt="Mira : plus qu’un client Jellyfin. Des apps gratuites pour Windows, Mac et iPhone." />
</p>

<p align="center">
  <a href="https://github.com/sasou-web/Mira/releases/latest"><img src="https://img.shields.io/github/v/release/sasou-web/Mira?style=flat-square&label=pr%C3%A9version&color=e8e8ed" alt="Dernière version (préversion)" /></a>
  <a href="../LICENSE"><img src="https://img.shields.io/badge/licence-MIT-e8e8ed?style=flat-square" alt="Licence MIT" /></a>
  <a href="https://github.com/sasou-web/Mira/actions/workflows/ci.yml"><img src="https://github.com/sasou-web/Mira/actions/workflows/ci.yml/badge.svg" alt="Compilation et tests" /></a>
  <a href="https://discord.miracinema.app"><img src="https://img.shields.io/badge/discord-rejoindre-5865F2?style=flat-square&logo=discord&logoColor=white" alt="Rejoindre le Discord de Mira" /></a>
</p>

<p align="center">
  <a href="https://github.com/sasou-web/Mira/releases/latest"><strong>Télécharger pour Windows</strong></a> ·
  <a href="INSTALLATION-MAC.md">Mac</a> ·
  <a href="INSTALLATION-IOS.md">iPhone</a> ·
  <a href="https://miracinema.app/fr/">Site</a> ·
  <a href="https://discord.miracinema.app">Discord</a> ·
  <a href="../README.md">English</a>
</p>

Mira lit les films et les séries de ton serveur [Jellyfin](https://jellyfin.org) sur Windows, Mac et iPhone, et s’occupe du reste : elle installe Jellyfin sur ton PC, trouve les sous-titres qui manquent, te suit loin de chez toi et fait venir tes amis avec un lien. Gratuite, sans compte Mira ni abonnement.

![L’accueil de Mira pour Windows : le titre du moment, « Continuer à regarder » et les films ajoutés récemment](screenshots/readme/windows-home.jpg)

## Pourquoi Mira ?

[Jellyfin](https://jellyfin.org) range tes films et tes séries sur ton PC et te les sert partout. Mira est la façon agréable de les regarder.

- **Tout est beau dès l’ouverture.** Affiches, grands visuels, résumés, distribution, collections : ta bibliothèque ressemble à celle d’un service de streaming.
- **Tu reprends où tu en étais.** Sur le PC, le Mac ou le téléphone, « Continuer à regarder » te ramène à la bonne minute, et l’épisode suivant s’enchaîne seul.
- **La lecture se fait dans Mira.** Le moteur mpv lit presque tous les fichiers tels quels : sous-titres, pistes audio, chapitres, intros passées d’un geste.
- **Regarder ensemble.** Un lien suffit pour lancer le même film chez un ami, en même temps, chacun chez soi.
- **Aucune installation compliquée.** Pas encore de Jellyfin ? Mira l’installe et le prépare pour toi, pare-feu et Tailscale compris.
- **Ta vie privée reste chez toi.** Pas de compte Mira, pas de publicité, rien de collecté ; seule la recherche de mises à jour contacte GitHub, et Tailscale seulement si tu y connectes Mira. **Réglages → Confidentialité** liste chaque connexion, avec son interrupteur.

## Windows

<table>
  <tr>
    <td width="50%"><img src="screenshots/readme/windows-film.jpg" alt="La fiche d’un film dans Mira pour Windows, avec « Reprendre »" /></td>
    <td width="50%"><img src="screenshots/readme/windows-series.jpg" alt="Une série dans Mira pour Windows, avec ses épisodes" /></td>
  </tr>
  <tr><td align="center"><sub>La fiche d’un film</sub></td><td align="center"><sub>Une série et ses épisodes</sub></td></tr>
  <tr>
    <td width="50%"><img src="screenshots/readme/windows-player.jpg" alt="Le lecteur de Mira pour Windows" /></td>
    <td width="50%"><img src="screenshots/readme/windows-films.jpg" alt="Tous les films, avec recherche, filtres et tri" /></td>
  </tr>
  <tr><td align="center"><sub>Le lecteur</sub></td><td align="center"><sub>Tous tes films</sub></td></tr>
</table>

## Mac

<table>
  <tr>
    <td width="50%"><img src="screenshots/readme/mac-film.jpg" alt="La fiche d’un film dans Mira pour Mac" /></td>
    <td width="50%"><img src="screenshots/readme/mac-filters.jpg" alt="Les films filtrés par image, note et langue dans Mira pour Mac" /></td>
  </tr>
  <tr><td align="center"><sub>Le même film, sur Mac</sub></td><td align="center"><sub>Filtres : image, note, langues</sub></td></tr>
</table>

## iPhone

Mira pour iPhone est une app native, avec son propre lecteur (image dans l’image, AirPlay), Regarder ensemble et, loin de chez toi, Tailscale intégré, sans l’app Tailscale à installer. Elle s’installe avec AltStore et ton identifiant Apple gratuit, et le PC serveur la rafraîchit chaque semaine ([guide](INSTALLATION-IOS.md)). Sur Android, pas de Mira pour l’instant.

<table>
  <tr>
    <td width="25%"><img src="screenshots/readme/iphone-home.jpg" alt="L’Accueil de Mira pour iPhone, avec Continuer à regarder" /></td>
    <td width="25%"><img src="screenshots/readme/iphone-film.jpg" alt="La fiche d’un film dans Mira pour iPhone" /></td>
    <td width="25%"><img src="screenshots/readme/iphone-series.jpg" alt="Une série et ses épisodes dans Mira pour iPhone" /></td>
    <td width="25%"><img src="screenshots/readme/iphone-movies.jpg" alt="Tous les films dans Mira pour iPhone" /></td>
  </tr>
</table>

**Regarder avec quelqu’un qui n’a pas de compte.** Ton lien de party, toujours le même, ouvre Mira chez ton ami sur Windows, Mac ou iPhone, sans compte ni Tailscale, directement dans ton groupe « Regarder ensemble ». Chaque invité a son appareil, et quand tu en retires un, il est dehors aussitôt. Il passe par Tailscale Funnel, qui n’ouvre que Mira à Internet, jamais le reste de Jellyfin (détails dans [SECURITY.md](SECURITY.fr.md#liens-dinvités-inviter-par-lien)).

<sub>Captures des vraies applications, connectées à un serveur Jellyfin de démonstration (vidéos factices ; affiches, visuels et résumés fournis par TMDb). <i>Le Château ambulant</i> © Studio Ghibli ; chaque autre titre montré appartient à ses ayants droit.</sub>

## Installer

| Sur | Ce qu’il faut | Comment |
| --- | --- | --- |
| **Windows** 10 ou 11 (x64) | `Mira-x.y.z-win-x64-setup.exe` | Lance l’installateur, connecte ton serveur Jellyfin, ou laisse Mira l’installer. Ou avec winget : `winget install sasou-web.Mira`. [Guide](INSTALLATION.md) |
| **Mac** à puce Apple, macOS 15 ou plus | `Mira-x.y.z-mac-arm64.dmg` | Glisse Mira dans Applications, autorise-la une fois (elle n’est pas signée par Apple). Ou avec [Homebrew](https://github.com/sasou-web/homebrew-mira) : `brew install --cask sasou-web/mira/mira`. [Guide](INSTALLATION-MAC.md) |
| **iPhone, iPad** (essai) | AltStore Classic, iOS 26 | L’app native : bibliothèque, recherche, son propre lecteur (Image dans l’image, AirPlay), Minuterie, Regarder ensemble et, loin de la maison, Tailscale intégré. Installée avec ton identifiant Apple gratuit, rafraîchie chaque semaine par le PC serveur. [Guide](INSTALLATION-IOS.md) |

Tous les fichiers sont dans la [dernière release](https://github.com/sasou-web/Mira/releases/latest). Il te faut un serveur Jellyfin 10.9 ou plus récent (l’extension de Mira pour Jellyfin est essayée à chaque modification sur 10.9, 10.10, 10.11, 12.1 et 12.4). Tant que les fichiers Windows ne sont pas signés, SmartScreen peut afficher un avertissement : **Informations complémentaires → Exécuter quand même** ([vérifier un téléchargement](https://wiki.miracinema.app/fr/verify/) : SHA-256, attestation de construction, VirusTotal). Mira se met ensuite à jour toute seule.

<details>
<summary>Les autres fichiers pour Windows</summary>

- **Mira-x.y.z-win-x64-portable.exe** : un seul fichier à lancer tel quel. Range-le dans son propre dossier : il y crée son dossier `data`.
- **Mira-x.y.z-win-x64.zip** : le dossier complet de l’application, à extraire où tu veux.

Le runtime .NET est inclus. Le moteur vidéo mpv (31 Mo) est téléchargé à la demande, depuis les builds Windows de mpv, et son empreinte est vérifiée ; un moteur déjà installé avec mpv.net ou Jellyfin MPV Shim est réutilisé. La page **Téléchargements**, facultative, active TorLink d’un clic ; TorLink est un projet indépendant, et Mira ne fournit ni sources ni contenus.
</details>

## Où en est Mira

Mira est une préversion : elle sert tous les jours, mais certaines choses manquent encore (signature des fichiers Windows et Mac) et le HDR, le multicanal et le multi-écrans n’ont pas été essayés partout. L’interface est en anglais et en français.

- [Le wiki : chaque app, ses fonctions et l’aide](https://wiki.miracinema.app/fr/)
- [Guide d’utilisation : chaque fonction pas à pas, en anglais](USER_GUIDE.md)
- [Historique des versions](../CHANGELOG.md)
- [Signaler un bug](https://github.com/sasou-web/Mira/issues/new/choose) ou [une faille de sécurité](SECURITY.fr.md)
- [Discuter de Mira sur Discord](https://discord.miracinema.app) : aide, idées, nouvelles versions

## Politique de signature du code

*Code signing policy.*

- **Ce qui est signé aujourd’hui.** Rien par un certificat de signature de code. Les fichiers Windows (l’installateur `Mira-X.Y.Z-win-x64-setup.exe`, l’exécutable portable `Mira-X.Y.Z-win-x64-portable.exe`, `Mira-X.Y.Z-win-x64.zip`) n’ont pas de signature Authenticode : Windows SmartScreen demande confirmation la première fois ; Mira pour Mac est signée ad hoc, sans compte de développeur Apple : macOS demande une fois aussi. Un certificat gratuit d’un programme de signature pour l’open source a été demandé et refusé à un projet aussi jeune ; Mira redemandera plus tard. Le manifeste de mise à jour de chaque release est signé par la clé du mainteneur, et Mira n’installe une mise à jour que si cette signature est bonne.
- **D’où viennent les fichiers.** GitHub Actions construit chaque fichier d’une release depuis le commit de `main` qu’elle publie, jamais sur un PC ([`windows.yml`](../.github/workflows/windows.yml), [`mac.yml`](../.github/workflows/mac.yml), [`ios.yml`](../.github/workflows/ios.yml), [`web.yml`](../.github/workflows/web.yml)), avec l’empreinte SHA-256 de chacun à côté, dans une release immuable : une fois publiée, ni le tag ni un fichier ne peuvent changer.
- **Vérifier un téléchargement.** Compare l’empreinte SHA-256 du fichier avec le `.sha256` à côté. À partir de la version qui suit la 0.9.5, chaque fichier porte aussi une attestation de construction GitHub (`gh attestation verify <fichier> -R sasou-web/Mira` nomme le workflow et le commit qui l’ont produit), la release elle-même est attestée (`gh release verify`), et le workflow de publication envoie les fichiers Windows et Mac à VirusTotal. Pas à pas : [Vérifier ton téléchargement](https://wiki.miracinema.app/fr/verify/).
- **Rôles.** [sasou-web](https://github.com/sasou-web) (ogsas) est le mainteneur : son compte GitHub est le seul à écrire sur `main` et lui seul lance une release (`tools/release.ps1`), avec l’authentification à deux facteurs. Les modifications sont écrites et testées par l’assistant IA Claude (Anthropic), sur ses demandes, sous son compte et sa responsabilité ; rien n’entre dans une release sans la réussite des contrôles de GitHub Actions (compilation, tests, l’extension Jellyfin contre de vrais serveurs Jellyfin, de la 10.9 à la dernière).
- **Vie privée.** Mira ne transmet rien à personne d’autre que ton serveur Jellyfin, sauf à ta demande (installer le moteur mpv, Jellyfin, Node.js ou TorLink, ouvrir un lien, connecter Tailscale intégré), à deux exceptions près : la recherche de mises à jour sur GitHub (l’API des releases de ce dépôt), à l’ouverture puis toutes les 6 h, sous Windows et sur Mac, et, sous Windows sur le PC de Jellyfin avec un compte administrateur, un coup d’œil une fois par jour au catalogue winget de Microsoft sur GitHub pour un Jellyfin plus récent. Elles n’envoient que la requête elle-même (adresse IP, version de Mira) et ne rapportent rien ; **Réglages → Confidentialité** coupe chacune. Rien n’est collecté, ni sur toi ni sur ta bibliothèque. Les services contactés ont leurs propres politiques de confidentialité : [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) (mises à jour, extension Jellyfin), [npm](https://docs.npmjs.com/policies/privacy) (TorLink), la [fondation OpenJS](https://privacy-policy.openjsf.org/) (Node.js, depuis nodejs.org), SourceForge (le moteur mpv), Jellyfin (son installateur) et [Tailscale](https://tailscale.com/privacy-policy) (Tailscale intégré : une fois connecté, ses serveurs voient le nom de l’appareil, son système et ses adresses IP, et il demande à ton routeur d’ouvrir un port (UPnP, NAT-PMP, PCP) pour une connexion directe plutôt que par un relais ; les vidéos restent chiffrées de bout en bout) ; une fois lancé, TorLink est un client BitTorrent (pairs, trackers, routeur), et son terminal repose sur [WebView2](https://learn.microsoft.com/microsoft-edge/webview2/concepts/data-privacy), composant de Windows qui suit les réglages de diagnostic de Windows. Mira pour iPhone ne parle qu’à ton serveur Jellyfin, et à Tailscale si tu actives Tailscale intégré, et ne cherche pas de mises à jour : c’est AltStore qui lit sa source sur `miracinema.app` et télécharge l’app sur GitHub, et AltServer qui envoie ton identifiant Apple à Apple pour la signer. Le détail : [SECURITY.md](SECURITY.fr.md).

## Développer

<details>
<summary>Compiler, tester et publier Mira</summary>

Prérequis : Windows x64 et SDK .NET 10. Les tests de base n’exigent ni serveur Jellyfin ni libmpv.

```powershell
git clone https://github.com/sasou-web/Mira.git
cd Mira
dotnet restore Mira.sln --configfile NuGet.Config
dotnet build Mira.sln -c Release --no-restore
dotnet run --project tests/Mira.Tests/Mira.Tests.csproj -c Release --no-build
dotnet run --project src/Mira.Desktop/Mira.Desktop.csproj -- --demo --data .artifacts/dev-profile
```

```powershell
./tools/package.ps1          # Archive, exécutable portable, installateur (Inno Setup 6) et leurs empreintes, pour un essai local
./tools/release.ps1          # La release GitHub vX.Y.Z : Windows, Mac, iPhone et l’extension Jellyfin par GitHub Actions, manifeste signé, notes (gh)
./tools/capture-gallery.ps1  # Captures avec un profil fictif isolé
./tools/torlink-check.ps1    # TorLink réel dans Mira, état et bibliothèque isolés
./tools/update-check.ps1     # Mises à jour de bout en bout : archive, portable et installateur, flux local et clé d’essai
```

Les captures de cette page sont refaites par le workflow [`gallery.yml`](../.github/workflows/gallery.yml) (`tools/gallery`).

| Dossier | Rôle |
| --- | --- |
| `src/Mira.Desktop` | Interface WPF, lecteur mpv, intégration Windows, terminal TorLink |
| `src/Mira.Mac` | Mira pour Mac (Avalonia), même moteur mpv |
| `src/Mira.Core` | API Jellyfin, cache SQLite, synchronisation, règles de lecture et rangement des téléchargements |
| `src/Mira.iOS` | Mira pour iPhone et iPad (SwiftUI, iOS 26), projet XcodeGen construit par [`ios.yml`](../.github/workflows/ios.yml) |
| `src/Mira.Jellyfin` | L’extension Jellyfin : lien de party, invités, Télécharger sur le PC serveur, sous-titres automatiques, pages `/Mira` |
| `tests/Mira.Core.Tests` | Tests sans WPF (comportement, persistance, mises à jour), lancés aussi sous Linux |
| `tests/Mira.Tests` | Les mêmes, puis ceux de l’app Windows |
| `tools` | Publication, captures, contrôles, serveur fictif et import des ressources  |
| `docs` | Guides, architecture, galerie et validation |

La compilation et les tests de base tournent sur Windows dans GitHub Actions, les tests sans WPF aussi sous Linux ; l’extension est contrôlée par son API contre un vrai Jellyfin. Tout est décrit dans [docs/TESTS.md](TESTS.md), [docs/ARCHITECTURE.md](ARCHITECTURE.md) et [CONTRIBUTING.md](../CONTRIBUTING.md).
</details>

## Licence et crédits

Code original sous [licence MIT](../LICENSE). Le logo et les icônes sont dessinés pour Mira. Police **Nunito Sans** sous SIL OFL 1.1 ; composants .NET, SQLite, WebView2 et Windows selon leurs licences respectives ; **xterm.js** sous licence MIT pour le terminal TorLink. Les anciens SVG Phosphor sont conservés avec leur notice MIT. TorLink est un projet tiers, ni inclus ni modifié. Voir [THIRD_PARTY_NOTICES.md](../THIRD_PARTY_NOTICES.md) pour les attributions et [licenses](../licenses) pour les textes inclus. libmpv est un composant externe, non distribué avec Mira : Mira le télécharge depuis son distributeur quand tu le lui demandes.

Mira est un projet indépendant, sans lien avec Jellyfin. Aucun film, épisode ou compte n’est fourni avec Mira.
