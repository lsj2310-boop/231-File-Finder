using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FileFinder231
{
    internal sealed class OptionsForm : Form
    {
        private readonly Settings cfg;
        private readonly CheckedListBox ntfsList = new CheckedListBox();
        private readonly CheckBox autoNtfs = new CheckBox();
        private readonly ListBox folderList = new ListBox();
        private readonly CheckBox watch = new CheckBox();
        private readonly NumericUpDown rescan = new NumericUpDown();
        private readonly ListBox excludeList = new ListBox();
        private readonly CheckBox exHidden = new CheckBox();
        private readonly TextBox exPatterns = new TextBox();
        private readonly TextBox docExt = new TextBox();
        private readonly TextBox customExt = new TextBox();
        private readonly CheckBox hideEmpty = new CheckBox();
        private readonly CheckBox runAdmin = new CheckBox();
        private readonly List<string> ntfsLetters = new List<string>();

        public bool IndexChanged { get; private set; }
        public bool EngineChanged { get; private set; }
        private readonly RadioButton engAuto = new RadioButton(), engEv = new RadioButton(), engBuiltin = new RadioButton();
        private readonly NumericUpDown maxResults = new NumericUpDown();

        public OptionsForm(Settings cfg, int tab)
        {
            this.cfg = cfg;
            Text = "옵션 - 231 File Finder";
            Theme.StyleDialog(this);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(620, 470);

            var tabs = new TabControl { Location = new Point(10, 10), Size = new Size(600, 410) };
            tabs.TabPages.Add(EnginePage());
            tabs.TabPages.Add(NtfsPage());
            tabs.TabPages.Add(FolderPage());
            tabs.TabPages.Add(ExcludePage());
            tabs.TabPages.Add(TypePage());
            tabs.TabPages.Add(GeneralPage());
            if (tab >= 0 && tab < tabs.TabPages.Count) tabs.SelectedIndex = tab;
            Controls.Add(tabs);

            var ok = Theme.MakeButton("확인", true); ok.DialogResult = DialogResult.OK; ok.Location = new Point(430, 430); ok.Size = new Size(85, 30);
            var cancel = Theme.MakeButton("취소", false); cancel.DialogResult = DialogResult.Cancel; cancel.Location = new Point(525, 430); cancel.Size = new Size(85, 30);
            ok.Click += (s, e) => SaveAll();
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
        }

        private static Label Note(string text, int y, int h = 36)
        {
            return new Label { Text = text, Location = new Point(12, y), Size = new Size(565, h), ForeColor = Color.DimGray };
        }

        private TabPage EnginePage()
        {
            var p = new TabPage("검색 엔진") { BackColor = Theme.Window };
            string cur = cfg.Get("Engine", "auto");
            engAuto.Text = "자동 — Everything이 설치되어 있으면 Everything 사용 (권장)";
            engEv.Text = "항상 Everything 사용";
            engBuiltin.Text = "231 자체 인덱스 사용 (Everything 없이 동작, NTFS 빠른 인덱스는 관리자 권한 필요)";
            engAuto.Location = new Point(14, 16); engEv.Location = new Point(14, 42); engBuiltin.Location = new Point(14, 68);
            engAuto.AutoSize = engEv.AutoSize = engBuiltin.AutoSize = true;
            (cur == "everything" ? engEv : cur == "builtin" ? engBuiltin : engAuto).Checked = true;
            p.Controls.AddRange(new Control[] { engAuto, engEv, engBuiltin });

            string exe = Everything.FindExe();
            bool running = Everything.Running;
            var st = new Label
            {
                Location = new Point(14, 104), Size = new Size(565, 40),
                ForeColor = running ? Theme.Ok : exe != null ? Theme.Warn : Theme.Bad,
                Text = running ? "● Everything 실행 중 — 연결 가능" + (exe != null ? "\n   " + exe : "")
                     : exe != null ? "● Everything 설치됨 (실행 중 아님 — 필요하면 자동으로 시작합니다)\n   " + exe
                     : "● Everything이 설치되어 있지 않습니다 (voidtools.com에서 무료로 받을 수 있습니다)"
            };
            p.Controls.Add(st);

            var open = Theme.MakeButton("Everything 열기", false); open.Location = new Point(14, 152); open.Size = new Size(130, 30);
            open.Click += (s, e) => { if (!Everything.Launch("")) MessageBox.Show(this, "Everything을 찾을 수 없습니다.", Text); };
            var reidx = Theme.MakeButton("Everything 인덱스 다시 만들기", false); reidx.Location = new Point(152, 152); reidx.Size = new Size(200, 30);
            reidx.Click += (s, e) =>
            {
                if (MessageBox.Show(this, "Everything의 인덱스를 처음부터 다시 만들까요?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes)
                    Everything.Launch("-reindex");
            };
            var dl = Theme.MakeButton("다운로드 페이지", false); dl.Location = new Point(360, 152); dl.Size = new Size(120, 30);
            dl.Click += (s, e) => { try { System.Diagnostics.Process.Start("https://www.voidtools.com/ko-kr/downloads/"); } catch { } };
            p.Controls.Add(open); p.Controls.Add(reidx); p.Controls.Add(dl);

            p.Controls.Add(new Label { Text = "한 표에 표시할 최대 결과 수:", Location = new Point(14, 200), AutoSize = true });
            maxResults.Location = new Point(200, 197); maxResults.Width = 100; maxResults.Minimum = 1000; maxResults.Maximum = 1000000;
            maxResults.Increment = 10000; maxResults.ThousandsSeparator = true;
            maxResults.Value = Math.Max(1000, Math.Min(1000000, cfg.GetInt("MaxResults", 50000)));
            p.Controls.Add(maxResults);

            p.Controls.Add(Note("Everything 엔진을 쓰면 검색할 드라이브·폴더·네트워크 드라이브(Z: 등)와 제외 항목은 Everything에서 설정합니다:\n" +
                "Everything 실행 → 도구 → 옵션 → 인덱스 (NTFS / 폴더 / 제외 목록).  이 프로그램은 관리자 권한 없이 실행됩니다.\n" +
                "다른 탭의 드라이브·폴더 설정은 '231 자체 인덱스'를 쓸 때만 적용됩니다 (제외 폴더·패턴은 두 엔진 모두 적용).", 240, 120));
            return p;
        }

        private TabPage NtfsPage()
        {
            var p = new TabPage("NTFS 드라이브");
            p.Controls.Add(new Label { Text = "인덱스할 NTFS 드라이브 (MFT 직접 읽기 + USN 저널 실시간 반영):", Location = new Point(12, 12), AutoSize = true });
            ntfsList.Location = new Point(12, 36); ntfsList.Size = new Size(565, 200); ntfsList.CheckOnClick = true;
            var inc = cfg.GetList("NtfsDrives");
            foreach (var d in Indexer.NtfsDrives())
            {
                string letter = d.Name.Substring(0, 2).ToUpperInvariant();
                string label = letter + "\\   " + SafeLabel(d) + "   (" + d.DriveType + ", " + (d.TotalSize / (1024.0 * 1024 * 1024)).ToString("0") + " GB)";
                ntfsLetters.Add(letter);
                ntfsList.Items.Add(label, inc.Contains(letter));
            }
            p.Controls.Add(ntfsList);
            autoNtfs.Text = "새로 연결된 NTFS 드라이브 자동 포함";
            autoNtfs.Checked = cfg.GetBool("NtfsAutoInclude", true);
            autoNtfs.Location = new Point(12, 246); autoNtfs.AutoSize = true;
            p.Controls.Add(autoNtfs);
            p.Controls.Add(Note(Indexer.IsAdmin
                ? "현재 관리자 권한으로 실행 중입니다. NTFS 드라이브는 MFT를 직접 읽어 수 초 안에 인덱싱되고, 파일 변경은 USN 저널로 즉시 반영됩니다."
                : "현재 일반 권한으로 실행 중입니다. NTFS 드라이브도 폴더 스캔 방식으로 인덱싱됩니다(느림). 빠른 인덱스·실시간 반영을 쓰려면 [파일] > [관리자 권한으로 다시 시작]을 선택하거나 [일반] 탭에서 '시작할 때 관리자 권한 요청'을 켜세요.",
                276, 60));
            p.Controls.Add(Note("FAT32/exFAT USB, 네트워크 드라이브 등은 [폴더] 탭에서 추가하세요.", 340, 22));
            return p;
        }

        private static string SafeLabel(DriveInfo d)
        {
            try { return string.IsNullOrEmpty(d.VolumeLabel) ? "로컬 디스크" : d.VolumeLabel; } catch { return ""; }
        }

        private TabPage FolderPage()
        {
            var p = new TabPage("폴더");
            p.Controls.Add(new Label { Text = "인덱스할 폴더 (NTFS가 아닌 드라이브, 네트워크 폴더 등):", Location = new Point(12, 12), AutoSize = true });
            folderList.Location = new Point(12, 36); folderList.Size = new Size(470, 210);
            foreach (var f in cfg.GetList("Folders")) folderList.Items.Add(f);
            p.Controls.Add(folderList);
            var add = new Button { Text = "추가...", Location = new Point(492, 36), Size = new Size(85, 28) };
            var rem = new Button { Text = "제거", Location = new Point(492, 70), Size = new Size(85, 28) };
            add.Click += (s, e) => AddFolder(folderList);
            rem.Click += (s, e) => { if (folderList.SelectedIndex >= 0) folderList.Items.RemoveAt(folderList.SelectedIndex); };
            var net = new Button { Text = "네트워크...", Location = new Point(492, 110), Size = new Size(85, 28) };
            new ToolTip().SetToolTip(net, "연결된 네트워크 드라이브(Z: 등) 추가");
            net.Click += (s, e) => ShowNetMenu(net);
            var typed = new Button { Text = "경로 입력...", Location = new Point(492, 144), Size = new Size(85, 28) };
            typed.Click += (s, e) => AddTyped();
            p.Controls.Add(add); p.Controls.Add(rem); p.Controls.Add(net); p.Controls.Add(typed);
            watch.Text = "폴더 변경 실시간 감시 (변경되면 자동으로 다시 스캔)";
            watch.Checked = cfg.GetBool("WatchFolders", true);
            watch.Location = new Point(12, 258); watch.AutoSize = true;
            p.Controls.Add(watch);
            p.Controls.Add(new Label { Text = "주기적으로 다시 스캔 (분, 0 = 안 함):", Location = new Point(12, 290), AutoSize = true });
            rescan.Location = new Point(250, 287); rescan.Width = 80; rescan.Minimum = 0; rescan.Maximum = 1440;
            rescan.Value = Math.Max(0, Math.Min(1440, cfg.GetInt("RescanMinutes", 60)));
            p.Controls.Add(rescan);
            p.Controls.Add(Note("NTFS 드라이브 안의 폴더는 이미 드라이브 전체가 인덱싱되므로 따로 추가하지 않아도 됩니다.\n" +
                "네트워크 드라이브(Z: 등)는 [네트워크...] 또는 [경로 입력...]으로 추가하세요.", 318, 50));
            return p;
        }

        private void AddPath(string path)
        {
            path = (path ?? "").Trim().Trim('"');
            if (path.Length == 0) return;
            if (path.Length == 2 && path[1] == ':') path += "\\";
            if (path.Length > 3) path = path.TrimEnd('\\');
            if (folderList.Items.Cast<string>().Any(x => x.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
            folderList.Items.Add(path);
            folderList.SelectedItem = path;
        }

        private void ShowNetMenu(Control anchor)
        {
            var menu = new ContextMenuStrip();
            var drives = NetDrives.List();
            foreach (var d in drives)
            {
                string root = d.Key + "\\";
                string label = d.Key + "\\" + (d.Value.Length > 0 ? "   (" + d.Value + ")" : "");
                menu.Items.Add(label, null, (s, e) => AddPath(root));
            }
            if (drives.Count == 0) menu.Items.Add(new ToolStripMenuItem("연결된 네트워크 드라이브가 없습니다") { Enabled = false });
            menu.Show(anchor, new Point(0, anchor.Height));
        }

        private void AddTyped()
        {
            using (var f = new Form { Text = "경로 입력", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                                      ClientSize = new Size(440, 110), MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, Font = Font })
            {
                var lbl = new Label { Text = "인덱스할 경로 (예: Z:\\, Z:\\자료, \\\\server\\share):", Location = new Point(12, 12), AutoSize = true };
                var tb = new TextBox { Location = new Point(12, 36), Width = 414 };
                var ok = new Button { Text = "추가", DialogResult = DialogResult.OK, Location = new Point(250, 72), Size = new Size(85, 28) };
                var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Location = new Point(341, 72), Size = new Size(85, 28) };
                f.Controls.AddRange(new Control[] { lbl, tb, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                if (f.ShowDialog(this) == DialogResult.OK) AddPath(tb.Text);
            }
        }

        private void AddFolder(ListBox list)
        {
            using (var dlg = new FolderBrowserDialog { Description = "폴더를 선택하세요", ShowNewFolderButton = false })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string path = dlg.SelectedPath;
                if (path.Length > 3) path = path.TrimEnd('\\');
                if (list.Items.Cast<string>().Any(x => x.Equals(path, StringComparison.OrdinalIgnoreCase))) return;
                list.Items.Add(path);
            }
        }

        private TabPage ExcludePage()
        {
            var p = new TabPage("제외");
            p.Controls.Add(new Label { Text = "결과에서 제외할 폴더 (하위 폴더 포함):", Location = new Point(12, 12), AutoSize = true });
            excludeList.Location = new Point(12, 36); excludeList.Size = new Size(470, 190);
            foreach (var f in cfg.GetList("ExcludeFolders")) excludeList.Items.Add(f);
            p.Controls.Add(excludeList);
            var add = new Button { Text = "추가...", Location = new Point(492, 36), Size = new Size(85, 28) };
            var rem = new Button { Text = "제거", Location = new Point(492, 70), Size = new Size(85, 28) };
            add.Click += (s, e) => AddFolder(excludeList);
            rem.Click += (s, e) => { if (excludeList.SelectedIndex >= 0) excludeList.Items.RemoveAt(excludeList.SelectedIndex); };
            p.Controls.Add(add); p.Controls.Add(rem);
            exHidden.Text = "숨김 파일·시스템 파일 제외";
            exHidden.Checked = cfg.GetBool("ExcludeHidden", true);
            exHidden.Location = new Point(12, 238); exHidden.AutoSize = true;
            p.Controls.Add(exHidden);
            p.Controls.Add(new Label { Text = "제외할 파일 이름 패턴 (; 로 구분, 예: ~$*;*.tmp;Thumbs.db):", Location = new Point(12, 272), AutoSize = true });
            exPatterns.Location = new Point(12, 294); exPatterns.Width = 565;
            exPatterns.Text = cfg.Get("ExcludePatterns", "~$*;*.tmp");
            p.Controls.Add(exPatterns);
            return p;
        }

        private TabPage TypePage()
        {
            var p = new TabPage("파일 종류");
            p.Controls.Add(new Label { Text = "'문서' 종류로 볼 확장자 (; 로 구분):", Location = new Point(12, 12), AutoSize = true });
            docExt.Location = new Point(12, 34); docExt.Size = new Size(565, 60); docExt.Multiline = true;
            docExt.Text = cfg.Get("DocExt", Settings.DefaultDocExt);
            p.Controls.Add(docExt);
            var reset = new Button { Text = "기본값", Location = new Point(492, 98), Size = new Size(85, 26) };
            reset.Click += (s, e) => docExt.Text = Settings.DefaultDocExt;
            p.Controls.Add(reset);
            p.Controls.Add(new Label { Text = "'사용자 지정 확장자' 종류 (; 로 구분, 예: dwg;stp;igs):", Location = new Point(12, 136), AutoSize = true });
            customExt.Location = new Point(12, 158); customExt.Width = 565;
            customExt.Text = cfg.Get("CustomExt", "");
            p.Controls.Add(customExt);
            hideEmpty.Text = "검색어가 비어 있으면 결과를 표시하지 않음";
            hideEmpty.Checked = cfg.GetBool("HideWhenEmpty", false);
            hideEmpty.Location = new Point(12, 200); hideEmpty.AutoSize = true;
            p.Controls.Add(hideEmpty);
            p.Controls.Add(Note("파일 종류는 검색창 오른쪽 목록에서 고르며, 문서(노란색) 표에만 적용됩니다. 폴더(파란색) 표는 항상 모든 폴더를 보여줍니다.", 236, 40));
            return p;
        }

        private TabPage GeneralPage()
        {
            var p = new TabPage("일반");
            runAdmin.Text = "시작할 때 관리자 권한 요청 (NTFS 빠른 인덱스·실시간 반영에 필요)";
            runAdmin.Checked = cfg.GetBool("RunAsAdmin", true);
            runAdmin.Location = new Point(12, 16); runAdmin.AutoSize = true;
            p.Controls.Add(runAdmin);
            if (Indexer.IsAdmin && !NetDrives.LinkedConnectionsEnabled())
            {
                var link = new Button { Text = "관리자 모드에서도 네트워크 드라이브 문자(Z: 등) 보이게 설정...", Location = new Point(12, 290), Size = new Size(420, 30) };
                link.Click += (s, e) =>
                {
                    if (MessageBox.Show(this,
                        "Windows 설정(EnableLinkedConnections)을 켜서, 관리자 권한 프로그램에서도 연결된 네트워크 드라이브 문자가 보이게 합니다.\n" +
                        "231 File Finder는 이 설정 없이도 저장된 네트워크 드라이브를 찾아 검색하지만, 임시로 연결한 드라이브까지 쓰려면 필요합니다.\n\n" +
                        "적용하려면 PC를 다시 시작해야 합니다. 설정할까요?", "231 File Finder", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    try { NetDrives.EnableLinkedConnections(); link.Enabled = false; link.Text = "설정됨 — PC를 다시 시작하면 적용됩니다"; }
                    catch (Exception ex) { MessageBox.Show(this, "설정하지 못했습니다: " + ex.Message, "231 File Finder"); }
                };
                p.Controls.Add(link);
            }
            p.Controls.Add(Note("설정은 다음 위치에 저장되어 다음 실행 때도 그대로 유지됩니다:\n" + Settings.FilePath +
                "\n\n인덱스 파일:\n" + Indexer.DbPath, 52, 110));
            p.Controls.Add(Note("231 File Finder  버전 " + MainForm.Version + "  ·  제작자: " + MainForm.Author, 330, 22));
            return p;
        }

        private void SaveAll()
        {
            var oldNtfs = string.Join("|", cfg.GetList("NtfsDrives"));
            var oldFolders = string.Join("|", cfg.GetList("Folders"));
            bool oldWatch = cfg.GetBool("WatchFolders", true);

            var inc = cfg.GetList("NtfsDrives").Where(l => !ntfsLetters.Contains(l)).ToList(); // keep disconnected drives
            for (int i = 0; i < ntfsLetters.Count; i++) if (ntfsList.GetItemChecked(i)) inc.Add(ntfsLetters[i]);
            cfg.SetList("NtfsDrives", inc);
            cfg.SetBool("NtfsAutoInclude", autoNtfs.Checked);
            cfg.SetList("Folders", folderList.Items.Cast<string>());
            cfg.SetBool("WatchFolders", watch.Checked);
            cfg.SetInt("RescanMinutes", (int)rescan.Value);
            cfg.SetList("ExcludeFolders", excludeList.Items.Cast<string>());
            cfg.SetBool("ExcludeHidden", exHidden.Checked);
            cfg.Set("ExcludePatterns", exPatterns.Text.Trim());
            cfg.Set("DocExt", docExt.Text.Replace("\r", "").Replace("\n", ";").Trim());
            cfg.Set("CustomExt", customExt.Text.Trim());
            cfg.SetBool("HideWhenEmpty", hideEmpty.Checked);
            cfg.SetBool("RunAsAdmin", runAdmin.Checked);

            string engine = engEv.Checked ? "everything" : engBuiltin.Checked ? "builtin" : "auto";
            EngineChanged = engine != cfg.Get("Engine", "auto");
            cfg.Set("Engine", engine);
            cfg.SetInt("MaxResults", (int)maxResults.Value);

            IndexChanged = oldNtfs != string.Join("|", inc) || oldFolders != string.Join("|", cfg.GetList("Folders")) || oldWatch != watch.Checked;
        }
    }
}
