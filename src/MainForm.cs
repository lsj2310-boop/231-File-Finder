using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace FileFinder231
{
    internal sealed class MainForm : Form
    {
        public const string AppName = "231 File Finder";
        public const string Author = "Lee Sang Il";
        public const string Version = "1.5";

        private readonly Settings cfg;
        private readonly Indexer indexer = new Indexer();
        private bool indexerStarted;
        private bool useEverything;
        private string engineState = "";          // connected / waiting / missing
        private DateTime launchedAt = DateTime.MinValue;
        private DateTime lastRefresh = DateTime.Now;

        private readonly SearchField searchField = new SearchField();
        private TextBox searchBox { get { return searchField.Box; } }
        private readonly ComboBox typeBox = new ComboBox();
        private readonly SplitContainer split = new SplitContainer();
        private ResultPanel docs, folders;
        private readonly StatusStrip status = new StatusStrip();
        private readonly ToolStripStatusLabel engineDot = new ToolStripStatusLabel("●");
        private readonly ToolStripStatusLabel indexLabel = new ToolStripStatusLabel();
        private readonly ToolStripStatusLabel resultLabel = new ToolStripStatusLabel();
        private readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 150 };
        private readonly System.Windows.Forms.Timer liveTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        private ToolStripMenuItem miCase, miPath, miRegex, miShowDocs, miShowFolders, miHorizontal, miVertical, miHideHidden;
        private readonly List<ToolStripMenuItem> typeModeItems = new List<ToolStripMenuItem>();
        private int searchSeq;
        private volatile bool searching;
        private long lastStamp = -1;
        private bool statusDirty = true;
        private string panelMsg;
        private string lastResultText = "";

        private readonly Panel advBar = new Panel();
        private readonly Label advLabel = new Label();
        private readonly ProgressBar advProgress = new ProgressBar();
        private Button advStop, advClear;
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
            Text = AppName;
            Font = Theme.Normal;
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            StartPosition = FormStartPosition.Manual;
            MinimumSize = new Size(760, 440);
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
                InitEngine();
                liveTimer.Start();
                RunSearch(false);
                searchBox.Focus();
            };
            FormClosing += (s, e) =>
            {
                SaveWindow();
                cfg.Save();
                liveTimer.Stop();
                if (adv != null) adv.Cancel = true;
                if (indexerStarted)
                {
                    indexLabel.Text = "인덱스 저장 중...";
                    status.Refresh();
                    indexer.Stop();
                    indexer.Save();
                }
            };
        }

        // ------------------------------------------------------------------ engine

        private string EngineSetting { get { return cfg.Get("Engine", "auto"); } }

        private void InitEngine()
        {
            string e = EngineSetting;
            if (e == "builtin" || (e == "auto" && !Everything.Available))
            {
                useEverything = false;
                StartIndexer();
            }
            else
            {
                useEverything = true;
                if (!Everything.Running) TryLaunchEverything();
            }
            UpdateEngineStatus();
        }

        private void StartIndexer()
        {
            if (indexerStarted) return;
            indexerStarted = true;
            Indexer.DetectNewDrives(cfg);
            cfg.Save();
            indexer.Start(cfg);
        }

        private void TryLaunchEverything()
        {
            if ((DateTime.Now - launchedAt).TotalSeconds < 30) return;
            launchedAt = DateTime.Now;
            Everything.Launch("-startup");
        }

        private void UpdateEngineStatus()
        {
            if (useEverything)
            {
                bool running = Everything.Running;
                string newState = running ? "connected" : (Everything.FindExe() != null ? "waiting" : "missing");
                if (newState == "connected" && engineState != "connected") lastStamp = -1;   // (re)connected: search again
                engineState = newState;
                switch (engineState)
                {
                    case "connected":
                        engineDot.ForeColor = Theme.Ok;
                        indexLabel.Text = "검색 엔진: Everything 연결됨  ·  드라이브·폴더·네트워크 인덱스 설정은 Everything의 도구 > 옵션 > 인덱스에서";
                        break;
                    case "waiting":
                        engineDot.ForeColor = Theme.Warn;
                        indexLabel.Text = "Everything 연결 대기 중... (시작하는 중이면 잠시 기다리세요)";
                        break;
                    default:
                        engineDot.ForeColor = Theme.Bad;
                        indexLabel.Text = "Everything이 설치되어 있지 않습니다 — voidtools.com에서 설치하거나 옵션 > 검색 엔진에서 '231 자체 인덱스'를 선택하세요";
                        break;
                }
            }
            else
            {
                string t = indexer.StatusText;
                engineDot.ForeColor = t.StartsWith("인덱스 준비 완료") ? Theme.Ok : Theme.Warn;
                indexLabel.Text = "검색 엔진: 231 자체 인덱스  ·  " + t;
            }
        }

        private void ApplyEngineChange()
        {
            string e = EngineSetting;
            bool wantEverything = e == "everything" || (e == "auto" && Everything.Available);
            if (wantEverything == useEverything) return;
            useEverything = wantEverything;
            if (useEverything)
            {
                if (!Everything.Running) TryLaunchEverything();
            }
            else StartIndexer();
            engineState = "";
            UpdateEngineStatus();
            RunSearch(false);
        }

        // ------------------------------------------------------------------ UI construction

        private void BuildMenu()
        {
            var ms = new MenuStrip { Renderer = new LightRenderer(), BackColor = Theme.Window, Padding = new Padding(6, 3, 0, 3) };
            var file = new ToolStripMenuItem("파일(&F)");
            file.DropDownItems.Add(new ToolStripMenuItem("Everything 열기", null, (s, e) =>
            {
                if (!Everything.Launch("")) MessageBox.Show(this, "Everything을 찾을 수 없습니다. voidtools.com에서 설치하세요.", AppName);
            }));
            if (!Indexer.IsAdmin)
                file.DropDownItems.Add("관리자 권한으로 다시 시작 (231 자체 인덱스용)", null, (s, e) => Program.RestartAsAdmin(this));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(new ToolStripMenuItem("종료(&X)", null, (s, e) => Close(), Keys.Alt | Keys.F4));

            var search = new ToolStripMenuItem("검색(&S)");
            miCase = Check("대소문자 구분", "MatchCase", false, search, Keys.Control | Keys.I);
            miPath = Check("경로까지 포함하여 검색", "MatchPath", false, search, Keys.Control | Keys.U);
            miRegex = Check("정규식 사용", "Regex", false, search, Keys.Control | Keys.R);
            search.DropDownItems.Add(new ToolStripSeparator());
            miHideHidden = Check("숨김·시스템 파일 제외 (231 자체 인덱스)", "ExcludeHidden", true, search, Keys.None);
            search.DropDownItems.Add(new ToolStripSeparator());
            search.DropDownItems.Add(new ToolStripMenuItem("검색창으로 이동", null, (s, e) => { searchBox.Focus(); searchBox.SelectAll(); }, Keys.Control | Keys.F));
            search.DropDownItems.Add(new ToolStripMenuItem("새로 고침", null, (s, e) => RunSearch(true), Keys.F5));
            search.DropDownItems.Add(new ToolStripSeparator());
            search.DropDownItems.Add(new ToolStripMenuItem("고급 검색 (파일 내용 검색)...", null, (s, e) => ShowAdvanced(), Keys.Control | Keys.Shift | Keys.F));

            var view = new ToolStripMenuItem("보기(&V)");
            miShowDocs = new ToolStripMenuItem("문서 표 보기") { Checked = cfg.GetBool("ShowDocs", true), CheckOnClick = true };
            miShowFolders = new ToolStripMenuItem("폴더 표 보기") { Checked = cfg.GetBool("ShowFolders", true), CheckOnClick = true };
            miShowDocs.CheckedChanged += (s, e) => { if (!miShowDocs.Checked && !miShowFolders.Checked) miShowFolders.Checked = true; ApplyPanelVisibility(); };
            miShowFolders.CheckedChanged += (s, e) => { if (!miShowDocs.Checked && !miShowFolders.Checked) miShowDocs.Checked = true; ApplyPanelVisibility(); };
            view.DropDownItems.Add(miShowDocs);
            view.DropDownItems.Add(miShowFolders);
            view.DropDownItems.Add(new ToolStripSeparator());
            var typeMenu = new ToolStripMenuItem("문서종류 색상 표시");
            string[] modeNames = { "글자색", "셀 색상", "둥근 배지" };
            for (int i = 0; i < modeNames.Length; i++)
            {
                int mode = i;
                var it = new ToolStripMenuItem(modeNames[i]);
                it.Click += (s, e) => SetTypeMode(mode);
                typeModeItems.Add(it);
                typeMenu.DropDownItems.Add(it);
            }
            view.DropDownItems.Add(typeMenu);
            view.DropDownItems.Add(new ToolStripSeparator());
            miHorizontal = new ToolStripMenuItem("좌우로 나란히 배치", null, (s, e) => SetOrientation(Orientation.Vertical));
            miVertical = new ToolStripMenuItem("위아래로 배치", null, (s, e) => SetOrientation(Orientation.Horizontal));
            view.DropDownItems.Add(miHorizontal);
            view.DropDownItems.Add(miVertical);

            var tools = new ToolStripMenuItem("도구(&T)");
            tools.DropDownItems.Add(new ToolStripMenuItem("옵션...", null, (s, e) => ShowOptions(), Keys.Control | Keys.P));
            tools.DropDownItems.Add(new ToolStripMenuItem("인덱스 다시 만들기", null, (s, e) => Reindex()));

            var help = new ToolStripMenuItem("도움말(&H)");
            help.DropDownItems.Add("검색 방법", null, (s, e) => ShowSyntax());
            help.DropDownItems.Add(new ToolStripSeparator());
            help.DropDownItems.Add(AppName + " 정보", null, (s, e) => ShowAbout());

            foreach (var m in new[] { file, search, view, tools, help })
            {
                m.DropDown.Renderer = new LightRenderer();
                m.ForeColor = Theme.Text;
            }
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
            var top = new TableLayoutPanel
            {
                Dock = DockStyle.Top, Height = 54, ColumnCount = 4, RowCount = 1,
                Padding = new Padding(10, 10, 10, 10), BackColor = Theme.Surface
            };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 236));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 74));
            searchField.Dock = DockStyle.Fill;
            searchField.Margin = new Padding(0, 0, 8, 0);
            searchBox.TextChanged += (s, e) => { if (adv != null) EndAdvanced(false); debounce.Stop(); debounce.Start(); };
            searchBox.KeyDown += SearchBox_KeyDown;
            searchBox.HandleCreated += (s, e) =>
            {
                try { SendMessage(searchBox.Handle, 0x1501, (IntPtr)1, "파일·폴더 이름 검색   예) 보고서 pdf    *.xlsx    ext:hwp;pdf    !임시    품질|고객"); } catch { }
            };

            var advBtn = Theme.MakeButton("고급 검색", true);
            advBtn.Dock = DockStyle.Fill;
            advBtn.Margin = new Padding(0, 0, 8, 0);
            advBtn.Click += (s, e) => ShowAdvanced();
            var tip = new ToolTip();
            tip.SetToolTip(advBtn, "파일 속 내용까지 검색 (한글·Word·Excel·PowerPoint·PDF·텍스트)  Ctrl+Shift+F");

            typeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            typeBox.FlatStyle = FlatStyle.Flat;
            typeBox.Dock = DockStyle.Fill;
            typeBox.Margin = new Padding(0, 4, 8, 0);
            typeBox.Font = new Font(Theme.FontName, 9.5f);
            typeBox.BackColor = Theme.Window;
            typeBox.ForeColor = Theme.Text;
            typeBox.Items.AddRange(TypeNames);
            int ti = cfg.GetInt("TypeFilter", 0);
            typeBox.SelectedIndex = ti >= 0 && ti < TypeNames.Length ? ti : 0;
            typeBox.SelectedIndexChanged += (s, e) =>
            {
                if (adv != null) EndAdvanced(false);
                cfg.SetInt("TypeFilter", typeBox.SelectedIndex); cfg.Save();
                if (typeBox.SelectedIndex == TypeNames.Length - 1 && string.IsNullOrEmpty(cfg.Get("CustomExt", "")))
                    ShowOptions(4);
                RunSearch(false);
            };
            tip.SetToolTip(typeBox, "문서 표에 표시할 파일 종류");

            var opt = Theme.MakeButton("옵션", false);
            opt.Dock = DockStyle.Fill;
            opt.Margin = new Padding(0);
            opt.Click += (s, e) => ShowOptions();
            top.Controls.Add(searchField, 0, 0);
            top.Controls.Add(advBtn, 1, 0);
            top.Controls.Add(typeBox, 2, 0);
            top.Controls.Add(opt, 3, 0);
            Controls.Add(top);
            top.BringToFront();

            // content-search progress bar (only while advanced results are shown)
            advBar.Dock = DockStyle.Top; advBar.Height = 34; advBar.Visible = false;
            advBar.BackColor = Theme.Notice; advBar.Padding = new Padding(12, 4, 10, 4);
            advBar.Paint += (s, e) => { using (var p = new Pen(Color.FromArgb(250, 224, 170))) e.Graphics.DrawLine(p, 0, advBar.Height - 1, advBar.Width, advBar.Height - 1); };
            advLabel.Dock = DockStyle.Fill; advLabel.TextAlign = ContentAlignment.MiddleLeft; advLabel.AutoEllipsis = true;
            advLabel.ForeColor = Color.FromArgb(120, 72, 0);
            advProgress.Dock = DockStyle.Right; advProgress.Width = 160;
            advStop = Theme.MakeButton("중지", false); advStop.Dock = DockStyle.Right; advStop.Width = 60;
            advClear = Theme.MakeButton("고급 검색 해제", false); advClear.Dock = DockStyle.Right; advClear.Width = 116;
            advStop.Click += (s, e) => { if (adv != null) adv.Cancel = true; };
            advClear.Click += (s, e) => EndAdvanced(true);
            advBar.Controls.Add(advLabel);
            advBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
            advBar.Controls.Add(advProgress);
            advBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
            advBar.Controls.Add(advStop);
            advBar.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
            advBar.Controls.Add(advClear);
            Controls.Add(advBar);
            advBar.BringToFront();
            advTimer.Tick += (s, e) => AdvTick();
        }

        private void BuildPanels()
        {
            docs = new ResultPanel("문서 / 파일", new[] { "문서", "문서종류", "문서위치", "수정날짜" }, new[] { 0, 3, 1, 2 },
                new[] { 42f, 9f, 41f, 8f }, Theme.DocAccent, Theme.DocHeader, Theme.DocCaption, false, cfg.GetSort("DocSort", SortMode.DateDesc));
            folders = new ResultPanel("폴더", new[] { "폴더", "폴더위치", "수정날짜" }, new[] { 0, 1, 2 },
                new[] { 40f, 50f, 10f }, Theme.FolderAccent, Theme.FolderHeader, Theme.FolderCaption, true, cfg.GetSort("FolderSort", SortMode.DateDesc));
            docs.ColumnWidths = cfg.Get("DocColW", "");
            folders.ColumnWidths = cfg.Get("FolderColW", "");
            docs.SortChanged += () => { cfg.SetSort("DocSort", docs.Sort); cfg.Save(); if (useEverything && docs.Truncated) RunSearch(true); };
            folders.SortChanged += () => { cfg.SetSort("FolderSort", folders.Sort); cfg.Save(); if (useEverything && folders.Truncated) RunSearch(true); };
            docs.Message += m => { panelMsg = m; UpdateResultLabel(); };
            folders.Message += m => { panelMsg = m; UpdateResultLabel(); };
            SetTypeMode(cfg.GetInt("TypeMode", ResultPanel.TYPE_TEXT));

            split.Dock = DockStyle.Fill;
            split.SplitterWidth = 8;
            split.BackColor = Theme.Surface;
            split.Panel1.BackColor = Theme.Surface;
            split.Panel2.BackColor = Theme.Surface;
            split.Panel1.Padding = new Padding(10, 2, 0, 8);
            split.Panel2.Padding = new Padding(0, 2, 10, 8);
            split.Panel1.Controls.Add(docs);
            split.Panel2.Controls.Add(folders);
            split.Orientation = cfg.Get("Orientation", "V") == "H" ? Orientation.Horizontal : Orientation.Vertical;
            ApplySplitPadding();
            Controls.Add(split);
            split.BringToFront();
            miHorizontal.Checked = split.Orientation == Orientation.Vertical;
            miVertical.Checked = split.Orientation == Orientation.Horizontal;
            ApplyPanelVisibility();
        }

        private void ApplySplitPadding()
        {
            if (split.Orientation == Orientation.Vertical)
            {
                split.Panel1.Padding = new Padding(10, 2, 0, 8);
                split.Panel2.Padding = new Padding(0, 2, 10, 8);
            }
            else
            {
                split.Panel1.Padding = new Padding(10, 2, 10, 0);
                split.Panel2.Padding = new Padding(10, 0, 10, 8);
            }
        }

        private void SetTypeMode(int mode)
        {
            if (mode < 0 || mode > 2) mode = 0;
            docs.TypeMode = mode;
            for (int i = 0; i < typeModeItems.Count; i++) typeModeItems[i].Checked = i == mode;
            cfg.SetInt("TypeMode", mode);
            cfg.Save();
        }

        private void BuildStatus()
        {
            status.Renderer = new LightRenderer();
            status.BackColor = Theme.Surface;
            status.SizingGrip = false;
            status.Padding = new Padding(8, 2, 10, 2);
            engineDot.Font = new Font(Theme.FontName, 8f);
            engineDot.ForeColor = Theme.TextMuted;
            indexLabel.Spring = true;
            indexLabel.TextAlign = ContentAlignment.MiddleLeft;
            indexLabel.ForeColor = Theme.TextMuted;
            resultLabel.ForeColor = Theme.Text;
            status.Items.Add(engineDot);
            status.Items.Add(indexLabel);
            status.Items.Add(resultLabel);
            Controls.Add(status);
        }

        private void SetOrientation(Orientation o)
        {
            double ratio = SplitRatio();
            split.Orientation = o;
            ApplySplitPadding();
            miHorizontal.Checked = o == Orientation.Vertical;
            miVertical.Checked = o == Orientation.Horizontal;
            SetSplitRatio(ratio);
            cfg.Set("Orientation", o == Orientation.Horizontal ? "H" : "V");
            cfg.Save();
        }

        private double SplitRatio()
        {
            int total = split.Orientation == Orientation.Vertical ? split.Width : split.Height;
            return total > 0 ? (double)split.SplitterDistance / total : 0.62;
        }

        private void SetSplitRatio(double r)
        {
            int total = split.Orientation == Orientation.Vertical ? split.Width : split.Height;
            if (r <= 0.05 || r >= 0.95) r = 0.62;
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
            Rectangle r = new Rectangle(100, 80, 1240, 780);
            if (b.Length == 4 && int.TryParse(b[0], out x) && int.TryParse(b[1], out y) && int.TryParse(b[2], out w) && int.TryParse(b[3], out h))
                r = new Rectangle(x, y, w, h);
            bool visible = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r));
            if (!visible) r = new Rectangle(100, 80, 1240, 780);
            Bounds = r;
            if (cfg.GetBool("Maximized", false)) WindowState = FormWindowState.Maximized;
            double ratio;
            if (!double.TryParse(cfg.Get("Split", "0.62"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ratio)) ratio = 0.62;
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
                o.ExcludePatternText.Add(p.Trim());
                try { o.ExcludePatterns.Add(SearchOptions.Wildcard(p.Trim())); } catch { }
            }
            return o;
        }

        private void RunSearch(bool keepView)
        {
            if (adv != null) return;
            if (useEverything) { RunEverythingSearch(keepView); return; }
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
                        if (res.Error != null) { lastResultText = res.Error; UpdateResultLabel(); return; }
                        docs.SetResults(wantDocs ? res.Files : new long[0], res.Paths, keepView);
                        folders.SetResults(wantFolders ? res.Dirs : new long[0], res.Paths, keepView);
                        lastResultText = "문서 " + res.Files.Length.ToString("N0") + "개 · 폴더 " + res.Dirs.Length.ToString("N0") + "개 · " + res.Ms.ToString("0") + " ms";
                        UpdateResultLabel();
                    }));
                }
                catch { }
            });
        }

        private void RunEverythingSearch(bool keepView)
        {
            if (!Everything.Running)
            {
                UpdateEngineStatus();
                lastResultText = "";
                UpdateResultLabel();
                return;
            }
            var o = BuildOptions();
            var types = CurrentTypeFilter();
            int seq = ++searchSeq;
            searching = true;
            lastRefresh = DateTime.Now;
            bool wantDocs = miShowDocs.Checked, wantFolders = miShowFolders.Checked;
            var docSort = docs.Sort; var folderSort = folders.Sort;
            uint max = (uint)Math.Max(1000, cfg.GetInt("MaxResults", 50000));
            if (o.HideAllWhenEmpty && o.Text.Trim().Length == 0) { wantDocs = wantFolders = false; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                EverythingSearch.Result r = null;
                try { r = EverythingSearch.Run(o, types, docSort, folderSort, wantDocs, wantFolders, max, () => seq != searchSeq); }
                catch (Exception ex) { r = new EverythingSearch.Result { Error = ex.Message }; }
                if (r == null) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (seq != searchSeq) return;
                        searching = false;
                        if (adv != null) return;
                        if (r.Error != null)
                        {
                            lastResultText = r.Error;
                            UpdateEngineStatus();
                            UpdateResultLabel();
                            return;
                        }
                        docs.SetResults(r.R.Files, r.R.Paths, keepView, r.DocTotal);
                        folders.SetResults(r.R.Dirs, r.R.Paths, keepView, r.FolderTotal);
                        lastResultText = "문서 " + r.DocTotal.ToString("N0") + "개 · 폴더 " + r.FolderTotal.ToString("N0") + "개 · " + r.R.Ms.ToString("0") + " ms";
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
            bool vis = miShowDocs.Checked != lastShowDocs || miShowFolders.Checked != lastShowFolders;
            lastShowDocs = miShowDocs.Checked; lastShowFolders = miShowFolders.Checked;

            if (useEverything)
            {
                bool wasConnected = engineState == "connected";
                if (!Everything.Running && engineState != "missing") TryLaunchEverything();
                UpdateEngineStatus();
                if (adv != null) { if (vis) advShown = -1; return; }
                bool connectedNow = engineState == "connected";
                if (connectedNow && (!wasConnected || vis)) { RunSearch(true); return; }
                // Everything updates its index in real time: refresh while this window is in front
                if (connectedNow && !searching && !debounce.Enabled && ActiveForm == this && (DateTime.Now - lastRefresh).TotalSeconds >= 5)
                    RunSearch(true);
                return;
            }

            if (statusDirty) { statusDirty = false; UpdateEngineStatus(); }
            if (vis) { if (adv != null) advShown = -1; else RunSearch(true); return; }
            if (adv != null) return;
            if (!searching && indexer.ChangeStamp != lastStamp && !debounce.Enabled)
                RunSearch(true);
        }

        private void Reindex()
        {
            if (useEverything)
            {
                if (MessageBox.Show(this, "Everything의 인덱스를 처음부터 다시 만들까요?\n완료될 때까지 검색이 느려질 수 있습니다.", AppName,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    if (!Everything.Launch("-reindex")) MessageBox.Show(this, "Everything을 찾을 수 없습니다.", AppName);
                }
                return;
            }
            if (MessageBox.Show(this, "모든 인덱스를 처음부터 다시 만드시겠습니까?", AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                indexer.ApplyConfig(cfg, true);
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
            if (useEverything && !Everything.Running)
            {
                MessageBox.Show(this, "Everything에 연결되지 않았습니다. 잠시 후 다시 시도하세요.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (useEverything && q.Folder.Length == 0 && q.NameFilter.Length == 0 && q.FromFt == 0 &&
                MessageBox.Show(this, "전체 드라이브의 문서 내용을 검색하면 오래 걸릴 수 있습니다. 계속할까요?\n(검색 위치나 기간을 지정하면 빨라집니다)", AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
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
            Func<SearchOptions, Func<bool>, SearchResult> source;
            if (useEverything)
                source = (o, c) => EverythingSearch.Candidates(o, q.Exts, q.Folder, c);
            else
                source = (o, c) => SearchEngine.Run(indexer, o, c);
            new Thread(() => searcher.Run(source, q, exHidden, exFolders)) { IsBackground = true, Name = "ContentSearch" }.Start();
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
            string text = "고급 검색 " + state + "  ·  " + advQuery.Describe() + "  ·  " + done.ToString("N0") + " / " + total.ToString("N0") +
                          "개 확인  ·  일치 " + hits.ToString("N0") + "개";
            if (a.Unreadable > 0) text += "  ·  읽지 못함 " + a.Unreadable.ToString("N0");
            if (a.Error != null) text = "고급 검색: " + a.Error;
            advLabel.Text = text;
            lastResultText = "내용 일치 문서 " + hits.ToString("N0") + "개";
            UpdateResultLabel();
            if (a.Finished) { advStop.Enabled = false; advTimer.Stop(); }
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
                if (f.EngineChanged) ApplyEngineChange();
                if (f.IndexChanged && indexerStarted) indexer.ApplyConfig(cfg, false);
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
                "  업무\\보고            \\ 가 들어가면 전체 경로에서 검색\n" +
                "  (Everything 엔진 사용 시 Everything의 모든 검색 문법 사용 가능)\n\n" +
                "결과 표\n" +
                "  · 문서 표와 폴더 표는 따로 정렬·스크롤됩니다.\n" +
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
                "검색 엔진: Everything(voidtools)이 설치되어 있으면 Everything의 인덱스를 사용합니다\n" +
                "(NTFS·폴더·네트워크 드라이브 설정은 Everything의 도구 > 옵션 > 인덱스).\n" +
                "Everything이 없으면 231 자체 인덱스(NTFS MFT·USN 저널, 폴더 스캔)를 사용합니다.\n\n" +
                "설정 파일: " + Settings.FilePath,
                AppName + " 정보", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F3) { searchBox.Focus(); searchBox.SelectAll(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
