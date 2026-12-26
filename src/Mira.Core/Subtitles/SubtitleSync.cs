using System.Numerics;

namespace Mira.Core.Subtitles;

/// <summary>
/// What aligning a subtitle file on its video found: shift and speed to apply to its times (time × Ratio + Shift),
/// how much of its lines then fall on speech (Fit, 0 to 1, and FitBefore, as fetched), and how far the best position
/// stands above all the others tried (Confidence, in standard deviations). Confident: Mira may apply it, and may take a
/// subtitle that was only worth taking once aligned (<see cref="MatchVerdict.IfSynced"/>).
/// </summary>
public sealed record SubtitleSync(TimeSpan Shift, double Ratio, double Fit, double FitBefore, double Confidence, bool Confident)
{
    /// <summary>The share of the reference that is speech (what chance would give a line); for the answer's diagnostics.</summary>
    public double Chance { get; init; }
    /// <summary>What <see cref="SubtitleAlign.StartGap"/> added to the shift found by the correlation.</summary>
    public TimeSpan Gap { get; init; }
    /// <summary>How many halves of the lines found the same place on their own (0 to 2, -1: too few lines); for the diagnostics and the verdict.</summary>
    public int Halves { get; init; }
    /// <summary>Whether applying it changes anything worth changing (more than a frame of the reference, or another speed).</summary>
    public bool Changes => Confident && (Math.Abs(Shift.TotalMilliseconds) >= SubtitleAlign.FrameMs * 2 || Ratio != 1);
    /// <summary>Where a time of the file goes once applied (time × Ratio + Shift), to the millisecond.</summary>
    public TimeSpan At(TimeSpan time) => TimeSpan.FromMilliseconds(Math.Round(time.TotalMilliseconds * Ratio + Shift.TotalMilliseconds));
}

/// <summary>
/// Aligns subtitles on a reference of when people speak in the video: another subtitle track of the file (any
/// language: the lines fall at the same moments), or its audio, where speech is told from silence and noise by its
/// energy (<see cref="SpeechDetector"/>). Both become one value per <see cref="FrameMs"/> ms; the subtitles' own lines,
/// at each speed a release may have been made for (<see cref="Ratios"/>), are slid along the reference, and the
/// position where most of their lines fall on speech wins (a cross-correlation, computed by FFT). The method of
/// ffsubsync and alass, written for Mira. Never anything from the network: the video's own file only.
/// </summary>
public static class SubtitleAlign
{
    public const int FrameMs = 20;
    /// <summary>Furthest a file is moved: further is another cut or another file, not a shift.</summary>
    public static readonly TimeSpan MaxShift = TimeSpan.FromSeconds(90);
    /// <summary>The speeds a release is made at, paired: a subtitle for a 25 fps release (PAL) on a 23.976 fps file, and the other ways.</summary>
    public static readonly double[] Ratios = [1, 25 / 23.976, 23.976 / 25, 24 / 23.976, 23.976 / 24, 25 / 24.0, 24 / 25.0];
    /// <summary>
    /// The best position must stand this many standard deviations above the others: one clear peak, not a plateau.
    /// Measured on synthesized French speech over music and noise: about 7 for the right file at any shift or speed,
    /// about 3.5 for the lines of another episode.
    /// </summary>
    public const double MinConfidence = 5;
    /// <summary>
    /// And its lines must then fall on speech this many times more than chance would put them (the share of the film
    /// that is speech): about 2 for the right file, 1.2 for another episode.
    /// </summary>
    public const double MinLift = 1.5;
    /// <summary>
    /// Or, where speech fills most of the reference, its lines must fall this far between chance and every line on speech
    /// ((fit − chance) / (1 − chance)). A reference that is another subtitle track of a talkative episode covers two
    /// thirds of the time or more, where the lift cannot reach <see cref="MinLift"/> even when every line lands on
    /// one (Haikyu!! on the Dell, 2026-12-07: the right shift, confidence 8, refused).
    /// </summary>
    public const double MinGain = 0.6;
    /// <summary>
    /// Where both halves of the lines agree (<see cref="Halves"/>), a lower peak is enough; at <see cref="MinConfidence"/>,
    /// one half agreeing is. Measured on 14 real titles on the Dell (2026-12-07, tools/sync-lab): the right shift came at
    /// 2 to 10 from the audio, never accepted by the lift (music and sound effects heard as speech: 75 to 97 % of the
    /// time); another title's lines peaked at 3.9 at most, never with both halves agreeing.
    /// </summary>
    public const double MinAgreedConfidence = 3;
    public const double MinAgreedGain = 0.15;
    /// <summary>Each half needs this many lines; they agree within this many frames (0.3 s).</summary>
    public const int HalfLines = 12;
    public const int HalfAgreement = 15;
    /// <summary>
    /// A track inside the video is timed for that video: its answer near zero (within this) needs less (<see cref="Align"/>'s
    /// <c>own</c>). Haikyu!! S2E6 on the Dell (2026-12-10): the English track inside the file, aligned on the sound (its only
    /// other track is « Signs/Songs »), found +0.1 s, the right answer, at confidence 4.3 with one half agreeing, refused;
    /// the player kept the −40 s set by hand.
    /// </summary>
    public static readonly TimeSpan OwnTrackShift = TimeSpan.FromMilliseconds(500);
    /// <summary>A line shorter than this is not dialogue: a sign drawn frame by frame, a karaoke syllable.</summary>
    public static readonly TimeSpan ShortestLine = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The lines that stand for dialogue, for aligning: typesetting left out (anime fansubs draw a sign over the picture
    /// as hundreds of lines a frame long, or as vector drawings; Attack on Titan's track on the Dell, 2026-12-07: 4,799
    /// lines, over 4 MB), and a line cut in pieces (the same text again within a tenth of a second, or the same text at
    /// the same time on several layers) made one again.
    /// </summary>
    public static List<SubtitleCue> Dialogue(IReadOnlyList<SubtitleCue> cues)
    {
        var lines = new List<SubtitleCue>();
        foreach (var cue in cues.Where(c => c.End > c.Start && !Drawing(c.Text)).OrderBy(c => c.Start))
        {
            var text = cue.Text.Trim();
            var same = lines.FindLastIndex(l => l.Text.Trim() == text && cue.Start - l.End <= TimeSpan.FromMilliseconds(100) && cue.Start >= l.Start);
            if (same >= 0) { if (cue.End > lines[same].End) lines[same] = lines[same] with { End = cue.End }; }
            else lines.Add(cue);
        }
        return lines.Where(l => l.End - l.Start >= ShortestLine && l.Text.Any(char.IsLetterOrDigit)).ToList();
    }

    /// <summary>
    /// A track named for its signs and songs only (« Signs &amp; Songs », « Songs », « Forced », « Karaoke », « Panneaux »,
    /// « Forcés »): no dialogue to align on, nor to start a title with (<see cref="StartSubtitles"/>).
    /// </summary>
    public static bool SignsOnly(string? title) =>
        title is not null && System.Text.RegularExpressions.Regex.IsMatch(title, @"\b(signs?|songs?|forced|karaok[eé]|s\s*&\s*s|lyrics|panneaux|chansons?|forc(és?|ées?|es))\b", AnyCase)
        && !System.Text.RegularExpressions.Regex.IsMatch(title, @"\b(full|dialogues?|complete|complets?|int[eé]grale?s?)\b", AnyCase);
    /// <summary>Capitals or not, whatever the computer's language: in Turkish, « SIGNS » is not « signs ».</summary>
    private const System.Text.RegularExpressions.RegexOptions AnyCase = System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant;

    /// <summary>An ASS vector drawing left as text once its tags are gone (« m 0 0 l 100 0 100 50 »): no words in it.</summary>
    private static bool Drawing(string text)
    {
        var t = text.Trim();
        return t.Length > 2 && (t[0] == 'm' || t[0] == 'n') && t[1] == ' ' && t.All(c => c is ' ' or '-' or '.' or 'm' or 'n' or 'l' or 'b' or 's' or 'p' or 'c' || char.IsDigit(c));
    }

    /// <summary>The frames of a duration.</summary>
    public static int Frames(TimeSpan duration) => (int)Math.Ceiling(duration.TotalMilliseconds / FrameMs);

    /// <summary>
    /// When the lines are on screen, one value per frame (1 during a line), at a speed and shift; the first frame at
    /// <paramref name="start"/> of the video (a stretch of it: <see cref="Align"/>).
    /// </summary>
    public static float[] Lines(IReadOnlyList<SubtitleCue> cues, int frames, double ratio = 1, TimeSpan shift = default, TimeSpan start = default)
    {
        var lines = new float[frames];
        var offset = shift.TotalMilliseconds - start.TotalMilliseconds;
        foreach (var cue in cues)
        {
            var from = (int)Math.Round((cue.Start.TotalMilliseconds * ratio + offset) / FrameMs);
            var to = (int)Math.Round((cue.End.TotalMilliseconds * ratio + offset) / FrameMs);
            for (var i = Math.Max(0, from); i < Math.Min(frames, to); i++) lines[i] = 1;
        }
        return lines;
    }

    /// <summary>
    /// Where the subtitles fit the reference best (see the class). Null when either has nothing to align (no line, no
    /// speech). The reference is as long as the video, or a stretch of it from <paramref name="start"/> (asked from the
    /// player: a few minutes around where it is, quicker to read); shift and speed are the whole file's either way.
    /// </summary>
    /// <param name="audio">The reference is speech heard (its starts are where words start); false for another subtitle
    /// track, whose lines are slid on whole lines already (<see cref="StartGap"/> left out).</param>
    /// <param name="own">The lines are a track inside the video (<see cref="OwnTrackShift"/>).</param>
    public static SubtitleSync? Align(float[] reference, IReadOnlyList<SubtitleCue> cues, TimeSpan start = default, bool audio = true, bool own = false)
    {
        // A stretch: only the lines that may land in it, at any speed and shift tried (Refine counts its share of them).
        if (start > TimeSpan.Zero)
        {
            double from = start.TotalMilliseconds - MaxShift.TotalMilliseconds, to = start.TotalMilliseconds + reference.Length * (double)FrameMs + MaxShift.TotalMilliseconds;
            cues = cues.Where(c => c.End.TotalMilliseconds * Ratios.Max() >= from && c.Start.TotalMilliseconds * Ratios.Min() <= to).ToList();
        }
        if (cues.Count == 0 || reference.Length == 0) return null;
        var speech = reference.Sum();
        if (speech <= 0) return null;
        var max = Math.Min(Frames(MaxShift), reference.Length);
        var size = (int)BitOperations.RoundUpToPowerOf2((uint)(reference.Length + max + 1));
        // The reference less its mean: a position counts the lines on speech beyond what chance would give.
        var mean = speech / reference.Length;
        var spectrum = new Complex[size];
        for (var i = 0; i < reference.Length; i++) spectrum[i] = reference[i] - mean;
        Fft(spectrum, false);

        var before = Fit(reference, Lines(cues, reference.Length, start: start));
        // Where the lines fit the reference best, and how far above the other positions (in standard deviations).
        (int Top, double Value, double Confidence)? Peak(float[] lines)
        {
            if (lines.Sum() <= 0) return null;
            var other = new Complex[size];
            for (var i = 0; i < lines.Length; i++) other[i] = lines[i];
            Fft(other, false);
            for (var i = 0; i < size; i++) other[i] = spectrum[i] * Complex.Conjugate(other[i]);
            Fft(other, true);
            // other[k] = Σ reference'[i + k] · lines[i]: the lines moved k frames later (k < 0: earlier, at size + k).
            double Value(int k) => other[k >= 0 ? k : size + k].Real;
            var top = 0; var topValue = double.MinValue; double sum = 0, squares = 0; var count = 0;
            for (var k = -max; k <= max; k++)
            {
                var v = Value(k);
                sum += v; squares += v * v; count++;
                if (v > topValue) { topValue = v; top = k; }
            }
            var average = sum / count;
            var deviation = Math.Sqrt(Math.Max(1e-9, squares / count - average * average));
            return (top, topValue, (topValue - average) / deviation);
        }

        (double Ratio, int Shift, double Value, double Confidence)? best = null;
        foreach (var ratio in Ratios)
        {
            if (Peak(Lines(cues, reference.Length, ratio, start: start)) is not { } peak) continue;
            // Another speed has to win clearly: at the same confidence, the release's own speed is the likelier.
            var weighted = ratio == 1 ? peak.Confidence : peak.Confidence * 0.9;
            if (best is null || weighted > (best.Value.Ratio == 1 ? best.Value.Confidence : best.Value.Confidence * 0.9))
                best = (ratio, peak.Top, peak.Value, peak.Confidence);
        }
        if (best is not { } found) return null;
        var shift = TimeSpan.FromMilliseconds(found.Shift * (double)FrameMs);
        var speed = found.Ratio;
        var fit = Fit(reference, Lines(cues, reference.Length, speed, shift, start));
        // Finer than the frame and the listed speeds: each line's start against the speech that starts nearest to it.
        // A drift worth undoing only: under 80 ms over the whole film, it is the measure's noise.
        if (Refine(reference, cues, speed, shift, start) is { } refined && Math.Abs(refined.Ratio / speed - 1) * reference.Length * FrameMs >= FrameMs * 4)
        {
            var refinedFit = Fit(reference, Lines(cues, reference.Length, refined.Ratio, refined.Shift, start));
            if (refinedFit >= fit - 0.02) (speed, shift, fit) = (refined.Ratio, refined.Shift, refinedFit);
        }
        // Whole lines last longer than the voice (a line stays up after the last word): slid on speech, they settle a
        // little early. Their starts then go where speech starts (the median of the nearest onsets, within 0.6 s). Not on
        // another track: lines on lines have no such lean, and its starts are its own timer's habit, not the voice.
        var gap = StartGap(reference, cues, speed, shift, start);
        if (audio && gap is { } g) shift += g;
        var lift = fit / mean;
        var gain = mean < 1 ? (fit - mean) / (1 - mean) : 0;
        // The same answer from each half of the lines on their own: the right file lands both at one place, the lines of
        // another episode find a peak somewhere for each, rarely the same.
        var halves = Halves(cues, reference.Length, found.Ratio, found.Shift, start, Peak);
        var confident = found.Confidence >= MinConfidence && (lift >= MinLift || gain >= MinGain || halves >= 1)
            || halves == 2 && found.Confidence >= MinAgreedConfidence && gain >= MinAgreedGain
            // A track of the file, found where it already is: a chance peak lands that near zero once in 180 at most.
            || own && found.Ratio == 1 && halves >= 1 && found.Confidence >= MinAgreedConfidence && Math.Abs(shift.TotalMilliseconds) <= OwnTrackShift.TotalMilliseconds;
        return new SubtitleSync(shift, speed, fit, before, found.Confidence, confident) { Chance = mean, Gap = gap ?? TimeSpan.Zero, Halves = halves };
    }

    /// <summary>
    /// How many halves of the lines in the reference (the first half of its time, the second) peak at the same place as all
    /// of them (within <see cref="HalfAgreement"/>) on their own, at the speed found: 0 to 2; -1 when a half has too few
    /// lines to tell (<see cref="HalfLines"/>).
    /// </summary>
    private static int Halves(IReadOnlyList<SubtitleCue> cues, int frames, double ratio, int top, TimeSpan start, Func<float[], (int Top, double Value, double Confidence)?> peak)
    {
        var middle = start.TotalMilliseconds + frames * (double)FrameMs / 2;
        var placed = cues.Where(c => { var at = c.Start.TotalMilliseconds * ratio + top * (double)FrameMs; return at >= start.TotalMilliseconds && at < start.TotalMilliseconds + frames * (double)FrameMs; }).ToList();
        var first = placed.Where(c => c.Start.TotalMilliseconds * ratio + top * (double)FrameMs < middle).ToList();
        var second = placed.Except(first).ToList();
        if (first.Count < HalfLines || second.Count < HalfLines) return -1;
        var agree = 0;
        foreach (var half in new[] { first, second })
            if (peak(Lines(half, frames, ratio, start: start)) is { } p && Math.Abs(p.Top - top) <= HalfAgreement) agree++;
        return agree;
    }

    /// <summary>
    /// <see cref="Align"/> on the speech found with <see cref="SpeechDetector.Speech()"/>, then, when that is not confident,
    /// on <paramref name="second"/> (<see cref="SpeechDetector.Earlier"/>): the first confident answer. Both confident but
    /// apart by more than <see cref="HalfAgreement"/> frames: the second is not taken (two readings of one audio that
    /// disagree are no answer).
    /// </summary>
    public static SubtitleSync? AlignEither(float[] first, float[]? second, IReadOnlyList<SubtitleCue> cues, TimeSpan start = default, bool audio = true, bool own = false)
    {
        var one = Align(first, cues, start, audio, own);
        if (one is { Confident: true } || second is null) return one;
        var two = Align(second, cues, start, audio, own);
        return two is { Confident: true } ? two : one ?? two;
    }

    /// <summary>
    /// Once roughly aligned: the start of each line against the nearest start of speech (within 0.6 s), and a straight
    /// line through those gaps over the film (outliers left out), whose slope corrects the speed finer than the listed
    /// ones. Null when too few lines start near speech to tell, or the slope is beyond a speed error (0.2 %).
    /// </summary>
    public static (double Ratio, TimeSpan Shift)? Refine(float[] reference, IReadOnlyList<SubtitleCue> cues, double ratio, TimeSpan shift, TimeSpan start = default)
    {
        var onsets = new List<double>();
        for (var i = 1; i < reference.Length; i++)
            if (reference[i] > 0.5 && reference[i - 1] <= 0.5) onsets.Add(start.TotalMilliseconds + i * (double)FrameMs);
        if (onsets.Count < 20) return null;
        var points = new List<(double At, double Gap)>();
        foreach (var cue in cues)
        {
            var at = cue.Start.TotalMilliseconds * ratio + shift.TotalMilliseconds;
            var index = onsets.BinarySearch(at);
            if (index < 0) index = ~index;
            var nearest = double.MaxValue;
            if (index < onsets.Count) nearest = onsets[index] - at;
            if (index > 0 && Math.Abs(onsets[index - 1] - at) < Math.Abs(nearest)) nearest = onsets[index - 1] - at;
            if (Math.Abs(nearest) <= 600) points.Add((at, nearest));
        }
        if (points.Count < 20 || points.Count < cues.Count / 4) return null;
        var median = points.Select(p => p.Gap).OrderBy(x => x).ElementAt(points.Count / 2);
        var spread = points.Select(p => Math.Abs(p.Gap - median)).OrderBy(x => x).ElementAt(points.Count / 2);
        var kept = points.Where(p => Math.Abs(p.Gap - median) <= Math.Max(3 * spread, FrameMs * 2)).ToList();
        if (kept.Count < 20) return null;
        // Gap = a + b · at. Only the drift b is taken: a line starts on screen a little before the voice (by habit), which
        // the starts of speech would undo; the rough alignment, made on whole lines, has no such lean. The times become
        // at + b · (at − middle): unchanged in the middle of the film, the drift undone toward its ends.
        double meanAt = kept.Average(p => p.At), meanGap = kept.Average(p => p.Gap);
        double covariance = kept.Sum(p => (p.At - meanAt) * (p.Gap - meanGap)), variance = kept.Sum(p => (p.At - meanAt) * (p.At - meanAt));
        var b = variance > 0 ? covariance / variance : 0;
        if (Math.Abs(b) > 0.002) return null;
        return (ratio * (1 + b), TimeSpan.FromMilliseconds(shift.TotalMilliseconds * (1 + b) - b * meanAt));
    }

    /// <summary>
    /// How far the lines' starts stand from where speech starts nearest to them (within 0.6 s), the median of them:
    /// null when too few lines start near speech to tell.
    /// </summary>
    public static TimeSpan? StartGap(float[] reference, IReadOnlyList<SubtitleCue> cues, double ratio, TimeSpan shift, TimeSpan start = default)
    {
        var onsets = new List<double>();
        for (var i = 1; i < reference.Length; i++)
            if (reference[i] > 0.5 && reference[i - 1] <= 0.5) onsets.Add(start.TotalMilliseconds + i * (double)FrameMs);
        if (onsets.Count < 10) return null;
        var gaps = new List<double>();
        foreach (var cue in cues)
        {
            var at = cue.Start.TotalMilliseconds * ratio + shift.TotalMilliseconds;
            var index = onsets.BinarySearch(at);
            if (index < 0) index = ~index;
            var nearest = double.MaxValue;
            if (index < onsets.Count) nearest = onsets[index] - at;
            if (index > 0 && Math.Abs(onsets[index - 1] - at) < Math.Abs(nearest)) nearest = onsets[index - 1] - at;
            if (Math.Abs(nearest) <= 600) gaps.Add(nearest);
        }
        if (gaps.Count < 10) return null;
        gaps.Sort();
        return TimeSpan.FromMilliseconds(Math.Round(gaps[gaps.Count / 2] / FrameMs) * FrameMs);
    }

    /// <summary>The share of the lines' time that falls on speech.</summary>
    public static double Fit(float[] reference, float[] lines)
    {
        double on = 0, total = 0;
        for (var i = 0; i < Math.Min(reference.Length, lines.Length); i++) { total += lines[i]; on += lines[i] * reference[i]; }
        return total > 0 ? on / total : 0;
    }

    /// <summary>The lines moved and stretched as found; a line pushed before the start is dropped.</summary>
    public static List<SubtitleCue> Apply(IReadOnlyList<SubtitleCue> cues, SubtitleSync sync) =>
        cues.Select(c => c with { Start = sync.At(c.Start), End = sync.At(c.End) }).Where(c => c.End > TimeSpan.Zero)
            .Select(c => c.Start < TimeSpan.Zero ? c with { Start = TimeSpan.Zero } : c).ToList();

    /// <summary>In-place radix-2 FFT (inverse scaled by 1/n). The length is a power of two.</summary>
    public static void Fft(Complex[] data, bool inverse)
    {
        var n = data.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (data[i], data[j]) = (data[j], data[i]);
        }
        for (var length = 2; length <= n; length <<= 1)
        {
            var angle = 2 * Math.PI / length * (inverse ? 1 : -1);
            var step = new Complex(Math.Cos(angle), Math.Sin(angle));
            for (var i = 0; i < n; i += length)
            {
                var w = Complex.One;
                for (var k = 0; k < length / 2; k++)
                {
                    var u = data[i + k];
                    var v = data[i + k + length / 2] * w;
                    data[i + k] = u + v;
                    data[i + k + length / 2] = u - v;
                    w *= step;
                }
            }
        }
        if (inverse)
            for (var i = 0; i < n; i++) data[i] /= n;
    }
}

/// <summary>
/// Tells speech from silence and background in a video's audio, from its energy: mono 16-bit samples at
/// <see cref="Rate"/> Hz, filtered to the voice's band beforehand (ffmpeg: highpass 200 Hz, lowpass 3 kHz), fed in any
/// pieces. A film is never silent (music, a room, the street): speech is what rises well above the background around
/// it, the lowest energy within <see cref="Around"/> frames, as speech comes in syllables with short dips between them
/// and a background stays. Short gaps are then filled and lone blips dropped, as speech comes in phrases.
/// </summary>
public sealed class SpeechDetector
{
    public const int Rate = 8000;
    private const int PerFrame = Rate * SubtitleAlign.FrameMs / 1000;
    /// <summary>
    /// The background is looked for this far on each side (1 s), and speech rises this far above it (9 dB, log10 of the
    /// energy). Measured on 14 real titles on the Dell (2026-12-07, tools/sync-lab): the right shift accepted 79 % of the
    /// time, against 49 % with the first settings (2.5 s, 5 dB: <see cref="Earlier"/>), which heard an anime's music as
    /// speech 75 to 97 % of the time; never another title's lines with either.
    /// </summary>
    private const int Around = 1000 / SubtitleAlign.FrameMs;
    private const float Rise = 0.9f;
    private readonly List<float> _energy = [];
    private double _sum;
    private int _count;

    public void Add(ReadOnlySpan<short> samples)
    {
        foreach (var s in samples)
        {
            _sum += (double)s * s;
            if (++_count == PerFrame) { _energy.Add((float)Math.Log10(_sum / PerFrame + 1)); _sum = 0; _count = 0; }
        }
    }

    /// <summary>The same from raw little-endian bytes (what ffmpeg writes with -f s16le); an odd byte waits for the next piece.</summary>
    public void Add(ReadOnlySpan<byte> bytes) => Add(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes[..(bytes.Length & ~1)]));

    public int Frames => _energy.Count;

    /// <summary>One value per frame, 1 for speech.</summary>
    public float[] Speech() => Speech(Rise, Around);

    /// <summary>
    /// The first settings (5 dB over the lowest within 2.5 s): right where <see cref="Speech()"/> is unsure on some titles
    /// (Gurren Lagann, Akame ga Kill on the Dell), tried after it (<see cref="SubtitleAlign.AlignEither"/>).
    /// </summary>
    public float[] Earlier() => Speech(0.6f, 2500 / SubtitleAlign.FrameMs);

    /// <summary>The same with another rise (log10 of the energy) and another reach of the background (frames on each side): for measuring them (tools/sync-lab).</summary>
    public float[] Speech(float rise, int around)
    {
        var energy = _energy.ToArray();
        var result = new float[energy.Length];
        if (energy.Length == 0) return result;
        // Smoothed over three frames (60 ms), then the background: the lowest within Around frames on each side.
        var smooth = new float[energy.Length];
        for (var i = 0; i < energy.Length; i++)
            smooth[i] = (energy[Math.Max(0, i - 1)] + energy[i] + energy[Math.Min(energy.Length - 1, i + 1)]) / 3;
        var floor = RollingMinimum(smooth, around);
        for (var i = 0; i < energy.Length; i++) result[i] = smooth[i] - floor[i] >= rise && smooth[i] > 1 ? 1 : 0;
        Close(result, 300 / SubtitleAlign.FrameMs, 1);
        Close(result, 100 / SubtitleAlign.FrameMs, 0);
        return result;
    }

    /// <summary>The lowest value within <paramref name="radius"/> on each side of each one (a monotonic queue: one pass).</summary>
    public static float[] RollingMinimum(float[] values, int radius)
    {
        var result = new float[values.Length];
        var queue = new LinkedList<int>();
        for (var i = 0; i < values.Length + radius; i++)
        {
            if (i < values.Length)
            {
                while (queue.Count > 0 && values[queue.Last!.Value] >= values[i]) queue.RemoveLast();
                queue.AddLast(i);
            }
            var center = i - radius;
            if (center < 0) continue;
            while (queue.First!.Value < center - radius) queue.RemoveFirst();
            result[center] = values[queue.First.Value];
        }
        return result;
    }

    /// <summary>Runs of the other value shorter than <paramref name="frames"/>, between two of <paramref name="value"/>, become <paramref name="value"/>.</summary>
    private static void Close(float[] signal, int frames, float value)
    {
        var i = 0;
        while (i < signal.Length)
        {
            if (signal[i] == value) { i++; continue; }
            var start = i;
            while (i < signal.Length && signal[i] != value) i++;
            if (start > 0 && i < signal.Length && i - start < frames)
                for (var k = start; k < i; k++) signal[k] = value;
        }
    }
}
