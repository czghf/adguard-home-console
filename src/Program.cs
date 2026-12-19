using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

[assembly: AssemblyTitle("AdGuard Home 控制台")]
[assembly: AssemblyDescription("AdGuard Home 服务控制面板 - 原生轻量版")]
[assembly: AssemblyProduct("AdGuard Home 控制台")]
[assembly: AssemblyCompany("")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace AdgConsole
{
    internal static class Program
    {
        private const string Version = "2.0";

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            }
            catch { }

            string action = "";
            string installDirArg = "";
            bool checkVersion = false, diagnose = false, selfTest = false, tryBuiltinUpdate = false, pickDir = false, pickZip = false;
            string shot = "";
            string mockLatest = "";
            double forceScale = 0;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == null) continue;
                string k = a.ToLowerInvariant();
                if (k == "-action" && i + 1 < args.Length) { action = args[++i].ToLowerInvariant(); }
                else if (k == "-installdir" && i + 1 < args.Length) { installDirArg = args[++i]; }
                else if (k == "-checkversion") { checkVersion = true; }
                else if (k == "-diagnose") { diagnose = true; }
                else if (k == "-selftest") { selfTest = true; }
                else if (k == "-shot" && i + 1 < args.Length) { shot = args[++i]; }
                else if (k == "-mocklatest" && i + 1 < args.Length) { mockLatest = args[++i]; }
                else if (k == "-trybuiltinupdate") { tryBuiltinUpdate = true; }
                else if (k == "-pickdir") { pickDir = true; }
                else if (k == "-pickzip") { pickZip = true; }
                else if (k == "-forcescale" && i + 1 < args.Length) { double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out forceScale); }
            }

            bool cli = action.Length > 0 || checkVersion || diagnose || selfTest || tryBuiltinUpdate || pickDir || pickZip;
            if (cli)
            {
                try { NativeMethods.AttachConsole(-1); } catch { }
            }

            if (action.Length > 0)
            {
                if (action == "status")
                {
                    Console.WriteLine(ServiceUtil.GetState(AppInfo.ServiceName));
                    return 0;
                }
                try
                {
                    bool ok = ServiceUtil.RunAction(AppInfo.ServiceName, action);
                    if (!ok) { Console.WriteLine("操作未完成"); return 1; }
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("错误: " + ex.Message);
                    return 1;
                }
            }

            string resolveDir = ResolveInstallDir(installDirArg);

            if (checkVersion)
            {
                return RunCheckVersionCli(resolveDir);
            }

            if (tryBuiltinUpdate)
            {
                return RunTryBuiltinUpdateCli(resolveDir);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (diagnose)
            {
                RunDiagnose();
                return 0;
            }

            InitTheme(forceScale);

            if (pickDir)
            {
                string init = resolveDir;
                string picked = InstallDirDialog.Ask(null, init);
                if (picked.Length > 0) Console.WriteLine("已选择: " + picked);
                else Console.WriteLine("未选择（取消或关闭了对话框）");
                return 0;
            }

            if (pickZip)
            {
                using (OpenFileDialog dlg = new OpenFileDialog())
                {
                    dlg.Title = "选择 AdGuard Home 安装包";
                    dlg.Filter = "安装包 (*.zip)|*.zip|所有文件 (*.*)|*.*";
                    dlg.CheckFileExists = true;
                    dlg.Multiselect = false;
                    if (dlg.ShowDialog() == DialogResult.OK) Console.WriteLine("已选择: " + dlg.FileName);
                    else Console.WriteLine("未选择（取消或关闭了对话框）");
                }
                return 0;
            }

            if (selfTest)
            {
                return RunSelfTest(resolveDir, shot, mockLatest);
            }

            // ---- 图形界面模式 ----
            string dir = resolveDir;
            if (!Misc.TestInstallDir(dir))
            {
                string init = Misc.GetSavedInstallDir();
                if (!Misc.TestInstallDir(init)) init = Misc.GetInstallDirHint();
                string picked = InstallDirDialog.Ask(null, init);
                if (picked.Length == 0) return 0;
                Misc.SaveInstallDir(picked);
                dir = picked;
            }

            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            ProcWatcher watcher = new ProcWatcher(AppInfo.ServiceName, 60000);
            watcher.Start();
            try
            {
                using (MainForm form = new MainForm(dir, exeDir, false, "", watcher))
                {
                    Application.Run(form);
                }
            }
            finally
            {
                watcher.Stop();
            }
            return 0;
        }

        private static string ResolveInstallDir(string preferred)
        {
            if (!string.IsNullOrEmpty(preferred)) return preferred.Trim().Trim('"').TrimEnd('\\');
            string saved = Misc.GetSavedInstallDir();
            if (Misc.TestInstallDir(saved)) return saved;
            return Misc.GetInstallDirHint();
        }

        private static void InitTheme(double forceScale)
        {
            double dpi = 96.0;
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX;
            }
            catch { }
            double scale = dpi / 96.0;
            if (forceScale > 0) scale = forceScale;
            Theme.Init(scale);
        }

        private static void RunDiagnose()
        {
            Console.WriteLine("程序版本       : " + Version + " (原生 C# WinForms)");
            Console.WriteLine("可执行文件     : " + Application.ExecutablePath);
            Console.WriteLine("安装目录       : " + ResolveInstallDir(""));
            Console.WriteLine("服务状态       : " + ServiceUtil.GetState(AppInfo.ServiceName));
            Console.WriteLine("启动类型       : " + ConfigReader.GetStartModeText(AppInfo.ServiceName));
            Console.WriteLine("管理员权限     : " + (Misc.IsAdmin() ? "是" : "否"));
            string[] res = Assembly.GetExecutingAssembly().GetManifestResourceNames();
            Console.WriteLine("内嵌资源       : " + string.Join(", ", res));
            Console.WriteLine("凭据文件       : " + (File.Exists(AppInfo.CredFile) ? "cred.bin" : (File.Exists(AppInfo.OldCredFile) ? "旧版 cred.dat（可自动迁移）" : "无")));
        }

        private static int RunCheckVersionCli(string dir)
        {
            ConfigInfo cfg = ConfigReader.Parse(dir);
            LogVersionCache cache = new LogVersionCache();
            string logPath = string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir, "AdGuardHome.log");
            string cur = cache.Get(logPath);
            Console.WriteLine("当前版本 : " + cur);
            string lat = null;
            try
            {
                string txt = HttpApi.FetchString(AppInfo.VersionUrl, 10000);
                Dictionary<string, object> d = MiniJson.Parse(txt) as Dictionary<string, object>;
                lat = MiniJson.GetString(d, "version");
            }
            catch { }
            if (!string.IsNullOrEmpty(lat))
            {
                Console.WriteLine("最新版本 : " + lat);
                int c = VersionUtil.Compare(lat, cur);
                string verdict = c > 0 ? "有新版本可用" : (c < 0 ? "本机版本比线上更新（测试版？）" : "已是最新");
                Console.WriteLine("判定     : " + verdict);
                string pkg = Misc.FindUpdatePackage(AppDomain.CurrentDomain.BaseDirectory);
                Console.WriteLine("离线安装包: " + (pkg ?? "未找到"));
            }
            else
            {
                string lg = VersionUtil.GetLatestFromLog(logPath);
                Console.WriteLine("最新版本 : 在线检测失败" + (lg != null ? "（日志记录 " + lg + "）" : ""));
            }
            return 0;
        }

        private static int RunTryBuiltinUpdateCli(string dir)
        {
            ConfigInfo cfg = ConfigReader.Parse(dir);
            LogVersionCache cache = new LogVersionCache();
            string logPath = string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir, "AdGuardHome.log");
            string cur = cache.Get(logPath);
            Console.WriteLine("当前版本 : " + cur);
            if (ServiceUtil.GetState(AppInfo.ServiceName) != "Running")
            {
                Console.WriteLine("执行结果 : 未完成");
                Console.WriteLine("说明     : AdGuard Home 服务未在运行，无法调用内置更新");
                return 1;
            }
            Cred cred = CredStore.Load();
            if (cred == null)
            {
                Console.WriteLine("执行结果 : 未完成");
                Console.WriteLine("说明     : 没有已保存的面板密码；请先在图形界面验证一次后再试");
                return 1;
            }
            UpdateResult r = UpdateWorker.Run(cfg.BuildWebUrl(), cred, cur);
            Console.WriteLine("执行结果 : " + (r.Ok ? "成功" : "未完成"));
            Console.WriteLine("说明     : " + r.Message);
            if (!string.IsNullOrEmpty(r.NewVersion)) Console.WriteLine("目标/新版本: " + r.NewVersion);
            Console.WriteLine("发布页   : " + r.ReleaseUrl);
            return r.Ok ? 0 : 1;
        }

        private static int RunSelfTest(string dir, string shot, string mockLatest)
        {
            InitTheme(0);
            ProcWatcher watcher = new ProcWatcher(AppInfo.ServiceName, 60000);
            watcher.Start();
            try
            {
                using (MainForm form = new MainForm(dir, AppDomain.CurrentDomain.BaseDirectory, true, mockLatest, watcher))
                {
                    form.Show();
                    DateTime deadline = DateTime.UtcNow.AddMilliseconds(4500);
                    while (DateTime.UtcNow < deadline)
                    {
                        Application.DoEvents();
                        if (form.IsSelfTestReady()) break;
                        System.Threading.Thread.Sleep(40);
                    }
                    // 再处理一轮消息，确保异步回调全部落到界面
                    for (int i = 0; i < 6; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                    string report = form.BuildSelfTestReport();
                    Console.Write(report);
                    if (shot.Length > 0)
                    {
                        form.SaveSelfTestShot(shot);
                        try { File.WriteAllText(shot + ".txt", report, new UTF8Encoding(false)); } catch { }
                        Console.WriteLine("截图尺寸: " + form.Width + "x" + form.Height);
                        Console.WriteLine("截图保存: " + shot);
                    }
                    form.Close();
                }
            }
            finally
            {
                watcher.Stop();
            }
            return 0;
        }
    }
}
