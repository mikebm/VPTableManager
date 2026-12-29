using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace VPTableManager.Services;

/// <summary>A sound output, with how many channels Windows has it set to.</summary>
public sealed record SpeakerDevice(string Id, string Name, int Channels);

/// <summary>Plays <see cref="SsfTone"/> tests on one sound output.</summary>
public static class SpeakerTest
{
    public static IReadOnlyList<SpeakerDevice> Devices()
    {
        var found = new List<SpeakerDevice>();
        if (!OperatingSystem.IsWindows())
        {
            return found;
        }

        using var devices = new MMDeviceEnumerator();
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                try
                {
                    using var client = device.AudioClient;
                    found.Add(new(device.ID, device.FriendlyName, client.MixFormat.Channels));
                }
                catch (Exception e) when (e is System.Runtime.InteropServices.COMException)
                {
                    // a device in use by something that won't share it
                }
            }
        }

        return found;
    }

    /// <summary>Plays one test and returns when it's over, or when cancelled.</summary>
    public static async Task PlayAsync(SpeakerDevice device, SsfTest test, CancellationToken ct)
    {
        using var devices = new MMDeviceEnumerator();
        using var target = devices.GetDevice(device.Id);
        WaveFormat format;
        using (var client = target.AudioClient)
        {
            // Shared mode takes the device's own format: every channel, no downmixing.
            format = client.MixFormat;
        }

        if (format.BitsPerSample != 32)
        {
            throw new NotSupportedException(
                "That device's sound format isn't one the test can play."
            );
        }

        var samples = SsfTone.Samples(test, format.Channels, format.SampleRate);
        // Silence after the tone, so the stream doesn't close while it's still sounding.
        var silence = format.SampleRate * format.Channels / 4;
        var bytes = new byte[(samples.Length + silence) * sizeof(float)];
        Buffer.BlockCopy(samples, 0, bytes, 0, samples.Length * sizeof(float));
        using var stream = new RawSourceWaveStream(new MemoryStream(bytes), format);
        using var output = new WasapiOut(target, AudioClientShareMode.Shared, true, 100);
        var stopped = new TaskCompletionSource<Exception?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        output.PlaybackStopped += (_, e) => stopped.TrySetResult(e.Exception);
        output.Init(stream);
        output.Play();
        using (ct.Register(output.Stop))
        {
            if (await stopped.Task.WaitAsync(test.Length + TimeSpan.FromSeconds(5)) is { } problem)
            {
                throw problem;
            }
        }

        ct.ThrowIfCancellationRequested();
    }
}
