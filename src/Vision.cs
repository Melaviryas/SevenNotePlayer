using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SevenNote
{
    public sealed class Recognition
    {
        public Point[] Points;
        public double Confidence;
    }
    public sealed class Gray
    {
        public readonly int Width, Height;
        public readonly byte[] Pixels;
        public readonly double Factor;
        public Gray(Bitmap source, int maxWidth)
        {
            Factor = Math.Min(1.0, maxWidth / (double)source.Width);
            Width = Math.Max(1, (int)Math.Round(source.Width * Factor));
            Height = Math.Max(1, (int)Math.Round(source.Height * Factor));
            Pixels = new byte[Width * Height];
            using (Bitmap resized = new Bitmap(Width, Height, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(resized))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(source, new Rectangle(0, 0, Width, Height));
                }
                BitmapData data = resized.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    byte[] row = new byte[Math.Abs(data.Stride)];
                    for (int y = 0; y < Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        for (int x = 0; x < Width; x++) Pixels[y * Width + x] = (byte)((row[x * 3 + 2] * 77 + row[x * 3 + 1] * 150 + row[x * 3] * 29) >> 8);
                    }
                }
                finally { resized.UnlockBits(data); }
            }
        }
        public int At(int x, int y) { return Pixels[y * Width + x]; }
    }
    public sealed class ButtonRecognizer
    {
        // Digit centers in the user's reference keyboard strip (1505 x 201).
        public static readonly int[] ReferenceX = { 243, 437, 632, 825, 1020, 1214, 1406 };
        const int ReferenceY = 72;
        readonly Point[][] dark = new Point[7][];
        readonly Point[][] light = new Point[7][];
        static Point[] Subsample(List<Point> source, int count)
        {
            if (source.Count == 0) throw new InvalidOperationException("参考图片中未找到按钮数字。");
            Point[] r = new Point[Math.Min(count, source.Count)];
            for (int i = 0; i < r.Length; i++) r[i] = source[i * source.Count / r.Length];
            return r;
        }
        public ButtonRecognizer(Bitmap reference)
        {
            if (reference.Width != 1505 || reference.Height != 201) throw new InvalidOperationException("参考模板尺寸不正确。");
            Gray src = new Gray(reference, 2000);
            for (int k = 0; k < 7; k++)
            {
                List<Point> ink = new List<Point>(), white = new List<Point>();
                for (int y = 47; y <= 96; y += 2)
                    for (int x = ReferenceX[k] - 23; x <= ReferenceX[k] + 23; x += 2)
                    {
                        int v = src.At(x, y);
                        if (v < 145 && src.At(x - 1, y) < 160 && src.At(x + 1, y) < 160 && src.At(x, y - 1) < 160 && src.At(x, y + 1) < 160)
                            ink.Add(new Point(x - ReferenceX[k], y - ReferenceY));
                        else if (v > 190 && src.At(x - 2, y) > 180 && src.At(x + 2, y) > 180 && src.At(x, y - 2) > 180 && src.At(x, y + 2) > 180)
                            white.Add(new Point(x - ReferenceX[k], y - ReferenceY));
                    }
                dark[k] = Subsample(ink, 40); light[k] = Subsample(white, 28);
            }
        }
        double Digit(Gray frame, int digit, double cx, double cy, double scale, bool quick)
        {
            if (cx - 27 * scale < 0 || cx + 27 * scale >= frame.Width || cy - 28 * scale < 0 || cy + 28 * scale >= frame.Height) return 0;
            int hits = 0, n = quick ? Math.Min(14, dark[digit].Length) : dark[digit].Length;
            for (int j = 0; j < n; j++)
            {
                Point p = dark[digit][j * dark[digit].Length / n];
                int x = (int)Math.Round(cx + p.X * scale), y = (int)Math.Round(cy + p.Y * scale);
                bool inkPixel = frame.At(x, y) < 170;
                if (quick && !inkPixel)
                    inkPixel = frame.At(x - 1, y) < 170 || frame.At(x + 1, y) < 170 || frame.At(x, y - 1) < 170 || frame.At(x, y + 1) < 170;
                if (inkPixel) hits++;
            }
            double ink = hits / (double)n;
            if (quick && ink < 0.58) return 0;
            hits = 0; n = quick ? Math.Min(10, light[digit].Length) : light[digit].Length;
            for (int j = 0; j < n; j++)
            {
                Point p = light[digit][j * light[digit].Length / n];
                int x = (int)Math.Round(cx + p.X * scale), y = (int)Math.Round(cy + p.Y * scale);
                if (frame.At(x, y) > 170) hits++;
            }
            return ink * 0.65 + hits / (double)n * 0.35;
        }
        double Row(Gray frame, double x, double y, double scale, bool quick)
        {
            double total = 0;
            for (int k = 0; k < 7; k++)
            {
                double score = Digit(frame, k, x + (ReferenceX[k] - ReferenceX[0]) * scale, y, scale, quick);
                if (score < 0.69) return 0;
                total += score;
            }
            return total / 7;
        }
        public Recognition Find(Bitmap screenshot)
        {
            Gray frame = new Gray(screenshot, 960);
            double best = 0, bx = 0, by = 0, bs = 0;
            double baseScale = frame.Width / 1505.0;
            int yStart = frame.Height > 240 ? (int)(frame.Height * 0.28) : 8;
            for (double q = 0.50; q <= 1.226; q += 0.025)
            {
                double scale = baseScale * q;
                double span = (ReferenceX[6] - ReferenceX[0]) * scale;
                int margin = (int)Math.Ceiling(29 * scale);
                for (int y = Math.Max(yStart, margin); y < frame.Height - margin; y += 3)
                    for (int x = margin; x + span + margin < frame.Width; x += 4)
                    {
                        if (Digit(frame, 0, x, y, scale, true) < 0.78 || Digit(frame, 6, x + span, y, scale, true) < 0.75) continue;
                        double score = Row(frame, x, y, scale, true);
                        if (score > best) { best = score; bx = x; by = y; bs = scale; }
                    }
            }
            if (best < 0.73) return null;
            double coarseX = bx, coarseY = by, coarseScale = bs;
            best = 0;
            for (double scale = coarseScale * 0.9875; scale <= coarseScale * 1.0126; scale += coarseScale * 0.00625)
                for (double y = coarseY - 3; y <= coarseY + 3; y++)
                    for (double x = coarseX - 4; x <= coarseX + 4; x++)
                    {
                        double score = Row(frame, x, y, scale, false);
                        if (score > best) { best = score; bx = x; by = y; bs = scale; }
                    }
            if (best < 0.83) return null;
            Point[] points = new Point[7];
            for (int k = 0; k < 7; k++) points[k] = new Point((int)Math.Round((bx + (ReferenceX[k] - ReferenceX[0]) * bs) / frame.Factor), (int)Math.Round(by / frame.Factor));
            return new Recognition { Points = points, Confidence = best };
        }
        public double Check(Bitmap screenshot, Point[] points)
        {
            if (points == null || points.Length != 7) return 0;
            Gray frame = new Gray(screenshot, 960);
            double scale = (points[6].X - points[0].X) / (double)(ReferenceX[6] - ReferenceX[0]) * frame.Factor;
            if (scale <= 0) return 0;
            double total = 0;
            for (int k = 0; k < 7; k++)
            {
                double best = 0;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        best = Math.Max(best, Digit(frame, k, points[k].X * frame.Factor + dx, points[k].Y * frame.Factor + dy, scale, false));
                if (best < 0.63) return best;
                total += best;
            }
            return total / 7;
        }
    }
}
