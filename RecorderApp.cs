// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Wayne Wang (GitHub: @jerrykimo)
// 轻量 Windows 系统音频录制工具 · WASAPI Loopback · 48 kHz 16-bit WAV
// 界面与交互对齐 macOS 版「系统录音」(system-audio-recorder)

using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("系统录音")]
[assembly: AssemblyDescription("轻量 Windows 系统音频录制工具 · WASAPI Loopback · WAV")]
[assembly: AssemblyProduct("系统录音")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Wayne Wang (@jerrykimo)")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace SystemAudioRecorder
{
    #region Windows WASAPI Core Audio & DPI Interop

    internal enum EDataFlow
    {
        eRender = 0,
        eCapture = 1,
        eAll = 2
    }

    internal enum ERole
    {
        eConsole = 0,
        eMultimedia = 1,
        eCommunications = 2
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObj
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(EDataFlow dataFlow, int dwStateMask, out IntPtr ppDevices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        int RegisterEndpointNotificationCallback(IntPtr pClient);
        int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        int GetState(out int pdwState);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int ShareMode, uint StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
        [PreserveSig]
        int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig]
        int GetStreamLatency(out long phnsLatency);
        [PreserveSig]
        int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig]
        int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig]
        int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig]
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig]
        int Start();
        [PreserveSig]
        int Stop();
        [PreserveSig]
        int Reset();
        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);
        [PreserveSig]
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        [PreserveSig]
        int ReleaseBuffer(uint NumFramesRead);
        [PreserveSig]
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    [ComImport]
    [Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioRenderClient
    {
        [PreserveSig]
        int GetBuffer(uint NumFramesRequested, out IntPtr ppData);
        [PreserveSig]
        int ReleaseBuffer(uint NumFramesWritten, uint dwFlags);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr pNotify);
        int UnregisterControlChangeNotify(IntPtr pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig]
        int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);
        int VolumeStepUp(ref Guid pguidEventContext);
        int VolumeStepDown(ref Guid pguidEventContext);
        [PreserveSig]
        int QueryHardwareSupport(out uint pdwHardwareSupportMask);
        int GetVolumeRange(out float pflVolumeMindB, out float pflVolumeMaxdB, out float pflVolumeIncrementdB);
    }

    internal static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        public static void EnableHighDpi()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
            }
            catch { }

            try { SetProcessDPIAware(); } catch { }
        }
    }

    #endregion

    #region WAV 流式写入器（48 kHz / 16-bit / 双声道）

    internal sealed class WavStreamWriter : IDisposable
    {
        private const long MaxClassicWavDataBytes = 4294967250L; // UInt32.MaxValue - 45

        private FileStream _fs;
        private readonly string _filePath;
        private readonly int _sampleRate;
        private readonly short _channels;
        private long _dataBytesWritten;
        private byte[] _scratch = new byte[16384];

        public string FilePath { get { return _filePath; } }
        public long DataBytesWritten { get { return _dataBytesWritten; } }
        public long TotalFileBytes { get { return _dataBytesWritten > 0 ? (_dataBytesWritten + 44L) : 0L; } }
        public bool ExceedsLimit { get { return _dataBytesWritten >= MaxClassicWavDataBytes; } }

        public WavStreamWriter(string filePath, int sampleRate, short channels)
        {
            _filePath = filePath;
            _sampleRate = sampleRate;
            _channels = channels;
            _fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read, 32768);
            WriteHeader(0);
        }

        public void WriteStereoFloatSamples(float[] interleavedStereo, int sampleCount)
        {
            if (_fs == null || sampleCount <= 0) return;

            int bytesNeeded = sampleCount * 2;
            long remaining = MaxClassicWavDataBytes - _dataBytesWritten;
            if (remaining <= 0) return;
            if (bytesNeeded > remaining)
            {
                bytesNeeded = (int)(remaining - (remaining % 4));
                sampleCount = bytesNeeded / 2;
                if (sampleCount <= 0) return;
            }

            if (_scratch.Length < bytesNeeded)
            {
                _scratch = new byte[bytesNeeded];
            }

            int offset = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                float s = interleavedStereo[i];
                if (s > 1.0f) s = 1.0f;
                else if (s < -1.0f) s = -1.0f;
                int scaled = (int)Math.Round(s * 32767.0f);
                if (scaled > 32767) scaled = 32767;
                else if (scaled < -32768) scaled = -32768;
                short pcm = (short)scaled;
                _scratch[offset++] = (byte)(pcm & 0xFF);
                _scratch[offset++] = (byte)((pcm >> 8) & 0xFF);
            }

            _fs.Write(_scratch, 0, bytesNeeded);
            _dataBytesWritten += bytesNeeded;
        }

        public void FlushHeaderCheckpoint()
        {
            if (_fs == null) return;
            long pos = _fs.Position;
            WriteHeader(_dataBytesWritten);
            _fs.Seek(pos, SeekOrigin.Begin);
            _fs.Flush();
        }

        public void Discard()
        {
            CloseStream(false);
            try
            {
                if (File.Exists(_filePath)) File.Delete(_filePath);
            }
            catch { }
        }

        private void WriteHeader(long dataBytes)
        {
            uint clampedData = (dataBytes > 0xFFFFFF00L) ? 0xFFFFFF00U : (uint)dataBytes;
            uint riffSize = 36U + clampedData;
            short bitsPerSample = 16;
            short blockAlign = (short)(_channels * (bitsPerSample / 8));
            int byteRate = _sampleRate * blockAlign;

            byte[] hdr = new byte[44];
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("RIFF"), 0, hdr, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(riffSize), 0, hdr, 4, 4);
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("WAVE"), 0, hdr, 8, 4);
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("fmt "), 0, hdr, 12, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(16), 0, hdr, 16, 4);
            Buffer.BlockCopy(BitConverter.GetBytes((short)1), 0, hdr, 20, 2);
            Buffer.BlockCopy(BitConverter.GetBytes(_channels), 0, hdr, 22, 2);
            Buffer.BlockCopy(BitConverter.GetBytes(_sampleRate), 0, hdr, 24, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(byteRate), 0, hdr, 28, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(blockAlign), 0, hdr, 32, 2);
            Buffer.BlockCopy(BitConverter.GetBytes(bitsPerSample), 0, hdr, 34, 2);
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("data"), 0, hdr, 36, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(clampedData), 0, hdr, 40, 4);

            _fs.Seek(0, SeekOrigin.Begin);
            _fs.Write(hdr, 0, 44);
        }

        private void CloseStream(bool finalizeHeader)
        {
            if (_fs != null)
            {
                try
                {
                    if (finalizeHeader)
                    {
                        WriteHeader(_dataBytesWritten);
                        _fs.Flush();
                    }
                    _fs.Close();
                }
                catch { }
                _fs = null;
            }
        }

        public void Dispose()
        {
            CloseStream(true);
        }
    }

    #endregion

    #region WASAPI Loopback 采集核心

    internal sealed class ParsedWaveFormat
    {
        public int Channels;
        public int SampleRate;
        public int BitsPerSample;
        public int BlockAlign;
        public bool IsFloat;
    }

    internal static class WasapiHelper
    {
        public const int CLSCTX_ALL = 23;
        public const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000U;
        public const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000U;
        public const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000U;
        public const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x00000002U;
        public const int AUDCLNT_E_DEVICE_INVALIDATED = unchecked((int)0x88890004);

        public static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
        public static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
        public static readonly Guid IID_IAudioRenderClient = new Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
        public static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        public const uint ENDPOINT_HARDWARE_SUPPORT_VOLUME = 0x00000001U;

        public static IntPtr AllocStereoFloat48kFormat()
        {
            IntPtr ptr = Marshal.AllocHGlobal(18);
            Marshal.WriteInt16(ptr, 0, 3);          // WAVE_FORMAT_IEEE_FLOAT
            Marshal.WriteInt16(ptr, 2, 2);          // 2 channels
            Marshal.WriteInt32(ptr, 4, 48000);      // 48000 Hz
            Marshal.WriteInt32(ptr, 8, 48000 * 8);  // avg bytes/sec
            Marshal.WriteInt16(ptr, 12, 8);         // block align
            Marshal.WriteInt16(ptr, 14, 32);        // 32-bit float
            Marshal.WriteInt16(ptr, 16, 0);         // cbSize
            return ptr;
        }

        public static ParsedWaveFormat ParseWaveFormatPtr(IntPtr pwfx)
        {
            ParsedWaveFormat fmt = new ParsedWaveFormat();
            ushort formatTag = (ushort)Marshal.ReadInt16(pwfx, 0);
            fmt.Channels = (ushort)Marshal.ReadInt16(pwfx, 2);
            fmt.SampleRate = Marshal.ReadInt32(pwfx, 4);
            fmt.BlockAlign = (ushort)Marshal.ReadInt16(pwfx, 12);
            fmt.BitsPerSample = (ushort)Marshal.ReadInt16(pwfx, 14);
            ushort cbSize = (ushort)Marshal.ReadInt16(pwfx, 16);

            if (formatTag == 3)
            {
                fmt.IsFloat = true;
            }
            else if (formatTag == 1)
            {
                fmt.IsFloat = false;
            }
            else if (formatTag == 0xFFFE && cbSize >= 22)
            {
                int subFormatData1 = Marshal.ReadInt32(pwfx, 24);
                fmt.IsFloat = (subFormatData1 == 3);
            }
            else
            {
                fmt.IsFloat = (fmt.BitsPerSample == 32);
            }
            return fmt;
        }

        public static float[] ConvertPacketToStereo48k(IntPtr pData, int numFrames, bool isSilent, ParsedWaveFormat fmt)
        {
            if (numFrames <= 0) return new float[0];

            int outFrames = (fmt.SampleRate == 48000)
                ? numFrames
                : Math.Max(1, (int)Math.Round((double)numFrames * 48000.0 / (double)fmt.SampleRate));

            if (isSilent || pData == IntPtr.Zero)
            {
                return new float[outFrames * 2];
            }

            if (fmt.SampleRate == 48000 && fmt.Channels == 2 && fmt.IsFloat && fmt.BitsPerSample == 32)
            {
                float[] direct = new float[numFrames * 2];
                Marshal.Copy(pData, direct, 0, numFrames * 2);
                return direct;
            }

            int totalBytes = numFrames * fmt.BlockAlign;
            byte[] raw = new byte[totalBytes];
            Marshal.Copy(pData, raw, 0, totalBytes);

            float[] srcStereo = new float[numFrames * 2];
            int ch = Math.Max(1, fmt.Channels);
            int bytesPerSample = Math.Max(1, fmt.BitsPerSample / 8);

            for (int f = 0; f < numFrames; f++)
            {
                int frameOffset = f * fmt.BlockAlign;
                float sL = ReadSampleAsFloat(raw, frameOffset, fmt.IsFloat, bytesPerSample);
                float sR = (ch > 1)
                    ? ReadSampleAsFloat(raw, frameOffset + bytesPerSample, fmt.IsFloat, bytesPerSample)
                    : sL;
                srcStereo[f * 2] = sL;
                srcStereo[f * 2 + 1] = sR;
            }

            if (fmt.SampleRate == 48000)
            {
                return srcStereo;
            }

            float[] resampled = new float[outFrames * 2];
            double ratio = (outFrames > 1) ? ((double)(numFrames - 1) / (double)(outFrames - 1)) : 0.0;
            for (int o = 0; o < outFrames; o++)
            {
                double pos = o * ratio;
                int idx0 = (int)pos;
                int idx1 = Math.Min(numFrames - 1, idx0 + 1);
                float frac = (float)(pos - idx0);
                resampled[o * 2] = srcStereo[idx0 * 2] * (1.0f - frac) + srcStereo[idx1 * 2] * frac;
                resampled[o * 2 + 1] = srcStereo[idx0 * 2 + 1] * (1.0f - frac) + srcStereo[idx1 * 2 + 1] * frac;
            }
            return resampled;
        }

        private static float ReadSampleAsFloat(byte[] raw, int offset, bool isFloat, int bytesPerSample)
        {
            if (offset + bytesPerSample > raw.Length) return 0f;
            if (isFloat && bytesPerSample == 4) return BitConverter.ToSingle(raw, offset);
            if (bytesPerSample == 2) return BitConverter.ToInt16(raw, offset) / 32768.0f;
            if (bytesPerSample == 3)
            {
                int v = raw[offset] | (raw[offset + 1] << 8) | ((sbyte)raw[offset + 2] << 16);
                return v / 8388608.0f;
            }
            if (bytesPerSample == 4) return (float)(BitConverter.ToInt32(raw, offset) / 2147483648.0);
            return 0f;
        }
    }

    internal sealed class CaptureResult
    {
        public string FilePath;
        public long TotalBytes;
        public double PeakLevel;
        public bool ReceivedAudio;
        public bool ReachedWavLimit;
        public bool SoftwareVolumeCompensated;
        public double CompensationGain;
        public string ErrorMessage;
    }

    internal sealed class LoopbackCaptureSession
    {
        private readonly string _outputPath;
        private volatile bool _stopRequested;
        private Thread _worker;
        private readonly ManualResetEvent _startedEvent = new ManualResetEvent(false);
        private string _startError;

        private float _latestPeak;
        private long _latestBytes;
        private volatile bool _receivedAudio;
        private volatile bool _isRunning;
        private CaptureResult _result;

        public Action<CaptureResult> OnFinished;

        public bool IsRunning { get { return _isRunning; } }
        public float ConsumePeak() { return Interlocked.Exchange(ref _latestPeak, 0f); }
        public long CurrentBytes { get { return Interlocked.Read(ref _latestBytes); } }
        public bool ReceivedAudio { get { return _receivedAudio; } }
        public CaptureResult Result { get { return _result; } }

        public LoopbackCaptureSession(string outputPath)
        {
            _outputPath = outputPath;
        }

        public string Start()
        {
            _stopRequested = false;
            _startError = null;
            _receivedAudio = false;
            _latestPeak = 0f;
            _latestBytes = 0L;
            _startedEvent.Reset();

            _worker = new Thread(WorkerMain);
            _worker.IsBackground = true;
            _worker.SetApartmentState(ApartmentState.MTA);
            _worker.Start();

            if (!_startedEvent.WaitOne(4000))
            {
                _stopRequested = true;
                return "启动音频采集超时，请重试";
            }

            return _startError;
        }

        public void RequestStop()
        {
            _stopRequested = true;
        }

        public CaptureResult StopAndWait(int timeoutMs)
        {
            _stopRequested = true;
            if (_worker != null && _worker.IsAlive)
            {
                _worker.Join(timeoutMs);
            }
            return _result;
        }

        private void WorkerMain()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice renderDev = null;
            IAudioClient loopbackClient = null;
            IAudioCaptureClient loopbackCapture = null;
            IAudioClient silentRenderClient = null;
            IAudioRenderClient silentRenderService = null;
            IAudioEndpointVolume endpointVolume = null;
            bool needsSoftwareVolComp = false;
            float compGain = 1.0f;

            IntPtr desiredFmt = IntPtr.Zero;
            IntPtr mixFmtPtr = IntPtr.Zero;
            IntPtr silentFmtPtr = IntPtr.Zero;

            WavStreamWriter writer = null;
            string errorMsg = null;
            double maxPeak = 0.0;
            bool hitLimit = false;
            bool signaledStart = false;

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObj());
                int hrDev = enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out renderDev);
                if (hrDev != 0 || renderDev == null)
                {
                    throw new InvalidOperationException("未找到可用的系统播放设备（请先连接扬声器或耳机）");
                }

                // 检测当前播放设备是否采用软件音量衰减（如数字/光纤输出口无硬件音量芯片）。
                // 软件音量衰减发生在 WASAPI Loopback 抓取点之前，需按当前系统音量精确反向还原，
                // 避免录出的声音比实际听到的播放音量小很多。
                try
                {
                    Guid iidVol = WasapiHelper.IID_IAudioEndpointVolume;
                    object volObj;
                    if (renderDev.Activate(ref iidVol, WasapiHelper.CLSCTX_ALL, IntPtr.Zero, out volObj) == 0 && volObj != null)
                    {
                        endpointVolume = (IAudioEndpointVolume)volObj;
                        uint hwMask;
                        if (endpointVolume.QueryHardwareSupport(out hwMask) == 0)
                        {
                            needsSoftwareVolComp = (hwMask & WasapiHelper.ENDPOINT_HARDWARE_SUPPORT_VOLUME) == 0;
                        }
                    }
                }
                catch
                {
                    endpointVolume = null;
                    needsSoftwareVolComp = false;
                }

                Guid iidAudioClient = WasapiHelper.IID_IAudioClient;
                object lbObj;
                int hrAct = renderDev.Activate(ref iidAudioClient, WasapiHelper.CLSCTX_ALL, IntPtr.Zero, out lbObj);
                if (hrAct != 0 || lbObj == null)
                {
                    throw new InvalidOperationException("无法打开系统音频设备（0x" + hrAct.ToString("X8") + "）");
                }
                loopbackClient = (IAudioClient)lbObj;

                desiredFmt = WasapiHelper.AllocStereoFloat48kFormat();
                ParsedWaveFormat sysFormat;

                uint lbFlags = WasapiHelper.AUDCLNT_STREAMFLAGS_LOOPBACK
                             | WasapiHelper.AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM
                             | WasapiHelper.AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
                int hrInit = loopbackClient.Initialize(0, lbFlags, 10000000L, 0, desiredFmt, IntPtr.Zero);
                if (hrInit == 0)
                {
                    sysFormat = WasapiHelper.ParseWaveFormatPtr(desiredFmt);
                }
                else
                {
                    int hrMix = loopbackClient.GetMixFormat(out mixFmtPtr);
                    if (hrMix != 0 || mixFmtPtr == IntPtr.Zero)
                    {
                        throw new InvalidOperationException("无法读取系统音频格式（0x" + hrMix.ToString("X8") + "）");
                    }
                    int hrFallback = loopbackClient.Initialize(0, WasapiHelper.AUDCLNT_STREAMFLAGS_LOOPBACK, 10000000L, 0, mixFmtPtr, IntPtr.Zero);
                    if (hrFallback != 0)
                    {
                        throw new InvalidOperationException("无法初始化系统录音通道（0x" + hrFallback.ToString("X8") + "）");
                    }
                    sysFormat = WasapiHelper.ParseWaveFormatPtr(mixFmtPtr);
                }

                Guid iidCapture = WasapiHelper.IID_IAudioCaptureClient;
                object capObj;
                int hrSvc = loopbackClient.GetService(ref iidCapture, out capObj);
                if (hrSvc != 0 || capObj == null)
                {
                    throw new InvalidOperationException("无法获取音频采集服务（0x" + hrSvc.ToString("X8") + "）");
                }
                loopbackCapture = (IAudioCaptureClient)capObj;

                // 静音保活流：电脑暂未播声音时仍保持 WASAPI 时钟连续不跳秒，且不发出任何声音
                uint silentBufSize = 0;
                try
                {
                    object srObj;
                    if (renderDev.Activate(ref iidAudioClient, WasapiHelper.CLSCTX_ALL, IntPtr.Zero, out srObj) == 0 && srObj != null)
                    {
                        silentRenderClient = (IAudioClient)srObj;
                        if (silentRenderClient.GetMixFormat(out silentFmtPtr) == 0 && silentFmtPtr != IntPtr.Zero)
                        {
                            if (silentRenderClient.Initialize(0, 0, 10000000L, 0, silentFmtPtr, IntPtr.Zero) == 0)
                            {
                                silentRenderClient.GetBufferSize(out silentBufSize);
                                Guid iidRender = WasapiHelper.IID_IAudioRenderClient;
                                object renObj;
                                if (silentRenderClient.GetService(ref iidRender, out renObj) == 0 && renObj != null)
                                {
                                    silentRenderService = (IAudioRenderClient)renObj;
                                    IntPtr pSil;
                                    if (silentRenderService.GetBuffer(silentBufSize, out pSil) == 0)
                                    {
                                        silentRenderService.ReleaseBuffer(silentBufSize, WasapiHelper.AUDCLNT_BUFFERFLAGS_SILENT);
                                        silentRenderClient.Start();
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                    silentRenderService = null;
                }

                writer = new WavStreamWriter(_outputPath, 48000, 2);

                int hrStart = loopbackClient.Start();
                if (hrStart != 0)
                {
                    throw new InvalidOperationException("启动系统录音失败（0x" + hrStart.ToString("X8") + "）");
                }

                _isRunning = true;
                signaledStart = true;
                _startedEvent.Set();

                Stopwatch checkpointSw = Stopwatch.StartNew();
                Stopwatch volPollSw = Stopwatch.StartNew();
                compGain = ReadSoftwareCompGain(endpointVolume, needsSoftwareVolComp);

                while (!_stopRequested)
                {
                    if (needsSoftwareVolComp && endpointVolume != null && volPollSw.ElapsedMilliseconds >= 50)
                    {
                        compGain = ReadSoftwareCompGain(endpointVolume, true);
                        volPollSw.Restart();
                    }
                    // 补充静音保活缓冲
                    if (silentRenderClient != null && silentRenderService != null && silentBufSize > 0)
                    {
                        try
                        {
                            uint padding;
                            if (silentRenderClient.GetCurrentPadding(out padding) == 0)
                            {
                                uint avail = (silentBufSize > padding) ? (silentBufSize - padding) : 0;
                                if (avail > 0)
                                {
                                    IntPtr pSil;
                                    if (silentRenderService.GetBuffer(avail, out pSil) == 0)
                                    {
                                        silentRenderService.ReleaseBuffer(avail, WasapiHelper.AUDCLNT_BUFFERFLAGS_SILENT);
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    uint nextPacket;
                    int hrNext = loopbackCapture.GetNextPacketSize(out nextPacket);
                    if (hrNext == WasapiHelper.AUDCLNT_E_DEVICE_INVALIDATED)
                    {
                        errorMsg = "播放设备已切换或断开，录音已自动保存";
                        break;
                    }
                    if (hrNext != 0)
                    {
                        errorMsg = "音频采集意外中断（0x" + hrNext.ToString("X8") + "）";
                        break;
                    }

                    bool hadData = false;
                    while (nextPacket > 0 && !_stopRequested)
                    {
                        hadData = true;
                        IntPtr pData;
                        uint framesToRead;
                        uint flags;
                        ulong devPos;
                        ulong qpcPos;

                        int hrBuf = loopbackCapture.GetBuffer(out pData, out framesToRead, out flags, out devPos, out qpcPos);
                        if (hrBuf == WasapiHelper.AUDCLNT_E_DEVICE_INVALIDATED)
                        {
                            errorMsg = "播放设备已切换或断开，录音已自动保存";
                            _stopRequested = true;
                            break;
                        }
                        if (hrBuf != 0)
                        {
                            errorMsg = "读取系统音频数据失败（0x" + hrBuf.ToString("X8") + "）";
                            _stopRequested = true;
                            break;
                        }

                        bool isSilent = (flags & WasapiHelper.AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                        float[] stereo = WasapiHelper.ConvertPacketToStereo48k(pData, (int)framesToRead, isSilent, sysFormat);
                        loopbackCapture.ReleaseBuffer(framesToRead);

                        if (stereo.Length > 0)
                        {
                            float peak = 0f;
                            if (compGain > 1.001f)
                            {
                                for (int i = 0; i < stereo.Length; i++)
                                {
                                    float v = stereo[i] * compGain;
                                    if (v > 1.0f) v = 1.0f;
                                    else if (v < -1.0f) v = -1.0f;
                                    stereo[i] = v;
                                    float a = Math.Abs(v);
                                    if (a > peak) peak = a;
                                }
                            }
                            else
                            {
                                for (int i = 0; i < stereo.Length; i++)
                                {
                                    float a = Math.Abs(stereo[i]);
                                    if (a > peak) peak = a;
                                }
                            }

                            if (peak > maxPeak) maxPeak = peak;
                            if (peak > 0.0001f) _receivedAudio = true;

                            float prev = Interlocked.CompareExchange(ref _latestPeak, 0f, 0f);
                            if (peak > prev)
                            {
                                Interlocked.Exchange(ref _latestPeak, peak);
                            }

                            writer.WriteStereoFloatSamples(stereo, stereo.Length);
                            Interlocked.Exchange(ref _latestBytes, writer.TotalFileBytes);

                            if (writer.ExceedsLimit)
                            {
                                hitLimit = true;
                                errorMsg = "录音已达到 4 GB 经典 WAV 上限，已自动保存";
                                _stopRequested = true;
                                break;
                            }
                        }

                        hrNext = loopbackCapture.GetNextPacketSize(out nextPacket);
                        if (hrNext != 0) break;
                    }

                    if (checkpointSw.ElapsedMilliseconds >= 2000)
                    {
                        writer.FlushHeaderCheckpoint();
                        checkpointSw.Restart();
                    }

                    if (!hadData && !_stopRequested)
                    {
                        Thread.Sleep(8);
                    }
                }

                try { loopbackClient.Stop(); } catch { }
                try { if (silentRenderClient != null) silentRenderClient.Stop(); } catch { }
            }
            catch (Exception ex)
            {
                if (!signaledStart)
                {
                    _startError = ex.Message;
                }
                else
                {
                    errorMsg = ex.Message;
                }
            }
            finally
            {
                _isRunning = false;

                long finalBytes = 0;
                if (writer != null)
                {
                    if (writer.DataBytesWritten == 0)
                    {
                        writer.Discard();
                        finalBytes = 0;
                    }
                    else
                    {
                        writer.Dispose();
                        finalBytes = writer.TotalFileBytes;
                    }
                }

                if (desiredFmt != IntPtr.Zero) Marshal.FreeHGlobal(desiredFmt);
                if (mixFmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(mixFmtPtr);
                if (silentFmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(silentFmtPtr);

                if (loopbackCapture != null) Marshal.ReleaseComObject(loopbackCapture);
                if (loopbackClient != null) Marshal.ReleaseComObject(loopbackClient);
                if (silentRenderService != null) Marshal.ReleaseComObject(silentRenderService);
                if (silentRenderClient != null) Marshal.ReleaseComObject(silentRenderClient);
                if (endpointVolume != null) Marshal.ReleaseComObject(endpointVolume);
                if (renderDev != null) Marshal.ReleaseComObject(renderDev);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);

                _result = new CaptureResult
                {
                    FilePath = finalBytes > 0 ? _outputPath : null,
                    TotalBytes = finalBytes,
                    PeakLevel = maxPeak,
                    ReceivedAudio = _receivedAudio,
                    ReachedWavLimit = hitLimit,
                    SoftwareVolumeCompensated = needsSoftwareVolComp,
                    CompensationGain = compGain,
                    ErrorMessage = signaledStart ? errorMsg : _startError
                };

                if (!signaledStart)
                {
                    _startedEvent.Set();
                }

                Action<CaptureResult> cb = OnFinished;
                if (signaledStart && cb != null)
                {
                    try { cb(_result); } catch { }
                }
            }
        }

        private static float ReadSoftwareCompGain(IAudioEndpointVolume endpointVolume, bool enabled)
        {
            if (!enabled || endpointVolume == null) return 1.0f;
            try
            {
                bool muted;
                float masterDb;
                if (endpointVolume.GetMute(out muted) == 0 && endpointVolume.GetMasterVolumeLevel(out masterDb) == 0)
                {
                    if (muted || masterDb <= -60.0f) return 1.0f;
                    if (masterDb < -0.05f)
                    {
                        double g = Math.Pow(10.0, -masterDb / 20.0);
                        if (g > 100.0) g = 100.0;
                        return (float)g;
                    }
                }
            }
            catch { }
            return 1.0f;
        }
    }

    #endregion

    #region 极简现代自绘控件

    internal static class UiDraw
    {
        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            GraphicsPath path = new GraphicsPath();
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void DrawAppBadge(Graphics g, RectangleF bounds)
        {
            float k = bounds.Width / 1024f;
            float ox = bounds.X;
            float oy = bounds.Y;

            RectangleF body = new RectangleF(ox + 32f * k, oy + 32f * k, 960f * k, 960f * k);
            using (GraphicsPath shape = RoundedRect(body, 220f * k))
            {
                GraphicsState saved = g.Save();
                g.SetClip(shape);
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    new PointF(ox, body.Top),
                    new PointF(ox, body.Bottom),
                    Color.FromArgb(52, 84, 122),
                    Color.FromArgb(14, 26, 43)))
                {
                    g.FillRectangle(bg, body);
                }
                g.Restore(saved);
            }

            // 5 根精致声波竖条（小尺寸更清晰）
            float[] env = { 0.36f, 0.70f, 1.0f, 0.70f, 0.36f };
            float barW = 92f * k;
            float gap = 52f * k;
            float maxH = 440f * k;
            float totalW = env.Length * barW + (env.Length - 1) * gap;
            float sx = ox + (bounds.Width - totalW) / 2f;

            for (int i = 0; i < env.Length; i++)
            {
                float h = maxH * env[i];
                float x = sx + i * (barW + gap);
                float y = oy + bounds.Height / 2f - h / 2f;
                using (GraphicsPath bp = RoundedRect(new RectangleF(x, y, barW, h), barW / 2f))
                using (LinearGradientBrush bb = new LinearGradientBrush(
                    new PointF(0, y),
                    new PointF(0, y + h),
                    Color.White,
                    Color.FromArgb(175, 206, 239)))
                {
                    g.FillPath(bb, bp);
                }
            }

            // 右上角红点
            float cx = ox + 790f * k;
            float cy = oy + 235f * k;
            float r = 74f * k;
            using (SolidBrush ring = new SolidBrush(Color.FromArgb(242, 12, 22, 38)))
            {
                g.FillEllipse(ring, cx - r * 1.25f, cy - r * 1.25f, r * 2.5f, r * 2.5f);
            }
            using (SolidBrush red = new SolidBrush(Color.FromArgb(240, 82, 74)))
            {
                g.FillEllipse(red, cx - r, cy - r, r * 2f, r * 2f);
            }
        }
    }

    internal sealed class AppBadgeControl : Control
    {
        public AppBadgeControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            UiDraw.DrawAppBadge(e.Graphics, new RectangleF(0, 0, Width, Height));
        }
    }

    internal sealed class LevelMeterControl : Control
    {
        private float _level;
        private bool _isRecording;

        public float Level
        {
            get { return _level; }
            set
            {
                float clamped = Math.Max(0f, Math.Min(1f, value));
                if (Math.Abs(clamped - _level) > 0.002f)
                {
                    _level = clamped;
                    Invalidate();
                }
            }
        }

        public bool IsRecording
        {
            get { return _isRecording; }
            set
            {
                if (_isRecording != value)
                {
                    _isRecording = value;
                    Invalidate();
                }
            }
        }

        public LevelMeterControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            RectangleF track = new RectangleF(0, 0, Width - 1, Height - 1);
            float radius = track.Height / 2f;

            using (GraphicsPath tp = UiDraw.RoundedRect(track, radius))
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(226, 232, 240)))
            {
                g.FillPath(tb, tp);
            }

            float fillW = Math.Max(_isRecording ? track.Height : 0f, track.Width * _level);
            if (fillW > 1f)
            {
                fillW = Math.Min(track.Width, fillW);
                RectangleF fillRect = new RectangleF(0, 0, fillW, track.Height);
                Color c = _isRecording
                    ? (_level > 0.88f ? Color.FromArgb(239, 68, 68) : Color.FromArgb(37, 99, 235))
                    : Color.FromArgb(148, 163, 184);
                using (GraphicsPath fp = UiDraw.RoundedRect(fillRect, radius))
                using (SolidBrush fb = new SolidBrush(c))
                {
                    g.FillPath(fb, fp);
                }
            }
        }
    }

    internal sealed class PillButton : Control
    {
        private bool _hovered;
        private bool _pressed;

        public Color NormalBack = Color.FromArgb(37, 99, 235);
        public Color HoverBack = Color.FromArgb(29, 78, 216);
        public Color PressBack = Color.FromArgb(30, 64, 175);
        public Color DisabledBack = Color.FromArgb(203, 213, 225);
        public Color BorderColor = Color.Transparent;
        public Color NormalFore = Color.White;
        public Color DisabledFore = Color.FromArgb(100, 116, 139);
        public float CornerRadius = 8f;
        public int IconMode = 0; // 0=none, 1=record dot, 2=stop square

        public PillButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; _pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Enabled) { _pressed = true; Invalidate(); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed) { _pressed = false; Invalidate(); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = !Enabled ? DisabledBack : (_pressed ? PressBack : (_hovered ? HoverBack : NormalBack));
            Color fg = !Enabled ? DisabledFore : NormalFore;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = UiDraw.RoundedRect(rect, CornerRadius))
            using (SolidBrush br = new SolidBrush(bg))
            {
                g.FillPath(br, path);
                if (BorderColor.A > 0)
                {
                    using (Pen pen = new Pen(BorderColor, 1f))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }

            Size textSize = TextRenderer.MeasureText(Text, Font);
            int iconSize = IconMode == 0 ? 0 : (int)Math.Round(Height * 0.30f);
            int gap = IconMode == 0 ? 0 : (int)Math.Round(Height * 0.18f);
            int totalW = iconSize + gap + textSize.Width;
            int startX = (Width - totalW) / 2;

            if (IconMode == 1)
            {
                float cy = Height / 2f;
                float r = iconSize / 2f;
                using (Pen ring = new Pen(fg, Math.Max(1.3f, iconSize * 0.14f)))
                using (SolidBrush dot = new SolidBrush(fg))
                {
                    g.DrawEllipse(ring, startX, cy - r, iconSize, iconSize);
                    float ir = r * 0.52f;
                    g.FillEllipse(dot, startX + r - ir, cy - ir, ir * 2f, ir * 2f);
                }
                startX += iconSize + gap;
            }
            else if (IconMode == 2)
            {
                float cy = Height / 2f;
                float sq = iconSize * 0.88f;
                RectangleF sqRect = new RectangleF(startX, cy - sq / 2f, sq, sq);
                using (GraphicsPath sp = UiDraw.RoundedRect(sqRect, sq * 0.22f))
                using (SolidBrush sb = new SolidBrush(fg))
                {
                    g.FillPath(sb, sp);
                }
                startX += iconSize + gap;
            }

            Rectangle textRect = new Rectangle(startX, 0, textSize.Width + 4, Height);
            TextRenderer.DrawText(g, Text, Font, textRect, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class StatusDotControl : Control
    {
        public Color DotColor = Color.FromArgb(203, 213, 225);

        public StatusDotControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float d = Math.Min(Width, Height) - 2f;
            using (SolidBrush br = new SolidBrush(DotColor))
            {
                e.Graphics.FillEllipse(br, (Width - d) / 2f, (Height - d) / 2f, d, d);
            }
        }
    }

    internal sealed class RoundedCardPanel : Panel
    {
        public Color FillColor = Color.FromArgb(255, 247, 237);
        public Color BorderColor = Color.FromArgb(254, 215, 170);
        public float CornerRadius = 8f;

        public RoundedCardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath p = UiDraw.RoundedRect(r, CornerRadius))
            using (SolidBrush b = new SolidBrush(FillColor))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(b, p);
                e.Graphics.DrawPath(pen, p);
            }
        }
    }

    #endregion

    #region 主窗口（对齐 Mac 版「系统录音」极简体验）

    internal enum RecorderState
    {
        Idle,
        Starting,
        Recording,
        Stopping
    }

    internal sealed class MainForm : Form
    {
        private readonly float _dpiScale;
        private readonly string _settingsFile;
        private string _outputDir;

        private RecorderState _state = RecorderState.Idle;
        private LoopbackCaptureSession _session;
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private float _displayLevel;
        private bool _receivedAudio;
        private bool _showSilentHint;
        private string _lastFilePath;
        private long _lastFileBytes;

        // UI Controls
        private AppBadgeControl _badge;
        private Label _lblTitle;
        private Label _lblSubtitle;
        private Panel _divider;

        private Label _lblTimer;
        private StatusDotControl _statusDot;
        private Label _lblStatusText;

        private LevelMeterControl _meter;
        private Label _lblMeterCaption;
        private Label _lblFormatOrSize;

        private PillButton _btnMain;

        private Label _lblSaveCaption;
        private PillButton _btnEditAny;
        private PillButton _btnChangeDir;
        private PillButton _btnOpenDir;
        private Label _lblDirPath;
        private ToolTip _toolTip;

        private Panel _lastFilePanel;
        private Label _lblCheckIcon;
        private Label _lblLastFile;
        private PillButton _btnEditLast;
        private PillButton _btnRevealFile;

        private RoundedCardPanel _silentCard;
        private Label _lblSilentTitle;
        private Label _lblSilentDesc;

        private Label _lblMessage;
        private System.Windows.Forms.Timer _uiTimer;

        private int S(int logicalPx) { return (int)Math.Round(logicalPx * _dpiScale); }

        public MainForm()
        {
            using (Graphics g = CreateGraphics())
            {
                _dpiScale = Math.Max(1.0f, g.DpiX / 96f);
            }

            _settingsFile = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SystemAudioRecorder",
                "settings.txt");
            _outputDir = LoadSavedOutputDir();

            AutoScaleMode = AutoScaleMode.None;
            Text = "系统录音";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(248, 249, 251);
            KeyPreview = true;

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildControls();
            LayoutWindow();
            RefreshUiState("准备就绪");

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 40;
            _uiTimer.Tick += OnUiTick;
            _uiTimer.Start();
        }

        private string DefaultOutputDir()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            return Path.Combine(desktop, "系统录音");
        }

        private string LoadSavedOutputDir()
        {
            try
            {
                if (File.Exists(_settingsFile))
                {
                    string saved = File.ReadAllText(_settingsFile, Encoding.UTF8).Trim();
                    if (!string.IsNullOrEmpty(saved)) return saved;
                }
            }
            catch { }
            return DefaultOutputDir();
        }

        private void SaveOutputDir(string dir)
        {
            try
            {
                string parent = Path.GetDirectoryName(_settingsFile);
                if (!Directory.Exists(parent)) Directory.CreateDirectory(parent);
                File.WriteAllText(_settingsFile, dir, Encoding.UTF8);
            }
            catch { }
        }

        private void BuildControls()
        {
            _toolTip = new ToolTip();

            Font titleFont = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold);
            Font subFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            Font timerFont = new Font("Consolas", 25.5f, FontStyle.Regular);
            Font smallFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            Font tinyFont = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Regular);
            Font btnMainFont = new Font("Microsoft YaHei UI", 10.0f, FontStyle.Bold);
            Font btnSmallFont = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Regular);

            // 1. Header
            _badge = new AppBadgeControl();
            _lblTitle = new Label
            {
                Text = "系统录音",
                Font = titleFont,
                ForeColor = Color.FromArgb(17, 24, 39),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _lblSubtitle = new Label
            {
                Text = "录制电脑正在播放的声音，扬声器照常出声",
                Font = subFont,
                ForeColor = Color.FromArgb(107, 114, 128),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _divider = new Panel
            {
                BackColor = Color.FromArgb(229, 231, 235)
            };

            // 2. Timer + Status
            _lblTimer = new Label
            {
                Text = "00:00:00",
                Font = timerFont,
                ForeColor = Color.FromArgb(17, 24, 39),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _statusDot = new StatusDotControl();
            _lblStatusText = new Label
            {
                Text = "待机",
                Font = smallFont,
                ForeColor = Color.FromArgb(107, 114, 128),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            // 3. Level Meter
            _meter = new LevelMeterControl();
            _lblMeterCaption = new Label
            {
                Text = "电平",
                Font = tinyFont,
                ForeColor = Color.FromArgb(148, 163, 184),
                AutoSize = true,
                BackColor = Color.Transparent
            };
            _lblFormatOrSize = new Label
            {
                Text = "48 kHz · WAV",
                Font = tinyFont,
                ForeColor = Color.FromArgb(148, 163, 184),
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent
            };

            // 4. Primary Button
            _btnMain = new PillButton
            {
                Text = "开始录制",
                Font = btnMainFont,
                CornerRadius = S(9),
                IconMode = 1
            };
            _btnMain.Click += delegate { ToggleRecording(); };

            // 5. Save Folder Row
            _lblSaveCaption = new Label
            {
                Text = "保存到",
                Font = smallFont,
                ForeColor = Color.FromArgb(107, 114, 128),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _btnEditAny = CreateLightButton("编辑…", btnSmallFont);
            _btnEditAny.Click += delegate { OpenEditorPicker(); };

            _btnChangeDir = CreateLightButton("更改…", btnSmallFont);
            _btnChangeDir.Click += delegate { ChooseFolder(); };

            _btnOpenDir = CreateLightButton("打开", btnSmallFont);
            _btnOpenDir.Click += delegate { OpenFolder(); };

            _lblDirPath = new Label
            {
                Text = _outputDir,
                Font = tinyFont,
                ForeColor = Color.FromArgb(100, 116, 139),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };
            _toolTip.SetToolTip(_lblDirPath, _outputDir);

            // 6. Last Saved File Row
            _lastFilePanel = new Panel
            {
                BackColor = Color.Transparent,
                Visible = false
            };

            _lblCheckIcon = new Label
            {
                Text = "✓",
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold),
                ForeColor = Color.FromArgb(22, 163, 74),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _lblLastFile = new Label
            {
                Text = "",
                Font = tinyFont,
                ForeColor = Color.FromArgb(30, 41, 59),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            _btnEditLast = CreateLightButton("编辑", btnSmallFont);
            _btnEditLast.Click += delegate { OpenEditorForFile(_lastFilePath); };

            _btnRevealFile = CreateLightButton("显示", btnSmallFont);
            _btnRevealFile.Click += delegate { RevealLastFile(); };

            _lastFilePanel.Controls.Add(_lblCheckIcon);
            _lastFilePanel.Controls.Add(_lblLastFile);
            _lastFilePanel.Controls.Add(_btnEditLast);
            _lastFilePanel.Controls.Add(_btnRevealFile);

            // 7. Silent Warning Card
            _silentCard = new RoundedCardPanel
            {
                CornerRadius = S(8),
                Visible = false
            };

            _lblSilentTitle = new Label
            {
                Text = "⚠ 尚未检测到声音",
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(194, 65, 12),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _lblSilentDesc = new Label
            {
                Text = "请先播放声音并确认系统未静音。如果刚切换过耳机或扬声器，请停止后重新开始录制。",
                Font = tinyFont,
                ForeColor = Color.FromArgb(124, 45, 18),
                BackColor = Color.Transparent
            };

            _silentCard.Controls.Add(_lblSilentTitle);
            _silentCard.Controls.Add(_lblSilentDesc);

            // 8. Bottom Message
            _lblMessage = new Label
            {
                Text = "准备就绪",
                Font = tinyFont,
                ForeColor = Color.FromArgb(107, 114, 128),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            Controls.AddRange(new Control[]
            {
                _badge, _lblTitle, _lblSubtitle, _divider,
                _lblTimer, _statusDot, _lblStatusText,
                _meter, _lblMeterCaption, _lblFormatOrSize,
                _btnMain,
                _lblSaveCaption, _btnEditAny, _btnChangeDir, _btnOpenDir, _lblDirPath,
                _lastFilePanel,
                _silentCard,
                _lblMessage
            });
        }

        private PillButton CreateLightButton(string text, Font font)
        {
            return new PillButton
            {
                Text = text,
                Font = font,
                NormalBack = Color.White,
                HoverBack = Color.FromArgb(241, 245, 249),
                PressBack = Color.FromArgb(226, 232, 240),
                DisabledBack = Color.FromArgb(241, 245, 249),
                BorderColor = Color.FromArgb(203, 213, 225),
                NormalFore = Color.FromArgb(51, 65, 85),
                DisabledFore = Color.FromArgb(148, 163, 184),
                CornerRadius = S(6),
                IconMode = 0
            };
        }

        private void LayoutWindow()
        {
            int pad = S(22);
            int width = S(356);
            int contentW = width - pad * 2;
            int y = pad;

            // Header
            int badgeSize = S(38);
            _badge.SetBounds(pad, y, badgeSize, badgeSize);
            _lblTitle.Location = new Point(pad + badgeSize + S(11), y + S(1));
            _lblSubtitle.Location = new Point(pad + badgeSize + S(11), y + S(21));
            y += badgeSize + S(16);

            // Divider
            _divider.SetBounds(pad, y, contentW, Math.Max(1, S(1)));
            y += S(16);

            // Timer + Status
            _lblTimer.Location = new Point(pad - S(2), y);
            int timerH = _lblTimer.PreferredHeight;

            int statusTextW = _lblStatusText.PreferredWidth;
            int statusTextH = _lblStatusText.PreferredHeight;
            int dotSize = S(10);
            int statusY = y + (timerH - statusTextH) / 2;
            _lblStatusText.Location = new Point(pad + contentW - statusTextW, statusY);
            _statusDot.SetBounds(_lblStatusText.Left - dotSize - S(5), statusY + (statusTextH - dotSize) / 2, dotSize, dotSize);
            y += timerH + S(14);

            // Meter
            _meter.SetBounds(pad, y, contentW, S(8));
            y += S(8) + S(5);
            _lblMeterCaption.Location = new Point(pad, y);
            _lblFormatOrSize.Location = new Point(pad + contentW - _lblFormatOrSize.PreferredWidth, y);
            y += _lblMeterCaption.PreferredHeight + S(16);

            // Main Action Button
            _btnMain.SetBounds(pad, y, contentW, S(40));
            y += S(40) + S(18);

            // Save Folder Row
            int smallBtnH = S(24);
            int openBtnW = S(46);
            int changeBtnW = S(58);
            int editAnyW = S(58);
            _btnOpenDir.SetBounds(pad + contentW - openBtnW, y, openBtnW, smallBtnH);
            _btnChangeDir.SetBounds(_btnOpenDir.Left - changeBtnW - S(6), y, changeBtnW, smallBtnH);
            _btnEditAny.SetBounds(_btnChangeDir.Left - editAnyW - S(6), y, editAnyW, smallBtnH);
            _lblSaveCaption.Location = new Point(pad, y + (smallBtnH - _lblSaveCaption.PreferredHeight) / 2);
            y += smallBtnH + S(6);

            _lblDirPath.SetBounds(pad, y, contentW, S(18));
            y += S(18) + S(14);

            // Last Saved File Row (conditional)
            if (_lastFilePanel.Visible)
            {
                int rowH = S(26);
                _lastFilePanel.SetBounds(pad, y, contentW, rowH);
                int revealW = S(46);
                int editLastW = S(46);
                _btnRevealFile.SetBounds(contentW - revealW, (rowH - smallBtnH) / 2, revealW, smallBtnH);
                _btnEditLast.SetBounds(_btnRevealFile.Left - editLastW - S(6), (rowH - smallBtnH) / 2, editLastW, smallBtnH);
                _lblCheckIcon.Location = new Point(0, (rowH - _lblCheckIcon.PreferredHeight) / 2);
                int textX = _lblCheckIcon.PreferredWidth + S(4);
                _lblLastFile.SetBounds(textX, (rowH - S(18)) / 2, Math.Max(40, _btnEditLast.Left - textX - S(8)), S(18));
                y += rowH + S(12);
            }

            // Silent Hint Card (conditional)
            if (_silentCard.Visible)
            {
                int cardPad = S(10);
                int descW = contentW - cardPad * 2;
                Size descSize = TextRenderer.MeasureText(_lblSilentDesc.Text, _lblSilentDesc.Font,
                    new Size(descW, 0), TextFormatFlags.WordBreak);
                int titleH = _lblSilentTitle.PreferredHeight;
                int cardH = cardPad + titleH + S(4) + descSize.Height + cardPad;

                _silentCard.SetBounds(pad, y, contentW, cardH);
                _lblSilentTitle.Location = new Point(cardPad, cardPad);
                _lblSilentDesc.SetBounds(cardPad, cardPad + titleH + S(4), descW, descSize.Height + S(2));
                y += cardH + S(12);
            }

            // Bottom Message
            _lblMessage.SetBounds(pad, y, contentW, S(18));
            y += S(18) + pad - S(4);

            ClientSize = new Size(width, y);
        }

        private void RefreshUiState(string message)
        {
            if (message != null)
            {
                _lblMessage.Text = message;
            }

            bool recording = (_state == RecorderState.Recording);
            bool busy = (_state == RecorderState.Starting || _state == RecorderState.Stopping);

            _statusDot.DotColor = recording
                ? Color.FromArgb(239, 68, 68)
                : (busy ? Color.FromArgb(245, 158, 11) : Color.FromArgb(203, 213, 225));
            _statusDot.Invalidate();

            if (_state == RecorderState.Recording) _lblStatusText.Text = "录制中";
            else if (_state == RecorderState.Starting) _lblStatusText.Text = "启动中";
            else if (_state == RecorderState.Stopping) _lblStatusText.Text = "保存中";
            else _lblStatusText.Text = "待机";

            _meter.IsRecording = recording;

            if (recording)
            {
                _btnMain.Text = "停止并保存";
                _btnMain.IconMode = 2;
                _btnMain.NormalBack = Color.FromArgb(220, 38, 38);
                _btnMain.HoverBack = Color.FromArgb(185, 28, 28);
                _btnMain.PressBack = Color.FromArgb(153, 27, 27);
            }
            else
            {
                _btnMain.Text = (_state == RecorderState.Starting) ? "正在启动…" :
                                (_state == RecorderState.Stopping) ? "正在保存…" : "开始录制";
                _btnMain.IconMode = busy ? 0 : 1;
                _btnMain.NormalBack = Color.FromArgb(37, 99, 235);
                _btnMain.HoverBack = Color.FromArgb(29, 78, 216);
                _btnMain.PressBack = Color.FromArgb(30, 64, 175);
            }
            _btnMain.Enabled = !busy;
            _btnMain.Invalidate();

            _btnChangeDir.Enabled = (_state == RecorderState.Idle);
            _btnChangeDir.Invalidate();
            _btnEditAny.Enabled = (_state == RecorderState.Idle);
            _btnEditAny.Invalidate();
            _btnEditLast.Enabled = (_state == RecorderState.Idle);
            _btnEditLast.Invalidate();

            if (!recording)
            {
                _lblFormatOrSize.Text = "48 kHz · WAV";
            }

            bool hasLast = !string.IsNullOrEmpty(_lastFilePath) && File.Exists(_lastFilePath);
            _lastFilePanel.Visible = hasLast;
            if (hasLast)
            {
                string name = Path.GetFileName(_lastFilePath);
                string summary = name + " · " + FormatBytes(_lastFileBytes);
                _lblLastFile.Text = summary;
                _toolTip.SetToolTip(_lblLastFile, _lastFilePath);
            }

            _silentCard.Visible = _showSilentHint;
            LayoutWindow();
        }

        private void ToggleRecording()
        {
            if (_state == RecorderState.Idle) StartRecording();
            else if (_state == RecorderState.Recording) StopRecording();
        }

        private void StartRecording()
        {
            try
            {
                if (!Directory.Exists(_outputDir))
                {
                    Directory.CreateDirectory(_outputDir);
                }
            }
            catch (Exception ex)
            {
                RefreshUiState("无法创建保存文件夹：" + ex.Message);
                return;
            }

            _state = RecorderState.Starting;
            _receivedAudio = false;
            _showSilentHint = false;
            _displayLevel = 0f;
            _meter.Level = 0f;
            _lblTimer.Text = "00:00:00";
            RefreshUiState("正在启动系统录音…");
            Application.DoEvents();

            string fileName = "系统录音_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".wav";
            string outPath = Path.Combine(_outputDir, fileName);

            LoopbackCaptureSession session = new LoopbackCaptureSession(outPath);
            session.OnFinished = delegate(CaptureResult res)
            {
                if (!IsDisposed && IsHandleCreated)
                {
                    try { BeginInvoke((Action)delegate { HandleSessionFinished(res); }); } catch { }
                }
            };

            string err = session.Start();
            if (!string.IsNullOrEmpty(err))
            {
                _state = RecorderState.Idle;
                _session = null;
                RefreshUiState("启动失败：" + err);
                return;
            }

            _session = session;
            _state = RecorderState.Recording;
            _stopwatch.Reset();
            _stopwatch.Start();
            RefreshUiState("正在录制系统音频");
        }

        private void StopRecording()
        {
            if (_state != RecorderState.Recording || _session == null) return;

            _state = RecorderState.Stopping;
            _stopwatch.Stop();
            RefreshUiState("正在保存…");
            _session.RequestStop();
        }

        private void HandleSessionFinished(CaptureResult res)
        {
            _stopwatch.Stop();
            _session = null;
            _state = RecorderState.Idle;
            _displayLevel = 0f;
            _meter.Level = 0f;

            string msg;
            if (res == null || res.TotalBytes <= 0 || string.IsNullOrEmpty(res.FilePath))
            {
                msg = (res != null && !string.IsNullOrEmpty(res.ErrorMessage))
                    ? res.ErrorMessage
                    : "没有采集到音频，文件未保存";
            }
            else
            {
                _lastFilePath = res.FilePath;
                _lastFileBytes = res.TotalBytes;

                if (!string.IsNullOrEmpty(res.ErrorMessage))
                {
                    msg = res.ErrorMessage;
                }
                else if (!res.ReceivedAudio)
                {
                    _showSilentHint = true;
                    msg = "已保存，但全程未检测到声音";
                }
                else
                {
                    _showSilentHint = false;
                    msg = "已保存 " + Path.GetFileName(res.FilePath);
                }
            }

            RefreshUiState(msg);
        }

        private void OnUiTick(object sender, EventArgs e)
        {
            if (_state == RecorderState.Recording && _session != null)
            {
                TimeSpan ts = _stopwatch.Elapsed;
                _lblTimer.Text = string.Format("{0:00}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);

                long bytes = _session.CurrentBytes;
                string sizeText = FormatBytes(bytes);
                if (_lblFormatOrSize.Text != sizeText)
                {
                    _lblFormatOrSize.Text = sizeText;
                    _lblFormatOrSize.Location = new Point(
                        _meter.Right - _lblFormatOrSize.PreferredWidth,
                        _lblMeterCaption.Top);
                }

                float rawPeak = _session.ConsumePeak();
                if (rawPeak > 0.0001f)
                {
                    _receivedAudio = true;
                    if (_showSilentHint)
                    {
                        _showSilentHint = false;
                        _silentCard.Visible = false;
                        LayoutWindow();
                    }
                }
                else if (!_receivedAudio && !_showSilentHint && ts.TotalSeconds >= 3.0)
                {
                    _showSilentHint = true;
                    _silentCard.Visible = true;
                    LayoutWindow();
                }

                // 人耳响度映射：让正常播放音量时电平条直观跳动
                float mapped = (rawPeak > 0.0001f)
                    ? Math.Max(0f, Math.Min(1f, (float)Math.Pow(rawPeak, 0.45)))
                    : 0f;

                if (mapped > _displayLevel)
                {
                    _displayLevel = mapped;
                }
                else
                {
                    _displayLevel = Math.Max(0f, _displayLevel - 0.045f);
                }
                _meter.Level = _displayLevel;
            }
            else if (_displayLevel > 0f)
            {
                _displayLevel = Math.Max(0f, _displayLevel - 0.08f);
                _meter.Level = _displayLevel;
            }
        }

        private void ChooseFolder()
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择录音文件的保存位置";
                fbd.ShowNewFolderButton = true;
                if (Directory.Exists(_outputDir))
                {
                    fbd.SelectedPath = _outputDir;
                }
                if (fbd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(fbd.SelectedPath))
                {
                    _outputDir = fbd.SelectedPath;
                    SaveOutputDir(_outputDir);
                    _lblDirPath.Text = _outputDir;
                    _toolTip.SetToolTip(_lblDirPath, _outputDir);
                    RefreshUiState("保存位置已更新");
                }
            }
        }

        private void OpenFolder()
        {
            try
            {
                if (!Directory.Exists(_outputDir))
                {
                    Directory.CreateDirectory(_outputDir);
                }
                Process.Start("explorer.exe", "\"" + _outputDir + "\"");
            }
            catch (Exception ex)
            {
                RefreshUiState("无法打开文件夹：" + ex.Message);
            }
        }

        private void RevealLastFile()
        {
            if (string.IsNullOrEmpty(_lastFilePath) || !File.Exists(_lastFilePath)) return;
            try
            {
                Process.Start("explorer.exe", "/select,\"" + _lastFilePath + "\"");
            }
            catch (Exception ex)
            {
                RefreshUiState("无法定位文件：" + ex.Message);
            }
        }

        private void OpenEditorPicker()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要剪切或调音量的 WAV 录音";
                ofd.Filter = "WAV 音频 (*.wav)|*.wav";
                if (Directory.Exists(_outputDir))
                {
                    ofd.InitialDirectory = _outputDir;
                }
                if (ofd.ShowDialog(this) == DialogResult.OK && File.Exists(ofd.FileName))
                {
                    OpenEditorForFile(ofd.FileName);
                }
            }
        }

        private void OpenEditorForFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
            using (AudioEditorForm editor = new AudioEditorForm(filePath))
            {
                editor.ShowDialog(this);
                if (!string.IsNullOrEmpty(editor.LastSavedPath) && File.Exists(editor.LastSavedPath))
                {
                    _lastFilePath = editor.LastSavedPath;
                    _lastFileBytes = new FileInfo(_lastFilePath).Length;
                    RefreshUiState("已保存编辑结果 " + Path.GetFileName(_lastFilePath));
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_session != null && _session.IsRunning)
            {
                _session.StopAndWait(3000);
            }
            base.OnFormClosing(e);
        }

        public void SavePreviewScreenshot(string pngPath)
        {
            Show();
            Refresh();
            Application.DoEvents();
            using (Bitmap bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
            {
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(pngPath, ImageFormat.Png);
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024L * 1024L)
            {
                return string.Format("{0:0} KB", Math.Max(0, bytes) / 1024.0);
            }
            return string.Format("{0:0.0} MB", bytes / (1024.0 * 1024.0));
        }
    }

    #endregion

    #region 入口与静默自检

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            NativeMethods.EnableHighDpi();

            if (args != null && args.Length >= 2 && string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                return RunSilentSelfTest(args[1]);
            }

            if (args != null && args.Length >= 2 && string.Equals(args[0], "--self-test-edit", StringComparison.OrdinalIgnoreCase))
            {
                return RunSilentEditSelfTest(args[1]);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args != null && args.Length >= 2 && string.Equals(args[0], "--screenshot", StringComparison.OrdinalIgnoreCase))
            {
                using (MainForm form = new MainForm())
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-2000, -2000);
                    form.SavePreviewScreenshot(args[1]);
                }
                return 0;
            }

            if (args != null && args.Length >= 3 && string.Equals(args[0], "--screenshot-editor", StringComparison.OrdinalIgnoreCase))
            {
                using (AudioEditorForm editor = new AudioEditorForm(args[1]))
                {
                    editor.StartPosition = FormStartPosition.Manual;
                    editor.Location = new Point(-2000, -2000);
                    editor.SavePreviewScreenshot(args[2], 0.15, 0.82, 145);
                }
                return 0;
            }

            Application.Run(new MainForm());
            return 0;
        }

        private static int RunSilentSelfTest(string wavPath)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(wavPath));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            LoopbackCaptureSession session = new LoopbackCaptureSession(wavPath);
            string startErr = session.Start();
            CaptureResult res = null;
            if (string.IsNullOrEmpty(startErr))
            {
                Thread.Sleep(1500);
                res = session.StopAndWait(3000);
            }
            else
            {
                res = new CaptureResult { ErrorMessage = startErr };
            }

            bool validHeader = false;
            int wavRate = 0;
            int wavChannels = 0;
            int wavBits = 0;
            long fileLen = 0;

            if (File.Exists(wavPath))
            {
                FileInfo fi = new FileInfo(wavPath);
                fileLen = fi.Length;
                if (fileLen >= 44)
                {
                    byte[] h = new byte[44];
                    using (FileStream fs = File.OpenRead(wavPath))
                    {
                        fs.Read(h, 0, 44);
                    }
                    string riff = Encoding.ASCII.GetString(h, 0, 4);
                    string wave = Encoding.ASCII.GetString(h, 8, 4);
                    wavChannels = BitConverter.ToInt16(h, 22);
                    wavRate = BitConverter.ToInt32(h, 24);
                    wavBits = BitConverter.ToInt16(h, 34);
                    validHeader = (riff == "RIFF" && wave == "WAVE" && wavRate == 48000 && wavChannels == 2 && wavBits == 16);
                }
            }

            string errJson = (res != null && !string.IsNullOrEmpty(res.ErrorMessage))
                ? ("\"" + res.ErrorMessage.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"")
                : "null";

            string json = "{\n"
                + "  \"wavPath\": \"" + wavPath.Replace("\\", "\\\\") + "\",\n"
                + "  \"bytes\": " + fileLen + ",\n"
                + "  \"validHeader\": " + (validHeader ? "true" : "false") + ",\n"
                + "  \"sampleRate\": " + wavRate + ",\n"
                + "  \"channels\": " + wavChannels + ",\n"
                + "  \"bitsPerSample\": " + wavBits + ",\n"
                + "  \"peakLevel\": " + ((res != null) ? res.PeakLevel.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) : "0") + ",\n"
                + "  \"receivedAudio\": " + ((res != null && res.ReceivedAudio) ? "true" : "false") + ",\n"
                + "  \"softwareVolumeCompensated\": " + ((res != null && res.SoftwareVolumeCompensated) ? "true" : "false") + ",\n"
                + "  \"compensationGain\": " + ((res != null) ? res.CompensationGain.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "1") + ",\n"
                + "  \"error\": " + errJson + "\n"
                + "}\n";

            File.WriteAllText(wavPath + ".json", json, Encoding.UTF8);
            return (validHeader && fileLen > 44 && (res == null || string.IsNullOrEmpty(res.ErrorMessage))) ? 0 : 1;
        }

        private static int RunSilentEditSelfTest(string outDir)
        {
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
            string srcWav = Path.Combine(outDir, "edit_src.wav");
            string dstWav = Path.Combine(outDir, "edit_dst.wav");

            // 1. 生成 4.0 秒、48kHz 双声道 16-bit 合成测试波形（峰值 0.25，不播放不出声）
            int sr = 48000;
            int totalFrames = sr * 4;
            using (WavStreamWriter w = new WavStreamWriter(srcWav, sr, 2))
            {
                float[] chunk = new float[sr * 2];
                int frameCursor = 0;
                while (frameCursor < totalFrames)
                {
                    int frames = Math.Min(chunk.Length / 2, totalFrames - frameCursor);
                    for (int f = 0; f < frames; f++)
                    {
                        double t = (frameCursor + f) / (double)sr;
                        float env = 0.25f * (float)(0.35 + 0.65 * Math.Abs(Math.Sin(Math.PI * t * 1.25)));
                        float s = env * (float)Math.Sin(2.0 * Math.PI * 440.0 * t);
                        chunk[f * 2] = s;
                        chunk[f * 2 + 1] = s;
                    }
                    w.WriteStereoFloatSamples(chunk, frames * 2);
                    frameCursor += frames;
                }
            }

            // 2. 全面测试：删左边 -> 删右边 -> 剪掉中间 -> 撤销 -> 局部包络 -> 200%音量导出
            EditableWavAudio loaded = EditableWavAudio.Load(srcWav);
            double d0 = loaded.DurationSeconds; // 4.0s

            bool okLeft = loaded.DeleteLeft(sr / 2); // 删左侧 0.5s -> 3.5s
            double dAfterLeft = loaded.DurationSeconds;

            bool okRight = loaded.DeleteRight(sr * 3); // 保留前 3.0s -> 3.0s
            double dAfterRight = loaded.DurationSeconds;

            bool okMid = loaded.DeleteMiddleRange(sr * 1, sr * 2); // 从中间剪掉 1.0s -> 2.0s
            double dAfterMid = loaded.DurationSeconds;

            bool okUndo = loaded.Undo(); // 撤销 -> 恢复 3.0s
            double dAfterUndo = loaded.DurationSeconds;

            // 再剪一次中间导出并测 200% 音量
            loaded.DeleteMiddleRange(sr * 1, sr * 2); // 2.0s
            float[] zoomEnv = loaded.ComputeVisibleEnvelope(sr / 2, sr, 80);
            float envMax = 0f;
            for (int i = 0; i < zoomEnv.Length; i++) if (zoomEnv[i] > envMax) envMax = zoomEnv[i];

            float origPeak = loaded.GlobalPeak;
            loaded.ExportSlice(dstWav, 0, loaded.TotalFrames, 2.0f);

            EditableWavAudio edited = EditableWavAudio.Load(dstWav);
            float ratio = (origPeak > 0.001f) ? (edited.GlobalPeak / origPeak) : 0f;

            bool passed = okLeft && okRight && okMid && okUndo
                && Math.Abs(d0 - 4.0) < 0.005
                && Math.Abs(dAfterLeft - 3.5) < 0.005
                && Math.Abs(dAfterRight - 3.0) < 0.005
                && Math.Abs(dAfterMid - 2.0) < 0.005
                && Math.Abs(dAfterUndo - 3.0) < 0.005
                && Math.Abs(edited.DurationSeconds - 2.0) < 0.005
                && envMax > 0.1f
                && Math.Abs(ratio - 2.0f) < 0.05f;

            string json = "{\n"
                + "  \"srcDuration\": " + d0.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
                + "  \"afterDeleteLeft\": " + dAfterLeft.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
                + "  \"afterDeleteRight\": " + dAfterRight.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
                + "  \"afterCutMiddle\": " + dAfterMid.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
                + "  \"afterUndo\": " + dAfterUndo.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
                + "  \"exportedDuration\": " + edited.DurationSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
                + "  \"zoomEnvPeak\": " + envMax.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
                + "  \"gainRatio\": " + ratio.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + ",\n"
                + "  \"passed\": " + (passed ? "true" : "false") + "\n"
                + "}\n";
            File.WriteAllText(Path.Combine(outDir, "edit_selftest.json"), json, Encoding.UTF8);
            return passed ? 0 : 1;
        }
    }

    #endregion
}
