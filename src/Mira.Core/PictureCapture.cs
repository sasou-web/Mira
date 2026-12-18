using System.Globalization;
using System.Text;
using static Mira.Core.Lang;

namespace Mira.Core;

/// <summary>
/// The picture kept (Ctrl+S, ⌘S, the right click on the picture) and the step of one frame (comma and full stop on a
/// QWERTY, comma and semicolon on an AZERTY: the keys' place, not their character), shared by Windows and the Mac. The
/// picture is the file's own, at its own size, without the controls, with the subtitles when they show: mpv's
/// « screenshot-to-file … subtitles ». It goes into Pictures › Mira as a PNG and onto the clipboard.
/// </summary>
public static class PictureCapture
{
    /// <summary>The folder of the pictures kept: « Mira » in the person's Pictures (Images on a French system).</summary>
    public static string Folder(string pictures) => Path.Combine(pictures, "Mira");
    public static string DefaultFolder
    {
        get
        {
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrWhiteSpace(pictures)) pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
            return Folder(pictures);
        }
    }

    /// <summary>
    /// « Arcane S1E3 13-42.png », « Dune 1-12-05.png »: the title, the episode, where in it. A name Windows and the Mac both
    /// accept (no « : » nor « / »), short enough for any folder.
    /// </summary>
    public static string Name(MediaItem? item, double seconds)
    {
        var title = item is null ? "Mira" : item.DisplayTitle;
        if (item?.Type == "Episode" && item.IndexNumber is { } episode)
            title += item.ParentIndexNumber is { } season ? $" S{season}E{episode}" : $" E{episode}";
        var name = Clean(title);
        if (name.Length == 0) name = "Mira";
        if (name.Length > 80) name = name[..80].TrimEnd(' ', '.');
        return $"{name} {Clock(seconds)}.png";
    }
    /// <summary>13-42, 1-12-05: where in the title, with « - » for « : », which no file name may hold on Windows.</summary>
    public static string Clock(double seconds)
    {
        var at = TimeSpan.FromSeconds(Math.Max(0, double.IsFinite(seconds) ? seconds : 0));
        return at.TotalHours >= 1 ? string.Create(CultureInfo.InvariantCulture, $"{(int)at.TotalHours}-{at.Minutes:00}-{at.Seconds:00}") : string.Create(CultureInfo.InvariantCulture, $"{at.Minutes:00}-{at.Seconds:00}");
    }
    /// <summary>A title made fit for a file name: what Windows refuses becomes a space, the spaces are folded, no dot nor space at the end.</summary>
    public static string Clean(string text)
    {
        var built = new StringBuilder(text.Length);
        foreach (var c in text) built.Append(c < 32 || "<>:\"/\\|?*".Contains(c) ? ' ' : c);
        return string.Join(' ', built.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
    }
    /// <summary>The name, or « name (2).png », « name (3).png »… when the folder has it already (two pictures of the same second).</summary>
    public static string Unique(string folder, string name, Func<string, bool> exists)
    {
        var path = Path.Combine(folder, name);
        if (!exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(name); var extension = Path.GetExtension(name);
        for (var n = 2; n < 1000; n++)
        {
            path = Path.Combine(folder, $"{stem} ({n}){extension}");
            if (!exists(path)) return path;
        }
        return Path.Combine(folder, $"{stem} {Guid.NewGuid():N}{extension}");
    }
    /// <summary>mpv's command: the picture at the file's size, the subtitles drawn on it when they show, without Mira's controls (they are not mpv's).</summary>
    public static string[] Command(string path) => ["screenshot-to-file", path, "subtitles"];
    /// <summary>One frame forward or back. mpv pauses on it; Mira pauses first through its own pause, so that a group hears it.</summary>
    public static string[] Step(bool forward) => [forward ? "frame-step" : "frame-back-step"];
    /// <summary>
    /// How long after a step mpv's pause, read false, is still the step's and not a resume: mpv lifts its pause to show the
    /// next frame, then sets it again. Taken for a resume, it sent « Unpause » then « Pause » to the whole group at each
    /// frame, a burst of them with the key held (analysis of 2026-12-17, M2-4). « frame-step 1 seek » keeps the pause, but
    /// only from mpv 0.40 (the Linux preview's is older), and mpv calls it less reliable.
    /// </summary>
    public const int StepHoldMs = 400;
    /// <summary>Paused as far as the player and its group go: mpv's <paramref name="paused"/>, or a step under way.</summary>
    public static bool PausedThrough(bool paused, bool wasPaused, long now, long steppingUntil) => paused || wasPaused && now < steppingUntil;

    public static string Captured => L("Image copiée et enregistrée dans Images › Mira.", "Picture copied and saved in Pictures › Mira.");
    public static string SavedOnly => L("Image enregistrée dans Images › Mira (le presse-papiers n’a pas répondu).", "Picture saved in Pictures › Mira (the clipboard didn’t answer).");
    public static string Failed => L("L’image n’a pas pu être enregistrée.", "The picture couldn’t be saved.");
    public static string Show => L("Afficher", "Show");
    public static string CaptureLabel => L("Capturer l’image", "Capture the picture");
    public static string FolderLabel => L("Ouvrir le dossier des captures", "Open the captures folder");
    public static string PreviousFrame => L("Image précédente", "Previous frame");
    public static string NextFrame => L("Image suivante", "Next frame");
}
