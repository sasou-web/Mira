; Mira installer, compiled with Inno Setup 6 by tools/package.ps1:
;   ISCC.exe /DAppVersion=x.y.z /DSourceDir=<published Mira folder> /DOutputDir=<folder> installer\Mira.iss
; Installs for the current user only, without administrator rights, in %LOCALAPPDATA%\Programs\Mira:
; Mira keeps its data folder beside Mira.exe, which must stay writable. Updates install over it and keep that data.

#ifndef AppVersion
  #error Pass the version with /DAppVersion=x.y.z
#endif
#ifndef SourceDir
  #error Pass the published Mira folder with /DSourceDir=...
#endif
#ifndef OutputDir
  #define OutputDir "..\dist\packages"
#endif

[Setup]
AppId={{7D5E2C41-9B8A-4F63-A1E7-3C5B9D2F8A64}
AppName=Mira
AppVersion={#AppVersion}
AppVerName=Mira {#AppVersion}
AppPublisher=sasou-web
AppPublisherURL=https://github.com/sasou-web/Mira
AppSupportURL=https://github.com/sasou-web/Mira/issues
AppUpdatesURL=https://github.com/sasou-web/Mira/releases
AppCopyright=Copyright (c) 2026 sasou-web and Mira contributors
DefaultDirName={autopf}\Mira
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=Mira-{#AppVersion}-win-x64-setup
SetupIconFile=..\src\Mira.Desktop\Assets\mira.ico
UninstallDisplayIcon={app}\Mira.exe
UninstallDisplayName=Mira
WizardStyle=modern
; The language asked first, English or French (the one of Windows chosen by default): Mira then speaks it, until its
; settings say otherwise. An update run silently keeps the previous one (UsePreviousLanguage).
ShowLanguageDialog=yes
Compression=lzma2/max
SolidCompression=yes
; A running Mira is closed before its files are replaced (Restart Manager: Mira's SessionEnding saves the window,
; settings, volume and playback position at once, then queues the last progress report for Jellyfin).
CloseApplications=yes
; Held while Setup runs: an installed Mira started meanwhile waits for it instead of loading half-replaced files.
SetupMutex=MiraSetup
RestartApplications=no
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=Mira
; ProductVersion = the version alone, as in Mira's own files: SignPath checks it before signing (installer/signpath/installer.xml).
VersionInfoProductTextVersion={#AppVersion}
VersionInfoDescription=Mira {#AppVersion} setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[CustomMessages]
french.MiraRegister=Ajout de Mira au menu Démarrer…
english.MiraRegister=Adding Mira to the Start menu…
french.MiraDeleteData=Supprimer aussi les données de Mira (%2) ?%n%nSession Jellyfin, préférences, cache, moteur vidéo mpv et, s’ils ont été installés par Mira, Node.js et TorLink, avec le journal de TorLink.%n%nSinon, elles restent dans %1 et servent à la prochaine installation.
english.MiraDeleteData=Also delete Mira's data (%2)?%n%nJellyfin session, preferences, cache, mpv video engine and, when Mira installed them, Node.js and TorLink, with TorLink's log.%n%nOtherwise they stay in %1 for a later installation.
french.MiraLeftBehind=Mira est désinstallé. Ceci reste sur ce PC, à retirer si tu veux :%n%n%1
english.MiraLeftBehind=Mira is uninstalled. This stays on this PC, to remove if you want:%n%n%1
french.MiraLeftRule=• La règle « Mira - Jellyfin » du pare-feu de Windows, qui laisse tes appareils joindre Jellyfin : Pare-feu Windows Defender avec fonctions avancées > Règles de trafic entrant > « Mira - Jellyfin » > Supprimer.
english.MiraLeftRule=• The "Mira - Jellyfin" rule of Windows' firewall, which lets your devices reach Jellyfin: Windows Defender Firewall with Advanced Security > Inbound Rules > "Mira - Jellyfin" > Delete.
french.MiraLeftJellyfin=• Jellyfin Server, avec tes bibliothèques : Paramètres > Applications > Jellyfin Server. Si Mira a réglé son démarrage avec Windows et ses relances, ils se changent dans services.msc > Jellyfin Server. Le droit de lecture donné à Jellyfin sur Films, Séries et Animes se retire avec : icacls "<dossier>" /remove:g *S-1-5-20 /t
english.MiraLeftJellyfin=• Jellyfin Server, with your libraries: Settings > Apps > Jellyfin Server. If Mira set it to start with Windows and to restart, change that in services.msc > Jellyfin Server. The read access given to Jellyfin on your Movies, Shows and Anime folders is removed with: icacls "<folder>" /remove:g *S-1-5-20 /t
french.MiraLeftTorLink=• Les réglages, la file et les téléchargements de TorLink : %APPDATA%\torlink, %LOCALAPPDATA%\torlink et Téléchargements\torlink.
english.MiraLeftTorLink=• TorLink's settings, queue and downloads: %APPDATA%\torlink, %LOCALAPPDATA%\torlink and Downloads\torlink.
french.MiraLeftLink=• La page Mira de ce PC, encore ouverte à Internet : Tailscale n’a pas voulu la fermer. Dans PowerShell : tailscale funnel --https=443 --set-path=/Mira off
english.MiraLeftLink=• This PC's Mira page, still open to the Internet: Tailscale wouldn't close it. In PowerShell: tailscale funnel --https=443 --set-path=/Mira off
french.MiraLeftDisks=• La surveillance des disques, qui les lit toutes les 30 minutes. Dans une invite de commandes ouverte en administrateur : schtasks /Delete /TN "Mira\Disk health" /F, puis supprime le dossier %1.
english.MiraLeftDisks=• The disk health check, which reads the disks every 30 minutes. In a Command Prompt opened as administrator: schtasks /Delete /TN "Mira\Disk health" /F, then delete the folder %1.
french.MiraLeftQBittorrent=• qBittorrent, dont Mira se sert pour les trackers privés. S’il continue près de l’horloge : clic droit sur son icône, puis Quitter. Pour l’enlever : Paramètres > Applications > qBittorrent.
english.MiraLeftQBittorrent=• qBittorrent, which Mira uses for private trackers. If it goes on by the clock: right-click its icon, then Exit. To remove it: Settings > Apps > qBittorrent.
french.MiraStillOpen=Mira est encore ouvert et ne se ferme pas. Ferme-le (clic droit sur son icône près de l’horloge, puis Quitter Mira), puis réessaie.
english.MiraStillOpen=Mira is still open and isn't closing. Close it (right-click its icon by the clock, then Quit Mira), then try again.
french.MiraLeftPortable=• Les bibliothèques de Mira portable, extraites par .NET : %1 (à supprimer quand Mira portable est fermé).
english.MiraLeftPortable=• The portable Mira's libraries, extracted by .NET: %1 (delete it while the portable Mira is closed).
french.MiraEngineGroup=Lecture :
english.MiraEngineGroup=Playback:
french.MiraEngineTask=Télécharger le moteur vidéo mpv (31 Mo), nécessaire à la lecture
english.MiraEngineTask=Download the mpv video engine (31 MB), needed for playback
french.MiraEngineStatus=Téléchargement et vérification du moteur vidéo mpv…
english.MiraEngineStatus=Downloading and checking the mpv video engine…
french.MiraSizeGB=%1,%2 Go
english.MiraSizeGB=%1.%2 GB
french.MiraSizeMB=%1 Mo
english.MiraSizeMB=%1 MB

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
; Mira fetches the pinned libmpv build itself (checked by SHA-256) into data\mpv; an engine already on the PC is kept.
Name: "mpvengine"; Description: "{cm:MiraEngineTask}"; GroupDescription: "{cm:MiraEngineGroup}"

[Registry]
; Read by Mira at startup (App.UseLanguage) while its settings name no language.
Root: HKCU; Subkey: "Software\Mira"; ValueType: string; ValueName: "Language"; ValueData: "{language}"; Flags: uninsdeletevalue uninsdeletekeyifempty

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "\data,\data\*"; Flags: ignoreversion recursesubdirs createallsubdirs

[Run]
; Mira writes its own Start menu shortcut and Windows identity, as on its first launch.
Filename: "{app}\Mira.exe"; Parameters: "--register-windows"; StatusMsg: "{cm:MiraRegister}"; Flags: runhidden waituntilterminated
Filename: "{app}\Mira.exe"; Parameters: "--register-windows --shortcut ""{userdesktop}\Mira.lnk"""; Tasks: desktopicon; Flags: runhidden waituntilterminated
; A failed download does not stop Setup: Mira offers the engine again before the first playback.
Filename: "{app}\Mira.exe"; Parameters: "--install-engine"; StatusMsg: "{cm:MiraEngineStatus}"; Tasks: mpvengine; Flags: runhidden waituntilterminated
Filename: "{app}\Mira.exe"; Description: "{cm:LaunchProgram,Mira}"; Flags: nowait postinstall skipifsilent


[Code]
const
  { What Mira.exe --before-uninstall answers (Mira.Core/Leaving.cs). }
  StillOpen = 10;
  LinkOpen = 20;
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
var
  PublicLinkOpen: Boolean;

{ Automatic update started by Mira with "Redémarrer" (/SILENT /RELAUNCH=1 /FROM=x.y.z /MIRA=<its Mira.exe>): Mira reopens
  when Setup ends, installed or not (a failed or cancelled Setup restores the previous files), and reports the outcome. }
procedure DeinitializeSetup();
var
  Exe: String;
  Code: Integer;
begin
  if ExpandConstant('{param:RELAUNCH|0}') <> '1' then Exit;
  Exe := ExpandConstant('{param:MIRA|}');
  if (Exe = '') or (CompareText(ExtractFileName(Exe), 'Mira.exe') <> 0) or not FileExists(Exe) then Exit;
  { /HIDDEN=1: installed while Mira was by the clock (ClockInstall): it opens again there, without a window. }
  if ExpandConstant('{param:HIDDEN|0}') = '1' then
    Exec(Exe, '--updated-from "' + ExpandConstant('{param:FROM|0.0.0}') + '" --by-the-clock', ExtractFileDir(Exe), SW_HIDE, ewNoWait, Code)
  else
    Exec(Exe, '--updated-from "' + ExpandConstant('{param:FROM|0.0.0}') + '"', ExtractFileDir(Exe), SW_SHOWNORMAL, ewNoWait, Code);
end;

{ Removes a shortcut only when it opens this installation: a portable Mira elsewhere keeps its own. }
procedure RemoveShortcutIfOurs(const Path: String);
var
  Shell, Link: Variant;
begin
  if not FileExists(Path) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(Path);
    if CompareText(Link.TargetPath, ExpandConstant('{app}\Mira.exe')) = 0 then
      DeleteFile(Path);
  except
  end;
end;

{ Size of a folder and everything in it, in KB (up to 2 TB); links to other folders are not followed. }
function FolderKB(const Path: String): Integer;
var
  FindRec: TFindRec;
begin
  Result := 0;
  if FindFirst(Path + '\*', FindRec) then
  try
    repeat
      if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
      begin
        if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then
        begin
          if FindRec.Attributes and $400 = 0 then
            Result := Result + FolderKB(Path + '\' + FindRec.Name);
        end
        else
          Result := Result + Integer(FindRec.SizeLow div 1024) + Integer(FindRec.SizeHigh) * 4194304;
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

function SizeText(const KB: Integer): String;
begin
  if KB >= 1048576 then
    Result := FmtMessage(CustomMessage('MiraSizeGB'), [IntToStr(KB div 1048576), IntToStr((KB mod 1048576) * 10 div 1048576)])
  else if KB >= 1024 then
    Result := FmtMessage(CustomMessage('MiraSizeMB'), [IntToStr(KB div 1024)])
  else
    Result := FmtMessage(CustomMessage('MiraSizeMB'), ['1']);
end;

{ What Mira set up outside its folder, or what it used, and that this uninstaller cannot remove: said, with the way. }
function LeftBehind(const QBittorrentUsed: Boolean): String;
var
  Code: Integer;
  Temp: String;
  FindRec: TFindRec;
begin
  Result := '';
  if Exec(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall show rule name="Mira - Jellyfin"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
    Result := Result + CustomMessage('MiraLeftRule') + #13#10#13#10;
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\JellyfinServer') or RegKeyExists(HKLM32, 'Software\Jellyfin\Server') then
    Result := Result + CustomMessage('MiraLeftJellyfin') + #13#10#13#10;
  if PublicLinkOpen then
    Result := Result + CustomMessage('MiraLeftLink') + #13#10#13#10;
  if DirExists(ExpandConstant('{commonpf64}\Mira\Disk health')) then
    Result := Result + FmtMessage(CustomMessage('MiraLeftDisks'), [ExpandConstant('{commonpf64}\Mira\Disk health')]) + #13#10#13#10;
  if QBittorrentUsed and (RegKeyExists(HKLM64, 'Software\qBittorrent') or RegKeyExists(HKLM32, 'Software\qBittorrent') or FileExists(ExpandConstant('{commonpf64}\qBittorrent\qbittorrent.exe'))) then
    Result := Result + CustomMessage('MiraLeftQBittorrent') + #13#10#13#10;
  if DirExists(ExpandConstant('{userappdata}\torlink')) or DirExists(ExpandConstant('{localappdata}\torlink')) then
    Result := Result + CustomMessage('MiraLeftTorLink') + #13#10#13#10;
  Temp := GetEnv('TEMP') + '\.net';
  if FindFirst(Temp + '\Mira*', FindRec) then
  try
    repeat
      if FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then
        Result := Result + FmtMessage(CustomMessage('MiraLeftPortable'), [Temp + '\' + FindRec.Name]) + #13#10#13#10;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

{ Before anything goes: Mira, open by the clock most often, leaves as with its « Quit Mira », and the public link it opened
  with Tailscale closes. It ran on from deleted files before, and wrote its start at sign-in again. Not AppMutex: Setup
  tests it too, before it closes Mira, and an automatic update would give up without a word. }
procedure LeaveMira();
var
  Exe: String;
  Code: Integer;
begin
  Exe := ExpandConstant('{app}\Mira.exe');
  while True do
  begin
    if not FileExists(Exe) then Exit;
    if not Exec(Exe, '--before-uninstall', ExtractFileDir(Exe), SW_HIDE, ewWaitUntilTerminated, Code) then Exit;
    if Code <> StillOpen then Break;
    { Nothing is removed yet: the uninstaller stops there, Mira stays whole. }
    if UninstallSilent then Abort;
    if MsgBox(CustomMessage('MiraStillOpen'), mbError, MB_RETRYCANCEL) <> IDRETRY then Abort;
  end;
  PublicLinkOpen := Code = LinkOpen;
end;

{ The qBittorrent running on Mira's own profile (its command line names it), never another one: ended before that profile is deleted. }
procedure StopQBittorrent(const Data: String);
var
  Locator, Service, Found, One: Variant;
  Line: String;
  I, Ended: Integer;
begin
  Ended := 0;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Service := Locator.ConnectServer('.', 'root\cimv2');
    Found := Service.ExecQuery('SELECT * FROM Win32_Process WHERE Name = ''qbittorrent.exe''');
    for I := 0 to Found.Count - 1 do
    begin
      One := Found.ItemIndex(I);
      Line := '';
      if not VarIsNull(One.CommandLine) then Line := One.CommandLine;
      if Pos(Lowercase('--profile=' + Data + '\'), Lowercase(Line)) > 0 then
      begin
        One.Terminate();
        Ended := Ended + 1;
      end;
    end;
  except
  end;
  if Ended > 0 then Sleep(1500);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Icon, Command, Data, Left: String;
  QBittorrentUsed: Boolean;
begin
  if CurUninstallStep = usAppMutexCheck then
    LeaveMira();
  if CurUninstallStep = usUninstall then
  begin
    { Mira at sign-in, while the value still starts this installation. }
    if RegQueryStringValue(HKCU, RunKey, 'Mira', Command) then
      if Pos(Lowercase('"' + ExpandConstant('{app}\')), Lowercase(Command)) = 1 then
        RegDeleteValue(HKCU, RunKey, 'Mira');
    RemoveShortcutIfOurs(ExpandConstant('{userprograms}\Mira.lnk'));
    RemoveShortcutIfOurs(ExpandConstant('{userdesktop}\Mira.lnk'));
    { The Shell identity is removed only while it still names this installation's icon. }
    if RegQueryStringValue(HKCU, 'Software\Classes\AppUserModelId\Mira.Desktop', 'IconUri', Icon) then
      if Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Icon)) = 1 then
        RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\AppUserModelId\Mira.Desktop');
    { mira:// links likewise, while they still open this installation's Mira.exe. }
    if RegQueryStringValue(HKCU, 'Software\Classes\mira\shell\open\command', '', Command) then
      if Pos(Lowercase('"' + ExpandConstant('{app}\')), Lowercase(Command)) = 1 then
        RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\mira');
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    { Kept unless the user asks otherwise; a silent uninstall never deletes it. }
    Data := ExpandConstant('{app}\data');
    QBittorrentUsed := DirExists(Data + '\qbittorrent');
    if DirExists(Data) and (not UninstallSilent) then
      if MsgBox(FmtMessage(CustomMessage('MiraDeleteData'), [Data, SizeText(FolderKB(Data))]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        if QBittorrentUsed then StopQBittorrent(Data);
        DelTree(Data, True, True, True);
      end;
    if not UninstallSilent then
    begin
      Left := LeftBehind(QBittorrentUsed);
      if Left <> '' then
        MsgBox(FmtMessage(CustomMessage('MiraLeftBehind'), [Trim(Left)]), mbInformation, MB_OK);
    end;
  end;
end;
