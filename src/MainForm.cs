using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace FileFinder231
{
    internal sealed class MainForm : Form
    {
        public const string AppName = "231 File Finder";
        public const string Author = "Lee Sang Il";
        public const string Version = "1.3";

        private readonly Settings cfg;
        private readonly Indexer indexer = new Indexer();
        private readonly TextBox searchBox = new TextBox();
        private readonly ComboBox typeBox = new ComboBox();
        private readonly SplitContainer split = new SplitContainer();
        private ResultPanel docs, folders;
        private readonly StatusStrip status = new StatusStrip();
        private readonly ToolStripStatusLabel indexLabel = new ToolStripStatusLabel();
        private readonly ToolStripStatusLabel resultLabel = new ToolStripStatusLabel();
        private readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 150 };
        private readonly System.Windows.Forms.Timer liveTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        private ToolStripMenuItem miCase, miPath, miRegex, miShowDocs, miShowFolders, miHorizontal, miVertical, miHideHidden;
        private int searchSeq;
        private volatile bool searching;
        private long lastStamp = -1;
        private bool statusDirty = true;
        private string panelMsg;
        private string lastResultText = "";
        private readonly Panel advBar = new Panel();
        private readonly Label advLabel = new Label();
        private readonly ProgressBar advProgress = new ProgressBar();
        private readonly Button advStop = new Button(), advClear = new Button();
        private readonly System.Windows.Forms.Timer advTimer = new System.Windows.Forms.Timer { Interval = 400 };
        private ContentSearcher adv;
        private ContentQuery advQuery;
        private int advShown = -1;

        private static readonly string[] TypeNames =
        {
            "모든 파일", "문서 (한글·오피스·PDF·텍스트)", "이미지", "압축 파일", "동영상·음악", "실행 파일", "사용자 지정 확장자"
        };

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        public MainForm(Settings settings)
        {
            cfg = settings;
            Text = AppName + (Indexer.IsAdmin ? "" : "  (일반 권한 - 폴더 스캔 방식)");
            Font = new Font("맑은 고딕", 9f);
            StartPosition = FormStartPosition.Manual;
            MinimumSize = new Size(700, 420);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildMenu();
            BuildTop();
            BuildPanels();
            BuildStatus();
            RestoreWindow();

            debounce.Tick += (s, e) => { debounce.Stop(); RunSearch(false); };
            liveTimer.Tick += LiveTick;
            indexer.StatusChanged += () => statusDirty = true;
            indexer.IndexChanged += () => statusDirty = true;

            Load += (s, e) =>
            {
                Indexer.DetectNewDrives(cfg);
                cfg.Save();
                indexer.Start(cfg);
                liveTimer.Start();
                RunSearch(false);
                searchBox.Focus();
            };
            FormClosing += (s, e) =>
            {
                SaveWindow();
                cfg.Save();
                liveTimer.Stop();
                indexLabel.Text = "인덱스 저장 중...";
                status.Refresh();
                indexer.Stop();
                indexer.Save();
            };
        }

        // ------------------------------------------------------------------ UI construction

        private void BuildMenu()
        {
            var ms = new MenuStrip();
            var file = new ToolStripMenuItem("파일(&F)");
            if (!Indexer.IsAdmin)
            {
                file.DropDownItems.Add("관리자 권한으로 다시 시작 (NTFS 빠른 인덱스·실시간 반영)", null, (s, e) => Program.RestartAsAdmin(this));
                file.DropDownItems.Add(new ToolStripSeparator());
            }
            file.DropDownItems.Add(new ToolStripMenuItem("인덱스 지금 저장", null, (s, e) => { indexer.Save(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(new ToolStripMenuItem("종료(&X)", null, (s, e) => Close(), Keys.Alt | Keys.F4));

            var search = new ToolStripMenuItem("검색(&S)");
            miCase = Check("대소문자 구분", "MatchCase", false, search, Keys.Control | Keys.I);
            miPath = Check("경로까지 포함하여 검색", "MatchPath", false, search, Keys.Control | Keys.U);
            miRegex = Check("정규식 사용", "Regex", false, search, Keys.Control | Keys.R);
            search.DropDownItems.Add(new ToolStripSeparator());
            miHideHidden = Check("숨김·시스템 파일 제외", "ExcludeHidden", true, search, Keys.None);
            search.DropDownItems.Add(new ToolStripSeparator());
            search.DropDownItems.Add(new ToolStripMenuItem("검색창으로 이동", null, (s, e) => { searchBox.Focus(); searchBox.SelectAll(); }, Keys.Control | Keys.F));
            search.DropDownItems.Add(new ToolStripMenuItem("다시 검색", null, (s, e) => RunSearch(true), Keys.F5));
            search.DropDownItems.Add(new ToolStripSeparator());
            search.DropDownItems.Add(new ToolStripMenuItem("고급 검색 (파일 내용 검색)...", null, (s, e) => ShowAdvanced(), Keys.Control | Keys.Shift | Keys.F));

            var view = new ToolStripMenuItem("보기(&V)");
            miShowDocs = new ToolStripMenuItem("문서 표 보기 (노란색)") { Checked = cfg.GetBool("ShowDocs", true), CheckOnClick = true };
            miShowFolders = new ToolStripMenuItem("폴더 표 보기 (파란색)") { Checked = cfg.GetBool("ShowFolders", true), CheckOnClick = true };
            miShowDocs.CheckedChanged += (s, e) => { if (!miShowDocs.Checked && !miShowFolders.Checked) miShowFolders.Checked = true; ApplyPanelVisibility(); };
            miShowFolders.CheckedChanged += (s, e) => { if (!miShowDocs.Checked && !miShowFolders.Checked) miShowDocs.Checked = true; ApplyPanelVisibility(); };
            view.DropDownItems.Add(miShowDocs);
            view.DropDownItems.Add(miShowFolders);
            view.DropDownItems.Add(new ToolStripSeparator());
            miHorizontal = new ToolStripMenuItem("좌우로 나란히 배치", null, (s, e) => SetOrientation(Orientation.Vertical));
            miVertical = new ToolStripMenuItem("위아래로 배치", null, (s, e) => SetOrientation(Orientation.Horizontal));
            view.DropDownItems.Add(miHorizontal);
            view.DropDownItems.Add(miVertical);

            var tools = new ToolStripMenuItem("도구(&T)");
            tools.DropDownItems.Add(new ToolStripMenuItem("옵션 (드라이브·폴더·인덱스·제외)...", null, (s, e) => ShowOptions(), Keys.Control | Keys.P));
            tools.DropDownItems.Add(new ToolStripMenuItem("인덱스 다시 만들기", null, (s, e) =>
            {
                if (MessageBox.Show(this, "모든 인덱스를 처음부터 다시 만드시겠습니까?", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    indexer.ApplyConfig(cfg, true);
            }));

            var help = new ToolStripMenuItem("도움말(&H)");
            help.DropDownItems.Add("검색 방법", null, (s, e) => ShowSyntax());
            help.DropDownItems.Add(new ToolStripSeparator());
            help.DropDownItems.Add(AppName + " 정보", null, (s, e) => ShowAbout());

            ms.Items.AddRange(new ToolStripItem[] { file, search, view, tools, help });
            MainMenuStrip = ms;
            Controls.Add(ms);
        }

        private ToolStripMenuItem Check(string text, string key, bool def, ToolStripMenuItem parent, Keys keys)
        {
            var m = new ToolStripMenuItem(text) { CheckOnClick = true, Checked = cfg.GetBool(key, def) };
            if (keys != Keys.None) m.ShortcutKeys = keys;
            m.CheckedChanged += (s, e) => { cfg.SetBool(key, m.Checked); cfg.Save(); RunSearch(false); };
            parent.DropDownItems.Add(m);
            return m;
        }

        private void BuildTop()
        {
            var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 4, Padding = new Padding(6, 6, 6, 4) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 230));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
            searchBox.Dock = DockStyle.Fill;
            searchBox.Font = new Font("맑은 고딕", 11f);
            searchBox.TextChanged += (s, e) => { if (adv != null) EndAdvanced(false); debounce.Stop(); debounce.Start(); };
            searchBox.KeyDown += SearchBox_KeyDown;
            searchBox.HandleCreated += (s, e) =>
            {
                try { SendMessage(searchBox.Handle, 0x1501, (IntPtr)1, "검색어 입력  (예: 보고서 pdf   *.xlsx   ext:hwp;pdf   !임시   품질|고객)"); } catch { }
            };

            typeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            typeBox.Dock = DockStyle.Fill;
            typeBox.Font = new Font("맑은 고딕", 10f);
            typeBox.Items.AddRange(TypeNames);
            int ti = cfg.GetInt("TypeFilter", 0);
            typeBox.SelectedIndex = ti >= 0 && ti < TypeNames.Length ? ti : 0;
            typeBox.SelectedIndexChanged += (s, e) =>
            {
                if (adv != null) EndAdvanced(false);
                cfg.SetInt("TypeFilter", typeBox.SelectedIndex); cfg.Save();
                if (typeBox.SelectedIndex == TypeNames.Length - 1 && cfg.GetList("CustomExt").Count == 0 && string.IsNullOrEmpty(cfg.Get("CustomExt", "")))
                    ShowOptions(3);
                RunSearch(false);
            };
            var tip = new ToolTip();
            tip.SetToolTip(typeBox, "문서(노란색) 표에 표시할 파일 종류");

            var opt = new Button { Text = "옵션", Dock = DockStyle.Fill, Font = new Font("맑은 고딕", 9f) };
            opt.Click += (s, e) => ShowOptions();
            var advBtn = new Button { Text = "고급 검색", Dock = DockStyle.Fill, Font = new Font("맑은 고딕", 9f, FontStyle.Bold), BackColor = Color.FromArgb(255, 244, 200), UseVisualStyleBackColor = false };
            advBtn.Click += (s, e) => ShowAdvanced();
            tip.SetToolTip(advBtn, "파일 속 내용까지 검색 (한글·Word·Excel·PowerPoint·PDF·텍스트)  Ctrl+Shift+F");
            top.Controls.Add(searchBox, 0, 0);
            top.Controls.Add(advBtn, 1, 0);
            top.Controls.Add(typeBox, 2, 0);
            top.Controls.Add(opt, 3, 0);
            Controls.Add(top);
            top.BringToFront();

            // advanced-search status bar (shown only while content search results are displayed)
            advBar.Dock = DockStyle.Top; advBar.Height = 30; advBar.Visible = false;
            advBar.BackColor = Color.FromArgb(255, 236, 200); advBar.Padding = new Padding(6, 3, 6, 3);
            advLabel.Dock = DockStyle.Fill; advLabel.TextAlign = ContentAlignment.MiddleLeft; advLabel.AutoEllipsis = true;
            advProgress.Dock = DockStyle.Right; advProgress.Width = 160;
            advStop.Text = "중지"; advStop.Dock = DockStyle.Right; advStop.Width = 60;
            advClear.Text = "고급 검색 해제"; advClear.Dock = DockStyle.Right; advClear.Width = 110;
            advStop.Click += (s, e) => { if (adv != null) adv.Cancel = true; };
            advClear.Click += (s, e) => EndAdvanced(true);
            advBar.Controls.Add(advLabel);
            advBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
            advBar.Controls.Add(advProgress);
            advBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
            advBar.Controls.Add(advStop);
            advBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 4 });
            advBar.Controls.Add(advClear);
            Controls.Add(advBar);
            advBar.BringToFront();
            advTimer.Tick += (s, e) => AdvTick();
        }

        private void BuildPanels()
        {
            docs = new ResultPanel("문서", new[] { "문서", "문서종류", "문서위치", "수정날짜" }, new[] { 0, 3, 1, 2 },
                new[] { 42f, 9f, 41f, 8f }, Color.Yellow, false, cfg.GetSort("DocSort", SortMode.DateDesc));
            folders = new ResultPanel("폴더", new[] { "폴더", "폴더위치", "수정날짜" }, new[] { 0, 1, 2 },
                new[] { 40f, 50f, 10f }, Color.FromArgb(135, 206, 235), true, cfg.GetSort("FolderSort", SortMode.DateDesc));
            docs.ColumnWidths = cfg.Get("DocColW", "");
            folders.ColumnWidths = cfg.Get("FolderColW", "");
            docs.SortChanged += () => { cfg.SetSort("DocSort", docs.Sort); cfg.Save(); };
            folders.SortChanged += () => { cfg.SetSort("FolderSort", folders.Sort); cfg.Save(); };
            docs.Message += m => { panelMsg = m; UpdateResultLabel(); };
            folders.Message += m => { panelMsg = m; UpdateResultLabel(); };

            split.Dock = DockStyle.Fill;
            split.SplitterWidth = 6;
            split.Panel1.Padding = new Padding(4, 2, 2, 2);
            split.Panel2.Padding = new Padding(2, 2, 4, 2);
            split.Panel1.Controls.Add(docs);
            split.Panel2.Controls.Add(folders);
            split.Orientation = cfg.Get("Orientation", "V") == "H" ? Orientation.Horizontal : Orientation.Vertical;
            Controls.Add(split);
            split.BringToFront();
            miHorizontal.Checked = split.Orientation == Orientation.Vertical;
            miVertical.Checked = split.Orientation == Orientation.Horizontal;
            ApplyPanelVisibility();
        }

        private void BuildStatus()
        {
            indexLabel.Spring = true;
            indexLabel.TextAlign = ContentAlignment.MiddleLeft;
            status.Items.Add(indexLabel);
            status.Items.Add(resultLabel);
            Controls.Add(status);
        }

        private void SetOrientation(Orientation o)
        {
            double ratio = SplitRatio();
            split.Orientation = o;
            miHorizontal.Checked = o == Orientation.Vertical;
            miVertical.Checked = o == Orientation.Horizontal;
            SetSplitRatio(ratio);
            cfg.Set("Orientation", o == Orientation.Horizontal ? "H" : "V");
            cfg.Save();
        }

        private double SplitRatio()
        {
            int total = split.Orientation == Orientation.Vertical ? split.Width : split.Height;
            return total > 0 ? (double)split.SplitterDistance / total : 0.6;
        }

        private void SetSplitRatio(double r)
        {
            int total = split.Orientation == Orientation.Vertical ? split.Width : split.Height;
            if (r <= 0.05 || r >= 0.95) r = 0.6;
            try { split.SplitterDistance = Math.Max(50, (int)(total * r)); } catch { }
        }

        private void ApplyPanelVisibility()
        {
            split.Panel1Collapsed = !miShowDocs.Checked;
            split.Panel2Collapsed = !miShowFolders.Checked;
            cfg.SetBool("ShowDocs", miShowDocs.Checked);
            cfg.SetBool("ShowFolders", miShowFolders.Checked);
            cfg.Save();
        }

        // ------------------------------------------------------------------ window state

        private void RestoreWindow()
        {
            var b = cfg.Get("Bounds", "").Split(',');
            int x, y, w, h;
            Rectangle r = new Rectangle(100, 80, 1200, 760);
            if (b.Length == 4 && int.TryParse(b[0], out x) && int.TryParse(b[1], out y) && int.TryParse(b[2], out w) && int.TryParse(b[3], out h))
                r = new Rectangle(x, y, w, h);
            bool visible = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r));
            if (!visible) r = new Rectangle(100, 80, 1200, 760);
            Bounds = r;
            if (cfg.GetBool("Maximized", false)) WindowState = FormWindowState.Maximized;
            double ratio;
            if (!double.TryParse(cfg.Get("Split", "0.62"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ratio)) ratio = 0.6;
            Shown += (s, e) => SetSplitRatio(ratio);
        }

        private void SaveWindow()
        {
            var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            cfg.Set("Bounds", r.X + "," + r.Y + "," + r.Width + "," + r.Height);
            cfg.SetBool("Maximized", WindowState == FormWindowState.Maximized);
            if (!split.Panel1Collapsed && !split.Panel2Collapsed)
                cfg.Set("Split", SplitRatio().ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
            cfg.Set("DocColW", docs.ColumnWidths);
            cfg.Set("FolderColW", folders.ColumnWidths);
        }

        // ------------------------------------------------------------------ search

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { searchBox.Clear(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter)
            {
                if (debounce.Enabled) { debounce.Stop(); RunSearch(false); }
                if (miShowDocs.Checked) docs.FocusGrid(); else folders.FocusGrid();
                e.SuppressKeyPress = true;
            }
        }

        private HashSet<string> CurrentTypeFilter()
        {
            string ext;
            switch (typeBox.SelectedIndex)
            {
                case 1: ext = cfg.Get("DocExt", Settings.DefaultDocExt); break;
                case 2: ext = Settings.DefaultImgExt; break;
                case 3: ext = Settings.DefaultZipExt; break;
                case 4: ext = Settings.DefaultMediaExt; break;
                case 5: ext = Settings.DefaultExeExt; break;
                case 6: ext = cfg.Get("CustomExt", ""); break;
                default: return null;
            }
            var set = new HashSet<string>(ext.Split(new[] { ';', ',', ' ', '|' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim().TrimStart('*', '.')), StringComparer.OrdinalIgnoreCase);
            return set.Count == 0 ? null : set;
        }

        private SearchOptions BuildOptions()
        {
            var o = new SearchOptions
            {
                Text = searchBox.Text,
                MatchCase = miCase.Checked,
                MatchPath = miPath.Checked,
                Regex = miRegex.Checked,
                TypeFilter = CurrentTypeFilter(),
                ExcludeHidden = miHideHidden.Checked,
                ExcludeSystem = miHideHidden.Checked,
                ExcludeFolders = cfg.GetList("ExcludeFolders"),
                HideAllWhenEmpty = cfg.GetBool("HideWhenEmpty", false)
            };
            foreach (var p in cfg.Get("ExcludePatterns", "").Split(new[] { ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                try { o.ExcludePatterns.Add(SearchOptions.Wildcard(p.Trim())); } catch { }
            }
            return o;
        }

        private void RunSearch(bool keepView)
        {
            if (adv != null) return;
            var o = BuildOptions();
            int seq = ++searchSeq;
            long stamp = indexer.ChangeStamp;
            searching = true;
            bool wantDocs = miShowDocs.Checked, wantFolders = miShowFolders.Checked;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                SearchResult res = null;
                try { res = SearchEngine.Run(indexer, o, () => seq != searchSeq); }
                catch (Exception ex) { res = new SearchResult { Error = ex.Message }; }
                if (res == null) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (seq != searchSeq) return;
                        searching = false;
                        if (adv != null) return;
                        lastStamp = stamp;
                        if (res.Error != null)
                        {
                            lastResultText = res.Error;
                            UpdateResultLabel();
                            return;
                        }
                        docs.SetResults(wantDocs ? res.Files : new long[0], res.Paths, keepView);
                        folders.SetResults(wantFolders ? res.Dirs : new long[0], res.Paths, keepView);
                        lastResultText = "문서 " + res.Files.Length.ToString("N0") + "개 · 폴더 " + res.Dirs.Length.ToString("N0") + "개 · " + res.Ms.ToString("0") + " ms";
                        UpdateResultLabel();
                    }));
                }
                catch { }
            });
        }

        private void UpdateResultLabel()
        {
            resultLabel.Text = panelMsg != null ? panelMsg + "   " + lastResultText : lastResultText;
        }

        private bool lastShowDocs = true, lastShowFolders = true;

        private void LiveTick(object sender, EventArgs e)
        {
            if (statusDirty)
            {
                statusDirty = false;
                indexLabel.Text = indexer.StatusText;
            }
            bool vis = miShowDocs.Checked != lastShowDocs || miShowFolders.Checked != lastShowFolders;
            lastShowDocs = miShowDocs.Checked; lastShowFolders = miShowFolders.Checked;
            if (vis) { if (adv != null) advShown = -1; else RunSearch(true); return; }
            if (adv != null) return;
            if (!searching && indexer.ChangeStamp != lastStamp && !debounce.Enabled)
                RunSearch(true);
        }

        // ------------------------------------------------------------------ advanced (content) search

        private void ShowAdvanced()
        {
            string name = adv != null && advQuery != null ? advQuery.NameFilter : searchBox.Text;
            using (var f = new AdvancedSearchForm(cfg, name))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                StartAdvanced(f.Query);
            }
        }

        private void StartAdvanced(ContentQuery q)
        {
            if (adv != null) adv.Cancel = true;
            searchSeq++;
            searching = false;
            advQuery = q;
            var searcher = new ContentSearcher();
            adv = searcher;
            advShown = -1;
            docs.Snippets = searcher.Snippets;
            docs.SetResults(new long[0], null, false);
            folders.SetResults(new long[0], null, false);
            advBar.Visible = true;
            advStop.Enabled = true;
            advProgress.Value = 0;
            advLabel.Text = "고급 검색 준비 중... " + q.Describe();
            bool exHidden = miHideHidden.Checked;
            var exFolders = cfg.GetList("ExcludeFolders");
            new Thread(() => searcher.Run(indexer, q, exHidden, exFolders)) { IsBackground = true, Name = "ContentSearch" }.Start();
            advTimer.Start();
        }

        private void AdvTick()
        {
            var a = adv;
            if (a == null) { advTimer.Stop(); return; }
            int hits;
            long[] snapshot;
            lock (a.Hits) { hits = a.Hits.Count; snapshot = a.Hits.ToArray(); }
            if (a.Paths != null && hits != advShown)
            {
                advShown = hits;
                docs.SetResults(miShowDocs.Checked ? snapshot : new long[0], a.Paths, true);
                // folders that contain matching documents
                var dirs = new HashSet<long>();
                foreach (long it in snapshot)
                {
                    int si = (int)(it >> 32), rec = (int)(it & 0xFFFFFFFF);
                    var src = a.Paths.Sources[si];
                    int parent = src.Parent[rec];
                    if (parent != src.RootRec) dirs.Add(((long)si << 32) | (uint)parent);
                }
                folders.SetResults(miShowFolders.Checked ? dirs.ToArray() : new long[0], a.Paths, true);
            }
            int total = a.Total, done = a.Done;
            advProgress.Maximum = Math.Max(1, total);
            advProgress.Value = Math.Min(advProgress.Maximum, done);
            string state = a.Finished ? (a.Cancel ? "중지됨" : "완료") : "검색 중";
            string text = "고급 검색 " + state + " · " + advQuery.Describe() + " · " + done.ToString("N0") + "/" + total.ToString("N0") +
                          "개 파일 확인 · 일치 " + hits.ToString("N0") + "개";
            if (a.Unreadable > 0) text += " · 읽지 못함 " + a.Unreadable.ToString("N0");
            if (a.Error != null) text = "고급 검색: " + a.Error;
            advLabel.Text = text;
            lastResultText = "내용 일치 문서 " + hits.ToString("N0") + "개";
            UpdateResultLabel();
            if (a.Finished)
            {
                advStop.Enabled = false;
                advTimer.Stop();
            }
        }

        private void EndAdvanced(bool research)
        {
            if (adv != null) adv.Cancel = true;
            adv = null;
            advQuery = null;
            advTimer.Stop();
            advBar.Visible = false;
            docs.Snippets = null;
            if (research) RunSearch(false);
        }

        // ------------------------------------------------------------------ dialogs

        private void ShowOptions(int tab = 0)
        {
            using (var f = new OptionsForm(cfg, tab))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                cfg.Save();
                miHideHidden.Checked = cfg.GetBool("ExcludeHidden", true);
                if (f.IndexChanged) indexer.ApplyConfig(cfg, false);
                RunSearch(true);
            }
        }

        private void ShowSyntax()
        {
            MessageBox.Show(this,
                "검색 방법\n\n" +
                "  보고서 품질          두 단어가 모두 들어간 이름 (AND)\n" +
                "  품질|고객            둘 중 하나라도 들어간 이름 (OR)\n" +
                "  !임시                '임시'가 들어간 항목 제외 (NOT)\n" +
                "  \"주간 보고\"          띄어쓰기 포함 문구\n" +
                "  *.xlsx  보고서_??     와일드카드 (* 여러 글자, ? 한 글자)\n" +
                "  ext:hwp;pdf          확장자 지정\n" +
                "  업무\\보고            \\ 가 들어가면 전체 경로에서 검색\n\n" +
                "결과 표\n" +
                "  · 문서(노란색) 표와 폴더(파란색) 표는 따로 정렬·스크롤됩니다.\n" +
                "  · 제목 클릭: 오름/내림 전환,  제목 오른쪽 클릭 또는 '정렬' 버튼: 정렬 방식 선택\n" +
                "  · 문서 더블클릭: 문서 열기,  문서위치 더블클릭: 위치 열기\n" +
                "  · 폴더 더블클릭: 폴더 열기,  폴더위치 더블클릭: 상위 폴더 열기\n" +
                "  · Enter: 열기,  Ctrl+Enter: 위치 열기,  Ctrl+C: 경로 복사",
                AppName + " - 검색 방법", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ShowAbout()
        {
            MessageBox.Show(this,
                AppName + "  버전 " + Version + "\n\n제작자: " + Author + "\n\n" +
                "NTFS 드라이브는 MFT를 직접 읽어 인덱스를 만들고 USN 저널로 실시간 반영합니다.\n" +
                "그 밖의 드라이브·폴더는 폴더 스캔 + 변경 감시 방식으로 인덱싱합니다.\n\n" +
                "설정 파일: " + Settings.FilePath + "\n인덱스 파일: " + Indexer.DbPath,
                AppName + " 정보", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F3) { searchBox.Focus(); searchBox.SelectAll(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
