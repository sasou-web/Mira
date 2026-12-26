---
title: Wiki de Mira
short: Bienvenue
description: Tout pour installer Mira, le relier à ton Jellyfin, regarder chez toi, ailleurs, et avec tes amis.
headline: **Montre-le du doigt,** lis comment ça marche.
---

```figure home
L’accueil de Mira : la colonne des pages à gauche, un film à reprendre, ce que tu as commencé en dessous.
1. [Accueil](library.md#l-accueil) | Ce que tu as commencé, ce qui vient après
2. [Recherche](library.md#rechercher) | Titres, acteurs, épisodes
3. [Films, Séries, Bibliothèque](library.md#films-et-series) | Filtres, collections, bandes-annonces
4. [Découvrir](discover.md) | Des idées, tes listes d’animes, Surprends-moi
5. [Téléchargements](downloads.md) | Un film ou une saison sur ton PC
6. [Aide](jellyfin.md) | Préparer Jellyfin et ton iPhone
7. [Réglages](settings.md) | Où est chaque réglage
8. [Ton profil](family.md) | Ton foyer, ta famille, tes amis
9. [Reprendre](player.md) | Le lecteur et ses raccourcis
10. [Rejoindre](together.md) | Regarder avec un ami, chacun chez soi
```

## Pas encore installé ?

| Appareil | Ce qu’il faut | Guide |
| --- | --- | --- |
| Windows | Windows 10 (2004 ou plus récent) ou 11, x64 | [Installer sur Windows](windows.md) |
| Mac | Puce Apple (M1 ou plus récent), macOS 15 ou plus récent | [Installer sur Mac](mac.md) |
| iPhone et iPad | iOS 26 ou plus récent, AltStore Classic, un identifiant Apple gratuit | [Installer sur iPhone](iphone.md) |

La liste complète, avec les versions de Jellyfin et les limites connues, est dans [Ce que Mira prend en charge](compatibility.md). Pas de Mira pour Android pour l’instant. Mira web, que Jellyfin servait aux téléphones dans le navigateur, s’est arrêté avec la 0.9.4.

## Tu veux faire quoi ?

| Tu veux… | Lis |
| --- | --- |
| Regarder dans le train, à l’hôtel ou chez un ami | [Hors de chez toi](away.md) |
| Donner un profil à chacun à la maison | [Famille, profils et amis](family.md) |
| Regarder le même film qu’un ami, en même temps | [Regarder ensemble](together.md) |
| Trouver quelque chose de nouveau à regarder | [Découvrir](discover.md) |
| Corriger des sous-titres en avance ou en retard | [Audio et sous-titres](subtitles.md#dans-le-lecteur) |
| Savoir où est un réglage | [Où trouver quoi](settings.md) |
| Comprendre un message de Mira | [Dépannage](troubleshooting.md) |

## Ce qu’il te faut

- **Un serveur Jellyfin 10.9 ou plus récent**, sur un ordinateur qui reste allumé, et un compte dessus. Pas encore de serveur ? Mira pour Windows installe Jellyfin et le prépare pour toi : voir [Préparer Jellyfin](jellyfin.md).
- **Tes films et tes séries** dans les dossiers de Jellyfin, nommés comme il les reconnaît.
- **Pour regarder hors de chez toi** : Tailscale, gratuit. Mira l’a intégré, la plupart des appareils n’ont besoin de rien d’autre. Voir [Hors de chez toi](away.md).

## En bref

1. Sur l’ordinateur qui gardera tes vidéos, installe Mira pour Windows et choisis **Pas encore de serveur : Mira installe Jellyfin sur ce PC**.
2. Range tes vidéos dans les dossiers **Films**, **Séries** et **Animes** qu’il crée.
3. Ouvre le guide (<kbd>F1</kbd>) et clique sur **Tout préparer** sur la carte **Mira sur ton iPhone**.
4. Installe Mira sur tes autres appareils et connecte-toi avec le même compte.
5. Envoie ton [lien de party](together.md) à un ami et regardez ensemble.

## Mira, c’est quoi

Mira est plus qu’un client [Jellyfin](https://jellyfin.org). Jellyfin garde tes films et tes séries sur un ordinateur à toi ; Mira est l’app gratuite pour Windows, Mac et iPhone qui les lit, prépare le serveur pour toi, trouve ce qui manque à ta bibliothèque et fait venir tes amis pour regarder avec toi.

Pas de compte Mira, pas de pub, pas de statistiques : rien sur toi ni sur ta bibliothèque n’est collecté. Voir [Vie privée](privacy.md).

## Où trouver de l’aide

- Cherche dans ce wiki avec le champ en haut de page, ou appuie sur <kbd>/</kbd>.
- [Dépannage](troubleshooting.md) liste les messages de Mira et quoi faire.
- Demande sur [Discord](https://discord.miracinema.app), ou [signale un bug sur GitHub](https://github.com/sasou-web/Mira/issues/new/choose).

> [!NOTE]
> Mira est une préversion : il sert tous les jours, mais [certaines choses n’ont pas encore été essayées](compatibility.md#ce-que-personne-n-a-encore-essaye) (HDR, son multicanal, plusieurs écrans). {until 1.0.0}
> Certaines choses n’ont [pas encore été essayées partout](compatibility.md#ce-que-personne-n-a-encore-essaye) (HDR, son multicanal, plusieurs écrans). {since 1.0.0}
> Mira est un projet indépendant, sans lien avec Jellyfin, et ne fournit aucun film.
