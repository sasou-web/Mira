---
title: Le lecteur
short: Le lecteur
description: Raccourcis, intros passées, image dans l’image, minuterie, réglages de l’image et du son, et lecture loin de la maison.
platforms: Windows, Mac, iPhone
---

Sous Windows et Mac, Mira lit avec **mpv**, dans sa propre fenêtre : presque tous les fichiers se lisent tels quels, avec leurs pistes audio, leurs sous-titres et leurs chapitres. Sur iPhone, Mira a son propre lecteur, construit sur celui d’Apple.

## Les commandes

```figure player
Un film passe dans Mira, ses commandes en bas de l’image.
1. Pause | <kbd>Espace</kbd>, ou un clic sur l’image
2. Volume | Jusqu’à 200 % pour un film trop faible
3. La barre | Plus fine là où Mira peut passer
4. Raccourcis | Toutes les touches, dessinées sur un clavier
5. **⋮** Plus | Qualité, minuterie, **Inviter**
6. Audio et sous-titres | Les deux listes côte à côte
7. Mini-lecteur | Continue pendant que tu cherches
8. Image dans l’image | Au-dessus de tes autres fenêtres
9. Plein écran | <kbd>F</kbd>, ou un double-clic
```

La barre montre le titre et l’épisode à gauche, le chapitre et le temps à droite. Dessous : lecture/pause, épisode suivant et volume à gauche ; **⋮** (qualité, minuterie, **Inviter**, informations), audio et sous-titres, mini-lecteur, image dans l’image et plein écran à droite. Les commandes se cachent après quelques secondes sans bouger la souris.

- La barre de lecture est découpée en chapitres ; le survol montre le temps, le chapitre et, quand Jellyfin les a préparés, un aperçu de l’image.
- La barre est plus fine sur les passages que Mira peut sauter (intro, récap, générique de fin) ; pointer l’un d’eux dit lequel et où il finit (« Intro · jusqu’à 2:35 »).
- Quand le fichier nomme ses chapitres, un clic sur le nom du chapitre au-dessus du temps les liste tous, avec où chacun commence. Sur iPhone : ⚙ → **Chapitres**.
- **Inviter** (Windows et Mac) crée un groupe [Regarder ensemble](together.md) de ce qui passe, à l’endroit où il en est, et copie son lien ; le film continue.
- Le volume monte jusqu’à 200 % pour un titre enregistré trop bas : au-delà de 100 %, le son est amplifié puis limité, sans saturer.
- Un clic sur l’image met en pause ou reprend, un double clic passe en plein écran. Un clic près des barres ne fait qu’afficher les commandes, jamais de pause par erreur.

### Clavier

| Action | Windows | Mac |
| --- | --- | --- |
| Lecture / pause | <kbd>Espace</kbd> ou <kbd>K</kbd> | <kbd>Espace</kbd> ou <kbd>K</kbd> |
| Reculer / avancer de 10 secondes | <kbd>←</kbd> / <kbd>→</kbd>, <kbd>J</kbd> / <kbd>L</kbd> | <kbd>←</kbd> / <kbd>→</kbd>, <kbd>J</kbd> / <kbd>L</kbd> |
| Reculer / avancer d’une minute | <kbd>Maj</kbd> + <kbd>←</kbd> / <kbd>→</kbd> | <kbd>⇧</kbd> + <kbd>←</kbd> / <kbd>→</kbd> |
| Aller à 0 %, 10 %… 90 % | <kbd>0</kbd> à <kbd>9</kbd> | <kbd>0</kbd> à <kbd>9</kbd> |
| Volume | <kbd>↑</kbd> / <kbd>↓</kbd>, molette | <kbd>↑</kbd> / <kbd>↓</kbd> |
| Couper le son | <kbd>M</kbd> | <kbd>M</kbd> |
| Sous-titres coupés / remis | <kbd>C</kbd> | <kbd>C</kbd> |
| Plein écran | <kbd>F</kbd>, <kbd>F11</kbd>, double clic | <kbd>F</kbd>, <kbd>⌃</kbd> + <kbd>⌘</kbd> + <kbd>F</kbd>, double clic |
| Mini-lecteur | <kbd>I</kbd> | <kbd>I</kbd>, <kbd>⌘</kbd> + <kbd>[</kbd> |
| Fermer le mini-lecteur | <kbd>X</kbd> | <kbd>X</kbd> |
| Passer l’intro, le récap ou le générique | <kbd>S</kbd> | <kbd>S</kbd> |
| Chapitre précédent / suivant | <kbd>Page préc.</kbd> / <kbd>Page suiv.</kbd> | <kbd>fn</kbd> + <kbd>↑</kbd> / <kbd>↓</kbd> |
| Épisode suivant | <kbd>N</kbd> | <kbd>N</kbd> |
| Image précédente / suivante | <kbd>,</kbd> / <kbd>;</kbd> | <kbd>,</kbd> / <kbd>;</kbd> |
| Capturer l’image | <kbd>Ctrl</kbd> + <kbd>S</kbd> | <kbd>⌘</kbd> + <kbd>S</kbd> |
| Voir tous les raccourcis | <kbd>?</kbd> | <kbd>?</kbd> |
| Revenir, quitter le plein écran | <kbd>Échap</kbd> | <kbd>Échap</kbd> |

<kbd>?</kbd> dessine un clavier avec ce que fait chaque touche. Sur Mac, **Aide → Raccourcis clavier** (<kbd>⌘</kbd> + <kbd>/</kbd>) les montre tous, ceux de la bibliothèque aussi.

### Capturer l’image

**Capturer l’image** enregistre ce qui est à l’écran en PNG dans **Images › Mira** et le copie, prêt à coller. Les sous-titres y sont, pas les commandes. Mets d’abord en pause et avance image par image pour trouver la bonne. Un clic droit sur l’image le propose aussi, avec **Ouvrir le dossier des captures**. Sur iPhone, c’est dans le menu ⚙ du lecteur, et ça ouvre la feuille de partage.

### Touches multimédias

Les touches lecture et piste du clavier, le bouton d’un casque et les commandes du système pilotent le lecteur même quand Mira est derrière une autre fenêtre, mini-lecteur et image dans l’image compris :

- **Windows** : les touches multimédias, le panneau qui s’affiche avec le volume, et les boutons lecture, ±10 s et épisode suivant de la miniature de Mira dans la barre des tâches et de son icône de la zone de notification.
- **Mac** : <kbd>F8</kbd> (lecture / pause), <kbd>F7</kbd> (reculer de 10 secondes), <kbd>F9</kbd> (épisode suivant, quand il y en a un), le bouton des AirPods ou d’un casque, et **À l’écoute** dans le centre de contrôle et la barre des menus, avec le titre, son affiche, ±10 s et une barre pour te déplacer dans le film.

Dans un groupe Regarder ensemble, elles agissent pour le groupe, comme les touches du lecteur. Le lecteur fermé, les touches reviennent à tes autres apps.

### Sur iPhone

Touche l’image pour afficher les commandes. Double toucher sur un côté pour reculer ou avancer de 10 secondes (les touchers s’additionnent). Glisse vers le haut ou le bas à gauche pour la luminosité, à droite pour le volume, en travers pour te déplacer. Appui long pour lire en ×2, pincer pour remplir l’écran, glisser vers le bas pour réduire le lecteur. Le verrou écarte les touchers involontaires.

## Intros, génériques et épisode suivant

Les boutons **Passer l’intro**, **Passer le générique** et **Passer le récap** viennent des segments de Jellyfin (Jellyfin 10.10 ou plus récent, du serveur ou d’une extension comme Intro Skipper) ou des noms de chapitres du fichier. Un chapitre « Intro » suivi d’un chapitre nommé comme l’opening (« Opening », « OP ») est l’avant-générique, qui fait partie de l’épisode : aucun bouton dessus. Avec **Réglages → Lecture & sous-titres → Passer les intros et les récaps** (sur iPhone aussi), Mira les passe sans demander, une fois chacun : revenir dedans les rejoue.

**Épisode suivant** apparaît pendant le générique de fin ou dans les 20 dernières secondes. Avec **Enchaîner les épisodes**, un compte à rebours de 10 secondes démarre ; **Annuler** reste sur cet épisode, sous Windows, sur Mac et sur iPhone. Le mini-lecteur et l’image dans l’image suivent la même règle.

Une scène après le générique fait partie de l’histoire : quand les chapitres du fichier la nomment (« Post-Credits »), Mira ne la passe jamais, et l’épisode suivant attend sa fin. {since 1.0.0}

Après 3 épisodes de suite sans que rien ne soit touché (clavier, souris, trackpad, manette, ou l’écran sur iPhone), Mira ne lance pas le suivant : il s’arrête à la fin de l’épisode et demande **Tu regardes toujours ?**, pour qu’une nuit endormi devant une série ne marque pas dix épisodes comme vus. **Continuer** lance le suivant. Jamais dans une party. Pour l’éteindre : **Réglages → Lecture & sous-titres → Demander si tu regardes toujours**.

Mira reprend un peu avant là où tu t’es arrêté, 5 secondes par défaut, pour retrouver le fil (**Réglages → Lecture & sous-titres**). **Depuis le début**, sur la fiche d’un titre, repart du début.

## Mini-lecteur et image dans l’image

- **Mini-lecteur** : la vidéo continue contre le bord droit de la bibliothèque pendant que tu navigues. Il se range tout seul : seul un bout de la vidéo dépasse. Pose le pointeur dessus pour le faire sortir, clique sur l’image pour revenir au lecteur entier, fais-le glisser vers le haut ou le bas pour changer sa hauteur.
- **Image dans l’image** (Windows et Mac) : la vidéo dans une petite fenêtre à elle, au-dessus de tes autres fenêtres, avec ses sous-titres. Sur iPhone, l’Image dans l’image d’Apple.

## Minuterie

Dans le menu **⋮** du lecteur : pause dans 15, 30, 60, 90 ou 120 minutes, ou à la fin de l’épisode. Sur iPhone, elle est sur la fiche du titre. Elle s’efface à la fermeture du lecteur.

## Image et son

- **Image** (Réglages → Lecture & sous-titres → Image et son, Windows et Mac) : **Standard** (le rendu de mpv, le plus léger), **Cinéma** (par défaut : mouvement fluide sur tout écran, pas de bandes dans les dégradés) et **Maximale** (avec la mise à l’échelle la plus fine). Si l’ordinateur perd des images, Mira descend d’un niveau tout seul et te le dit. Si, sur Windows, l’image court devant le son (tout va plus vite, les voix sont décalées), Mira repasse en Standard pour de bon et te le dit.
- **Sortie audio** (Windows et Mac, Réglages → Lecture & sous-titres → Image et son) : le périphérique, le nombre de canaux, et **Envoyer Dolby et DTS à l’ampli** pour un ampli ou une barre de son qui décode le Dolby et le DTS. Sous Windows, en HDMI, aussi le Dolby TrueHD, l’Atmos et le DTS-HD ; sur Mac, seulement le Dolby Digital et le DTS (macOS n’envoie rien de plus gros tel quel), le reste décodé par Mira. **Tester la sortie audio** joue un son sur chaque haut-parleur. Dans le lecteur, **Audio** change de sortie, et **⋮ → Informations** dit où part le son et s’il arrive à l’ampli sans décodage.
- **HDR** (Windows et Mac) : **⋮ → Informations**, ligne **Couleurs**, dit la plage du film (SDR, HDR10, HDR10+, HLG, Dolby Vision) et ce qui arrive à l’écran. Sous Windows, le HDR part tel quel à l’écran quand le HDR de Windows est allumé, sinon il est converti en SDR ; sur Mac, il est toujours converti en SDR ([pourquoi](mac.md#films-en-hdr)).
- **Son de nuit** (Windows et Mac, dans le menu **Audio et sous-titres** du lecteur, sous le trait, en bas à gauche) : les passages forts baissent et les voix remontent, pour regarder le soir à volume bas. Effet immédiat, gardé pour les vidéos suivantes. Sans effet quand le son part à l’ampli tel quel, et pas sur iPhone.
- **Décalage du son** (Windows et Mac, Réglages → Lecture & sous-titres → Image et son) : si le son arrive après l’image (casque Bluetooth), une valeur sous zéro le fait partir plus tôt, jusqu’à 0,5 s ; entendu tout de suite et gardé pour les vidéos suivantes.

## Loin de la maison : la qualité

```figure more
Le menu ⋮ du lecteur : Qualité sur Auto, la minuterie, Regarder ensemble avec Inviter, puis ce que Mira est en train de lire.
```

À la maison, Mira lit le fichier tel quel. Ailleurs, un film en 4K peut ne pas passer par ta connexion : **Qualité** (Réglages → Lecture & sous-titres et menu **⋮** du lecteur) fixe une limite, ou **Automatique** (**Auto** dans le lecteur) mesure la connexion jusqu’à Jellyfin. Sous la limite, Jellyfin convertit le fichier pendant que tu regardes. **Automatique** suit aussi la connexion pendant le film : si elle faiblit (le Wi-Fi d’un ami, un train) et que le film s’arrête sans cesse pour charger, Mira le rouvre là où il en est dans une qualité plus basse et le dit sur la vidéo (« Connexion plus lente : qualité baissée à 4 Mb/s »). La qualité ne remonte jamais pendant le même titre ; le suivant est mesuré à nouveau. Si la connexion tombe, ou que la vidéo n’arrive plus pendant 15 secondes, Mira attend Jellyfin, rouvre le flux une fois là où il en était, et seulement ensuite dit qu’il ne peut pas lire. Quand l’ordinateur se met en veille (capot d’un portable refermé), le film se met en pause, et au réveil Mira le rouvre là où il en était, toujours en pause.

Convertir est lourd pour le serveur. Sur le PC de Jellyfin, Mira peut le confier à la carte graphique : **Réglages → Serveur → Jellyfin → Convertir avec la carte graphique**, essayé d’abord sur un de tes titres.
