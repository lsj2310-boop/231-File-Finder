using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace FileFinder231
{
    /// <summary>One result table (documents = amber, folders = blue). Works independently: own sort, scroll, selection.</summary>
    internal sealed class ResultPanel : UserControl
    {
        public const int TYPE_TEXT = 0, TYPE_CELL = 1, TYPE_BADGE = 2;

        private readonly DataGridView grid = new DataGridView();
        private readonly ToolStrip bar = new ToolStrip();
        private readonly ToolStripLabel title = new ToolStripLabel();
        private readonly ToolStripLabel count = new ToolStripLabel();
        private readonly ToolStripDropDownButton sortBtn = new ToolStripDropDownButton();
        private readonly ContextMenuStrip headerMenu = new ContextMenuStrip();
        private readonly ContextMenuStrip rowMenu = new ContextMenuStrip();
        private readonly string kind;
        private readonly bool isFolder;
        private readonly Color accent, headerBg;
        private long[] raw = new long[0];
        private long[] items = new long[0];
        private PathCache paths;
        private SortMode sort;
        private int sortSeq;
        private Dictionary<long, string> snippets;
        private readonly int[] roles;   // per column: 0 name, 1 location, 2 date, 3 type
        private int total = -1;
        private int typeMode;
        private readonly Color cardBorder;
        private const int Radius = 9;
        private readonly Panel bottomStrip = new Panel();

        public event Action SortChanged;
        public event Action<string> Message;

        public SortMode Sort { get { return sort; } }
        public int ItemCount { get { return items.Length; } }
        /// <summary>True when the engine returned only part of all matches (server-side limit).</summary>
        public bool Truncated { get { return total > raw.Length; } }
        public int TypeMode { get { return typeMode; } set { typeMode = value; grid.Invalidate(); } }

        public ResultPanel(string kind, string[] headers, int[] roles, float[] weights, Color accent, Color headerBg, Color captionBg,
                           bool isFolder, SortMode initialSort)
        {
            this.kind = kind;
            this.isFolder = isFolder;
            this.roles = roles;
            this.accent = accent;
            this.headerBg = headerBg;
            sort = initialSort;
            if (SortModes.Column(sort) == 3 && !roles.Contains(3)) sort = SortMode.DateDesc;
            Dock = DockStyle.Fill;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.Window;
            Padding = new Padding(1, 0, 1, 0);
            cardBorder = Theme.Blend(accent, Color.White, 0.62);

            // caption bar
            bar.GripStyle = ToolStripGripStyle.Hidden;
            bar.Renderer = new CaptionRenderer(this, isFolder);
            bar.BackColor = captionBg;
            bar.Padding = new Padding(40, 4, 10, 4);
            bar.AutoSize = false;
            bar.Height = 42;
            bar.Dock = DockStyle.Top;
            title.Font = new Font(Theme.FontName, 11.5f, FontStyle.Bold);
            title.ForeColor = Theme.Text;
            count.Font = Theme.Normal;
            count.ForeColor = Theme.TextMuted;
            sortBtn.Alignment = ToolStripItemAlignment.Right;
            sortBtn.DisplayStyle = ToolStripItemDisplayStyle.Text;
            sortBtn.ForeColor = Theme.Blend(accent, Color.Black, 0.35);
            sortBtn.Font = Theme.Normal;
            sortBtn.ToolTipText = "정렬 방식 선택 (선택한 방식은 저장됩니다)";
            BuildSortMenu(sortBtn.DropDown as ToolStripDropDownMenu);
            sortBtn.DropDown.Renderer = new LightRenderer();
            bar.Items.Add(title);
            bar.Items.Add(count);
            bar.Items.Add(sortBtn);

            // grid
            typeof(DataGridView).InvokeMember("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.SetProperty,
                null, grid, new object[] { true });
            grid.Dock = DockStyle.Fill;
            grid.VirtualMode = true;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AllowUserToOrderColumns = false;
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = true;
            grid.BackgroundColor = Theme.Window;
            grid.BorderStyle = BorderStyle.None;
            grid.GridColor = Theme.BorderLight;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = 32;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.ScrollBars = ScrollBars.Vertical;
            grid.StandardTab = true;
            grid.ShowCellToolTips = true;
            var hs = grid.ColumnHeadersDefaultCellStyle;
            hs.BackColor = headerBg;
            hs.ForeColor = Theme.Text;
            hs.SelectionBackColor = headerBg;
            hs.SelectionForeColor = Theme.Text;
            hs.Font = Theme.Bold;
            var cs = grid.DefaultCellStyle;
            cs.Font = Theme.Small;
            cs.ForeColor = Theme.Text;
            cs.BackColor = Theme.Window;
            cs.SelectionBackColor = Theme.Selection;
            cs.SelectionForeColor = Theme.SelectionText;
            cs.WrapMode = DataGridViewTriState.False;
            cs.Padding = new Padding(4, 0, 2, 0);
            grid.AlternatingRowsDefaultCellStyle.BackColor = Theme.RowAlt;
            var cellFont = cs.Font;
            grid.RowTemplate.Height = Math.Max(22, cellFont.Height + (Type.GetType("Mono.Runtime") != null ? 9 : 8));
            int dateMin = Math.Max(TextRenderer.MeasureText("2026-12-31", cellFont).Width + 18, TextRenderer.MeasureText("수정날짜", hs.Font).Width + 34);
            int typeMin = Math.Max(TextRenderer.MeasureText("XLSX", Theme.SmallBold).Width + 34,
                                   TextRenderer.MeasureText("문서 종류", hs.Font).Width + 40);
            dateMin = Math.Max(dateMin, TextRenderer.MeasureText("수정 날짜", hs.Font).Width + 40);

            for (int i = 0; i < headers.Length; i++)
            {
                var c = new DataGridViewTextBoxColumn
                {
                    HeaderText = headers[i],
                    SortMode = DataGridViewColumnSortMode.Programmatic,
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                    FillWeight = weights[i],
                    MinimumWidth = roles[i] == 2 ? dateMin : roles[i] == 3 ? typeMin : 60
                };
                if (roles[i] == 2 || roles[i] == 3) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                if (roles[i] == 1 || roles[i] == 2) c.DefaultCellStyle.ForeColor = Theme.TextMuted;
                grid.Columns.Add(c);
            }

            grid.CellValueNeeded += Grid_CellValueNeeded;
            grid.CellFormatting += Grid_CellFormatting;
            grid.CellPainting += Grid_CellPainting;
            grid.CellToolTipTextNeeded += (s, e) =>
            {
                if (snippets == null || e.RowIndex < 0 || e.RowIndex >= items.Length) return;
                string sn;
                if (snippets.TryGetValue(items[e.RowIndex], out sn)) e.ToolTipText = "내용: " + sn;
            };
            grid.ColumnHeaderMouseClick += Grid_ColumnHeaderMouseClick;
            grid.CellDoubleClick += Grid_CellDoubleClick;
            grid.KeyDown += Grid_KeyDown;
            grid.CellMouseDown += Grid_CellMouseDown;

            rowMenu.Renderer = new LightRenderer();
            rowMenu.Items.Add(isFolder ? "폴더 열기" : "열기", null, (s, e) => OpenSelected(0));
            rowMenu.Items.Add(isFolder ? "상위 폴더 열기 (위치)" : "문서 위치 열기", null, (s, e) => OpenSelected(1));
            rowMenu.Items.Add(new ToolStripSeparator());
            rowMenu.Items.Add("전체 경로 복사", null, (s, e) => CopySelected(true));
            rowMenu.Items.Add("이름 복사", null, (s, e) => CopySelected(false));

            headerMenu.Renderer = new LightRenderer();
            BuildSortMenu(headerMenu);

            bottomStrip.Dock = DockStyle.Bottom;
            bottomStrip.Height = Radius;
            bottomStrip.BackColor = Theme.Window;
            Controls.Add(grid);
            Controls.Add(bottomStrip);
            Controls.Add(bar);
            UpdateCaption();
            UpdateGlyphs();
        }

        /// <summary>Rounded card outline (sides; the caption and bottom strip draw the rounded ends).</summary>
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var bg = Parent != null ? Parent.BackColor : Theme.Surface;
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Rounded(r, Radius))
            {
                using (var b = new SolidBrush(Theme.Window)) g.FillPath(b, path);
                using (var p = new Pen(cardBorder)) g.DrawPath(p, path);
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            bottomStrip.Invalidate();
            Invalidate();
        }

        protected override void OnCreateControl()
        {
            base.OnCreateControl();
            bottomStrip.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var bg = Parent != null ? Parent.BackColor : Theme.Surface;
                g.Clear(bg);
                var r = new Rectangle(-1, -Radius * 2, bottomStrip.Width + 1, Radius * 3 - 1);
                using (var path = Theme.Rounded(r, Radius))
                {
                    using (var b = new SolidBrush(Theme.Window)) g.FillPath(b, path);
                    using (var p = new Pen(cardBorder)) g.DrawPath(p, path);
                }
            };
        }

        internal Color CardBorder { get { return cardBorder; } }

        /// <summary>Caption: colored, rounded top, with a document / folder outline icon.</summary>
        private sealed class CaptionRenderer : ToolStripProfessionalRenderer
        {
            private readonly ResultPanel owner;
            private readonly bool folder;
            public CaptionRenderer(ResultPanel owner, bool folder) : base(new LightColors()) { this.owner = owner; this.folder = folder; RoundedEdges = false; }
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                var g = e.Graphics;
                var ts = e.ToolStrip;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var bg = owner.Parent != null ? owner.Parent.BackColor : Theme.Surface;
                using (var b = new SolidBrush(bg)) g.FillRectangle(b, 0, 0, ts.Width, ts.Height);
                var r = new Rectangle(-1, 0, ts.Width + 1, ts.Height + Radius * 2);
                using (var path = Theme.Rounded(r, Radius))
                {
                    using (var b = new SolidBrush(ts.BackColor)) g.FillPath(b, path);
                    using (var p = new Pen(owner.CardBorder)) g.DrawPath(p, path);
                }
                using (var p = new Pen(owner.CardBorder)) g.DrawLine(p, 0, ts.Height - 1, ts.Width, ts.Height - 1);
                var ir = new Rectangle(13, (ts.Height - 20) / 2, 20, 20);
                var ic = Color.FromArgb(55, 65, 81);
                if (folder) FileIcons.DrawCaptionFolder(g, ir, ic); else FileIcons.DrawCaptionDoc(g, ir, ic);
            }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        }

        private void BuildSortMenu(ToolStripDropDownMenu menu)
        {
            menu.Items.Clear();
            var modes = new List<SortMode> { SortMode.NameAsc, SortMode.NameDesc };
            if (roles.Contains(3)) { modes.Add(SortMode.TypeAsc); modes.Add(SortMode.TypeDesc); }
            modes.AddRange(new[] { SortMode.PathAsc, SortMode.PathDesc, SortMode.DateDesc, SortMode.DateAsc });
            for (int i = 0; i < modes.Count; i++)
            {
                if (i > 0 && i % 2 == 0) menu.Items.Add(new ToolStripSeparator());
                var m = modes[i];
                var it = new ToolStripMenuItem(SortModes.Label(m).Replace("위치", isFolder ? "폴더위치" : "문서위치")) { Tag = m };
                it.Click += (s, e) => SetSort(m, true);
                menu.Items.Add(it);
            }
            menu.Opening += (s, e) =>
            {
                foreach (var o in menu.Items.OfType<ToolStripMenuItem>()) o.Checked = (SortMode)o.Tag == sort;
            };
        }

        public void SetSort(SortMode m, bool user)
        {
            sort = m;
            UpdateGlyphs();
            UpdateCaption();
            Resort();
            if (user && SortChanged != null) SortChanged();
        }

        private void UpdateGlyphs()
        {
            int role = SortModes.Column(sort);
            for (int i = 0; i < grid.Columns.Count; i++)
                grid.Columns[i].HeaderCell.SortGlyphDirection = roles[i] == role
                    ? (SortModes.Ascending(sort) ? SortOrder.Ascending : SortOrder.Descending)
                    : SortOrder.None;
            grid.Invalidate();
        }

        private void UpdateCaption()
        {
            title.Text = kind;
            if (total > items.Length && items.Length > 0)
                count.Text = items.Length.ToString("N0") + " / " + total.ToString("N0") + "개";
            else
                count.Text = items.Length.ToString("N0") + "개";
            sortBtn.Text = "정렬: " + SortModes.Short(sort);
        }

        /// <summary>Total number of matches reported by the engine (may exceed the items shown).</summary>
        public void SetTotal(int t) { total = t; UpdateCaption(); }

        private void Grid_ColumnHeaderMouseClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                headerMenu.Show(grid, grid.PointToClient(Cursor.Position));
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            SortMode next;
            switch (roles[e.ColumnIndex])
            {
                case 0: next = sort == SortMode.NameAsc ? SortMode.NameDesc : SortMode.NameAsc; break;
                case 1: next = sort == SortMode.PathAsc ? SortMode.PathDesc : SortMode.PathAsc; break;
                case 3: next = sort == SortMode.TypeAsc ? SortMode.TypeDesc : SortMode.TypeAsc; break;
                default: next = sort == SortMode.DateDesc ? SortMode.DateAsc : SortMode.DateDesc; break;
            }
            SetSort(next, true);
        }

        // ------------------------------------------------------------------ painting

        private Color[] RowTypeColors(int row)
        {
            if (paths == null || row < 0 || row >= items.Length) return FileIcons.Other;
            return FileIcons.ColorsFor(DocTypes.Category(paths.Name(items[row])));
        }

        private void Grid_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex < 0 || e.RowIndex < 0 || roles[e.ColumnIndex] != 3) return;
            var c = RowTypeColors(e.RowIndex);
            if (typeMode == TYPE_CELL)
            {
                e.CellStyle.BackColor = c[0];
                e.CellStyle.ForeColor = c[1];
                e.CellStyle.SelectionBackColor = Theme.Blend(c[0], c[1], 0.18);
                e.CellStyle.SelectionForeColor = c[1];
                e.CellStyle.Font = Theme.SmallBold;
            }
            else if (typeMode == TYPE_TEXT)
            {
                e.CellStyle.ForeColor = c[1];
                e.CellStyle.SelectionForeColor = c[1];
                e.CellStyle.Font = Theme.SmallBold;
            }
        }

        private static void DrawSortMark(Graphics g, int x, int cy, SortOrder dir, Color accent)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (dir == SortOrder.None)
            {
                using (var p = new Pen(Theme.TextMuted, 1.3f))
                {
                    g.DrawLines(p, new[] { new PointF(x, cy - 2), new PointF(x + 3, cy - 5), new PointF(x + 6, cy - 2) });
                    g.DrawLines(p, new[] { new PointF(x, cy + 2), new PointF(x + 3, cy + 5), new PointF(x + 6, cy + 2) });
                }
            }
            else
            {
                var pts = dir == SortOrder.Ascending
                    ? new[] { new PointF(x - 1, cy + 3), new PointF(x + 7, cy + 3), new PointF(x + 3, cy - 3) }
                    : new[] { new PointF(x - 1, cy - 3), new PointF(x + 7, cy - 3), new PointF(x + 3, cy + 3) };
                using (var b = new SolidBrush(accent)) g.FillPolygon(b, pts);
            }
            g.SmoothingMode = old;
        }

        private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            var g = e.Graphics;
            if (e.RowIndex == -1 && e.ColumnIndex >= 0)
            {
                var r = e.CellBounds;
                using (var b = new SolidBrush(headerBg)) g.FillRectangle(b, r);
                using (var p = new Pen(cardBorder)) g.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1);
                if (e.ColumnIndex < grid.Columns.Count - 1)
                    using (var p = new Pen(Theme.Blend(headerBg, Theme.TextMuted, 0.22))) g.DrawLine(p, r.Right - 1, r.Y + 9, r.Right - 1, r.Bottom - 10);
                bool center = roles[e.ColumnIndex] == 2 || roles[e.ColumnIndex] == 3;
                string text = grid.Columns[e.ColumnIndex].HeaderText;
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.Left;
                int tw = Math.Min(TextRenderer.MeasureText(text, Theme.Bold, Size.Empty, flags).Width, Math.Max(10, r.Width - 34));
                int groupW = tw + 6 + 8;
                int x0 = center ? r.X + Math.Max(8, (r.Width - groupW) / 2) : r.X + 12;
                TextRenderer.DrawText(g, text, Theme.Bold, new Rectangle(x0, r.Y, tw, r.Height - 1), Theme.Text, flags);
                DrawSortMark(g, x0 + tw + 6, r.Y + (r.Height - 1) / 2, grid.Columns[e.ColumnIndex].HeaderCell.SortGlyphDirection, accent);
                e.Handled = true;
                return;
            }
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && roles[e.ColumnIndex] == 0)
            {
                // name cell with a file-type / folder icon on the left
                bool sel = (e.State & DataGridViewElementStates.Selected) != 0;
                e.PaintBackground(e.CellBounds, sel);
                var r = e.CellBounds;
                var ir = new Rectangle(r.X + 8, r.Y + (r.Height - 16) / 2, 16, 16);
                if (isFolder) FileIcons.DrawFolder(g, ir);
                else FileIcons.DrawFile(g, ir, DocTypes.Category(e.FormattedValue as string));
                var tr = new Rectangle(r.X + 30, r.Y, r.Width - 34, r.Height - 1);
                TextRenderer.DrawText(g, e.FormattedValue as string, e.CellStyle.Font, tr, sel ? Theme.SelectionText : Theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.Left);
                using (var p = new Pen(grid.GridColor)) g.DrawLine(p, r.Left, r.Bottom - 1, r.Right, r.Bottom - 1);
                e.Handled = true;
                return;
            }
            if (typeMode == TYPE_BADGE && e.RowIndex >= 0 && e.ColumnIndex >= 0 && roles[e.ColumnIndex] == 3)
            {
                bool sel = (e.State & DataGridViewElementStates.Selected) != 0;
                e.PaintBackground(e.CellBounds, sel);
                var label = e.FormattedValue as string;
                if (!string.IsNullOrEmpty(label))
                {
                    var c = RowTypeColors(e.RowIndex);
                    var sz = TextRenderer.MeasureText(label, Theme.SmallBold);
                    int w = Math.Min(e.CellBounds.Width - 10, Math.Max(sz.Width + 16, 52)), h = Math.Min(e.CellBounds.Height - 5, sz.Height + 3);
                    var br = new Rectangle(e.CellBounds.X + (e.CellBounds.Width - w) / 2, e.CellBounds.Y + (e.CellBounds.Height - h) / 2, w, h);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var path = Theme.Rounded(br, Math.Max(2, h / 2)))
                    using (var b = new SolidBrush(c[0])) g.FillPath(b, path);
                    g.SmoothingMode = SmoothingMode.Default;
                    TextRenderer.DrawText(g, label, Theme.SmallBold, br, c[1],
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
                // keep the horizontal grid line
                using (var p = new Pen(grid.GridColor)) g.DrawLine(p, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);
                e.Handled = true;
            }
        }

        // ------------------------------------------------------------------ data

        /// <summary>Sets new results (unsorted); sorting runs in the background.</summary>
        /// <summary>Content snippets shown as tooltips (advanced search); null for normal search.</summary>
        public Dictionary<long, string> Snippets { set { snippets = value; } }

        public void SetResults(long[] newItems, PathCache pc, bool keepView, int totalCount = -1)
        {
            total = totalCount;
            raw = newItems ?? new long[0];
            paths = pc;
            Resort(keepView);
        }

        private void Resort(bool keepView = false)
        {
            int seq = ++sortSeq;
            var src = raw; var pc = paths; var mode = sort;
            if (pc == null) { Apply(new long[0], null, false); return; }
            if (src.Length < 20000)
            {
                Apply(SearchEngine.Sort(src, mode, pc, () => false), pc, keepView);
                return;
            }
            if (Message != null) Message(kind + " 정렬 중...");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                long[] sorted = null;
                try { sorted = SearchEngine.Sort(src, mode, pc, () => seq != sortSeq); } catch { }
                if (sorted == null || seq != sortSeq) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (seq != sortSeq) return;
                        Apply(sorted, pc, keepView);
                        if (Message != null) Message(null);
                    }));
                }
                catch { }
            });
        }

        private void Apply(long[] sorted, PathCache pc, bool keepView)
        {
            long selected = -1;
            int first = 0;
            if (keepView && grid.CurrentCell != null && grid.CurrentCell.RowIndex < items.Length)
                selected = items[grid.CurrentCell.RowIndex];
            try { if (keepView && grid.RowCount > 0) first = grid.FirstDisplayedScrollingRowIndex; } catch { }

            items = sorted;
            paths = pc ?? paths;
            grid.SuspendLayout();
            grid.RowCount = 0;
            grid.RowCount = items.Length;
            if (items.Length > 0)
            {
                int row = 0;
                if (selected >= 0)
                {
                    int ix = Array.IndexOf(items, selected);
                    if (ix >= 0) row = ix;
                }
                try
                {
                    grid.ClearSelection();
                    grid.CurrentCell = grid.Rows[row].Cells[0];
                    if (!keepView || selected < 0) grid.ClearSelection();
                    if (keepView && first > 0 && first < items.Length) grid.FirstDisplayedScrollingRowIndex = first;
                    else if (!keepView) grid.FirstDisplayedScrollingRowIndex = 0;
                }
                catch { }
            }
            grid.ResumeLayout();
            grid.Invalidate();
            UpdateCaption();
        }

        private void Grid_CellValueNeeded(object sender, DataGridViewCellValueEventArgs e)
        {
            if (paths == null || e.RowIndex < 0 || e.RowIndex >= items.Length) return;
            long it = items[e.RowIndex];
            switch (roles[e.ColumnIndex])
            {
                case 0: e.Value = paths.Name(it); break;
                case 1: e.Value = paths.Location(it); break;
                case 3: e.Value = DocTypes.ExtLabel(paths.Name(it)); break;
                default: e.Value = FormatTime(paths.Time(it)); break;
            }
        }


        public static string FormatTime(long ft)
        {
            if (ft <= 0) return "";
            try { return DateTime.FromFileTime(ft).ToString("yyyy-MM-dd"); }
            catch { return ""; }
        }

        // ------------------------------------------------------------------ actions

        private void Grid_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= items.Length) return;
            Open(items[e.RowIndex], e.ColumnIndex >= 0 && roles[e.ColumnIndex] == 1 ? 1 : 0);
        }

        private void Grid_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.RowIndex < items.Length)
            {
                if (!grid.Rows[e.RowIndex].Selected)
                {
                    grid.ClearSelection();
                    grid.CurrentCell = grid.Rows[e.RowIndex].Cells[Math.Max(0, e.ColumnIndex)];
                    grid.Rows[e.RowIndex].Selected = true;
                }
                rowMenu.Show(Cursor.Position);
            }
        }

        private void Grid_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                OpenSelected(e.Control ? 1 : 0);
                e.Handled = true; e.SuppressKeyPress = true;
            }
            else if (e.Control && e.KeyCode == Keys.C)
            {
                CopySelected(true);
                e.Handled = true; e.SuppressKeyPress = true;
            }
        }

        private List<long> SelectedItems()
        {
            var list = new List<long>();
            foreach (DataGridViewRow r in grid.SelectedRows)
                if (r.Index >= 0 && r.Index < items.Length) list.Add(items[r.Index]);
            if (list.Count == 0 && grid.CurrentCell != null && grid.CurrentCell.RowIndex < items.Length)
                list.Add(items[grid.CurrentCell.RowIndex]);
            list.Reverse();
            return list;
        }

        private void OpenSelected(int mode)
        {
            var sel = SelectedItems();
            if (sel.Count > 10 &&
                MessageBox.Show(sel.Count + "개 항목을 여시겠습니까?", "231 File Finder", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            foreach (var it in sel) Open(it, mode);
        }

        /// <summary>mode 0: open the document / folder itself; mode 1: open its location with the item selected.</summary>
        private void Open(long it, int mode)
        {
            if (paths == null) return;
            string full = paths.Full(it);
            if (full == null) return;
            full = NetDrives.Resolve(full);   // Z:\... -> \\server\share\... when running as administrator
            try
            {
                if (mode == 1)
                {
                    if (!File.Exists(full) && !Directory.Exists(full))
                    {
                        string loc = NetDrives.Resolve(paths.Location(it));
                        if (Directory.Exists(loc)) Process.Start("explorer.exe", "\"" + loc + "\"");
                        else Warn(full);
                        return;
                    }
                    Process.Start("explorer.exe", "/select,\"" + full + "\"");
                }
                else if (isFolder)
                {
                    if (!Directory.Exists(full)) { Warn(full); return; }
                    Process.Start("explorer.exe", "\"" + full + "\"");
                }
                else
                {
                    if (!File.Exists(full)) { Warn(full); return; }
                    Process.Start(new ProcessStartInfo(full) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(full) });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "열 수 없습니다.\n" + full + "\n\n" + ex.Message, "231 File Finder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void Warn(string full)
        {
            MessageBox.Show(this, "항목을 찾을 수 없습니다 (이동 또는 삭제됨).\n" + full, "231 File Finder", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void CopySelected(bool full)
        {
            if (paths == null) return;
            var lines = SelectedItems().Select(it => full ? paths.Full(it) : paths.Name(it)).Where(x => x != null).ToList();
            if (lines.Count == 0) return;
            try { Clipboard.SetText(string.Join("\r\n", lines)); } catch { }
        }

        // ------------------------------------------------------------------ persistence

        public string ColumnWidths
        {
            // stored as fill weights (columns always fill the table width, no blank area on the right)
            get { return string.Join(",", grid.Columns.Cast<DataGridViewColumn>().Select(c => c.Width.ToString())); }
            set
            {
                if (string.IsNullOrEmpty(value)) return;
                var parts = value.Split(',');
                if (parts.Length != grid.Columns.Count) return;
                var w = new float[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    if (!float.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out w[i]) || w[i] < 1) return;
                }
                for (int i = 0; i < w.Length; i++) grid.Columns[i].FillWeight = w[i];
            }
        }

        public void FocusGrid()
        {
            grid.Focus();
            if (items.Length > 0 && grid.SelectedRows.Count == 0)
            {
                try { grid.CurrentCell = grid.Rows[0].Cells[0]; grid.Rows[0].Selected = true; } catch { }
            }
        }
    }
}
