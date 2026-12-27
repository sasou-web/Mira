; What Mira's installer and uninstaller say in French, over Inno Setup's own translation (compiler:Languages\French.isl,
; read first: installer/Mira.iss, [Languages]): the same sentences, to someone called "tu", as everywhere in Mira. Every
; message of that translation that says "vous" is here, even one Mira's installer never shows; the test "Installateur"
; (tests/Mira.Core.Tests/InstallerTests.cs) refuses a "vous" here, and tools/package.ps1 one left in the compiler's file.

[Messages]
SetupLdrStartupMessage=%1 va s’installer. On continue ?
SetupFileMissing=Il manque le fichier %1 dans le dossier d’installation. Télécharge à nouveau l’installateur.
SetupFileCorrupt=Les fichiers de l’installateur sont abîmés. Télécharge-le à nouveau.
SetupFileCorruptOrWrongVer=Les fichiers de l’installateur sont abîmés, ou ne vont pas avec cette version. Télécharge-le à nouveau.
WindowsVersionNotSupported=Ce programme ne fonctionne pas avec la version de Windows de ton PC.
AdminPrivilegesRequired=Il te faut les droits d’administrateur de ce PC pour installer ce programme.
PowerUserPrivilegesRequired=Il te faut les droits d’administrateur de ce PC, ou faire partie du groupe « Utilisateurs avec pouvoir », pour installer ce programme.
SetupAppRunningError=%1 est ouvert.%n%nFerme toutes ses fenêtres, puis clique sur OK pour continuer, ou sur Annuler pour arrêter l’installation.
UninstallAppRunningError=%1 est ouvert.%n%nFerme toutes ses fenêtres, puis clique sur OK pour continuer, ou sur Annuler pour arrêter la désinstallation.
PrivilegesRequiredOverrideInstruction=Choisis le mode d’installation
PrivilegesRequiredOverrideText1=%1 peut s’installer pour tous les utilisateurs (avec les droits d’administrateur), ou seulement pour toi.
PrivilegesRequiredOverrideText2=%1 peut s’installer seulement pour toi, ou pour tous les utilisateurs (avec les droits d’administrateur).
ExitSetupMessage=L’installation n’est pas terminée. Si tu quittes maintenant, rien ne sera installé.%n%nTu pourras relancer l’installateur plus tard.%n%nQuitter l’installation ?
SelectLanguageLabel=Choisis la langue de l’installation. Mira la parlera aussi.
ClickNext=Clique sur Suivant pour continuer, ou sur Annuler pour quitter l’installation.
BrowseDialogLabel=Choisis un dossier, puis clique sur OK.
WelcomeLabel2=[name/ver] va s’installer sur ton PC.
PasswordLabel3=Tape le mot de passe (attention aux majuscules et aux minuscules), puis clique sur Suivant.
IncorrectPassword=Ce n’est pas le bon mot de passe. Réessaie.
LicenseLabel=Lis ces informations importantes avant de continuer.
LicenseLabel3=Lis ce contrat de licence. Il faut en accepter tous les termes pour continuer l’installation.
InfoBeforeLabel=Lis ces informations importantes avant de continuer.
InfoBeforeClickLabel=Pour continuer, clique sur Suivant.
InfoAfterLabel=Lis ces informations importantes avant de continuer.
InfoAfterClickLabel=Pour continuer, clique sur Suivant.
UserInfoDesc=Tes informations.
UserInfoNameRequired=Il faut au moins un nom.
SelectDirBrowseLabel=Pour continuer, clique sur Suivant. Pour un autre dossier, clique sur Parcourir.
InvalidPath=Il faut un chemin complet, avec sa lettre de lecteur, par exemple :%n%nC:\APP%n%nou un chemin réseau de cette forme :%n%n\\serveur\partage
InvalidDrive=Le lecteur ou l’emplacement réseau choisi n’existe pas ou ne répond pas. Choisis-en un autre.
DiskSpaceWarning=Il faut au moins %1 Ko libres pour l’installation, mais le lecteur choisi n’a que %2 Ko libres.%n%nContinuer quand même ?
DirExists=Le dossier :%n%n%1%n%nexiste déjà. Installer dans ce dossier quand même ?
DirDoesntExist=Le dossier :%n%n%1%n%nn’existe pas. Le créer ?
SelectComponentsDesc=Que faut-il installer ?
SelectComponentsLabel2=Coche ce que tu veux installer, décoche le reste, puis clique sur Suivant.
NoUninstallWarning=Ces éléments sont déjà installés sur ce PC :%n%n%1%n%nLes décocher ne les désinstallera pas.%n%nContinuer quand même ?
SelectTasksLabel2=Coche ce que tu veux en plus pendant l’installation de [name], puis clique sur Suivant.
SelectStartMenuFolderBrowseLabel=Pour continuer, clique sur Suivant. Pour un autre dossier du menu Démarrer, clique sur Parcourir.
MustEnterGroupName=Il faut un nom de dossier du menu Démarrer.
ReadyLabel1=Tout est prêt pour installer [name] sur ton PC.
ReadyLabel2a=Clique sur Installer pour commencer, ou sur Précédent pour changer un choix.
ReadyLabel2b=Clique sur Installer pour commencer.
StopDownload=Arrêter le téléchargement ?
StopExtraction=Arrêter l’extraction ?
PreparingDesc=L’installation de [name] sur ton PC se prépare.
PreviousInstallNotCompleted=L’installation ou la désinstallation d’un autre programme n’est pas terminée. Redémarre ton PC pour la finir.%n%nEnsuite, relance cet installateur pour installer [name].
CannotContinue=L’installation ne peut pas continuer. Clique sur Annuler pour quitter.
ApplicationsFound=Ces applications se servent de fichiers à mettre à jour. Le plus simple est de laisser l’installateur les fermer.
ApplicationsFound2=Ces applications se servent de fichiers à mettre à jour. Le plus simple est de laisser l’installateur les fermer ; il essaiera de les rouvrir à la fin.
ErrorCloseApplications=L’installateur n’a pas pu fermer toutes les applications. Ferme toi-même celles qui se servent des fichiers à mettre à jour, puis continue.
PrepareToInstallNeedsRestart=Il faut redémarrer ton PC. Ensuite, relance cet installateur pour finir d’installer [name].%n%nRedémarrer maintenant ?
StatusClosingApplications=Fermeture des applications…
StatusRestartingApplications=Réouverture des applications…
InstallingLabel=[name] s’installe sur ton PC.
FinishedLabelNoIcons=[name] est installé sur ton PC.
FinishedLabel=[name] est installé sur ton PC. Il s’ouvre depuis le menu Démarrer.
ClickFinish=Clique sur Terminer pour quitter l’installation.
FinishedRestartLabel=Il faut redémarrer ton PC pour finir d’installer [name].%n%nRedémarrer maintenant ?
FinishedRestartMessage=Il faut redémarrer ton PC pour finir d’installer [name].%n%nRedémarrer maintenant ?
SelectDiskLabel2=Insère le disque %1, puis clique sur OK.%n%nSi ses fichiers sont dans un autre dossier que celui-ci, tape le bon chemin ou clique sur Parcourir.
FileNotInDir2=Le fichier « %1 » n’est pas dans « %2 ». Insère le bon disque ou choisis un autre dossier.
SelectDirectoryLabel=Indique où se trouve le disque suivant.
SetupAborted=L’installation n’est pas terminée.%n%nCorrige le problème, puis relance l’installateur.
AbortRetryIgnoreSelectAction=Choisis une action
RetryCancelSelectAction=Choisis une action
FileExistsSelectAction=Choisis une action
ExistingFileNewerSelectAction=Choisis une action
ErrorRestartingComputer=L’installateur n’a pas pu redémarrer ton PC. Redémarre-le toi-même.
ConfirmUninstall=Désinstaller %1 et tout ce qui va avec ?
UninstallStatusLabel=%1 se désinstalle de ton PC.
UninstalledAll=%1 est désinstallé.
UninstalledMost=%1 est désinstallé.%n%nCertains éléments n’ont pas pu être supprimés. Tu peux le faire toi-même.
UninstalledAndNeedsRestart=Il faut redémarrer ton PC pour finir de désinstaller %1.%n%nRedémarrer maintenant ?
ConfirmDeleteSharedFile2=Windows indique que ce fichier partagé ne sert plus à aucun programme. Le supprimer ?%n%nSi un programme s’en sert encore, il pourrait ne plus bien fonctionner. Dans le doute, choisis Non : le garder ne pose aucun problème.

[CustomMessages]
AddonHostProgramNotFound=%1 n’est pas dans le dossier choisi.%n%nContinuer quand même ?
CreateDesktopIcon=Créer un raccourci sur le &Bureau
AdditionalIcons=Raccourcis :
LaunchProgram=Ouvrir %1
