using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FileFinder231
{
    /// <summary>Simple key=value settings saved to %APPDATA%\231 File Finder\settings.ini</summary>
    internal sealed class Settings
    {
        private readonly Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "231 File Finder"); }
        }
        public static string LocalDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "231 File Finder"); }
        }
        public static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0 || line.StartsWith(";") || line.StartsWith("[")) continue;
                        s.d[line.Substring(0, eq).Trim()] = Unescape(line.Substring(eq + 1));
                    }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                sb.AppendLine("; 231 File Finder settings - made by Lee Sang Il");
                sb.AppendLine("[Settings]");
                foreach (var kv in d.OrderBy(k => k.Key)) sb.AppendLine(kv.Key + "=" + Escape(kv.Value));
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        private static string Escape(string v) { return (v ?? "").Replace("\r", " ").Replace("\n", " "); }
        private static string Unescape(string v) { return v; }

        public bool Has(string k) { return d.ContainsKey(k); }
        public string Get(string k, string def) { string v; return d.TryGetValue(k, out v) ? v : def; }
        public void Set(string k, string v) { d[k] = v ?? ""; }
        public int GetInt(string k, int def) { int v; return int.TryParse(Get(k, ""), out v) ? v : def; }
        public void SetInt(string k, int v) { d[k] = v.ToString(); }
        public bool GetBool(string k, bool def) { string v = Get(k, null); return v == null ? def : v == "1"; }
        public void SetBool(string k, bool v) { d[k] = v ? "1" : "0"; }
        public List<string> GetList(string k)
        {
            return Get(k, "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }
        public void SetList(string k, IEnumerable<string> v) { d[k] = string.Join("|", v); }
        public SortMode GetSort(string k, SortMode def)
        {
            SortMode m;
            return Enum.TryParse(Get(k, ""), out m) ? m : def;
        }
        public void SetSort(string k, SortMode m) { d[k] = m.ToString(); }

        public const string DefaultDocExt = "hwp;hwpx;hwt;doc;docx;docm;dot;dotx;xls;xlsx;xlsm;xlsb;xlt;xltx;csv;ppt;pptx;pptm;pps;ppsx;pdf;txt;rtf;odt;ods;odp;md;xml;msg;eml;cell;show";
        public const string DefaultImgExt = "jpg;jpeg;png;gif;bmp;tif;tiff;webp;heic;svg;ico;raw";
        public const string DefaultZipExt = "zip;7z;rar;alz;egg;tar;gz;bz2;xz;cab;iso";
        public const string DefaultExeExt = "exe;msi;bat;cmd;ps1;com;lnk";
        public const string DefaultMediaExt = "mp4;avi;mkv;mov;wmv;mp3;wav;flac;m4a;aac";
    }
}
