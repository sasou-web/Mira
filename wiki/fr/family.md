---
title: Famille, profils et amis
short: Famille & amis
description: Partager ton Jellyfin avec ceux qui vivent avec toi et tes amis : un mot de passe pour le foyer, un profil chacun, des liens d’invitation.
platforms: Windows, Mac, iPhone
---

Mira donne trois façons de partager ton Jellyfin, de la plus proche à la plus lointaine. Toutes commencent dans **Réglages**, depuis le compte administrateur de Jellyfin, et demandent l’extension de Mira sur ton Jellyfin (voir [Préparer Jellyfin](jellyfin.md#preparer-le-serveur)).

## Le foyer : un mot de passe, un profil chacun

Pour ceux qui vivent avec toi.

1. **Réglages → Famille & amis → Famille → Activer le foyer**, et choisis le mot de passe du foyer.
2. Ajoute chaque personne : chacune est un **profil**, un compte Jellyfin à elle (avec sa progression et ses favoris), avec un code à 4 chiffres si tu veux.
3. Sur un nouvel appareil, Mira demande une fois le mot de passe du foyer, puis montre **Qui regarde ?** : chacun touche son profil. Ensuite, Mira s’ouvre directement sur le dernier profil utilisé sur cet appareil.

```figure hall
« Qui regarde ? » : les quatre profils du foyer, chacun avec sa photo.
1. Un profil | Un clic, et un code PIN s’il en a mis un
2. **J’ai mon propre compte** | Pour un invité qui en a un sur ton Jellyfin
3. **Quitter ce foyer** | Cet appareil redemandera le mot de passe
4. **Demander à chaque ouverture de Mira** | Pour un appareil que tout le monde partage
```

Pour faire entrer un appareil de n’importe où sans taper d’adresse, **Ajouter un appareil** fait un lien du foyer. Il marche une fois et expire après 48 heures.

Les appareils du foyer sont listés au même endroit, chacun avec **Retirer**.

### Peut télécharger

Un profil qui **Peut télécharger** a toutes les options de téléchargement (épisodes manquants, **Suivre…**, **Chercher une meilleure version**, voir [Téléchargements](downloads.md)) et peut garder des sous-titres sur Jellyfin, sans administrer Jellyfin.

### Un administrateur dans le foyer

Un administrateur peut aussi être un profil, mais seulement avec un code, pour que le mot de passe du foyer seul n’ouvre jamais ton serveur. Cinq mauvais codes bloquent un profil 5 minutes, celui d’un administrateur une heure.

> [!TIP]
> Change de profil depuis ta photo en bas de la barre de gauche, ou avec <kbd>Ctrl</kbd> + <kbd>P</kbd> (<kbd>⌘</kbd> + <kbd>P</kbd> sur Mac). Sur l’iPhone, appuie longuement sur l’onglet Réglages.

### Un appareil que tout le monde partage

Sur un appareil que plusieurs personnes utilisent, comme le PC du salon, active **Demander à chaque ouverture de Mira** en bas de **Qui regarde ?** : Mira montre alors les profils à chaque ouverture au lieu d’aller directement au dernier. Le réglage vaut pour cet appareil seulement, et il est éteint au départ.

## Les amis

**Réglages → Famille & amis → Amis** :

- **Inviter un ami…** donne à un ami un compte à lui, qui ne voit que les bibliothèques que tu choisis, puis, une fois **Loin de chez toi** réglé, fait un lien court à lui envoyer (`miracinema.app/join#…`).
- Ton ami l’ouvre sur un appareil qui a Mira : ni adresse, ni mot de passe, ni compte Tailscale. Son appareil attend ensuite que tu le **Laisser entrer** (ou **Refuser**) dans Mira. Le lien marche une fois et expire après 48 heures.

Hors de chez toi, amis et appareils du foyer passent par Tailscale : règle **Loin de chez toi** une fois avec son guide (voir [Hors de chez toi](away.md)).

## Les invités d’une party

**Ta party** est un lien qui ne change pas : qui l’ouvre arrive dans ton groupe pour regarder ensemble, même sans compte. Voir [Regarder ensemble](together.md#ton-lien-de-party).

> [!PRIVACY]
> Chaque profil et chaque ami est un compte Jellyfin ordinaire sur ton serveur. Rien ne passe par un serveur de Mira : il n’y en a pas. Le lien d’invitation porte ce dont l’appareil a besoin après le `#`, que les navigateurs n’envoient jamais à miracinema.app.
