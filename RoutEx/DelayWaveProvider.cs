using NAudio.Wave;

namespace RoutEx;

/// <summary>
/// Delays the signal of a device by an adjustable time. The buffer first fills up to the
/// desired delay and is then played back evenly, so the distance stays constant.
/// </summary>
internal sealed class DelayWaveProvider : IWaveProvider
{
    private readonly BufferedWaveProvider _src;
    private readonly object _lock = new();
    private readonly byte[] _scratch = new byte[16384];
    private int _delayMs;
    private bool _playing;

    public DelayWaveProvider(BufferedWaveProvider src, int delayMs)
    {
        _src = src;
        _delayMs = delayMs;
    }

    public WaveFormat WaveFormat => _src.WaveFormat;

    public int DelayMs => _delayMs;

    private int Bytes(int ms)
    {
        var f = _src.WaveFormat;
        var bytes = (int)((long)f.AverageBytesPerSecond * ms / 1000);
        return bytes - bytes % f.BlockAlign;
    }

    /// <summary>Changes the delay while running.</summary>
    public void SetDelay(int ms)
    {
        lock (_lock)
        {
            var old = _delayMs;
            _delayMs = ms;
            if (!_playing || ms == old) return;

            var target = Bytes(ms);
            var have = _src.BufferedBytes;
            if (ms < old)
            {
                // Less delay: drop the excess signal.
                var excess = have - target;
                excess -= excess % _src.WaveFormat.BlockAlign;
                while (excess > 0)
                {
                    var n = Math.Min(excess, _scratch.Length);
                    n -= n % _src.WaveFormat.BlockAlign;
                    if (n <= 0) break;
                    _src.Read(_scratch, 0, n);
                    excess -= n;
                }
            }
            else
            {
                // More delay: output silence briefly until the buffer holds enough again.
                _playing = false;
            }
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        lock (_lock)
        {
            var have = _src.BufferedBytes;
            if (!_playing)
            {
                // Without delay any signal is enough, otherwise the buffer has to reach the target amount.
                // Plus one playback block of reserve so that the delay is exact relative to "0 ms".
                var need = _delayMs == 0 ? 1 : Bytes(_delayMs) + count;
                if (have >= need) _playing = true;
            }

            if (!_playing)
            {
                Array.Clear(buffer, offset, count);
                return count;
            }

            if (have == 0) _playing = false; // the signal broke off: fill up to the delay again
            return _src.Read(buffer, offset, count); // ReadFully: missing data is filled with silence
        }
    }
}
