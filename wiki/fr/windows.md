---
title: Installer sur Windows
short: Windows
description: Télécharger Mira pour Windows, passer SmartScreen, ajouter le moteur vidéo et garder Mira à jour.
platforms: Windows 10, Windows 11
---

## Télécharger

La [dernière version](https://github.com/sasou-web/Mira/releases/latest) propose trois fichiers pour Windows. Un seul suffit.

| Fichier | Pour |
| --- | --- |
| [Installateur](https://github.com/sasou-web/Mira/releases/download/v__VERSION__/Mira-__VERSION__-win-x64-setup.exe) | La plupart des gens. Installe Mira pour ton compte Windows seulement, sans droits d’administrateur, avec un raccourci dans le menu Démarrer. |
| [Portable](https://github.com/sasou-web/Mira/releases/download/v__VERSION__/Mira-__VERSION__-win-x64-portable.exe) | Un seul fichier qui se lance tel quel. Range-le dans un dossier à lui, comme `Documents\Mira` : il crée son dossier `data` à côté de lui. |
| [Zip](https://github.com/sasou-web/Mira/releases/download/v__VERSION__/Mira-__VERSION__-win-x64.zip) | Le dossier complet de l’application. Extrais tout le dossier `Mira` là où tu peux écrire, jamais seulement `Mira.exe`. |

Le runtime .NET est inclus : il n’y a rien d’autre à installer.

L’installateur tient en une page : coche un raccourci sur le Bureau si tu en veux un, ou **Changer…** de dossier, puis **Installer** et **Ouvrir Mira**. {since 1.0.0}

## Avec winget

Si tu aimes la ligne de commande, une ligne dans le **Terminal** ou PowerShell remplace le téléchargement :

```powershell
winget install sasou-web.Mira
```

[winget](https://learn.microsoft.com/fr-fr/windows/package-manager/winget/) est le gestionnaire de paquets de Microsoft, déjà présent sur Windows 11 et la plupart des PC sous Windows 10. Il prend le même installateur dans la version publiée et vérifie son SHA-256 avant de le lancer. Une nouvelle version peut mettre quelques jours à arriver dans winget : Mira ne l’attend pas et [se met à jour seul](#mises-a-jour). `winget uninstall sasou-web.Mira` l’enlève et garde tes réglages.

## Si Edge retient le téléchargement

Microsoft Edge peut retenir le fichier : « Mira-…-setup.exe n’est pas couramment téléchargé ». Là aussi, c’est la signature qui manque, pas un problème dans le fichier. Chrome et Firefox ne demandent rien.

1. Dans la liste **Téléchargements** d’Edge, passe la souris sur le fichier, puis choisis **…** → **Conserver**.
2. Dans la fenêtre qui s’ouvre, ouvre la flèche à côté de **Supprimer** (**Afficher plus** dans certaines versions) et choisis **Conserver quand même**.
3. De retour dans la liste : **Ouvrir un fichier**.

## Passer SmartScreen

Les fichiers Windows de Mira ne sont pas encore signés : Windows SmartScreen peut dire « Windows a protégé votre ordinateur ». Clique sur **Informations complémentaires**, puis **Exécuter quand même**. Tu peux d’abord vérifier que ton fichier est bien celui publié : chaque fichier a son `.sha256` à côté de lui dans la version.

```powershell
Get-FileHash .\Mira-__VERSION__-win-x64-setup.exe -Algorithm SHA256
```

La valeur doit être celle du fichier `.sha256`. D’autres façons de vérifier, et pourquoi Windows prévient : [Vérifier ton téléchargement](verify.md).

## Si le Contrôle intelligent des applications bloque Mira

Certains PC sous Windows 11 ont une deuxième protection, le **Contrôle intelligent des applications** (Smart App Control). Il bloque les apps qui ne sont pas signées et que Microsoft ne connaît pas encore, sans bouton **Exécuter quand même** : [Microsoft ne propose aucun moyen de laisser passer une seule app](https://support.microsoft.com/topic/what-is-smart-app-control-285ea03d-fa88-4d56-882e-6698afdb7003). Il peut bloquer Mira la première fois, ou une de ses mises à jour plus tard.

Pour savoir s’il est allumé chez toi : **Sécurité Windows → Contrôle des applications et du navigateur → Paramètres du Contrôle intelligent des applications**. En mode **Évaluation**, il observe et ne bloque rien.

Tu as alors deux choix :

- **Le laisser allumé** et utiliser Mira sur un autre appareil : un Mac, un iPhone ou un PC qui ne l’a pas.
- **L’éteindre.** Ça baisse la protection de tout le PC, pour toutes les apps, pas seulement pour Mira, et les versions plus anciennes de Windows ne savent pas le rallumer sans réinitialiser le PC. Ne le fais que si tu l’acceptes.

## Premier lancement

1. Ouvre Mira. La première fois, un écran de bienvenue explique ce que font Jellyfin et Mira.
2. Mira cherche Jellyfin sur ce PC, sur le réseau de la maison et sur tes appareils Tailscale, et remplit l’adresse trouvée. Entre ton nom d’utilisateur et ton mot de passe Jellyfin, puis **Se connecter**. Plus de détails dans [Se connecter à Jellyfin](sign-in.md).
3. Pas encore de Jellyfin ? Choisis **Installer Jellyfin**. Voir [Préparer Jellyfin](jellyfin.md).

## Le moteur vidéo

Mira lit avec mpv. Son moteur (31 Mo) n’est pas dans les fichiers de Mira : Mira télécharge une version précise des builds Windows de mpv sur SourceForge et vérifie son SHA-256 avant de s’en servir.

- Avec l’installateur, laisse cochée **Télécharger le moteur vidéo mpv**.
- Sinon, Mira le propose à la première lecture, ou dans **Réglages → Lecture & sous-titres → Image et son → Moteur vidéo**.
- Mira se sert de son propre moteur, même si mpv.net ou Jellyfin MPV Shim est sur le PC : le leur ne sert qu’en attendant celui de Mira. Tu peux aussi choisir une autre `libmpv-2.dll` 64 bits au même endroit.

## Mises à jour

Mira se met à jour seul. Quelques secondes après son ouverture, puis toutes les 6 heures, il demande à GitHub s’il existe une nouvelle version, la télécharge en arrière-plan, vérifie qu’elle est signée par Mira avec la taille et le SHA-256 annoncés, et l’installe quand tu fermes Mira. **Redémarrer**, dans l’avis, l’installe tout de suite.

Pour arrêter la recherche automatique, désactive **Réglages → Général → Mettre à jour automatiquement**. Le bouton **Rechercher** reste là.

Tes réglages et ta session sont dans le dossier `data`, qu’une mise à jour ne touche jamais.

## Mira près de l’horloge

Sur le PC où tourne Jellyfin, Mira travaille aussi pour tes autres appareils : il suit tes séries, télécharge et range ta bibliothèque. Quand il a ce travail à faire, fermer sa fenêtre le range près de l’horloge, dans la barre des tâches, au lieu de l’arrêter.

- Clique sur son icône pour retrouver la fenêtre. Un clic droit donne les commandes de lecture et **Quitter Mira**, qui le ferme vraiment.
- Une mise à jour prête s’installe toute seule après quelques minutes près de l’horloge, quand rien ne joue.
- **Réglages → Général → Ouvrir Mira au démarrage du PC** l’y ramène après un redémarrage, sans fenêtre.

## Désinstaller

**Paramètres → Applications → Mira**. Le désinstallateur demande avant d’effacer tes données (non par défaut), puis liste ce qui reste sur le PC : Jellyfin si Mira l’a installé, la règle de pare-feu « Mira - Jellyfin », et le droit de lecture de Jellyfin sur tes dossiers de vidéos. {until 1.0.0}

**Paramètres → Applications → Mira**. Le désinstallateur ferme Mira s’il est ouvert, et la page que ce PC avait ouverte à Internet pour tes liens d’invités : ces liens ne marchent plus. Il demande avant d’effacer tes données (non par défaut), puis liste ce qui reste sur le PC et comment l’enlever : Jellyfin si Mira l’a installé, la règle de pare-feu « Mira - Jellyfin », le droit de lecture de Jellyfin sur tes dossiers de vidéos, la surveillance des disques et qBittorrent. {since 1.0.0}
