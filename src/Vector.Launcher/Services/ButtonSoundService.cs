using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Vector.Launcher.Services;

public sealed class ButtonSoundService : IDisposable
{
    private const int SampleRate = 44100;
    private const int HoverDurationMs = 62;

    private const uint SoundAsync = 0x0001;
    private const uint SoundNoDefault = 0x0002;
    private const uint SoundMemory = 0x0004;
    private const uint SoundPurge = 0x0040;

    private readonly byte[] _hoverWave = CreateHoverSound();
    private readonly Dictionary<string, PressSound> _pressSounds = new(StringComparer.Ordinal);
    private string _selectedPreset = "SoftTouch";
    private bool _disposed;

    private readonly record struct PressSound(byte[] Wave, int DurationMs);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySoundNative(IntPtr sound, IntPtr module, uint flags);

    public ButtonSoundService()
    {
        AddPressPreset("SoftTouch");
        AddPressPreset("Glass");
        AddPressPreset("Pixel");
        AddPressPreset("Muted");
    }

    public void SetPressPreset(string preset)
    {
        if (!_disposed && _pressSounds.ContainsKey(preset))
            _selectedPreset = preset;
    }

    // PlaySound starts native asynchronous playback immediately. The pinned WAV buffer
    // remains alive until the short clip has finished, avoiding SoundPlayer stream races.
    public void PlayHover()
    {
        PlayWave(_hoverWave, HoverDurationMs);
    }

    public void PlayPress()
    {
        if (_disposed || !_pressSounds.TryGetValue(_selectedPreset, out var sound))
            return;

        PlayWave(sound.Wave, sound.DurationMs);
    }

    private void AddPressPreset(string preset)
    {
        var durationMs = preset switch
        {
            "Glass" => 72,
            "Pixel" => 62,
            "Muted" => 74,
            _ => 64
        };

        _pressSounds.Add(preset, new PressSound(CreatePressSound(preset), durationMs));
    }

    private void PlayWave(byte[] wave, int durationMs)
    {
        if (_disposed || wave.Length < 44)
            return;

        var bufferHandle = default(GCHandle);
        try
        {
            bufferHandle = GCHandle.Alloc(wave, GCHandleType.Pinned);
            var started = PlaySoundNative(
                bufferHandle.AddrOfPinnedObject(),
                IntPtr.Zero,
                SoundAsync | SoundMemory | SoundNoDefault);

            if (!started)
            {
                var error = Marshal.GetLastWin32Error();
                bufferHandle.Free();
                Debug.WriteLine($"Vector button audio could not start (Win32 error {error}).");
                return;
            }

            _ = ReleasePinnedBufferAsync(bufferHandle, durationMs + 160);
        }
        catch (Exception ex)
        {
            if (bufferHandle.IsAllocated)
                bufferHandle.Free();

            Debug.WriteLine($"Vector button audio failed: {ex.Message}");
        }
    }

    private static async Task ReleasePinnedBufferAsync(GCHandle bufferHandle, int lifetimeMs)
    {
        await Task.Delay(lifetimeMs).ConfigureAwait(false);
        if (bufferHandle.IsAllocated)
            bufferHandle.Free();
    }

    private static byte[] CreateHoverSound()
    {
        const double amplitude = 0.145d;
        const double decay = 29d;
        var sampleCount = SampleRate * HoverDurationMs / 1000;
        using var stream = new MemoryStream(44 + sampleCount * sizeof(short));

        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            WriteWaveHeader(writer, sampleCount);
            var phase = 0d;
            for (var index = 0; index < sampleCount; index++)
            {
                var time = index / (double)SampleRate;
                var progress = index / (double)Math.Max(1, sampleCount - 1);
                var frequency = 980d - 250d * progress;
                phase += 2d * Math.PI * frequency / SampleRate;

                var attack = 1d - Math.Exp(-time * 850d);
                var envelope = attack * Math.Exp(-time * decay);
                var tone = Math.Sin(phase) * 0.84d + Math.Sin(phase * 2d) * 0.16d;
                var sample = Math.Clamp(tone * envelope * amplitude, -1d, 1d);
                writer.Write((short)(sample * short.MaxValue));
            }
        }

        return stream.ToArray();
    }

    private static byte[] CreatePressSound(string preset)
    {
        var durationMs = preset switch
        {
            "Glass" => 72,
            "Pixel" => 62,
            "Muted" => 74,
            _ => 64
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
            "Glass" => 0.215d,
            "Pixel" => 0.245d,
            "Muted" => 0.205d,
            _ => 0.225d
        };
        var decay = preset switch
        {
            "Glass" => 27d,
            "Pixel" => 32d,
            "Muted" => 29d,
            _ => 33d
        };
        var attackRate = preset == "Muted" ? 300d : 820d;
        var sampleCount = SampleRate * durationMs / 1000;
        using var stream = new MemoryStream(44 + sampleCount * sizeof(short));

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

        return stream.ToArray();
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
        try
        {
            PlaySoundNative(IntPtr.Zero, IntPtr.Zero, SoundPurge);
        }
        catch
        {
            // Shutdown must not fail because the optional audio device is unavailable.
        }

        _pressSounds.Clear();
    }
}
