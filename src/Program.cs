using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("231 File Finder")]
[assembly: AssemblyDescription("231 File Finder - 빠른 파일·폴더 검색")]
[assembly: AssemblyCompany("Lee Sang Il")]
[assembly: AssemblyProduct("231 File Finder")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Lee Sang Il")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace FileFinder231
{
    internal static class Program
    {
        private static Mutex mutex;

        [STAThread]
        private static void Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var cfg = Settings.Load();
            bool noElevate = args.Any(a => a.Equals("/noadmin", StringComparison.OrdinalIgnoreCase) || a.Equals("/elevated", StringComparison.OrdinalIgnoreCase));
            // With Everything as the engine no administrator rights are needed (and network drives stay visible).
            string engine = cfg.Get("Engine", "auto");
            bool everything = engine == "everything" || (engine == "auto" && Everything.Available);
            if (!everything && !Indexer.IsAdmin && !noElevate && cfg.GetBool("RunAsAdmin", true))
            {
                if (StartElevated()) return;   // the elevated copy takes over
            }

            bool created;
            mutex = new Mutex(true, "Local\\231FileFinder_SingleInstance", out created);
            if (!created)
            {
                MessageBox.Show("231 File Finder가 이미 실행 중입니다.", "231 File Finder", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Application.ThreadException += (s, e) =>
                MessageBox.Show("오류가 발생했습니다.\n\n" + e.Exception.Message, "231 File Finder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Application.Run(new MainForm(cfg));
            GC.KeepAlive(mutex);
        }

        private static bool StartElevated()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/elevated") { UseShellExecute = true, Verb = "runas" });
                return true;
            }
            catch (Win32Exception) { return false; }   // UAC cancelled — continue with normal rights
            catch { return false; }
        }

        public static void RestartAsAdmin(Form owner)
        {
            try
            {
                if (mutex != null) { mutex.ReleaseMutex(); mutex.Dispose(); mutex = null; }
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "/elevated") { UseShellExecute = true, Verb = "runas" });
                owner.Close();
            }
            catch (Exception)
            {
                mutex = new Mutex(true, "Local\\231FileFinder_SingleInstance");
                MessageBox.Show(owner, "관리자 권한으로 시작하지 못했습니다.", "231 File Finder", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
