// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Wayne Wang (GitHub: @jerrykimo)
// 简易 WAV 音频编辑器：支持可视化波形剪切、音量调节（百分比/dB/自动平衡）与选区试听。
// 零第三方依赖，直接调用 Windows 系统自带 winmm.dll 与 GDI+。

using System;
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
    #region WAV 读取、裁剪、音量调节与导出

    internal sealed class EditableWavAudio
    {
        public string FilePath;
        public int SampleRate;
        public short Channels;
        public short[] Samples; // Interleaved 16-bit PCM
        public int TotalFrames { get { return (Channels > 0 && Samples != null) ? (Samples.Length / Channels) : 0; } }
        public double DurationSeconds { get { return SampleRate > 0 ? ((double)TotalFrames / SampleRate) : 0.0; } }

        // 预计算的波形显示包络（0..1），避免重绘时遍历全部采样
        public float[] Envelope;
        public float GlobalPeak;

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
                br.ReadUInt32(); // file size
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
                        br.ReadInt32(); // byteRate
                        br.ReadUInt16(); // blockAlign
                        bitsPerSample = br.ReadUInt16();

                        if (audioFormat == 0xFFFE && safeSize >= 40)
                        {
                            // WAVE_FORMAT_EXTENSIBLE: SubFormat Data1 在 fmt 内容偏移 24 字节处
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
                audio.BuildEnvelope(960);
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

        private void BuildEnvelope(int buckets)
        {
            int frames = TotalFrames;
            if (frames <= 0)
            {
                Envelope = new float[1];
                GlobalPeak = 0f;
                return;
            }

            int n = Math.Min(buckets, Math.Max(1, frames));
            float[] env = new float[n];
            float gPeak = 0f;
            int ch = Channels;

            for (int b = 0; b < n; b++)
            {
                int f0 = (int)((long)b * frames / n);
                int f1 = (int)((long)(b + 1) * frames / n);
                if (f1 <= f0) f1 = Math.Min(frames, f0 + 1);

                // 超长文件抽样步长，兼顾秒开与包络精度
                int span = f1 - f0;
                int step = Math.Max(1, span / 256);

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

                float norm = maxAbs / 32768f;
                env[b] = norm;
                if (norm > gPeak) gPeak = norm;
            }

            Envelope = env;
            GlobalPeak = gPeak;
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

            // 先写临时文件，再安全替换，避免覆盖原文件时中途出错损坏文件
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

    #region 可视化波形剪切控件

    internal sealed class WaveformTrimControl : Control
    {
        private EditableWavAudio _audio;
        private double _startRatio = 0.0;
        private double _endRatio = 1.0;
        private float _gain = 1.0f;
        private double _playheadRatio = -1.0;

        // 0=none, 1=dragging start, 2=dragging end
        private int _dragMode = 0;

        public event EventHandler SelectionChanged;
        public event EventHandler<double> PlayheadClicked;

        public double StartRatio
        {
            get { return _startRatio; }
            set
            {
                double v = Math.Max(0.0, Math.Min(_endRatio - 0.005, value));
                if (Math.Abs(v - _startRatio) > 0.0001)
                {
                    _startRatio = v;
                    Invalidate();
                    if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
                }
            }
        }

        public double EndRatio
        {
            get { return _endRatio; }
            set
            {
                double v = Math.Min(1.0, Math.Max(_startRatio + 0.005, value));
                if (Math.Abs(v - _endRatio) > 0.0001)
                {
                    _endRatio = v;
                    Invalidate();
                    if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
                }
            }
        }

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

        public double PlayheadRatio
        {
            get { return _playheadRatio; }
            set
            {
                if (Math.Abs(value - _playheadRatio) > 0.0005)
                {
                    _playheadRatio = value;
                    Invalidate();
                }
            }
        }

        public WaveformTrimControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(241, 245, 249);
            Cursor = Cursors.Default;
        }

        public void SetAudio(EditableWavAudio audio)
        {
            _audio = audio;
            _startRatio = 0.0;
            _endRatio = 1.0;
            _playheadRatio = -1.0;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        public void ResetSelection()
        {
            _startRatio = 0.0;
            _endRatio = 1.0;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        private RectangleF InnerRect()
        {
            float padX = 12f;
            float padY = 10f;
            return new RectangleF(padX, padY, Math.Max(20f, Width - padX * 2f), Math.Max(20f, Height - padY * 2f));
        }

        private float RatioToX(double r, RectangleF box)
        {
            return box.Left + (float)(r * box.Width);
        }

        private double XToRatio(float x, RectangleF box)
        {
            return Math.Max(0.0, Math.Min(1.0, (x - box.Left) / Math.Max(1f, box.Width)));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || _audio == null) return;

            RectangleF box = InnerRect();
            float sx = RatioToX(_startRatio, box);
            float ex = RatioToX(_endRatio, box);

            float dStart = Math.Abs(e.X - sx);
            float dEnd = Math.Abs(e.X - ex);

            if (dStart <= 14f && dStart <= dEnd)
            {
                _dragMode = 1;
                Capture = true;
            }
            else if (dEnd <= 14f)
            {
                _dragMode = 2;
                Capture = true;
            }
            else if (e.X >= box.Left && e.X <= box.Right)
            {
                double clicked = XToRatio(e.X, box);
                if (clicked >= _startRatio && clicked <= _endRatio)
                {
                    if (PlayheadClicked != null) PlayheadClicked(this, clicked);
                }
                else if (clicked < _startRatio)
                {
                    _dragMode = 1;
                    Capture = true;
                    StartRatio = clicked;
                }
                else
                {
                    _dragMode = 2;
                    Capture = true;
                    EndRatio = clicked;
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_audio == null) return;

            RectangleF box = InnerRect();
            if (_dragMode == 1)
            {
                StartRatio = XToRatio(e.X, box);
                Cursor = Cursors.SizeWE;
                return;
            }
            if (_dragMode == 2)
            {
                EndRatio = XToRatio(e.X, box);
                Cursor = Cursors.SizeWE;
                return;
            }

            float sx = RatioToX(_startRatio, box);
            float ex = RatioToX(_endRatio, box);
            if (Math.Abs(e.X - sx) <= 12f || Math.Abs(e.X - ex) <= 12f)
            {
                Cursor = Cursors.SizeWE;
            }
            else
            {
                Cursor = Cursors.Hand;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragMode != 0)
            {
                _dragMode = 0;
                Capture = false;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            RectangleF outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath bgPath = UiDraw.RoundedRect(outer, 10f))
            using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(15, 23, 42)))
            using (Pen borderPen = new Pen(Color.FromArgb(30, 41, 59), 1f))
            {
                g.FillPath(bgBrush, bgPath);
                g.DrawPath(borderPen, bgPath);

                GraphicsState saved = g.Save();
                g.SetClip(bgPath);

                RectangleF box = InnerRect();
                float midY = box.Top + box.Height / 2f;

                // 中心基准线
                using (Pen centerPen = new Pen(Color.FromArgb(40, 148, 163, 184), 1f))
                {
                    g.DrawLine(centerPen, box.Left, midY, box.Right, midY);
                }

                float sx = RatioToX(_startRatio, box);
                float ex = RatioToX(_endRatio, box);

                // 选中保留区域浅蓝底
                using (SolidBrush selBg = new SolidBrush(Color.FromArgb(26, 59, 130, 246)))
                {
                    g.FillRectangle(selBg, sx, 0, Math.Max(1f, ex - sx), Height);
                }

                // 绘制波形竖条
                if (_audio != null && _audio.Envelope != null && _audio.Envelope.Length > 0)
                {
                    float[] env = _audio.Envelope;
                    int barCount = Math.Max(40, Math.Min(180, (int)(box.Width / 3f)));
                    float stepW = box.Width / barCount;
                    float barW = Math.Max(1.6f, stepW * 0.62f);
                    float halfMaxH = box.Height * 0.46f;

                    using (SolidBrush activeBrush = new SolidBrush(Color.FromArgb(96, 165, 250)))
                    using (SolidBrush clipBrush = new SolidBrush(Color.FromArgb(248, 113, 113)))
                    using (SolidBrush dimBrush = new SolidBrush(Color.FromArgb(71, 85, 105)))
                    {
                        for (int i = 0; i < barCount; i++)
                        {
                            double r = (i + 0.5) / barCount;
                            int idx0 = (int)((double)i * env.Length / barCount);
                            int idx1 = Math.Max(idx0 + 1, (int)((double)(i + 1) * env.Length / barCount));
                            float peak = 0f;
                            for (int k = idx0; k < idx1 && k < env.Length; k++)
                            {
                                if (env[k] > peak) peak = env[k];
                            }

                            float scaled = peak * _gain;
                            bool clipped = scaled > 1.0f;
                            float amp = Math.Min(1.0f, scaled);
                            float h = Math.Max(2f, amp * halfMaxH * 2f);
                            float bx = box.Left + i * stepW + (stepW - barW) / 2f;
                            float by = midY - h / 2f;

                            bool inSel = (r >= _startRatio && r <= _endRatio);
                            SolidBrush b = !inSel ? dimBrush : (clipped ? clipBrush : activeBrush);
                            g.FillRectangle(b, bx, by, barW, h);
                        }
                    }
                }

                // 两侧将被裁掉的区域暗色遮罩
                using (SolidBrush maskBrush = new SolidBrush(Color.FromArgb(135, 9, 13, 22)))
                {
                    if (sx > 0) g.FillRectangle(maskBrush, 0, 0, sx, Height);
                    if (ex < Width) g.FillRectangle(maskBrush, ex, 0, Width - ex, Height);
                }

                // 试听进度红线
                if (_playheadRatio >= _startRatio && _playheadRatio <= _endRatio)
                {
                    float px = RatioToX(_playheadRatio, box);
                    using (Pen playPen = new Pen(Color.FromArgb(248, 250, 252), 1.8f))
                    {
                        g.DrawLine(playPen, px, 2, px, Height - 2);
                    }
                }

                // 左右拖拽手柄
                DrawHandle(g, sx, true);
                DrawHandle(g, ex, false);

                g.Restore(saved);
            }
        }

        private void DrawHandle(Graphics g, float x, bool isLeft)
        {
            Color c = Color.FromArgb(59, 130, 246);
            using (Pen linePen = new Pen(c, 2.2f))
            {
                g.DrawLine(linePen, x, 0, x, Height);
            }

            float tabW = 12f;
            float tabH = 22f;
            float tx = isLeft ? x : (x - tabW);
            float ty = (Height - tabH) / 2f;
            RectangleF tab = new RectangleF(tx, ty, tabW, tabH);

            using (GraphicsPath tp = UiDraw.RoundedRect(tab, 4f))
            using (SolidBrush tb = new SolidBrush(c))
            {
                g.FillPath(tb, tp);
            }

            // 手柄里的两道小抓纹
            using (Pen grip = new Pen(Color.FromArgb(215, 255, 255, 255), 1.1f))
            {
                float gx = tab.X + tab.Width / 2f;
                g.DrawLine(grip, gx - 1.5f, ty + 6f, gx - 1.5f, ty + tabH - 6f);
                g.DrawLine(grip, gx + 1.5f, ty + 6f, gx + 1.5f, ty + tabH - 6f);
            }
        }
    }

    #endregion

    #region 简易编辑窗口（剪切 + 调整音量）

    internal sealed class AudioEditorForm : Form
    {
        private readonly float _dpiScale;
        private EditableWavAudio _audio;
        private readonly WaveOutPlayer _player = new WaveOutPlayer();
        private System.Windows.Forms.Timer _playTimer;

        private Label _lblFileName;
        private Label _lblFileMeta;
        private PillButton _btnLoadOther;
        private Panel _divider;

        private WaveformTrimControl _waveform;
        private Label _lblStartTime;
        private Label _lblKeepDuration;
        private Label _lblEndTime;
        private PillButton _btnResetTrim;

        private PillButton _btnPlay;
        private Label _lblVolCaption;
        private TrackBar _trkVolume;
        private Label _lblVolValue;
        private PillButton _btnAutoVol;
        private PillButton _btnResetVol;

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
            Text = "简易编辑 · 剪切与音量";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(248, 249, 251);

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildControls();
            LayoutControls();

            _playTimer = new System.Windows.Forms.Timer();
            _playTimer.Interval = 35;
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

        private void BuildControls()
        {
            _toolTip = new ToolTip();

            Font titleFont = new Font("Microsoft YaHei UI", 10.0f, FontStyle.Bold);
            Font smallFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            Font tinyFont = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Regular);
            Font monoFont = new Font("Consolas", 9.0f, FontStyle.Regular);
            Font btnPrimaryFont = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Bold);
            Font btnSmallFont = new Font("Microsoft YaHei UI", 8.3f, FontStyle.Regular);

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
                Text = "拖动波形两侧蓝条设置保留区间，下方调整音量",
                Font = tinyFont,
                ForeColor = Color.FromArgb(107, 114, 128),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _btnLoadOther = CreateSecondaryButton("打开文件…", btnSmallFont);
            _btnLoadOther.Click += delegate { PickAnotherFile(); };

            _divider = new Panel { BackColor = Color.FromArgb(229, 231, 235) };

            _waveform = new WaveformTrimControl();
            _waveform.SelectionChanged += delegate { StopPlayback(); UpdateTimeReadout(); };
            _waveform.PlayheadClicked += delegate(object s, double ratio) { StartPlaybackFromRatio(ratio); };

            _lblStartTime = new Label
            {
                Text = "开始 00:00.0",
                Font = monoFont,
                ForeColor = Color.FromArgb(71, 85, 105),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _lblKeepDuration = new Label
            {
                Text = "保留 00:00.0",
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(37, 99, 235),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _lblEndTime = new Label
            {
                Text = "结束 00:00.0",
                Font = monoFont,
                ForeColor = Color.FromArgb(71, 85, 105),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _btnResetTrim = CreateSecondaryButton("重置区间", btnSmallFont);
            _btnResetTrim.Click += delegate { _waveform.ResetSelection(); };

            _btnPlay = CreateSecondaryButton("▶ 试听选区", btnSmallFont);
            _btnPlay.Click += delegate { TogglePlayback(); };

            _lblVolCaption = new Label
            {
                Text = "音量",
                Font = smallFont,
                ForeColor = Color.FromArgb(51, 65, 85),
                AutoSize = true,
                BackColor = Color.Transparent
            };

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

            _lblVolValue = new Label
            {
                Text = "100% (0.0 dB)",
                Font = monoFont,
                ForeColor = Color.FromArgb(30, 41, 59),
                AutoSize = true,
                BackColor = Color.Transparent
            };

            _btnAutoVol = CreateSecondaryButton("自动平衡", btnSmallFont);
            _btnAutoVol.Click += delegate { AutoNormalizeVolume(); };
            _toolTip.SetToolTip(_btnAutoVol, "自动把选区声音调到合适响度，不破音");

            _btnResetVol = CreateSecondaryButton("还原", btnSmallFont);
            _btnResetVol.Click += delegate { _trkVolume.Value = 100; };

            _lblHint = new Label
            {
                Text = "提示：拖动左右蓝色手柄剪切头尾；标红表示音量过高可能破音",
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
                _waveform,
                _lblStartTime, _lblKeepDuration, _lblEndTime, _btnResetTrim,
                _btnPlay,
                _lblVolCaption, _trkVolume, _lblVolValue, _btnAutoVol, _btnResetVol,
                _lblHint, _btnOverwrite, _btnSaveAs
            });
        }

        private void LayoutControls()
        {
            int pad = S(20);
            int width = S(540);
            int contentW = width - pad * 2;
            int y = pad;

            // Header
            int loadBtnW = S(80);
            int smallBtnH = S(26);
            _btnLoadOther.SetBounds(pad + contentW - loadBtnW, y + S(4), loadBtnW, smallBtnH);
            _lblFileName.SetBounds(pad, y, contentW - loadBtnW - S(12), S(20));
            _lblFileMeta.Location = new Point(pad, y + S(22));
            y += S(42) + S(10);

            _divider.SetBounds(pad, y, contentW, Math.Max(1, S(1)));
            y += S(14);

            // Waveform box
            int waveH = S(112);
            _waveform.SetBounds(pad, y, contentW, waveH);
            y += waveH + S(10);

            // Trim time row + Play button
            int playBtnW = S(92);
            int resetTrimW = S(68);
            _btnPlay.SetBounds(pad, y, playBtnW, smallBtnH);
            _btnResetTrim.SetBounds(pad + contentW - resetTrimW, y, resetTrimW, smallBtnH);

            int midAreaX = _btnPlay.Right + S(12);
            int midAreaW = _btnResetTrim.Left - midAreaX - S(12);
            int lblY = y + (smallBtnH - _lblStartTime.PreferredHeight) / 2;
            _lblStartTime.Location = new Point(midAreaX, lblY);
            _lblKeepDuration.Location = new Point(midAreaX + (midAreaW - _lblKeepDuration.PreferredWidth) / 2, lblY);
            _lblEndTime.Location = new Point(midAreaX + midAreaW - _lblEndTime.PreferredWidth, lblY);
            y += smallBtnH + S(16);

            // Volume row
            int rowH = S(28);
            int resetVolW = S(48);
            int autoVolW = S(68);
            _btnResetVol.SetBounds(pad + contentW - resetVolW, y + S(1), resetVolW, smallBtnH);
            _btnAutoVol.SetBounds(_btnResetVol.Left - autoVolW - S(6), y + S(1), autoVolW, smallBtnH);

            _lblVolCaption.Location = new Point(pad, y + (rowH - _lblVolCaption.PreferredHeight) / 2);
            int valW = S(108);
            _lblVolValue.Location = new Point(_btnAutoVol.Left - valW - S(4), y + (rowH - _lblVolValue.PreferredHeight) / 2);

            int trkX = _lblVolCaption.Right + S(8);
            int trkW = Math.Max(S(100), _lblVolValue.Left - trkX - S(6));
            _trkVolume.SetBounds(trkX, y + S(2), trkW, S(24));
            y += rowH + S(16);

            // Hint + Bottom Action Buttons
            _lblHint.SetBounds(pad, y, contentW, S(18));
            y += S(18) + S(12);

            int saveAsW = S(100);
            int overwriteW = S(88);
            int actionH = S(34);
            _btnSaveAs.SetBounds(pad + contentW - saveAsW, y, saveAsW, actionH);
            _btnOverwrite.SetBounds(_btnSaveAs.Left - overwriteW - S(8), y, overwriteW, actionH);
            y += actionH + pad;

            ClientSize = new Size(width, y);
        }

        private void RepositionTimeLabels()
        {
            int midAreaX = _btnPlay.Right + S(12);
            int midAreaW = _btnResetTrim.Left - midAreaX - S(12);
            int lblY = _btnPlay.Top + (_btnPlay.Height - _lblStartTime.PreferredHeight) / 2;
            _lblStartTime.Location = new Point(midAreaX, lblY);
            _lblKeepDuration.Location = new Point(midAreaX + (midAreaW - _lblKeepDuration.PreferredWidth) / 2, lblY);
            _lblEndTime.Location = new Point(midAreaX + midAreaW - _lblEndTime.PreferredWidth, lblY);
        }

        private void TryLoadFile(string path)
        {
            StopPlayback();
            try
            {
                _audio = EditableWavAudio.Load(path);
                _lblFileName.Text = Path.GetFileName(path);
                _toolTip.SetToolTip(_lblFileName, path);
                _lblFileMeta.Text = string.Format("总时长 {0} · {1:0.#} kHz · {2}",
                    FormatShortTime(_audio.DurationSeconds),
                    _audio.SampleRate / 1000.0,
                    _audio.Channels == 2 ? "立体声 WAV" : (_audio.Channels + " 声道 WAV"));

                _trkVolume.Value = 100;
                _waveform.Gain = 1.0f;
                _waveform.SetAudio(_audio);
                UpdateControlsEnabled(true);
                UpdateTimeReadout();
                OnVolumeSliderChanged();
                _lblHint.Text = "拖动波形两侧蓝色手柄裁掉多余头尾，点「试听选区」实时检查效果";
            }
            catch (Exception ex)
            {
                _audio = null;
                UpdateControlsEnabled(false);
                _lblHint.Text = "载入失败：" + ex.Message;
            }
        }

        private void UpdateControlsEnabled(bool enabled)
        {
            _waveform.Enabled = enabled;
            _btnPlay.Enabled = enabled;
            _btnResetTrim.Enabled = enabled;
            _trkVolume.Enabled = enabled;
            _btnAutoVol.Enabled = enabled;
            _btnResetVol.Enabled = enabled;
            _btnOverwrite.Enabled = enabled;
            _btnSaveAs.Enabled = enabled;
            _btnPlay.Invalidate();
            _btnResetTrim.Invalidate();
            _btnAutoVol.Invalidate();
            _btnResetVol.Invalidate();
            _btnOverwrite.Invalidate();
            _btnSaveAs.Invalidate();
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

        private int SelectedStartFrame()
        {
            if (_audio == null) return 0;
            return (int)Math.Round(_waveform.StartRatio * _audio.TotalFrames);
        }

        private int SelectedEndFrame()
        {
            if (_audio == null) return 0;
            return Math.Max(SelectedStartFrame() + 1, (int)Math.Round(_waveform.EndRatio * _audio.TotalFrames));
        }

        private float CurrentGain()
        {
            return _trkVolume.Value / 100.0f;
        }

        private void UpdateTimeReadout()
        {
            if (_audio == null) return;
            double total = _audio.DurationSeconds;
            double tStart = _waveform.StartRatio * total;
            double tEnd = _waveform.EndRatio * total;
            double tKeep = Math.Max(0.0, tEnd - tStart);

            _lblStartTime.Text = "开始 " + FormatShortTime(tStart);
            _lblKeepDuration.Text = "保留 " + FormatShortTime(tKeep);
            _lblEndTime.Text = "结束 " + FormatShortTime(tEnd);
            RepositionTimeLabels();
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

            if (_player.IsPlaying)
            {
                StopPlayback();
            }
        }

        private void AutoNormalizeVolume()
        {
            if (_audio == null) return;
            float peak = _audio.ComputeRangePeak(SelectedStartFrame(), SelectedEndFrame());
            if (peak < 0.0005f)
            {
                _lblHint.Text = "选区内几乎没有声音，无法自动平衡音量";
                return;
            }
            // 目标峰值 0.89（约 -1 dB），既响亮又留足余量不破音
            int targetPct = (int)Math.Round((0.89f / peak) * 100f);
            targetPct = Math.Max(10, Math.Min(300, targetPct));
            _trkVolume.Value = targetPct;
            _lblHint.Text = string.Format("已自动将选区音量调整到 {0}%（合适响度，不破音）", targetPct);
        }

        private void TogglePlayback()
        {
            if (_player.IsPlaying)
            {
                StopPlayback();
            }
            else
            {
                StartPlaybackFromRatio(_waveform.StartRatio);
            }
        }

        private void StartPlaybackFromRatio(double startRatio)
        {
            if (_audio == null) return;
            StopPlayback();

            int sFrame = (int)Math.Round(Math.Max(_waveform.StartRatio, Math.Min(_waveform.EndRatio, startRatio)) * _audio.TotalFrames);
            int eFrame = SelectedEndFrame();
            if (eFrame <= sFrame) sFrame = SelectedStartFrame();
            if (eFrame <= sFrame) return;

            try
            {
                byte[] pcm = _audio.RenderSliceToPcmBytes(sFrame, eFrame, CurrentGain());
                _player.Play(pcm, _audio.SampleRate, _audio.Channels, sFrame);
                _waveform.PlayheadRatio = (double)sFrame / Math.Max(1, _audio.TotalFrames);
                _btnPlay.Text = "■ 停止试听";
                _btnPlay.Invalidate();
                _playTimer.Start();
            }
            catch (Exception ex)
            {
                _lblHint.Text = ex.Message;
            }
        }

        private void StopPlayback()
        {
            if (_playTimer != null) _playTimer.Stop();
            _player.Stop();
            if (_waveform != null) _waveform.PlayheadRatio = -1.0;
            if (_btnPlay != null)
            {
                _btnPlay.Text = "▶ 试听选区";
                _btnPlay.Invalidate();
            }
        }

        private void OnPlayTimerTick(object sender, EventArgs e)
        {
            if (_audio == null || !_player.IsPlaying)
            {
                StopPlayback();
                return;
            }
            double ratio = (double)_player.CurrentAbsoluteFrame / Math.Max(1, _audio.TotalFrames);
            _waveform.PlayheadRatio = ratio;
        }

        private void SaveAsNewFile()
        {
            if (_audio == null) return;
            StopPlayback();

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
                    _audio.ExportSlice(sfd.FileName, SelectedStartFrame(), SelectedEndFrame(), CurrentGain());
                    LastSavedPath = sfd.FileName;
                    _lblHint.Text = "已保存：" + Path.GetFileName(sfd.FileName);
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
            StopPlayback();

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
                _audio.ExportSlice(path, SelectedStartFrame(), SelectedEndFrame(), CurrentGain());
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
            StopPlayback();
            _player.Dispose();
            base.OnFormClosing(e);
        }

        public void SavePreviewScreenshot(string pngPath, double startRatio, double endRatio, int volumePercent)
        {
            _waveform.StartRatio = startRatio;
            _waveform.EndRatio = endRatio;
            _trkVolume.Value = volumePercent;
            Show();
            Refresh();
            Application.DoEvents();
            using (Bitmap bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb))
            {
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(pngPath, ImageFormat.Png);
            }
        }

        private static string FormatShortTime(double seconds)
        {
            if (seconds < 0) seconds = 0;
            int totalTenths = (int)Math.Round(seconds * 10.0);
            int tenths = totalTenths % 10;
            int totalSec = totalTenths / 10;
            int mins = totalSec / 60;
            int secs = totalSec % 60;
            return string.Format("{0:00}:{1:00}.{2}", mins, secs, tenths);
        }
    }

    #endregion
}
