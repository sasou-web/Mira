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

La même page règle la taille et le style des sous-titres (fond sombre, blanc ou jaune, gras, hauteur à l’écran), avec un aperçu. Tous les sous-titres les suivent, ceux stylés des animés compris : seuls les panneaux et les karaokés posés sur l’image gardent leur look. Les sous-titres en images (Blu-ray, DVD) suivent la taille et la hauteur, pas la couleur, le gras ni le fond.

## Dans le lecteur

Le menu **audio et sous-titres** montre les deux listes côte à côte, la piste en cours cochée : sa langue d’abord, puis son nom, son codec et ses canaux. Sous un trait : **Son de nuit** sous l’audio, le **Décalage** des sous-titres et **Synchroniser automatiquement** sous les sous-titres. **Taille et couleur**, à côté du titre Sous-titres, règle leur taille et leur couleur avec un aperçu, gardées pour les vidéos suivantes.

- **Charger un fichier…** lit un fichier de sous-titres à toi (`.srt`, `.ass`, `.vtt`). Avec **Garder sur Jellyfin les sous-titres chargés** allumé (Réglages → Lecture & sous-titres, c’est le réglage par défaut), Mira l’envoie à Jellyfin dès que tu le charges, pour que tes autres appareils l’aient aussi ; le lecteur dit quand Jellyfin l’a. Éteins-le pour garder un fichier pour la lecture seulement.
- **Toute une saison d’un coup** : sur la fiche d’une série, **⋮** au bout de la ligne des saisons, puis **Ajouter des sous-titres à la saison 2…**, prend un `.zip` ou plusieurs fichiers. Mira range chaque fichier sur son épisode d’après son nom (`S02E05`, `E05`, `- 05`, ou un numéro compté depuis le début de la série) et te le montre avant l’envoi ; choisis l’épisode d’un fichier qu’il n’a pas su placer, puis **Garder sur Jellyfin**.
- **Chercher…**, à côté, apparaît quand Jellyfin a une extension de sous-titres, comme Open Subtitles ou les sous-titres automatiques de Mira. Mira dit d’abord ce qui sera envoyé au service.
- **Décalage des sous-titres** (menu ⋮) les décale s’ils arrivent trop tôt ou trop tard, jusqu’à la fermeture du lecteur. Sur iPhone, il est dans le menu des sous-titres, par pas de 0,5 s.

## Sous-titres automatiques

L’extension de Mira sur Jellyfin peut trouver seule des sous-titres pour chaque nouveau film ou épisode, dans les langues que tu choisis, vérifier qu’ils vont avec la vidéo et les recaler dessus. Sous Windows et Mac, connecté avec le compte administrateur de Jellyfin : **Réglages → Serveur → Soin de la bibliothèque → Sous-titres automatiques**.

1. Choisis tes **Langues**, et si les sous-titres pour sourds et malentendants (SDH) sont préférés, indifférents ou évités.
2. Choisis les sources : **OpenSubtitles** marche sans compte (un compte ne fait que relever le quota du jour) ; **SubDL** demande une clé API gratuite à toi.
3. **Essayer les sources**, puis active **Chercher tout seul**.

Quand un titre arrive, l’extension de Mira cherche, puis réessaie de temps en temps pendant un mois si rien n’est assez sûr. Elle ne cherche jamais pendant une lecture. Elle ne garde un candidat que si elle en est sûre : un fichier dont l’empreinte correspond au tien, ou une release du même groupe et de la même source. Avant de le garder, elle compare sa durée à celle de la vidéo, et **Recaler sur la vidéo** l’aligne sur la piste texte du fichier lui-même ou sur ses voix. **Journal** montre ce qui a été gardé, écarté, et pourquoi.

> [!PRIVACY]
> Les sources reçoivent l’empreinte et la taille du fichier (OpenSubtitles), les identifiants IMDb ou TMDb du titre, la saison et le numéro d’épisode, le titre, l’année et la langue. Jamais le nom du fichier, jamais rien sur toi. Tout se passe sur ton serveur Jellyfin : tes appareils n’envoient rien.

**Chercher aussi pour ce qui est déjà là** passe toute ta bibliothèque une fois par langue. Ça consomme ton quota du jour, donc ça peut prendre plusieurs jours.
