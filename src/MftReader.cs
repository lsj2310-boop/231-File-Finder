using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FileFinder231
{
    internal interface IBlockReader : IDisposable
    {
        void Read(long offset, byte[] buffer, int count);
    }

    /// <summary>Raw volume reader (\\.\C:) — requires administrator rights.</summary>
    internal sealed class VolumeReader : IBlockReader
    {
        private readonly SafeFileHandle h;
        public VolumeReader(string driveLetter)
        {
            h = Native.CreateFile(@"\\.\" + driveLetter.TrimEnd('\\'), Native.GENERIC_READ,
                Native.FILE_SHARE_READ | Native.FILE_SHARE_WRITE | Native.FILE_SHARE_DELETE,
                IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid) throw new IOException("볼륨을 열 수 없습니다: " + driveLetter + " (오류 " +
                System.Runtime.InteropServices.Marshal.GetLastWin32Error() + ")");
        }
        public void Read(long offset, byte[] buffer, int count)
        {
            long np;
            if (!Native.SetFilePointerEx(h, offset, out np, 0)) throw new IOException("Seek 실패");
            int done = 0;
            byte[] tmp = buffer;
            while (done < count)
            {
                int r;
                if (done == 0)
                {
                    if (!Native.ReadFile(h, tmp, count, out r, IntPtr.Zero)) throw new IOException("ReadFile 실패");
                }
                else
                {
                    // rare partial read: read the remainder into a temp buffer
                    byte[] rest = new byte[count - done];
                    if (!Native.ReadFile(h, rest, rest.Length, out r, IntPtr.Zero)) throw new IOException("ReadFile 실패");
                    Buffer.BlockCopy(rest, 0, buffer, done, r);
                }
                if (r <= 0) throw new IOException("ReadFile EOF");
                done += r;
            }
        }
        public void Dispose() { h.Dispose(); }
    }

    /// <summary>Image file reader — used for testing.</summary>
    internal sealed class StreamBlockReader : IBlockReader
    {
        private readonly Stream s;
        public StreamBlockReader(Stream s) { this.s = s; }
        public void Read(long offset, byte[] buffer, int count)
        {
            s.Position = offset;
            int done = 0;
            while (done < count)
            {
                int r = s.Read(buffer, done, count - done);
                if (r <= 0) throw new IOException("EOF");
                done += r;
            }
        }
        public void Dispose() { s.Dispose(); }
    }

    /// <summary>
    /// Reads the NTFS Master File Table directly (the same approach Everything uses) and fills an IndexSource.
    /// </summary>
    internal static class MftReader
    {
        private const int CHUNK = 4 * 1024 * 1024;

        public static void Read(IBlockReader vr, IndexSource src, Action<int> progress)
        {
            byte[] boot = new byte[512];
            vr.Read(0, boot, 512);
            if (Encoding.ASCII.GetString(boot, 3, 4) != "NTFS") throw new IOException("NTFS 볼륨이 아닙니다.");
            int bps = BitConverter.ToUInt16(boot, 0x0B);
            int spc = boot[0x0D];
            if (spc > 0x80) spc = 1 << (256 - spc);
            long clusterSize = (long)bps * spc;
            long mftLcn = BitConverter.ToInt64(boot, 0x30);
            sbyte cpr = (sbyte)boot[0x40];
            int recSize = cpr > 0 ? (int)(cpr * clusterSize) : 1 << (-cpr);

            int firstRead = (int)Math.Max(recSize, bps);
            byte[] rec0 = new byte[firstRead];
            vr.Read(mftLcn * clusterSize, rec0, firstRead);
            if (!Fixup(rec0, 0, recSize)) throw new IOException("MFT 레코드 0 손상");

            // locate the unnamed $DATA attribute of $MFT
            List<long[]> runs = null;
            long dataSize = 0;
            int a = BitConverter.ToUInt16(rec0, 0x14);
            while (a + 16 <= recSize)
            {
                uint type = BitConverter.ToUInt32(rec0, a);
                if (type == 0xFFFFFFFF) break;
                int len = (int)BitConverter.ToUInt32(rec0, a + 4);
                if (len <= 0) break;
                if (type == 0x80 && rec0[a + 8] != 0 && rec0[a + 9] == 0)
                {
                    int runOff = BitConverter.ToUInt16(rec0, a + 0x20);
                    dataSize = BitConverter.ToInt64(rec0, a + 0x30);
                    runs = DecodeRuns(rec0, a + runOff, a + len);
                    break;
                }
                a += len;
            }
            if (runs == null) throw new IOException("$MFT 데이터 위치를 찾지 못했습니다.");

            long total = dataSize / recSize;
            if (total > int.MaxValue - 16) throw new IOException("MFT가 너무 큽니다.");
            int n = (int)total;
            src.Ensure(n);
            src.Count = n;
            byte[] rank = new byte[n];

            int chunk = CHUNK - (CHUNK % recSize);
            byte[] buf = new byte[chunk];
            long vpos = 0;
            int lastPct = -1;
            while (vpos < dataSize)
            {
                int toRead = (int)Math.Min(chunk, dataSize - vpos);
                toRead -= toRead % recSize;
                if (toRead <= 0) break;
                ReadVirtual(vr, runs, clusterSize, vpos, buf, toRead);
                int baseRec = (int)(vpos / recSize);
                int cnt = toRead / recSize;
                for (int i = 0; i < cnt; i++)
                    ParseRecord(buf, i * recSize, recSize, baseRec + i, src, rank);
                vpos += toRead;
                int pct = (int)(vpos * 100 / dataSize);
                if (pct != lastPct && progress != null) { lastPct = pct; progress(pct); }
            }
            src.MarkMeta();
        }

        private static void ReadVirtual(IBlockReader vr, List<long[]> runs, long clusterSize, long vpos, byte[] buf, int count)
        {
            int done = 0;
            long runStart = 0;
            foreach (var run in runs)
            {
                long runBytes = run[1] * clusterSize;
                long runEnd = runStart + runBytes;
                long want = vpos + done;
                if (want < runEnd && done < count)
                {
                    long inRun = want - runStart;
                    int take = (int)Math.Min(count - done, runBytes - inRun);
                    if (run[0] < 0)
                        Array.Clear(buf, done, take);
                    else if (done == 0)
                        vr.Read(run[0] * clusterSize + inRun, buf, take);
                    else
                    {
                        byte[] tmp = new byte[take];
                        vr.Read(run[0] * clusterSize + inRun, tmp, take);
                        Buffer.BlockCopy(tmp, 0, buf, done, take);
                    }
                    done += take;
                }
                runStart = runEnd;
                if (done >= count) return;
            }
            if (done < count) Array.Clear(buf, done, count - done);
        }

        public static List<long[]> DecodeRuns(byte[] b, int p, int end)
        {
            var runs = new List<long[]>();
            long lcn = 0;
            while (p < end)
            {
                byte h = b[p];
                if (h == 0) break;
                int lenSz = h & 0xF, offSz = h >> 4;
                p++;
                long len = 0;
                for (int i = 0; i < lenSz; i++) len |= (long)b[p + i] << (8 * i);
                p += lenSz;
                if (offSz == 0)
                {
                    runs.Add(new long[] { -1, len });
                }
                else
                {
                    long delta = 0;
                    for (int i = 0; i < offSz; i++) delta |= (long)b[p + i] << (8 * i);
                    if (offSz < 8 && (b[p + offSz - 1] & 0x80) != 0) delta |= -1L << (8 * offSz);
                    lcn += delta;
                    runs.Add(new long[] { lcn, len });
                }
                p += offSz;
            }
            return runs;
        }

        public static bool Fixup(byte[] b, int o, int recSize)
        {
            if (b[o] != (byte)'F' || b[o + 1] != (byte)'I' || b[o + 2] != (byte)'L' || b[o + 3] != (byte)'E') return false;
            int usaOff = BitConverter.ToUInt16(b, o + 4);
            int usaCnt = BitConverter.ToUInt16(b, o + 6);
            if (usaCnt < 2 || usaOff + usaCnt * 2 > recSize) return false;
            int stride = recSize / (usaCnt - 1);
            byte u0 = b[o + usaOff], u1 = b[o + usaOff + 1];
            for (int i = 1; i < usaCnt; i++)
            {
                int pos = o + i * stride - 2;
                if (b[pos] != u0 || b[pos + 1] != u1) return false;
                b[pos] = b[o + usaOff + 2 * i];
                b[pos + 1] = b[o + usaOff + 2 * i + 1];
            }
            return true;
        }

        private static int Rank(int ns) { return (ns == 1 || ns == 3) ? 3 : ns == 0 ? 2 : 1; }

        private static void ParseRecord(byte[] b, int o, int recSize, int recNo, IndexSource src, byte[] rank)
        {
            if (!Fixup(b, o, recSize)) return;
            int hdrFlags = BitConverter.ToUInt16(b, o + 0x16);
            if ((hdrFlags & 1) == 0) return;
            long baseRef = BitConverter.ToInt64(b, o + 0x20) & 0xFFFFFFFFFFFFL;
            int target = baseRef != 0 ? (int)baseRef : recNo;
            if (target < 0 || target >= src.Count) return;

            int end = o + recSize;
            int a = o + BitConverter.ToUInt16(b, o + 0x14);
            string bestName = null; int bestRank = 0; int parent = -1;
            long mtime = 0; uint dosAttr = 0; bool haveSI = false;
            while (a + 16 <= end)
            {
                uint type = BitConverter.ToUInt32(b, a);
                if (type == 0xFFFFFFFF) break;
                int len = (int)BitConverter.ToUInt32(b, a + 4);
                if (len < 16 || a + len > end) break;
                if (b[a + 8] == 0)
                {
                    int vlen = (int)BitConverter.ToUInt32(b, a + 0x10);
                    int v = a + BitConverter.ToUInt16(b, a + 0x14);
                    if (v + vlen <= end)
                    {
                        if (type == 0x10 && vlen >= 0x24)
                        {
                            mtime = BitConverter.ToInt64(b, v + 8);
                            dosAttr = BitConverter.ToUInt32(b, v + 0x20);
                            haveSI = true;
                        }
                        else if (type == 0x30 && vlen >= 0x42)
                        {
                            int nlen = b[v + 0x40];
                            int ns = b[v + 0x41];
                            int r = Rank(ns);
                            if (r > bestRank && v + 0x42 + nlen * 2 <= end)
                            {
                                bestRank = r;
                                bestName = Encoding.Unicode.GetString(b, v + 0x42, nlen * 2);
                                parent = (int)(BitConverter.ToInt64(b, v) & 0xFFFFFFFFFFFFL);
                            }
                        }
                    }
                }
                a += len;
            }

            if (target == recNo)
            {
                byte f = IndexSource.F_USE;
                if ((hdrFlags & 2) != 0) f |= IndexSource.F_DIR;
                if (haveSI)
                {
                    if ((dosAttr & 2) != 0) f |= IndexSource.F_HIDDEN;
                    if ((dosAttr & 4) != 0) f |= IndexSource.F_SYSTEM;
                    src.MTime[recNo] = mtime;
                }
                src.Flags[recNo] = f;
            }
            if (bestName != null && bestRank > rank[target])
            {
                rank[target] = (byte)bestRank;
                src.Names[target] = bestName;
                src.Parent[target] = parent;
            }
        }
    }
}
