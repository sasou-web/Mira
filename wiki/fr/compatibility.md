---
title: Ce que Mira prend en charge, et ses limites
short: Versions et limites
description: Les versions de Windows, macOS, iOS et Jellyfin avec lesquelles Mira marche, ce qu’il ne fait pas, et ce que personne n’a encore essayé.
---

## Tes appareils

| Appareil | Ce qu’il faut |
| --- | --- |
| [Windows](windows.md) | Windows 10 (2004 ou plus récent) ou Windows 11, x64 |
| [Mac](mac.md) | Puce Apple (M1 ou plus récent), macOS 15 ou plus récent |
| [iPhone et iPad](iphone.md) | iOS 26 ou plus récent |

Pas de Mira pour Android, Linux, une télé, un navigateur ou un Mac à processeur Intel. Sur ceux-là, [l’app de Jellyfin](faq.md#il-y-a-mira-pour-android-une-tele-ou-un-navigateur) lit la même bibliothèque.

## Ton Jellyfin

Mira marche avec **Jellyfin 10.9 ou plus récent**, où qu’il tourne : Windows, Linux, un Mac ou un NAS. Pas avec Plex ni Emby. Son extension est testée sur Jellyfin 10.9, 10.10, 10.11, 12.1 et 12.4, et chaque semaine sur le plus récent.

Un Jellyfin plus récent apporte un peu plus :

| À partir de Jellyfin | Tu as aussi |
| --- | --- |
| 10.10 | [**Passer l’intro** et **Passer le générique**](player.md#intros-generiques-et-episode-suivant) sur les fichiers sans chapitres |
| 10.11 | [Les sauvegardes de Jellyfin](jellyfin.md#garder-jellyfin-a-l-abri) faites depuis Mira |
| 12 | [Les filtres](library.md#films-et-series) par langue de l’audio et des sous-titres |
| 12.2 | Le Dolby Vision sur iPhone pour les fichiers les plus courants (profil 8) ; avant, ils se lisent en HDR10 |

### Jellyfin sur un NAS, un Mac ou Linux

Mira y lit aussi toute ta bibliothèque. Une fois [l’extension de Mira](jellyfin.md#sans-mira-pour-windows) ajoutée, regarder ensemble, les invités et les sous-titres automatiques marchent aussi.

Quelques fonctions ont besoin de Jellyfin sur un PC Windows, avec Mira sur ce PC : installer Jellyfin à ta place, [les téléchargements](downloads.md), les sauvegardes et les mises à jour de Jellyfin, la santé des disques, et la Corbeille.

## Ce que Mira ne fait pas

- **Le HDR sur un Mac.** Un film HDR garde les bonnes couleurs, mais passe en SDR : [voici pourquoi](mac.md#films-en-hdr).
- **S’installer sans avertissement.** Mira n’est signé ni par Microsoft ni par Apple : Windows et macOS te préviennent la première fois. Sur certains PC Windows 11, [le Contrôle intelligent des applications le bloque](windows.md#si-le-controle-intelligent-des-applications-bloque-mira).
- **Rester tout seul sur un iPhone.** Mira n’est pas sur l’App Store : AltStore le renouvelle tous les 7 jours, [depuis ton ordinateur](iphone.md#ce-que-ca-implique).
- **Trouver ton serveur depuis un iPhone.** Tu [tapes son adresse](sign-in.md#mira-cherche-ton-serveur) la première fois.
- **Parler toutes les langues.** Mira est en anglais et en français.

## Ce que personne n’a encore essayé

Mira sert pour de vrai sur Windows, Mac et iPhone, et des tests automatiques vérifient chaque changement. Mais à notre connaissance, personne n’a encore essayé ce qui suit. C’est fait pour marcher ; une surprise reste possible.

- Un film HDR10 ou Dolby Vision sur un écran HDR.
- Un ampli ou une barre de son qui décode le Dolby et le DTS, et plus de deux enceintes.
- Plusieurs écrans.
- [Le mode canapé](settings.md#mode-canape) sur une télé, manette en main.
- Un iPad.
- Windows 10, et un PC à processeur ARM (Snapdragon).
- Un lecteur d’écran : le Narrateur ou VoiceOver.
- Une vraie bibliothèque de milliers de films. Les tests en utilisent une inventée, de 5 000 films et 500 séries.

> [!TIP]
> L’un d’eux marche chez toi, ou ne marche pas ? Dis-le sur [Discord](https://discord.miracinema.app) ou [GitHub](https://github.com/sasou-web/Mira/issues/new/choose), et la liste raccourcit.
