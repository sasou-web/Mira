---
title: Ta bibliothèque
short: Ta bibliothèque
description: L’accueil, les films et les séries, la recherche, les favoris, les collections, et les titres gardés sur ton appareil pour les regarder sans connexion.
platforms: Windows, Mac, iPhone
---

## L’accueil

L’accueil s’ouvre sur un grand bandeau : les deux premiers titres que tu regardes, puis les derniers ajouts (un par série). Vient ensuite **Continuer à regarder** : les films et les séries commencés, le plus récent d’abord, une carte par série, avec le temps qui reste. Dessous viennent les épisodes suivants, les titres ajoutés récemment et les rangées que tu as choisies. {until 0.9.34}

L’accueil s’ouvre sur une grande image : un ajout récent d’abord, puis tour à tour un titre que tu regardes et un autre ajout (sur iPhone, tes deux premiers titres, puis les ajouts). Sur Windows et Mac, elle remplit la fenêtre et **Continuer à regarder** est posé dessus, en entier : les films et les séries commencés, le plus récent d’abord, une carte par série, avec le temps qui reste. Dessous viennent les titres ajoutés récemment et les rangées que tu as choisies. {since 0.9.34}

- **Rangées de l’accueil** (Réglages → Accueil & bibliothèque) permet de les remettre dans un autre ordre ou de les masquer, dont une rangée « Nouveau dans… » par bibliothèque. La disposition est gardée par appareil.
- Clic droit sur une carte de Continuer à regarder (appui long sur iPhone), puis **Retirer de Continuer à regarder** pour l’oublier jusqu’à la prochaine lecture. **Annuler** la remet.
- **Tout voir**, au bout d’une rangée coupée, l’ouvre en entier.
- Quand des gens de ton serveur regardent ensemble, le bandeau dit qui (« Regarder avec Sam et Noa ») avec **Rejoindre** (Windows, Mac). Voir [Regarder ensemble](together.md).

## Films et séries

**Films** et **Séries & animes** ont chacun leur page, avec des pastilles de genres, des filtres (genre, année, progression, bibliothèque, image, note, langue audio, sous-titres) et des tris (ajout, titre, année, note, dernière lecture, plus courts d’abord). **Favoris** est un filtre aussi. **Au hasard**, à côté (dans Ta bibliothèque aussi), ouvre la fiche d’un titre tiré parmi ceux de la page, avec ses filtres, jamais le même deux fois de suite : rien ne se lance tant que tu ne choisis pas.

Les filtres s’additionnent : « 4K, pas vus, en VF » donne une seule liste. **Image** : 4K, HD (720p et 1080p) ou SD ; une série compte par ses épisodes. **Note** : la note du public (celle de TMDb, sur 10) au moins. **Langue audio** et les langues de **Sous-titres** demandent Jellyfin 12 ou plus (les versions d’avant ne savent pas filtrer par langue, Mira ne le propose donc pas) ; **Avec sous-titres** et **Sans sous-titres** comptent aussi les fichiers à côté de la vidéo. Pour les films, ils marchent avec toutes les versions, comme **Image** ; pour les séries, il faut aussi Jellyfin 12 ou plus. Un fichier dont l’audio n’a pas d’étiquette de langue n’est trouvé par aucune langue.

```figure movies
La page Films : une rangée de boutons, les genres, puis les affiches.
1. **Filtrer** | Genre, année, progression, image, langues
2. **Trier par** | Ajout, titre, année, note, les plus courts d’abord
3. Genres | Un clic pour les plus courants
4. **Au hasard** | Ouvre un titre de la page, tiré pour toi
5. **Favoris** | Seulement ceux qui ont un cœur
```

Si ton compte voit les Téléchargements, un titre encore en route vient en premier sur la page, avec son avancement (Windows, Mac). Clique dessus pour [le regarder pendant qu’il arrive](downloads.md#regarder-maintenant).

Sur l’affiche d’une série, un nombre dit combien d’épisodes restent à voir : un nouvel épisode d’une série que tu suis se voit dans la bibliothèque.

La fiche d’un titre montre l’image du fichier que tu lirais (« 4K · HDR10 », « 1080p ») et l’heure de fin si tu lançais maintenant. Sur une série, elle montre l’épisode suivant (« Reprendre · S01 E07 »), et ses épisodes en grille d’images, les saisons en pastilles au-dessus : l’épisode que lance **Lecture** est encadré de blanc avec **À SUIVRE**, un épisode vu a une coche sur son image, un épisode commencé sa barre de progression. Un clic sur l’image lance l’épisode ; sur son nom, il ouvre sa page. Dessous : la distribution et l’équipe (un clic montre leurs titres dans ta bibliothèque), les bonus (making-of, scènes coupées ; les bandes-annonces ont [leur bouton](library.md#bandes-annonces)), les titres similaires et la collection du titre : tous ses titres dans ton ordre, celui-ci marqué **CE TITRE**, le suivant à voir **À SUIVRE**, et « 4 sur 9 » après le nom de la collection, qui ouvre sa page. {until 0.9.34}
La fiche d’un titre montre l’image du fichier que tu lirais (« 4K · HDR10 », « 1080p ») et l’heure de fin si tu lançais maintenant. Sur une série, elle montre l’épisode suivant (« Reprendre · S01 E07 » ; sous Windows et Mac, survole le bouton pour voir l’heure de fin), son résumé sur deux lignes (**Lire la suite** l’ouvre), et ses épisodes en grille d’images, les saisons en pastilles au-dessus (un ▶ marque celle à reprendre) : l’épisode que lance **Lecture** est encadré de blanc avec **À SUIVRE**, un épisode vu a une coche sur son image, un épisode commencé sa barre de progression. Un clic sur l’image lance l’épisode ; sur son nom, il ouvre sa page. Dessous : la distribution et l’équipe (un clic montre leurs titres dans ta bibliothèque), les bonus (making-of, scènes coupées ; les bandes-annonces ont [leur bouton](library.md#bandes-annonces)), les titres similaires et la collection du titre : tous ses titres dans ton ordre, celui-ci marqué **CE TITRE**, le suivant à voir **À SUIVRE**, et « 4 sur 9 » après le nom de la collection, qui ouvre sa page. {since 0.9.34}

```figure title
La page d’un film : son image et son résumé, puis **Reprendre** et une rangée de boutons ronds.
1. **Reprendre** | Là où tu t’étais arrêté, avec le temps qui reste
2. **Depuis le début** | Recommence le titre
3. [**Regarder ensemble**](together.md) | Un groupe, et un lien à envoyer
4. **Favori** | Un cœur, et une rangée sur l’accueil
5. **Vu** | Pour marquer le titre toi-même
6. [**Garder**](library.md#regarder-sans-connexion) | Sur ce PC, ce Mac ou cet iPhone, pour regarder sans connexion
7. [**Bande-annonce**](library.md#bandes-annonces) | De ton serveur, ou dans ton navigateur
8. **⋮** Plus | Tout le reste : collections, **Identifier…**
9. **Ton fichier** | Son image et ses langues
```

Les boutons à côté de **Lecture** gardent leur forme et ne changent que d’état : **Favori**, **Vu**, et **Garder sur ce PC** (Windows) ou **Garder sur ce Mac**. Leur nom s’affiche au survol. {until 0.9.34}
Les boutons à côté de **Lecture** gardent leur forme et ne changent que d’état : **Favori**, **Vu**, et **Garder sur ce PC** (Windows) ou **Garder sur ce Mac**. Leur nom s’affiche au survol. Sur une série, sous Windows et Mac, **⋮** contient le reste : **Suivre…**, **Garder la saison 2 sur ce PC**, la bande-annonce. Le nombre de saisons, l’image et la taille sont plus bas sur la page, sous **TES FICHIERS**. {since 0.9.34}

```figure episodes
Les épisodes d’une série, chacun avec son image, son nom et son résumé.
1. **Saison 2** | Les autres saisons, côte à côte
2. **2 vus sur 9** | Clique pour marquer toute la saison
3. Une coche | Déjà vu
4. **À SUIVRE** | Celui que **Lire** lance, et où tu en es
5. Son nom | Ouvre la page de l’épisode
```

## Bandes-annonces

Quand un titre a une bande-annonce, un bouton **Bande-annonce** apparaît sur sa fiche (sur iPhone, dans **…**). Une bande-annonce gardée sur ton serveur se lit dans Mira, comme un film : mets-la dans un dossier `trailers` à côté du film, ou nomme-la `Film (2020)-trailer.mkv`. Sinon, Jellyfin en connaît souvent une sur YouTube (par TMDb) : le bouton le dit (« Bande-annonce sur YouTube, dans ton navigateur ») et l’ouvre dans ton navigateur, jamais dans Mira. {until 0.9.34}
Quand un titre a une bande-annonce, un bouton **Bande-annonce** apparaît sur sa fiche (dans **⋮** pour une série sous Windows et Mac ; sur iPhone, dans **…**). Une bande-annonce gardée sur ton serveur se lit dans Mira, comme un film : mets-la dans un dossier `trailers` à côté du film, ou nomme-la `Film (2020)-trailer.mkv`. Sinon, Jellyfin en connaît souvent une sur YouTube (par TMDb) : le bouton le dit (« Bande-annonce sur YouTube, dans ton navigateur ») et l’ouvre dans ton navigateur, jamais dans Mira. {since 0.9.34}

Avec **Réglages → Lecture & sous-titres → Bande-annonce avant le film** (Windows et Mac, coupé par défaut), un film lancé depuis le début passe d’abord sa bande-annonce gardée sur ton serveur, comme au cinéma ; **Passer la bande-annonce** va droit au film. Jamais une bande-annonce du web, jamais en reprise, jamais dans un groupe.

## Marquer comme vu

Un titre compte comme vu quand il se termine, quand tu t’arrêtes après 90 %, ou quand tu passes à l’épisode suivant depuis le générique. Tu peux aussi le marquer à la main, depuis sa fiche ou son menu (clic droit ou appui long). Au-dessus des épisodes d’une saison, son compteur (« 2 vus sur 6 ») dit où tu en es ; un clic dessus marque toute la saison comme vue d’un coup, ou non vue une fois toute vue. {until 0.9.34}
Un titre compte comme vu quand il se termine, quand tu t’arrêtes après 90 %, ou quand tu passes à l’épisode suivant depuis le générique. Tu peux aussi le marquer à la main, depuis sa fiche ou son menu (clic droit ou appui long). Au-dessus des épisodes d’une saison, son compteur (« 2 vus sur 6 », ou « 6 épisodes » avant de commencer) dit où tu en es ; un clic dessus marque toute la saison comme vue d’un coup, ou non vue une fois toute vue. **⋮** à côté contient le reste : la place de la saison sur le serveur, ses sous-titres et leur synchro. {since 0.9.34}

## Spoilers

Dans **Réglages → Accueil & bibliothèque**, **Cacher les spoilers** (coupé par défaut) floute l’image d’un épisode que tu n’as pas commencé et remplace son résumé par « Pas encore vu » : son nom et son numéro restent. Sur les cartes larges (**Continuer à regarder**, **À suivre**), un épisode pas commencé montre l’image de sa saison. Commencé ou vu : tout revient. L’image cachée n’est même pas téléchargée.

## Épisodes manquants et à venir

Avec l’extension TheTVDB sur ton Jellyfin (**Réglages → Serveur → Soin de la bibliothèque → Épisodes manquants et sorties** de Mira pour Windows l’active, pour un administrateur), la page d’une série montre ce que ta bibliothèque n’a pas, chacun à sa place. Les épisodes sortis qui n’y sont pas forment une case vide entre ceux que tu as (« É3–4 », « Pas dans ta bibliothèque », « Sortis du 25 oct. au 1 nov. ») ; **Voir les 2** l’ouvre en une case par épisode. Le prochain épisode à sortir est une case vide à sa place, avec son jour. Une saison dont tu n’as aucun épisode est dans la liste des saisons (« Saison 1 · absente »), montrée par une carte qui dit combien d’épisodes elle compte et quand ils sont sortis. Rien à lancer, rien d’urgent : **Réglages → Accueil & bibliothèque → Montrer les épisodes manquants** coupé ne garde que ceux à venir.

Avec l’extension TheTVDB, les séries et les animes prennent aussi leurs noms, noms de saisons et titres d’épisodes chez TheTVDB (les films et les images restent ceux de TMDb), et chaque série est montrée dans l’ordre d’épisodes de TheTVDB que suivent ses fichiers : diffusion, DVD, absolu (de 1 à 500) ou alternatif (un pack numéroté d’après les romans, par exemple). Un ordre que tu as choisi toi-même dans Jellyfin est gardé.

## Lire sur un autre appareil

Sur iPhone, **…** d’un titre → **Lire sur…** liste les apps Jellyfin qu’on peut piloter (Mira pour Windows ou Mac, une app de télé) : le titre y démarre, puis une télécommande met en pause, avance et règle le volume. Mira pour Windows et Mac apparaissent dans cette liste tout seuls tant qu’ils sont ouverts.

## Rechercher

<kbd>Ctrl</kbd> + <kbd>K</kbd> ou <kbd>Ctrl</kbd> + <kbd>F</kbd> sous Windows, <kbd>⌘</kbd> + <kbd>F</kbd> sur Mac. Dès deux lettres, Mira montre les personnes (acteurs, réalisateurs) dont le nom correspond, puis les titres, les épisodes, les collections et les studios. Un épisode trouvé ainsi ouvre sa série à la bonne saison, sa vignette marquée **TA RECHERCHE** ; <kbd>Entrée</kbd> le lance.

Sous Windows et Mac, la page de recherche montre tes huit dernières recherches sous le champ : un clic relance, un clic droit en retire une, **Effacer** les retire toutes. Elles restent sur cet ordinateur. L’iPhone garde les siennes.

## Collections

Sous Windows et Mac, le menu d’un film ou d’une série propose **Ajouter à une collection…** : coche les collections où il va, ou tape un nom pour en créer une (« Vendredis soir », « À montrer à Léa »). Une collection se renomme et se supprime depuis sa page ; ses titres restent dans ta bibliothèque et aucun fichier ne bouge. L’accueil a une rangée **Collections**, sur iPhone aussi, et une collection mise en favori apparaît dans **Tes favoris**.

Il faut le compte administrateur de Jellyfin, ou un compte que Jellyfin autorise à gérer les collections.

> [!TIP]
> **Réglages → Serveur → Soin de la bibliothèque → Sagas de films** (administrateur) demande à Jellyfin de regrouper tout seul les films d’une même saga, d’après TMDb.

### Une seule carte pour toute une saga

Les films d’une collection peuvent tenir en une seule place dans la bibliothèque : ouvre le menu de la collection et choisis **Regrouper dans la bibliothèque**. Sa carte ouvre une page avec tous les titres, dans l’ordre où les regarder. **Ne plus regrouper dans la bibliothèque** fait revenir les affiches séparées.

```figure shelf
La page d’une collection : son nom, ses boutons, puis ses films dans l’ordre.
1. **Regarder** | Le prochain film de la saga, par son nom
2. Le cœur | La collection dans **Tes favoris**
3. **Ordre de visionnage** ou **Date de sortie** | Comment les films sont rangés
4. **À SUIVRE** | Où tu en es dans la saga
```

**Changer l’ordre de visionnage…** te laisse ranger les titres dans ton ordre ; **Revenir à l’ordre de sortie** l’oublie.

## Une mauvaise affiche ou un mauvais titre

Jellyfin prend parfois un film pour un autre. Dans le menu du titre, **Identifier…** (administrateur) cherche à nouveau : choisis le bon, et son affiche, son nom et son résumé changent. Les titres que Jellyfin n’a pas reconnus sont dans **Réglages → Serveur → Soin de la bibliothèque → Titres à corriger**.

## Enlever un titre de ton disque

Sur le PC où tourne Jellyfin, avec le compte administrateur, le menu d’un film, d’une série, d’une saison ou d’un épisode propose **Mettre à la Corbeille…** : ses fichiers vont dans la Corbeille de Windows, jamais effacés pour de bon, donc tu peux les reprendre. Mira refuse sur un disque qui n’a pas de Corbeille. **Afficher dans l’explorateur** ouvre le dossier.

## Regarder sans connexion

Sous Windows et Mac, **Garder sur ce PC** (ou **Garder sur ce Mac**) sur la fiche d’un titre télécharge le fichier d’origine depuis Jellyfin, avec ses sous-titres, pour le regarder dans un train ou un avion. Les titres gardés sont dans **Sur ce PC**, dans la barre de gauche. Mira les lit avant de demander à Jellyfin, et l’épisode suivant s’enchaîne si tu l’as gardé aussi. Ton compte Jellyfin doit avoir le droit de télécharger. {until 0.9.34}
Sous Windows et Mac, **Garder sur ce PC** (ou **Garder sur ce Mac**) sur la fiche d’un titre (pour une saison, dans le **⋮** de la série) télécharge le fichier d’origine depuis Jellyfin, avec ses sous-titres, pour le regarder dans un train ou un avion. Les titres gardés sont dans **Sur ce PC**, dans la barre de gauche. Mira les lit avant de demander à Jellyfin, et l’épisode suivant s’enchaîne si tu l’as gardé aussi. Ton compte Jellyfin doit avoir le droit de télécharger. {since 0.9.34}

Sur iPhone, **Garder sur cet iPhone** fait pareil pour un film ou un épisode. En données mobiles, il attend le Wi-Fi, et il laisse toujours 1,5 Go libres sur l’iPhone. Retrouve ce que tu as gardé dans **Réglages → Sur cet iPhone**. Te déconnecter l’efface.

## Clavier (Windows)

| Action | Touches |
| --- | --- |
| Rechercher | <kbd>Ctrl</kbd> + <kbd>K</kbd> ou <kbd>Ctrl</kbd> + <kbd>F</kbd> |
| Accueil, Films, Séries, Toute la bibliothèque | <kbd>Ctrl</kbd> + <kbd>1</kbd> à <kbd>Ctrl</kbd> + <kbd>4</kbd> |
| D’une affiche à sa voisine | flèches |
| Le menu d’une affiche | <kbd>Maj</kbd> + <kbd>F10</kbd>, ou clic droit |
| Revenir | <kbd>Échap</kbd>, <kbd>Alt</kbd> + <kbd>←</kbd>, ou le bouton retour de la souris |
| Guide de démarrage | <kbd>F1</kbd> |
