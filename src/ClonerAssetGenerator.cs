using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace VClone
{
    internal sealed class ClonerSpritePaths
    {
        public string DialBasePath;
        public string ArcSegmentPath;
        public string ScannerNodePath;
        public string CenterGlyphPath;
    }

    internal static class ClonerAssetGenerator
    {
        public const int Size = 320;
        private const float Center = Size * 0.5f;
        private const float TrackRadius = 112f;

        private static readonly Color BgPlate = Color.FromArgb(228, 14, 19, 17);
        private static readonly Color OuterRim = Color.FromArgb(220, 36, 48, 42);
        private static readonly Color TrackGroove = Color.FromArgb(235, 24, 32, 28);
        private static readonly Color TickMinor = Color.FromArgb(120, 140, 160, 148);
        private static readonly Color TickMajor = Color.FromArgb(200, 195, 215, 202);
        private static readonly Color InnerHub = Color.FromArgb(240, 20, 27, 24);
        private static readonly Color SubtleLabel = Color.FromArgb(195, 190, 205, 195);

        public static ClonerSpritePaths EnsureAssets()
        {
            string dir = Path.Combine(Path.GetTempPath(), "VClone_HUD");
            Directory.CreateDirectory(dir);
            CleanupOldClonerFiles(dir);

            string tag = unchecked((uint)Environment.TickCount).ToString("x");
            var paths = new ClonerSpritePaths
            {
                DialBasePath = Path.Combine(dir, $"cloner_dial_{tag}.png"),
                ArcSegmentPath = Path.Combine(dir, $"cloner_seg_{tag}.png"),
                ScannerNodePath = Path.Combine(dir, $"cloner_node_{tag}.png"),
                CenterGlyphPath = Path.Combine(dir, $"cloner_glyph_{tag}.png")
            };

            RenderDialBase(paths.DialBasePath);
            RenderArcSegment(paths.ArcSegmentPath);
            RenderScannerNode(paths.ScannerNodePath);
            RenderCenterGlyph(paths.CenterGlyphPath);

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

        private static void RenderDialBase(string path)
        {
            using (var bmp = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            using (Graphics g = CreateGraphics(bmp))
            {
                FillCircle(g, Color.FromArgb(95, 0, 0, 0), Center + 3f, Center + 4f, 146f);
                FillCircle(g, BgPlate, Center, Center, 144f);

                using (var rimPen = new Pen(OuterRim, 3.0f))
                    g.DrawEllipse(rimPen, Center - 142f, Center - 142f, 284f, 284f);

                // degree ticks around outer rf ring
                using (var minorPen = new Pen(TickMinor, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var majorPen = new Pen(TickMajor, 2.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    for (int i = 0; i < 36; i++)
                    {
                        bool major = i % 3 == 0;
                        double rad = i * 10.0 * Math.PI / 180.0;
                        float cos = (float)Math.Cos(rad);
                        float sin = (float)Math.Sin(rad);

                        float rOut = 135f;
                        float rIn = major ? 125f : 129f;
                        g.DrawLine(
                            major ? majorPen : minorPen,
                            Center + cos * rIn,
                            Center + sin * rIn,
                            Center + cos * rOut,
                            Center + sin * rOut
                        );
                    }
                }

                using (var groovePen = new Pen(TrackGroove, 16f))
                    g.DrawEllipse(groovePen, Center - TrackRadius, Center - TrackRadius, TrackRadius * 2f, TrackRadius * 2f);

                using (var innerGuidePen = new Pen(OuterRim, 1.5f))
                    g.DrawEllipse(innerGuidePen, Center - 86f, Center - 86f, 172f, 172f);

                FillCircle(g, InnerHub, Center, Center, 68f);
                using (var hubRim = new Pen(OuterRim, 2.2f))
                    g.DrawEllipse(hubRim, Center - 68f, Center - 68f, 136f, 136f);

                DrawCenteredLabel(g, "SIGNAL SCAN", Center, Center + 44f, 15f, SubtleLabel);

                bmp.Save(path, ImageFormat.Png);
            }
        }

        // white 12-deg segment at 12 oclock, rotated + tinted via dx11 for smooth radial fill
        private static void RenderArcSegment(string path)
        {
            using (var bmp = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            using (Graphics g = CreateGraphics(bmp))
            {
                using (var glowPen = new Pen(Color.FromArgb(70, 255, 255, 255), 20f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                })
                using (var corePen = new Pen(Color.White, 12.5f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                })
                {
                    float d = TrackRadius * 2f;
                    g.DrawArc(glowPen, Center - TrackRadius, Center - TrackRadius, d, d, -96.5f, 13f);
                    g.DrawArc(corePen, Center - TrackRadius, Center - TrackRadius, d, d, -96f, 12f);
                }

                bmp.Save(path, ImageFormat.Png);
            }
        }

        // orbiting scanner indicator at 12 oclock
        private static void RenderScannerNode(string path)
        {
            using (var bmp = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            using (Graphics g = CreateGraphics(bmp))
            {
                float nodeY = Center - TrackRadius;

                using (var bracketPen = new Pen(Color.White, 4.2f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                })
                {
                    float d = (TrackRadius - 18f) * 2f;
                    float r = TrackRadius - 18f;
                    g.DrawArc(bracketPen, Center - r, Center - r, d, d, -104f, 28f);
                }

                FillCircle(g, Color.FromArgb(95, 255, 255, 255), Center, nodeY, 15f);
                FillCircle(g, Color.FromArgb(255, 18, 24, 21), Center, nodeY, 11.5f);

                using (var ringPen = new Pen(Color.White, 3.8f))
                    g.DrawEllipse(ringPen, Center - 10f, nodeY - 10f, 20f, 20f);

                FillCircle(g, Color.White, Center, nodeY, 4.2f);

                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static void RenderCenterGlyph(string path)
        {
            using (var bmp = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            using (Graphics g = CreateGraphics(bmp))
            {
                float cy = Center - 8f;

                using (var wavePen = new Pen(Color.White, 3.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawArc(wavePen, Center - 16f, cy - 18f, 32f, 32f, 210f, 120f);
                    g.DrawArc(wavePen, Center - 26f, cy - 28f, 52f, 52f, 215f, 110f);
                    g.DrawArc(wavePen, Center - 36f, cy - 38f, 72f, 72f, 222f, 96f);
                }

                FillCircle(g, Color.White, Center, cy + 8f, 6.5f);

                using (var stemPen = new Pen(Color.White, 5.0f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(stemPen, Center, cy + 12f, Center, cy + 24f);

                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static void DrawCenteredLabel(Graphics g, string text, float cx, float cy, float size, Color color)
        {
            using (var family = new FontFamily("Segoe UI"))
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(color))
            {
                path.AddString(text, family, (int)FontStyle.Bold, size, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF bounds = path.GetBounds();

                using (var matrix = new Matrix())
                {
                    matrix.Translate(cx - (bounds.Left + bounds.Width * 0.5f), cy - (bounds.Top + bounds.Height * 0.5f));
                    path.Transform(matrix);
                }

                g.FillPath(brush, path);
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

        private static void FillCircle(Graphics g, Color color, float cx, float cy, float radius)
        {
            using (var brush = new SolidBrush(color))
                g.FillEllipse(brush, cx - radius, cy - radius, radius * 2f, radius * 2f);
        }
    }
}
