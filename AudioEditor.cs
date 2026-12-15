// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Wayne Wang (GitHub: @jerrykimo)
// 简易 WAV 音频编辑器：
// - 横向（时间轴）与纵向（幅度）波形缩放 + 时间刻度尺 + 平移滚动条
// - 播放/暂停游标留在原地（支持空格键）
// - 以游标删左边、删右边、框选剪掉中间（含微淡化防爆音）、从游标一分为二切分、多步撤销
// - 0%~300% 音量调节 / 一键自动平衡 + 另存为 / 覆盖原文件
// 零第三方依赖，直接调用 Windows 系统自带 winmm.dll 与 GDI+。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SystemAudioRecorder
{
    #region WAV 读取、内存编辑（删左/删右/剪中间/拆分/撤销）与导出

    internal sealed class EditableWavAudio
    {
        public string FilePath;
        public int SampleRate;
        public short Channels;
        public short[] Samples; // Interleaved 16-bit PCM

        private readonly Stack<short[]> _undoStack = new Stack<short[]>();
        private const int MaxUndoSteps = 20;

        public int TotalFrames { get { return (Channels > 0 && Samples != null) ? (Samples.Length / Channels) : 0; } }
        public double DurationSeconds { get { return SampleRate > 0 ? ((double)TotalFrames / SampleRate) : 0.0; } }
        public bool CanUndo { get { return _undoStack.Count > 0; } }
        public int UndoCount { get { return _undoStack.Count; } }
        public float GlobalPeak { get; private set; }

        public static EditableWavAudio Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("找不到指定的音频文件", path);
            }

            FileInfo fi = new FileInfo(path);
            if (fi.Length < 44)
            {
                throw new InvalidDataException("文件太小，不是有效的 WAV 音频");
            }
            if (fi.Length > 350L * 1024L * 1024L)
            {
                throw new InvalidOperationException("文件超过 350 MB，暂不适合用简易编辑器直接载入");
            }

            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (BinaryReader br = new BinaryReader(fs))
            {
                string riff = Encoding.ASCII.GetString(br.ReadBytes(4));
                br.ReadUInt32();
                string wave = Encoding.ASCII.GetString(br.ReadBytes(4));
                if (riff != "RIFF" || wave != "WAVE")
                {
                    throw new InvalidDataException("目前仅支持标准 WAV 音频文件");
                }

                ushort audioFormat = 0;
                ushort channels = 0;
                int sampleRate = 0;
                ushort bitsPerSample = 0;
                bool foundFmt = false;
                byte[] rawData = null;

                while (fs.Position + 8 <= fs.Length)
                {
                    string chunkId = Encoding.ASCII.GetString(br.ReadBytes(4));
                    uint chunkSize = br.ReadUInt32();
                    long chunkStart = fs.Position;
                    long remaining = fs.Length - chunkStart;
                    uint safeSize = (chunkSize > remaining) ? (uint)remaining : chunkSize;

                    if (chunkId == "fmt " && safeSize >= 16)
                    {
                        audioFormat = br.ReadUInt16();
                        channels = br.ReadUInt16();
                        sampleRate = br.ReadInt32();
                        br.ReadInt32();
                        br.ReadUInt16();
                        bitsPerSample = br.ReadUInt16();

                        if (audioFormat == 0xFFFE && safeSize >= 40)
                        {
                            fs.Seek(chunkStart + 24, SeekOrigin.Begin);
                            int subFmt = br.ReadInt32();
                            audioFormat = (ushort)subFmt;
                        }
                        foundFmt = true;
                    }
                    else if (chunkId == "data")
                    {
                        rawData = br.ReadBytes((int)safeSize);
                    }

                    long nextPos = chunkStart + chunkSize + (chunkSize % 2);
                    if (nextPos <= chunkStart || nextPos > fs.Length) break;
                    fs.Seek(nextPos, SeekOrigin.Begin);
                }

                if (!foundFmt || rawData == null || rawData.Length == 0 || channels == 0 || sampleRate <= 0)
                {
                    throw new InvalidDataException("无法读取 WAV 音频数据，文件可能已损坏");
                }

                short[] pcm = DecodeToInt16(rawData, audioFormat, bitsPerSample);
                int alignedLen = pcm.Length - (pcm.Length % channels);
                if (alignedLen != pcm.Length)
                {
                    Array.Resize(ref pcm, alignedLen);
                }

                EditableWavAudio audio = new EditableWavAudio
                {
                    FilePath = path,
                    SampleRate = sampleRate,
                    Channels = (short)channels,
                    Samples = pcm
                };
                audio.RecomputeGlobalPeak();
                return audio;
            }
        }

        private static short[] DecodeToInt16(byte[] raw, ushort audioFormat, ushort bitsPerSample)
        {
            if (audioFormat == 1 && bitsPerSample == 16)
            {
                int count = raw.Length / 2;
                short[] pcm = new short[count];
                Buffer.BlockCopy(raw, 0, pcm, 0, count * 2);
                return pcm;
            }
            if (audioFormat == 1 && bitsPerSample == 24)
            {
                int count = raw.Length / 3;
                short[] pcm = new short[count];
                for (int i = 0; i < count; i++)
                {
                    int off = i * 3;
                    int val = raw[off] | (raw[off + 1] << 8) | ((sbyte)raw[off + 2] << 16);
                    pcm[i] = (short)(val >> 8);
                }
                return pcm;
            }
            if (audioFormat == 1 && bitsPerSample == 32)
            {
                int count = raw.Length / 4;
                short[] pcm = new short[count];
                for (int i = 0; i < count; i++)
                {
                    int val = BitConverter.ToInt32(raw, i * 4);
                    pcm[i] = (short)(val >> 16);
                }
                return pcm;
            }
            if (audioFormat == 3 && bitsPerSample == 32)
            {
                int count = raw.Length / 4;
                short[] pcm = new short[count];
                for (int i = 0; i < count; i++)
                {
                    float f = BitConverter.ToSingle(raw, i * 4);
                    if (f > 1f) f = 1f;
                    else if (f < -1f) f = -1f;
                    pcm[i] = (short)Math.Round(f * 32767f);
                }
                return pcm;
            }
            throw new NotSupportedException("暂不支持该 WAV 编码格式（仅支持 16/24/32-bit PCM 或 32-bit 浮点 WAV）");
        }

        private void PushUndoSnapshot()
        {
            if (Samples == null) return;
            if (_undoStack.Count >= MaxUndoSteps)
            {
                // 超过步数上限时丢弃最早一条
                short[][] items = _undoStack.ToArray(); // top -> bottom
                _undoStack.Clear();
                for (int i = Math.Min(items.Length - 1, MaxUndoSteps - 2); i >= 0; i--)
                {
                    _undoStack.Push(items[i]);
                }
            }
            short[] copy = new short[Samples.Length];
            Buffer.BlockCopy(Samples, 0, copy, 0, Samples.Length * 2);
            _undoStack.Push(copy);
        }

        public bool Undo()
        {
            if (_undoStack.Count == 0) return false;
            Samples = _undoStack.Pop();
            RecomputeGlobalPeak();
            return true;
        }

        public void RecomputeGlobalPeak()
        {
            GlobalPeak = ComputeRangePeak(0, TotalFrames);
        }

        /// <summary>
        /// 按当前可见帧范围动态采样包络，横向放大到 64x 时波形依旧清晰锐利。
        /// </summary>
        public float[] ComputeVisibleEnvelope(int viewStartFrame, int viewEndFrame, int barCount)
        {
            if (barCount <= 0) return new float[0];
            float[] env = new float[barCount];
            int total = TotalFrames;
            if (total <= 0 || Samples == null) return env;

            int s = Math.Max(0, Math.Min(total - 1, viewStartFrame));
            int e = Math.Max(s + 1, Math.Min(total, viewEndFrame));
            int spanFrames = e - s;
            int ch = Channels;

            for (int b = 0; b < barCount; b++)
            {
                int f0 = s + (int)((long)b * spanFrames / barCount);
                int f1 = s + (int)((long)(b + 1) * spanFrames / barCount);
                if (f1 <= f0) f1 = Math.Min(total, f0 + 1);

                int seg = f1 - f0;
                int step = Math.Max(1, seg / 96);

                int maxAbs = 0;
                for (int f = f0; f < f1; f += step)
                {
                    int baseIdx = f * ch;
                    for (int c = 0; c < ch; c++)
                    {
                        int v = Samples[baseIdx + c];
                        int a = (v == short.MinValue) ? 32768 : Math.Abs(v);
                        if (a > maxAbs) maxAbs = a;
                    }
                }
                env[b] = maxAbs / 32768f;
            }
            return env;
        }

        public float ComputeRangePeak(int startFrame, int endFrame)
        {
            int s = Math.Max(0, Math.Min(TotalFrames, startFrame));
            int e = Math.Max(s, Math.Min(TotalFrames, endFrame));
            int ch = Channels;
            int maxAbs = 0;
            for (int f = s; f < e; f++)
            {
                int baseIdx = f * ch;
                for (int c = 0; c < ch; c++)
                {
                    int v = Samples[baseIdx + c];
                    int a = (v == short.MinValue) ? 32768 : Math.Abs(v);
                    if (a > maxAbs) maxAbs = a;
                }
            }
            return maxAbs / 32768f;
        }

        /// <summary>
        /// 删除游标左侧 [0, cutFrame)
        /// </summary>
        public bool DeleteLeft(int cutFrame)
        {
            int total = TotalFrames;
            if (cutFrame <= 0 || cutFrame >= total) return false;

            PushUndoSnapshot();
            int ch = Channels;
            int keepFrames = total - cutFrame;
            short[] next = new short[keepFrames * ch];
            Buffer.BlockCopy(Samples, cutFrame * ch * 2, next, 0, keepFrames * ch * 2);
            ApplyEdgeMicroFadeIn(next, ch, Math.Min(keepFrames, SampleRate / 300)); // ~3ms 防爆音
            Samples = next;
            RecomputeGlobalPeak();
            return true;
        }

        /// <summary>
        /// 删除游标右侧 [cutFrame, TotalFrames)
        /// </summary>
        public bool DeleteRight(int cutFrame)
        {
            int total = TotalFrames;
            if (cutFrame <= 0 || cutFrame >= total) return false;

            PushUndoSnapshot();
            int ch = Channels;
            short[] next = new short[cutFrame * ch];
            Buffer.BlockCopy(Samples, 0, next, 0, cutFrame * ch * 2);
            ApplyEdgeMicroFadeOut(next, ch, Math.Min(cutFrame, SampleRate / 300));
            Samples = next;
            RecomputeGlobalPeak();
            return true;
        }

        /// <summary>
        /// 从中间剪掉选区 [startFrame, endFrame)，前后两段平滑拼接
        /// </summary>
        public bool DeleteMiddleRange(int startFrame, int endFrame)
        {
            int total = TotalFrames;
            int s = Math.Max(0, Math.Min(total, startFrame));
            int e = Math.Max(s, Math.Min(total, endFrame));
            int cutFrames = e - s;
            if (cutFrames <= 0 || cutFrames >= total) return false;

            PushUndoSnapshot();
            int ch = Channels;
            int leftFrames = s;
            int rightFrames = total - e;
            int newFrames = leftFrames + rightFrames;
            short[] next = new short[newFrames * ch];

            if (leftFrames > 0)
            {
                Buffer.BlockCopy(Samples, 0, next, 0, leftFrames * ch * 2);
            }
            if (rightFrames > 0)
            {
                Buffer.BlockCopy(Samples, e * ch * 2, next, leftFrames * ch * 2, rightFrames * ch * 2);
            }

            // 拼接缝隙前后 3ms 微平滑，彻底避免剪切点出现“咔哒”声
            int fadeFrames = Math.Max(1, SampleRate / 333);
            if (leftFrames > 0 && rightFrames > 0)
            {
                int lf = Math.Min(leftFrames, fadeFrames);
                for (int i = 0; i < lf; i++)
                {
                    float w = 1.0f - (float)(i + 1) / (lf + 1);
                    int fIdx = leftFrames - lf + i;
                    for (int c = 0; c < ch; c++)
                    {
                        next[fIdx * ch + c] = (short)Math.Round(next[fIdx * ch + c] * w);
                    }
                }
                int rf = Math.Min(rightFrames, fadeFrames);
                for (int i = 0; i < rf; i++)
                {
                    float w = (float)(i + 1) / (rf + 1);
                    int fIdx = leftFrames + i;
                    for (int c = 0; c < ch; c++)
                    {
                        next[fIdx * ch + c] = (short)Math.Round(next[fIdx * ch + c] * w);
                    }
                }
            }

            Samples = next;
            RecomputeGlobalPeak();
            return true;
        }

        /// <summary>
        /// 只保留选区 [startFrame, endFrame)
        /// </summary>
        public bool KeepOnlyRange(int startFrame, int endFrame)
        {
            int total = TotalFrames;
            int s = Math.Max(0, Math.Min(total, startFrame));
            int e = Math.Max(s, Math.Min(total, endFrame));
            int keepFrames = e - s;
            if (keepFrames <= 0 || (s == 0 && e == total)) return false;

            PushUndoSnapshot();
            int ch = Channels;
            short[] next = new short[keepFrames * ch];
            Buffer.BlockCopy(Samples, s * ch * 2, next, 0, keepFrames * ch * 2);
            ApplyEdgeMicroFadeIn(next, ch, Math.Min(keepFrames, SampleRate / 300));
            ApplyEdgeMicroFadeOut(next, ch, Math.Min(keepFrames, SampleRate / 300));
            Samples = next;
            RecomputeGlobalPeak();
            return true;
        }

        private static void ApplyEdgeMicroFadeIn(short[] buf, int ch, int fadeFrames)
        {
            for (int f = 0; f < fadeFrames; f++)
            {
                float w = (float)f / Math.Max(1, fadeFrames);
                for (int c = 0; c < ch; c++)
                {
                    buf[f * ch + c] = (short)Math.Round(buf[f * ch + c] * w);
                }
            }
        }

        private static void ApplyEdgeMicroFadeOut(short[] buf, int ch, int fadeFrames)
        {
            int totalFrames = buf.Length / ch;
            for (int i = 0; i < fadeFrames; i++)
            {
                int f = totalFrames - fadeFrames + i;
                float w = (float)(fadeFrames - 1 - i) / Math.Max(1, fadeFrames);
                for (int c = 0; c < ch; c++)
                {
                    buf[f * ch + c] = (short)Math.Round(buf[f * ch + c] * w);
                }
            }
        }

        public byte[] RenderSliceToPcmBytes(int startFrame, int endFrame, float gain)
        {
            int s = Math.Max(0, Math.Min(TotalFrames, startFrame));
            int e = Math.Max(s, Math.Min(TotalFrames, endFrame));
            int frameCount = e - s;
            if (frameCount <= 0) return new byte[0];

            int ch = Channels;
            int sampleStart = s * ch;
            int sampleCount = frameCount * ch;
            byte[] outBytes = new byte[sampleCount * 2];

            int off = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                float scaled = Samples[sampleStart + i] * gain;
                int clamped = (int)Math.Round(scaled);
                if (clamped > 32767) clamped = 32767;
                else if (clamped < -32768) clamped = -32768;
                short val = (short)clamped;
                outBytes[off++] = (byte)(val & 0xFF);
                outBytes[off++] = (byte)((val >> 8) & 0xFF);
            }
            return outBytes;
        }

        public void ExportSlice(string destPath, int startFrame, int endFrame, float gain)
        {
            byte[] pcmBytes = RenderSliceToPcmBytes(startFrame, endFrame, gain);
            if (pcmBytes.Length == 0)
            {
                throw new InvalidOperationException("保留的音频区间不能为空");
            }

            string dir = Path.GetDirectoryName(Path.GetFullPath(destPath));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tempPath = destPath + ".tmp_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                using (FileStream fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    uint dataSize = (uint)pcmBytes.Length;
                    uint riffSize = 36U + dataSize;
                    short bitsPerSample = 16;
                    short blockAlign = (short)(Channels * 2);
                    int byteRate = SampleRate * blockAlign;

                    byte[] hdr = new byte[44];
                    Buffer.BlockCopy(Encoding.ASCII.GetBytes("RIFF"), 0, hdr, 0, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(riffSize), 0, hdr, 4, 4);
                    Buffer.BlockCopy(Encoding.ASCII.GetBytes("WAVE"), 0, hdr, 8, 4);
                    Buffer.BlockCopy(Encoding.ASCII.GetBytes("fmt "), 0, hdr, 12, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(16), 0, hdr, 16, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes((short)1), 0, hdr, 20, 2);
                    Buffer.BlockCopy(BitConverter.GetBytes(Channels), 0, hdr, 22, 2);
                    Buffer.BlockCopy(BitConverter.GetBytes(SampleRate), 0, hdr, 24, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(byteRate), 0, hdr, 28, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(blockAlign), 0, hdr, 32, 2);
                    Buffer.BlockCopy(BitConverter.GetBytes(bitsPerSample), 0, hdr, 34, 2);
                    Buffer.BlockCopy(Encoding.ASCII.GetBytes("data"), 0, hdr, 36, 4);
                    Buffer.BlockCopy(BitConverter.GetBytes(dataSize), 0, hdr, 40, 4);

                    fs.Write(hdr, 0, 44);
                    fs.Write(pcmBytes, 0, pcmBytes.Length);
                    fs.Flush();
                }

                if (File.Exists(destPath))
                {
                    File.Delete(destPath);
                }
                File.Move(tempPath, destPath);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }
    }

    #endregion

    #region 轻量 winmm waveOut 试听播放器（带实时播放进度）

    internal sealed class WaveOutPlayer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MMTIME
        {
            public uint wType;
            public uint value1;
            public uint value2;
        }

        private const uint TIME_SAMPLES = 0x0002;
        private const uint WHDR_DONE = 0x00000001;

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr hWaveOut, int uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, int fdwOpen);

        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);

        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);

        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);

        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr hWaveOut);

        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr hWaveOut);

        [DllImport("winmm.dll")]
        private static extern int waveOutGetPosition(IntPtr hWaveOut, ref MMTIME pmmt, int cbmmt);

        private IntPtr _hWaveOut = IntPtr.Zero;
        private IntPtr _hdrPtr = IntPtr.Zero;
        private GCHandle _pcmPin;
        private bool _isPinned;
        private int _totalFrames;
        private int _startFrameOffset;

        public bool IsPlaying
        {
            get
            {
                if (_hWaveOut == IntPtr.Zero || _hdrPtr == IntPtr.Zero) return false;
                WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(_hdrPtr, typeof(WAVEHDR));
                return (hdr.dwFlags & WHDR_DONE) == 0;
            }
        }

        public int CurrentAbsoluteFrame
        {
            get
            {
                if (_hWaveOut == IntPtr.Zero) return _startFrameOffset;
                MMTIME mm = new MMTIME { wType = TIME_SAMPLES };
                if (waveOutGetPosition(_hWaveOut, ref mm, Marshal.SizeOf(typeof(MMTIME))) == 0 && mm.wType == TIME_SAMPLES)
                {
                    int played = (int)Math.Min((uint)_totalFrames, mm.value1);
                    return _startFrameOffset + played;
                }
                return _startFrameOffset;
            }
        }

        public void Play(byte[] pcmBytes, int sampleRate, short channels, int startFrameOffset)
        {
            Stop();
            if (pcmBytes == null || pcmBytes.Length == 0) return;

            _startFrameOffset = startFrameOffset;
            _totalFrames = pcmBytes.Length / (channels * 2);

            WAVEFORMATEX fmt = new WAVEFORMATEX
            {
                wFormatTag = 1,
                nChannels = (ushort)channels,
                nSamplesPerSec = (uint)sampleRate,
                wBitsPerSample = 16,
                nBlockAlign = (ushort)(channels * 2),
                nAvgBytesPerSec = (uint)(sampleRate * channels * 2),
                cbSize = 0
            };

            IntPtr hOut;
            int res = waveOutOpen(out hOut, -1, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
            if (res != 0)
            {
                throw new InvalidOperationException("无法打开系统播放设备进行试听（错误码 " + res + "）");
            }

            _hWaveOut = hOut;
            _pcmPin = GCHandle.Alloc(pcmBytes, GCHandleType.Pinned);
            _isPinned = true;

            WAVEHDR hdr = new WAVEHDR
            {
                lpData = _pcmPin.AddrOfPinnedObject(),
                dwBufferLength = (uint)pcmBytes.Length,
                dwFlags = 0
            };

            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            _hdrPtr = Marshal.AllocHGlobal(hdrSize);
            Marshal.StructureToPtr(hdr, _hdrPtr, false);

            int rPrep = waveOutPrepareHeader(_hWaveOut, _hdrPtr, hdrSize);
            if (rPrep != 0)
            {
                Stop();
                throw new InvalidOperationException("准备音频播放缓冲失败（错误码 " + rPrep + "）");
            }

            int rWrite = waveOutWrite(_hWaveOut, _hdrPtr, hdrSize);
            if (rWrite != 0)
            {
                Stop();
                throw new InvalidOperationException("启动试听失败（错误码 " + rWrite + "）");
            }
        }

        public void Stop()
        {
            if (_hWaveOut != IntPtr.Zero)
            {
                try { waveOutReset(_hWaveOut); } catch { }
                if (_hdrPtr != IntPtr.Zero)
                {
                    try { waveOutUnprepareHeader(_hWaveOut, _hdrPtr, Marshal.SizeOf(typeof(WAVEHDR))); } catch { }
                }
                try { waveOutClose(_hWaveOut); } catch { }
                _hWaveOut = IntPtr.Zero;
            }
            if (_hdrPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_hdrPtr);
                _hdrPtr = IntPtr.Zero;
            }
            if (_isPinned)
            {
                _pcmPin.Free();
                _isPinned = false;
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }

    #endregion

    #region 专业级极简波形画布（横纵缩放 + 刻度尺 + 滚动条 + 常驻游标 + 拖选区）

    internal sealed class WaveformEditorControl : Control
    {
        private EditableWavAudio _audio;

        // 视口与缩放
        private double _zoomX = 1.0;       // 1x ~ 64x 横向时间轴缩放
        private double _zoomY = 1.0;       // 1x ~ 16x 纵向波形幅度显示放大
        private double _viewStart = 0.0;   // 可见区域左边界 [0, 1 - ViewSpan]

        // 游标与选区（全音频归一化比例 0..1）
        private double _cursorRatio = 0.0;
        private bool _hasSelection = false;
        private double _selStart = 0.0;
        private double _selEnd = 0.0;

        // 真实音量增益（影响显示高度及过载标红判断）
        private float _gain = 1.0f;

        // 交互状态：0=none, 1=drag selection, 2=drag sel start, 3=drag sel end, 4=drag scrollbar, 5=drag ruler/cursor
        private int _dragMode = 0;
        private double _dragAnchorRatio = 0.0;
        private int _mouseDownX = 0;
        private double _scrollDragOffset = 0.0;

        // 缓存可见包络，避免仅游标移动时重算包络
        private float[] _cachedEnv;
        private int _cachedStartFrame = -1;
        private int _cachedEndFrame = -1;
        private int _cachedBarCount = -1;
        private short[] _cachedSamplesRef;

        public event EventHandler StateChanged;
        public event EventHandler<double> CursorMovedByUser;
        public event EventHandler ZoomChanged;

        public double ZoomX { get { return _zoomX; } }
        public double ZoomY { get { return _zoomY; } }
        public double ViewSpan { get { return 1.0 / Math.Max(1.0, _zoomX); } }
        public double ViewStart { get { return _viewStart; } }
        public double ViewEnd { get { return Math.Min(1.0, _viewStart + ViewSpan); } }

        public double CursorRatio
        {
            get { return _cursorRatio; }
            set
            {
                double v = Clamp01(value);
                if (Math.Abs(v - _cursorRatio) > 0.00001)
                {
                    _cursorRatio = v;
                    Invalidate();
                    RaiseStateChanged();
                }
            }
        }

        public bool HasSelection { get { return _hasSelection && (_selEnd - _selStart) > 0.0005; } }
        public double SelectionStart { get { return _selStart; } }
        public double SelectionEnd { get { return _selEnd; } }

        public float Gain
        {
            get { return _gain; }
            set
            {
                if (Math.Abs(value - _gain) > 0.001f)
                {
                    _gain = value;
                    Invalidate();
                }
            }
        }

        public WaveformEditorControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(15, 23, 42);
            Cursor = Cursors.Default;
        }

        public void SetAudio(EditableWavAudio audio, bool resetView)
        {
            _audio = audio;
            InvalidateEnvelopeCache();
            if (resetView)
            {
                _zoomX = 1.0;
                _zoomY = 1.0;
                _viewStart = 0.0;
                _cursorRatio = 0.0;
                _hasSelection = false;
                _selStart = 0.0;
                _selEnd = 0.0;
            }
            else
            {
                _cursorRatio = Clamp01(_cursorRatio);
                _hasSelection = false;
                _selStart = 0.0;
                _selEnd = 0.0;
                ClampViewStart();
            }
            Invalidate();
            RaiseZoomChanged();
            RaiseStateChanged();
        }

        public void InvalidateEnvelopeCache()
        {
            _cachedEnv = null;
            _cachedStartFrame = -1;
            _cachedEndFrame = -1;
            _cachedBarCount = -1;
            _cachedSamplesRef = null;
        }

        public void SetZoomX(double newZoomX, double anchorRatio)
        {
            double clamped = Math.Max(1.0, Math.Min(64.0, newZoomX));
            if (Math.Abs(clamped - _zoomX) < 0.01) return;

            double oldSpan = ViewSpan;
            double rel = (oldSpan > 0) ? ((anchorRatio - _viewStart) / oldSpan) : 0.5;
            rel = Math.Max(0.0, Math.Min(1.0, rel));

            _zoomX = clamped;
            _viewStart = anchorRatio - rel * ViewSpan;
            ClampViewStart();
            Invalidate();
            RaiseZoomChanged();
        }

        public void SetZoomY(double newZoomY)
        {
            double clamped = Math.Max(1.0, Math.Min(16.0, newZoomY));
            if (Math.Abs(clamped - _zoomY) < 0.01) return;
            _zoomY = clamped;
            Invalidate();
            RaiseZoomChanged();
        }

        public void ResetView()
        {
            _zoomX = 1.0;
            _zoomY = 1.0;
            _viewStart = 0.0;
            Invalidate();
            RaiseZoomChanged();
        }

        public void EnsureRatioVisible(double ratio)
        {
            if (_zoomX <= 1.001) return;
            double span = ViewSpan;
            if (ratio < _viewStart + span * 0.05)
            {
                _viewStart = ratio - span * 0.12;
                ClampViewStart();
                Invalidate();
            }
            else if (ratio > _viewStart + span * 0.95)
            {
                _viewStart = ratio - span * 0.20;
                ClampViewStart();
                Invalidate();
            }
        }

        public void SetSelection(double startRatio, double endRatio)
        {
            double s = Clamp01(Math.Min(startRatio, endRatio));
            double e = Clamp01(Math.Max(startRatio, endRatio));
            if (e - s < 0.0005)
            {
                ClearSelection();
                return;
            }
            _hasSelection = true;
            _selStart = s;
            _selEnd = e;
            Invalidate();
            RaiseStateChanged();
        }

        public void ClearSelection()
        {
            if (!_hasSelection) return;
            _hasSelection = false;
            _selStart = 0.0;
            _selEnd = 0.0;
            Invalidate();
            RaiseStateChanged();
        }

        public void SetSelectionStartToCursor()
        {
            if (!_hasSelection)
            {
                double e = (_cursorRatio < 0.995) ? 1.0 : _cursorRatio;
                SetSelection(_cursorRatio, e);
            }
            else if (_cursorRatio < _selEnd)
            {
                SetSelection(_cursorRatio, _selEnd);
            }
            else
            {
                SetSelection(_selEnd, _cursorRatio);
            }
        }

        public void SetSelectionEndToCursor()
        {
            if (!_hasSelection)
            {
                double s = (_cursorRatio > 0.005) ? 0.0 : _cursorRatio;
                SetSelection(s, _cursorRatio);
            }
            else if (_cursorRatio > _selStart)
            {
                SetSelection(_selStart, _cursorRatio);
            }
            else
            {
                SetSelection(_cursorRatio, _selStart);
            }
        }

        private void ClampViewStart()
        {
            double maxStart = Math.Max(0.0, 1.0 - ViewSpan);
            if (_viewStart < 0.0) _viewStart = 0.0;
            if (_viewStart > maxStart) _viewStart = maxStart;
        }

        private static double Clamp01(double v)
        {
            return Math.Max(0.0, Math.Min(1.0, v));
        }

        private RectangleF RulerRect()
        {
            return new RectangleF(10f, 4f, Math.Max(20f, Width - 20f), 20f);
        }

        private RectangleF ScrollTrackRect()
        {
            return new RectangleF(10f, Height - 14f, Math.Max(20f, Width - 20f), 8f);
        }

        private RectangleF ScrollThumbRect()
        {
            RectangleF track = ScrollTrackRect();
            float thumbW = Math.Max(28f, (float)(track.Width * ViewSpan));
            double maxStart = Math.Max(0.0001, 1.0 - ViewSpan);
            float tx = track.Left + (float)((_viewStart / maxStart) * (track.Width - thumbW));
            if (_zoomX <= 1.001) tx = track.Left;
            return new RectangleF(tx, track.Top, thumbW, track.Height);
        }

        private RectangleF WaveRect()
        {
            float top = 26f;
            float bottom = (_zoomX > 1.001) ? (Height - 20f) : (Height - 10f);
            return new RectangleF(10f, top, Math.Max(20f, Width - 20f), Math.Max(30f, bottom - top));
        }

        private float RatioToX(double r, RectangleF box)
        {
            return box.Left + (float)(((r - _viewStart) / ViewSpan) * box.Width);
        }

        private double XToRatio(float x, RectangleF box)
        {
            double rel = (x - box.Left) / Math.Max(1f, box.Width);
            return Clamp01(_viewStart + rel * ViewSpan);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_audio == null) return;

            bool ctrl = (Control.ModifierKeys & Keys.Control) != 0;
            bool shift = (Control.ModifierKeys & Keys.Shift) != 0;
            RectangleF box = WaveRect();

            if (ctrl)
            {
                double factor = e.Delta > 0 ? 1.4 : (1.0 / 1.4);
                SetZoomY(_zoomY * factor);
            }
            else if (shift && _zoomX > 1.001)
            {
                double delta = (e.Delta > 0 ? -0.15 : 0.15) * ViewSpan;
                _viewStart += delta;
                ClampViewStart();
                Invalidate();
            }
            else
            {
                double anchor = XToRatio(e.X, box);
                double factor = e.Delta > 0 ? 1.5 : (1.0 / 1.5);
                SetZoomX(_zoomX * factor, anchor);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left || _audio == null) return;

            // 1. 底部滚动条交互
            if (_zoomX > 1.001)
            {
                RectangleF track = ScrollTrackRect();
                RectangleF trackHit = new RectangleF(track.X, track.Y - 4f, track.Width, track.Height + 8f);
                if (trackHit.Contains(e.X, e.Y))
                {
                    RectangleF thumb = ScrollThumbRect();
                    if (e.X >= thumb.Left && e.X <= thumb.Right)
                    {
                        _scrollDragOffset = e.X - thumb.Left;
                    }
                    else
                    {
                        _scrollDragOffset = thumb.Width / 2f;
                        UpdateScrollFromMouseX(e.X);
                    }
                    _dragMode = 4;
                    Capture = true;
                    return;
                }
            }

            RectangleF wave = WaveRect();
            RectangleF ruler = RulerRect();

            // 2. 顶部时间刻度尺：拖游标
            if (e.Y <= ruler.Bottom + 2f)
            {
                double r = XToRatio(e.X, wave);
                _dragMode = 5;
                Capture = true;
                _cursorRatio = r;
                Invalidate();
                RaiseStateChanged();
                if (CursorMovedByUser != null) CursorMovedByUser(this, r);
                return;
            }

            // 3. 检测是否点中现有选区边缘手柄
            if (HasSelection)
            {
                float sx = RatioToX(_selStart, wave);
                float ex = RatioToX(_selEnd, wave);
                float ds = Math.Abs(e.X - sx);
                float de = Math.Abs(e.X - ex);
                if (ds <= 10f && ds <= de)
                {
                    _dragMode = 2;
                    Capture = true;
                    return;
                }
                if (de <= 10f)
                {
                    _dragMode = 3;
                    Capture = true;
                    return;
                }
            }

            // 4. 点波形区：先将游标落位；若按住拖动超过 4px 则拉出选区
            double clicked = XToRatio(e.X, wave);
            _mouseDownX = e.X;
            _dragAnchorRatio = clicked;
            _dragMode = 1;
            Capture = true;
            _cursorRatio = clicked;
            Invalidate();
            RaiseStateChanged();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_audio == null) return;

            RectangleF wave = WaveRect();

            if (_dragMode == 4)
            {
                UpdateScrollFromMouseX(e.X);
                return;
            }
            if (_dragMode == 5)
            {
                double r = XToRatio(e.X, wave);
                _cursorRatio = r;
                Invalidate();
                RaiseStateChanged();
                return;
            }
            if (_dragMode == 2)
            {
                double r = XToRatio(e.X, wave);
                if (r < _selEnd - 0.0005)
                {
                    _selStart = r;
                    _cursorRatio = r;
                    Invalidate();
                    RaiseStateChanged();
                }
                Cursor = Cursors.SizeWE;
                return;
            }
            if (_dragMode == 3)
            {
                double r = XToRatio(e.X, wave);
                if (r > _selStart + 0.0005)
                {
                    _selEnd = r;
                    _cursorRatio = r;
                    Invalidate();
                    RaiseStateChanged();
                }
                Cursor = Cursors.SizeWE;
                return;
            }
            if (_dragMode == 1)
            {
                if (Math.Abs(e.X - _mouseDownX) >= 4)
                {
                    double cur = XToRatio(e.X, wave);
                    _hasSelection = true;
                    _selStart = Math.Min(_dragAnchorRatio, cur);
                    _selEnd = Math.Max(_dragAnchorRatio, cur);
                    _cursorRatio = _selStart;
                    Invalidate();
                    RaiseStateChanged();
                }
                return;
            }

            // Hover 指针提示
            if (HasSelection)
            {
                float sx = RatioToX(_selStart, wave);
                float ex = RatioToX(_selEnd, wave);
                if (Math.Abs(e.X - sx) <= 10f || Math.Abs(e.X - ex) <= 10f)
                {
                    Cursor = Cursors.SizeWE;
                    return;
                }
            }
            Cursor = Cursors.IBeam;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int prevMode = _dragMode;
            if (_dragMode != 0)
            {
                _dragMode = 0;
                Capture = false;
            }

            // 单击波形（未拖出选区）：精准移动游标，通知外层（播放中则无缝跳转）
            if (prevMode == 1 && Math.Abs(e.X - _mouseDownX) < 4)
            {
                if (_hasSelection)
                {
                    _hasSelection = false;
                    _selStart = 0.0;
                    _selEnd = 0.0;
                    Invalidate();
                    RaiseStateChanged();
                }
                if (CursorMovedByUser != null) CursorMovedByUser(this, _cursorRatio);
            }
            else if (prevMode == 5)
            {
                if (CursorMovedByUser != null) CursorMovedByUser(this, _cursorRatio);
            }
        }

        private void UpdateScrollFromMouseX(int mouseX)
        {
            RectangleF track = ScrollTrackRect();
            RectangleF thumb = ScrollThumbRect();
            float usable = Math.Max(1f, track.Width - thumb.Width);
            double rel = (mouseX - _scrollDragOffset - track.Left) / usable;
            rel = Math.Max(0.0, Math.Min(1.0, rel));
            _viewStart = rel * Math.Max(0.0, 1.0 - ViewSpan);
            ClampViewStart();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            RectangleF outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath bgPath = UiDraw.RoundedRect(outer, 10f))
            using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(15, 23, 42)))
            using (Pen borderPen = new Pen(Color.FromArgb(30, 41, 59), 1f))
            {
                g.FillPath(bgBrush, bgPath);
                g.DrawPath(borderPen, bgPath);

                GraphicsState saved = g.Save();
                g.SetClip(bgPath);

                RectangleF ruler = RulerRect();
                RectangleF wave = WaveRect();
                float midY = wave.Top + wave.Height / 2f;

                // 顶部时间刻度尺底色与分隔线
                using (SolidBrush rulerBg = new SolidBrush(Color.FromArgb(20, 30, 48)))
                using (Pen sepPen = new Pen(Color.FromArgb(36, 49, 71), 1f))
                {
                    g.FillRectangle(rulerBg, 0, 0, Width, wave.Top - 1f);
                    g.DrawLine(sepPen, 0, wave.Top - 1f, Width, wave.Top - 1f);
                }

                DrawTimeRuler(g, ruler, wave);

                // 中心 0dB 基准线与 ±50% 淡参考线
                using (Pen centerPen = new Pen(Color.FromArgb(52, 148, 163, 184), 1f))
                using (Pen subPen = new Pen(Color.FromArgb(22, 148, 163, 184), 1f))
                {
                    g.DrawLine(centerPen, wave.Left, midY, wave.Right, midY);
                    g.DrawLine(subPen, wave.Left, wave.Top + wave.Height * 0.25f, wave.Right, wave.Top + wave.Height * 0.25f);
                    g.DrawLine(subPen, wave.Left, wave.Top + wave.Height * 0.75f, wave.Right, wave.Top + wave.Height * 0.75f);
                }

                // 选区高亮背景（橙红色柔和提示「已选中的中间段」）
                if (HasSelection)
                {
                    float sx = Math.Max(wave.Left, Math.Min(wave.Right, RatioToX(_selStart, wave)));
                    float ex = Math.Max(wave.Left, Math.Min(wave.Right, RatioToX(_selEnd, wave)));
                    if (ex > sx)
                    {
                        using (SolidBrush selFill = new SolidBrush(Color.FromArgb(52, 249, 115, 22)))
                        {
                            g.FillRectangle(selFill, sx, wave.Top, ex - sx, wave.Height);
                        }
                    }
                }

                // 动态高精波形绘制
                if (_audio != null && _audio.TotalFrames > 0)
                {
                    int barCount = Math.Max(60, Math.Min(320, (int)(wave.Width / 2.6f)));
                    int fStart = (int)Math.Floor(_viewStart * _audio.TotalFrames);
                    int fEnd = (int)Math.Ceiling(ViewEnd * _audio.TotalFrames);
                    if (fEnd <= fStart) fEnd = Math.Min(_audio.TotalFrames, fStart + 1);

                    if (_cachedEnv == null || _cachedSamplesRef != _audio.Samples ||
                        _cachedStartFrame != fStart || _cachedEndFrame != fEnd || _cachedBarCount != barCount)
                    {
                        _cachedEnv = _audio.ComputeVisibleEnvelope(fStart, fEnd, barCount);
                        _cachedStartFrame = fStart;
                        _cachedEndFrame = fEnd;
                        _cachedBarCount = barCount;
                        _cachedSamplesRef = _audio.Samples;
                    }

                    float stepW = wave.Width / barCount;
                    float barW = Math.Max(1.4f, stepW * 0.65f);
                    float halfMaxH = wave.Height * 0.46f;

                    using (SolidBrush normalBrush = new SolidBrush(Color.FromArgb(96, 165, 250)))
                    using (SolidBrush selectedBrush = new SolidBrush(Color.FromArgb(251, 146, 60)))
                    using (SolidBrush clipBrush = new SolidBrush(Color.FromArgb(248, 113, 113)))
                    {
                        for (int i = 0; i < barCount; i++)
                        {
                            double r = _viewStart + ((i + 0.5) / barCount) * ViewSpan;
                            float rawPeak = _cachedEnv[i];
                            float trueLevel = rawPeak * _gain;
                            bool clipped = trueLevel > 1.0f;

                            // 纵向放大只影响显示高度，不误触发爆音红线
                            float displayAmp = Math.Min(1.0f, (float)(trueLevel * _zoomY));
                            float h = Math.Max(2f, displayAmp * halfMaxH * 2f);
                            float bx = wave.Left + i * stepW + (stepW - barW) / 2f;
                            float by = midY - h / 2f;

                            bool inSel = HasSelection && (r >= _selStart && r <= _selEnd);
                            SolidBrush b = clipped ? clipBrush : (inSel ? selectedBrush : normalBrush);
                            g.FillRectangle(b, bx, by, barW, h);
                        }
                    }
                }

                // 选区左右边线与小手柄
                if (HasSelection)
                {
                    float sx = RatioToX(_selStart, wave);
                    float ex = RatioToX(_selEnd, wave);
                    if (sx >= wave.Left - 2f && sx <= wave.Right + 2f) DrawSelEdge(g, sx, wave, true);
                    if (ex >= wave.Left - 2f && ex <= wave.Right + 2f) DrawSelEdge(g, ex, wave, false);
                }

                // 常驻游标（亮黄竖线 + 顶部黄色倒三角标头 + 跟随游标的时间标签）
                if (_cursorRatio >= _viewStart - 0.002 && _cursorRatio <= ViewEnd + 0.002)
                {
                    float cx = RatioToX(_cursorRatio, wave);
                    using (Pen curPen = new Pen(Color.FromArgb(250, 204, 21), 2.0f))
                    {
                        g.DrawLine(curPen, cx, ruler.Bottom - 2f, cx, wave.Bottom);
                    }
                    PointF[] head = new PointF[]
                    {
                        new PointF(cx - 6f, ruler.Top + 4f),
                        new PointF(cx + 6f, ruler.Top + 4f),
                        new PointF(cx, ruler.Bottom - 1f)
                    };
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(250, 204, 21)))
                    {
                        g.FillPolygon(hb, head);
                    }

                    if (_audio != null && _audio.TotalFrames > 0)
                    {
                        double curSec = _cursorRatio * _audio.DurationSeconds;
                        string curText = FormatCursorBadgeTime(curSec);
                        using (Font cf = new Font("Consolas", 8.2f, FontStyle.Bold))
                        {
                            SizeF sz = g.MeasureString(curText, cf);
                            float bw = sz.Width + 8f;
                            float bh = sz.Height + 2f;
                            float bx = cx + 5f;
                            if (bx + bw > wave.Right - 2f)
                            {
                                bx = cx - bw - 5f;
                            }
                            if (bx < wave.Left + 2f)
                            {
                                bx = wave.Left + 2f;
                            }
                            float by = wave.Top + 4f;
                            RectangleF badgeRect = new RectangleF(bx, by, bw, bh);
                            using (GraphicsPath bp = UiDraw.RoundedRect(badgeRect, 4f))
                            using (SolidBrush bgb = new SolidBrush(Color.FromArgb(232, 15, 23, 42)))
                            using (Pen bpen = new Pen(Color.FromArgb(220, 250, 204, 21), 1f))
                            using (SolidBrush tf = new SolidBrush(Color.FromArgb(254, 240, 138)))
                            {
                                g.FillPath(bgb, bp);
                                g.DrawPath(bpen, bp);
                                g.DrawString(curText, cf, tf, bx + 4f, by + 1f);
                            }
                        }
                    }
                }

                // 横向放大后显示底部迷你滚动条
                if (_zoomX > 1.001)
                {
                    RectangleF track = ScrollTrackRect();
                    RectangleF thumb = ScrollThumbRect();
                    using (GraphicsPath tp = UiDraw.RoundedRect(track, 4f))
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(30, 41, 59)))
                    using (GraphicsPath thp = UiDraw.RoundedRect(thumb, 4f))
                    using (SolidBrush thb = new SolidBrush(Color.FromArgb(100, 116, 139)))
                    {
                        g.FillPath(tb, tp);
                        g.FillPath(thb, thp);
                    }
                }

                g.Restore(saved);
            }
        }

        private void DrawTimeRuler(Graphics g, RectangleF ruler, RectangleF wave)
        {
            if (_audio == null || _audio.DurationSeconds <= 0.001) return;

            double totalSec = _audio.DurationSeconds;
            double visStartSec = _viewStart * totalSec;
            double visEndSec = ViewEnd * totalSec;
            double visDur = Math.Max(0.01, visEndSec - visStartSec);

            double[] steps = { 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300 };
            double stepSec = 1.0;
            for (int i = 0; i < steps.Length; i++)
            {
                if (visDur / steps[i] <= 8.5)
                {
                    stepSec = steps[i];
                    break;
                }
                stepSec = steps[i];
            }

            double firstTick = Math.Ceiling(visStartSec / stepSec) * stepSec;
            using (Font rf = new Font("Consolas", 7.5f, FontStyle.Regular))
            using (SolidBrush txtBrush = new SolidBrush(Color.FromArgb(148, 163, 184)))
            using (Pen tickPen = new Pen(Color.FromArgb(71, 85, 105), 1f))
            {
                for (double t = firstTick; t <= visEndSec + 0.0001; t += stepSec)
                {
                    double r = t / totalSec;
                    float x = RatioToX(r, wave);
                    if (x < wave.Left - 1f || x > wave.Right + 1f) continue;

                    g.DrawLine(tickPen, x, ruler.Bottom - 5f, x, ruler.Bottom);
                    string label = FormatRulerTime(t, stepSec < 1.0);
                    g.DrawString(label, rf, txtBrush, x + 2f, ruler.Top + 2f);
                }
            }
        }

        private void DrawSelEdge(Graphics g, float x, RectangleF wave, bool isLeft)
        {
            Color c = Color.FromArgb(249, 115, 22);
            using (Pen pen = new Pen(c, 2.0f))
            {
                g.DrawLine(pen, x, wave.Top, x, wave.Bottom);
            }
            float tw = 9f;
            float th = 18f;
            float tx = isLeft ? x : (x - tw);
            float ty = wave.Top + (wave.Height - th) / 2f;
            using (GraphicsPath p = UiDraw.RoundedRect(new RectangleF(tx, ty, tw, th), 3f))
            using (SolidBrush b = new SolidBrush(c))
            {
                g.FillPath(b, p);
            }
        }

        private static string FormatRulerTime(double sec, bool showTenths)
        {
            if (sec < 0) sec = 0;
            int mins = (int)(sec / 60.0);
            double rem = sec - mins * 60.0;
            return showTenths
                ? string.Format("{0:00}:{1:00.0}", mins, rem)
                : string.Format("{0:00}:{1:00}", mins, (int)Math.Round(rem));
        }

        private static string FormatCursorBadgeTime(double sec)
        {
            if (sec < 0) sec = 0;
            int mins = (int)(sec / 60.0);
            double rem = sec - mins * 60.0;
            return string.Format("{0:00}:{1:00.00}", mins, rem);
        }

        private void RaiseStateChanged()
        {
            if (StateChanged != null) StateChanged(this, EventArgs.Empty);
        }

        private void RaiseZoomChanged()
        {
            if (ZoomChanged != null) ZoomChanged(this, EventArgs.Empty);
        }
    }

    #endregion

    #region 简易编辑窗口（横纵缩放 + 暂停游标原地停留 + 删左/删右/中间剪切 + 音量）

    internal sealed class AudioEditorForm : Form
    {
        private readonly float _dpiScale;
        private EditableWavAudio _audio;
        private readonly WaveOutPlayer _player = new WaveOutPlayer();
        private System.Windows.Forms.Timer _playTimer;
        private bool _isPlaying = false;

        // Header
        private Label _lblFileName;
        private Label _lblFileMeta;
        private PillButton _btnLoadOther;
        private Panel _divider;

        // Zoom & Cursor readout bar
        private Label _lblZoomXCap;
        private PillButton _btnZoomXOut;
        private Label _lblZoomXVal;
        private PillButton _btnZoomXIn;

        private Label _lblZoomYCap;
        private PillButton _btnZoomYOut;
        private Label _lblZoomYVal;
        private PillButton _btnZoomYIn;
        private PillButton _btnResetZoom;

        private Label _lblCursorReadout;

        // Waveform
        private WaveformEditorControl _waveform;

        // Transport & Cut bar
        private PillButton _btnPlayPause;
        private PillButton _btnDelLeft;
        private PillButton _btnDelRight;
        private PillButton _btnMarkStart;
        private PillButton _btnMarkEnd;
        private PillButton _btnCutMid;
        private PillButton _btnSplitTwo;
        private PillButton _btnUndo;

        // Volume bar
        private Label _lblVolCaption;
        private TrackBar _trkVolume;
        private Label _lblVolValue;
        private PillButton _btnAutoVol;
        private PillButton _btnResetVol;

        // Bottom bar
        private Label _lblHint;
        private PillButton _btnOverwrite;
        private PillButton _btnSaveAs;
        private ToolTip _toolTip;

        public string LastSavedPath { get; private set; }

        private int S(int px) { return (int)Math.Round(px * _dpiScale); }

        public AudioEditorForm(string initialWavPath)
        {
            using (Graphics g = CreateGraphics())
            {
                _dpiScale = Math.Max(1.0f, g.DpiX / 96f);
            }

            AutoScaleMode = AutoScaleMode.None;
            Text = "简易编辑 · 波形剪切与音量";
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(248, 249, 251);
            KeyPreview = true;

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildControls();
            ClientSize = new Size(S(740), S(448));
            MinimumSize = new Size(S(680), S(430));
            LayoutControls();

            _playTimer = new System.Windows.Forms.Timer();
            _playTimer.Interval = 30;
            _playTimer.Tick += OnPlayTimerTick;

            if (!string.IsNullOrEmpty(initialWavPath) && File.Exists(initialWavPath))
            {
                TryLoadFile(initialWavPath);
            }
        }

        private PillButton CreateSecondaryButton(string text, Font font)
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

        private PillButton CreateDangerTintButton(string text, Font font)
        {
            return new PillButton
            {
                Text = text,
                Font = font,
                NormalBack = Color.FromArgb(255, 247, 237),
                HoverBack = Color.FromArgb(255, 237, 213),
                PressBack = Color.FromArgb(254, 215, 170),
                DisabledBack = Color.FromArgb(241, 245, 249),
                BorderColor = Color.FromArgb(253, 186, 116),
                NormalFore = Color.FromArgb(194, 65, 12),
                DisabledFore = Color.FromArgb(148, 163, 184),
                CornerRadius = S(6),
                IconMode = 0
            };
        }

        private void BuildControls()
        {
            _toolTip = new ToolTip();

            Font titleFont = new Font("Microsoft YaHei UI", 10.0f, FontStyle.Bold);
            Font smallFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            Font tinyFont = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Regular);
            Font monoFont = new Font("Consolas", 9.0f, FontStyle.Regular);
            Font monoBoldFont = new Font("Consolas", 9.0f, FontStyle.Bold);
            Font btnPrimaryFont = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold);
            Font btnSmallFont = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Regular);

            // Header
            _lblFileName = new Label
            {
                Text = "尚未载入音频",
                Font = titleFont,
                ForeColor = Color.FromArgb(17, 24, 39),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            _lblFileMeta = new Label
            {
                Text = "空格播放/暂停(游标留在原地) · 滚轮横向放大 · Ctrl+滚轮纵向放大",
                Font = tinyFont,
                ForeColor = Color.FromArgb(107, 114, 128),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _btnLoadOther = CreateSecondaryButton("打开文件…", btnSmallFont);
            _btnLoadOther.Click += delegate { PickAnotherFile(); };

            _divider = new Panel { BackColor = Color.FromArgb(229, 231, 235) };

            // Zoom Bar
            _lblZoomXCap = new Label { Text = "横向", Font = tinyFont, ForeColor = Color.FromArgb(71, 85, 105), AutoSize = true, BackColor = Color.Transparent };
            _btnZoomXOut = CreateSecondaryButton("−", btnSmallFont);
            _btnZoomXOut.Click += delegate { _waveform.SetZoomX(_waveform.ZoomX / 2.0, _waveform.CursorRatio); };
            _lblZoomXVal = new Label { Text = "1x", Font = monoFont, ForeColor = Color.FromArgb(30, 41, 59), TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.Transparent };
            _btnZoomXIn = CreateSecondaryButton("+", btnSmallFont);
            _btnZoomXIn.Click += delegate { _waveform.SetZoomX(_waveform.ZoomX * 2.0, _waveform.CursorRatio); };

            _lblZoomYCap = new Label { Text = "纵向", Font = tinyFont, ForeColor = Color.FromArgb(71, 85, 105), AutoSize = true, BackColor = Color.Transparent };
            _btnZoomYOut = CreateSecondaryButton("−", btnSmallFont);
            _btnZoomYOut.Click += delegate { _waveform.SetZoomY(_waveform.ZoomY / 2.0); };
            _lblZoomYVal = new Label { Text = "1x", Font = monoFont, ForeColor = Color.FromArgb(30, 41, 59), TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.Transparent };
            _btnZoomYIn = CreateSecondaryButton("+", btnSmallFont);
            _btnZoomYIn.Click += delegate { _waveform.SetZoomY(_waveform.ZoomY * 2.0); };

            _btnResetZoom = CreateSecondaryButton("还原视图", btnSmallFont);
            _btnResetZoom.Click += delegate { _waveform.ResetView(); };

            _lblCursorReadout = new Label
            {
                Text = "游标 00:00.00",
                Font = monoBoldFont,
                ForeColor = Color.FromArgb(37, 99, 235),
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent
            };

            // Waveform
            _waveform = new WaveformEditorControl();
            _waveform.StateChanged += delegate { UpdateReadoutAndButtons(); };
            _waveform.ZoomChanged += delegate { UpdateZoomLabels(); };
            _waveform.CursorMovedByUser += delegate(object s, double r)
            {
                if (_isPlaying)
                {
                    StartPlaybackFromCursor();
                }
            };

            // Transport & Cut Row
            _btnPlayPause = new PillButton
            {
                Text = "▶ 播放",
                Font = btnSmallFont,
                NormalBack = Color.FromArgb(37, 99, 235),
                HoverBack = Color.FromArgb(29, 78, 216),
                PressBack = Color.FromArgb(30, 64, 175),
                CornerRadius = S(6),
                IconMode = 0
            };
            _btnPlayPause.Click += delegate { TogglePlayPause(); };
            _toolTip.SetToolTip(_btnPlayPause, "播放/暂停（空格键），暂停时游标留在当前位置");

            _btnDelLeft = CreateDangerTintButton("删左边", btnSmallFont);
            _btnDelLeft.Click += delegate { DoDeleteLeft(); };
            _toolTip.SetToolTip(_btnDelLeft, "删除游标左侧的所有音频");

            _btnDelRight = CreateDangerTintButton("删右边", btnSmallFont);
            _btnDelRight.Click += delegate { DoDeleteRight(); };
            _toolTip.SetToolTip(_btnDelRight, "删除游标右侧的所有音频");

            _btnMarkStart = CreateSecondaryButton("起点 [", btnSmallFont);
            _btnMarkStart.Click += delegate { _waveform.SetSelectionStartToCursor(); };
            _toolTip.SetToolTip(_btnMarkStart, "把当前游标设为中间选区的起点");

            _btnMarkEnd = CreateSecondaryButton("终点 ]", btnSmallFont);
            _btnMarkEnd.Click += delegate { _waveform.SetSelectionEndToCursor(); };
            _toolTip.SetToolTip(_btnMarkEnd, "把当前游标设为中间选区的终点");

            _btnCutMid = CreateDangerTintButton("剪掉中间", btnSmallFont);
            _btnCutMid.Click += delegate { DoCutMiddleSelection(); };
            _toolTip.SetToolTip(_btnCutMid, "剪掉橙色选中的中间片段，前后无缝拼接（也可直接按 Delete）");

            _btnSplitTwo = CreateSecondaryButton("从游标切分", btnSmallFont);
            _btnSplitTwo.Click += delegate { DoSplitAtCursor(); };
            _toolTip.SetToolTip(_btnSplitTwo, "以游标为中心一刀切成前后两段 WAV 文件直接保存");

            _btnUndo = CreateSecondaryButton("撤销", btnSmallFont);
            _btnUndo.Click += delegate { DoUndo(); };
            _toolTip.SetToolTip(_btnUndo, "撤销上一步剪切或删除（Ctrl+Z）");

            // Volume Row
            _lblVolCaption = new Label { Text = "音量", Font = smallFont, ForeColor = Color.FromArgb(51, 65, 85), AutoSize = true, BackColor = Color.Transparent };
            _trkVolume = new TrackBar
            {
                Minimum = 0,
                Maximum = 300,
                Value = 100,
                TickFrequency = 50,
                TickStyle = TickStyle.None,
                AutoSize = false,
                BackColor = Color.FromArgb(248, 249, 251)
            };
            _trkVolume.ValueChanged += delegate { OnVolumeSliderChanged(); };

            _lblVolValue = new Label { Text = "100% (0.0 dB)", Font = monoFont, ForeColor = Color.FromArgb(30, 41, 59), AutoSize = true, BackColor = Color.Transparent };
            _btnAutoVol = CreateSecondaryButton("自动平衡", btnSmallFont);
            _btnAutoVol.Click += delegate { AutoNormalizeVolume(); };
            _toolTip.SetToolTip(_btnAutoVol, "自动把声音调到合适响度且不破音");

            _btnResetVol = CreateSecondaryButton("还原", btnSmallFont);
            _btnResetVol.Click += delegate { _trkVolume.Value = 100; };

            // Bottom
            _lblHint = new Label
            {
                Text = "点波形落游标，按住拖选中间区域；空格播放/暂停(游标不动)，Ctrl+Z 撤销",
                Font = tinyFont,
                ForeColor = Color.FromArgb(107, 114, 128),
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };

            _btnOverwrite = CreateSecondaryButton("覆盖原文件", btnSmallFont);
            _btnOverwrite.Click += delegate { SaveOverwrite(); };

            _btnSaveAs = new PillButton
            {
                Text = "另存为…",
                Font = btnPrimaryFont,
                NormalBack = Color.FromArgb(37, 99, 235),
                HoverBack = Color.FromArgb(29, 78, 216),
                PressBack = Color.FromArgb(30, 64, 175),
                CornerRadius = S(8),
                IconMode = 0
            };
            _btnSaveAs.Click += delegate { SaveAsNewFile(); };

            Controls.AddRange(new Control[]
            {
                _lblFileName, _lblFileMeta, _btnLoadOther, _divider,
                _lblZoomXCap, _btnZoomXOut, _lblZoomXVal, _btnZoomXIn,
                _lblZoomYCap, _btnZoomYOut, _lblZoomYVal, _btnZoomYIn,
                _btnResetZoom, _lblCursorReadout,
                _waveform,
                _btnPlayPause, _btnDelLeft, _btnDelRight, _btnMarkStart, _btnMarkEnd, _btnCutMid, _btnSplitTwo, _btnUndo,
                _lblVolCaption, _trkVolume, _lblVolValue, _btnAutoVol, _btnResetVol,
                _lblHint, _btnOverwrite, _btnSaveAs
            });
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_waveform != null) LayoutControls();
        }

        private void LayoutControls()
        {
            int pad = S(18);
            int width = Math.Max(S(640), ClientSize.Width);
            int height = Math.Max(S(400), ClientSize.Height);
            int contentW = width - pad * 2;
            int smallBtnH = S(26);
            int y = pad;

            // 1. Header
            int loadBtnW = S(80);
            _btnLoadOther.SetBounds(pad + contentW - loadBtnW, y + S(4), loadBtnW, smallBtnH);
            _lblFileName.SetBounds(pad, y, contentW - loadBtnW - S(12), S(20));
            _lblFileMeta.Location = new Point(pad, y + S(22));
            y += S(42) + S(8);

            _divider.SetBounds(pad, y, contentW, Math.Max(1, S(1)));
            y += S(10);

            // 2. Zoom & Cursor Bar
            int zBtnW = S(24);
            int zValW = S(36);
            int x = pad;

            _lblZoomXCap.Location = new Point(x, y + (smallBtnH - _lblZoomXCap.PreferredHeight) / 2);
            x = _lblZoomXCap.Right + S(4);
            _btnZoomXOut.SetBounds(x, y, zBtnW, smallBtnH);
            x += zBtnW + S(2);
            _lblZoomXVal.SetBounds(x, y, zValW, smallBtnH);
            x += zValW + S(2);
            _btnZoomXIn.SetBounds(x, y, zBtnW, smallBtnH);
            x += zBtnW + S(14);

            _lblZoomYCap.Location = new Point(x, y + (smallBtnH - _lblZoomYCap.PreferredHeight) / 2);
            x = _lblZoomYCap.Right + S(4);
            _btnZoomYOut.SetBounds(x, y, zBtnW, smallBtnH);
            x += zBtnW + S(2);
            _lblZoomYVal.SetBounds(x, y, zValW, smallBtnH);
            x += zValW + S(2);
            _btnZoomYIn.SetBounds(x, y, zBtnW, smallBtnH);
            x += zBtnW + S(10);

            int resetZoomW = S(68);
            _btnResetZoom.SetBounds(x, y, resetZoomW, smallBtnH);

            _lblCursorReadout.Location = new Point(pad + contentW - _lblCursorReadout.PreferredWidth, y + (smallBtnH - _lblCursorReadout.PreferredHeight) / 2);
            y += smallBtnH + S(8);

            // Bottom sections height calculation so waveform fills remaining space cleanly
            int bottomFixedH = S(10) + smallBtnH + S(14) + S(28) + S(12) + S(18) + S(10) + S(34) + pad;
            int waveH = Math.Max(S(118), height - y - bottomFixedH);

            // 3. Waveform
            _waveform.SetBounds(pad, y, contentW, waveH);
            y += waveH + S(10);

            // 4. Transport & Cut Row
            int bx = pad;
            int gap = S(6);
            int playW = S(78);
            int delW = S(62);
            int markW = S(58);
            int cutMidW = S(72);
            int splitW = S(84);
            int undoW = S(58);

            _btnPlayPause.SetBounds(bx, y, playW, smallBtnH);
            bx += playW + S(10);
            _btnDelLeft.SetBounds(bx, y, delW, smallBtnH);
            bx += delW + gap;
            _btnDelRight.SetBounds(bx, y, delW, smallBtnH);
            bx += delW + S(10);
            _btnMarkStart.SetBounds(bx, y, markW, smallBtnH);
            bx += markW + gap;
            _btnMarkEnd.SetBounds(bx, y, markW, smallBtnH);
            bx += markW + gap;
            _btnCutMid.SetBounds(bx, y, cutMidW, smallBtnH);
            bx += cutMidW + S(10);
            _btnSplitTwo.SetBounds(bx, y, splitW, smallBtnH);

            _btnUndo.SetBounds(pad + contentW - undoW, y, undoW, smallBtnH);
            y += smallBtnH + S(14);

            // 5. Volume Row
            int rowH = S(28);
            int resetVolW = S(48);
            int autoVolW = S(68);
            _btnResetVol.SetBounds(pad + contentW - resetVolW, y + S(1), resetVolW, smallBtnH);
            _btnAutoVol.SetBounds(_btnResetVol.Left - autoVolW - S(6), y + S(1), autoVolW, smallBtnH);

            _lblVolCaption.Location = new Point(pad, y + (rowH - _lblVolCaption.PreferredHeight) / 2);
            int valW = S(112);
            _lblVolValue.Location = new Point(_btnAutoVol.Left - valW - S(4), y + (rowH - _lblVolValue.PreferredHeight) / 2);

            int trkX = _lblVolCaption.Right + S(8);
            int trkW = Math.Max(S(100), _lblVolValue.Left - trkX - S(6));
            _trkVolume.SetBounds(trkX, y + S(2), trkW, S(24));
            y += rowH + S(12);

            // 6. Hint + Action Buttons
            _lblHint.SetBounds(pad, y, contentW, S(18));
            y += S(18) + S(10);

            int saveAsW = S(100);
            int overwriteW = S(88);
            int actionH = S(34);
            _btnSaveAs.SetBounds(pad + contentW - saveAsW, y, saveAsW, actionH);
            _btnOverwrite.SetBounds(_btnSaveAs.Left - overwriteW - S(8), y, overwriteW, actionH);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_audio != null)
            {
                if (keyData == Keys.Space)
                {
                    TogglePlayPause();
                    return true;
                }
                if (keyData == (Keys.Control | Keys.Z))
                {
                    DoUndo();
                    return true;
                }
                if (keyData == Keys.Delete && _waveform.HasSelection)
                {
                    DoCutMiddleSelection();
                    return true;
                }
                if (keyData == Keys.Escape && _waveform.HasSelection)
                {
                    _waveform.ClearSelection();
                    return true;
                }
                if (keyData == Keys.Left || keyData == Keys.Right)
                {
                    double step = 0.01 / Math.Max(1.0, _waveform.ZoomX);
                    double next = _waveform.CursorRatio + (keyData == Keys.Right ? step : -step);
                    _waveform.CursorRatio = next;
                    _waveform.EnsureRatioVisible(_waveform.CursorRatio);
                    if (_isPlaying) StartPlaybackFromCursor();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void TryLoadFile(string path)
        {
            PausePlaybackInPlace();
            try
            {
                _audio = EditableWavAudio.Load(path);
                _lblFileName.Text = Path.GetFileName(path);
                _toolTip.SetToolTip(_lblFileName, path);
                RefreshMetaHeader();

                _trkVolume.Value = 100;
                _waveform.Gain = 1.0f;
                _waveform.SetAudio(_audio, true);
                OnVolumeSliderChanged();
                UpdateZoomLabels();
                UpdateReadoutAndButtons();
                _lblHint.Text = "空格播放/暂停(游标留在原地) · 点波形放游标 · 按住拖选中间段可点「剪掉中间」";
            }
            catch (Exception ex)
            {
                _audio = null;
                UpdateReadoutAndButtons();
                _lblHint.Text = "载入失败：" + ex.Message;
            }
        }

        private void RefreshMetaHeader()
        {
            if (_audio == null) return;
            _lblFileMeta.Text = string.Format("当前时长 {0} · {1:0.#} kHz · {2}  |  滚轮横向缩放 · Ctrl+滚轮纵向缩放",
                FormatTimePrecise(_audio.DurationSeconds),
                _audio.SampleRate / 1000.0,
                _audio.Channels == 2 ? "立体声 WAV" : (_audio.Channels + " 声道 WAV"));
        }

        private void UpdateZoomLabels()
        {
            _lblZoomXVal.Text = FormatZoom(_waveform.ZoomX);
            _lblZoomYVal.Text = FormatZoom(_waveform.ZoomY);
            _btnZoomXOut.Enabled = (_audio != null && _waveform.ZoomX > 1.01);
            _btnZoomXIn.Enabled = (_audio != null && _waveform.ZoomX < 63.9);
            _btnZoomYOut.Enabled = (_audio != null && _waveform.ZoomY > 1.01);
            _btnZoomYIn.Enabled = (_audio != null && _waveform.ZoomY < 15.9);
            _btnResetZoom.Enabled = (_audio != null && (_waveform.ZoomX > 1.01 || _waveform.ZoomY > 1.01));
            _btnZoomXOut.Invalidate();
            _btnZoomXIn.Invalidate();
            _btnZoomYOut.Invalidate();
            _btnZoomYIn.Invalidate();
            _btnResetZoom.Invalidate();
        }

        private void UpdateReadoutAndButtons()
        {
            bool hasAudio = (_audio != null && _audio.TotalFrames > 0);
            int curFrame = CursorFrame();

            if (hasAudio)
            {
                double curSec = _waveform.CursorRatio * _audio.DurationSeconds;
                if (_waveform.HasSelection)
                {
                    double sSec = _waveform.SelectionStart * _audio.DurationSeconds;
                    double eSec = _waveform.SelectionEnd * _audio.DurationSeconds;
                    _lblCursorReadout.Text = string.Format("游标 {0} · 选区 {1}~{2} ({3})",
                        FormatTimePrecise(curSec), FormatTimePrecise(sSec), FormatTimePrecise(eSec), FormatTimePrecise(eSec - sSec));
                }
                else
                {
                    _lblCursorReadout.Text = "游标 " + FormatTimePrecise(curSec);
                }
                _lblCursorReadout.Location = new Point(
                    _waveform.Right - _lblCursorReadout.PreferredWidth,
                    _btnResetZoom.Top + (_btnResetZoom.Height - _lblCursorReadout.PreferredHeight) / 2);
            }
            else
            {
                _lblCursorReadout.Text = "游标 00:00.00";
            }

            _waveform.Enabled = hasAudio;
            _btnPlayPause.Enabled = hasAudio;
            _btnDelLeft.Enabled = hasAudio && curFrame > 0 && curFrame < _audio.TotalFrames;
            _btnDelRight.Enabled = hasAudio && curFrame > 0 && curFrame < _audio.TotalFrames;
            _btnMarkStart.Enabled = hasAudio;
            _btnMarkEnd.Enabled = hasAudio;
            _btnCutMid.Enabled = hasAudio && _waveform.HasSelection;
            _btnSplitTwo.Enabled = hasAudio && curFrame > 0 && curFrame < _audio.TotalFrames;
            _btnUndo.Enabled = hasAudio && _audio.CanUndo;

            _trkVolume.Enabled = hasAudio;
            _btnAutoVol.Enabled = hasAudio;
            _btnResetVol.Enabled = hasAudio;
            _btnOverwrite.Enabled = hasAudio;
            _btnSaveAs.Enabled = hasAudio;

            _btnPlayPause.Invalidate();
            _btnDelLeft.Invalidate();
            _btnDelRight.Invalidate();
            _btnMarkStart.Invalidate();
            _btnMarkEnd.Invalidate();
            _btnCutMid.Invalidate();
            _btnSplitTwo.Invalidate();
            _btnUndo.Invalidate();
            _btnAutoVol.Invalidate();
            _btnResetVol.Invalidate();
            _btnOverwrite.Invalidate();
            _btnSaveAs.Invalidate();
        }

        private int CursorFrame()
        {
            if (_audio == null) return 0;
            return (int)Math.Round(_waveform.CursorRatio * _audio.TotalFrames);
        }

        private float CurrentGain()
        {
            return _trkVolume.Value / 100.0f;
        }

        private void TogglePlayPause()
        {
            if (_audio == null) return;
            if (_isPlaying)
            {
                PausePlaybackInPlace();
            }
            else
            {
                StartPlaybackFromCursor();
            }
        }

        private void StartPlaybackFromCursor()
        {
            if (_audio == null || _audio.TotalFrames <= 0) return;

            _playTimer.Stop();
            _player.Stop();

            int startF = CursorFrame();
            int endF = _audio.TotalFrames;

            // 若有选区且游标在选区内部，播到选区末尾停；如果已在末尾附近则从起点播
            if (_waveform.HasSelection)
            {
                int selS = (int)Math.Round(_waveform.SelectionStart * _audio.TotalFrames);
                int selE = (int)Math.Round(_waveform.SelectionEnd * _audio.TotalFrames);
                if (startF >= selS && startF < selE - 10)
                {
                    endF = selE;
                }
                else if (startF >= selE - 10 && startF <= selE + 10)
                {
                    startF = selS;
                    endF = selE;
                    _waveform.CursorRatio = _waveform.SelectionStart;
                }
            }
            else if (startF >= _audio.TotalFrames - 10)
            {
                startF = 0;
                _waveform.CursorRatio = 0.0;
            }

            if (endF <= startF) return;

            try
            {
                byte[] pcm = _audio.RenderSliceToPcmBytes(startF, endF, CurrentGain());
                _player.Play(pcm, _audio.SampleRate, _audio.Channels, startF);
                _isPlaying = true;
                _btnPlayPause.Text = "⏸ 暂停";
                _btnPlayPause.Invalidate();
                _playTimer.Start();
            }
            catch (Exception ex)
            {
                _isPlaying = false;
                _lblHint.Text = ex.Message;
            }
        }

        /// <summary>
        /// 暂停播放并把游标稳稳留在当前播放到的那一帧原地！
        /// </summary>
        private void PausePlaybackInPlace()
        {
            if (_playTimer != null) _playTimer.Stop();
            if (_isPlaying && _audio != null && _audio.TotalFrames > 0)
            {
                int stoppedFrame = _player.CurrentAbsoluteFrame;
                double stoppedRatio = (double)stoppedFrame / _audio.TotalFrames;
                _player.Stop();
                _isPlaying = false;
                _waveform.CursorRatio = stoppedRatio;
            }
            else
            {
                _player.Stop();
                _isPlaying = false;
            }
            if (_btnPlayPause != null)
            {
                _btnPlayPause.Text = "▶ 播放";
                _btnPlayPause.Invalidate();
            }
            UpdateReadoutAndButtons();
        }

        private void OnPlayTimerTick(object sender, EventArgs e)
        {
            if (_audio == null || !_isPlaying)
            {
                PausePlaybackInPlace();
                return;
            }

            int curF = _player.CurrentAbsoluteFrame;
            double ratio = (double)curF / Math.Max(1, _audio.TotalFrames);
            _waveform.CursorRatio = ratio;
            _waveform.EnsureRatioVisible(ratio);

            if (!_player.IsPlaying)
            {
                // 播完自然停止，游标停在末尾
                _playTimer.Stop();
                _player.Stop();
                _isPlaying = false;
                _btnPlayPause.Text = "▶ 播放";
                _btnPlayPause.Invalidate();
                UpdateReadoutAndButtons();
            }
        }

        private void DoDeleteLeft()
        {
            if (_audio == null) return;
            PausePlaybackInPlace();
            int cutF = CursorFrame();
            double cutSec = (double)cutF / _audio.SampleRate;
            if (_audio.DeleteLeft(cutF))
            {
                _waveform.SetAudio(_audio, false);
                _waveform.CursorRatio = 0.0;
                RefreshMetaHeader();
                UpdateReadoutAndButtons();
                _lblHint.Text = string.Format("已删掉游标左侧 {0}（可按 Ctrl+Z 撤销）", FormatTimePrecise(cutSec));
            }
        }

        private void DoDeleteRight()
        {
            if (_audio == null) return;
            PausePlaybackInPlace();
            int cutF = CursorFrame();
            double removedSec = (double)(_audio.TotalFrames - cutF) / _audio.SampleRate;
            if (_audio.DeleteRight(cutF))
            {
                _waveform.SetAudio(_audio, false);
                _waveform.CursorRatio = 1.0;
                RefreshMetaHeader();
                UpdateReadoutAndButtons();
                _lblHint.Text = string.Format("已删掉游标右侧 {0}（可按 Ctrl+Z 撤销）", FormatTimePrecise(removedSec));
            }
        }

        private void DoCutMiddleSelection()
        {
            if (_audio == null || !_waveform.HasSelection) return;
            PausePlaybackInPlace();

            int totalBefore = _audio.TotalFrames;
            int sFrame = (int)Math.Round(_waveform.SelectionStart * totalBefore);
            int eFrame = (int)Math.Round(_waveform.SelectionEnd * totalBefore);
            double cutSec = (double)(eFrame - sFrame) / _audio.SampleRate;

            if (_audio.DeleteMiddleRange(sFrame, eFrame))
            {
                double newCursorRatio = (double)sFrame / Math.Max(1, _audio.TotalFrames);
                _waveform.SetAudio(_audio, false);
                _waveform.CursorRatio = newCursorRatio;
                _waveform.EnsureRatioVisible(newCursorRatio);
                RefreshMetaHeader();
                UpdateReadoutAndButtons();
                _lblHint.Text = string.Format("已从中间剪掉 {0} 并无缝拼接（可按 Ctrl+Z 撤销）", FormatTimePrecise(cutSec));
            }
        }

        private void DoSplitAtCursor()
        {
            if (_audio == null) return;
            PausePlaybackInPlace();
            int cutF = CursorFrame();
            if (cutF <= 0 || cutF >= _audio.TotalFrames) return;

            string dir = Path.GetDirectoryName(_audio.FilePath);
            string baseName = Path.GetFileNameWithoutExtension(_audio.FilePath);
            string part1 = Path.Combine(dir, baseName + "_第1段.wav");
            string part2 = Path.Combine(dir, baseName + "_第2段.wav");

            // 避免覆盖已有同名分段
            int idx = 1;
            while (File.Exists(part1) || File.Exists(part2))
            {
                idx++;
                part1 = Path.Combine(dir, baseName + "_切分" + idx + "_第1段.wav");
                part2 = Path.Combine(dir, baseName + "_切分" + idx + "_第2段.wav");
            }

            try
            {
                float gain = CurrentGain();
                _audio.ExportSlice(part1, 0, cutF, gain);
                _audio.ExportSlice(part2, cutF, _audio.TotalFrames, gain);
                LastSavedPath = part1;
                _lblHint.Text = string.Format("已从游标切分为两段：{0} 与 {1}",
                    Path.GetFileName(part1), Path.GetFileName(part2));
                MessageBox.Show(
                    this,
                    "已按游标位置切分成两个文件：\n\n1. " + Path.GetFileName(part1) + "\n2. " + Path.GetFileName(part2) + "\n\n保存目录：" + dir,
                    "切分完成",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "切分保存失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void DoUndo()
        {
            if (_audio == null || !_audio.CanUndo) return;
            PausePlaybackInPlace();
            if (_audio.Undo())
            {
                _waveform.SetAudio(_audio, false);
                RefreshMetaHeader();
                UpdateReadoutAndButtons();
                _lblHint.Text = "已撤销上一步操作";
            }
        }

        private void OnVolumeSliderChanged()
        {
            int pct = _trkVolume.Value;
            float gain = pct / 100.0f;
            _waveform.Gain = gain;

            string dbText = (pct == 0)
                ? "-∞ dB"
                : string.Format("{0:+0.0;-0.0;0.0} dB", 20.0 * Math.Log10(gain));
            _lblVolValue.Text = string.Format("{0}% ({1})", pct, dbText);

            if (_isPlaying)
            {
                // 调音量时立即按新音量原地续播，实时听效果
                PausePlaybackInPlace();
                StartPlaybackFromCursor();
            }
        }

        private void AutoNormalizeVolume()
        {
            if (_audio == null) return;
            int sF = _waveform.HasSelection ? (int)Math.Round(_waveform.SelectionStart * _audio.TotalFrames) : 0;
            int eF = _waveform.HasSelection ? (int)Math.Round(_waveform.SelectionEnd * _audio.TotalFrames) : _audio.TotalFrames;
            float peak = _audio.ComputeRangePeak(sF, eF);
            if (peak < 0.0005f)
            {
                _lblHint.Text = "几乎没有声音，无法自动平衡音量";
                return;
            }
            int targetPct = (int)Math.Round((0.89f / peak) * 100f);
            targetPct = Math.Max(10, Math.Min(300, targetPct));
            _trkVolume.Value = targetPct;
            _lblHint.Text = string.Format("已自动将音量调整到 {0}%（合适响度，不破音）", targetPct);
        }

        private void PickAnotherFile()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要编辑的 WAV 音频";
                ofd.Filter = "WAV 音频 (*.wav)|*.wav";
                if (_audio != null && File.Exists(_audio.FilePath))
                {
                    ofd.InitialDirectory = Path.GetDirectoryName(_audio.FilePath);
                }
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    TryLoadFile(ofd.FileName);
                }
            }
        }

        private void SaveAsNewFile()
        {
            if (_audio == null) return;
            PausePlaybackInPlace();

            string dir = Path.GetDirectoryName(_audio.FilePath);
            string baseName = Path.GetFileNameWithoutExtension(_audio.FilePath);
            string suggested = baseName.EndsWith("_已编辑") ? (baseName + ".wav") : (baseName + "_已编辑.wav");

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = "保存编辑后的音频";
                sfd.Filter = "WAV 音频 (*.wav)|*.wav";
                sfd.InitialDirectory = dir;
                sfd.FileName = suggested;
                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    _audio.ExportSlice(sfd.FileName, 0, _audio.TotalFrames, CurrentGain());
                    LastSavedPath = sfd.FileName;
                    TryLoadFile(sfd.FileName);
                    _lblHint.Text = "已另存为 " + Path.GetFileName(sfd.FileName) + "（已切换为新文件）";
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "保存失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void SaveOverwrite()
        {
            if (_audio == null) return;
            PausePlaybackInPlace();

            DialogResult confirm = MessageBox.Show(
                this,
                "确定要直接覆盖原文件「" + Path.GetFileName(_audio.FilePath) + "」吗？\n覆盖后无法撤销。",
                "确认覆盖",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            try
            {
                string path = _audio.FilePath;
                _audio.ExportSlice(path, 0, _audio.TotalFrames, CurrentGain());
                LastSavedPath = path;
                TryLoadFile(path);
                _lblHint.Text = "已覆盖保存原文件：" + Path.GetFileName(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "覆盖保存失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            PausePlaybackInPlace();
            _player.Dispose();
            base.OnFormClosing(e);
        }

        public void SavePreviewScreenshot(string pngPath, double selStart, double selEnd, int volumePercent)
        {
            _waveform.SetZoomX(2.0, 0.35);
            _waveform.SetZoomY(2.0);
            _waveform.SetSelection(selStart, selEnd);
            _waveform.CursorRatio = 0.38;
            _trkVolume.Value = volumePercent;
            UpdateZoomLabels();
            UpdateReadoutAndButtons();
            Show();
            Refresh();
            Application.DoEvents();
            using (Bitmap bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
            {
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(pngPath, ImageFormat.Png);
            }
        }

        private static string FormatZoom(double z)
        {
            if (Math.Abs(z - Math.Round(z)) < 0.05) return ((int)Math.Round(z)) + "x";
            return z.ToString("0.0") + "x";
        }

        private static string FormatTimePrecise(double seconds)
        {
            if (seconds < 0) seconds = 0;
            int mins = (int)(seconds / 60.0);
            double rem = seconds - mins * 60.0;
            return string.Format("{0:00}:{1:00.00}", mins, rem);
        }
    }

    #endregion
}
