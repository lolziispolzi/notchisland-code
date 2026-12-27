namespace NotchIsland.Core;

/// <summary>The state of one frame of the Stars lyrics style: which line, how many words are lit.</summary>
public sealed record ConstellationFrame(int LineId, IReadOnlyList<string> Words, int VisibleCount, string CurrentWord)
{
    /// <summary>LRC times whole lines, so words are spread evenly over 85% of the line.</summary>
    public static ConstellationFrame? Make(IReadOnlyList<LyricLine> lines, double elapsed)
    {
        if (Lrc.Index(elapsed, lines) is not { } index) return null;
        var line = lines[index];
        var words = line.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return new ConstellationFrame(line.Id, Array.Empty<string>(), 0, "♪");
        var end = index + 1 < lines.Count ? lines[index + 1].Time : line.Time + 4;
        var duration = Math.Max(end - line.Time, 0.5);
        var progress = Math.Clamp((elapsed - line.Time) / (duration * 0.85), 0, 1);
        var visible = Math.Max(1, Math.Min(words.Length, (int)Math.Ceiling(progress * words.Length)));
        return new ConstellationFrame(line.Id, words, visible, words[visible - 1]);
    }
}

public static class ConstellationLayout
{
    /// <summary>Places the stars of a line. Deterministic per line, so a line keeps its shape.</summary>
    public static List<(double X, double Y)> Points(int count, int seed, double width, double height)
    {
        var result = new List<(double, double)>();
        if (count <= 0) return result;
        ulong state;
        unchecked { state = (ulong)(seed * 2_654_435_761L + 1_013_904_223L) | 1; }
        double Random()
        {
            unchecked { state = state * 6_364_136_223_846_793_005UL + 1_442_695_040_888_963_407UL; }
            return (state >> 11) / (double)(1UL << 53);
        }
        for (var i = 0; i < count; i++)
        {
            var baseX = count == 1 ? 0.5 : i / (double)(count - 1);
            var x = (0.08 + 0.84 * baseX + (Random() - 0.5) * 0.08) * width;
            var y = (0.15 + 0.7 * Random()) * height;
            result.Add((x, y));
        }
        return result;
    }
}

public static class GlowPulse
{
    /// <summary>Brightness without audio: a slow breath, plus a flash when a new lyric line starts.</summary>
    public static double Intensity(double? sinceLineStart, double time)
    {
        var breath = 0.5 + 0.5 * Math.Sin(time * 1.6);
        var flash = sinceLineStart is { } s ? Math.Max(0, 1 - s / 0.8) : 0;
        return Math.Min(1, 0.3 + 0.15 * breath + 0.55 * flash);
    }

    /// <summary>Brightness with audio: loudness, plus a kick on each beat.</summary>
    public static double AudioIntensity(double level, double sinceBeat) =>
        Math.Min(1, 0.2 + 0.6 * level + 0.3 * Math.Max(0, 1 - sinceBeat / 0.25));
}
