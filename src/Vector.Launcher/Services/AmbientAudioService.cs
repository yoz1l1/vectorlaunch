using System.IO;
using System.Media;
using System.Text;
using System.Windows.Media;

namespace Vector.Launcher.Services;

public sealed class AmbientAudioService : IDisposable
{
    private const int SampleRate = 22050;
    private const int MusicSeconds = 32;

    private readonly MediaPlayer _musicPlayer = new();
    private readonly string _audioDirectory;
    private readonly MemoryStream _clickStream;
    private readonly SoundPlayer _clickPlayer;
    private readonly MemoryStream _hoverStream;
    private readonly SoundPlayer _hoverPlayer;
    private bool _musicEnabled;
    private bool _disposed;

    public AmbientAudioService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _audioDirectory = Path.Combine(appData, "VectorLauncher", "Audio");

        // Preload the tiny click sound once. No file generation, MediaPlayer creation,
        // or media-open wait is performed during a button press.
        _clickStream = CreateClickSound();
        _clickPlayer = new SoundPlayer(_clickStream);
        _clickPlayer.Load();

        _hoverStream = CreateHoverSound();
        _hoverPlayer = new SoundPlayer(_hoverStream);
        _hoverPlayer.Load();

        _musicPlayer.MediaOpened += (_, _) =>
        {
            if (_musicEnabled && !_disposed)
            {
                _musicPlayer.Position = TimeSpan.Zero;
                _musicPlayer.Play();
            }
        };
        _musicPlayer.MediaEnded += (_, _) =>
        {
            if (_musicEnabled && !_disposed)
            {
                _musicPlayer.Position = TimeSpan.Zero;
                _musicPlayer.Play();
            }
        };
    }

    public async Task SetMusicEnabledAsync(bool enabled, double volume)
    {
        _musicEnabled = enabled;
        _musicPlayer.Volume = Math.Clamp(volume, 0, 0.3);

        if (!enabled || _disposed)
        {
            _musicPlayer.Stop();
            _musicPlayer.Close();
            return;
        }

        var path = await Task.Run(EnsureAmbientTrack);
        if (_disposed || !_musicEnabled)
            return;

        _musicPlayer.Open(new Uri(path, UriKind.Absolute));
    }

    public void SetMusicVolume(double volume)
    {
        if (!_disposed)
            _musicPlayer.Volume = Math.Clamp(volume, 0, 0.3);
    }

    public void PlayClick()
    {
        if (_disposed)
            return;

        try
        {
            _clickPlayer.Play();
        }
        catch
        {
            // Click audio is optional and must never interrupt a button action.
        }
    }

    public void PlayHover()
    {
        if (_disposed)
            return;

        try
        {
            _hoverPlayer.Play();
        }
        catch
        {
            // Hover audio is optional and must never interrupt pointer interaction.
        }
    }

    private string EnsureAmbientTrack()
    {
        Directory.CreateDirectory(_audioDirectory);
        // Versioned filename ensures the old, harsh generated track is never reused.
        var path = Path.Combine(_audioDirectory, "vector-ambient-calm-v2.wav");
        if (File.Exists(path))
            return path;

        const int channels = 2;
        var totalSamples = SampleRate * MusicSeconds;
        WriteWaveHeader(path, totalSamples, channels);

        double[][] chords =
        [
            [130.81, 164.81, 196.00, 261.63],
            [146.83, 174.61, 220.00, 293.66],
            [123.47, 164.81, 196.00, 246.94],
            [110.00, 146.83, 196.00, 220.00]
        ];

        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new BinaryWriter(stream);

        for (var index = 0; index < totalSamples; index++)
        {
            var time = index / (double)SampleRate;
            var section = (int)(time / 8d) % chords.Length;
            var nextSection = (section + 1) % chords.Length;
            var withinSection = time % 8d;
            var blend = Math.Clamp((withinSection - 6.4d) / 1.6d, 0d, 1d);
            blend = blend * blend * (3d - 2d * blend);

            var pad = 0d;
            for (var note = 0; note < 4; note++)
            {
                var frequency = chords[section][note] * (1d - blend) +
                                chords[nextSection][note] * blend;
                var weight = note == 0 ? 0.30d : note == 1 ? 0.23d : note == 2 ? 0.18d : 0.11d;
                var partial = Math.Sin(2d * Math.PI * frequency * time);
                partial += 0.16d * Math.Sin(2d * Math.PI * frequency * 2d * time + 0.18d);
                pad += partial * weight;
            }

            var low = Math.Sin(2d * Math.PI * 65.41d * time) * 0.12d;
            var breath = 0.90d + 0.10d * Math.Sin(2d * Math.PI * time / 15d);
            var fadeIn = Math.Clamp(time / 4d, 0d, 1d);
            var fadeOut = Math.Clamp((MusicSeconds - time) / 4d, 0d, 1d);
            var edgeFade = Math.Min(fadeIn, fadeOut);
            edgeFade = edgeFade * edgeFade * (3d - 2d * edgeFade);
            var sample = Math.Clamp((pad + low) * breath * edgeFade * 0.34d, -0.75d, 0.75d);

            var stereo = 0.985d + 0.015d * Math.Sin(2d * Math.PI * time / MusicSeconds);
            writer.Write((short)(sample * short.MaxValue));
            writer.Write((short)(sample * stereo * short.MaxValue));
        }

        return path;
    }

    private static MemoryStream CreateClickSound()
    {
        const int durationMs = 62;
        var sampleCount = SampleRate * durationMs / 1000;
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            WriteWaveHeader(writer, sampleCount, 1);
            for (var index = 0; index < sampleCount; index++)
            {
                var time = index / (double)SampleRate;
                var envelope = Math.Exp(-time * 58d);
                var tone = Math.Sin(2d * Math.PI * 1580d * time) * 0.72d +
                           Math.Sin(2d * Math.PI * 2260d * time) * 0.28d;
                var sample = Math.Clamp(tone * envelope * 0.12d, -1d, 1d);
                writer.Write((short)(sample * short.MaxValue));
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static MemoryStream CreateHoverSound()
    {
        const int durationMs = 52;
        var sampleCount = SampleRate * durationMs / 1000;
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            WriteWaveHeader(writer, sampleCount, 1);
            var phase = 0d;
            for (var index = 0; index < sampleCount; index++)
            {
                var time = index / (double)SampleRate;
                var progress = index / (double)Math.Max(1, sampleCount - 1);
                var frequency = 920d - 210d * progress;
                phase += 2d * Math.PI * frequency / SampleRate;

                var attack = 1d - Math.Exp(-time * 950d);
                var decay = Math.Exp(-time * 42d);
                var tone = Math.Sin(phase) * 0.92d + Math.Sin(phase * 2d) * 0.08d;
                var sample = Math.Clamp(tone * attack * decay * 0.035d, -1d, 1d);
                writer.Write((short)(sample * short.MaxValue));
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static void WriteWaveHeader(string path, int sampleCount, int channels)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        WriteWaveHeader(writer, sampleCount, channels);
    }

    private static void WriteWaveHeader(BinaryWriter writer, int sampleCount, int channels)
    {
        var dataLength = sampleCount * channels * sizeof(short);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(SampleRate);
        writer.Write(SampleRate * channels * sizeof(short));
        writer.Write((short)(channels * sizeof(short)));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _musicEnabled = false;
        _musicPlayer.Stop();
        _musicPlayer.Close();
        _clickPlayer.Stop();
        _clickPlayer.Dispose();
        _clickStream.Dispose();
        _hoverPlayer.Stop();
        _hoverPlayer.Dispose();
        _hoverStream.Dispose();
    }
}
