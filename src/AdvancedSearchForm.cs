using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace FileFinder231
{
    /// <summary>고급 검색: search inside document contents (with name / folder / type / date conditions).</summary>
    internal sealed class AdvancedSearchForm : Form
    {
        private readonly Settings cfg;
        private readonly TextBox content = new TextBox();
        private readonly RadioButton rAll = new RadioButton(), rPhrase = new RadioButton(), rAny = new RadioButton();
        private readonly CheckBox matchCase = new CheckBox();
        private readonly TextBox nameBox = new TextBox();
        private readonly TextBox folderBox = new TextBox();
        private readonly CheckBox[] typeChecks;
        private readonly DateTimePicker from = new DateTimePicker(), to = new DateTimePicker();
        private readonly NumericUpDown maxMb = new NumericUpDown();

        private static readonly string[][] Types =
        {
            new[] { "한글", "hwp;hwpx" },
            new[] { "Word", "doc;docx;docm;dot;dotx;rtf;odt" },
            new[] { "Excel", "xls;xlsx;xlsm;xlt;xltx;csv;ods" },
            new[] { "PowerPoint", "ppt;pptx;pptm;pps;ppsx;pot;potx;odp" },
            new[] { "PDF", "pdf" },
            new[] { "텍스트·기타", "txt;log;md;xml;json;ini;cfg;htm;html;tsv;sql;cs;py;java;js;bat;srt;smi" },
        };

        public ContentQuery Query { get; private set; }

        public AdvancedSearchForm(Settings cfg, string currentName)
        {
            this.cfg = cfg;
            Text = "고급 검색 - 파일 내용 검색";
            Theme.StyleDialog(this);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(560, 430);
            int y = 14;

            Controls.Add(new Label { Text = "찾을 내용 (파일 속 문구):", Location = new Point(14, y), AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
            y += 22;
            content.Location = new Point(14, y); content.Width = 530; content.Font = new Font("맑은 고딕", 11f);
            content.Text = cfg.Get("AdvContent", "");
            Controls.Add(content);
            y += 34;
            rAll.Text = "모든 단어 포함"; rPhrase.Text = "정확한 문구"; rAny.Text = "단어 중 하나라도";
            rAll.Location = new Point(14, y); rPhrase.Location = new Point(140, y); rAny.Location = new Point(250, y);
            rAll.AutoSize = rPhrase.AutoSize = rAny.AutoSize = true;
            int mode = cfg.GetInt("AdvMode", 0);
            (mode == 1 ? rPhrase : mode == 2 ? rAny : rAll).Checked = true;
            matchCase.Text = "대소문자 구분"; matchCase.AutoSize = true; matchCase.Location = new Point(400, y);
            matchCase.Checked = cfg.GetBool("AdvCase", false);
            Controls.AddRange(new Control[] { rAll, rPhrase, rAny, matchCase });
            y += 26;
            Controls.Add(new Label
            {
                Text = "띄어쓰기·줄바꿈은 무시하고 비교합니다 (예: '주간보고' = '주간 보고').",
                Location = new Point(14, y), AutoSize = true, ForeColor = Color.DimGray
            });
            y += 32;

            Controls.Add(new Label { Text = "파일 이름 조건 (선택, 기본 검색과 같은 문법):", Location = new Point(14, y), AutoSize = true });
            y += 22;
            nameBox.Location = new Point(14, y); nameBox.Width = 530; nameBox.Text = currentName ?? "";
            Controls.Add(nameBox);
            y += 32;

            Controls.Add(new Label { Text = "검색 위치 (선택, 비우면 인덱스된 전체):", Location = new Point(14, y), AutoSize = true });
            y += 22;
            folderBox.Location = new Point(14, y); folderBox.Width = 440; folderBox.Text = cfg.Get("AdvFolder", "");
            var browse = Theme.MakeButton("찾아보기...", false); browse.Location = new Point(460, y - 2); browse.Size = new Size(84, 27);
            browse.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { Description = "내용을 검색할 폴더를 선택하세요", ShowNewFolderButton = false })
                {
                    if (folderBox.Text.Length > 0) dlg.SelectedPath = folderBox.Text;
                    if (dlg.ShowDialog(this) == DialogResult.OK) folderBox.Text = dlg.SelectedPath;
                }
            };
            Controls.Add(folderBox); Controls.Add(browse);
            y += 34;

            var typeBox = new GroupBox { Text = "파일 종류", Location = new Point(14, y), Size = new Size(530, 54) };
            var saved = cfg.Get("AdvTypes", "0,1,2,3,4,5").Split(',');
            typeChecks = new CheckBox[Types.Length];
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(4, 2, 0, 0) };
            for (int i = 0; i < Types.Length; i++)
            {
                typeChecks[i] = new CheckBox
                {
                    Text = Types[i][0], AutoSize = true, Margin = new Padding(3, 3, 14, 3),
                    Checked = saved.Contains(i.ToString())
                };
                flow.Controls.Add(typeChecks[i]);
            }
            typeBox.Controls.Add(flow);
            Controls.Add(typeBox);
            y += 64;

            Controls.Add(new Label { Text = "수정날짜:", Location = new Point(14, y + 4), AutoSize = true });
            from.Format = to.Format = DateTimePickerFormat.Custom;
            from.CustomFormat = to.CustomFormat = "yyyy-MM-dd";
            from.ShowCheckBox = to.ShowCheckBox = true;
            from.Location = new Point(90, y); from.Width = 130;
            to.Location = new Point(250, y); to.Width = 130;
            from.Value = DateTime.Today.AddYears(-1); to.Value = DateTime.Today;
            from.Checked = false; to.Checked = false;
            Controls.Add(from);
            Controls.Add(new Label { Text = "~", Location = new Point(230, y + 4), AutoSize = true });
            Controls.Add(to);
            y += 36;

            Controls.Add(new Label { Text = "이 크기보다 큰 파일은 건너뜀 (MB):", Location = new Point(14, y + 3), AutoSize = true });
            maxMb.Location = new Point(250, y); maxMb.Width = 80; maxMb.Minimum = 1; maxMb.Maximum = 2000;
            maxMb.Value = Math.Max(1, Math.Min(2000, cfg.GetInt("AdvMaxMb", 50)));
            Controls.Add(maxMb);

            var ok = Theme.MakeButton("검색 시작", true); ok.Location = new Point(360, 386); ok.Size = new Size(90, 32);
            var cancel = Theme.MakeButton("닫기", false); cancel.DialogResult = DialogResult.Cancel; cancel.Location = new Point(456, 386); cancel.Size = new Size(88, 32);
            ok.Click += Ok_Click;
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
            Shown += (s, e) => { content.Focus(); content.SelectAll(); };
        }

        private void Ok_Click(object sender, EventArgs e)
        {
            if (content.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "찾을 내용을 입력하세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                content.Focus();
                return;
            }
            var q = new ContentQuery
            {
                Text = content.Text.Trim(),
                Mode = rPhrase.Checked ? 1 : rAny.Checked ? 2 : 0,
                MatchCase = matchCase.Checked,
                NameFilter = nameBox.Text.Trim(),
                Folder = folderBox.Text.Trim(),
                MaxBytes = (long)maxMb.Value * 1024 * 1024
            };
            for (int i = 0; i < Types.Length; i++)
                if (typeChecks[i].Checked) foreach (var x in Types[i][1].Split(';')) q.Exts.Add(x);
            if (q.Exts.Count == 0)
            {
                MessageBox.Show(this, "파일 종류를 하나 이상 선택하세요.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (from.Checked) q.FromFt = from.Value.Date.ToFileTime();
            if (to.Checked) q.ToFt = to.Value.Date.AddDays(1).ToFileTime();

            cfg.Set("AdvContent", q.Text);
            cfg.SetInt("AdvMode", q.Mode);
            cfg.SetBool("AdvCase", q.MatchCase);
            cfg.Set("AdvFolder", q.Folder);
            cfg.Set("AdvTypes", string.Join(",", Enumerable.Range(0, Types.Length).Where(i => typeChecks[i].Checked)));
            cfg.SetInt("AdvMaxMb", (int)maxMb.Value);
            cfg.Save();
            Query = q;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
