using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("AdGuard Home 控制台")]
[assembly: AssemblyDescription("AdGuard Home 服务控制面板 - 无控制台启动器")]
[assembly: AssemblyProduct("AdGuard Home 控制台")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]

namespace AdgLauncher
{
    internal static class Program
    {
        private const string AppFolderName = "AdGuardHomeControl";
        private const string ScriptName = "AdGuardHomeConsole.ps1";
        private const string Caption = "AdGuard Home 控制台";

        [STAThread]
        private static int Main(string[] args)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string script = Path.Combine(exeDir, ScriptName);
            if (!File.Exists(script))
            {
                string appDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppFolderName);
                script = Path.Combine(appDir, ScriptName);
                exeDir = appDir;
            }

            if (!File.Exists(script))
            {
                MessageBox.Show(
                    "没有找到主程序文件：\r\n\r\n" + Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ScriptName) +
                    "\r\n\r\n请确认 AdGuardHomeConsole.ps1 与启动器在同一目录。",
                    Caption,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 1;
            }

            StringBuilder cmd = new StringBuilder();
            cmd.Append("-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"");
            cmd.Append(script);
            cmd.Append('"');

            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a == null) { continue; }
                    cmd.Append(' ');
                    cmd.Append(a.IndexOf(' ') >= 0 ? "\"" + a + "\"" : a);
                }
            }

            // 关键：父进程是 GUI 子系统，本身没有控制台；
            // 子进程用 CreateNoWindow 触发 CREATE_NO_WINDOW，连控制台窗口都不分配。
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe");
            psi.Arguments = cmd.ToString();
            psi.WorkingDirectory = exeDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            psi.ErrorDialog = false;

            try
            {
                Process.Start(psi);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "启动面板失败：\r\n\r\n" + ex.Message,
                    Caption,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 2;
            }
        }
    }
}
