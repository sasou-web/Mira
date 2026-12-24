---
title: Audio et sous-titres
short: Audio et sous-titres
description: Tes langues retenues série par série, le style des sous-titres, tes propres fichiers, et les sous-titres trouvés et recalés par le serveur.
platforms: Windows, Mac, iPhone
---

## Tes langues, série par série

Dans **Réglages → Lecture & sous-titres**, choisis ta langue audio et ta langue de sous-titres parmi 30. Mira choisit parmi les pistes de chaque fichier : ta langue d’abord, puis l’anglais. **Le japonais d’abord** fait passer une piste japonaise devant les autres, comme il vaut mieux pour la plupart des animes. Tant que tu n’as rien choisi, Mira part de la langue de ton appareil (Windows, Mac ou iPhone). Sous Windows, **Ordre personnalisé** prend des codes de langues dans ton ordre (`ger,deu,de,eng,en`).

Les sous-titres suivent une seule règle sur tous tes appareils. Un film dans ta langue (la première de tes langues de sous-titres) démarre sans sous-titres, sauf les forcés (panneaux, répliques dans une autre langue). Tout autre film démarre avec des sous-titres complets dans la première de tes langues qui en a, jamais dans la langue parlée ; sinon, avec ses sous-titres forcés.

Change l’audio ou les sous-titres d’un épisode, et Mira s’en souvient pour toute la série : les épisodes suivants reçoivent le même choix, reconnu par la langue et le nom de la piste (« Full » plutôt que « Signs », sous-titres coupés…). Un épisode sans piste semblable revient à tes langues préférées. Ces choix suivent ton compte sur tes autres appareils.

La même page règle la taille et le style des sous-titres (fond sombre, blanc ou jaune, gras, hauteur à l’écran), avec un aperçu. Tous les sous-titres les suivent, ceux stylés des animes compris : seuls les panneaux et les karaokés posés sur l’image gardent leur look. Les sous-titres en images (Blu-ray, DVD) suivent la taille et la hauteur, pas la couleur, le gras ni le fond. {until 0.9.34}

La même page règle la taille et le style des sous-titres (six aspects, ou ta propre police, couleur, contour et fond ; gras, hauteur à l’écran), avec un aperçu. Tous les sous-titres les suivent, ceux stylés des animes compris : seuls les panneaux et les karaokés posés sur l’image gardent leur look. Les sous-titres en images (Blu-ray, DVD) suivent la taille et la hauteur, rien d’autre. {since 0.9.34}

## Dans le lecteur

```figure tracks
Le menu audio et sous-titres du lecteur : deux listes, et quelques outils dessous.
1. **Audio** | Les langues du fichier
2. **Sous-titres** | Celui qui s’affiche est coché
3. **Taille et couleur** | Avec un aperçu {until 0.9.34}
3. **Aspect** | Six aspects, ou le tien {since 0.9.34}
4. **Charger un fichier…** | Un fichier de sous-titres à toi
5. **Son de nuit** | Explosions adoucies, voix plus claires
6. **Décalage** | En avance ou en retard, par demi-seconde
7. **Synchroniser automatiquement** | Les remet sur les voix pour toi
```

Le menu **audio et sous-titres** montre les deux listes côte à côte, la piste en cours cochée : sa langue d’abord, puis son nom, son codec et ses canaux. Sous un trait : **Son de nuit** sous l’audio, le **Décalage** des sous-titres et **Synchroniser automatiquement** sous les sous-titres. **Taille et couleur**, à côté du titre Sous-titres, règle leur taille et leur couleur avec un aperçu, gardées pour les vidéos suivantes. {until 0.9.34}

Le menu **audio et sous-titres** montre les deux listes côte à côte, la piste en cours cochée : sa langue d’abord, puis son nom, son codec et ses canaux. Sous un trait : **Son de nuit** sous l’audio, le **Décalage** des sous-titres et **Synchroniser automatiquement** sous les sous-titres. **Aspect**, à côté du titre Sous-titres, règle leur allure : six aspects en un clic (un contour noir épais, un fond noir…), leur taille, et **Personnaliser** pour la police, la couleur, le contour et le fond. Le film change à mesure que tu choisis, et les vidéos suivantes le gardent. {since 0.9.34}

- **Charger un fichier…** lit un fichier de sous-titres à toi (`.srt`, `.ass`, `.vtt`). Avec **Garder sur Jellyfin les sous-titres chargés** allumé (Réglages → Lecture & sous-titres, c’est le réglage par défaut), Mira l’envoie à Jellyfin dès que tu le charges, pour que tes autres appareils l’aient aussi ; le lecteur dit quand Jellyfin l’a. Éteins-le pour garder un fichier pour la lecture seulement.
- **La corbeille**, au bout de la ligne d’une piste (Windows et Mac) : supprime un fichier de sous-titres dont tu ne veux plus, un essai par exemple. Mira demande d’abord, car le fichier disparaît de ton serveur, pour tout le monde. Seuls les fichiers en ont une, jamais une piste contenue dans la vidéo, et seul l’administrateur de Jellyfin la voit. {since 0.9.34}
- **Toute une saison d’un coup** : sur la fiche d’une série, le bouton sous-titres à côté de « x vus sur y » prend un `.zip` ou plusieurs fichiers. Mira range chaque fichier sur son épisode d’après son nom (`S02E05`, `E05`, `- 05`, ou un numéro compté depuis le début de la série) et te le montre avant l’envoi ; choisis l’épisode d’un fichier qu’il n’a pas su placer, puis **Garder sur Jellyfin**. {until 0.9.34}
- **Toute une saison d’un coup** : sur la fiche d’une série, **⋮** au bout de la ligne des saisons, puis **Ajouter des sous-titres à la saison 2…**, prend un `.zip` ou plusieurs fichiers. Mira range chaque fichier sur son épisode d’après son nom (`S02E05`, `E05`, `- 05`, ou un numéro compté depuis le début de la série) et te le montre avant l’envoi ; choisis l’épisode d’un fichier qu’il n’a pas su placer, puis **Garder sur Jellyfin**. {since 0.9.34}
- **Chercher…**, à côté, apparaît quand Jellyfin a une extension de sous-titres, comme Open Subtitles ou les sous-titres automatiques de Mira. Mira dit d’abord ce qui sera envoyé au service.
- **Aspect des sous-titres**, sur iPhone, dans le même menu quand des sous-titres s’affichent : les styles de ton iPhone, ceux que tu as créés compris. Le film change aussitôt, et toutes les apps de l’iPhone prennent celui que tu choisis. {since 0.9.34}
- **Décalage**, sous les sous-titres, les décale par pas de 0,5 s s’ils arrivent trop tôt ou trop tard, pour cette vidéo seulement. Sur iPhone, il est aussi dans le menu des sous-titres.
- **Synchroniser automatiquement** le fait pour toi : il cale les sous-titres sur une autre piste texte du fichier, ou sur les voix, en une ou deux minutes au plus. Il faut l’extension de Mira sur Jellyfin. S’il n’est pas sûr, il ne change rien et le dit.

## Synchroniser toute une saison

Quand tous les épisodes d’une saison sont décalés, ouvre la fiche de la série sous Windows ou Mac et clique sur le bouton en forme d’onde, à côté de celui des sous-titres : **Synchroniser la saison 1**. Mira fait un épisode après l’autre et continue pendant que tu fais autre chose : un petit cercle dans la barre de gauche montre où il en est. {until 0.9.34}
Quand tous les épisodes d’une saison sont décalés, ouvre la fiche de la série sous Windows ou Mac et ouvre **⋮** au bout de la ligne des saisons, puis **Synchroniser la saison 1**. Mira fait un épisode après l’autre et continue pendant que tu fais autre chose : un petit cercle dans la barre de gauche montre où il en est. {since 0.9.34}

À la fin, il dit ce qu’est devenu chaque épisode :

| Résultat | Ce que ça veut dire |
| --- | --- |
| **Recalés** | Ils étaient décalés, ils sont maintenant bons |
| **Déjà bons** | Rien à changer |
| **Impossible à caler** | Mira n’était pas assez sûr et n’y a pas touché |
| **Jellyfin occupé** | Relance plus tard : ce qui est fait est sauté |
| **Pas de sous-titres texte** | Des sous-titres en images, ou aucun : rien à synchroniser |

Les sous-titres recalés sont gardés sur Jellyfin, pour tous tes appareils, et tes fichiers ne sont pas touchés. Il faut le compte administrateur, ou un compte que Jellyfin autorise à gérer les sous-titres.

## Sous-titres automatiques

L’extension de Mira sur Jellyfin peut trouver seule des sous-titres pour chaque nouveau film ou épisode, dans les langues que tu choisis, vérifier qu’ils vont avec la vidéo et les recaler dessus. Sous Windows et Mac, connecté avec le compte administrateur de Jellyfin : **Réglages → Serveur → Soin de la bibliothèque → Sous-titres automatiques**.

1. Choisis tes **Langues**, et si les sous-titres pour sourds et malentendants (SDH) sont préférés, indifférents ou évités.
2. Choisis les sources : **OpenSubtitles** marche sans compte (un compte ne fait que relever le quota du jour) ; **SubDL** demande une clé API gratuite à toi.
3. **Essayer les sources**, puis active **Chercher tout seul**.

Quand un titre arrive, l’extension de Mira cherche, puis réessaie de temps en temps pendant un mois si rien n’est assez sûr. Elle ne cherche jamais pendant une lecture. Elle ne garde un candidat que si elle en est sûre : un fichier dont l’empreinte correspond au tien, ou une release du même groupe et de la même source. Avant de le garder, elle compare sa durée à celle de la vidéo, et **Recaler sur la vidéo** l’aligne sur la piste texte du fichier lui-même ou sur ses voix. **Journal** montre ce qui a été gardé, écarté, et pourquoi.

> [!PRIVACY]
> Les sources reçoivent l’empreinte et la taille du fichier (OpenSubtitles), les identifiants IMDb ou TMDb du titre, la saison et le numéro d’épisode, le titre, l’année et la langue. Jamais le nom du fichier, jamais rien sur toi. Tout se passe sur ton serveur Jellyfin : tes appareils n’envoient rien.

**Chercher aussi pour ce qui est déjà là** passe toute ta bibliothèque une fois par langue. Ça consomme ton quota du jour, donc ça peut prendre plusieurs jours.
