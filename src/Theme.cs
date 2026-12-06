using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace FileFinder231
{
    /// <summary>Colors, fonts and small drawing helpers shared by all windows.</summary>
    internal static class Theme
    {
        // neutrals
        public static readonly Color Window = Color.White;
        public static readonly Color Surface = Color.FromArgb(246, 247, 249);   // toolbar / background
        public static readonly Color Border = Color.FromArgb(222, 226, 232);
        public static readonly Color BorderLight = Color.FromArgb(238, 240, 243);
        public static readonly Color Text = Color.FromArgb(31, 41, 55);
        public static readonly Color TextMuted = Color.FromArgb(107, 114, 128);
        public static readonly Color RowAlt = Color.FromArgb(250, 251, 252);
        public static readonly Color Selection = Color.FromArgb(221, 234, 252);
        public static readonly Color SelectionText = Color.FromArgb(17, 24, 39);

        // accents
        public static readonly Color Accent = Color.FromArgb(37, 99, 235);       // primary blue
        public static readonly Color AccentHover = Color.FromArgb(29, 78, 216);
        public static readonly Color DocAccent = Color.FromArgb(217, 154, 0);     // documents (amber)
        public static readonly Color DocHeader = Color.FromArgb(254, 246, 214);
        public static readonly Color DocCaption = Color.FromArgb(253, 233, 160);
        public static readonly Color FolderAccent = Color.FromArgb(37, 99, 235);  // folders (blue)
        public static readonly Color FolderHeader = Color.FromArgb(230, 243, 254);
        public static readonly Color FolderCaption = Color.FromArgb(198, 228, 252);
        public static readonly Color Ok = Color.FromArgb(22, 163, 74);
        public static readonly Color Warn = Color.FromArgb(217, 119, 6);
        public static readonly Color Bad = Color.FromArgb(220, 38, 38);
        public static readonly Color Notice = Color.FromArgb(255, 247, 230);

        public const string FontName = "맑은 고딕";
        public static readonly Font Normal = new Font(FontName, 9f);
        public static readonly Font Bold = new Font(FontName, 9f, FontStyle.Bold);
        public static readonly Font Small = new Font(FontName, 8.25f);
        public static readonly Font SmallBold = new Font(FontName, 8.25f, FontStyle.Bold);
        public static readonly Font Search = new Font(FontName, 11f);

        public static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        /// <summary>Flat button in the app style. primary = filled accent.</summary>
        public static Button MakeButton(string text, bool primary)
        {
            var b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                Font = primary ? Bold : Normal,
                BackColor = primary ? Accent : Window,
                ForeColor = primary ? Color.White : Text,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = primary ? Accent : Border;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Surface;
            b.FlatAppearance.MouseDownBackColor = primary ? AccentHover : BorderLight;
            return b;
        }

        public static void StyleDialog(Form f)
        {
            f.BackColor = Window;
            f.Font = Normal;
            f.ForeColor = Text;
        }
    }

    /// <summary>Light menu / toolbar look.</summary>
    internal sealed class LightColors : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin { get { return Theme.Window; } }
        public override Color MenuStripGradientEnd { get { return Theme.Window; } }
        public override Color ToolStripDropDownBackground { get { return Theme.Window; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Window; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Window; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Window; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Color.FromArgb(191, 213, 248); } }
        public override Color MenuItemSelected { get { return Color.FromArgb(235, 242, 254); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(235, 242, 254); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(235, 242, 254); } }
        public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(224, 234, 252); } }
        public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(224, 234, 252); } }
        public override Color SeparatorDark { get { return Theme.BorderLight; } }
        public override Color SeparatorLight { get { return Theme.Window; } }
        public override Color CheckBackground { get { return Color.FromArgb(224, 234, 252); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(205, 222, 250); } }
        public override Color StatusStripGradientBegin { get { return Theme.Surface; } }
        public override Color StatusStripGradientEnd { get { return Theme.Surface; } }
        public override Color ToolStripBorder { get { return Color.Transparent; } }
        public override Color ToolStripGradientBegin { get { return Color.Transparent; } }
        public override Color ToolStripGradientMiddle { get { return Color.Transparent; } }
        public override Color ToolStripGradientEnd { get { return Color.Transparent; } }
        public override Color ButtonSelectedHighlight { get { return Color.FromArgb(235, 242, 254); } }
        public override Color ButtonSelectedGradientBegin { get { return Color.FromArgb(235, 242, 254); } }
        public override Color ButtonSelectedGradientEnd { get { return Color.FromArgb(235, 242, 254); } }
        public override Color ButtonPressedGradientBegin { get { return Color.FromArgb(224, 234, 252); } }
        public override Color ButtonPressedGradientEnd { get { return Color.FromArgb(224, 234, 252); } }
        public override Color ButtonSelectedBorder { get { return Color.FromArgb(191, 213, 248); } }
    }

    internal sealed class LightRenderer : ToolStripProfessionalRenderer
    {
        public LightRenderer() : base(new LightColors()) { RoundedEdges = false; }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e);
        }
    }

    /// <summary>Search box with a magnifier and a rounded border that turns blue on focus.</summary>
    internal sealed class SearchField : Panel
    {
        public readonly TextBox Box = new TextBox();
        private bool focused;

        public SearchField()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Surface;
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Theme.Search;
            Box.BackColor = Theme.Window;
            Box.ForeColor = Theme.Text;
            Box.GotFocus += (s, e) => { focused = true; Invalidate(); };
            Box.LostFocus += (s, e) => { focused = false; Invalidate(); };
            Controls.Add(Box);
            Height = 34;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int h = Box.PreferredHeight;
            Box.SetBounds(34, Math.Max(2, (Height - h) / 2), Math.Max(10, Width - 44), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Surface);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Rounded(r, 6))
            {
                using (var b = new SolidBrush(Theme.Window)) g.FillPath(b, path);
                using (var p = new Pen(focused ? Theme.Accent : Theme.Border, focused ? 1.6f : 1f)) g.DrawPath(p, path);
            }
            // magnifier
            using (var p = new Pen(focused ? Theme.Accent : Theme.TextMuted, 1.8f))
            {
                int cy = Height / 2;
                g.DrawEllipse(p, 11, cy - 7, 11, 11);
                g.DrawLine(p, 20, cy + 2, 25, cy + 7);
            }
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); Box.Focus(); }
    }
}
