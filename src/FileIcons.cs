using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace FileFinder231
{
    /// <summary>Small flat file-type icons (16px) drawn with GDI+, plus the colors used for type badges.</summary>
    internal static class FileIcons
    {
        // category -> (badge background, strong color)
        public static readonly Dictionary<string, Color[]> Colors = new Dictionary<string, Color[]>
        {
            { "PowerPoint", new[] { Color.FromArgb(255, 237, 213), Color.FromArgb(234, 88, 12) } },
            { "Excel",      new[] { Color.FromArgb(220, 252, 231), Color.FromArgb(22, 128, 61) } },
            { "CSV",        new[] { Color.FromArgb(236, 252, 203), Color.FromArgb(77, 124, 15) } },
            { "Word",       new[] { Color.FromArgb(219, 234, 254), Color.FromArgb(37, 99, 235) } },
            { "한글",       new[] { Color.FromArgb(207, 250, 254), Color.FromArgb(14, 116, 144) } },
            { "PDF",        new[] { Color.FromArgb(254, 226, 226), Color.FromArgb(220, 38, 38) } },
            { "텍스트",     new[] { Color.FromArgb(241, 245, 249), Color.FromArgb(71, 85, 105) } },
            { "메일",       new[] { Color.FromArgb(254, 243, 199), Color.FromArgb(180, 83, 9) } },
            { "이미지",     new[] { Color.FromArgb(252, 231, 243), Color.FromArgb(219, 39, 119) } },
            { "압축",       new[] { Color.FromArgb(245, 235, 220), Color.FromArgb(146, 64, 14) } },
            { "실행 파일",  new[] { Color.FromArgb(226, 232, 240), Color.FromArgb(51, 65, 85) } },
            { "바로가기",   new[] { Color.FromArgb(241, 245, 249), Color.FromArgb(100, 116, 139) } },
            { "동영상",     new[] { Color.FromArgb(237, 233, 254), Color.FromArgb(124, 58, 237) } },
            { "음악",       new[] { Color.FromArgb(250, 232, 255), Color.FromArgb(192, 38, 211) } },
            { "CAD",        new[] { Color.FromArgb(224, 231, 255), Color.FromArgb(67, 56, 202) } },
            { "웹 문서",    new[] { Color.FromArgb(224, 242, 254), Color.FromArgb(2, 132, 199) } },
            { "설정/데이터", new[] { Color.FromArgb(236, 242, 230), Color.FromArgb(77, 99, 52) } },
        };
        public static readonly Color[] Other = { Color.FromArgb(241, 245, 249), Color.FromArgb(100, 116, 139) };

        public static Color[] ColorsFor(string category)
        {
            Color[] c;
            return category != null && Colors.TryGetValue(category, out c) ? c : Other;
        }

        private static readonly Font LetterFont = new Font("Segoe UI", 7.5f, FontStyle.Bold, GraphicsUnit.Point);

        /// <summary>Draws a 16x16 icon for a file category into r (r should be 16x16).</summary>
        public static void DrawFile(Graphics g, Rectangle r, string category)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var c = ColorsFor(category)[1];
            switch (category)
            {
                case "Word": Letter(g, r, c, "W"); break;
                case "Excel": Letter(g, r, c, "X"); break;
                case "PowerPoint": Letter(g, r, c, "P"); break;
                case "한글": Letter(g, r, c, "H"); break;
                case "CSV": Letter(g, r, c, "C"); break;
                case "CAD": Letter(g, r, c, "D"); break;
                case "PDF": Pdf(g, r, c); break;
                case "동영상": Play(g, r, c); break;
                case "음악": Music(g, r, c); break;
                case "이미지": Picture(g, r, c); break;
                case "압축": Zip(g, r, c); break;
                case "메일": Mail(g, r, c); break;
                case "실행 파일": App(g, r, c); break;
                case "웹 문서": Globe(g, r, c); break;
                default: Page(g, r, category == "텍스트" ? c : Color.FromArgb(148, 163, 184), true); break;
            }
            g.SmoothingMode = old;
        }

        private static void Square(Graphics g, Rectangle r, Color c)
        {
            var rr = new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
            using (var p = Theme.Rounded(rr, 3))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        private static void Letter(Graphics g, Rectangle r, Color c, string s)
        {
            Square(g, r, c);
            var oldHint = g.TextRenderingHint;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(s, LetterFont, Brushes.White, new RectangleF(r.X, r.Y + 0.5f, r.Width, r.Height), sf);
            g.TextRenderingHint = oldHint;
        }

        private static GraphicsPath PagePath(Rectangle r, int fold)
        {
            var p = new GraphicsPath();
            int x = r.X + 2, y = r.Y + 1, w = r.Width - 4, h = r.Height - 2;
            p.AddLine(x, y, x + w - fold, y);
            p.AddLine(x + w - fold, y, x + w, y + fold);
            p.AddLine(x + w, y + fold, x + w, y + h);
            p.AddLine(x + w, y + h, x, y + h);
            p.CloseFigure();
            return p;
        }

        private static void Page(Graphics g, Rectangle r, Color c, bool lines)
        {
            using (var p = PagePath(r, 4))
            {
                using (var b = new SolidBrush(Color.White)) g.FillPath(b, p);
                using (var pen = new Pen(c, 1.2f)) g.DrawPath(pen, p);
            }
            if (lines)
                using (var pen = new Pen(c, 1f))
                {
                    g.DrawLine(pen, r.X + 5, r.Y + 7, r.X + 11, r.Y + 7);
                    g.DrawLine(pen, r.X + 5, r.Y + 9.5f, r.X + 11, r.Y + 9.5f);
                    g.DrawLine(pen, r.X + 5, r.Y + 12, r.X + 9, r.Y + 12);
                }
        }

        private static void Pdf(Graphics g, Rectangle r, Color c)
        {
            using (var p = PagePath(r, 4))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
            // folded corner
            using (var b = new SolidBrush(Color.FromArgb(120, 255, 255, 255)))
                g.FillPolygon(b, new[] { new PointF(r.Right - 6, r.Y + 1), new PointF(r.Right - 2, r.Y + 5), new PointF(r.Right - 6, r.Y + 5) });
            // acrobat-like loop
            using (var pen = new Pen(Color.White, 1.3f))
            {
                g.DrawBezier(pen, r.X + 4.5f, r.Y + 12.5f, r.X + 7, r.Y + 6, r.X + 8, r.Y + 4.5f, r.X + 8.5f, r.Y + 7);
                g.DrawBezier(pen, r.X + 8.5f, r.Y + 7, r.X + 9, r.Y + 9.5f, r.X + 11.5f, r.Y + 11.5f, r.X + 12, r.Y + 11);
                g.DrawLine(pen, r.X + 4.5f, r.Y + 12.5f, r.X + 12, r.Y + 11);
            }
        }

        private static void Play(Graphics g, Rectangle r, Color c)
        {
            Square(g, r, c);
            using (var b = new SolidBrush(Color.White))
                g.FillPolygon(b, new[] { new PointF(r.X + 6, r.Y + 4.5f), new PointF(r.X + 12, r.Y + 8), new PointF(r.X + 6, r.Y + 11.5f) });
        }

        private static void Music(Graphics g, Rectangle r, Color c)
        {
            Square(g, r, c);
            using (var b = new SolidBrush(Color.White))
            using (var pen = new Pen(Color.White, 1.4f))
            {
                g.FillEllipse(b, r.X + 4, r.Y + 9.5f, 4, 3);
                g.DrawLine(pen, r.X + 7.6f, r.Y + 11, r.X + 7.6f, r.Y + 4);
                g.DrawLine(pen, r.X + 7.6f, r.Y + 4, r.X + 11.5f, r.Y + 5.5f);
            }
        }

        private static void Picture(Graphics g, Rectangle r, Color c)
        {
            Square(g, r, c);
            using (var b = new SolidBrush(Color.White))
            {
                g.FillEllipse(b, r.X + 9.5f, r.Y + 4, 3, 3);
                g.FillPolygon(b, new[] { new PointF(r.X + 3.5f, r.Y + 12.5f), new PointF(r.X + 7, r.Y + 7), new PointF(r.X + 9.5f, r.Y + 10.5f),
                                         new PointF(r.X + 10.5f, r.Y + 9.5f), new PointF(r.X + 12.5f, r.Y + 12.5f) });
            }
        }

        private static void Zip(Graphics g, Rectangle r, Color c)
        {
            Square(g, r, c);
            using (var b = new SolidBrush(Color.White))
                for (int i = 0; i < 4; i++)
                    g.FillRectangle(b, r.X + (i % 2 == 0 ? 7 : 8), r.Y + 3 + i * 2, 2, 1.4f);
            using (var pen = new Pen(Color.White, 1.2f)) g.DrawRectangle(pen, r.X + 6.5f, r.Y + 11, 3, 2.5f);
        }

        private static void Mail(Graphics g, Rectangle r, Color c)
        {
            Square(g, r, c);
            using (var pen = new Pen(Color.White, 1.2f))
            {
                g.DrawRectangle(pen, r.X + 4, r.Y + 5, 8, 6);
                g.DrawLines(pen, new[] { new PointF(r.X + 4, r.Y + 5), new PointF(r.X + 8, r.Y + 8.5f), new PointF(r.X + 12, r.Y + 5) });
            }
        }

        private static void App(Graphics g, Rectangle r, Color c)
        {
            Square(g, r, c);
            using (var b = new SolidBrush(Color.White))
            {
                g.FillRectangle(b, r.X + 4, r.Y + 4, 3.5f, 3.5f); g.FillRectangle(b, r.X + 8.5f, r.Y + 4, 3.5f, 3.5f);
                g.FillRectangle(b, r.X + 4, r.Y + 8.5f, 3.5f, 3.5f); g.FillRectangle(b, r.X + 8.5f, r.Y + 8.5f, 3.5f, 3.5f);
            }
        }

        private static void Globe(Graphics g, Rectangle r, Color c)
        {
            Square(g, r, c);
            using (var pen = new Pen(Color.White, 1.1f))
            {
                g.DrawEllipse(pen, r.X + 3.5f, r.Y + 3.5f, 9, 9);
                g.DrawEllipse(pen, r.X + 6, r.Y + 3.5f, 4, 9);
                g.DrawLine(pen, r.X + 3.5f, r.Y + 8, r.X + 12.5f, r.Y + 8);
            }
        }

        /// <summary>Yellow folder (16x16).</summary>
        public static void DrawFolder(Graphics g, Rectangle r)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var back = Color.FromArgb(234, 170, 8);
            var front = Color.FromArgb(251, 191, 36);
            using (var p = Theme.Rounded(new Rectangle(r.X + 1, r.Y + 2, 7, 4), 1))
            using (var b = new SolidBrush(back)) g.FillPath(b, p);
            using (var p = Theme.Rounded(new Rectangle(r.X + 1, r.Y + 4, 14, 10), 2))
            using (var b = new SolidBrush(back)) g.FillPath(b, p);
            using (var p = Theme.Rounded(new Rectangle(r.X + 1, r.Y + 6, 14, 8), 2))
            using (var b = new SolidBrush(front)) g.FillPath(b, p);
            g.SmoothingMode = old;
        }

        /// <summary>Outline icons for the table captions (20x20).</summary>
        public static void DrawCaptionDoc(Graphics g, Rectangle r, Color c)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(c, 1.6f))
            {
                var p = new GraphicsPath();
                float x = r.X + 3.5f, y = r.Y + 1.5f, w = 13, h = 17;
                p.AddLine(x, y, x + w - 5, y);
                p.AddLine(x + w - 5, y, x + w, y + 5);
                p.AddLine(x + w, y + 5, x + w, y + h);
                p.AddLine(x + w, y + h, x, y + h);
                p.CloseFigure();
                g.DrawPath(pen, p);
                g.DrawLines(pen, new[] { new PointF(x + w - 5, y), new PointF(x + w - 5, y + 5), new PointF(x + w, y + 5) });
            }
            g.SmoothingMode = old;
        }

        public static void DrawCaptionFolder(Graphics g, Rectangle r, Color c)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(c, 1.6f))
            {
                var p = new GraphicsPath();
                float x = r.X + 1.5f, y = r.Y + 3.5f;
                p.AddLine(x, y + 2, x, y + 13);
                p.AddLine(x, y + 13, x + 17, y + 13);
                p.AddLine(x + 17, y + 13, x + 17, y + 4);
                p.AddLine(x + 17, y + 4, x + 8, y + 4);
                p.AddLine(x + 8, y + 4, x + 6, y + 1);
                p.AddLine(x + 6, y + 1, x + 1, y + 1);
                p.CloseFigure();
                g.DrawPath(pen, p);
                g.DrawLine(pen, x, y + 6.5f, x + 17, y + 6.5f);
            }
            g.SmoothingMode = old;
        }
    }
}
