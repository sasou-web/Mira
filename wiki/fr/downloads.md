---
title: Téléchargements
short: Téléchargements
description: Récupérer films et épisodes sur le PC de Jellyfin avec TorLink ou qBittorrent, rangés tout seuls dans la bibliothèque.
platforms: Windows
---

Mira pour Windows, sur le PC où tourne Jellyfin, peut télécharger films et épisodes et les ranger tout seul dans ta bibliothèque. Depuis tes autres appareils, tu lances ces téléchargements sur ce PC.

> [!IMPORTANT]
> Mira ne choisit ni ne vérifie aucun contenu : ne télécharge que ce que tu as le droit d’avoir. TorLink et qBittorrent sont des projets indépendants.

## Activer un client

Le bouton **Téléchargements** de la barre de gauche liste les clients :

- **TorLink**, activé en un clic : Mira installe Node.js et TorLink, vérifiés, dans son propre dossier. Son interface tourne dans Mira.
- **qBittorrent**, pour les trackers privés, qui n’acceptent que des clients connus. **Installer qBittorrent** utilise l’installeur officiel, vérifié ; Mira le lance avec un profil à lui et lui passe les liens magnet et les fichiers `.torrent` que tu colles.

## Suivre depuis un autre appareil

Sous Windows et Mac, **Téléchargements** sur un autre PC que celui de Jellyfin montre ce qui se passe là-bas : ce qui se télécharge, les séries suivies avec leur prochain épisode, les derniers titres rangés. Tape un titre, **Chercher**, puis **Télécharger** sur la version voulue. **+** prend un lien magnet. {since 0.9.34}

Une fois tout reçu, un gros téléchargement est encore vérifié morceau par morceau, ce qui peut prendre une heure sur un disque lent : sa ligne dit **Vérification…**, la part déjà vérifiée et le temps restant. Laisse-le finir : une pause ou un redémarrage peut en faire recommencer une partie. {since 0.9.35}

## Rangés tout seuls

Les téléchargements finis vont dans la bibliothèque sans que tu touches à rien :

- les films en `Titre (Année)\Titre (Année).mkv` ;
- les épisodes dans leur série et leur saison ;
- les animes dans `Anime`.

Jellyfin est prévenu, et un avis dit quand le titre est dans la bibliothèque. Le partage s’arrête dès qu’un torrent public est fini, et après 72 heures pour un privé.

## Regarder maintenant

Avec qBittorrent sur le PC de Jellyfin, **Regarder maintenant** à côté de **Télécharger** lance un film (ou un épisode) pendant qu’il se télécharge. Mira le récupère dans l’ordre, essaie seul la source suivante si l’une reste muette, et démarre dès que le début est là. Sur la barre, la partie plus claire est ce qui est arrivé : on ne peut pas encore sauter au-delà.

Ferme le lecteur en route et le téléchargement continue vers ta bibliothèque. **Arrêter et supprimer** dans l’avis est la seule façon de l’effacer. Sur une série où il manque un seul épisode, **Regarder É4** fait pareil.

Sur l’iPhone, un titre en cours de téléchargement vient en premier dans **Films** ou **Séries**, avec sa progression. Touche-le, puis **Lire** : il démarre dès que son début est là. Pour une saison, Mira demande quel épisode. {since 0.9.34}

Sur Windows et Mac, une saison qui se télécharge est dans sa série, avec son avancement. Choisis-la pour voir ses épisodes : appuie sur un épisode prêt pour le regarder, ou mets le téléchargement en pause ou annule-le depuis **⋮**. {since 0.9.35}

> [!PRIVACY]
> Le PC de Jellyfin rejoint les pairs du torrent dès le clic, avant que le film démarre.

## Depuis la fiche d’un titre

- **Télécharger É6–9** ou **Télécharger la saison 2** récupère les épisodes manquants.
- **Suivre…** récupère les nouveaux épisodes d’une série à leur sortie. {until 0.9.34}
- **Suivre…** récupère les nouveaux épisodes d’une série à leur sortie (sous Windows et Mac, dans le **⋮** à côté de **Lecture**). {since 0.9.34}
- **Chercher une meilleure version** remplace un fichier par un meilleur, après l’avoir vérifié : même durée, lisible.

Depuis un autre appareil (Mac, iPhone, un autre PC), un administrateur ou un profil qui **Peut télécharger** (voir [Famille & amis](family.md#peut-telecharger)) les lance sur le PC de Jellyfin par l’extension de Mira.

## Derrière un VPN

Si tu utilises un VPN sur le PC de Jellyfin, qBittorrent ne passe plus que par lui dès que Mira l’a vu. Quand le VPN est coupé, les téléchargements attendent au lieu de sortir sans lui. **Télécharger sans le VPN** lève cette règle, **Passer par le VPN** la remet.

## Ce qui a besoin de toi

La page Téléchargements rassemble aussi ce que Mira ne peut pas régler seul :

- **À remplacer** : les fichiers que [la vérification](jellyfin.md#surveiller-tes-fichiers-et-tes-disques) a trouvés abîmés. Choisis **Chercher une autre version**, ou **Ça va, le garder**.
- **À faire revenir** : les titres qui étaient sur un disque mort, à télécharger de nouveau.

## Les sous-titres de toute une saison

Sur la fiche d’une série, le bouton des sous-titres à côté de « x vus sur y » prend un `.zip` ou plusieurs fichiers et met chacun sur son épisode. Voir [Sous-titres](subtitles.md). {until 0.9.34}
Sur la fiche d’une série, **⋮** au bout de la ligne des saisons, puis **Ajouter des sous-titres à la saison 2…**, prend un `.zip` ou plusieurs fichiers et met chacun sur son épisode. Voir [Sous-titres](subtitles.md). {since 0.9.34}
