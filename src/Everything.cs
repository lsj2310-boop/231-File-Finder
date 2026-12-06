using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FileFinder231
{
    /// <summary>
    /// Client for the Everything (voidtools) search engine through its IPC window
    /// (EVERYTHING_TASKBAR_NOTIFICATION, WM_COPYDATA, EVERYTHING_IPC_COPYDATA_QUERY2W).
    /// Everything keeps the index (NTFS, folders, network drives) — this program only asks it.
    /// </summary>
    internal static class Everything
    {
        private const string WndClass = "EVERYTHING_TASKBAR_NOTIFICATION";
        private const int WM_COPYDATA = 0x004A;
        private const uint COPYDATA_QUERY2W = 18;

        public const uint FLAG_MATCHCASE = 1, FLAG_MATCHPATH = 4, FLAG_REGEX = 8;
        private const uint REQ_NAME = 0x1, REQ_PATH = 0x2, REQ_FULL = 0x4, REQ_EXT = 0x8, REQ_SIZE = 0x10,
                           REQ_DATE_CREATED = 0x20, REQ_DATE_MODIFIED = 0x40;
        private const uint ITEM_FOLDER = 0x1, ITEM_DRIVE = 0x2;

        [StructLayout(LayoutKind.Sequential)]
        private struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x, y; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint ms, uint mask);
        [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint msg, uint action, IntPtr p);

        public static IntPtr Window { get { try { return FindWindow(WndClass, null); } catch { return IntPtr.Zero; } } }
        public static bool Running { get { return Window != IntPtr.Zero; } }

        // ------------------------------------------------------------------ install / launch

        public static string FindExe()
        {
            var cands = new List<string>();
            try
            {
                foreach (var p in Process.GetProcessesByName("Everything"))
                    try { cands.Add(p.MainModule.FileName); } catch { }
            }
            catch { }
            foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
                foreach (var key in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Everything",
                                            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Everything" })
                {
                    try
                    {
                        using (var k = root.OpenSubKey(key))
                        {
                            if (k == null) continue;
                            var loc = k.GetValue("InstallLocation") as string;
                            if (!string.IsNullOrEmpty(loc)) cands.Add(Path.Combine(loc.Trim('"'), "Everything.exe"));
                            var icon = k.GetValue("DisplayIcon") as string;
                            if (!string.IsNullOrEmpty(icon)) cands.Add(icon.Split(',')[0].Trim('"'));
                            var un = k.GetValue("UninstallString") as string;
                            if (!string.IsNullOrEmpty(un)) cands.Add(Path.Combine(Path.GetDirectoryName(un.Trim('"')) ?? "", "Everything.exe"));
                        }
                    }
                    catch { }
                }
            foreach (var env in new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)" })
            {
                var pf = Environment.GetEnvironmentVariable(env);
                if (!string.IsNullOrEmpty(pf)) cands.Add(Path.Combine(pf, "Everything", "Everything.exe"));
            }
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Everything", "Everything.exe"));
            try { cands.Add(Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Everything.exe")); } catch { }
            foreach (var c in cands)
                try { if (!string.IsNullOrEmpty(c) && File.Exists(c) && Path.GetFileName(c).Equals("Everything.exe", StringComparison.OrdinalIgnoreCase)) return c; } catch { }
            return null;
        }

        public static bool Available { get { return Running || FindExe() != null; } }

        public static bool Launch(string args)
        {
            string exe = FindExe();
            if (exe == null) return false;
            try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }); return true; }
            catch { return false; }
        }

        // ------------------------------------------------------------------ query

        public sealed class Item { public string Name, Path; public long Time; public bool Folder; }
        public sealed class Reply { public int Total; public List<Item> Items = new List<Item>(); public uint SortType; public string Error; }

        private sealed class ReplyWindow : NativeWindow
        {
            public uint Id;
            public byte[] Data;
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_COPYDATA)
                {
                    var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                    if ((uint)cds.dwData.ToInt64() == Id && cds.cbData > 0)
                    {
                        var d = new byte[cds.cbData];
                        Marshal.Copy(cds.lpData, d, 0, cds.cbData);
                        Data = d;
                    }
                    m.Result = (IntPtr)1;
                    return;
                }
                base.WndProc(ref m);
            }
        }

        private static int seq = 0x231;

        /// <summary>Runs one query on the calling thread (any thread). sort: Everything sort type (1 = name asc ...).</summary>
        public static Reply Query(string search, uint searchFlags, uint sort, uint maxResults, int timeoutMs, Func<bool> cancelled)
        {
            var reply = new Reply();
            IntPtr ev = Window;
            if (ev == IntPtr.Zero) { reply.Error = "Everything이 실행 중이 아닙니다."; return reply; }

            var win = new ReplyWindow { Id = (uint)Interlocked.Increment(ref seq) };
            IntPtr buf = IntPtr.Zero;
            try
            {
                win.CreateHandle(new CreateParams { Caption = "231FF_IPC", Parent = new IntPtr(-3) }); // message-only window
                try { ChangeWindowMessageFilterEx(win.Handle, WM_COPYDATA, 1, IntPtr.Zero); } catch { }

                byte[] text = Encoding.Unicode.GetBytes((search ?? "") + "\0");
                var q = new byte[28 + text.Length];
                BitConverter.GetBytes((uint)win.Handle.ToInt64()).CopyTo(q, 0);   // reply_hwnd (DWORD)
                BitConverter.GetBytes(win.Id).CopyTo(q, 4);                          // reply_copydata_message
                BitConverter.GetBytes(searchFlags).CopyTo(q, 8);
                BitConverter.GetBytes(0u).CopyTo(q, 12);                             // offset
                BitConverter.GetBytes(maxResults).CopyTo(q, 16);
                BitConverter.GetBytes(REQ_NAME | REQ_PATH | REQ_DATE_MODIFIED).CopyTo(q, 20);
                BitConverter.GetBytes(sort).CopyTo(q, 24);
                Buffer.BlockCopy(text, 0, q, 28, text.Length);

                buf = Marshal.AllocHGlobal(q.Length);
                Marshal.Copy(q, 0, buf, q.Length);
                var cds = new COPYDATASTRUCT { dwData = (IntPtr)COPYDATA_QUERY2W, cbData = q.Length, lpData = buf };
                IntPtr res;
                // SMTO_NORMAL | SMTO_ABORTIFHUNG: keeps processing incoming sent messages (the reply) while waiting
                IntPtr ok = SendMessageTimeout(ev, WM_COPYDATA, win.Handle, ref cds, 0x0002, (uint)timeoutMs, out res);
                if (ok == IntPtr.Zero || res == IntPtr.Zero)
                {
                    if (win.Data == null) { reply.Error = "Everything이 응답하지 않습니다."; return reply; }
                }
                var sw = Stopwatch.StartNew();
                while (win.Data == null && sw.ElapsedMilliseconds < timeoutMs)
                {
                    if (cancelled != null && cancelled()) { reply.Error = "취소"; return reply; }
                    MSG m;
                    while (PeekMessage(out m, IntPtr.Zero, 0, 0, 1))
                    {
                        TranslateMessage(ref m);
                        DispatchMessage(ref m);
                    }
                    if (win.Data != null) break;
                    MsgWaitForMultipleObjects(0, null, false, 25, 0x04FF);
                }
                if (win.Data == null) { reply.Error = "Everything 응답 시간 초과"; return reply; }
                Parse(win.Data, reply);
            }
            catch (Exception ex) { reply.Error = ex.Message; }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                try { win.DestroyHandle(); } catch { }
            }
            return reply;
        }

        /// <summary>Parses EVERYTHING_IPC_LIST2.</summary>
        public static void Parse(byte[] d, Reply reply)
        {
            if (d.Length < 20) { reply.Error = "IPC 응답 길이 오류"; return; }
            reply.Total = (int)Math.Min(int.MaxValue, BitConverter.ToUInt32(d, 0));
            int num = (int)BitConverter.ToUInt32(d, 4);
            uint req = BitConverter.ToUInt32(d, 12);
            reply.SortType = BitConverter.ToUInt32(d, 16);
            for (int i = 0; i < num; i++)
            {
                int ip = 20 + i * 8;
                if (ip + 8 > d.Length) break;
                uint flags = BitConverter.ToUInt32(d, ip);
                int p = (int)BitConverter.ToUInt32(d, ip + 4);
                if (p <= 0 || p >= d.Length) continue;
                var it = new Item { Folder = (flags & ITEM_FOLDER) != 0 };
                if ((flags & ITEM_DRIVE) != 0) continue;
                try
                {
                    if ((req & REQ_NAME) != 0) it.Name = Str(d, ref p);
                    if ((req & REQ_PATH) != 0) it.Path = Str(d, ref p);
                    if ((req & REQ_FULL) != 0) Str(d, ref p);
                    if ((req & REQ_EXT) != 0) Str(d, ref p);
                    if ((req & REQ_SIZE) != 0) p += 8;
                    if ((req & REQ_DATE_CREATED) != 0) p += 8;
                    if ((req & REQ_DATE_MODIFIED) != 0 && p + 8 <= d.Length) { it.Time = BitConverter.ToInt64(d, p); p += 8; }
                }
                catch { continue; }
                if (it.Name == null) continue;
                reply.Items.Add(it);
            }
        }

        private static string Str(byte[] d, ref int p)
        {
            int len = (int)BitConverter.ToUInt32(d, p);
            p += 4;
            if (len < 0 || p + len * 2 > d.Length) throw new InvalidDataException();
            string s = Encoding.Unicode.GetString(d, p, len * 2);
            p += (len + 1) * 2;
            return s;
        }

        public static uint SortCode(SortMode m)
        {
            switch (m)
            {
                case SortMode.NameAsc: return 1;
                case SortMode.NameDesc: return 2;
                case SortMode.PathAsc: return 3;
                case SortMode.PathDesc: return 4;
                case SortMode.TypeAsc: return 7;    // extension
                case SortMode.TypeDesc: return 8;
                case SortMode.DateAsc: return 13;
                default: return 14;                 // date modified desc
            }
        }
    }

    /// <summary>Turns Everything replies into the program's result model (PathCache + item ids).</summary>
    internal static class EverythingSearch
    {
        public sealed class Result
        {
            public SearchResult R = new SearchResult();
            public int DocTotal, FolderTotal;
            public string Error;
        }

        private static string Quote(string s) { return s.IndexOf(' ') >= 0 || s.IndexOf('|') >= 0 ? "\"" + s + "\"" : s; }

        /// <summary>Builds an Everything search string from the 231 options.</summary>
        public static string BuildQuery(string kind, SearchOptions o, IEnumerable<string> exts, string folderScope)
        {
            var sb = new StringBuilder(kind);
            if (exts != null)
            {
                var list = exts.Where(x => x.Length > 0).ToList();
                if (list.Count > 0) sb.Append(" ext:").Append(string.Join(";", list));
            }
            if (!string.IsNullOrEmpty(folderScope))
            {
                string f = folderScope.TrimEnd('\\') + "\\";
                sb.Append(" \"").Append(f).Append('"');
            }
            string q = (o.Text ?? "").Trim();
            if (q.Length > 0)
            {
                if (o.Regex) sb.Append(" regex:").Append(q.IndexOf(' ') >= 0 ? "\"" + q.Replace("\"", "") + "\"" : q);
                else sb.Append(" <").Append(q).Append('>');
            }
            foreach (var ex in o.ExcludeFolders)
            {
                string f = ex.Trim().TrimEnd('\\');
                if (f.Length > 0) sb.Append(" !\"").Append(f).Append("\\\"");
            }
            foreach (var pat in o.ExcludePatternText) sb.Append(" !").Append(Quote(pat));
            return sb.ToString();
        }

        public static uint Flags(SearchOptions o)
        {
            return (o.MatchCase ? Everything.FLAG_MATCHCASE : 0) | (o.MatchPath ? Everything.FLAG_MATCHPATH : 0);
        }

        private sealed class Builder
        {
            public readonly IndexSource Src = new IndexSource(IndexSource.KIND_FOLDER, "");
            private readonly Dictionary<string, int> dirs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public Builder()
            {
                Src.Ensure(1024);
                Src.Names[0] = ""; Src.Parent[0] = -1; Src.Flags[0] = IndexSource.F_USE | IndexSource.F_DIR;
                Src.Count = 1;
            }
            /// <summary>Directory record for a path; builds the parent chain so every folder has a name and a location.</summary>
            private int Dir(string path)
            {
                if (path == null) path = "";
                if (path.Length == 2 && path[1] == ':') path += "\\";
                if (path.Length > 3 && path.EndsWith("\\")) path = path.TrimEnd('\\');
                int r;
                if (dirs.TryGetValue(path, out r)) return r;
                int parent = 0; string name = path;
                bool driveRoot = path.Length == 3 && path[1] == ':';
                int sep = path.StartsWith("\\\\") ? path.IndexOf('\\', 2) : -1;
                bool uncRoot = path.StartsWith("\\\\") && (sep < 0 || path.IndexOf('\\', sep + 1) < 0);
                int cut = path.LastIndexOf('\\');
                if (!driveRoot && !uncRoot && cut > 0)
                {
                    string up = path.Substring(0, cut);
                    if (up.Length == 2 && up[1] == ':') up += "\\";
                    parent = Dir(up);
                    name = path.Substring(cut + 1);
                }
                r = Add(name, parent, IndexSource.F_USE | IndexSource.F_DIR, 0);
                dirs[path] = r;
                return r;
            }
            private int Add(string name, int parent, byte flags, long t)
            {
                Src.Ensure(Src.Count + 1);
                int r = Src.Count++;
                Src.Names[r] = name; Src.Parent[r] = parent; Src.Flags[r] = flags; Src.MTime[r] = t;
                return r;
            }
            public long Item(Everything.Item it)
            {
                byte f = IndexSource.F_USE;
                if (it.Folder) f |= IndexSource.F_DIR;
                return Add(it.Name, Dir(it.Path), f, it.Time);
            }
        }

        public static Result Run(SearchOptions o, HashSet<string> typeExts, SortMode docSort, SortMode folderSort,
                                 bool wantDocs, bool wantFolders, uint max, Func<bool> cancelled)
        {
            var res = new Result();
            var sw = Stopwatch.StartNew();
            var b = new Builder();
            var files = new List<long>();
            var folders = new List<long>();
            uint flags = Flags(o);
            if (wantDocs)
            {
                var r = Everything.Query(BuildQuery("file:", o, typeExts, null), flags, Everything.SortCode(docSort), max, 30000, cancelled);
                if (r.Error != null) { res.Error = r.Error; return res; }
                res.DocTotal = r.Total;
                foreach (var it in r.Items) if (!it.Folder) files.Add(b.Item(it));
            }
            if (cancelled()) return null;
            if (wantFolders)
            {
                var r = Everything.Query(BuildQuery("folder:", o, null, null), flags, Everything.SortCode(folderSort), max, 30000, cancelled);
                if (r.Error != null) { res.Error = r.Error; return res; }
                res.FolderTotal = r.Total;
                foreach (var it in r.Items) if (it.Folder) folders.Add(b.Item(it));
            }
            res.R.Paths = new PathCache(new List<IndexSource> { b.Src });
            res.R.Files = files.ToArray();
            res.R.Dirs = folders.ToArray();
            res.R.Ms = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        /// <summary>Candidate documents for content search.</summary>
        public static SearchResult Candidates(SearchOptions o, IEnumerable<string> exts, string folderScope, Func<bool> cancelled)
        {
            var b = new Builder();
            var r = Everything.Query(BuildQuery("file:", o, exts, folderScope), Flags(o), 14, 0xFFFFFFFF, 120000, cancelled);
            var res = new SearchResult();
            if (r.Error != null) { res.Error = r.Error; return res; }
            var files = new List<long>();
            foreach (var it in r.Items) if (!it.Folder) files.Add(b.Item(it));
            res.Paths = new PathCache(new List<IndexSource> { b.Src });
            res.Files = files.ToArray();
            return res;
        }
    }
}
