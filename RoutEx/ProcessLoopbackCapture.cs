using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace RoutEx;

/// <summary>
/// Captures the sound of a single app (including its child processes), no matter which device it plays on.
/// Uses the "Process Loopback" interface of Windows (from Windows 10 build 20348, i.e. Windows 11).
/// The app itself keeps playing unchanged; only a copy is made here.
/// </summary>
internal sealed class ProcessLoopbackCapture : IDisposable
{
    // ---- COM interfaces for the activation ----
    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    // Marks the object as thread-agnostic so Windows may run the callback on any thread.
    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        ref Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    [StructLayout(LayoutKind.Sequential)]
    private struct ActivationParams
    {
        public int ActivationType;        // 1 = Process Loopback
        public int TargetProcessId;
        public int ProcessLoopbackMode;   // 0 = this process tree only
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariantBlob
    {
        public ushort vt;                 // 65 = VT_BLOB
        public ushort r1, r2, r3;
        public int cbSize;
        public IntPtr pBlobData;
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Handler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly TaskCompletionSource<object> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation op)
        {
            try
            {
                op.GetActivateResult(out var hr, out var iface);
                if (hr < 0) Result.TrySetException(Marshal.GetExceptionForHR(hr) ?? new InvalidOperationException("Activation failed"));
                else Result.TrySetResult(iface);
            }
            catch (Exception ex) { Result.TrySetException(ex); }
        }
    }

    private static AudioClient Activate(int pid)
    {
        var iid = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"); // IAudioClient
        var pParams = Marshal.AllocHGlobal(Marshal.SizeOf<ActivationParams>());
        var pVariant = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariantBlob>());
        try
        {
            Marshal.StructureToPtr(new ActivationParams { ActivationType = 1, TargetProcessId = pid, ProcessLoopbackMode = 0 }, pParams, false);
            Marshal.StructureToPtr(new PropVariantBlob { vt = 65, cbSize = Marshal.SizeOf<ActivationParams>(), pBlobData = pParams }, pVariant, false);

            var handler = new Handler();
            ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, pVariant, handler, out _);
            if (!handler.Result.Task.Wait(5000)) throw new TimeoutException("Windows did not answer in time");
            return new AudioClient((IAudioClient)handler.Result.Task.Result);
        }
        finally
        {
            Marshal.FreeHGlobal(pVariant);
            Marshal.FreeHGlobal(pParams);
        }
    }

    // ---- Capture ----
    private readonly WaveFormat _format;
    private AudioClient? _client;
    private AudioCaptureClient? _capture;
    private EventWaitHandle? _event;
    private Thread? _thread;
    private volatile bool _stop;
    private bool _pcm16;

    public int Pid { get; }

    /// <summary>New data (32-bit float in the format of the source).</summary>
    public event Action<byte[], int>? DataAvailable;

    /// <summary>The capture was aborted (for example because the app exited).</summary>
    public event Action<Exception>? Failed;

    public ProcessLoopbackCapture(int pid, WaveFormat floatFormat)
    {
        Pid = pid;
        _format = floatFormat;
    }

    public void Start()
    {
        _client = Activate(Pid);
        const AudioClientStreamFlags flags = AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback
            | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;
        try
        {
            _client.Initialize(AudioClientShareMode.Shared, flags, 200000, 0, _format, Guid.Empty);
        }
        catch
        {
            // Some systems only accept 16-bit PCM; then the conversion is done here.
            _client.Dispose();
            _client = Activate(Pid);
            _pcm16 = true;
            _client.Initialize(AudioClientShareMode.Shared, flags, 200000, 0,
                new WaveFormat(_format.SampleRate, 16, _format.Channels), Guid.Empty);
        }

        _event = new EventWaitHandle(false, EventResetMode.AutoReset);
        _client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle());
        _capture = _client.AudioCaptureClient;
        _thread = new Thread(Loop) { IsBackground = true, Name = "RoutEx process capture" };
        _thread.Start();
        _client.Start();
    }

    private void Loop()
    {
        var bytes = new byte[1 << 16];
        int frameBytes = _pcm16 ? _format.Channels * 2 : _format.BlockAlign;
        try
        {
            while (!_stop)
            {
                if (!_event!.WaitOne(200)) continue;
                while (!_stop)
                {
                    int next = _capture!.GetNextPacketSize();
                    if (next == 0) break;
                    var data = _capture.GetBuffer(out int frames, out var flags);
                    int n = frames * frameBytes;
                    int outBytes = _pcm16 ? frames * _format.BlockAlign : n;
                    if (bytes.Length < outBytes) bytes = new byte[outBytes];

                    if ((flags & AudioClientBufferFlags.Silent) != 0) Array.Clear(bytes, 0, outBytes);
                    else if (!_pcm16) Marshal.Copy(data, bytes, 0, n);
                    else
                    {
                        // Convert 16-bit PCM to 32-bit float.
                        var shorts = new short[frames * _format.Channels];
                        Marshal.Copy(data, shorts, 0, shorts.Length);
                        var floats = new float[shorts.Length];
                        for (int i = 0; i < shorts.Length; i++) floats[i] = shorts[i] / 32768f;
                        Buffer.BlockCopy(floats, 0, bytes, 0, outBytes);
                    }
                    _capture.ReleaseBuffer(frames);
                    DataAvailable?.Invoke(bytes, outBytes);
                }
            }
        }
        catch (Exception ex)
        {
            if (!_stop) Failed?.Invoke(ex);
        }
    }

    public void Dispose()
    {
        _stop = true;
        try { _event?.Set(); } catch { }
        try { _thread?.Join(500); } catch { }
        try { _client?.Stop(); } catch { }
        try { _client?.Dispose(); } catch { }
        try { _event?.Dispose(); } catch { }
        _client = null;
    }
}
