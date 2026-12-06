using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace FileFinder231
{
    /// <summary>
    /// Builds and maintains the file index:
    ///  - NTFS volumes: MFT read + USN change journal (real-time), needs admin rights
    ///  - Folders (and NTFS drives without admin rights): directory scan + FileSystemWatcher + periodic rescan
    ///  - Index is saved to disk and caught up from the USN journal at next start
    /// </summary>
    internal sealed class Indexer
    {
        public readonly ReaderWriterLockSlim Lock = new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion);
        private List<IndexSource> sources = new List<IndexSource>();
        private long changeStamp;
        private readonly object statusLock = new object();
        private readonly Dictionary<string, string> status = new Dictionary<string, string>();
        private readonly Dictionary<string, FileSystemWatcher> watchers = new Dictionary<string, FileSystemWatcher>();
        private readonly Dictionary<string, DateTime> dirty = new Dictionary<string, DateTime>();
        private readonly HashSet<string> building = new HashSet<string>();
        private System.Threading.Timer maintTimer;
        private readonly Dictionary<string, KeyValuePair<SourceDef, DateTime>> failed = new Dictionary<string, KeyValuePair<SourceDef, DateTime>>();
        private Settings cfg;
        private volatile bool stopping;

        public event Action StatusChanged;
        public event Action IndexChanged;

        public static readonly bool IsAdmin = CheckAdmin();
        public static string DbPath { get { return Path.Combine(Settings.LocalDir, "index.dat"); } }

        public long ChangeStamp { get { return Interlocked.Read(ref changeStamp); } }

        public List<IndexSource> Snapshot()
        {
            Lock.EnterReadLock();
            try { return sources.Where(s => s.Ready).ToList(); }
            finally { Lock.ExitReadLock(); }
        }

        private static bool CheckAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        private void Touch()
        {
            Interlocked.Increment(ref changeStamp);
            var h = IndexChanged; if (h != null) h();
        }

        private void SetStatus(string key, string text)
        {
            lock (statusLock)
            {
                if (text == null) status.Remove(key); else status[key] = text;
            }
            var h = StatusChanged; if (h != null) h();
        }

        public string StatusText
        {
            get
            {
                lock (statusLock)
                {
                    if (status.Count > 0) return string.Join("  |  ", status.Values);
                }
                var snap = Snapshot();
                long total = 0;
                foreach (var s in snap)
                    for (int i = 0; i < s.Count; i++)
                        if ((s.Flags[i] & IndexSource.F_USE) != 0 && (s.Flags[i] & IndexSource.F_META) == 0) total++;
                int live = snap.Count(s => s.Kind == IndexSource.KIND_NTFS);
                string t = "인덱스 준비 완료 · " + total.ToString("N0") + "개 항목 · " + snap.Count + "개 위치";
                if (live > 0) t += " · NTFS 실시간 감시(USN) " + live + "개";
                if (!IsAdmin) t += " · 관리자 권한 아님(폴더 스캔 방식)";
                return t;
            }
        }

        // ------------------------------------------------------------------ configuration

        public class SourceDef
        {
            public int Kind; public string Root; public bool Fallback;
            public string Key { get { return Kind + "|" + Root.ToUpperInvariant(); } }
        }

        public static List<SourceDef> DesiredSources(Settings s)
        {
            var list = new List<SourceDef>();
            var ntfs = s.GetList("NtfsDrives");
            var ntfsRoots = new List<string>();
            foreach (var d in ntfs)
            {
                string root = d.TrimEnd('\\') + "\\";
                DriveInfo di = null;
                try { di = new DriveInfo(root); if (!di.IsReady) continue; } catch { continue; }
                if (IsAdmin)
                    list.Add(new SourceDef { Kind = IndexSource.KIND_NTFS, Root = root });
                else
                    list.Add(new SourceDef { Kind = IndexSource.KIND_FOLDER, Root = root, Fallback = true });
                ntfsRoots.Add(root);
            }
            foreach (var f in s.GetList("Folders"))
            {
                string root = f.Length > 3 ? f.TrimEnd('\\') : f;
                bool covered = ntfsRoots.Any(r => root.StartsWith(r, StringComparison.OrdinalIgnoreCase));
                if (covered) continue;
                if (list.Any(x => x.Root.Equals(root, StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(new SourceDef { Kind = IndexSource.KIND_FOLDER, Root = root });
            }
            return list;
        }

        public static List<DriveInfo> NtfsDrives()
        {
            var r = new List<DriveInfo>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    if (!string.Equals(d.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase)) continue;
                    r.Add(d);
                }
                catch { }
            }
            return r;
        }

        /// <summary>Adds newly seen NTFS drives to the included list (when auto-include is on).</summary>
        public static void DetectNewDrives(Settings s)
        {
            var seen = s.GetList("NtfsSeen");
            var inc = s.GetList("NtfsDrives");
            bool first = !s.Has("NtfsSeen");
            bool auto = s.GetBool("NtfsAutoInclude", true);
            foreach (var d in NtfsDrives())
            {
                string letter = d.Name.Substring(0, 2).ToUpperInvariant();
                if (seen.Contains(letter)) continue;
                seen.Add(letter);
                if ((first && d.DriveType == DriveType.Fixed) || (!first && auto)) if (!inc.Contains(letter)) inc.Add(letter);
            }
            s.SetList("NtfsSeen", seen);
            s.SetList("NtfsDrives", inc);
        }

        public void Start(Settings settings)
        {
            cfg = settings;
            var th = new Thread(() => StartWorker(false)) { IsBackground = true, Name = "IndexStart" };
            th.Start();
            maintTimer = new System.Threading.Timer(Maintenance, null, 3000, 3000);
        }

        /// <summary>Re-applies configuration: removes unused sources, adds new ones.</summary>
        public void ApplyConfig(Settings settings, bool forceRebuild)
        {
            cfg = settings;
            var th = new Thread(() => StartWorker(forceRebuild)) { IsBackground = true, Name = "IndexApply" };
            th.Start();
        }

        private void StartWorker(bool forceRebuild)
        {
            try
            {
                var want = DesiredSources(cfg);
                var wantKeys = new HashSet<string>(want.Select(w => w.Key));

                Dictionary<string, IndexSource> loaded = null;
                bool firstStart;
                Lock.EnterReadLock();
                try { firstStart = sources.Count == 0; }
                finally { Lock.ExitReadLock(); }
                if (firstStart && !forceRebuild)
                {
                    SetStatus("db", "저장된 인덱스 불러오는 중...");
                    loaded = LoadDb();
                    SetStatus("db", null);
                }

                // remove sources no longer wanted (or all when forcing)
                Lock.EnterWriteLock();
                try
                {
                    foreach (var s in sources.ToList())
                    {
                        if (!wantKeys.Contains(s.Key) || forceRebuild)
                        {
                            s.Dead = true;
                            sources.Remove(s);
                            StopWatcher(s.Key);
                            SetStatus(s.Key, null);
                        }
                    }
                }
                finally { Lock.ExitWriteLock(); }

                lock (failed)
                    foreach (var k in failed.Keys.ToList())
                        if (!wantKeys.Contains(k)) { failed.Remove(k); SetStatus(k, null); }

                foreach (var def in want)
                {
                    bool exists;
                    Lock.EnterReadLock();
                    try { exists = sources.Any(s => s.Key == def.Key); }
                    finally { Lock.ExitReadLock(); }
                    if (exists) continue;

                    IndexSource fromDb = null;
                    if (loaded != null) loaded.TryGetValue(def.Key, out fromDb);
                    var d = def; var db = fromDb;
                    var th = new Thread(() => BuildSource(d, db)) { IsBackground = true, Name = "Index " + def.Root };
                    th.Start();
                }
                Touch();
            }
            catch (Exception ex)
            {
                SetStatus("err", "인덱스 오류: " + ex.Message);
            }
        }

        internal void AddOrReplace(IndexSource src)
        {
            Lock.EnterWriteLock();
            try
            {
                var old = sources.FirstOrDefault(s => s.Key == src.Key);
                if (old != null) { old.Dead = true; sources.Remove(old); }
                src.Ready = true;
                sources.Add(src);
            }
            finally { Lock.ExitWriteLock(); }
            Touch();
        }

        private void BuildSource(SourceDef def, IndexSource fromDb)
        {
            string key = def.Key;
            lock (building) { if (!building.Add(key)) return; }
            try
            {
                if (def.Kind == IndexSource.KIND_NTFS)
                    BuildNtfs(def, fromDb);
                else
                    BuildFolder(def, fromDb);
            }
            catch (Exception ex)
            {
                if (def.Kind == IndexSource.KIND_FOLDER)
                {
                    // keep the message visible and retry later (network drives can come online later)
                    SetStatus(key, ex.Message.StartsWith(def.Root) ? ex.Message : def.Root + " 인덱스 실패: " + ex.Message);
                    lock (failed) failed[key] = new KeyValuePair<SourceDef, DateTime>(def, DateTime.Now.AddSeconds(60));
                }
                else
                {
                    SetStatus(key, def.Root + " 인덱스 실패: " + ex.Message);
                    Thread.Sleep(8000);
                    SetStatus(key, null);
                }
            }
            finally
            {
                lock (building) building.Remove(key);
            }
            ScheduleSave();
        }

        // ------------------------------------------------------------------ NTFS

        private static SafeFileHandle OpenVolume(string root, bool write)
        {
            return Native.CreateFile(@"\\.\" + root.Substring(0, 2), Native.GENERIC_READ | (write ? Native.GENERIC_WRITE : 0),
                Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE | Native.FILE_SHARE_DELETE,
                IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
        }

        private static bool QueryJournal(SafeFileHandle h, out ulong id, out long firstUsn, out long nextUsn)
        {
            id = 0; firstUsn = 0; nextUsn = 0;
            byte[] outBuf = new byte[80];
            int ret;
            if (!Native.DeviceIoControl(h, Native.FSCTL_QUERY_USN_JOURNAL, null, 0, outBuf, outBuf.Length, out ret, IntPtr.Zero))
                return false;
            id = BitConverter.ToUInt64(outBuf, 0);
            firstUsn = BitConverter.ToInt64(outBuf, 8);
            nextUsn = BitConverter.ToInt64(outBuf, 16);
            long lowestValid = BitConverter.ToInt64(outBuf, 24);
            if (lowestValid > firstUsn) firstUsn = lowestValid;
            return true;
        }

        private static void CreateJournal(string root)
        {
            using (var h = OpenVolume(root, true))
            {
                if (h.IsInvalid) return;
                byte[] inBuf = new byte[16];
                BitConverter.GetBytes(32L * 1024 * 1024).CopyTo(inBuf, 0);
                BitConverter.GetBytes(8L * 1024 * 1024).CopyTo(inBuf, 8);
                int ret;
                Native.DeviceIoControl(h, Native.FSCTL_CREATE_USN_JOURNAL, inBuf, 16, null, 0, out ret, IntPtr.Zero);
            }
        }

        private void BuildNtfs(SourceDef def, IndexSource fromDb)
        {
            string key = def.Key;
            SafeFileHandle vh = OpenVolume(def.Root, false);
            if (vh.IsInvalid) throw new IOException("볼륨 열기 실패 (관리자 권한 필요)");

            ulong jid; long firstUsn, nextUsn;
            bool journal = QueryJournal(vh, out jid, out firstUsn, out nextUsn);
            if (!journal)
            {
                CreateJournal(def.Root);
                journal = QueryJournal(vh, out jid, out firstUsn, out nextUsn);
            }

            IndexSource src;
            if (fromDb != null && journal && fromDb.JournalId == jid && fromDb.NextUsn >= firstUsn && fromDb.NextUsn <= nextUsn)
            {
                src = fromDb;   // catch up from the journal below
                AddOrReplace(src);
            }
            else
            {
                src = new IndexSource(IndexSource.KIND_NTFS, def.Root);
                SetStatus(key, def.Root + " MFT 읽는 중...");
                using (var vr = new VolumeReader(def.Root))
                    MftReader.Read(vr, src, pct => SetStatus(key, def.Root + " MFT 읽는 중 " + pct + "%"));
                src.JournalId = jid;
                src.NextUsn = nextUsn;
                src.LastScan = DateTime.Now;
                AddOrReplace(src);
            }
            SetStatus(key, null);

            if (journal)
            {
                var th = new Thread(() => UsnLoop(src, vh)) { IsBackground = true, Name = "USN " + def.Root };
                th.Start();
            }
            else
            {
                vh.Dispose();
            }
        }

        private void UsnLoop(IndexSource src, SafeFileHandle vh)
        {
            const uint R_DATA = 0x1 | 0x2 | 0x4 | 0x10 | 0x20 | 0x40;
            const uint R_CREATE = 0x100, R_DELETE = 0x200, R_RENAME_OLD = 0x1000, R_BASIC = 0x8000, R_CLOSE = 0x80000000;
            byte[] inBuf = new byte[40];
            byte[] outBuf = new byte[256 * 1024];
            var timeFix = new List<int>();
            try
            {
                while (!src.Dead && !stopping)
                {
                    BitConverter.GetBytes(src.NextUsn).CopyTo(inBuf, 0);
                    BitConverter.GetBytes(0xFFFFFFFFu).CopyTo(inBuf, 8);
                    BitConverter.GetBytes(0u).CopyTo(inBuf, 12);
                    BitConverter.GetBytes(0UL).CopyTo(inBuf, 16);   // timeout
                    BitConverter.GetBytes(1UL).CopyTo(inBuf, 24);   // wait for at least 1 byte
                    BitConverter.GetBytes(src.JournalId).CopyTo(inBuf, 32);
                    int ret;
                    if (!Native.DeviceIoControl(vh, Native.FSCTL_READ_USN_JOURNAL, inBuf, 40, outBuf, outBuf.Length, out ret, IntPtr.Zero))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == Native.ERROR_JOURNAL_ENTRY_DELETED || err == Native.ERROR_JOURNAL_NOT_ACTIVE ||
                            err == Native.ERROR_JOURNAL_DELETE_IN_PROGRESS)
                        {
                            // journal lost — rebuild this volume from the MFT
                            src.Dead = true;
                            var def = new SourceDef { Kind = src.Kind, Root = src.Root };
                            new Thread(() => BuildSource(def, null)) { IsBackground = true }.Start();
                            return;
                        }
                        Thread.Sleep(1000);
                        continue;
                    }
                    if (ret < 8) continue;
                    long next = BitConverter.ToInt64(outBuf, 0);
                    timeFix.Clear();
                    bool changed = false;
                    Lock.EnterWriteLock();
                    try
                    {
                        int p = 8;
                        while (p + 60 <= ret)
                        {
                            int recLen = (int)BitConverter.ToUInt32(outBuf, p);
                            if (recLen <= 0 || p + recLen > ret) break;
                            int major = BitConverter.ToUInt16(outBuf, p + 4);
                            if (major == 2)
                            {
                                int rec = (int)(BitConverter.ToInt64(outBuf, p + 8) & 0xFFFFFFFFFFFFL);
                                int prec = (int)(BitConverter.ToInt64(outBuf, p + 16) & 0xFFFFFFFFFFFFL);
                                long ts = BitConverter.ToInt64(outBuf, p + 32);
                                uint reason = BitConverter.ToUInt32(outBuf, p + 40);
                                uint attr = BitConverter.ToUInt32(outBuf, p + 52);
                                int nlen = BitConverter.ToUInt16(outBuf, p + 56);
                                int noff = BitConverter.ToUInt16(outBuf, p + 58);
                                string name = Encoding.Unicode.GetString(outBuf, p + noff, nlen);
                                if (rec >= 0 && rec < 0x7FFFFFF0)
                                {
                                    src.Ensure(rec + 1);
                                    if (rec + 1 > src.Count) src.Count = rec + 1;
                                    if ((reason & R_DELETE) != 0)
                                    {
                                        src.Flags[rec] = 0; src.Names[rec] = null;
                                    }
                                    else if ((reason & R_RENAME_OLD) == 0)
                                    {
                                        byte f = IndexSource.F_USE;
                                        if ((attr & 0x10) != 0) f |= IndexSource.F_DIR;
                                        if ((attr & 0x2) != 0) f |= IndexSource.F_HIDDEN;
                                        if ((attr & 0x4) != 0) f |= IndexSource.F_SYSTEM;
                                        if (prec == 11 || prec < 24 && prec != 5 || (prec < src.Count && (src.Flags[prec] & IndexSource.F_META) != 0))
                                            f |= IndexSource.F_META;
                                        bool isNew = (src.Flags[rec] & IndexSource.F_USE) == 0;
                                        src.Flags[rec] = f;
                                        src.Names[rec] = name;
                                        src.Parent[rec] = prec;
                                        if (isNew || (reason & (R_DATA | R_CREATE)) != 0) src.MTime[rec] = ts;
                                        if ((reason & R_CLOSE) != 0 && (reason & (R_BASIC | R_CREATE | R_DATA)) != 0) timeFix.Add(rec);
                                    }
                                    changed = true;
                                }
                            }
                            p += recLen;
                        }
                        src.NextUsn = next;
                    }
                    finally { Lock.ExitWriteLock(); }

                    // read the real last-write time for closed files (handles copies that keep the old date)
                    if (timeFix.Count > 0 && timeFix.Count < 5000)
                    {
                        var fixes = new List<KeyValuePair<int, long>>();
                        foreach (int rec in timeFix.Distinct())
                        {
                            string path;
                            Lock.EnterReadLock();
                            try { path = src.FullPath(rec); }
                            finally { Lock.ExitReadLock(); }
                            if (path == null) continue;
                            long t = Native.GetLastWriteTime(path);
                            if (t != 0) fixes.Add(new KeyValuePair<int, long>(rec, t));
                        }
                        Lock.EnterWriteLock();
                        try { foreach (var kv in fixes) if (kv.Key < src.Count) src.MTime[kv.Key] = kv.Value; }
                        finally { Lock.ExitWriteLock(); }
                    }
                    if (changed) Touch();
                }
            }
            catch (Exception) { }
            finally { vh.Dispose(); }
        }

        // ------------------------------------------------------------------ folders

        private void BuildFolder(SourceDef def, IndexSource fromDb)
        {
            string key = def.Key;
            if (fromDb != null)
            {
                fromDb.Fallback = def.Fallback;
                AddOrReplace(fromDb);
                StartWatcher(fromDb);
                // refresh in the background shortly after start
                lock (dirty) dirty[key] = DateTime.Now.AddSeconds(5);
                return;
            }
            SetStatus(key, def.Root + " 폴더 스캔 중...");
            var src = ScanFolder(def.Root, cnt => SetStatus(key, def.Root + " 폴더 스캔 중 " + cnt.ToString("N0") + "개"));
            src.Fallback = def.Fallback;
            if (stopping) return;
            AddOrReplace(src);
            SetStatus(key, null);
            lock (failed) failed.Remove(key);
            StartWatcher(src);
        }

        private IndexSource ScanFolder(string root, Action<int> progress)
        {
            var src = new IndexSource(IndexSource.KIND_FOLDER, root);
            src.Ensure(1024);
            src.Names[0] = root; src.Parent[0] = -1; src.Flags[0] = IndexSource.F_USE | IndexSource.F_DIR;
            src.MTime[0] = Native.GetLastWriteTime(root);
            int count = 1;
            string scanRoot = NetDrives.Resolve(root);
            var stack = new Stack<KeyValuePair<string, int>>();
            stack.Push(new KeyValuePair<string, int>(scanRoot, 0));
            bool first = true;
            int lastReport = 0;
            while (stack.Count > 0 && !stopping)
            {
                var cur = stack.Pop();
                string pattern = IndexSource.Combine(cur.Key, "*");
                Native.WIN32_FIND_DATA fd;
                IntPtr h = Native.FindFirstFileEx(Native.LongPath(pattern), Native.FindExInfoBasic, out fd, 0, IntPtr.Zero, Native.FIND_FIRST_EX_LARGE_FETCH);
                if (h == Native.INVALID_HANDLE_VALUE)
                {
                    if (first)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err != 2 && err != 18)   // not "no files" — the location itself is unreachable
                            throw new IOException(AccessMessage(root, err));
                    }
                    first = false;
                    continue;
                }
                first = false;
                try
                {
                    do
                    {
                        string n = fd.cFileName;
                        if (n == "." || n == "..") continue;
                        src.Ensure(count + 1);
                        int rec = count++;
                        bool dir = (fd.dwFileAttributes & 0x10) != 0;
                        byte f = IndexSource.F_USE;
                        if (dir) f |= IndexSource.F_DIR;
                        if ((fd.dwFileAttributes & 2) != 0) f |= IndexSource.F_HIDDEN;
                        if ((fd.dwFileAttributes & 4) != 0) f |= IndexSource.F_SYSTEM;
                        src.Names[rec] = n; src.Parent[rec] = cur.Value; src.Flags[rec] = f; src.MTime[rec] = fd.ftLastWriteTime;
                        if (dir && (fd.dwFileAttributes & 0x400) == 0)
                            stack.Push(new KeyValuePair<string, int>(IndexSource.Combine(cur.Key, n), rec));
                    } while (Native.FindNextFile(h, out fd));
                }
                finally { Native.FindClose(h); }
                if (progress != null && count - lastReport > 20000) { lastReport = count; progress(count); }
            }
            src.Count = count;
            src.LastScan = DateTime.Now;
            return src;
        }

        private static string AccessMessage(string root, int err)
        {
            string why = err == 5 ? "접근 거부" : err == 3 || err == 53 || err == 67 || err == 64 ? "경로를 찾을 수 없음/네트워크 연결 안 됨" :
                         err == 1326 || err == 86 ? "네트워크 로그인 필요" : "오류 " + err;
            string hint = NetDrives.IsNetworkPath(root) || root.StartsWith(@"\\") ? " — 탐색기에서 드라이브를 한 번 열어 연결을 확인하세요" : "";
            return root + " 에 접근할 수 없습니다 (" + why + ")" + hint;
        }

        private void StartWatcher(IndexSource src)
        {
            if (!cfg.GetBool("WatchFolders", true)) return;
            string key = src.Key;
            try
            {
                var w = new FileSystemWatcher(NetDrives.Resolve(src.Root))
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                    InternalBufferSize = 64 * 1024
                };
                FileSystemEventHandler onChange = (s, e) => MarkDirty(key);
                w.Created += onChange; w.Deleted += onChange; w.Changed += onChange;
                w.Renamed += (s, e) => MarkDirty(key);
                w.Error += (s, e) => MarkDirty(key);
                w.EnableRaisingEvents = true;
                lock (watchers)
                {
                    FileSystemWatcher old;
                    if (watchers.TryGetValue(key, out old)) old.Dispose();
                    watchers[key] = w;
                }
            }
            catch { }
        }

        private void StopWatcher(string key)
        {
            lock (watchers)
            {
                FileSystemWatcher w;
                if (watchers.TryGetValue(key, out w)) { w.Dispose(); watchers.Remove(key); }
            }
        }

        private void MarkDirty(string key)
        {
            lock (dirty)
            {
                if (!dirty.ContainsKey(key)) dirty[key] = DateTime.Now.AddSeconds(3);
            }
        }

        private void Maintenance(object state)
        {
            if (stopping || cfg == null) return;
            try
            {
                int interval = cfg.GetInt("RescanMinutes", 60);
                List<IndexSource> snap = Snapshot();
                var now = DateTime.Now;
                foreach (var s in snap)
                {
                    if (s.Kind != IndexSource.KIND_FOLDER) continue;
                    bool due = false;
                    lock (dirty)
                    {
                        DateTime t;
                        if (dirty.TryGetValue(s.Key, out t))
                        {
                            // big trees (whole drives without admin rights) are rescanned less often
                            int minGap = s.Count > 300000 ? 120 : 10;
                            if (now >= t && (now - s.LastScan).TotalSeconds >= minGap) { due = true; dirty.Remove(s.Key); }
                        }
                    }
                    if (!due && interval > 0 && (now - s.LastScan).TotalMinutes >= interval) due = true;
                    if (!due) continue;
                    lock (building) { if (building.Contains(s.Key)) continue; building.Add(s.Key); }
                    var src = s;
                    new Thread(() =>
                    {
                        try
                        {
                            var fresh = ScanFolder(src.Root, null);
                            fresh.Fallback = src.Fallback;
                            if (!src.Dead && !stopping) AddOrReplace(fresh);
                        }
                        catch { }
                        finally { lock (building) building.Remove(src.Key); }
                    }) { IsBackground = true, Name = "Rescan" }.Start();
                }
                List<SourceDef> retry = new List<SourceDef>();
                lock (failed)
                {
                    foreach (var kv in failed.ToList())
                        if (now >= kv.Value.Value) { retry.Add(kv.Value.Key); failed.Remove(kv.Key); }
                }
                var wanted = new HashSet<string>(DesiredSources(cfg).Select(d => d.Key));
                foreach (var d in retry)
                {
                    if (!wanted.Contains(d.Key)) { SetStatus(d.Key, null); continue; }
                    var def = d;
                    new Thread(() => BuildSource(def, null)) { IsBackground = true, Name = "Retry " + def.Root }.Start();
                }
                if (saveDue != DateTime.MinValue && now >= saveDue)
                {
                    saveDue = DateTime.MinValue;
                    Save();
                }
            }
            catch { }
        }

        private DateTime saveDue = DateTime.MinValue;
        private void ScheduleSave() { saveDue = DateTime.Now.AddSeconds(20); }

        public void Stop()
        {
            stopping = true;
            if (maintTimer != null) maintTimer.Dispose();
            lock (watchers) { foreach (var w in watchers.Values) w.Dispose(); watchers.Clear(); }
        }

        // ------------------------------------------------------------------ persistence

        private const int DB_VERSION = 2;
        private readonly object saveLock = new object();

        public void Save()
        {
            lock (saveLock)
            {
                try
                {
                    Directory.CreateDirectory(Settings.LocalDir);
                    string tmp = DbPath + ".tmp";
                    Lock.EnterReadLock();
                    try
                    {
                        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                        using (var w = new BinaryWriter(fs, Encoding.UTF8))
                        {
                            w.Write(Encoding.ASCII.GetBytes("231FFDB"));
                            w.Write(DB_VERSION);
                            var list = sources.Where(s => s.Ready && !s.Dead).ToList();
                            w.Write(list.Count);
                            foreach (var s in list)
                            {
                                w.Write(s.Kind); w.Write(s.Root); w.Write(s.JournalId); w.Write(s.NextUsn);
                                w.Write(s.Count); w.Write(s.RootRec); w.Write(s.LastScan.Ticks);
                                for (int i = 0; i < s.Count; i++)
                                {
                                    byte f = s.Flags[i];
                                    string n = s.Names[i];
                                    if ((f & IndexSource.F_USE) == 0 || n == null) { w.Write((byte)0); continue; }
                                    w.Write(f); w.Write(n); w.Write(s.Parent[i]); w.Write(s.MTime[i]);
                                }
                            }
                        }
                    }
                    finally { Lock.ExitReadLock(); }
                    if (File.Exists(DbPath)) File.Delete(DbPath);
                    File.Move(tmp, DbPath);
                }
                catch { }
            }
        }

        private Dictionary<string, IndexSource> LoadDb()
        {
            var result = new Dictionary<string, IndexSource>();
            try
            {
                if (!File.Exists(DbPath)) return result;
                using (var fs = new FileStream(DbPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (var r = new BinaryReader(fs, Encoding.UTF8))
                {
                    if (Encoding.ASCII.GetString(r.ReadBytes(7)) != "231FFDB") return result;
                    if (r.ReadInt32() != DB_VERSION) return result;
                    int n = r.ReadInt32();
                    for (int k = 0; k < n; k++)
                    {
                        int kind = r.ReadInt32();
                        string root = r.ReadString();
                        var s = new IndexSource(kind, root);
                        s.JournalId = r.ReadUInt64(); s.NextUsn = r.ReadInt64();
                        int count = r.ReadInt32(); s.RootRec = r.ReadInt32();
                        s.LastScan = new DateTime(r.ReadInt64());
                        s.Ensure(count); s.Count = count;
                        for (int i = 0; i < count; i++)
                        {
                            byte f = r.ReadByte();
                            if (f == 0) continue;
                            s.Flags[i] = f; s.Names[i] = r.ReadString(); s.Parent[i] = r.ReadInt32(); s.MTime[i] = r.ReadInt64();
                        }
                        result[s.Key] = s;
                    }
                }
            }
            catch { result.Clear(); }
            return result;
        }
    }
}
