using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FileFinder231
{
    internal enum SortMode { NameAsc, NameDesc, PathAsc, PathDesc, DateDesc, DateAsc, TypeAsc, TypeDesc }

    internal static class SortModes
    {
        public static string Label(SortMode m)
        {
            switch (m)
            {
                case SortMode.NameAsc: return "이름순 (오름차순)";
                case SortMode.NameDesc: return "이름 역순 (내림차순)";
                case SortMode.PathAsc: return "위치순 (오름차순)";
                case SortMode.PathDesc: return "위치 역순 (내림차순)";
                case SortMode.DateDesc: return "최신순 (수정날짜 ↓)";
                case SortMode.TypeAsc: return "종류순 (오름차순)";
                case SortMode.TypeDesc: return "종류 역순 (내림차순)";
                default: return "오래된순 (수정날짜 ↑)";
            }
        }
        public static string Short(SortMode m)
        {
            switch (m)
            {
                case SortMode.NameAsc: return "이름순";
                case SortMode.NameDesc: return "이름 역순";
                case SortMode.PathAsc: return "위치순";
                case SortMode.PathDesc: return "위치 역순";
                case SortMode.DateDesc: return "최신순";
                case SortMode.TypeAsc: return "종류순";
                case SortMode.TypeDesc: return "종류 역순";
                default: return "오래된순";
            }
        }
        /// <summary>Column role: 0 name, 1 location, 2 date, 3 type.</summary>
        public static int Column(SortMode m)
        {
            if (m == SortMode.TypeAsc || m == SortMode.TypeDesc) return 3;
            if (m == SortMode.NameAsc || m == SortMode.NameDesc) return 0;
            if (m == SortMode.PathAsc || m == SortMode.PathDesc) return 1;
            return 2;
        }
        public static bool Ascending(SortMode m)
        {
            return m == SortMode.NameAsc || m == SortMode.PathAsc || m == SortMode.DateAsc || m == SortMode.TypeAsc;
        }
    }

    internal static class DocTypes
    {
        private static readonly Dictionary<string, string> map = Build();
        private static Dictionary<string, string> Build()
        {
            var m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> add = (exts, label) => { foreach (var e in exts.Split(';')) m[e] = label; };
            add("ppt;pptx;pptm;pps;ppsx;pot;potx;show", "PowerPoint");
            add("xls;xlsx;xlsm;xlsb;xlt;xltx;cell", "Excel");
            add("doc;docx;docm;dot;dotx;rtf", "Word");
            add("hwp;hwpx;hwt", "한글");
            add("pdf", "PDF");
            add("csv", "CSV");
            add("txt;log;md", "텍스트");
            add("msg;eml", "메일");
            add("jpg;jpeg;png;gif;bmp;tif;tiff;webp;heic;svg;ico;raw", "이미지");
            add("zip;7z;rar;alz;egg;tar;gz;bz2;xz;cab;iso", "압축");
            add("exe;msi;bat;cmd;ps1;com", "실행 파일");
            add("lnk;url", "바로가기");
            add("mp4;avi;mkv;mov;wmv", "동영상");
            add("mp3;wav;flac;m4a;aac", "음악");
            add("dwg;dxf;stp;step;igs;iges;catpart;catproduct;prt;sldprt;sldasm", "CAD");
            add("htm;html;mht", "웹 문서");
            add("xml;json;ini;cfg;yaml;yml", "설정/데이터");
            return m;
        }
        /// <summary>Category (Word, Excel, PDF ...) or null when the extension is not a known type.</summary>
        public static string Category(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            int dot = name.LastIndexOf('.');
            if (dot < 0 || dot == name.Length - 1) return null;
            string label;
            return map.TryGetValue(name.Substring(dot + 1), out label) ? label : null;
        }

        /// <summary>Extension shown in the 문서 종류 column (DOCX, PDF ...).</summary>
        public static string ExtLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            int dot = name.LastIndexOf('.');
            if (dot < 0 || dot == name.Length - 1) return "파일";
            string ext = name.Substring(dot + 1);
            return ext.Length <= 6 ? ext.ToUpperInvariant() : ext.Substring(0, 6).ToUpperInvariant();
        }

        public static string Of(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            int dot = name.LastIndexOf('.');
            if (dot < 0 || dot == name.Length - 1) return "파일";
            string ext = name.Substring(dot + 1);
            string label;
            if (map.TryGetValue(ext, out label)) return label;
            return ext.Length <= 8 ? ext.ToUpperInvariant() : "파일";
        }
    }

    /// <summary>Thread-safe memo of directory paths.</summary>
    internal sealed class PathCache
    {
        private readonly Dictionary<long, string> map = new Dictionary<long, string>();
        private readonly List<IndexSource> sources;
        public PathCache(List<IndexSource> sources) { this.sources = sources; }
        public List<IndexSource> Sources { get { return sources; } }

        public string Dir(int si, int dirRec)
        {
            var s = sources[si];
            if (dirRec == s.RootRec) return s.Root;
            long key = ((long)si << 32) | (uint)dirRec;
            string v;
            lock (map) { if (map.TryGetValue(key, out v)) return v; }
            v = s.FullPath(dirRec) ?? "";
            lock (map) map[key] = v;
            return v;
        }

        public string Location(long item)
        {
            int si = (int)(item >> 32), rec = (int)(item & 0xFFFFFFFF);
            var s = sources[si];
            if (rec >= s.Count) return "";
            return Dir(si, s.Parent[rec]);
        }

        public string Name(long item)
        {
            int si = (int)(item >> 32), rec = (int)(item & 0xFFFFFFFF);
            var s = sources[si];
            return rec < s.Count ? (s.Names[rec] ?? "") : "";
        }

        public long Time(long item)
        {
            int si = (int)(item >> 32), rec = (int)(item & 0xFFFFFFFF);
            var s = sources[si];
            return rec < s.Count ? s.MTime[rec] : 0;
        }

        public string Full(long item)
        {
            string loc = Location(item);
            if (string.IsNullOrEmpty(loc)) return null;
            return IndexSource.Combine(loc, Name(item));
        }
    }

    internal sealed class Query
    {
        private sealed class Atom
        {
            public int Kind; // 0 substring, 1 regex/wildcard, 2 ext list
            public string Text;
            public Regex Rx;
            public HashSet<string> Exts;
            public bool OnPath;
        }
        private sealed class Clause
        {
            public bool Not;
            public List<Atom> Ors = new List<Atom>();
        }

        private readonly List<Clause> clauses = new List<Clause>();
        private StringComparison cmp;
        public bool Empty { get { return clauses.Count == 0; } }
        public bool NeedsPath;
        public string Error;

        public static Query Parse(string text, bool matchCase, bool matchPath, bool regex)
        {
            var q = new Query();
            q.cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            text = (text ?? "").Trim();
            if (text.Length == 0) return q;
            var opts = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
            if (regex)
            {
                try
                {
                    var c = new Clause();
                    c.Ors.Add(new Atom { Kind = 1, Rx = new Regex(text, opts), OnPath = matchPath });
                    q.clauses.Add(c);
                    q.NeedsPath = matchPath;
                }
                catch (Exception ex) { q.Error = "정규식 오류: " + ex.Message; }
                return q;
            }
            foreach (string tok in Tokenize(text))
            {
                var c = new Clause();
                string t = tok;
                if (t.StartsWith("!") && t.Length > 1) { c.Not = true; t = t.Substring(1); }
                foreach (string part0 in t.Split('|'))
                {
                    string part = part0.Trim('"');
                    if (part.Length == 0) continue;
                    var a = new Atom();
                    if (part.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
                    {
                        a.Kind = 2;
                        a.Exts = new HashSet<string>(part.Substring(4).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => x.Trim().TrimStart('.', '*')), StringComparer.OrdinalIgnoreCase);
                    }
                    else
                    {
                        a.OnPath = matchPath || part.IndexOf('\\') >= 0 || part.IndexOf('/') >= 0;
                        part = part.Replace('/', '\\');
                        if (part.IndexOf('*') >= 0 || part.IndexOf('?') >= 0)
                        {
                            a.Kind = 1;
                            string pat = Regex.Escape(part).Replace("\\*", ".*").Replace("\\?", ".");
                            a.Rx = new Regex(a.OnPath && !part.StartsWith("*") && !(part.Length > 1 && part[1] == ':') ? "(^|\\\\)" + pat + "$" : "^" + pat + "$", opts);
                        }
                        else
                        {
                            a.Kind = 0; a.Text = part;
                        }
                    }
                    if (a.OnPath) q.NeedsPath = true;
                    c.Ors.Add(a);
                }
                if (c.Ors.Count > 0) q.clauses.Add(c);
            }
            return q;
        }

        private static IEnumerable<string> Tokenize(string s)
        {
            var sb = new StringBuilder();
            bool inQ = false;
            foreach (char ch in s)
            {
                if (ch == '"') { inQ = !inQ; continue; }
                if (char.IsWhiteSpace(ch) && !inQ)
                {
                    if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                    continue;
                }
                sb.Append(ch);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        public bool Match(string name, bool isDir, Func<string> fullPath)
        {
            string path = null;
            foreach (var c in clauses)
            {
                bool any = false;
                foreach (var a in c.Ors)
                {
                    bool m;
                    if (a.Kind == 2)
                    {
                        if (isDir) m = false;
                        else
                        {
                            int dot = name.LastIndexOf('.');
                            m = dot >= 0 && a.Exts.Contains(name.Substring(dot + 1));
                        }
                    }
                    else
                    {
                        string target = name;
                        if (a.OnPath)
                        {
                            if (path == null) path = fullPath() ?? name;
                            target = path;
                        }
                        m = a.Kind == 0 ? target.IndexOf(a.Text, cmp) >= 0 : a.Rx.IsMatch(target);
                    }
                    if (m) { any = true; break; }
                }
                if (any == c.Not) return false;
            }
            return true;
        }
    }

    internal sealed class SearchOptions
    {
        public string Text = "";
        public bool MatchCase, MatchPath, Regex;
        public HashSet<string> TypeFilter;      // null = all files (applies to documents only)
        public bool ExcludeHidden, ExcludeSystem;
        public List<string> ExcludeFolders = new List<string>();
        public List<Regex> ExcludePatterns = new List<Regex>();
        public List<string> ExcludePatternText = new List<string>();
        public bool HideAllWhenEmpty;

        public static Regex Wildcard(string pat)
        {
            return new Regex("^" + System.Text.RegularExpressions.Regex.Escape(pat).Replace("\\*", ".*").Replace("\\?", ".") + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }

    internal sealed class SearchResult
    {
        public PathCache Paths;
        public long[] Files = new long[0];
        public long[] Dirs = new long[0];
        public string Error;
        public double Ms;
    }

    internal static class SearchEngine
    {
        public static SearchResult Run(Indexer idx, SearchOptions o, Func<bool> cancelled)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new SearchResult();
            var snap = idx.Snapshot();
            res.Paths = new PathCache(snap);
            var q = Query.Parse(o.Text, o.MatchCase, o.MatchPath, o.Regex);
            if (q.Error != null) { res.Error = q.Error; return res; }
            if (q.Empty && o.HideAllWhenEmpty) return res;

            var files = new List<long>();
            var dirs = new List<long>();
            var exFolders = o.ExcludeFolders.Select(f => f.TrimEnd('\\')).Where(f => f.Length > 0).ToList();
            var exMemo = new Dictionary<long, bool>();

            idx.Lock.EnterReadLock();
            try
            {
                for (int si = 0; si < snap.Count; si++)
                {
                    var s = snap[si];
                    int n = s.Count;
                    for (int rec = 0; rec < n; rec++)
                    {
                        if ((rec & 0xFFFF) == 0 && cancelled()) return null;
                        byte f = s.Flags[rec];
                        if ((f & IndexSource.F_USE) == 0 || (f & IndexSource.F_META) != 0) continue;
                        if (rec == s.RootRec) continue;
                        string name = s.Names[rec];
                        if (name == null) continue;
                        if (o.ExcludeHidden && (f & IndexSource.F_HIDDEN) != 0) continue;
                        if (o.ExcludeSystem && (f & IndexSource.F_SYSTEM) != 0) continue;
                        bool isDir = (f & IndexSource.F_DIR) != 0;
                        if (!isDir && o.TypeFilter != null)
                        {
                            int dot = name.LastIndexOf('.');
                            if (dot < 0 || !o.TypeFilter.Contains(name.Substring(dot + 1))) continue;
                        }
                        if (!q.Empty)
                        {
                            int r = rec, sidx = si;
                            if (!q.Match(name, isDir, () =>
                            {
                                string d = res.Paths.Dir(sidx, s.Parent[r]);
                                return d.Length == 0 ? null : IndexSource.Combine(d, name);
                            })) continue;
                        }
                        if (o.ExcludePatterns.Count > 0)
                        {
                            bool ex = false;
                            foreach (var rx in o.ExcludePatterns) if (rx.IsMatch(name)) { ex = true; break; }
                            if (ex) continue;
                        }
                        if (exFolders.Count > 0)
                        {
                            if (IsExcluded(res.Paths, si, s, s.Parent[rec], exFolders, exMemo)) continue;
                            if (isDir && IsExcluded(res.Paths, si, s, rec, exFolders, exMemo)) continue;
                        }
                        long item = ((long)si << 32) | (uint)rec;
                        if (isDir) dirs.Add(item); else files.Add(item);
                    }
                }
            }
            finally { idx.Lock.ExitReadLock(); }
            res.Files = files.ToArray();
            res.Dirs = dirs.ToArray();
            res.Ms = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        private static bool IsExcluded(PathCache pc, int si, IndexSource s, int dirRec, List<string> ex, Dictionary<long, bool> memo)
        {
            long key = ((long)si << 32) | (uint)dirRec;
            bool v;
            if (memo.TryGetValue(key, out v)) return v;
            string p = pc.Dir(si, dirRec).TrimEnd('\\');
            v = false;
            foreach (var e in ex)
            {
                if (p.Length >= e.Length && p.StartsWith(e, StringComparison.OrdinalIgnoreCase) &&
                    (p.Length == e.Length || p[e.Length] == '\\')) { v = true; break; }
            }
            memo[key] = v;
            return v;
        }

        // ------------------------------------------------------------------ sorting

        public static long[] Sort(long[] items, SortMode mode, PathCache pc, Func<bool> cancelled)
        {
            var arr = (long[])items.Clone();
            int n = arr.Length;
            if (n < 2) return arr;
            int col = SortModes.Column(mode);
            bool asc = SortModes.Ascending(mode);
            string[] names = new string[n];
            for (int i = 0; i < n; i++) names[i] = pc.Name(arr[i]);
            if (cancelled()) return null;

            int[] idx = new int[n];
            for (int i = 0; i < n; i++) idx[i] = i;
            Comparison<int> cmp;
            if (col == 0)
            {
                cmp = (a, b) => { int c = NaturalCompare(names[a], names[b]); return c != 0 ? c : a.CompareTo(b); };
            }
            else if (col == 3)
            {
                string[] types = new string[n];
                for (int i = 0; i < n; i++) types[i] = DocTypes.ExtLabel(names[i]);
                cmp = (a, b) =>
                {
                    int c = string.Compare(types[a], types[b], StringComparison.OrdinalIgnoreCase);
                    if (c == 0) c = NaturalCompare(names[a], names[b]);
                    return c != 0 ? c : a.CompareTo(b);
                };
            }
            else if (col == 1)
            {
                string[] locs = new string[n];
                for (int i = 0; i < n; i++) locs[i] = pc.Location(arr[i]);
                if (cancelled()) return null;
                cmp = (a, b) =>
                {
                    int c = NaturalCompare(locs[a], locs[b]);
                    if (c == 0) c = NaturalCompare(names[a], names[b]);
                    return c != 0 ? c : a.CompareTo(b);
                };
            }
            else
            {
                long[] times = new long[n];
                for (int i = 0; i < n; i++) times[i] = pc.Time(arr[i]);
                cmp = (a, b) =>
                {
                    int c = times[a].CompareTo(times[b]);
                    if (c == 0) c = NaturalCompare(names[a], names[b]);
                    return c != 0 ? c : a.CompareTo(b);
                };
            }
            Comparison<int> final = asc ? cmp : (a, b) => cmp(b, a);
            Array.Sort(idx, Comparer<int>.Create(final));
            if (cancelled()) return null;
            var outArr = new long[n];
            for (int i = 0; i < n; i++) outArr[i] = arr[idx[i]];
            return outArr;
        }

        /// <summary>Explorer-like natural order: case-insensitive, digit runs compared by value.</summary>
        public static int NaturalCompare(string x, string y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return -1;
            if (y == null) return 1;
            int i = 0, j = 0, lx = x.Length, ly = y.Length;
            while (i < lx && j < ly)
            {
                char a = x[i], b = y[j];
                bool da = a >= '0' && a <= '9', db = b >= '0' && b <= '9';
                if (da && db)
                {
                    int si = i, sj = j;
                    while (si < lx && x[si] == '0') si++;
                    while (sj < ly && y[sj] == '0') sj++;
                    int ei = si, ej = sj;
                    while (ei < lx && x[ei] >= '0' && x[ei] <= '9') ei++;
                    while (ej < ly && y[ej] >= '0' && y[ej] <= '9') ej++;
                    int la = ei - si, lb = ej - sj;
                    if (la != lb) return la < lb ? -1 : 1;
                    for (int k = 0; k < la; k++)
                    {
                        char ca = x[si + k], cb = y[sj + k];
                        if (ca != cb) return ca < cb ? -1 : 1;
                    }
                    i = ei; j = ej;
                    continue;
                }
                if (a != b)
                {
                    char ua = char.ToUpperInvariant(a), ub = char.ToUpperInvariant(b);
                    if (ua != ub) return ua < ub ? -1 : 1;
                }
                i++; j++;
            }
            if (i < lx) return 1;
            if (j < ly) return -1;
            return string.CompareOrdinal(x, y);
        }
    }
}
