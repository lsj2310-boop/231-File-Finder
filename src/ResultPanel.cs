using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace FileFinder231
{
    /// <summary>One result table (documents = yellow, folders = blue). Works independently: own sort, scroll, selection.</summary>
    internal sealed class ResultPanel : UserControl
    {
        private readonly DataGridView grid = new DataGridView();
        private readonly ToolStrip bar = new ToolStrip();
        private readonly ToolStripLabel title = new ToolStripLabel();
        private readonly ToolStripDropDownButton sortBtn = new ToolStripDropDownButton();
        private readonly ContextMenuStrip headerMenu = new ContextMenuStrip();
        private readonly ContextMenuStrip rowMenu = new ContextMenuStrip();
        private readonly string kind;
        private readonly bool isFolder;
        private long[] raw = new long[0];
        private long[] items = new long[0];
        private PathCache paths;
        private SortMode sort;
        private readonly int[] roles;   // per column: 0 name, 1 location, 2 date, 3 type
        private int sortSeq;
        private Dictionary<long, string> snippets;

        public event Action SortChanged;
        public event Action<string> Message;

        public SortMode Sort { get { return sort; } }
        public int ItemCount { get { return items.Length; } }

        public ResultPanel(string kind, string[] headers, int[] roles, float[] weights, Color headerColor, bool isFolder, SortMode initialSort)
        {
            this.kind = kind;
            this.isFolder = isFolder;
            this.roles = roles;
            sort = initialSort;
            if (SortModes.Column(sort) == 3 && !roles.Contains(3)) sort = SortMode.DateDesc;
            Dock = DockStyle.Fill;

            // caption bar
            bar.GripStyle = ToolStripGripStyle.Hidden;
            bar.RenderMode = ToolStripRenderMode.System;
            bar.BackColor = Blend(headerColor, Color.White, 0.55);
            bar.Padding = new Padding(4, 1, 4, 1);
            title.Font = new Font(Font, FontStyle.Bold);
            sortBtn.Alignment = ToolStripItemAlignment.Right;
            sortBtn.DisplayStyle = ToolStripItemDisplayStyle.Text;
            sortBtn.ToolTipText = "정렬 방식 선택 (선택한 방식은 저장됩니다)";
            BuildSortMenu(sortBtn.DropDown as ToolStripDropDownMenu);
            bar.Items.Add(title);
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
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.GridColor = Color.FromArgb(160, 160, 160);
            grid.CellBorderStyle = DataGridViewCellBorderStyle.Single;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = 28;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.ScrollBars = ScrollBars.Vertical;
            grid.StandardTab = true;
            grid.ShowCellToolTips = true;
            var hs = grid.ColumnHeadersDefaultCellStyle;
            hs.BackColor = headerColor;
            hs.ForeColor = Color.Black;
            hs.SelectionBackColor = headerColor;
            hs.SelectionForeColor = Color.Black;
            hs.Alignment = DataGridViewContentAlignment.MiddleCenter;
            hs.Font = new Font("맑은 고딕", 9f, FontStyle.Bold);
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(204, 228, 247);
            grid.DefaultCellStyle.SelectionForeColor = Color.Black;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            grid.DefaultCellStyle.Font = new Font("맑은 고딕", 8.25f);
            var cellFont = grid.DefaultCellStyle.Font;
            grid.RowTemplate.Height = Math.Max(17, cellFont.Height + (Type.GetType("Mono.Runtime") != null ? 6 : 4));
            int dateMin = Math.Max(TextRenderer.MeasureText("2026-12-31", cellFont).Width + 14, TextRenderer.MeasureText("수정날짜", hs.Font).Width + 26);
            int typeMin = Math.Max(TextRenderer.MeasureText("PowerPoint", cellFont).Width,
                                   TextRenderer.MeasureText("문서종류", hs.Font).Width + 18) + 10;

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
                grid.Columns.Add(c);
            }

            grid.CellValueNeeded += Grid_CellValueNeeded;
            grid.CellFormatting += Grid_CellFormatting;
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

            // row menu
            rowMenu.Items.Add(isFolder ? "폴더 열기" : "열기", null, (s, e) => OpenSelected(0));
            rowMenu.Items.Add(isFolder ? "상위 폴더 열기 (위치)" : "문서 위치 열기", null, (s, e) => OpenSelected(1));
            rowMenu.Items.Add(new ToolStripSeparator());
            rowMenu.Items.Add("전체 경로 복사", null, (s, e) => CopySelected(true));
            rowMenu.Items.Add("이름 복사", null, (s, e) => CopySelected(false));

            BuildSortMenu(headerMenu);

            Controls.Add(grid);
            Controls.Add(bar);
            UpdateCaption();
            UpdateGlyphs();
        }

        private static Color Blend(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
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
        }

        private void UpdateCaption()
        {
            title.Text = kind + "  " + items.Length.ToString("N0") + "개";
            sortBtn.Text = "정렬: " + SortModes.Short(sort);
        }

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

        // ------------------------------------------------------------------ data

        /// <summary>Sets new results (unsorted); sorting runs in the background.</summary>
        /// <summary>Content snippets shown as tooltips (advanced search); null for normal search.</summary>
        public Dictionary<long, string> Snippets { set { snippets = value; } }

        public void SetResults(long[] newItems, PathCache pc, bool keepView)
        {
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
                case 3: e.Value = DocTypes.Of(paths.Name(it)); break;
                default: e.Value = FormatTime(paths.Time(it)); break;
            }
        }

        // 문서종류 colors: (background, text)
        private static readonly Dictionary<string, Color[]> TypeColors = new Dictionary<string, Color[]>
        {
            { "PowerPoint", new[] { Color.FromArgb(252, 222, 208), Color.FromArgb(184, 61, 20) } },
            { "Excel",      new[] { Color.FromArgb(214, 239, 222), Color.FromArgb(24, 110, 60) } },
            { "CSV",        new[] { Color.FromArgb(232, 245, 214), Color.FromArgb(80, 120, 30) } },
            { "Word",       new[] { Color.FromArgb(214, 227, 248), Color.FromArgb(35, 80, 160) } },
            { "한글",       new[] { Color.FromArgb(208, 240, 246), Color.FromArgb(0, 120, 150) } },
            { "PDF",        new[] { Color.FromArgb(250, 214, 214), Color.FromArgb(200, 30, 30) } },
            { "텍스트",     new[] { Color.FromArgb(236, 236, 236), Color.FromArgb(70, 70, 70) } },
            { "메일",       new[] { Color.FromArgb(255, 241, 200), Color.FromArgb(150, 110, 0) } },
            { "이미지",     new[] { Color.FromArgb(234, 222, 246), Color.FromArgb(110, 60, 160) } },
            { "압축",       new[] { Color.FromArgb(240, 228, 206), Color.FromArgb(130, 90, 40) } },
            { "실행 파일",  new[] { Color.FromArgb(222, 222, 230), Color.FromArgb(50, 50, 80) } },
            { "바로가기",   new[] { Color.FromArgb(230, 230, 230), Color.FromArgb(90, 90, 90) } },
            { "동영상",     new[] { Color.FromArgb(250, 220, 236), Color.FromArgb(170, 40, 110) } },
            { "음악",       new[] { Color.FromArgb(250, 228, 242), Color.FromArgb(160, 60, 130) } },
            { "CAD",        new[] { Color.FromArgb(220, 224, 246), Color.FromArgb(60, 60, 150) } },
            { "웹 문서",    new[] { Color.FromArgb(220, 240, 250), Color.FromArgb(30, 100, 150) } },
            { "설정/데이터", new[] { Color.FromArgb(236, 240, 228), Color.FromArgb(90, 100, 70) } },
        };

        private Font typeFont;

        private void Grid_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex < 0 || roles[e.ColumnIndex] != 3) return;
            var label = e.Value as string;
            Color[] c;
            if (label == null || !TypeColors.TryGetValue(label, out c)) return;
            if (typeFont == null) typeFont = new Font(grid.DefaultCellStyle.Font, FontStyle.Bold);
            e.CellStyle.BackColor = c[0];
            e.CellStyle.ForeColor = c[1];
            e.CellStyle.SelectionBackColor = Blend(c[0], c[1], 0.25);
            e.CellStyle.SelectionForeColor = Color.Black;
            e.CellStyle.Font = typeFont;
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
