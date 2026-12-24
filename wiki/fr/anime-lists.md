---
title: AniList et MyAnimeList
short: Listes d’anime
description: Connecte ton AniList ou ton MyAnimeList : les épisodes que tu finis se cochent seuls, et ta liste se montre dans Découvrir.
platforms: Windows, Mac, iPhone
---

Mira tient ton AniList ou ton MyAnimeList à jour pendant que tu regardes, et montre ta liste là où tu choisis quoi regarder. Une seule suffit ; si tu tiens les deux, Mira coche les deux.

> [!NOTE]
> Il faut l’extension Mira sur ton Jellyfin, que Mira installe et met à jour toute seule. Voir [Jellyfin](jellyfin.md).

## Connecter une liste

1. Ouvre les réglages, puis **Listes d’anime** (sous **Discord & animes** sur Windows et Mac).
2. Appuie sur **Se connecter** à côté d’AniList ou de MyAnimeList.
3. Accepte sur le site lui-même, qui te ramène dans Mira. Mira ne voit jamais ton mot de passe.

La connexion est gardée par ton serveur Jellyfin, pour ton compte seulement : elle marche ensuite dans Mira sur tous tes appareils, et chaque personne du foyer connecte la sienne. Celle d’AniList dure un an, puis Mira te demande de te reconnecter. Celle de MyAnimeList se renouvelle seule, sauf si ton serveur reste éteint plus d’un mois.

## Les épisodes se cochent seuls

Quand tu finis un épisode, dans Mira ou toute autre app Jellyfin, ton serveur le coche sur ta liste un instant plus tard.

- Un épisode coché ne fait que monter ta progression : revoir un épisode n’enlève rien, et un anime terminé reste terminé.
- Ce que tu avais vu avant de te connecter n’est pas envoyé.
- **Envoyé récemment** montre ce que Mira a écrit ces 30 derniers jours. **Annuler** remet ta liste comme elle était.
- Si un site est en panne, les épisodes attendent sur ton serveur et sont cochés à son retour.

```figure lists
Réglages, Listes d’animes : AniList et MyAnimeList connectées, puis ce que Mira fait pendant que tu regardes.
1. Tes listes | **Ouvrir** la tienne, ou la **Déconnecter**
2. **Cocher les épisodes que je termine** | L’interrupteur de tout le reste
3. **Garder privé sur AniList ce que Mira ajoute** | Toi seul vois ces animes
4. **Montrer ma liste dans Découvrir** | L’onglet **Ma liste**
5. **Ma liste suit** | Celle que Découvrir montre
6. **Envoyé récemment** | Ce que Mira a écrit, avec **Annuler**
```

Coupe **Cocher les épisodes que je termine** pour que ta liste ne tienne qu’à toi.

## Ma liste dans Découvrir

```figure mylist
Découvrir sur l’onglet Ma liste : l’épisode suivant du dernier anime regardé.
1. **Ma liste** | Le cinquième onglet
2. **Lire l’épisode 5** | La suite, prête à lire
3. **4 sur 28** | Ta liste, à changer d’ici
```

**Découvrir** a un cinquième choix, **Ma liste**, rangé par ce que tu peux faire de chaque anime :

- la suite de celui que tu as regardé en dernier, avec **Regarder** ;
- **Prêts à voir** : commencés ou prévus, et dans ta bibliothèque ;
- **À récupérer** : prévus, et pas encore dans ta bibliothèque ;
- **La suite de ce que tu as vu** : la saison qui suit un anime terminé ;
- **Terminés dernièrement**, pour leur mettre ta note.

Avec deux listes, **Ma liste suit** (réglages, **Listes d’anime**) dit laquelle est montrée. Mira ne recopie jamais une liste dans l’autre.

## Sur la page d’un anime

Une ligne dit où tu en es (« En cours · 17 sur 28 · ★ 9 »). Clique dessus pour changer le statut, les épisodes vus ou ta note. **Ajouter** met dans « À voir » un anime qui n’est pas encore sur ta liste. {until 0.9.34}
Sur une série, ta liste est à côté du compteur de la saison affichée (« Terminé · ★ 9 ») ; où tu en es s’y ajoute quand ta liste et Mira ne comptent pas pareil. Sur un film, elle a sa ligne à elle. Clique dessus pour changer le statut, les épisodes vus ou ta note. **Ajouter à ma liste** (**Ajouter** sur un film) met dans « À voir » un anime qui n’est pas encore sur ta liste. {since 0.9.34}

## Quand Mira relie le mauvais anime

Une saison de ta bibliothèque est souvent un anime à part sur ces sites. Mira trouve lequel pour presque toutes. Quand il n’est pas sûr, il ne coche rien et te demande une fois : **Choisir…**, cherche l’anime, **Relier**. Ton choix vaut pour tout ton serveur.

Si une saison est reliée au mauvais anime, clique sur sa ligne, puis sur **Pas le bon ?**. Mira peut déplacer sur le bon les épisodes qu’il a cochés.

> [!PRIVACY]
> Les apps ne parlent jamais à AniList ni à MyAnimeList : c’est ton serveur Jellyfin qui le fait, et seulement pour le site que tu connectes. Le site apprend quels anime tu finis ou ajoutes, tes notes, et l’adresse IP de ton serveur. Jamais le nom de tes fichiers ni le reste de ta bibliothèque. **Se déconnecter** oublie la connexion aussitôt. Voir [Vie privée](privacy.md).

Mira n’est pas une app officielle d’AniList ni de MyAnimeList.
