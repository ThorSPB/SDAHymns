using System.Timers;
using NAudio.Wave;
using SDAHymns.Core.Data.Models;
using Timer = System.Timers.Timer;

namespace SDAHymns.Core.Services;

/// <summary>
/// Audio playback service using NAudio for piano recording playback
/// </summary>
public class AudioPlayerService : IAudioPlayerService
{
    private WaveOutEvent? _waveOut;
    private AudioFileReader? _audioFileReader;
    private Timer? _positionTimer;
    private string? _currentFilePath;
    private bool _disposed;
    private float _volumeOffset = 0.0f;

    /// <summary>The chosen output (-1 = the system's default); kept for every recording loaded after.</summary>
    private int _deviceNumber = -1;

    // Properties
    public TimeSpan CurrentTime => _audioFileReader?.CurrentTime ?? TimeSpan.Zero;
    public TimeSpan TotalDuration => _audioFileReader?.TotalTime ?? TimeSpan.Zero;
    public PlaybackState PlaybackState { get; private set; } = PlaybackState.Stopped;
    public bool IsLoaded => _audioFileReader != null;

    private float _volume = 0.8f;
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0.0f, 1.0f);
            if (_waveOut != null)
            {
                // Apply global volume plus per-track offset
                _waveOut.Volume = Math.Clamp(_volume + _volumeOffset, 0.0f, 1.0f);
            }
        }
    }

    // Events
    public event EventHandler<TimeSpan>? PositionChanged;
    public event EventHandler? PlaybackEnded;
    public event EventHandler<PlaybackState>? StateChanged;

    public Task LoadAsync(AudioRecording recording, string audioLibraryPath)
    {
        try
        {
            // Build full file path
            var filePath = Path.Combine(audioLibraryPath, recording.FilePath);

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException($"Audio file not found: {filePath}");
            }

            // Clean up previous resources
            DisposeAudioResources();

            // Load audio file
            _audioFileReader = new AudioFileReader(filePath);
            _currentFilePath = filePath;

            // Store volume offset and set audio file reader to pass-through (1.0f)
            _volumeOffset = recording.VolumeOffset;
            _audioFileReader.Volume = 1.0f;

            // Initialize playback device with combined volume (global + offset)
            _waveOut = new WaveOutEvent
            {
                DeviceNumber = _deviceNumber,
                Volume = Math.Clamp(_volume + _volumeOffset, 0.0f, 1.0f)
            };

            _waveOut.Init(_audioFileReader);
            _waveOut.PlaybackStopped += OnPlaybackStopped;

            // Initialize position timer (fires every 100ms for UI updates)
            _positionTimer = new Timer(100);
            _positionTimer.Elapsed += OnPositionTimerElapsed;

            SetPlaybackState(PlaybackState.Stopped);

            return Task.CompletedTask;
        }
        catch (Exception)
        {
            DisposeAudioResources();
            throw;
        }
    }

    public Task PlayAsync()
    {
        if (_waveOut == null || _audioFileReader == null)
        {
            throw new InvalidOperationException("No audio file loaded. Call LoadAsync first.");
        }

        _waveOut.Play();
        _positionTimer?.Start();
        SetPlaybackState(PlaybackState.Playing);

        return Task.CompletedTask;
    }

    public Task PauseAsync()
    {
        if (_waveOut == null)
        {
            throw new InvalidOperationException("No audio file loaded. Call LoadAsync first.");
        }

        _waveOut.Pause();
        _positionTimer?.Stop();
        SetPlaybackState(PlaybackState.Paused);

        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        if (_waveOut == null)
        {
            throw new InvalidOperationException("No audio file loaded. Call LoadAsync first.");
        }

        _waveOut.Stop();
        _positionTimer?.Stop();

        // Reset position to beginning
        if (_audioFileReader != null)
        {
            _audioFileReader.CurrentTime = TimeSpan.Zero;
        }

        SetPlaybackState(PlaybackState.Stopped);

        return Task.CompletedTask;
    }

    public Task SeekAsync(TimeSpan position)
    {
        if (_audioFileReader == null)
        {
            throw new InvalidOperationException("No audio file loaded. Call LoadAsync first.");
        }

        // Clamp position to valid range
        var clampedPosition = TimeSpan.FromSeconds(
            Math.Clamp(position.TotalSeconds, 0, _audioFileReader.TotalTime.TotalSeconds));

        _audioFileReader.CurrentTime = clampedPosition;
        PositionChanged?.Invoke(this, clampedPosition);

        return Task.CompletedTask;
    }

    public void SetOutputDevice(int deviceNumber)
    {
        _deviceNumber = deviceNumber;
        if (_waveOut != null)
        {
            // Need to recreate WaveOut with new device
            var wasPlaying = PlaybackState == PlaybackState.Playing;
            var currentPosition = CurrentTime;

            _waveOut.Stop();
            _waveOut.Dispose();

            _waveOut = new WaveOutEvent
            {
                DeviceNumber = deviceNumber,
                Volume = Math.Clamp(_volume + _volumeOffset, 0.0f, 1.0f)
            };

            if (_audioFileReader != null)
            {
                _waveOut.Init(_audioFileReader);
                _waveOut.PlaybackStopped += OnPlaybackStopped;

                // Restore position
                _audioFileReader.CurrentTime = currentPosition;

                if (wasPlaying)
                {
                    _waveOut.Play();
                }
            }
        }
    }

    /// <summary>
    /// The system's default output (-1) and, on Windows, every WinMM output device by name
    /// (the numbers <see cref="WaveOutEvent.DeviceNumber"/> takes). Elsewhere only the default.
    /// </summary>
    public IEnumerable<AudioDeviceInfo> GetOutputDevices()
    {
        var devices = new List<AudioDeviceInfo> { new(-1, "Default Output Device") };
        if (!OperatingSystem.IsWindows())
        {
            return devices;
        }

        try
        {
            var count = NativeMethods.waveOutGetNumDevs();
            for (var n = 0; n < count; n++)
            {
                var caps = default(NativeMethods.WaveOutCaps);
                if (NativeMethods.waveOutGetDevCaps((nuint)n, ref caps, (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WaveOutCaps>()) == 0)
                {
                    devices.Add(new AudioDeviceInfo(n, caps.ProductName));
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // No WinMM: the default device only.
        }

        return devices;
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        internal struct WaveOutCaps
        {
            public ushort Manufacturer;
            public ushort ProductId;
            public uint DriverVersion;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)]
            public string ProductName;
            public uint Formats;
            public ushort Channels;
            public ushort Reserved;
            public uint Support;
        }

        [System.Runtime.InteropServices.DllImport("winmm.dll")]
        internal static extern int waveOutGetNumDevs();

        [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "waveOutGetDevCapsW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        internal static extern int waveOutGetDevCaps(nuint deviceId, ref WaveOutCaps caps, uint size);
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        _positionTimer?.Stop();

        // Check if stopped due to end of playback or error
        if (e.Exception != null)
        {
            SetPlaybackState(PlaybackState.Stopped);
            // Could add error event here
        }
        else
        {
            // Natural end of playback
            SetPlaybackState(PlaybackState.Stopped);
            PlaybackEnded?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnPositionTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        if (_audioFileReader != null)
        {
            PositionChanged?.Invoke(this, _audioFileReader.CurrentTime);
        }
    }

    private void SetPlaybackState(PlaybackState newState)
    {
        if (PlaybackState != newState)
        {
            PlaybackState = newState;
            StateChanged?.Invoke(this, newState);
        }
    }

    private void DisposeAudioResources()
    {
        _positionTimer?.Stop();
        _positionTimer?.Dispose();
        _positionTimer = null;

        if (_waveOut != null)
        {
            _waveOut.PlaybackStopped -= OnPlaybackStopped;
            _waveOut.Stop();
            _waveOut.Dispose();
            _waveOut = null;
        }

        _audioFileReader?.Dispose();
        _audioFileReader = null;
        _currentFilePath = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        DisposeAudioResources();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
