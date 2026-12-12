using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace VClone.UI.Assets
{
    internal static class PromptAssetGenerator
    {
        public const int CanvasWidth = 640;
        public const int CanvasHeight = 216;

        private static readonly Color ShadowColor = Color.FromArgb(115, 0, 0, 0);
        private static readonly Color DarkOutline = Color.FromArgb(255, 18, 22, 20);
        private static readonly Color KeyBadgeFill = Color.FromArgb(255, 236, 240, 238);
        private static readonly Color KeyBadgeInnerRing = Color.FromArgb(175, 38, 46, 42);
        private static readonly Color DarkCircleFill = Color.FromArgb(248, 24, 31, 28);
        private static readonly Color FranklinGreen = Color.FromArgb(255, 92, 214, 122);
        private static readonly Color FranklinGreenRim = Color.FromArgb(105, 92, 214, 122);
        private static readonly Color FranklinGreenTint = Color.FromArgb(48, 92, 214, 122);
        private static readonly Color LabelWhite = Color.FromArgb(255, 244, 248, 244);

        public static void EnsureAssets(out string keyboardSpritePath, out string gamepadSpritePath)
        {
            string dir = Path.Combine(Path.GetTempPath(), "VClone_HUD");
            Directory.CreateDirectory(dir);
            CleanupOldCache(dir);

            // unique tag per reload so insert key in-game alwys grabs fresh png
            string reloadTag = unchecked((uint)Environment.TickCount).ToString("x");
            keyboardSpritePath = Path.Combine(dir, $"door_prompt_kb_{reloadTag}.png");
            gamepadSpritePath = Path.Combine(dir, $"door_prompt_pad_{reloadTag}.png");

            RenderPromptSheet(keyboardSpritePath, isGamepad: false);
            RenderPromptSheet(gamepadSpritePath, isGamepad: true);
        }

        private static void CleanupOldCache(string dir)
        {
            try
            {
                foreach (string oldFile in Directory.GetFiles(dir, "door_*.png"))
                {
                    try { File.Delete(oldFile); } catch { }
                }
            }
            catch
            {
            }
        }

        private static void RenderPromptSheet(string outputPath, bool isGamepad)
        {
            using (var bmp = new Bitmap(CanvasWidth, CanvasHeight, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                const float row1Y = 56f;
                const float row2Y = 160f;
                const float keyBadgeX = 54f;
                const float iconBadgeX = 154f;
                const float labelLeftX = 216f;

                // bake text into same sprite so camera rotation doesnt lag text 1 frame behind icons
                DrawInputBadge(g, keyBadgeX, row1Y, isGamepad, isTopRow: true);
                DrawIconCircleBase(g, iconBadgeX, row1Y);
                DrawPhoneSignalGlyph(g, iconBadgeX, row1Y);
                DrawCleanHudLabel(g, "CLONE KEY", labelLeftX, row1Y);

                DrawInputBadge(g, keyBadgeX, row2Y, isGamepad, isTopRow: false);
                DrawIconCircleBase(g, iconBadgeX, row2Y);
                DrawCrackedWindowGlyph(g, iconBadgeX, row2Y);
                DrawCleanHudLabel(g, "SMASH WINDOW", labelLeftX, row2Y);

                bmp.Save(outputPath, ImageFormat.Png);
            }
        }

        private static void DrawInputBadge(Graphics g, float cx, float cy, bool isGamepad, bool isTopRow)
        {
            const float outerR = 43f;
            const float fillR = 38.5f;
            const float innerRingR = 33.5f;

            FillCircle(g, ShadowColor, cx + 2f, cy + 3f, outerR);
            FillCircle(g, DarkOutline, cx, cy, outerR);
            FillCircle(g, KeyBadgeFill, cx, cy, fillR);

            using (var ringPen = new Pen(KeyBadgeInnerRing, 2.4f))
                g.DrawEllipse(ringPen, cx - innerRingR, cy - innerRingR, innerRingR * 2f, innerRingR * 2f);

            if (!isGamepad)
            {
                DrawCenteredKeyLetter(g, isTopRow ? "F" : "E", cx, cy);
                return;
            }

            using (var glyphPen = new Pen(DarkOutline, 6.2f) { LineJoin = LineJoin.Round })
            {
                if (isTopRow)
                {
                    PointF[] triangle =
                    {
                        new PointF(cx, cy - 16.5f),
                        new PointF(cx + 15.5f, cy + 11.5f),
                        new PointF(cx - 15.5f, cy + 11.5f)
                    };
                    g.DrawPolygon(glyphPen, triangle);
                }
                else
                {
                    g.DrawRectangle(glyphPen, cx - 13.5f, cy - 13.5f, 27f, 27f);
                }
            }
        }

        private static void DrawCenteredKeyLetter(Graphics g, string letter, float cx, float cy)
        {
            using (var family = new FontFamily("Segoe UI"))
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(DarkOutline))
            {
                path.AddString(letter, family, (int)FontStyle.Bold, 42f, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF bounds = path.GetBounds();

                using (var matrix = new Matrix())
                {
                    float dx = cx - (bounds.Left + bounds.Width * 0.5f);
                    float dy = cy - (bounds.Top + bounds.Height * 0.5f);
                    matrix.Translate(dx, dy);
                    path.Transform(matrix);
                }

                g.FillPath(brush, path);
            }
        }

        private static void DrawIconCircleBase(Graphics g, float cx, float cy)
        {
            const float outerR = 43f;
            const float fillR = 38.5f;

            FillCircle(g, ShadowColor, cx + 2f, cy + 3f, outerR);
            FillCircle(g, DarkOutline, cx, cy, outerR);
            FillCircle(g, DarkCircleFill, cx, cy, fillR);

            using (var rimPen = new Pen(FranklinGreenRim, 1.8f))
                g.DrawEllipse(rimPen, cx - fillR, cy - fillR, fillR * 2f, fillR * 2f);
        }

        // custom phone + nfc pulse icon for vclone
        private static void DrawPhoneSignalGlyph(Graphics g, float cx, float cy)
        {
            float phoneW = 22f;
            float phoneH = 34f;
            float phoneX = cx - phoneW * 0.5f;
            float phoneY = cy - 9f;

            using (GraphicsPath phoneBody = BuildRoundedRect(phoneX, phoneY, phoneW, phoneH, 5f))
            using (var tint = new SolidBrush(FranklinGreenTint))
            using (var border = new Pen(FranklinGreen, 3.6f) { LineJoin = LineJoin.Round })
            {
                g.FillPath(tint, phoneBody);
                g.DrawPath(border, phoneBody);
            }

            FillCircle(g, FranklinGreen, cx, phoneY + phoneH - 5.2f, 2.0f);

            using (var pulsePen = new Pen(FranklinGreen, 3.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                float waveCenterY = phoneY + 2f;
                g.DrawArc(pulsePen, cx - 13f, waveCenterY - 14f, 26f, 26f, 215f, 110f);
                g.DrawArc(pulsePen, cx - 20f, waveCenterY - 21f, 40f, 40f, 220f, 100f);
            }
        }

        // custom cracked side-window icon
        private static void DrawCrackedWindowGlyph(Graphics g, float cx, float cy)
        {
            PointF[] glassPoly =
            {
                new PointF(cx - 8f, cy - 17f),
                new PointF(cx + 18f, cy - 17f),
                new PointF(cx + 18f, cy + 16f),
                new PointF(cx - 19f, cy + 16f),
                new PointF(cx - 19f, cy - 4f)
            };

            using (var glassPath = new GraphicsPath())
            {
                glassPath.AddPolygon(glassPoly);

                using (var tint = new SolidBrush(FranklinGreenTint))
                    g.FillPath(tint, glassPath);

                using (var framePen = new Pen(FranklinGreen, 3.8f) { LineJoin = LineJoin.Round })
                    g.DrawPath(framePen, glassPath);
            }

            PointF hit = new PointF(cx + 1f, cy + 1f);
            using (var crackPen = new Pen(FranklinGreen, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(crackPen, hit, new PointF(cx - 11f, cy - 10f));
                g.DrawLine(crackPen, hit, new PointF(cx + 14f, cy - 12f));
                g.DrawLine(crackPen, hit, new PointF(cx + 15f, cy + 9f));
                g.DrawLine(crackPen, hit, new PointF(cx - 13f, cy + 12f));
                g.DrawLine(crackPen, hit, new PointF(cx + 1f, cy - 15f));
            }

            FillCircle(g, FranklinGreen, hit.X, hit.Y, 2.6f);
        }

        private static void DrawCleanHudLabel(Graphics g, string text, float leftX, float centerY)
        {
            using (var family = new FontFamily("Segoe UI"))
            using (var path = new GraphicsPath())
            {
                path.AddString(text, family, (int)FontStyle.Bold, 41f, PointF.Empty, StringFormat.GenericTypographic);

                RectangleF bounds = path.GetBounds();
                using (var place = new Matrix())
                {
                    float dx = leftX - bounds.Left;
                    float dy = centerY - (bounds.Top + bounds.Height * 0.5f);
                    place.Translate(dx, dy);
                    path.Transform(place);
                }

                using (var shadowPath = (GraphicsPath)path.Clone())
                using (var shadowShift = new Matrix())
                using (var shadowPen = new Pen(ShadowColor, 7f) { LineJoin = LineJoin.Round })
                {
                    shadowShift.Translate(2f, 2.5f);
                    shadowPath.Transform(shadowShift);
                    g.DrawPath(shadowPen, shadowPath);
                }

                using (var outlinePen = new Pen(DarkOutline, 5.5f) { LineJoin = LineJoin.Round })
                    g.DrawPath(outlinePen, path);

                using (var fillBrush = new SolidBrush(LabelWhite))
                    g.FillPath(fillBrush, path);
            }
        }

        private static GraphicsPath BuildRoundedRect(float x, float y, float w, float h, float r)
        {
            float d = r * 2f;
            var path = new GraphicsPath();
            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + w - d, y, d, d, 270f, 90f);
            path.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
            path.AddArc(x, y + h - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        private static void FillCircle(Graphics g, Color color, float cx, float cy, float radius)
        {
            using (var brush = new SolidBrush(color))
                g.FillEllipse(brush, cx - radius, cy - radius, radius * 2f, radius * 2f);
        }
    }
}
