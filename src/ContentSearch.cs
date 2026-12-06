using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FileFinder231
{
    internal sealed class ContentQuery
    {
        public string Text = "";
        public int Mode;              // 0 = all words, 1 = exact phrase, 2 = any word
        public bool MatchCase;
        public string NameFilter = "";
        public string Folder = "";
        public HashSet<string> Exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public long FromFt, ToFt;     // FILETIME range (0 = open)
        public long MaxBytes = 50L * 1024 * 1024;

        public string Describe()
        {
            string m = Mode == 1 ? "정확한 문구" : Mode == 2 ? "단어 중 하나" : "모든 단어";
            return "내용 '" + Text + "' (" + m + ")" + (NameFilter.Length > 0 ? " · 이름 '" + NameFilter + "'" : "") +
                   (Folder.Length > 0 ? " · 위치 " + Folder : "");
        }
    }

    /// <summary>Whitespace-insensitive text matcher (robust against line breaks / PDF spacing).</summary>
    internal sealed class ContentMatcher
    {
        private readonly List<string> terms = new List<string>();
        private readonly int mode;
        private readonly StringComparison cmp;

        public ContentMatcher(ContentQuery q)
        {
            mode = q.Mode;
            cmp = q.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (mode == 1) terms.Add(Strip(q.Text));
            else
            {
                foreach (var t in Tokens(q.Text)) { string s = Strip(t); if (s.Length > 0) terms.Add(s); }
            }
            terms.RemoveAll(t => t.Length == 0);
        }

        public bool Valid { get { return terms.Count > 0; } }

        private static IEnumerable<string> Tokens(string s)
        {
            var sb = new StringBuilder(); bool q = false;
            foreach (char c in s)
            {
                if (c == '"') { q = !q; continue; }
                if (char.IsWhiteSpace(c) && !q) { if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); } continue; }
                sb.Append(c);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        private static string Strip(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) if (!char.IsWhiteSpace(c) && c != ' ' && c != '​' && c != '﻿') sb.Append(c);
            return sb.ToString();
        }

        /// <summary>Returns a snippet around the first match, or null when there is no match.</summary>
        public string Match(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var sb = new StringBuilder(text.Length);
            var map = new int[text.Length + 1];
            int k = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c) || c == ' ' || c == '​' || c == '﻿' || c < 32) continue;
                sb.Append(c); map[k++] = i;
            }
            string flat = sb.ToString();
            int firstPos = -1, firstLen = 0;
            foreach (var t in terms)
            {
                int p = flat.IndexOf(t, cmp);
                if (p < 0)
                {
                    if (mode == 2) continue;
                    return null;
                }
                if (firstPos < 0 || p < firstPos) { firstPos = p; firstLen = t.Length; }
                if (mode == 2) break;
            }
            if (firstPos < 0) return null;
            int a = map[firstPos], b = map[Math.Min(firstPos + firstLen - 1, k - 1)] + 1;
            int s0 = Math.Max(0, a - 40), e0 = Math.Min(text.Length, b + 60);
            int ls = text.LastIndexOf('\n', Math.Max(0, a - 1)), le = text.IndexOf('\n', Math.Min(b, text.Length - 1));
            if (ls + 1 > s0 && ls < a) s0 = ls + 1;
            if (le >= b && le < e0) e0 = le;
            string snip = text.Substring(s0, e0 - s0);
            snip = System.Text.RegularExpressions.Regex.Replace(snip, @"\s+", " ").Trim();
            return (s0 > 0 ? "…" : "") + snip + (e0 < text.Length ? "…" : "");
        }
    }

    internal sealed class ContentSearcher
    {
        public volatile bool Cancel;
        public int Total, Done, Unreadable;
        public readonly List<long> Hits = new List<long>();
        public readonly Dictionary<long, string> Snippets = new Dictionary<long, string>();
        public PathCache Paths;
        public volatile bool Finished;
        public string Error;

        /// <summary>candidates: returns the files to examine (from the built-in index or from Everything).</summary>
        public void Run(Func<SearchOptions, Func<bool>, SearchResult> candidates, ContentQuery q, bool excludeHidden, List<string> excludeFolders)
        {
            try
            {
                var matcher = new ContentMatcher(q);
                if (!matcher.Valid) { Error = "찾을 내용을 입력하세요."; return; }

                var o = new SearchOptions
                {
                    Text = q.NameFilter,
                    TypeFilter = q.Exts.Count > 0 ? q.Exts : null,
                    ExcludeHidden = excludeHidden,
                    ExcludeSystem = excludeHidden,
                    ExcludeFolders = excludeFolders ?? new List<string>()
                };
                var res = candidates(o, () => Cancel);
                if (res == null) return;
                if (res.Error != null) { Error = res.Error; return; }
                Paths = res.Paths;
                string folder = (q.Folder ?? "").Trim().TrimEnd('\\');
                var cand = new List<KeyValuePair<long, string>>();
                foreach (long it in res.Files)
                {
                    string name = Paths.Name(it);
                    int dot = name.LastIndexOf('.');
                    if (dot < 0 || !ContentExtractor.Supported(name.Substring(dot + 1))) continue;
                    long t = Paths.Time(it);
                    if (q.FromFt > 0 && t < q.FromFt) continue;
                    if (q.ToFt > 0 && t >= q.ToFt) continue;
                    string loc = Paths.Location(it);
                    if (string.IsNullOrEmpty(loc)) continue;
                    if (folder.Length > 0)
                    {
                        string l = loc.TrimEnd('\\');
                        if (!(l.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
                              l.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                    }
                    cand.Add(new KeyValuePair<long, string>(it, IndexSource.Combine(loc, name)));
                }
                // newest first: recent documents are usually what people look for
                cand.Sort((x, y) => Paths.Time(y.Key).CompareTo(Paths.Time(x.Key)));
                Total = cand.Count;

                var po = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Math.Min(4, Environment.ProcessorCount)) };
                Parallel.ForEach(cand, po, (kv, state) =>
                {
                    if (Cancel) { state.Stop(); return; }
                    try
                    {
                        string real = NetDrives.Resolve(kv.Value);
                        var fi = new FileInfo(real.Length >= 240 ? Native.LongPath(real) : real);
                        if (!fi.Exists || fi.Length > q.MaxBytes) { Interlocked.Increment(ref Unreadable); return; }
                        string text = ContentExtractor.Extract(kv.Value, q.MaxBytes);
                        if (text == null) { Interlocked.Increment(ref Unreadable); return; }
                        string snip = matcher.Match(text);
                        if (snip != null)
                            lock (Hits) { Hits.Add(kv.Key); Snippets[kv.Key] = snip; }
                    }
                    catch { Interlocked.Increment(ref Unreadable); }
                    finally { Interlocked.Increment(ref Done); }
                });
            }
            catch (Exception ex) { Error = ex.Message; }
            finally { Finished = true; }
        }
    }
}
