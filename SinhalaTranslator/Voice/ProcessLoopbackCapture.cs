using System.Runtime.InteropServices;

namespace SinhalaTranslator.Voice;

/// <summary>
/// Records everything the PC is playing except this app's own sound, so the Sinhala voice is never
/// fed back in to be translated again. Uses Windows' process loopback capture (Windows 10 build 20348
/// or later, which includes every Windows 11). <see cref="StartAsync"/> throws where it isn't available.
/// </summary>
internal sealed class ProcessLoopbackCapture : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;
    private const int BitsPerSample = 16;
    private const int BlockAlign = Channels * BitsPerSample / 8;

    private IAudioClient? _client;
    private IAudioCaptureClient? _capture;
    private AutoResetEvent? _event;
    private Thread? _thread;
    private volatile bool _running;

    /// <summary>16-bit stereo PCM at 48 kHz. Raised on the capture thread.</summary>
    public event Action<byte[], int>? DataAvailable;

    public event Action<Exception?>? Stopped;

    public async Task StartAsync()
    {
        // Activation must happen off the UI (STA) thread.
        _client = await Task.Run(ActivateExcludingThisProcess).ConfigureAwait(false);

        var format = new WaveFormatEx
        {
            wFormatTag = 1,   // PCM
            nChannels = Channels,
            nSamplesPerSec = SampleRate,
            wBitsPerSample = BitsPerSample,
            nBlockAlign = BlockAlign,
            nAvgBytesPerSec = SampleRate * BlockAlign,
        };
        const uint flags = AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM;
        Check(_client.Initialize(0 /* shared */, flags, 2_000_000 /* 200 ms */, 0, ref format, IntPtr.Zero));

        _event = new AutoResetEvent(false);
        Check(_client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle()));

        var iid = typeof(IAudioCaptureClient).GUID;
        Check(_client.GetService(ref iid, out var service));
        _capture = (IAudioCaptureClient)service;

        Check(_client.Start());
        _running = true;
        _thread = new Thread(CaptureLoop) { IsBackground = true, Name = "Computer sound capture" };
        _thread.Start();
    }

    private void CaptureLoop()
    {
        Exception? error = null;
        try
        {
            while (_running)
            {
                _event!.WaitOne(200);
                while (_running)
                {
                    Check(_capture!.GetNextPacketSize(out var packetFrames));
                    if (packetFrames == 0) break;

                    Check(_capture.GetBuffer(out var data, out var frames, out var bufferFlags, out _, out _));
                    var bytes = (int)frames * BlockAlign;
                    var buffer = new byte[bytes];
                    if ((bufferFlags & AUDCLNT_BUFFERFLAGS_SILENT) == 0 && bytes > 0)
                        Marshal.Copy(data, buffer, 0, bytes);
                    Check(_capture.ReleaseBuffer(frames));

                    if (bytes > 0) DataAvailable?.Invoke(buffer, bytes);
                }
            }
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            try { _client?.Stop(); } catch (Exception) { /* already stopping */ }
            Stopped?.Invoke(error);
        }
    }

    public void Dispose()
    {
        _running = false;
        if (_thread is not null && Thread.CurrentThread != _thread) _thread.Join(1000);
        if (_capture is not null) Marshal.ReleaseComObject(_capture);
        if (_client is not null) Marshal.ReleaseComObject(_client);
        _capture = null;
        _client = null;
        _event?.Dispose();
    }

    // ---------------------------------------------------------------- activation

    private static IAudioClient ActivateExcludingThisProcess()
    {
        var parameters = new AudioClientActivationParams
        {
            ActivationType = 1,   // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            TargetProcessId = (uint)Environment.ProcessId,
            ProcessLoopbackMode = 1,   // PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE
        };
        var size = Marshal.SizeOf<AudioClientActivationParams>();
        var paramsPtr = Marshal.AllocHGlobal(size);
        var propPtr = Marshal.AllocHGlobal(Marshal.SizeOf<PropVariantBlob>());
        try
        {
            Marshal.StructureToPtr(parameters, paramsPtr, false);
            Marshal.StructureToPtr(new PropVariantBlob { vt = 0x41 /* VT_BLOB */, cbSize = (uint)size, pBlobData = paramsPtr }, propPtr, false);

            var handler = new ActivationHandler();
            var iid = typeof(IAudioClient).GUID;
            Check(ActivateAudioInterfaceAsync(VirtualProcessLoopbackDevice, ref iid, propPtr, handler, out _));
            if (!handler.Done.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Windows didn't start computer sound capture.");
            return handler.Result ?? throw new COMException("Computer sound capture isn't available.", handler.ErrorCode);
        }
        finally
        {
            Marshal.FreeHGlobal(propPtr);
            Marshal.FreeHGlobal(paramsPtr);
        }
    }

    private static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    [ComVisible(true)]
    private sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEventSlim Done = new();
        public IAudioClient? Result;
        public int ErrorCode;

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            try
            {
                operation.GetActivateResult(out var hr, out var unknown);
                ErrorCode = hr;
                if (hr >= 0) Result = (IAudioClient)unknown;
            }
            catch (Exception ex)
            {
                ErrorCode = ex.HResult;
            }
            finally
            {
                Done.Set();
            }
            return 0;
        }
    }

    // ---------------------------------------------------------------- Win32

    private const string VirtualProcessLoopbackDevice = "VAD\\Process_Loopback";
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
    private const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath, ref Guid riid, IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler, out IActivateAudioInterfaceAsyncOperation operation);

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioClientActivationParams
    {
        public int ActivationType;
        public uint TargetProcessId;
        public int ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariantBlob
    {
        public ushort vt;
        public ushort wReserved1, wReserved2, wReserved3;
        public uint cbSize;
        public IntPtr pBlobData;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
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

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, ref WaveFormatEx format, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject
    {
    }
}
