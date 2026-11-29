using System.IO;
using System.Windows.Media;

namespace RAWGame;

/// <summary>
/// Sons du Big Picture, générés en mémoire puis écrits en .wav dans le dossier temporaire.
/// Un flux silencieux reste ouvert tant que le Big Picture est affiché : la carte son ne s'éteint pas entre deux sons,
/// ce qui supprime le « clic » des enceintes à chaque déplacement.
/// </summary>
public static class BigSound
{
    const int Rate = 44100;
    static MediaPlayer[] moves; static int moveIdx; static MediaPlayer openP, keep;
    static long last;
    /// <summary>Faux pendant l'intro et la construction de l'écran : pas de bruit à l'ouverture.</summary>
    public static bool Enabled;
    /// <summary>Vrai quand une musique joue (et n'est pas coupée) : plus de bruit de déplacement.</summary>
    public static bool MusicPlaying;

    static void WriteWav(string path, short[] pcm)
    {
        using var fs = File.Create(path); using var w = new BinaryWriter(fs);
        int n = pcm.Length;
        w.Write("RIFF".ToCharArray()); w.Write(36 + n * 2); w.Write("WAVE".ToCharArray());
        w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data".ToCharArray()); w.Write(n * 2);
        foreach (var s in pcm) w.Write(s);
    }

    static short[] Pcm(double[] x)
    {
        var p = new short[x.Length];
        for (int i = 0; i < x.Length; i++) p[i] = (short)(Math.Clamp(x[i], -1, 1) * short.MaxValue);
        return p;
    }

    // déplacement : son grave d'origine (petit glissando descendant), avec départ et fin en douceur
    static short[] BuildMove()
    {
        int n = Rate * 90 / 1000; var x = new double[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate, env = Math.Exp(-t * 38) * Math.Min(1.0, i / 160.0) * Math.Min(1.0, (n - i) / (Rate * 0.012));
            x[i] = Math.Sin(2 * Math.PI * (290 - 700 * t) * t) * env * 0.26;
        }
        return Pcm(x);
    }

    // note « console » : onde carrée adoucie (harmoniques 1, 3, 5), attaque rapide
    static void Tone(double[] x, double f, double start, double dur, double amp, double decay)
    {
        int s0 = (int)(start * Rate), n = (int)(dur * Rate);
        for (int i = 0; i < n && s0 + i < x.Length; i++)
        {
            double t = (double)i / Rate, w = 2 * Math.PI * f * t;
            double v = Math.Sin(w) + Math.Sin(3 * w) / 3 + Math.Sin(5 * w) / 5;
            double env = Math.Min(1.0, t / 0.004) * Math.Exp(-t * decay) * Math.Min(1.0, (n - i) / (Rate * 0.02));
            x[s0 + i] += v * env * amp;
        }
    }

    // ouverture « gaming » : choc grave, montée, arpège do-mi-sol-do puis accord brillant
    static short[] BuildOpen()
    {
        int n = (int)(Rate * 1.35); var x = new double[n];
        for (int i = 0; i < Rate * 0.40; i++)                                             // choc grave
        {
            double t = (double)i / Rate;
            x[i] += Math.Sin(2 * Math.PI * (90 - 40 * t) * t) * Math.Exp(-t * 9) * Math.Min(1.0, t / 0.005) * 0.5;
        }
        for (int i = 0; i < Rate * 0.16; i++)                                             // montée
        {
            double t = (double)i / Rate, f = 220 + 2600 * t;
            double ph = 2 * Math.PI * (220 * t + 1300 * t * t);
            x[i] += Math.Sin(ph) * Math.Min(1.0, t / 0.01) * Math.Min(1.0, (0.16 - t) / 0.04) * 0.18;
        }
        double[] arp = { 523.25, 659.25, 783.99, 1046.50 };
        for (int k = 0; k < 4; k++) Tone(x, arp[k], 0.14 + k * 0.075, 0.11, 0.17, 14);   // arpège rapide
        foreach (var f in new[] { 523.25, 659.25, 783.99, 1046.50, 1567.98 }) Tone(x, f, 0.46, 0.85, 0.10, 3.2);   // accord final
        for (int i = (int)(Rate * 1.15); i < n; i++) x[i] *= Math.Max(0, (double)(n - i) / (n - Rate * 1.15));
        return Pcm(x);
    }

    static string Dir() { var d = Path.Combine(Path.GetTempPath(), "SanctuarySnd"); Directory.CreateDirectory(d); return d; }

    /// <summary>Prépare les sons, ouvre le flux silencieux et joue le son d'ouverture. À appeler à l'ouverture du Big Picture (thread de l'interface).</summary>
    public static void Open()
    {
        try
        {
            var d = Dir();
            string pm = Path.Combine(d, "move.wav"), po = Path.Combine(d, "open.wav"), pk = Path.Combine(d, "keep.wav");
            WriteWav(pm, BuildMove()); WriteWav(po, BuildOpen()); WriteWav(pk, new short[Rate * 2]);
            if (keep == null)
            {
                keep = new MediaPlayer { Volume = 0.01 };
                keep.MediaEnded += (_, _) => { try { keep.Position = TimeSpan.Zero; keep.Play(); } catch { } };
            }
            keep.Open(new Uri(pk)); keep.Play();
            moves = new MediaPlayer[3];
            for (int i = 0; i < moves.Length; i++) { moves[i] = new MediaPlayer { Volume = 1.0 }; moves[i].Open(new Uri(pm)); }
            openP = new MediaPlayer { Volume = 1.0 }; openP.Open(new Uri(po)); openP.Play();
        }
        catch { }
    }

    /// <summary>Ferme le flux silencieux à la fermeture du Big Picture.</summary>
    public static void Close()
    {
        try { keep?.Stop(); } catch { }
        try { openP?.Stop(); } catch { }
    }

    public static void Move()
    {
        if (!Enabled || MusicPlaying || moves == null) return;
        long now = Environment.TickCount64;
        if (now - last < 35) return;           // maintenir une direction : pas de mitraillette
        last = now;
        try
        {
            var p = moves[moveIdx++ % moves.Length];      // trois lecteurs en rotation : un son n'en coupe jamais un autre
            p.Position = TimeSpan.Zero; p.Play();
        }
        catch { }
    }
}
