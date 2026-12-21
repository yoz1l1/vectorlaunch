using System.IO;
using System.Media;
using System.Text;

namespace Vector.Launcher.Services;

public sealed class ButtonSoundService : IDisposable
{
    private const int SampleRate = 44100;

    private readonly MemoryStream _hoverStream;
    private readonly SoundPlayer _hoverPlayer;
    private readonly Dictionary<string, MemoryStream> _pressStreams = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SoundPlayer> _pressPlayers = new(StringComparer.Ordinal);
    private string _selectedPreset = "SoftTouch";
    private bool _disposed;

    public ButtonSoundService()
    {
        _hoverStream = CreateHoverSound();
        _hoverPlayer = new SoundPlayer(_hoverStream);
        _hoverPlayer.Load();

        AddPressPreset("SoftTouch");
        AddPressPreset("Glass");
        AddPressPreset("Pixel");
        AddPressPreset("Muted");
    }

    public void SetPressPreset(string preset)
    {
        if (!_disposed && _pressPlayers.ContainsKey(preset))
            _selectedPreset = preset;
    }

    // SoundPlayer.Play is intentionally called directly from the WPF input event.
    // There is no timer, artificial debounce, delayed dispatcher callback, or music player.
    public void PlayHover()
    {
        if (_disposed)
            return;

        _hoverStream.Position = 0;
        PlayImmediately(_hoverPlayer);
    }

    public void PlayPress()
    {
        if (_disposed || !_pressPlayers.TryGetValue(_selectedPreset, out var player))
            return;

        if (_pressStreams.TryGetValue(_selectedPreset, out var stream))
            stream.Position = 0;

        PlayImmediately(player);
    }

    private void AddPressPreset(string preset)
    {
        var stream = CreatePressSound(preset);
        var player = new SoundPlayer(stream);
        player.Load();

        _pressStreams.Add(preset, stream);
        _pressPlayers.Add(preset, player);
    }

    private void PlayImmediately(SoundPlayer player)
    {
        if (_disposed)
            return;

        try
        {
            player.Play();
        }
        catch
        {
            // Interface audio is optional and must never block or break button input.
        }
    }

    private static MemoryStream CreateHoverSound()
    {
        const int durationMs = 52;
        var sampleCount = SampleRate * durationMs / 1000;
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            WriteWaveHeader(writer, sampleCount);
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

    private static MemoryStream CreatePressSound(string preset)
    {
        var durationMs = preset switch
        {
            "Glass" => 66,
            "Pixel" => 58,
            "Muted" => 70,
            _ => 56
        };
        var startFrequency = preset switch
        {
            "Glass" => 1780d,
            "Pixel" => 1420d,
            "Muted" => 470d,
            _ => 1180d
        };
        var endFrequency = preset switch
        {
            "Glass" => 1390d,
            "Pixel" => 760d,
            "Muted" => 355d,
            _ => 790d
        };
        var amplitude = preset switch
        {
            "Glass" => 0.048d,
            "Pixel" => 0.125d,
            "Muted" => 0.092d,
            _ => 0.072d
        };
        var decay = preset switch
        {
            "Glass" => 44d,
            "Pixel" => 48d,
            "Muted" => 46d,
            _ => 55d
        };
        var sampleCount = SampleRate * durationMs / 1000;
        var stream = new MemoryStream();

        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            WriteWaveHeader(writer, sampleCount);
            var phase = 0d;
            for (var index = 0; index < sampleCount; index++)
            {
                var time = index / (double)SampleRate;
                var progress = index / (double)Math.Max(1, sampleCount - 1);
                var frequency = startFrequency + (endFrequency - startFrequency) * progress;
                phase += 2d * Math.PI * frequency / SampleRate;

                var attackRate = preset switch
                {
                    "Muted" => 280d,
                    "Pixel" => 1250d,
                    _ => 720d
                };
                var attack = 1d - Math.Exp(-time * attackRate);
                var envelope = attack * Math.Exp(-time * decay);
                var fundamental = Math.Sin(phase);
                var overtone = Math.Sin(phase * 2.01d + 0.16d);
                var third = Math.Sin(phase * 3.03d + 0.32d);

                var tone = preset switch
                {
                    "Glass" => fundamental * 0.72d + overtone * 0.20d + third * 0.08d,
                    "Pixel" => (Math.Sin(phase) >= -0.15d ? 0.78d : -0.78d) * 0.72d
                        + Math.Sin(phase * 0.5d) * 0.28d,
                    "Muted" => fundamental * 0.88d + overtone * 0.12d,
                    _ => fundamental * 0.84d + overtone * 0.16d
                };

                var sample = Math.Clamp(tone * envelope * amplitude, -1d, 1d);
                writer.Write((short)(sample * short.MaxValue));
            }
        }

        stream.Position = 0;
        return stream;
    }

    private static void WriteWaveHeader(BinaryWriter writer, int sampleCount)
    {
        var dataLength = sampleCount * sizeof(short);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SampleRate);
        writer.Write(SampleRate * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _hoverPlayer.Stop();
        _hoverPlayer.Dispose();
        _hoverStream.Dispose();

        foreach (var player in _pressPlayers.Values)
        {
            player.Stop();
            player.Dispose();
        }

        foreach (var stream in _pressStreams.Values)
            stream.Dispose();

        _pressPlayers.Clear();
        _pressStreams.Clear();
    }
}
