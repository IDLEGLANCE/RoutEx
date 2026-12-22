using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace RoutEx;

/// <summary>State the interface reports to the engine for each device. Apps = null: all of the source's sound.
/// Except = true: Apps are the ones to leave out.</summary>
public record OutputState(string Id, bool On, double Volume01, bool Muted, int DelayMs = 0, string[]? Apps = null, bool Except = false);

/// <summary>
/// Captures the sound of the default device (loopback) and plays it in parallel on all
/// enabled devices. Windows itself keeps playing the default device directly.
/// Per device, only the sound of chosen apps can be captured instead of everything (a copy).
/// </summary>
public sealed class AudioEngine : IDisposable
{
    /// <summary>One sound source of a device: either all sound ("all") or one app ("p" + process id).</summary>
    private sealed class Source : IDisposable
    {
        public required string Key { get; init; }
        public required BufferedWaveProvider Buffer { get; init; }
        public required DelayWaveProvider Delay { get; init; }
        public required ISampleProvider Provider { get; init; }
        public ProcessLoopbackCapture? Capture { get; init; }

        public void Dispose()
        {
            try { Capture?.Dispose(); } catch { }
        }
    }

    private sealed class Output : IDisposable
    {
        public required string Id { get; init; }
        public required MMDevice Device { get; init; }
        public required MixingSampleProvider Mixer { get; init; }
        public required VolumeSampleProvider Volume { get; init; }
        public required WasapiOut Out { get; init; }

        public readonly Dictionary<string, Source> Sources = new();   // protected by _lock
        public readonly HashSet<string> Starting = new();             // apps that are being started right now
        public volatile Source? All;                                  // filled by the shared loopback
        public volatile bool Disposed;

        public void Dispose()
        {
            Disposed = true;
            try { Out.Stop(); } catch { }
            try { Out.Dispose(); } catch { }
            foreach (var s in Sources.Values) s.Dispose();
            Sources.Clear();
            try { Device.Dispose(); } catch { }
        }
    }

    // Buffer size above which the signal is dropped (otherwise a slower device keeps falling further behind).
    private const double MaxBufferedMs = 250;

    // Buffer of the output stream: smaller = less delay, but too small a value crackles.
    public int OutputLatencyMs { get; set; } = 10;

    /// <summary>Changes the buffer. Running outputs restart briefly for it.</summary>
    public void SetLatency(int ms) => Post(() =>
    {
        lock (_lock)
        {
            if (ms == OutputLatencyMs) return;
            OutputLatencyMs = ms;
            foreach (var o in _running.Values) o.Dispose();
            _running.Clear();
            StopCapture();
            Publish();
            Reconcile();
        }
    });

    private readonly MMDeviceEnumerator _enum = new();
    private readonly Dictionary<string, OutputState> _wanted = new();
    private readonly Dictionary<string, Output> _running = new();
    private readonly Dictionary<int, DateTime> _badPids = new();
    private readonly object _lock = new();
    private readonly Timer _watch;

    private volatile Output[] _snapshot = Array.Empty<Output>();
    private WasapiLoopbackCapture? _capture;
    private MMDevice? _captureDevice;
    private string? _sourceId;
    private WaveFormat? _format;

    /// <summary>A device could not be started or has failed (id, message).</summary>
    public event Action<string, string>? Failed;

    /// <summary>The sound of a chosen app could not be captured (device id, message).</summary>
    public event Action<string, string>? AppCaptureFailed;

    // All changes run one after another on a thread of their own. This way the interface never waits
    // for a device to be opened or closed (that can take a few 100 ms), and quick
    // repeated clicking stays smooth.
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _queue = new();
    private readonly Thread _worker;

    private void Post(Action a)
    {
        try { _queue.Add(a); } catch (InvalidOperationException) { }
    }

    public AudioEngine()
    {
        _worker = new Thread(() =>
        {
            foreach (var a in _queue.GetConsumingEnumerable())
            {
                try { a(); } catch { }
            }
        }) { IsBackground = true, Name = "RoutEx engine" };
        _worker.Start();
        // Chosen apps may start or exit later: check regularly.
        _watch = new Timer(_ => Watch(), null, 1500, 1500);
    }

    private void Watch()
    {
        try
        {
            lock (_lock)
            {
                foreach (var o in _running.Values)
                    if (_wanted.TryGetValue(o.Id, out var s) && s.Apps != null) UpdateSources(o, s);
            }
        }
        catch { }
    }

    // ---- Windows volume of the source ----
    public double? GetEndpointVolume(string id)
    {
        try
        {
            using var d = _enum.GetDevice(id);
            return d.AudioEndpointVolume.MasterVolumeLevelScalar;
        }
        catch { return null; }
    }

    private void SetEndpointVolume(string id, double v01)
    {
        try
        {
            using var d = _enum.GetDevice(id);
            d.AudioEndpointVolume.MasterVolumeLevelScalar = (float)Math.Clamp(v01, 0, 1);
        }
        catch { }
    }

    // Perceived loudness does not grow linearly with the amplitude: quadratic curve.
    private static float Gain(double v01, bool muted) => muted ? 0f : (float)(v01 * v01);

    // ---- Reconcile the whole state (after reading devices or when the source changes) ----
    public void Apply(string? sourceId, IEnumerable<OutputState> states)
    {
        var list = states.ToList();
        Post(() =>
        {
        lock (_lock)
        {
            var sourceChanged = sourceId != _sourceId;
            _sourceId = sourceId;
            _wanted.Clear();
            foreach (var s in list) _wanted[s.Id] = s;

            if (sourceChanged) StopAll();
            Reconcile();
        }
        });
    }

    // ---- Single changes from the interface ----
    public void SetPower(string id, bool on, double volume01, bool muted, int delayMs = 0) => Post(() =>
    {
        lock (_lock)
        {
            _wanted.TryGetValue(id, out var old);
            _wanted[id] = new OutputState(id, on, volume01, muted, delayMs, old?.Apps, old?.Except ?? false);
            Reconcile();
        }
    });

    /// <summary>Chooses which apps a device plays (or leaves out). null = all of the source's sound.</summary>
    public void SetApps(string id, string[]? apps, bool except) => Post(() =>
    {
        lock (_lock)
        {
            if (!_wanted.TryGetValue(id, out var s)) return;
            _wanted[id] = s with { Apps = apps, Except = except };
            Reconcile();
        }
    });

    /// <summary>Delay of a device in milliseconds (the source itself cannot be delayed).</summary>
    public void SetDelay(string id, int delayMs) => Post(() =>
    {
        lock (_lock)
        {
            if (id == _sourceId) return;
            if (_wanted.TryGetValue(id, out var s)) _wanted[id] = s with { DelayMs = delayMs };
            if (_running.TryGetValue(id, out var o))
                foreach (var src in o.Sources.Values) src.Delay.SetDelay(delayMs);
        }
    });

    public void SetVolume(string id, double volume01) => Post(() =>
    {
        lock (_lock)
        {
            if (id == _sourceId) { SetEndpointVolume(id, volume01); return; }
            if (_wanted.TryGetValue(id, out var s)) _wanted[id] = s with { Volume01 = volume01 };
            if (_running.TryGetValue(id, out var o) && _wanted.TryGetValue(id, out var w))
                o.Volume.Volume = Gain(w.Volume01, w.Muted);
        }
    });

    public void SetMuted(string id, bool muted) => Post(() =>
    {
        lock (_lock)
        {
            if (_wanted.TryGetValue(id, out var s)) _wanted[id] = s with { Muted = muted };
            if (_running.TryGetValue(id, out var o) && _wanted.TryGetValue(id, out var w))
                o.Volume.Volume = Gain(w.Volume01, w.Muted);
        }
    });

    // ---- Internal ----
    private void Reconcile()
    {
        var want = _wanted.Values
            .Where(s => s.On && s.Id != _sourceId)
            .ToDictionary(s => s.Id);

        foreach (var id in _running.Keys.Where(k => !want.ContainsKey(k)).ToList())
        {
            _running[id].Dispose();
            _running.Remove(id);
        }

        if (want.Count == 0)
        {
            StopCapture();
            Publish();
            return;
        }

        if (!EnsureFormat())
        {
            FailAll(want.Values, "No default device");
            Publish();
            return;
        }

        // The shared loopback only runs while a device needs all the sound.
        var needAll = want.Values.Any(s => s.Apps == null);
        if (needAll)
        {
            if (_capture == null && !StartCapture()) { Publish(); return; }
        }
        else if (_capture != null) StopCapture();

        foreach (var s in want.Values)
        {
            if (!_running.TryGetValue(s.Id, out var o))
            {
                try
                {
                    o = StartOutput(s);
                    _running[s.Id] = o;
                }
                catch (Exception ex)
                {
                    _wanted[s.Id] = s with { On = false };
                    Failed?.Invoke(s.Id, ex.Message);
                    continue;
                }
            }
            UpdateSources(o, s);
        }
        Publish();
    }

    private void Publish() => _snapshot = _running.Values.ToArray();

    private void FailAll(IEnumerable<OutputState> states, string message)
    {
        foreach (var s in states.ToList())
        {
            _wanted[s.Id] = s with { On = false };
            Failed?.Invoke(s.Id, message);
        }
    }

    /// <summary>Format of the source's sound (32-bit float, rate and channels of the default device).</summary>
    private bool EnsureFormat()
    {
        if (_format != null) return true;
        if (_sourceId == null) return false;
        try
        {
            using var d = _enum.GetDevice(_sourceId);
            var f = d.AudioClient.MixFormat;
            _format = WaveFormat.CreateIeeeFloatWaveFormat(f.SampleRate, f.Channels);
            return true;
        }
        catch { return false; }
    }

    private bool StartCapture()
    {
        if (_sourceId == null) return false;
        try
        {
            _captureDevice = _enum.GetDevice(_sourceId);
            _capture = new WasapiLoopbackCapture(_captureDevice);
            var f = _capture.WaveFormat;
            // The shared mode always delivers 32-bit float; the format is kept that way explicitly here.
            _format = WaveFormat.CreateIeeeFloatWaveFormat(f.SampleRate, f.Channels);
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += (_, e) =>
            {
                if (e.Exception != null) Failed?.Invoke(_sourceId ?? "", e.Exception.Message);
            };
            _capture.StartRecording();
            return true;
        }
        catch (Exception ex)
        {
            StopCapture();
            FailAll(_wanted.Values.Where(s => s.On && s.Apps == null), ex.Message);
            return false;
        }
    }

    private void StopCapture()
    {
        if (_capture != null)
        {
            try { _capture.DataAvailable -= OnData; _capture.StopRecording(); } catch { }
            try { _capture.Dispose(); } catch { }
            _capture = null;
        }
        try { _captureDevice?.Dispose(); } catch { }
        _captureDevice = null;
    }

    private void StopAll()
    {
        foreach (var o in _running.Values) o.Dispose();
        _running.Clear();
        StopCapture();
        _format = null;
        Publish();
    }

    private Output StartOutput(OutputState s)
    {
        var device = _enum.GetDevice(s.Id);
        try
        {
            // Several sources (apps) are mixed here. ReadFully: deliver zeros on silence instead of ending the stream.
            var mixer = new MixingSampleProvider(_format!) { ReadFully = true };
            var volume = new VolumeSampleProvider(mixer) { Volume = Gain(s.Volume01, s.Muted) };
            var wasapi = new WasapiOut(device, AudioClientShareMode.Shared, true, OutputLatencyMs);
            wasapi.Init(volume.ToWaveProvider());

            var id = s.Id;
            wasapi.PlaybackStopped += (_, e) =>
            {
                if (e.Exception != null) Failed?.Invoke(id, e.Exception.Message);
            };
            wasapi.Play();
            return new Output { Id = s.Id, Device = device, Mixer = mixer, Volume = volume, Out = wasapi };
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    // ---- Sources of a device (all sound or chosen apps) ----
    private Source CreateSource(string key, int delayMs, ProcessLoopbackCapture? capture)
    {
        var buffer = new BufferedWaveProvider(_format!)
        {
            BufferDuration = TimeSpan.FromMilliseconds(1200), // room for up to 400 ms of delay plus reserve
            DiscardOnBufferOverflow = true,
            ReadFully = true,
        };
        var delay = new DelayWaveProvider(buffer, delayMs);
        return new Source { Key = key, Buffer = buffer, Delay = delay, Provider = delay.ToSampleProvider(), Capture = capture };
    }

    private void RemoveSource(Output o, string key)
    {
        if (!o.Sources.TryGetValue(key, out var src)) return;
        try { o.Mixer.RemoveMixerInput(src.Provider); } catch { }
        src.Dispose();
        o.Sources.Remove(key);
        if (key == "all") o.All = null;
    }

    private void UpdateSources(Output o, OutputState s)
    {
        if (s.Apps == null)
        {
            // All sound: remove app captures, make sure the shared source exists.
            foreach (var k in o.Sources.Keys.Where(k => k != "all").ToList()) RemoveSource(o, k);
            if (!o.Sources.ContainsKey("all"))
            {
                var src = CreateSource("all", s.DelayMs, null);
                o.Sources["all"] = src;
                o.All = src;
                o.Mixer.AddMixerInput(src.Provider);
            }
            return;
        }

        if (o.Sources.ContainsKey("all")) RemoveSource(o, "all");

        var procs = ProcessTree.Snapshot();
        var want = new HashSet<int>();
        if (s.Except)
        {
            // "All except": Windows can only exclude a single process tree, and that capture would also
            // pick up RoutEx's own output (feedback). So every other app is captured on its own.
            var names = AppSessions.List().Select(a => a.Key).ToList();
            want.UnionWith(ProcessTree.RootsExcept(names, s.Apps, procs));
        }
        else
        {
            foreach (var name in s.Apps)
                foreach (var pid in ProcessTree.Roots(name, procs)) want.Add(pid);
        }

        foreach (var key in o.Sources.Keys.ToList())
            if (!want.Contains(int.Parse(key[1..]))) RemoveSource(o, key);

        var now = DateTime.UtcNow;
        foreach (var pid in want)
        {
            var key = "p" + pid;
            if (o.Sources.ContainsKey(key) || o.Starting.Contains(key)) continue;
            if (_badPids.TryGetValue(pid, out var until) && until > now) continue;
            BeginAppSource(o, pid, key);
        }
    }

    private void BeginAppSource(Output o, int pid, string key)
    {
        o.Starting.Add(key);
        var fmt = _format!;
        // The activation runs on a thread of its own so the interface never waits for it.
        Task.Run(() =>
        {
            ProcessLoopbackCapture? cap = null;
            try
            {
                cap = new ProcessLoopbackCapture(pid, fmt);
                int delay;
                lock (_lock) delay = _wanted.TryGetValue(o.Id, out var w) ? w.DelayMs : 0;
                var src = CreateSource(key, delay, cap);
                cap.DataAvailable += (buf, n) => Feed(src, buf, n);
                cap.Failed += _ =>
                {
                    lock (_lock)
                    {
                        if (!o.Disposed) RemoveSource(o, key);
                        _badPids[pid] = DateTime.UtcNow.AddSeconds(5);
                    }
                };
                cap.Start();

                lock (_lock)
                {
                    o.Starting.Remove(key);
                    if (o.Disposed || o.Sources.ContainsKey(key))
                    {
                        src.Dispose();
                        return;
                    }
                    o.Sources[key] = src;
                    o.Mixer.AddMixerInput(src.Provider);
                    if (_wanted.TryGetValue(o.Id, out var w2)) src.Delay.SetDelay(w2.DelayMs);
                }
            }
            catch (Exception ex)
            {
                try { cap?.Dispose(); } catch { }
                lock (_lock)
                {
                    o.Starting.Remove(key);
                    _badPids[pid] = DateTime.UtcNow.AddSeconds(15);
                }
                AppCaptureFailed?.Invoke(o.Id, ex.Message);
            }
        });
    }

    private static void Feed(Source src, byte[] buffer, int count)
    {
        if (count <= 0) return;
        var b = src.Buffer;
        // If a device falls behind the signal, clean up instead of letting the delay grow.
        if (b.BufferedDuration.TotalMilliseconds > src.Delay.DelayMs + MaxBufferedMs) b.ClearBuffer();
        b.AddSamples(buffer, 0, count);
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        foreach (var o in _snapshot)
        {
            var src = o.All;
            if (src != null) Feed(src, e.Buffer, e.BytesRecorded);
        }
    }

    public void Dispose()
    {
        _watch.Dispose();
        _queue.CompleteAdding();
        try { _worker.Join(3000); } catch { }
        lock (_lock)
        {
            StopAll();
            _enum.Dispose();
        }
    }
}
