using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace FileFinder231
{
    /// <summary>
    /// Mapped network drives (e.g. Z:) belong to the user's normal (non-elevated) logon session.
    /// When 231 File Finder runs as administrator, Windows hides those drive letters, so paths are
    /// translated to their UNC form (\\server\share) for all file access while Z:\ is still displayed.
    /// </summary>
    internal static class NetDrives
    {
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern uint GetDriveType(string root);

        private const uint DRIVE_NO_ROOT_DIR = 1, DRIVE_REMOTE = 4;

        private static readonly Dictionary<char, KeyValuePair<DateTime, string>> cache = new Dictionary<char, KeyValuePair<DateTime, string>>();

        /// <summary>Returns a path that can be opened by this process (UNC when the drive letter is not visible here).</summary>
        public static string Resolve(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length < 2 || path[1] != ':' || !char.IsLetter(path[0])) return path;
            char L = char.ToUpperInvariant(path[0]);
            string unc = UncFor(L);
            if (unc == null) return path;
            string rest = path.Length > 2 ? path.Substring(2).TrimStart('\\') : "";
            return rest.Length == 0 ? unc + "\\" : unc + "\\" + rest;
        }

        /// <summary>UNC root for a drive letter that is mapped for the user but not visible in this process; otherwise null.</summary>
        private static string UncFor(char L)
        {
            lock (cache)
            {
                KeyValuePair<DateTime, string> c;
                if (cache.TryGetValue(L, out c) && (DateTime.Now - c.Key).TotalSeconds < 60) return c.Value;
            }
            string result = null;
            try
            {
                uint t = GetDriveType(L + ":\\");
                if (t == DRIVE_NO_ROOT_DIR) result = RegistryRemotePath(L);   // letter not present in this (elevated) session
            }
            catch { }
            lock (cache) cache[L] = new KeyValuePair<DateTime, string>(DateTime.Now, result);
            return result;
        }

        private static string RegistryRemotePath(char L)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey("Network\\" + L))
                {
                    var v = k == null ? null : k.GetValue("RemotePath") as string;
                    return string.IsNullOrEmpty(v) ? null : v.TrimEnd('\\');
                }
            }
            catch { return null; }
        }

        /// <summary>Network drives known for this user: from this session and from saved mappings (HKCU\Network).</summary>
        public static List<KeyValuePair<string, string>> List()
        {
            var found = new SortedDictionary<string, string>();
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (d.DriveType != DriveType.Network) continue;
                    string letter = d.Name.Substring(0, 2).ToUpperInvariant();
                    var sb = new StringBuilder(512); int len = sb.Capacity;
                    found[letter] = WNetGetConnection(letter, sb, ref len) == 0 ? sb.ToString() : "";
                }
            }
            catch { }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey("Network"))
                {
                    if (k != null)
                        foreach (var name in k.GetSubKeyNames())
                        {
                            if (name.Length != 1) continue;
                            string letter = name.ToUpperInvariant() + ":";
                            string rp = RegistryRemotePath(name[0]);
                            if (!found.ContainsKey(letter) || string.IsNullOrEmpty(found[letter])) found[letter] = rp ?? "";
                        }
                }
            }
            catch { }
            var list = new List<KeyValuePair<string, string>>();
            foreach (var kv in found) list.Add(kv);
            return list;
        }

        public static bool IsNetworkPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path.StartsWith(@"\\")) return true;
            if (path.Length >= 2 && path[1] == ':')
            {
                try
                {
                    uint t = GetDriveType(char.ToUpperInvariant(path[0]) + ":\\");
                    return t == DRIVE_REMOTE || (t == DRIVE_NO_ROOT_DIR && RegistryRemotePath(char.ToUpperInvariant(path[0])) != null);
                }
                catch { }
            }
            return false;
        }

        // Optional system setting: make mapped drives visible to elevated programs (needs a restart).
        private const string LsaKey = @"SYSTEM\CurrentControlSet\Control\Lsa";

        public static bool LinkedConnectionsEnabled()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(LsaKey))
                    return k != null && Convert.ToInt32(k.GetValue("EnableLinkedConnections", 0)) == 1;
            }
            catch { return false; }
        }

        public static void EnableLinkedConnections()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(LsaKey, true))
                k.SetValue("EnableLinkedConnections", 1, RegistryValueKind.DWord);
        }
    }
}
