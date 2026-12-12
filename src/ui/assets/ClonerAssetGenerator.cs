using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

namespace VClone.UI.Assets
{
    internal sealed class ClonerSpritePaths
    {
        public string TrackRingPath;
        public string BodySegmentPath;
        public string MicroSegmentPath;
        public string MousePuckPath;
        public string PadPuckPath;
    }

    internal static class ClonerAssetGenerator
    {
        public const int RingCanvasSize = 192;
        public const int PuckCanvasSize = 96;

        private const float RingCenter = RingCanvasSize * 0.5f;
        private const float RingRadius = 68f;
        private const float TrackThickness = 18.5f;
        private const float FillThickness = 15.8f;

        private static readonly Color PuckDarkGlyph = Color.FromArgb(245, 20, 24, 22);

        public static ClonerSpritePaths EnsureAssets()
        {
            string dir = Path.Combine(Path.GetTempPath(), "VClone_HUD");
            Directory.CreateDirectory(dir);
            CleanupOldClonerFiles(dir);

            string tag = unchecked((uint)Environment.TickCount).ToString("x");
            var paths = new ClonerSpritePaths
            {
                TrackRingPath = Path.Combine(dir, $"cloner_track_{tag}.png"),
                BodySegmentPath = Path.Combine(dir, $"cloner_seg_{tag}.png"),
                MicroSegmentPath = Path.Combine(dir, $"cloner_tip_{tag}.png"),
                MousePuckPath = Path.Combine(dir, $"cloner_puck_kb_{tag}.png"),
                PadPuckPath = Path.Combine(dir, $"cloner_puck_pad_{tag}.png")
            };

            RenderTrackRing(paths.TrackRingPath);
            RenderArcSlice(paths.BodySegmentPath, halfSweepDeg: 4.4f);
            RenderArcSlice(paths.MicroSegmentPath, halfSweepDeg: 1.1f);
            RenderPuck(paths.MousePuckPath, isGamepad: false);
            RenderPuck(paths.PadPuckPath, isGamepad: true);

            return paths;
        }

        private static void CleanupOldClonerFiles(string dir)
        {
            try
            {
                foreach (string file in Directory.GetFiles(dir, "cloner_*.png"))
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch
            {
            }
        }

        // clean flat translucent ring with zero dark border lines
        private static void RenderTrackRing(string path)
        {
            using (var bmp = new Bitmap(RingCanvasSize, RingCanvasSize, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = CreateGraphics(bmp))
                {
                    float d = RingRadius * 2f;
                    using (var trackPen = new Pen(Color.FromArgb(95, 255, 255, 255), TrackThickness))
                        g.DrawEllipse(trackPen, RingCenter - RingRadius, RingCenter - RingRadius, d, d);
                }

                BleedPureRgb(bmp, 222, 230, 225);
                bmp.Save(path, ImageFormat.Png);
            }
        }

        // bleed pure white rgb into alpha=0 texels so dx11 bilinear filter never makes black seam lines
        private static void RenderArcSlice(string path, float halfSweepDeg)
        {
            using (var bmp = new Bitmap(RingCanvasSize, RingCanvasSize, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = CreateGraphics(bmp))
                {
                    float d = RingRadius * 2f;
                    // slightly thinner than track so overlapping slices sit flush without blooming out
                    using (var segPen = new Pen(Color.White, FillThickness)
                    {
                        StartCap = LineCap.Round,
                        EndCap = LineCap.Round
                    })
                    {
                        g.DrawArc(segPen, RingCenter - RingRadius, RingCenter - RingRadius, d, d, -90f - halfSweepDeg, halfSweepDeg * 2f);
                    }
                }

                BleedPureRgb(bmp, 255, 255, 255);
                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static void BleedPureRgb(Bitmap bmp, byte r, byte g, byte b)
        {
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = Math.Abs(data.Stride) * bmp.Height;
                byte[] pixels = new byte[byteCount];
                Marshal.Copy(data.Scan0, pixels, 0, byteCount);

                for (int i = 0; i < byteCount; i += 4)
                {
                    pixels[i] = b;
                    pixels[i + 1] = g;
                    pixels[i + 2] = r;
                }

                Marshal.Copy(pixels, 0, data.Scan0, byteCount);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static void RenderPuck(string path, bool isGamepad)
        {
            const float c = PuckCanvasSize * 0.5f;
            const float r = 38f;

            using (var bmp = new Bitmap(PuckCanvasSize, PuckCanvasSize, PixelFormat.Format32bppArgb))
            using (Graphics g = CreateGraphics(bmp))
            {
                using (var body = new SolidBrush(Color.White))
                    g.FillEllipse(body, c - r, c - r, r * 2f, r * 2f);

                if (isGamepad)
                {
                    DrawPuckLetterR(g, c, c);
                }
                else
                {
                    DrawMiniMouseIcon(g, c, c);
                }

                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static void DrawPuckLetterR(Graphics g, float cx, float cy)
        {
            using (var family = new FontFamily("Segoe UI"))
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(PuckDarkGlyph))
            {
                path.AddString("R", family, (int)FontStyle.Bold, 40f, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF bounds = path.GetBounds();

                using (var matrix = new Matrix())
                {
                    matrix.Translate(cx - (bounds.Left + bounds.Width * 0.5f), cy - (bounds.Top + bounds.Height * 0.5f));
                    path.Transform(matrix);
                }

                g.FillPath(brush, path);
            }
        }

        private static void DrawMiniMouseIcon(Graphics g, float cx, float cy)
        {
            const float w = 24f;
            const float h = 36f;
            float x = cx - w * 0.5f;
            float y = cy - h * 0.5f;

            using (var mousePath = new GraphicsPath())
            using (var pen = new Pen(PuckDarkGlyph, 4.2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                mousePath.AddArc(x, y, w, w, 180f, 180f);
                mousePath.AddArc(x, y + h - w, w, w, 0f, 180f);
                mousePath.CloseFigure();

                g.DrawPath(pen, mousePath);
                g.DrawLine(pen, cx, y + 6f, cx, y + 14f);
            }
        }

        private static Graphics CreateGraphics(Bitmap bmp)
        {
            Graphics g = Graphics.FromImage(bmp);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            return g;
        }
    }
}
