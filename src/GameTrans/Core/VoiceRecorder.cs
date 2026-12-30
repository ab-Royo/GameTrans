using System.Runtime.InteropServices;

namespace GameTrans.Core;

/// <summary>
/// 麦克风录音（WinMM waveIn，零第三方依赖）：16 kHz / 16 位 / 单声道 PCM，
/// 正好是 DeepSeek 语音识别接口接受的 WAV 规格。按住说话、松手停止的场景下，
/// Start/Stop 由热键的按下/松开边沿驱动；录音数据只存在内存里，不落盘。
/// </summary>
public sealed class VoiceRecorder : IDisposable
{
    public const int SampleRate = 16000;
    private const int Channels = 1;
    private const int BitsPerSample = 16;
    private const int BufferCount = 4;
    private const int BufferBytes = SampleRate * Channels * BitsPerSample / 8 / 2; // 0.5 秒
    private const int MaxSeconds = 110; // 接口上限 120 秒，留余量
    private const int MaxPcmBytes = SampleRate * Channels * BitsPerSample / 8 * MaxSeconds;

    private const int WAVE_MAPPER = -1;
    private const int CALLBACK_FUNCTION = 0x00030000;
    private const int WIM_DATA = 0x3C0;
    private const int WHDR_DONE = 0x00000001;

    private readonly object _gate = new();
    private readonly MemoryStream _pcm = new();
    private IntPtr _handle;
    private WaveInProc? _callback; // 保持委托存活，防止被 GC 回收
    private readonly List<(IntPtr Header, IntPtr Buffer)> _buffers = new();
    private bool _recording;
    private bool _disposed;

    public bool IsRecording { get { lock (_gate) return _recording; } }

    /// <summary>开始录音；无麦克风或设备被占用时返回 false。</summary>
    public bool Start()
    {
        lock (_gate)
        {
            if (_disposed || _recording) return _recording;
            _pcm.SetLength(0);

            var format = new WaveFormatEx
            {
                wFormatTag = 1, // WAVE_FORMAT_PCM
                nChannels = Channels,
                nSamplesPerSec = SampleRate,
                nAvgBytesPerSec = SampleRate * Channels * BitsPerSample / 8,
                nBlockAlign = Channels * BitsPerSample / 8,
                wBitsPerSample = BitsPerSample,
                cbSize = 0,
            };

            _callback = OnWaveData;
            int result = WaveInOpen(out _handle, WAVE_MAPPER, ref format, _callback, IntPtr.Zero,
                CALLBACK_FUNCTION);
            if (result != 0 || _handle == IntPtr.Zero)
            {
                Log.Warn($"打开麦克风失败，waveInOpen 返回 {result}");
                _handle = IntPtr.Zero;
                return false;
            }

            try
            {
                for (int i = 0; i < BufferCount; i++)
                {
                    var buffer = Marshal.AllocHGlobal(BufferBytes);
                    var header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHdr>());
                    var hdr = new WaveHdr
                    {
                        lpData = buffer,
                        dwBufferLength = BufferBytes,
                    };
                    Marshal.StructureToPtr(hdr, header, false);
                    _buffers.Add((header, buffer));
                    if (WaveInPrepareHeader(_handle, header, Marshal.SizeOf<WaveHdr>()) != 0 ||
                        WaveInAddBuffer(_handle, header, Marshal.SizeOf<WaveHdr>()) != 0)
                        throw new InvalidOperationException("准备录音缓冲区失败");
                }

                if (WaveInStart(_handle) != 0)
                    throw new InvalidOperationException("启动录音失败");
            }
            catch (Exception ex)
            {
                Log.Error("录音初始化失败: " + ex.Message);
                CleanupLocked();
                return false;
            }

            _recording = true;
            return true;
        }
    }

    /// <summary>停止录音并返回完整 WAV 字节；没录到声音时返回空数组。</summary>
    public byte[] Stop()
    {
        IntPtr handle;
        lock (_gate)
        {
            if (!_recording) return Array.Empty<byte>();
            _recording = false;
            // waveInReset 会把未填满的缓冲区也以 WIM_DATA 交回，停止阶段仍要收下最后一块。
            _acceptTail = true;
            handle = _handle;
        }

        // 不持锁调用 Stop/Reset：回调在另一线程收尾数据，持锁可能互相等待。
        if (handle != IntPtr.Zero)
        {
            WaveInStop(handle);
            WaveInReset(handle);
        }
        Thread.Sleep(60); // 等尾部回调把最后一块数据写入

        lock (_gate)
        {
            _acceptTail = false;
            var wav = _pcm.Length > 0 ? BuildWav(_pcm.ToArray()) : Array.Empty<byte>();
            CleanupLocked();
            return wav;
        }
    }

    private bool _acceptTail;

    private void OnWaveData(IntPtr hwi, int msg, IntPtr instance, IntPtr param1, IntPtr param2)
    {
        if (msg != WIM_DATA || param1 == IntPtr.Zero) return;
        var hdr = Marshal.PtrToStructure<WaveHdr>(param1);
        lock (_gate)
        {
            if ((_recording || _acceptTail) && hdr.dwBytesRecorded > 0 &&
                _pcm.Length < MaxPcmBytes)
            {
                int take = (int)Math.Min(hdr.dwBytesRecorded, MaxPcmBytes - _pcm.Length);
                var chunk = new byte[take];
                Marshal.Copy(hdr.lpData, chunk, 0, take);
                _pcm.Write(chunk, 0, take);
            }

            // 录音中把缓冲区重新排队；停止阶段（_acceptTail）不再排队，等清理。
            if (_recording && _handle != IntPtr.Zero)
                WaveInAddBuffer(_handle, param1, Marshal.SizeOf<WaveHdr>());
        }
    }

    private void CleanupLocked()
    {
        if (_handle != IntPtr.Zero)
        {
            foreach (var (header, _) in _buffers)
                WaveInUnprepareHeader(_handle, header, Marshal.SizeOf<WaveHdr>());
            WaveInClose(_handle);
            _handle = IntPtr.Zero;
        }

        foreach (var (header, buffer) in _buffers)
        {
            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(buffer);
        }
        _buffers.Clear();
        _callback = null;
    }

    private static byte[] BuildWav(byte[] pcm)
    {
        using var ms = new MemoryStream(44 + pcm.Length);
        using var w = new BinaryWriter(ms);
        int byteRate = SampleRate * Channels * BitsPerSample / 8;
        w.Write("RIFF"u8);
        w.Write(36 + pcm.Length);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1); // PCM
        w.Write((short)Channels);
        w.Write(SampleRate);
        w.Write(byteRate);
        w.Write((short)(Channels * BitsPerSample / 8));
        w.Write((short)BitsPerSample);
        w.Write("data"u8);
        w.Write(pcm.Length);
        w.Write(pcm);
        w.Flush();
        return ms.ToArray();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _recording = false;
            if (_handle != IntPtr.Zero)
            {
                WaveInStop(_handle);
                WaveInReset(_handle);
            }
            CleanupLocked();
            _pcm.Dispose();
        }
    }

    private delegate void WaveInProc(IntPtr hwi, int msg, IntPtr instance, IntPtr param1, IntPtr param2);

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public int nSamplesPerSec;
        public int nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr lpData;
        public int dwBufferLength;
        public int dwBytesRecorded;
        public IntPtr dwUser;
        public int dwFlags;
        public int dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll", EntryPoint = "waveInOpen")]
    private static extern int WaveInOpen(out IntPtr handle, int deviceId, ref WaveFormatEx format,
        WaveInProc callback, IntPtr instance, int flags);

    [DllImport("winmm.dll", EntryPoint = "waveInPrepareHeader")]
    private static extern int WaveInPrepareHeader(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll", EntryPoint = "waveInUnprepareHeader")]
    private static extern int WaveInUnprepareHeader(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll", EntryPoint = "waveInAddBuffer")]
    private static extern int WaveInAddBuffer(IntPtr handle, IntPtr header, int size);

    [DllImport("winmm.dll", EntryPoint = "waveInStart")]
    private static extern int WaveInStart(IntPtr handle);

    [DllImport("winmm.dll", EntryPoint = "waveInStop")]
    private static extern int WaveInStop(IntPtr handle);

    [DllImport("winmm.dll", EntryPoint = "waveInReset")]
    private static extern int WaveInReset(IntPtr handle);

    [DllImport("winmm.dll", EntryPoint = "waveInClose")]
    private static extern int WaveInClose(IntPtr handle);
}
