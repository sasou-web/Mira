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

## Rangés tout seuls

Les téléchargements finis vont dans la bibliothèque sans que tu touches à rien :

- les films en `Titre (Année)\Titre (Année).mkv` ;
- les épisodes dans leur série et leur saison ;
- les animés dans `Anime`.

Jellyfin est prévenu, et un avis dit quand le titre est dans la bibliothèque. Le partage s’arrête dès qu’un torrent public est fini, et après 72 heures pour un privé.

## Regarder maintenant

Avec qBittorrent sur le PC de Jellyfin, **Regarder maintenant** à côté de **Télécharger** lance un film (ou un épisode) pendant qu’il se télécharge. Mira le récupère dans l’ordre, essaie seul la source suivante si l’une reste muette, et démarre dès que le début est là. Sur la barre, la partie plus claire est ce qui est arrivé : on ne peut pas encore sauter au-delà.

Ferme le lecteur en route et le téléchargement continue vers ta bibliothèque. **Arrêter et supprimer** dans l’avis est la seule façon de l’effacer. Sur une série où il manque un seul épisode, **Regarder É4** fait pareil.

> [!PRIVACY]
> Le PC de Jellyfin rejoint les pairs du torrent dès le clic, avant que le film démarre.

## Depuis la fiche d’un titre

- **Télécharger É6–9** ou **Télécharger la saison 2** récupère les épisodes manquants.
- **Suivre…** récupère les nouveaux épisodes d’une série à leur sortie.
- **Chercher une meilleure version** remplace un fichier par un meilleur, après l’avoir vérifié : même durée, lisible.

Depuis un autre appareil (Mac, iPhone, un autre PC), un administrateur ou un profil qui **Peut télécharger** (voir [Famille & amis](family.md#peut-telecharger)) les lance sur le PC de Jellyfin par l’extension de Mira.

## Les sous-titres de toute une saison

Sur la fiche d’une série, **⋮** au bout de la ligne des saisons, puis **Ajouter des sous-titres à la saison 2…**, prend un `.zip` ou plusieurs fichiers et met chacun sur son épisode. Voir [Sous-titres](subtitles.md).
