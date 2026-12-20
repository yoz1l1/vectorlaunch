using System.IO;
using System.Media;
using System.Text;
using System.Windows.Media;

namespace Vector.Launcher.Services;

public sealed class AmbientAudioService : IDisposable
{
    private const int SampleRate = 22050;
    private const int MusicSeconds = 24;
    private readonly MediaPlayer _musicPlayer = new();
    private readonly List<MediaPlayer> _clickPlayers = [];
    private readonly string _audioDirectory;
    private bool _musicEnabled;
    private bool _disposed;

    public AmbientAudioService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _audioDirectory = Path.Combine(appData, "VectorLauncher", "Audio");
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
        _musicPlayer.Open(new Uri(path, UriKind.Absolute));
    }

    public void SetMusicVolume(double volume)
    {
        _musicPlayer.Volume = Math.Clamp(volume, 0, 0.3);
    }

    public void PlayClick()
    {
        if (_disposed)
            return;

        try
        {
            var path = EnsureClickTrack();
            var player = new MediaPlayer { Volume = 0.22 };
            _clickPlayers.Add(player);

            player.MediaOpened += (_, _) => player.Play();
            player.MediaEnded += (_, _) =>
            {
                player.Close();
                _clickPlayers.Remove(player);
            };
            player.Open(new Uri(path, UriKind.Absolute));
        }
        catch
        {
            // UI sound is optional. A sound failure must never interrupt a button action.
        }
    }

    private string EnsureAmbientTrack()
    {
        Directory.CreateDirectory(_audioDirectory);
        var path = Path.Combine(_audioDirectory, "vector-ambient.wav");
        if (File.Exists(path))
            return path;

        const int channels = 2;
        var totalSamples = SampleRate * MusicSeconds;
        WriteWaveHeader(path, totalSamples, channels);

        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new BinaryWriter(stream);

        for (var index = 0; index < totalSamples; index++)
        {
            var time = index / (double)SampleRate;
            var slowPulse = 0.84 + 0.10 * Math.Sin(2 * Math.PI * time / 12d);
            var secondPulse = 0.92 + 0.05 * Math.Sin(2 * Math.PI * time / 8d);
            var chord =
                0.22 * Math.Sin(2 * Math.PI * 110d * time) +
                0.13 * Math.Sin(2 * Math.PI * 165d * time) +
                0.10 * Math.Sin(2 * Math.PI * 220d * time) +
                0.07 * Math.Sin(2 * Math.PI * 275d * time) +
                0.045 * Math.Sin(2 * Math.PI * 330d * time);

            var sample = Math.Clamp(chord * slowPulse * secondPulse * 0.48, -0.8, 0.8);
            var left = (short)(sample * short.MaxValue);
            var right = (short)(sample * (0.985 + 0.015 * Math.Sin(2 * Math.PI * time / 24d)) * short.MaxValue);
            writer.Write(left);
            writer.Write(right);
        }

        return path;
    }

    private string EnsureClickTrack()
    {
        Directory.CreateDirectory(_audioDirectory);
        var path = Path.Combine(_audioDirectory, "vector-click.wav");
        if (File.Exists(path))
            return path;

        const int durationMs = 115;
        var sampleCount = SampleRate * durationMs / 1000;
        WriteWaveHeader(path, sampleCount, 1);

        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new BinaryWriter(stream);

        for (var index = 0; index < sampleCount; index++)
        {
            var time = index / (double)SampleRate;
            var envelope = Math.Exp(-time * 27d) * Math.Sin(Math.PI * Math.Min(1, time / (durationMs / 1000d)));
            var tone = Math.Sin(2 * Math.PI * 740 * time) * 0.6 +
                       Math.Sin(2 * Math.PI * 1110 * time) * 0.4;
            writer.Write((short)(Math.Clamp(tone * envelope * 0.20, -1, 1) * short.MaxValue));
        }

        return path;
    }

    private static void WriteWaveHeader(string path, int sampleCount, int channels)
    {
        var dataLength = sampleCount * channels * sizeof(short);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        using var writer = new BinaryWriter(stream);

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

        foreach (var player in _clickPlayers)
        {
            player.Stop();
            player.Close();
        }
        _clickPlayers.Clear();
    }
}