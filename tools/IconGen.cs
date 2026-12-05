// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Wayne Wang (GitHub: @jerrykimo)
// 复刻 Mac 版「系统录音」图标（深蓝灰圆角方块 + 白色渐变声波竖条 + 右上角录制红点）
// 生成含 16/32/48/64/128/256 多尺寸 PNG 的标准 Windows .ico 文件。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class IconGenerator
{
    private static readonly int[] Sizes = { 16, 32, 48, 64, 128, 256 };

    private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
    {
        float d = radius * 2f;
        GraphicsPath path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static byte[] RenderPng(int size)
    {
        float S = size;
        float k = S / 1024f;
        bool compact = size <= 32;
        bool medium = size > 32 && size <= 64;

        using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            // 底板
            RectangleF body = new RectangleF(64f * k, 64f * k, 896f * k, 896f * k);
            float radius = 200f * k;
            using (GraphicsPath shape = CreateRoundedRect(body, radius))
            {
                GraphicsState saved = g.Save();
                g.SetClip(shape);

                using (LinearGradientBrush baseBrush = new LinearGradientBrush(
                    new PointF(0, 64f * k),
                    new PointF(0, 960f * k),
                    Color.FromArgb(255, 52, 84, 122),   // #33547A
                    Color.FromArgb(255, 14, 26, 43)))   // #0E1A2B
                {
                    g.FillRectangle(baseBrush, body);
                }

                if (!compact)
                {
                    // 中央柔和蓝光
                    using (GraphicsPath glowPath = new GraphicsPath())
                    {
                        float r = 450f * k;
                        glowPath.AddEllipse(512f * k - r, 512f * k - r, r * 2f, r * 2f);
                        using (PathGradientBrush pgb = new PathGradientBrush(glowPath))
                        {
                            pgb.CenterColor = Color.FromArgb(52, 89, 158, 255);
                            pgb.SurroundColors = new Color[] { Color.FromArgb(0, 89, 158, 255) };
                            g.FillEllipse(pgb, 512f * k - r, 512f * k - r, r * 2f, r * 2f);
                        }
                    }

                    // 顶部轻柔高光
                    RectangleF sheenRect = new RectangleF(64f * k, 64f * k, 896f * k, 406f * k);
                    using (LinearGradientBrush sheen = new LinearGradientBrush(
                        new PointF(0, 64f * k),
                        new PointF(0, 470f * k),
                        Color.FromArgb(38, 255, 255, 255),
                        Color.FromArgb(0, 255, 255, 255)))
                    {
                        g.FillRectangle(sheen, sheenRect);
                    }
                }

                g.Restore(saved);
            }

            // 声波竖条
            float[] envelope;
            float barW;
            float gap;
            if (compact)
            {
                envelope = new float[] { 0.42f, 1.0f, 0.42f };
                barW = 168f * k;
                gap = 76f * k;
            }
            else if (medium)
            {
                envelope = new float[] { 0.28f, 0.55f, 0.80f, 1.0f, 0.80f, 0.55f, 0.28f };
                barW = 72f * k;
                gap = 30f * k;
            }
            else
            {
                envelope = new float[] { 0.26f, 0.46f, 0.68f, 0.88f, 1.0f, 0.88f, 0.68f, 0.46f, 0.26f };
                barW = 52f * k;
                gap = 26f * k;
            }

            float maxH = 420f * k;
            float totalW = envelope.Length * barW + (envelope.Length - 1) * gap;
            float startX = (S - totalW) / 2f;

            for (int i = 0; i < envelope.Length; i++)
            {
                float h = maxH * envelope[i];
                float x = startX + i * (barW + gap);
                float y = 512f * k - h / 2f;
                RectangleF barRect = new RectangleF(x, y, barW, h);
                using (GraphicsPath barPath = CreateRoundedRect(barRect, Math.Min(barW, h) / 2f))
                using (LinearGradientBrush barBrush = new LinearGradientBrush(
                    new PointF(0, y),
                    new PointF(0, y + h),
                    Color.FromArgb(255, 255, 255, 255),
                    Color.FromArgb(255, 169, 201, 236)))
                {
                    g.FillPath(barBrush, barPath);
                }
            }

            // 右上角录制红点
            float cx = 772f * k;
            float cy = 252f * k;
            float dr = compact ? 88f * k : (medium ? 68f * k : 56f * k);
            RectangleF dot = new RectangleF(cx - dr, cy - dr, dr * 2f, dr * 2f);

            if (compact)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 245, 84, 74)))
                {
                    g.FillEllipse(b, dot);
                }
            }
            else
            {
                float ring = medium ? 8f * k : 12f * k;
                RectangleF outer = new RectangleF(cx - dr - ring, cy - dr - ring, (dr + ring) * 2f, (dr + ring) * 2f);
                using (SolidBrush ob = new SolidBrush(Color.FromArgb(242, 12, 22, 38)))
                {
                    g.FillEllipse(ob, outer);
                }

                using (LinearGradientBrush rb = new LinearGradientBrush(
                    new PointF(0, cy - dr),
                    new PointF(0, cy + dr),
                    Color.FromArgb(255, 255, 123, 111), // #FF7B6F
                    Color.FromArgb(255, 229, 68, 59)))  // #E5443B
                {
                    g.FillEllipse(rb, dot);
                }

                using (SolidBrush hi = new SolidBrush(Color.FromArgb(66, 255, 255, 255)))
                {
                    g.FillEllipse(hi, cx - dr * 0.58f, cy - dr * 0.66f, dr * 0.72f, dr * 0.42f);
                }
            }

            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    public static void Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: IconGen.exe <output.ico> [preview.png]");
            Environment.Exit(1);
        }

        string icoPath = args[0];
        List<byte[]> pngs = new List<byte[]>();
        foreach (int s in Sizes)
        {
            pngs.Add(RenderPng(s));
        }

        if (args.Length >= 2)
        {
            File.WriteAllBytes(args[1], RenderPng(512));
        }

        // Write PNG-backed ICO container
        using (FileStream fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write))
        using (BinaryWriter bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0);           // reserved
            bw.Write((ushort)1);           // type = 1 (icon)
            bw.Write((ushort)Sizes.Length);// count

            int offset = 6 + 16 * Sizes.Length;
            for (int i = 0; i < Sizes.Length; i++)
            {
                int s = Sizes[i];
                bw.Write((byte)(s >= 256 ? 0 : s)); // width (0 means 256)
                bw.Write((byte)(s >= 256 ? 0 : s)); // height
                bw.Write((byte)0);                  // color palette
                bw.Write((byte)0);                  // reserved
                bw.Write((ushort)1);                // color planes
                bw.Write((ushort)32);               // bits per pixel
                bw.Write((uint)pngs[i].Length);     // bytes in resource
                bw.Write((uint)offset);             // offset
                offset += pngs[i].Length;
            }

            for (int i = 0; i < pngs.Count; i++)
            {
                bw.Write(pngs[i]);
            }
        }
        Console.WriteLine("Generated icon: " + icoPath);
    }
}
