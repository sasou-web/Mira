---
title: Découvrir
short: Découvrir
description: Des films, des séries et des animes que tu n’as pas encore, choisis d’après ta bibliothèque, et Surprends-moi quand tu n’arrives pas à choisir.
platforms: Windows, Mac, iPhone
---

Découvrir montre ce qui manque à ta bibliothèque, à partir de ce qu’elle contient : tes réalisateurs, tes acteurs, tes sagas, ce que tu as regardé récemment. Pour l’ouvrir, clique sur la boussole de la barre de gauche (Windows, Mac) ou touche **Découvrir** en haut de **Films** (iPhone).

Il faut l’extension de Mira 0.9.20 ou plus récente sur ton Jellyfin : voir [Préparer le serveur](jellyfin.md#preparer-le-serveur).

## Ce que tu y trouves

```figure discover
Découvrir : le choix de la semaine en grand, deux idées à côté, puis une rangée d’affiches.
1. [**Surprends-moi**](discover.md#surprends-moi) | Mira choisit pour toi
2. Les onglets | Films, séries, animes, ou tout
3. **Le choix de la semaine** | Un nouveau chaque lundi
4. **Une saga à compléter** | Les films qui te manquent
5. **Tout le monde le regarde** | Le premier de la semaine, parmi ce que tu n’as pas
6. **Le top 10 que tu n’as pas** | Et d’autres rangées en dessous
```

Les onglets du haut trient le tout : **Tout**, **Films**, **Séries**, **Anime**, et **Ma liste** une fois ton [AniList ou ton MyAnimeList](anime-lists.md) connecté. Les rangées dépendent de ta bibliothèque :

- **Le choix de la semaine** : un titre choisi pour toi, un nouveau chaque lundi.
- **Tes sagas à compléter** : les films qui manquent à une saga que tu as commencée.
- **Le Top 10 que tu n’as pas** : ce que les gens regardent cette semaine, sans ce que tu possèdes.
- **Parce que tu as regardé…**, un réalisateur à l’honneur, les animes populaires, et ce qui sort **Bientôt**.
- **Une envie ?** : **À couper le souffle**, **Pour sourire**, **Qui retournent la tête**, **Moins de 100 minutes**, **Pépites méconnues**.

## Un titre que tu n’as pas

Clique sur une affiche : sa fiche dit de quoi il parle et qui joue dedans.

- **Obtenir** le télécharge dans ta bibliothèque. Il faut le compte administrateur de Jellyfin ou le droit **Peut télécharger** (voir [Famille & amis](family.md#peut-telecharger)), et un client activé dans [Téléchargements](downloads.md). Un titre pas encore sorti ne se télécharge pas : **Obtenir** arrive à sa sortie.
- **Regarder maintenant** lance un film pendant qu’il se télécharge (Windows et Mac). Voir [Regarder maintenant](downloads.md#regarder-maintenant).
- La bande-annonce s’ouvre dans ton navigateur, jamais dans Mira.

## Surprends-moi

Tu n’arrives pas à choisir ? **Surprends-moi** remplit l’écran d’affiches qui s’éteignent une à une jusqu’à ce qu’il n’en reste qu’une, puis dit pourquoi celle-là. Appuie sur <kbd>Espace</kbd> pour passer l’animation.

```figure surprise
Surprends-moi s’est arrêté sur un titre, en plein écran, et dit pourquoi celui-là.
1. Parmi quoi tirer | Un genre de titre, et **Moins de 2 h**
2. **Un autre** | Tire encore
3. **Pas mon genre** | Ne te sera plus proposé
4. **Tirés avant** | Ceux que tu as passés
```

- Choisis dans quoi tirer : **Tout**, **Films**, **Séries** ou **Anime**, et **Moins de 2 h** pour un film court.
- **Un autre** tire à nouveau. **Tirés avant** fait revenir ceux que tu as passés.
- **Pas mon genre** ne proposera plus jamais ce titre à ton compte. **Annuler** revient dessus.

> [!PRIVACY]
> Tes appareils ne demandent rien sur Internet : c’est ton serveur Jellyfin qui interroge TMDB. TMDB voit l’adresse IP de ton serveur, ta langue et ton pays, les genres que tu regardes le plus, et les numéros des réalisateurs, des acteurs, des sagas et de quelques titres récents demandés. Jamais ton compte, ton nom ni tes fichiers. Voir [Vie privée](privacy.md).
