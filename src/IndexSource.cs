using System;
using System.Collections.Generic;
using System.Text;

namespace FileFinder231
{
    /// <summary>
    /// One indexed location: a whole NTFS volume (read from the MFT) or a folder (directory scan).
    /// Entries are stored as parallel arrays addressed by record number.
    /// </summary>
    internal sealed class IndexSource
    {
        public const byte F_USE = 1, F_DIR = 2, F_HIDDEN = 4, F_SYSTEM = 8, F_META = 16;
        public const int KIND_NTFS = 0, KIND_FOLDER = 1;

        public int Kind;
        public string Root;            // "C:\" or "D:\Work"
        public int RootRec;            // 5 for NTFS, 0 for folder scans
        public int Count;              // number of used slots (max record + 1)
        public string[] Names = new string[0];
        public int[] Parent = new int[0];
        public long[] MTime = new long[0]; // FILETIME (UTC)
        public byte[] Flags = new byte[0];

        // NTFS journal state
        public ulong JournalId;
        public long NextUsn;

        public volatile bool Ready;
        public volatile bool Dead;
        public bool Fallback;          // NTFS drive scanned as a folder (no admin rights)
        public DateTime LastScan = DateTime.MinValue;

        public string Key { get { return Kind + "|" + Root.ToUpperInvariant(); } }

        public IndexSource(int kind, string root)
        {
            Kind = kind;
            Root = root;
            RootRec = kind == KIND_NTFS ? 5 : 0;
        }

        public void Ensure(int n)
        {
            if (n <= Names.Length) return;
            int cap = Math.Max(n, Names.Length + Names.Length / 2 + 1024);
            Array.Resize(ref Names, cap);
            Array.Resize(ref Parent, cap);
            Array.Resize(ref MTime, cap);
            Array.Resize(ref Flags, cap);
        }

        public static string Combine(string dir, string name)
        {
            if (dir.EndsWith("\\")) return dir + name;
            return dir + "\\" + name;
        }

        /// <summary>Full path of a record, or null when the parent chain is broken.</summary>
        public string FullPath(int rec)
        {
            if (rec == RootRec) return Root;
            var parts = new List<string>();
            int cur = rec;
            for (int guard = 0; guard < 2048; guard++)
            {
                if (cur == RootRec)
                {
                    var sb = new StringBuilder(Root);
                    for (int i = parts.Count - 1; i >= 0; i--)
                    {
                        if (sb.Length > 0 && sb[sb.Length - 1] != '\\') sb.Append('\\');
                        sb.Append(parts[i]);
                    }
                    return sb.ToString();
                }
                if (cur < 0 || cur >= Count) return null;
                string n = Names[cur];
                if (n == null || (Flags[cur] & F_USE) == 0) return null;
                parts.Add(n);
                int p = Parent[cur];
                if (p == cur) return null;
                cur = p;
            }
            return null;
        }

        /// <summary>Marks NTFS metadata ($Extend tree and reserved records) so they are never shown.</summary>
        public void MarkMeta()
        {
            if (Kind != KIND_NTFS) return;
            var state = new byte[Count]; // 0 unknown, 1 normal, 2 meta
            var stack = new List<int>();
            for (int i = 0; i < Count; i++)
            {
                if ((Flags[i] & F_USE) == 0) continue;
                if (state[i] != 0) continue;
                stack.Clear();
                int cur = i;
                byte result = 1;
                for (int guard = 0; guard < 2048; guard++)
                {
                    if (cur == RootRec) { result = 1; break; }
                    if (cur < 0 || cur >= Count) { result = 1; break; }
                    if (state[cur] != 0) { result = state[cur]; break; }
                    if (cur < 24 || cur == 11) { stack.Add(cur); result = 2; break; }
                    stack.Add(cur);
                    int p = Parent[cur];
                    if (p == cur) { result = 1; break; }
                    cur = p;
                }
                foreach (int r in stack) state[r] = result;
            }
            for (int i = 0; i < Count; i++)
            {
                if (state[i] == 2) Flags[i] |= F_META;
                else Flags[i] = (byte)(Flags[i] & ~F_META);
            }
        }
    }
}
