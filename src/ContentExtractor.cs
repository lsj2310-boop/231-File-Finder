using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace FileFinder231
{
    /// <summary>
    /// Extracts searchable text from documents without any external program:
    /// text files, Office Open XML (docx/xlsx/pptx), HWPX, ODF, HWP 5.0, legacy Office (doc/xls/ppt), PDF.
    /// </summary>
    internal static class ContentExtractor
    {
        public static readonly HashSet<string> TextExt = Set("txt;csv;tsv;log;md;ini;cfg;conf;xml;json;yaml;yml;htm;html;mht;css;js;ts;cs;java;py;c;cpp;h;hpp;sql;bat;cmd;ps1;vb;vbs;sh;srt;smi;reg;properties");
        public static readonly HashSet<string> OoxmlExt = Set("docx;docm;dotx;xlsx;xlsm;xltx;pptx;pptm;ppsx;potx");
        public static readonly HashSet<string> OdfExt = Set("odt;ods;odp");
        public static readonly HashSet<string> OleExt = Set("doc;dot;xls;xlt;ppt;pps;pot");

        private static HashSet<string> Set(string s)
        {
            return new HashSet<string>(s.Split(';'), StringComparer.OrdinalIgnoreCase);
        }

        public static bool Supported(string ext)
        {
            ext = ext.ToLowerInvariant();
            return TextExt.Contains(ext) || OoxmlExt.Contains(ext) || OdfExt.Contains(ext) || OleExt.Contains(ext) ||
                   ext == "hwp" || ext == "hwpx" || ext == "pdf" || ext == "rtf";
        }

        private static Stream OpenShared(string path)
        {
            path = NetDrives.Resolve(path);
            return new FileStream(path.Length >= 240 ? Native.LongPath(path) : path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        }

        private static byte[] ReadAll(string path, long max)
        {
            using (var s = OpenShared(path))
            {
                long len = Math.Min(s.Length, max);
                var b = new byte[len];
                int done = 0;
                while (done < len)
                {
                    int r = s.Read(b, done, (int)(len - done));
                    if (r <= 0) break;
                    done += r;
                }
                if (done < len) Array.Resize(ref b, done);
                return b;
            }
        }

        /// <summary>Returns the text of the file, or null when the type is unsupported / unreadable.</summary>
        public static string Extract(string path, long maxBytes)
        {
            string ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            try
            {
                if (TextExt.Contains(ext)) return DecodeText(ReadAll(path, maxBytes));
                if (ext == "rtf") return Rtf(DecodeText(ReadAll(path, maxBytes)));
                if (OoxmlExt.Contains(ext)) return Ooxml(path, ext);
                if (OdfExt.Contains(ext)) return ZipXml(path, n => n == "content.xml");
                if (ext == "hwpx") return ZipXml(path, n => n.StartsWith("Contents/section", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml"));
                if (ext == "hwp") return Hwp5.Extract(ReadAll(path, maxBytes));
                if (OleExt.Contains(ext)) return LegacyOffice(ReadAll(path, maxBytes), ext);
                if (ext == "pdf") return PdfText.Extract(ReadAll(path, maxBytes));
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------------ plain text

        private static Encoding cp949;
        private static Encoding Cp949
        {
            get
            {
                if (cp949 == null)
                {
                    try { cp949 = Encoding.GetEncoding(949); } catch { cp949 = Encoding.Default; }
                }
                return cp949;
            }
        }

        public static string DecodeText(byte[] b)
        {
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            try { return new UTF8Encoding(false, true).GetString(b); }
            catch (DecoderFallbackException) { return Cp949.GetString(b); }
        }

        private static string Rtf(string s)
        {
            // rough: unicode escapes \uN, hex escapes \'xx (cp949 pairs), drop control words
            var sb = new StringBuilder();
            var bytes = new List<byte>();
            Action flush = () => { if (bytes.Count > 0) { sb.Append(Cp949.GetString(bytes.ToArray())); bytes.Clear(); } };
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char n = s[i + 1];
                    if (n == '\'' && i + 3 < s.Length)
                    {
                        int v;
                        if (int.TryParse(s.Substring(i + 2, 2), System.Globalization.NumberStyles.HexNumber, null, out v)) bytes.Add((byte)v);
                        i += 3; continue;
                    }
                    flush();
                    if (n == 'u' && i + 2 < s.Length && (char.IsDigit(s[i + 2]) || s[i + 2] == '-'))
                    {
                        int j = i + 2; while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '-')) j++;
                        int v; if (int.TryParse(s.Substring(i + 2, j - i - 2), out v)) sb.Append((char)(v < 0 ? v + 65536 : v));
                        i = j; if (i < s.Length && s[i] == '?') { } else i--; continue;
                    }
                    if (char.IsLetter(n))
                    {
                        int j = i + 1; while (j < s.Length && char.IsLetter(s[j])) j++;
                        string word = s.Substring(i + 1, j - i - 1);
                        while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '-')) j++;
                        if (j < s.Length && s[j] == ' ') j++;
                        if (word == "par" || word == "line" || word == "cell" || word == "row") sb.Append('\n');
                        if (word == "tab") sb.Append('\t');
                        i = j - 1; continue;
                    }
                    i++; continue;
                }
                flush();
                if (c == '{' || c == '}' || c == '\r' || c == '\n') continue;
                sb.Append(c);
            }
            flush();
            return sb.ToString();
        }

        // ------------------------------------------------------------------ zip + xml

        private static string Ooxml(string path, string ext)
        {
            char k = ext[0];
            Func<string, bool> pick;
            if (k == 'd') pick = n => n.StartsWith("word/") && n.EndsWith(".xml") &&
                (n == "word/document.xml" || n.StartsWith("word/header") || n.StartsWith("word/footer") || n == "word/footnotes.xml" || n == "word/endnotes.xml" || n == "word/comments.xml");
            else if (k == 'x') pick = n => n == "xl/sharedStrings.xml" || (n.StartsWith("xl/worksheets/sheet") && n.EndsWith(".xml")) || n == "xl/workbook.xml";
            else pick = n => (n.StartsWith("ppt/slides/slide") || n.StartsWith("ppt/notesSlides/notesSlide")) && n.EndsWith(".xml");
            return ZipXml(path, pick);
        }

        private static readonly HashSet<string> BreakTags = Set("p;si;c;tc;tr;br;cr;row;table-cell;table-row;h;tab;lineBreak");

        private static string ZipXml(string path, Func<string, bool> pick)
        {
            var sb = new StringBuilder();
            using (var fs = OpenShared(path))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                foreach (var e in zip.Entries.OrderBy(x => x.FullName, StringComparer.Ordinal))
                {
                    if (!pick(e.FullName.Replace('\\', '/'))) continue;
                    using (var s = e.Open())
                        XmlText(s, sb);
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }

        private static void XmlText(Stream s, StringBuilder sb)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true };
            using (var r = XmlReader.Create(s, settings))
            {
                while (r.Read())
                {
                    switch (r.NodeType)
                    {
                        case XmlNodeType.Text:
                        case XmlNodeType.CDATA:
                            sb.Append(r.Value); break;
                        case XmlNodeType.Element:
                            if (r.IsEmptyElement && BreakTags.Contains(r.LocalName)) sb.Append(r.LocalName == "tab" ? '\t' : '\n');
                            break;
                        case XmlNodeType.EndElement:
                            if (BreakTags.Contains(r.LocalName)) sb.Append('\n');
                            break;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ legacy office (OLE)

        private static string LegacyOffice(byte[] data, string ext)
        {
            var cfb = new Cfb(data);
            string[] names = { "WordDocument", "Workbook", "Book", "PowerPoint Document" };
            var sb = new StringBuilder();
            foreach (var e in cfb.Entries)
            {
                if (e.Type != 2 || !names.Contains(e.Name)) continue;
                byte[] s = cfb.Read(e);
                ScanUtf16(s, sb);
                sb.Append('\n');
                ScanAnsi(s, sb);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static bool TextChar(char c)
        {
            if (c == '\t' || c == '\r' || c == '\n') return true;
            if (c < 0x20 || (c >= 0x7F && c < 0xA0)) return false;
            if (c >= 0xD800 && c <= 0xF8FF) return false;   // surrogates & private use
            return c < 0xFFF0;
        }

        /// <summary>Collects runs of UTF-16LE text (both byte alignments).</summary>
        public static void ScanUtf16(byte[] b, StringBuilder sb)
        {
            for (int start = 0; start < 2; start++)
            {
                var run = new StringBuilder();
                for (int i = start; i + 1 < b.Length; i += 2)
                {
                    char c = (char)(b[i] | (b[i + 1] << 8));
                    if (TextChar(c)) { run.Append(c); continue; }
                    if (Plausible(run)) { sb.Append(run).Append('\n'); }
                    run.Clear();
                }
                if (Plausible(run)) sb.Append(run).Append('\n');
            }
        }

        /// <summary>True for runs that look like real text (mostly Hangul / ASCII), not decoded binary.</summary>
        private static bool Plausible(StringBuilder run)
        {
            if (run.Length < 2) return false;
            int good = 0;
            for (int i = 0; i < run.Length; i++)
            {
                char c = run[i];
                if ((c >= 0x20 && c < 0x7F) || (c >= 0xAC00 && c <= 0xD7A3) || c == '\t' || c == '\r' || c == '\n' ||
                    (c >= 0x3000 && c <= 0x303F) || (c >= 0xFF01 && c <= 0xFF5E) || c == '\u00B7' || (c >= 0x2010 && c <= 0x2027)) good++;
            }
            return good * 10 >= run.Length * 8;
        }

        /// <summary>Collects runs of 8-bit text (Latin / compressed strings, also CP949 Korean).</summary>
        public static void ScanAnsi(byte[] b, StringBuilder sb)
        {
            int i = 0;
            while (i < b.Length)
            {
                int s = i;
                while (i < b.Length && (b[i] >= 0x20 && b[i] < 0x7F || b[i] == 9 || b[i] == 10 || b[i] == 13 || b[i] >= 0xA1 && b[i] <= 0xFE)) i++;
                if (i - s >= 4) sb.Append(Cp949.GetString(b, s, i - s)).Append('\n');
                i++;
            }
        }
    }

    // ====================================================================== OLE compound file

    internal sealed class Cfb
    {
        public sealed class Entry
        {
            public string Name; public int Type; public int Left, Right, Child; public int Start; public long Size; public int Index;
        }

        private readonly byte[] d;
        private readonly int secSize, miniSecSize;
        private readonly uint miniCutoff;
        private readonly int[] fat;
        private int[] miniFat;
        private byte[] miniStream;
        public readonly List<Entry> Entries = new List<Entry>();

        public Cfb(byte[] data)
        {
            d = data;
            if (data.Length < 512 || BitConverter.ToUInt64(data, 0) != 0xE11AB1A1E011CFD0UL) throw new InvalidDataException("OLE 아님");
            secSize = 1 << BitConverter.ToUInt16(d, 0x1E);
            miniSecSize = 1 << BitConverter.ToUInt16(d, 0x20);
            int nFat = BitConverter.ToInt32(d, 0x2C);
            int dirStart = BitConverter.ToInt32(d, 0x30);
            miniCutoff = BitConverter.ToUInt32(d, 0x38);
            int miniFatStart = BitConverter.ToInt32(d, 0x3C);
            int difatStart = BitConverter.ToInt32(d, 0x44);

            var fatSecs = new List<int>();
            for (int i = 0; i < 109 && fatSecs.Count < nFat; i++)
            {
                int s = BitConverter.ToInt32(d, 0x4C + i * 4);
                if (s >= 0) fatSecs.Add(s);
            }
            int ds = difatStart; int guard = 0;
            while (ds >= 0 && fatSecs.Count < nFat && guard++ < 10000)
            {
                int off = SecOff(ds);
                if (off + secSize > d.Length) break;
                for (int i = 0; i < secSize / 4 - 1 && fatSecs.Count < nFat; i++)
                {
                    int s = BitConverter.ToInt32(d, off + i * 4);
                    if (s >= 0) fatSecs.Add(s);
                }
                ds = BitConverter.ToInt32(d, off + secSize - 4);
            }
            var f = new List<int>();
            foreach (int s in fatSecs)
            {
                int off = SecOff(s);
                for (int i = 0; i < secSize / 4 && off + i * 4 + 4 <= d.Length; i++) f.Add(BitConverter.ToInt32(d, off + i * 4));
            }
            fat = f.ToArray();

            byte[] dir = Chain(dirStart, -1);
            for (int i = 0; i + 128 <= dir.Length; i += 128)
            {
                int nl = BitConverter.ToUInt16(dir, i + 0x40);
                var e = new Entry
                {
                    Name = nl >= 2 ? Encoding.Unicode.GetString(dir, i, Math.Min(64, nl) - 2) : "",
                    Type = dir[i + 0x42],
                    Left = BitConverter.ToInt32(dir, i + 0x44),
                    Right = BitConverter.ToInt32(dir, i + 0x48),
                    Child = BitConverter.ToInt32(dir, i + 0x4C),
                    Start = BitConverter.ToInt32(dir, i + 0x74),
                    Size = secSize == 512 ? BitConverter.ToUInt32(dir, i + 0x78) : BitConverter.ToInt64(dir, i + 0x78),
                    Index = i / 128
                };
                Entries.Add(e);
            }
            if (Entries.Count > 0 && Entries[0].Type == 5)
            {
                miniStream = Chain(Entries[0].Start, Entries[0].Size);
                miniFat = ToInts(miniFatStart >= 0 ? Chain(miniFatStart, -1) : new byte[0]);
            }
        }

        private static int[] ToInts(byte[] b)
        {
            var r = new int[b.Length / 4];
            for (int i = 0; i < r.Length; i++) r[i] = BitConverter.ToInt32(b, i * 4);
            return r;
        }

        private int SecOff(int s) { return (s + 1) * secSize; }

        private byte[] Chain(int start, long size)
        {
            var ms = new MemoryStream();
            int s = start; int guard = 0;
            while (s >= 0 && s < fat.Length && guard++ < 2000000)
            {
                int off = SecOff(s);
                if (off >= d.Length) break;
                ms.Write(d, off, Math.Min(secSize, d.Length - off));
                if (size >= 0 && ms.Length >= size) break;
                s = fat[s];
            }
            var r = ms.ToArray();
            if (size >= 0 && r.Length > size) Array.Resize(ref r, (int)size);
            return r;
        }

        public byte[] Read(Entry e)
        {
            if (e.Size < miniCutoff && miniStream != null && e.Type == 2)
            {
                var ms = new MemoryStream();
                int s = e.Start; int guard = 0;
                while (s >= 0 && s < miniFat.Length && guard++ < 1000000 && ms.Length < e.Size)
                {
                    int off = s * miniSecSize;
                    if (off >= miniStream.Length) break;
                    ms.Write(miniStream, off, Math.Min(miniSecSize, miniStream.Length - off));
                    s = miniFat[s];
                }
                var r = ms.ToArray();
                if (r.Length > e.Size) Array.Resize(ref r, (int)e.Size);
                return r;
            }
            return Chain(e.Start, e.Size);
        }

        /// <summary>All entries below a storage (children tree).</summary>
        public List<Entry> Children(Entry storage)
        {
            var list = new List<Entry>();
            var stack = new Stack<int>();
            if (storage.Child >= 0) stack.Push(storage.Child);
            int guard = 0;
            while (stack.Count > 0 && guard++ < 100000)
            {
                int i = stack.Pop();
                if (i < 0 || i >= Entries.Count) continue;
                var e = Entries[i];
                list.Add(e);
                if (e.Left >= 0) stack.Push(e.Left);
                if (e.Right >= 0) stack.Push(e.Right);
            }
            return list;
        }

        public Entry Find(string name) { return Entries.FirstOrDefault(e => e.Name == name); }
    }

    // ====================================================================== HWP 5.0

    internal static class Hwp5
    {
        public static string Extract(byte[] data)
        {
            var cfb = new Cfb(data);
            var header = cfb.Find("FileHeader");
            if (header == null) return null;
            byte[] h = cfb.Read(header);
            if (h.Length < 40) return null;
            uint flags = BitConverter.ToUInt32(h, 36);
            bool compressed = (flags & 1) != 0;
            if ((flags & 2) != 0) return null;          // password protected
            bool distributed = (flags & 4) != 0;

            var sb = new StringBuilder();
            var body = cfb.Find(distributed ? "ViewText" : "BodyText");
            if (body != null && !distributed)
            {
                var sections = cfb.Children(body).Where(e => e.Type == 2 && e.Name.StartsWith("Section"))
                    .OrderBy(e => { int n; int.TryParse(e.Name.Substring(7), out n); return n; });
                foreach (var sec in sections)
                {
                    byte[] raw = cfb.Read(sec);
                    byte[] rec = compressed ? Inflate(raw, 0) : raw;
                    ParseRecords(rec, sb);
                }
            }
            // preview text as a fallback (also covers distributed documents)
            var prv = cfb.Find("PrvText");
            if (sb.Length == 0 && prv != null) sb.Append(Encoding.Unicode.GetString(cfb.Read(prv)));
            return sb.ToString();
        }

        public static byte[] Inflate(byte[] raw, int offset)
        {
            using (var ms = new MemoryStream(raw, offset, raw.Length - offset))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var outMs = new MemoryStream())
            {
                try { ds.CopyTo(outMs); } catch { }
                return outMs.ToArray();
            }
        }

        private static void ParseRecords(byte[] b, StringBuilder sb)
        {
            int p = 0;
            while (p + 4 <= b.Length)
            {
                uint hdr = BitConverter.ToUInt32(b, p);
                int tag = (int)(hdr & 0x3FF);
                int size = (int)(hdr >> 20);
                p += 4;
                if (size == 0xFFF)
                {
                    if (p + 4 > b.Length) break;
                    size = BitConverter.ToInt32(b, p); p += 4;
                }
                if (size < 0 || p + size > b.Length) break;
                if (tag == 67) ParaText(b, p, size, sb);    // HWPTAG_PARA_TEXT
                p += size;
            }
        }

        private static void ParaText(byte[] b, int p, int size, StringBuilder sb)
        {
            int end = p + size;
            while (p + 1 < end)
            {
                char c = (char)(b[p] | (b[p + 1] << 8));
                if (c < 32)
                {
                    switch ((int)c)
                    {
                        case 0: case 10: case 13: case 24: case 25: case 26: case 27: case 28: case 29: case 30: case 31:
                            if (c == 10 || c == 13) sb.Append('\n');
                            else if (c == 30 || c == 31) sb.Append(' ');
                            p += 2; break;
                        default:
                            if (c == 9) sb.Append('\t');
                            p += 16; break;   // inline / extended control: 8 WCHARs
                    }
                    continue;
                }
                sb.Append(c);
                p += 2;
            }
            sb.Append('\n');
        }
    }

    // ====================================================================== PDF

    internal static class PdfText
    {
        private sealed class Obj { public string Body; public int StreamStart = -1, StreamEnd = -1; public byte[] Decoded; }
        private sealed class CMap { public Dictionary<int, string> Map = new Dictionary<int, string>(); public int CodeLen = 2; }

        private static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        public static string Extract(byte[] data)
        {
            string raw = Latin1.GetString(data);
            if (raw.IndexOf("/Encrypt", StringComparison.Ordinal) >= 0 && Regex.IsMatch(raw, @"trailer[\s\S]{0,400}/Encrypt|/Encrypt\s+\d+\s+\d+\s+R")) return null;
            var objs = new Dictionary<int, Obj>();
            foreach (Match m in Regex.Matches(raw, @"(?<![0-9])(\d+)\s+(\d+)\s+obj\b"))
            {
                int num = int.Parse(m.Groups[1].Value);
                int start = m.Index + m.Length;
                int end = raw.IndexOf("endobj", start, StringComparison.Ordinal);
                if (end < 0) end = raw.Length;
                var o = new Obj();
                int st = raw.IndexOf("stream", start, StringComparison.Ordinal);
                if (st >= 0 && st < end && (st + 6 < raw.Length) && (raw[st + 6] == '\r' || raw[st + 6] == '\n'))
                {
                    o.Body = raw.Substring(start, st - start);
                    int ds = st + 6;
                    if (raw[ds] == '\r') ds++;
                    if (ds < raw.Length && raw[ds] == '\n') ds++;
                    int es = raw.IndexOf("endstream", ds, StringComparison.Ordinal);
                    if (es < 0) es = end;
                    // prefer /Length when it is a direct number
                    var lm = Regex.Match(o.Body, @"/Length\s+(\d+)(?!\s+\d+\s+R)");
                    int len;
                    if (lm.Success && int.TryParse(lm.Groups[1].Value, out len) && ds + len <= raw.Length && len <= es - ds + 2) es = ds + len;
                    o.StreamStart = ds; o.StreamEnd = es;
                    if (end < es) end = raw.IndexOf("endobj", es, StringComparison.Ordinal);
                }
                else o.Body = raw.Substring(start, Math.Max(0, end - start));
                objs[num] = o;
            }

            // objects packed in object streams (PDF 1.5+)
            foreach (var o in objs.Values.ToList())
            {
                if (o.StreamStart < 0 || !Regex.IsMatch(o.Body, @"/Type\s*/ObjStm")) continue;
                byte[] dec = Decode(data, o);
                if (dec == null) continue;
                string s = Latin1.GetString(dec);
                int n = IntVal(o.Body, "N"), first = IntVal(o.Body, "First");
                if (n <= 0 || first <= 0 || first > s.Length) continue;
                var nums = Regex.Matches(s.Substring(0, first), @"\d+").Cast<Match>().Select(x => int.Parse(x.Value)).ToList();
                for (int i = 0; i + 1 < nums.Count && i / 2 < n; i += 2)
                {
                    int on = nums[i], off = first + nums[i + 1];
                    int next = i + 3 < nums.Count ? first + nums[i + 3] : s.Length;
                    if (off >= s.Length || next > s.Length || next < off) continue;
                    if (!objs.ContainsKey(on)) objs[on] = new Obj { Body = s.Substring(off, next - off) };
                }
            }

            // fonts with ToUnicode maps
            var cmapByObj = new Dictionary<int, CMap>();
            Func<int, CMap> fontCMap = fontObj =>
            {
                CMap cm;
                if (cmapByObj.TryGetValue(fontObj, out cm)) return cm;
                cm = null;
                Obj fo;
                if (objs.TryGetValue(fontObj, out fo))
                {
                    var tu = Regex.Match(fo.Body, @"/ToUnicode\s+(\d+)\s+\d+\s+R");
                    Obj co;
                    if (tu.Success && objs.TryGetValue(int.Parse(tu.Groups[1].Value), out co))
                    {
                        var dec = Decode(data, co);
                        if (dec != null) cm = ParseCMap(Latin1.GetString(dec));
                    }
                    if (cm == null && fo.Body.Contains("/Identity-H")) cm = new CMap { CodeLen = 2 };
                }
                cmapByObj[fontObj] = cm;
                return cm;
            };

            var sb = new StringBuilder();
            var pages = objs.Where(kv => Regex.IsMatch(kv.Value.Body, @"/Type\s*/Page(?![a-zA-Z])")).OrderBy(kv => kv.Key).ToList();
            foreach (var kv in pages)
            {
                var fonts = new Dictionary<string, CMap>();
                string res = Resources(objs, kv.Value.Body);
                if (res != null)
                {
                    string fontDict = DictValue(objs, res, "Font");
                    if (fontDict != null)
                        foreach (Match fm in Regex.Matches(fontDict, @"/([^\s/<>\[\]()]+)\s+(\d+)\s+\d+\s+R"))
                            fonts[fm.Groups[1].Value] = fontCMap(int.Parse(fm.Groups[2].Value));
                }
                foreach (int cref in ContentRefs(objs, kv.Value.Body))
                {
                    Obj co;
                    if (!objs.TryGetValue(cref, out co)) continue;
                    var dec = Decode(data, co);
                    if (dec != null) ParseContent(Latin1.GetString(dec), fonts, null, sb);
                }
                sb.Append('\n');
            }

            if (sb.ToString().Trim().Length == 0)
            {
                // fallback: every stream that looks like page content, with all ToUnicode maps merged
                var merged = new CMap();
                foreach (var o in objs.Values)
                {
                    if (o.StreamStart < 0) continue;
                    var dec = Decode(data, o);
                    if (dec == null) continue;
                    string s = Latin1.GetString(dec);
                    if (s.Contains("begincmap"))
                    {
                        var cm = ParseCMap(s);
                        merged.CodeLen = cm.CodeLen;
                        foreach (var p in cm.Map) if (!merged.Map.ContainsKey(p.Key)) merged.Map[p.Key] = p.Value;
                    }
                }
                foreach (var o in objs.Values)
                {
                    if (o.StreamStart < 0) continue;
                    var dec = Decode(data, o);
                    if (dec == null) continue;
                    string s = Latin1.GetString(dec);
                    if (s.Contains("BT") && (s.Contains("Tj") || s.Contains("TJ")))
                        ParseContent(s, new Dictionary<string, CMap>(), merged.Map.Count > 0 ? merged : null, sb);
                }
            }
            return sb.ToString();
        }

        private static int IntVal(string body, string key)
        {
            var m = Regex.Match(body, "/" + key + @"\s+(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : -1;
        }

        private static string Resolve(Dictionary<int, Obj> objs, string valueStart)
        {
            var m = Regex.Match(valueStart, @"^\s*(\d+)\s+\d+\s+R");
            if (m.Success)
            {
                Obj o;
                return objs.TryGetValue(int.Parse(m.Groups[1].Value), out o) ? o.Body : null;
            }
            return valueStart;
        }

        /// <summary>Value of /Key in a dictionary text — inline &lt;&lt;...&gt;&gt; or an indirect reference.</summary>
        private static string DictValue(Dictionary<int, Obj> objs, string dict, string key)
        {
            var m = Regex.Match(dict, "/" + key + @"(?![A-Za-z])\s*");
            if (!m.Success) return null;
            int p = m.Index + m.Length;
            string rest = dict.Substring(p);
            var r = Regex.Match(rest, @"^(\d+)\s+\d+\s+R");
            if (r.Success) return Resolve(objs, rest);
            if (rest.StartsWith("<<")) return Balanced(rest);
            return null;
        }

        private static string Balanced(string s)
        {
            int depth = 0;
            for (int i = 0; i + 1 < s.Length; i++)
            {
                if (s[i] == '<' && s[i + 1] == '<') { depth++; i++; }
                else if (s[i] == '>' && s[i + 1] == '>') { depth--; i++; if (depth == 0) return s.Substring(0, i + 1); }
            }
            return s;
        }

        private static string Resources(Dictionary<int, Obj> objs, string pageBody)
        {
            string body = pageBody;
            for (int guard = 0; guard < 32 && body != null; guard++)
            {
                string r = DictValue(objs, body, "Resources");
                if (r != null) return r;
                var pm = Regex.Match(body, @"/Parent\s+(\d+)\s+\d+\s+R");
                if (!pm.Success) return null;
                Obj o;
                body = objs.TryGetValue(int.Parse(pm.Groups[1].Value), out o) ? o.Body : null;
            }
            return null;
        }

        private static IEnumerable<int> ContentRefs(Dictionary<int, Obj> objs, string pageBody)
        {
            var m = Regex.Match(pageBody, @"/Contents\s*(\[[^\]]*\]|\d+\s+\d+\s+R)");
            if (!m.Success) yield break;
            string v = m.Groups[1].Value;
            if (!v.StartsWith("["))
            {
                int n = int.Parse(Regex.Match(v, @"\d+").Value);
                Obj o;
                if (objs.TryGetValue(n, out o) && o.StreamStart < 0 && o.Body.TrimStart().StartsWith("["))
                    v = o.Body; // array object
                else { yield return n; yield break; }
            }
            foreach (Match r in Regex.Matches(v, @"(\d+)\s+\d+\s+R")) yield return int.Parse(r.Groups[1].Value);
        }

        private static byte[] Decode(byte[] data, Obj o)
        {
            if (o.Decoded != null) return o.Decoded;
            if (o.StreamStart < 0 || o.StreamEnd <= o.StreamStart) return null;
            var raw = new byte[o.StreamEnd - o.StreamStart];
            Buffer.BlockCopy(data, o.StreamStart, raw, 0, raw.Length);
            var fm = Regex.Match(o.Body, @"/Filter\s*(\[[^\]]*\]|/[A-Za-z0-9]+)");
            if (!fm.Success) return o.Decoded = raw;
            var filters = Regex.Matches(fm.Groups[1].Value, @"/([A-Za-z0-9]+)").Cast<Match>().Select(x => x.Groups[1].Value).ToList();
            foreach (var f in filters)
            {
                if (f == "FlateDecode" || f == "Fl")
                {
                    int skip = raw.Length > 2 && (raw[0] & 0x0F) == 8 ? 2 : 0;
                    raw = Hwp5.Inflate(raw, skip);
                }
                else return null;   // images, LZW, etc. are not text
            }
            return o.Decoded = raw;
        }

        private static CMap ParseCMap(string s)
        {
            var cm = new CMap();
            var cs = Regex.Match(s, @"begincodespacerange\s*<([0-9A-Fa-f]+)>");
            if (cs.Success) cm.CodeLen = Math.Max(1, cs.Groups[1].Value.Length / 2);
            foreach (Match blk in Regex.Matches(s, @"beginbfchar([\s\S]*?)endbfchar"))
                foreach (Match m in Regex.Matches(blk.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]*)>"))
                    cm.Map[Hex(m.Groups[1].Value)] = Utf16(m.Groups[2].Value);
            foreach (Match blk in Regex.Matches(s, @"beginbfrange([\s\S]*?)endbfrange"))
                foreach (Match m in Regex.Matches(blk.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*(<[0-9A-Fa-f]*>|\[[^\]]*\])"))
                {
                    int lo = Hex(m.Groups[1].Value), hi = Hex(m.Groups[2].Value);
                    if (hi < lo || hi - lo > 65535) continue;
                    string dst = m.Groups[3].Value;
                    if (dst.StartsWith("["))
                    {
                        var items = Regex.Matches(dst, @"<([0-9A-Fa-f]*)>").Cast<Match>().ToList();
                        for (int i = 0; i < items.Count && lo + i <= hi; i++) cm.Map[lo + i] = Utf16(items[i].Groups[1].Value);
                    }
                    else
                    {
                        string h = dst.Trim('<', '>');
                        if (h.Length < 4) continue;
                        string prefix = Utf16(h.Substring(0, h.Length - 4));
                        int last = Hex(h.Substring(h.Length - 4));
                        for (int c = lo; c <= hi; c++) cm.Map[c] = prefix + (char)(last + (c - lo));
                    }
                }
            return cm;
        }

        private static int Hex(string h) { int v = 0; foreach (char c in h) v = v * 16 + Convert.ToInt32(c.ToString(), 16); return v; }

        private static string Utf16(string h)
        {
            var sb = new StringBuilder();
            for (int i = 0; i + 4 <= h.Length; i += 4) sb.Append((char)Hex(h.Substring(i, 4)));
            if (h.Length == 2) sb.Append((char)Hex(h));
            return sb.ToString();
        }

        private static void ParseContent(string s, Dictionary<string, CMap> fonts, CMap fallback, StringBuilder sb)
        {
            CMap cur = fallback;
            var ops = new List<object>();
            int i = 0, n = s.Length;
            while (i < n)
            {
                char c = s[i];
                if (c == '%') { while (i < n && s[i] != '\n' && s[i] != '\r') i++; continue; }
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '(')
                {
                    var bytes = new List<byte>();
                    int depth = 1; i++;
                    while (i < n && depth > 0)
                    {
                        char ch = s[i];
                        if (ch == '\\' && i + 1 < n)
                        {
                            char e = s[i + 1]; i += 2;
                            switch (e)
                            {
                                case 'n': bytes.Add(10); break;
                                case 'r': bytes.Add(13); break;
                                case 't': bytes.Add(9); break;
                                case 'b': bytes.Add(8); break;
                                case 'f': bytes.Add(12); break;
                                case '\r': if (i < n && s[i] == '\n') i++; break;
                                case '\n': break;
                                default:
                                    if (e >= '0' && e <= '7')
                                    {
                                        int v = e - '0', k = 0;
                                        while (k < 2 && i < n && s[i] >= '0' && s[i] <= '7') { v = v * 8 + (s[i] - '0'); i++; k++; }
                                        bytes.Add((byte)v);
                                    }
                                    else bytes.Add((byte)e);
                                    break;
                            }
                            continue;
                        }
                        if (ch == '(') depth++;
                        else if (ch == ')') { depth--; if (depth == 0) { i++; break; } }
                        bytes.Add((byte)ch); i++;
                    }
                    ops.Add(bytes.ToArray());
                    continue;
                }
                if (c == '<' && i + 1 < n && s[i + 1] != '<')
                {
                    int e = s.IndexOf('>', i);
                    if (e < 0) break;
                    string h = Regex.Replace(s.Substring(i + 1, e - i - 1), @"\s", "");
                    if (h.Length % 2 == 1) h += "0";
                    var b = new byte[h.Length / 2];
                    for (int k = 0; k < b.Length; k++) b[k] = (byte)Hex(h.Substring(k * 2, 2));
                    ops.Add(b); i = e + 1; continue;
                }
                if (c == '<' || c == '>') { i += 2; ops.Clear(); continue; }
                if (c == '[') { ops.Add("["); i++; continue; }
                if (c == ']') { ops.Add("]"); i++; continue; }
                if (c == '/')
                {
                    int st = ++i;
                    while (i < n && !char.IsWhiteSpace(s[i]) && "/[]()<>{}%".IndexOf(s[i]) < 0) i++;
                    ops.Add(new Name(s.Substring(st, i - st)));
                    continue;
                }
                if (char.IsDigit(c) || c == '-' || c == '+' || c == '.')
                {
                    int st = i++;
                    while (i < n && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                    double v; double.TryParse(s.Substring(st, i - st), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
                    ops.Add(v);
                    continue;
                }
                {
                    int st = i;
                    while (i < n && !char.IsWhiteSpace(s[i]) && "/[]()<>{}%".IndexOf(s[i]) < 0) i++;
                    if (i == st) { i++; continue; }
                    string op = s.Substring(st, i - st);
                    switch (op)
                    {
                        case "Tf":
                            if (ops.Count >= 2 && ops[ops.Count - 2] is Name)
                            {
                                CMap cm;
                                cur = fonts.TryGetValue(((Name)ops[ops.Count - 2]).Value, out cm) ? cm : fallback;
                            }
                            break;
                        case "Tj": case "'": case "\"":
                            if (op != "Tj") sb.Append('\n');
                            if (ops.Count > 0 && ops[ops.Count - 1] is byte[]) sb.Append(DecodeStr((byte[])ops[ops.Count - 1], cur));
                            break;
                        case "TJ":
                            int open = ops.LastIndexOf("[");
                            for (int k = open + 1; k < ops.Count; k++)
                            {
                                if (ops[k] is byte[]) sb.Append(DecodeStr((byte[])ops[k], cur));
                                else if (ops[k] is double && (double)ops[k] < -250) sb.Append(' ');
                            }
                            break;
                        case "Td": case "TD": case "T*": case "Tm": case "ET":
                            sb.Append('\n'); break;
                    }
                    ops.Clear();
                }
            }
        }

        private sealed class Name { public readonly string Value; public Name(string v) { Value = v; } }

        private static string DecodeStr(byte[] b, CMap cm)
        {
            var sb = new StringBuilder();
            if (cm == null)
            {
                foreach (byte x in b) sb.Append(x >= 32 || x == 9 ? (char)x : ' ');
                return sb.ToString();
            }
            int len = cm.CodeLen;
            for (int i = 0; i + len <= b.Length; i += len)
            {
                int code = 0;
                for (int k = 0; k < len; k++) code = (code << 8) | b[i + k];
                string u;
                if (cm.Map.TryGetValue(code, out u)) sb.Append(u);
                else if (len == 1 && code >= 32) sb.Append((char)code);
            }
            return sb.ToString();
        }
    }
}
