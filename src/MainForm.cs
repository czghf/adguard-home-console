using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AdgConsole
{
    internal sealed class MainForm : Form
    {
        private readonly string _exeDir;
        private readonly bool _selfTest;
        private readonly string _mockLatest;
        private readonly ProcWatcher _procWatcher;
        private readonly bool _isAdmin;
        private SynchronizationContext _uiCtx;
        private readonly Image _logoImg;
        private readonly ToolTip _tip = new ToolTip();

        private string _installDir = "";
        private string _logFile = "";
        private string _exePath = "";
        private ConfigInfo _config = new ConfigInfo();
        private string _webUrl = "http://127.0.0.1:3000";
        private string _startModeText = "";
        private readonly LogVersionCache _logVer = new LogVersionCache();
        private string _currentVersion = "—";
        private bool _tlsCbInstalled;
        private string _webHostForCert = "";

        private Panel _dot;
        private Color _dotColor = Theme.Sub;
        private Label _lblState;
        private Label _lblDetail;
        private Label _lblInstallDir;
        private Label _lblChangeDir;
        private Label _lblWeb;
        private Label _lblDns;
        private Label _lblStartMode;
        private Label _lblCurVer;
        private Label _lblLatest;
        private Label _lblVerAct;
        private Label _lblProt;
        private Button _btnProtect;
        private Button _btnStart;
        private Button _btnStop;
        private Button _btnRestart;
        private Button _btnOpen;
        private Button _btnLog;
        private Button _btnCheck;
        private System.Windows.Forms.Timer _uiTimer;
        private int _pollTicks;

        private enum VerState { Checking, Done, Fail }
        private VerState _verState = VerState.Checking;
        private string _verLatest = "";
        private string _verNote = "";
        private bool _verBusy;
        private string _verBusyText = "更新中…";
        private bool _verCanUpdate;
        private int _verSeq;

        private string _lastState = "";
        private bool? _protKnown = null;
        private bool _protChecking;
        private bool _protNeedAuth;
        private string _protErr = "";
        private DateTime _protLastStart = DateTime.MinValue;
        private int _protSeq;
        private bool _toggling;

        private bool _isUpdating;
        private Process _updProc;

        public MainForm(string installDir, string exeDir, bool selfTest, string mockLatest, ProcWatcher watcher)
        {
            _installDir = installDir ?? "";
            _exeDir = exeDir ?? AppDomain.CurrentDomain.BaseDirectory;
            _selfTest = selfTest;
            _mockLatest = mockLatest ?? "";
            _procWatcher = watcher;
            _isAdmin = Misc.IsAdmin();

            Text = AppInfo.AppTitle;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.S(500), Theme.S(624));
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Color.White;
            Font = Theme.Body;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _logoImg = LoadLogo();
            BuildUi();
            _uiCtx = SynchronizationContext.Current;

            ApplyInstallDirData(_installDir, true, false);
            _procWatcher.Updated += OnProcWatchUpdated;

            if (_mockLatest.Length > 0)
            {
                _verState = VerState.Done;
                _verLatest = _mockLatest;
                _verNote = "";
            }
            else if (!_selfTest)
            {
                // 先展示上次在线检测的缓存结果，再后台静默刷新，避免每次打开都盯着「检测中…」
                string cached = VersionCache.Load();
                if (cached.Length > 0)
                {
                    _verState = VerState.Done;
                    _verLatest = cached;
                    _verNote = "缓存";
                    StartVersionCheck(true);
                }
                else
                {
                    StartVersionCheck(false);
                }
            }
            else
            {
                StartVersionCheck(false);
            }
            UpdateVersionUi();
            UpdateServiceUi();

            Shown += OnFormShown;
            FormClosed += OnFormClosed;
        }

        private static Image LoadLogo()
        {
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("AdGuardHomeConsole.logo.png"))
                {
                    if (st == null) return null;
                    using (Image src = Image.FromStream(st))
                    {
                        int target = Theme.S(44);
                        Bitmap bmp = new Bitmap(target, target, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.CompositingMode = CompositingMode.SourceOver;
                            g.CompositingQuality = CompositingQuality.HighQuality;
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.Clear(Color.Transparent);
                            g.DrawImage(src, new Rectangle(0, 0, target, target));
                        }
                        return bmp;
                    }
                }
            }
            catch { return null; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_logoImg != null)
            {
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(_logoImg, new Rectangle(Theme.S(24), Theme.S(10), Theme.S(44), Theme.S(44)));
            }
        }

        private void BuildUi()
        {
            // 顶部标题
            Theme.MakeLabel("AdGuard Home", 78, 6, 320, 32, Theme.Title, Theme.Text, this);
            Theme.MakeLabel("本机 DNS 过滤 · 轻量控制台", 80, 40, 320, 18, Theme.Small, Theme.Sub, this);

            // 状态卡
            Panel card1 = Theme.MakeCard(24, 74, 452, 104, this);
            _dot = new Panel();
            _dot.Location = new Point(Theme.S(22), Theme.S(31));
            _dot.Size = new Size(Theme.S(14), Theme.S(14));
            _dot.BackColor = Theme.Card;
            _dot.Margin = Padding.Empty;
            _dot.Paint += delegate(object s, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush br = new SolidBrush(_dotColor))
                {
                    pe.Graphics.FillEllipse(br, 0, 0, _dot.Width - 1, _dot.Height - 1);
                }
            };
            card1.Controls.Add(_dot);
            _lblState = Theme.MakeLabel("读取中…", 46, 22, 340, 34, Theme.State, Theme.Text, card1);
            _lblDetail = Theme.MakeLabel("", 48, 56, 390, 20, Theme.Small, Theme.Sub, card1);

            // 信息卡
            Panel card2 = Theme.MakeCard(24, 190, 452, 192, this);
            string[] keys = new string[] { "安装位置", "Web 管理面板", "DNS 监听端口", "开机自启", "当前版本", "最新版本" };
            int ry = 18;
            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                Theme.MakeLabel(k, 20, ry, 120, 22, Theme.Small, Theme.Sub, card2);
                if (k == "最新版本")
                {
                    _lblLatest = Theme.MakeLabel("—", 150, ry, 76, 22, Theme.Body, Theme.Text, card2);
                    _lblVerAct = Theme.MakeLabel("检测中…", 228, ry, 200, 22, Theme.Body, Theme.Sub, card2);
                }
                else if (k == "安装位置")
                {
                    _lblInstallDir = Theme.MakeLabel("", 150, ry, 228, 22, Theme.Body, Theme.Text, card2);
                    _lblInstallDir.AutoEllipsis = true;
                    _lblChangeDir = Theme.MakeLabel("更改…", 382, ry, 54, 22, Theme.Link, Theme.Amber, card2);
                    _lblChangeDir.TextAlign = ContentAlignment.MiddleRight;
                    _lblChangeDir.Cursor = Cursors.Hand;
                    _lblChangeDir.MouseEnter += delegate { _lblChangeDir.ForeColor = Theme.AmberHover; };
                    _lblChangeDir.MouseLeave += delegate { _lblChangeDir.ForeColor = Theme.Amber; };
                    _lblChangeDir.Click += delegate
                    {
                        if (_verBusy || _isUpdating || _toggling) return;
                        ChangeInstallDir();
                    };
                }
                else
                {
                    Label lbl = Theme.MakeLabel("", 150, ry, 290, 22, Theme.Body, Theme.Text, card2);
                    if (k == "Web 管理面板") _lblWeb = lbl;
                    else if (k == "DNS 监听端口") _lblDns = lbl;
                    else if (k == "开机自启") _lblStartMode = lbl;
                    else if (k == "当前版本") _lblCurVer = lbl;
                }
                ry += 28;
            }
            _lblVerAct.MouseEnter += delegate { if (_verCanUpdate && !_verBusy) _lblVerAct.ForeColor = Theme.AmberHover; };
            _lblVerAct.MouseLeave += delegate { if (_verCanUpdate && !_verBusy) _lblVerAct.ForeColor = Theme.Amber; };
            _lblVerAct.Click += delegate
            {
                if (_verBusy || !_verCanUpdate) return;
                InvokeUpdateAttempt();
            };

            // 保护卡
            Panel card3 = Theme.MakeCard(24, 394, 452, 84, this);
            Theme.MakeLabel("广告过滤保护", 20, 12, 220, 24, Theme.Bold, Theme.Text, card3);
            _lblProt = Theme.MakeLabel("—", 20, 42, 250, 22, Theme.Body, Theme.Sub, card3);
            _btnProtect = Theme.MakeButton("暂停保护", 312, 22, 120, 38, Theme.Text, Theme.Border, card3);
            _btnProtect.Click += delegate { ToggleProtection(); };

            // 操作按钮
            _btnStart = Theme.MakeButton("启动服务", 24, 494, 140, 42, Theme.Green, Color.FromArgb(134, 239, 172), this);
            _btnStop = Theme.MakeButton("停止服务", 176, 494, 140, 42, Theme.Red, Color.FromArgb(252, 165, 165), this);
            _btnRestart = Theme.MakeButton("重启服务", 328, 494, 148, 42, Theme.Text, Theme.Border, this);
            _btnOpen = Theme.MakeButton("打开面板", 24, 544, 140, 36, Theme.Text, Theme.Border, this);
            _btnLog = Theme.MakeButton("查看日志", 176, 544, 140, 36, Theme.Text, Theme.Border, this);
            _btnCheck = Theme.MakeButton("检查更新", 328, 544, 148, 36, Theme.Text, Theme.Border, this);

            Theme.MakeLabel("提示：本机 DNS 指向 127.0.0.1，停止服务会导致无法解析域名（上不了网）。", 24, 588, 452, 18, Theme.Note, Theme.Sub, this);

            _btnStart.Click += delegate { DoServiceAction("start"); };
            _btnStop.Click += delegate
            {
                DialogResult r = MessageBox.Show(this,
                    "停止后本机 DNS（127.0.0.1）将无人应答，网页可能全部打不开。\n\n如果只是想临时关掉广告拦截，请改用「暂停保护」——网络不受影响。\n\n确定要停止服务吗？",
                    "确认停止服务", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r == DialogResult.Yes) DoServiceAction("stop");
            };
            _btnRestart.Click += delegate { DoServiceAction("restart"); };
            _btnOpen.Click += delegate
            {
                if (ServiceUtil.GetState(AppInfo.ServiceName) == "Running")
                {
                    try { Process.Start(new ProcessStartInfo(_webUrl) { UseShellExecute = true }); }
                    catch (Exception ex) { MessageBox.Show(this, "无法打开面板：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                }
                else
                {
                    MessageBox.Show(this, "服务没在运行，面板打不开。先点「启动服务」。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            _btnLog.Click += delegate
            {
                if (!string.IsNullOrEmpty(_logFile) && File.Exists(_logFile))
                {
                    try { Process.Start("notepad.exe", "\"" + _logFile + "\""); }
                    catch (Exception ex) { MessageBox.Show(this, "无法打开日志：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                }
                else
                {
                    MessageBox.Show(this, "没找到日志文件：" + _logFile, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            _btnCheck.Click += delegate { StartVersionCheck(); };
        }

        private void OnFormShown(object sender, EventArgs e)
        {
            UpdateServiceUi();
            UpdateVersionUi();
            if (_lastState == "Running") StartProtectionProbe();
            if (!_selfTest)
            {
                // 启动完成后回收一次工作集（常驻内存可从约 60MB 降到 10MB 左右）
                System.Windows.Forms.Timer trimTimer = new System.Windows.Forms.Timer();
                trimTimer.Interval = 1200;
                trimTimer.Tick += delegate
                {
                    trimTimer.Stop();
                    trimTimer.Dispose();
                    TrimMemory(true);
                };
                trimTimer.Start();
                _uiTimer = new System.Windows.Forms.Timer();
                _uiTimer.Interval = 4000;
                _uiTimer.Tick += delegate { OnUiTick(); };
                _uiTimer.Start();
            }
        }

        private void TrimMemory(bool fullCollect)
        {
            if (_selfTest) return;
            try
            {
                if (fullCollect)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                }
                NativeMethods.TrimOwnWorkingSet();
            }
            catch { }
        }

        private void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            try { if (_uiTimer != null) _uiTimer.Stop(); } catch { }
            try { _procWatcher.Updated -= OnProcWatchUpdated; } catch { }
            try { if (_logoImg != null) _logoImg.Dispose(); } catch { }
        }

        private void OnProcWatchUpdated(object sender, EventArgs e)
        {
            PostUi(delegate
            {
                UpdateProcLine();
                if (!_selfTest) TrimMemory(false);
            });
        }

        private void PostUi(Action a)
        {
            try
            {
                if (_uiCtx != null)
                {
                    _uiCtx.Post(delegate(object s) { if (!IsDisposed) { try { a(); } catch { } } }, null);
                    return;
                }
                if (IsHandleCreated) BeginInvoke(a);
                else a();
            }
            catch { }
        }

        // ---------------- 安装目录 / 配置 ----------------

        private void ApplyInstallDirData(string dir, bool updateUi, bool resetVersionState)
        {
            _installDir = dir ?? "";
            _logFile = _installDir.Length > 0 ? Path.Combine(_installDir, "AdGuardHome.log") : "";
            _exePath = _installDir.Length > 0 ? Path.Combine(_installDir, "AdGuardHome.exe") : "";
            _config = ConfigReader.Parse(_installDir);
            _webUrl = _config.BuildWebUrl();
            if (_config.Tls) InstallTlsBypass(_config.GetWebHost());
            _startModeText = ConfigReader.GetStartModeText(AppInfo.ServiceName);

            if (updateUi && _lblInstallDir != null)
            {
                _lblInstallDir.Text = _installDir;
                _lblWeb.Text = _webUrl;
                _lblDns.Text = _config.DnsText;
                _lblStartMode.Text = _startModeText;
                try { _tip.SetToolTip(_lblInstallDir, _installDir); } catch { }
            }
            _logVer.Invalidate();
            _currentVersion = _logVer.Get(_logFile);
            if (updateUi && _lblCurVer != null) _lblCurVer.Text = _currentVersion;
        }

        private void InstallTlsBypass(string host)
        {
            _webHostForCert = host ?? "";
            if (_tlsCbInstalled) return;
            _tlsCbInstalled = true;
            try
            {
                ServicePointManager.ServerCertificateValidationCallback = delegate(object sender, X509Certificate cert, X509Chain chain, SslPolicyErrors errors)
                {
                    if (errors == SslPolicyErrors.None) return true;
                    try
                    {
                        HttpWebRequest req = sender as HttpWebRequest;
                        string h = (req != null && req.RequestUri != null) ? req.RequestUri.Host : "";
                        if (h == "127.0.0.1" || h == "localhost" || h == "::1" || h == _webHostForCert) return true;
                    }
                    catch { }
                    return false;
                };
            }
            catch { }
        }

        private void ChangeInstallDir()
        {
            string picked = InstallDirDialog.Ask(this, _installDir);
            if (string.IsNullOrEmpty(picked)) return;
            if (string.Equals(picked, _installDir, StringComparison.OrdinalIgnoreCase)) return;
            Misc.SaveInstallDir(picked);
            ApplyInstallDirData(picked, true, true);
            ResetProtectionState();
            _currentVersion = _logVer.Get(_logFile);
            _lblCurVer.Text = _currentVersion;
            UpdateVersionUi();
            StartVersionCheck();
            UpdateServiceUi();
            if (_lastState == "Running") StartProtectionProbe();
        }

        // ---------------- 服务状态与操作 ----------------

        private void UpdateServiceUi()
        {
            string state = ServiceUtil.GetState(AppInfo.ServiceName);
            _lastState = state;
            if (state == "Running")
            {
                _dotColor = Theme.Green;
                _lblState.ForeColor = Theme.Green;
                _lblState.Text = "服务运行中";
                UpdateProcLine();
            }
            else if (state == "Stopped")
            {
                _dotColor = Theme.Red;
                _lblState.ForeColor = Theme.Red;
                _lblState.Text = "服务已停止";
                _lblDetail.Text = "DNS 过滤当前未生效，域名解析可能失败";
            }
            else if (state == "Missing")
            {
                _dotColor = Theme.Red;
                _lblState.ForeColor = Theme.Red;
                _lblState.Text = "未找到服务";
                _lblDetail.Text = "未安装名为 " + AppInfo.ServiceName + " 的 Windows 服务";
            }
            else
            {
                string txt;
                if (state == "StartPending") txt = "正在启动…";
                else if (state == "StopPending") txt = "正在停止…";
                else if (state == "PausePending") txt = "正在暂停…";
                else if (state == "ContinuePending") txt = "正在继续…";
                else if (state == "Paused") txt = "服务已暂停";
                else txt = "状态：" + state;
                _dotColor = Theme.Amber;
                _lblState.ForeColor = Theme.Amber;
                _lblState.Text = txt;
                _lblDetail.Text = state == "Paused" ? "服务已被暂停" : "请稍候…";
            }
            _dot.Invalidate();

            bool busy = _isUpdating;
            _btnStart.Enabled = state != "Running" && state != "Missing" && !busy;
            _btnStop.Enabled = state == "Running" && !busy;
            _btnRestart.Enabled = state != "Missing" && !busy;

            string sm = ConfigReader.GetStartModeText(AppInfo.ServiceName);
            if (sm != _startModeText)
            {
                _startModeText = sm;
                if (_lblStartMode != null) _lblStartMode.Text = sm;
            }
            UpdateProtectionUi();
        }

        private void UpdateProcLine()
        {
            if (_lastState != "Running" || _lblDetail == null) return;
            ProcSnapshot snap = _procWatcher.Snapshot;
            if (snap.Pid > 0)
            {
                string line = "PID " + snap.Pid.ToString(CultureInfo.InvariantCulture);
                if (snap.WorkingSetBytes > 0)
                    line += " · 内存 " + (snap.WorkingSetBytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
                if (snap.CreateFileTimeUtc > 0)
                {
                    try
                    {
                        DateTime start = DateTime.FromFileTimeUtc(snap.CreateFileTimeUtc).ToLocalTime();
                        line += " · 已运行 " + Misc.FormatUptime(start);
                    }
                    catch { }
                }
                _lblDetail.Text = line;
            }
            else
            {
                _lblDetail.Text = "进程信息读取中…";
            }
        }

        private void DoServiceAction(string act)
        {
            if (_isUpdating || _toggling) return;
            if (_uiTimer != null) _uiTimer.Stop();
            Cursor = Cursors.WaitCursor;
            try
            {
                if (!_isAdmin)
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = Application.ExecutablePath;
                        psi.Arguments = "-Action " + act;
                        psi.Verb = "runas";
                        psi.UseShellExecute = true;
                        psi.WindowStyle = ProcessWindowStyle.Hidden;
                        using (Process p = Process.Start(psi))
                        {
                            if (p != null) p.WaitForExit();
                        }
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        MessageBox.Show(this, "控制系统服务需要管理员权限，本次操作已取消。\n\n用户取消了 UAC 授权。", "权限不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "控制系统服务需要管理员权限，本次操作已取消。\n\n" + ex.Message, "权限不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }
                else
                {
                    try { ServiceUtil.RunAction(AppInfo.ServiceName, act); }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "操作失败：" + ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                }

                string want = act == "stop" ? "Stopped" : "Running";
                bool ok = ServiceUtil.WaitState(AppInfo.ServiceName, want, 25);
                _procWatcher.RequestRefresh();
                ResetProtectionState();
                UpdateServiceUi();
                if (ok && _lastState == "Running") StartProtectionProbe();
                if (!ok)
                {
                    MessageBox.Show(this, "服务没有进入预期状态，当前状态：" + ServiceUtil.GetState(AppInfo.ServiceName) + "\n\n可以点「查看日志」看看具体原因。", "未成功", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            finally
            {
                Cursor = Cursors.Default;
                if (_uiTimer != null && !_selfTest) _uiTimer.Start();
            }
        }

        // ---------------- 保护状态（异步探测） ----------------

        private void ResetProtectionState()
        {
            _protSeq++;
            _protChecking = false;
            _protKnown = null;
            _protErr = "";
            _protNeedAuth = false;
            _protLastStart = DateTime.MinValue;
        }

        private void StartProtectionProbe()
        {
            if (_protChecking) return;
            if (_lastState != "Running") return;
            Cred cred = CredStore.Load();
            if (cred == null)
            {
                bool changed = false;
                if (_protKnown != null) { _protKnown = null; changed = true; }
                if (_protNeedAuth) { _protNeedAuth = false; changed = true; }
                if (_protErr.Length > 0) { _protErr = ""; changed = true; }
                if (changed) UpdateProtectionUi();
                return;
            }
            _protChecking = true;
            _protLastStart = DateTime.UtcNow;
            _protErr = "";
            UpdateProtectionUi();

            int seq = _protSeq;
            string baseUrl = _webUrl;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool? known = null;
                bool needAuth = false;
                bool authOk = false;
                string err = null;
                string apiVer = null;
                try
                {
                    string txt = HttpApi.Request(baseUrl, "GET", "/control/status", null, cred, 4000);
                    Dictionary<string, object> d = MiniJson.Parse(txt) as Dictionary<string, object>;
                    bool? pe = MiniJson.GetBool(d, "protection_enabled");
                    if (pe.HasValue) { known = pe.Value; authOk = true; }
                    else err = "响应中缺少 protection_enabled";
                    apiVer = MiniJson.GetString(d, "version");
                }
                catch (ApiException ex)
                {
                    if (ex.StatusCode == 401 || ex.StatusCode == 403) needAuth = true;
                    else err = ex.BodyText;
                }
                catch (Exception ex) { err = ex.Message; }

                PostUi(delegate { if (seq == _protSeq) CompleteProtectionProbe(cred, known, authOk, needAuth, err, apiVer); });
            });
        }

        private void CompleteProtectionProbe(Cred cred, bool? known, bool authOk, bool needAuth, string err, string apiVer)
        {
            _protChecking = false;
            string st = ServiceUtil.GetState(AppInfo.ServiceName);
            if (st == "Running")
            {
                if (needAuth)
                {
                    CredStore.Clear();
                    _protKnown = null;
                    _protNeedAuth = true;
                    _protErr = "";
                }
                else if (known.HasValue)
                {
                    _protKnown = known;
                    _protNeedAuth = false;
                    _protErr = "";
                    if (authOk) CredStore.SaveIfMissing(cred);
                    if (!string.IsNullOrEmpty(apiVer) && (_currentVersion == "—" || string.IsNullOrEmpty(_currentVersion)))
                    {
                        _currentVersion = apiVer.Trim();
                        _lblCurVer.Text = _currentVersion;
                        UpdateVersionUi();
                    }
                }
                else
                {
                    _protKnown = null;
                    _protErr = string.IsNullOrEmpty(err) ? "连接失败" : err;
                }
            }
            else
            {
                _protKnown = null;
            }
            UpdateProtectionUi();
            TrimMemory(false);
        }

        private void UpdateProtectionUi()
        {
            if (_lblProt == null || _btnProtect == null) return;
            if (_lastState == "Running")
            {
                if (_protKnown == true)
                {
                    _lblProt.Text = "已开启 · 广告与跟踪域名正在被拦截";
                    _lblProt.ForeColor = Theme.Green;
                    _btnProtect.Text = "暂停保护";
                }
                else if (_protKnown == false)
                {
                    _lblProt.Text = "已暂停 · 当前不做任何拦截";
                    _lblProt.ForeColor = Theme.Amber;
                    _btnProtect.Text = "恢复保护";
                }
                else if (_protChecking)
                {
                    _lblProt.Text = "正在读取保护状态…";
                    _lblProt.ForeColor = Theme.Sub;
                    _btnProtect.Text = "切换保护";
                }
                else if (_protNeedAuth || !CredStore.HasCred())
                {
                    _lblProt.Text = "状态未知 · 需要一次面板密码验证";
                    _lblProt.ForeColor = Theme.Sub;
                    _btnProtect.Text = "切换保护";
                }
                else
                {
                    _lblProt.Text = "状态未知 · 暂时无法连接 AdGuard Home";
                    _lblProt.ForeColor = Theme.Sub;
                    _btnProtect.Text = "切换保护";
                }
                _btnProtect.Enabled = !_toggling && !_isUpdating;
            }
            else
            {
                _lblProt.Text = "服务未运行，过滤已随之中断";
                _lblProt.ForeColor = Theme.Sub;
                _btnProtect.Text = "暂停保护";
                _btnProtect.Enabled = false;
            }
        }

        private void ToggleProtection()
        {
            if (_toggling || _isUpdating) return;
            _toggling = true;
            Cursor = Cursors.WaitCursor;
            UpdateProtectionUi();
            try
            {
                Cred cred = CredStore.Load();
                bool justEntered = false;
                if (cred == null)
                {
                    string pwd = PasswordDialog.Ask(this, "「暂停保护」");
                    if (pwd == null) return;
                    cred = new Cred("admin", pwd);
                    justEntered = true;
                }

                bool? cur = null;
                try
                {
                    string txt = HttpApi.Request(_webUrl, "GET", "/control/status", null, cred, 5000);
                    Dictionary<string, object> d = MiniJson.Parse(txt) as Dictionary<string, object>;
                    cur = MiniJson.GetBool(d, "protection_enabled");
                }
                catch (ApiException ex)
                {
                    if (ex.StatusCode == 401 || ex.StatusCode == 403)
                    {
                        CredStore.Clear();
                        _protKnown = null;
                        _protNeedAuth = true;
                        _protErr = "";
                        string m = justEntered ? "面板密码不正确，请重新点击按钮再输入一次。" : "面板密码验证失败（可能被改过），请重新点击按钮再输入一次。";
                        MessageBox.Show(this, m, "验证失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        MessageBox.Show(this, "无法读取当前保护状态：" + ex.BodyText + "\n\n本次没有执行切换，请稍后再试。", "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    return;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "无法读取当前保护状态：" + ex.Message + "\n\n本次没有执行切换，请稍后再试。", "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                if (!cur.HasValue)
                {
                    MessageBox.Show(this, "AdGuard Home 返回的状态无法识别，本次未执行切换。", "出错了", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                CredStore.Save(cred);
                _protKnown = cur;
                _protNeedAuth = false;
                _protErr = "";
                UpdateProtectionUi();

                bool target = !cur.Value;
                try
                {
                    HttpApi.Request(_webUrl, "POST", "/control/protection", "{\"enabled\":" + (target ? "true" : "false") + "}", cred, 5000);
                    _protKnown = target;
                    _protNeedAuth = false;
                    _protErr = "";
                    _protLastStart = DateTime.UtcNow;
                }
                catch (ApiException ex)
                {
                    if (ex.StatusCode == 401 || ex.StatusCode == 403)
                    {
                        CredStore.Clear();
                        _protKnown = null;
                        _protNeedAuth = true;
                        MessageBox.Show(this, "面板密码验证失败（可能被改过），请重新点击按钮再输入一次。", "验证失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        _protKnown = cur;
                        MessageBox.Show(this, "切换失败：" + ex.BodyText + "\n\n如果服务刚启动，稍等几秒再试。", "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                catch (Exception ex)
                {
                    _protKnown = cur;
                    MessageBox.Show(this, "切换失败：" + ex.Message + "\n\n如果服务刚启动，稍等几秒再试。", "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                _toggling = false;
                Cursor = Cursors.Default;
                UpdateServiceUi();
            }
        }

        // ---------------- 版本检测与更新 ----------------

        private void SetVerAction(string text, Color color, bool clickable)
        {
            if (_lblVerAct == null) return;
            _verCanUpdate = clickable;
            _lblVerAct.Text = text;
            _lblVerAct.ForeColor = color;
            _lblVerAct.Font = clickable ? Theme.Link : Theme.Body;
            _lblVerAct.Cursor = clickable ? Cursors.Hand : Cursors.Default;
        }

        private void UpdateVersionUi()
        {
            if (_lblLatest == null || _lblVerAct == null) return;
            string tipTxt = "";
            if (_verBusy)
            {
                SetVerAction(_verBusyText, Theme.Sub, false);
            }
            else if (_verState == VerState.Checking)
            {
                _lblLatest.Text = "—";
                _lblLatest.ForeColor = Theme.Sub;
                SetVerAction("检测中…", Theme.Sub, false);
                tipTxt = "正在向 static.adtidy.org 查询最新版本清单";
            }
            else if (_verState == VerState.Fail)
            {
                _lblLatest.Text = "—";
                _lblLatest.ForeColor = Theme.Sub;
                SetVerAction("检测失败，点「检查更新」重试", Theme.Sub, false);
                tipTxt = "在线检测失败，可以点「检查更新」重试";
            }
            else
            {
                int cmp = VersionUtil.Compare(_verLatest, _currentVersion);
                bool fromLog = _verNote == "来自日志";
                bool fromCache = _verNote == "缓存";
                if (fromLog) tipTxt = "在线检测失败，最新版本号取自 AdGuard Home 日志中的上一条记录";
                else if (fromCache) tipTxt = "显示的版本来自上次在线检测结果，正在后台刷新";
                if (cmp > 0)
                {
                    _lblLatest.Text = _verLatest;
                    _lblLatest.ForeColor = Theme.Amber;
                    SetVerAction("更新版本", Theme.Amber, true);
                }
                else if (cmp < 0)
                {
                    _lblLatest.Text = _verLatest;
                    _lblLatest.ForeColor = Theme.Sub;
                    SetVerAction("本机更高", Theme.Sub, false);
                }
                else
                {
                    _lblLatest.Text = _verLatest;
                    _lblLatest.ForeColor = Theme.Text;
                    if (fromLog) SetVerAction("已是最新（日志）", Theme.Green, false);
                    else if (fromCache) SetVerAction("已是最新（缓存）", Theme.Green, false);
                    else SetVerAction("已是最新", Theme.Green, false);
                }
            }
            if (_tip != null)
            {
                try
                {
                    _tip.SetToolTip(_lblLatest, tipTxt);
                    _tip.SetToolTip(_lblVerAct, tipTxt);
                }
                catch { }
            }
        }

        private void StartVersionCheck()
        {
            StartVersionCheck(false);
        }

        private void StartVersionCheck(bool keepCurrent)
        {
            _verSeq++;
            int seq = _verSeq;
            bool hasCurrent = keepCurrent && _verState == VerState.Done && !string.IsNullOrEmpty(_verLatest);
            if (!hasCurrent)
            {
                _verState = VerState.Checking;
                _verLatest = "";
                _verNote = "";
                UpdateVersionUi();
            }
            string logPath = _logFile;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string lat = null;
                string err = null;
                bool networkOk = false;
                try
                {
                    string txt = HttpApi.FetchString(AppInfo.VersionUrl, 8000);
                    Dictionary<string, object> d = MiniJson.Parse(txt) as Dictionary<string, object>;
                    lat = MiniJson.GetString(d, "version");
                    if (!string.IsNullOrEmpty(lat)) networkOk = true;
                    else err = "清单格式无法识别";
                }
                catch (Exception ex) { err = ex.Message; }
                string note = "";
                if (string.IsNullOrEmpty(lat))
                {
                    string lv = VersionUtil.GetLatestFromLog(logPath);
                    if (!string.IsNullOrEmpty(lv)) { lat = lv; note = "来自日志"; err = null; }
                }
                PostUi(delegate
                {
                    if (seq != _verSeq) return;
                    if (!string.IsNullOrEmpty(lat))
                    {
                        if (networkOk) VersionCache.Save(lat);
                        _verState = VerState.Done;
                        _verLatest = lat;
                        _verNote = note;
                    }
                    else if (hasCurrent)
                    {
                        _verState = VerState.Done;
                        _verNote = "缓存";
                    }
                    else
                    {
                        _verState = VerState.Fail;
                        _verLatest = "";
                        _verNote = err ?? "";
                    }
                    UpdateVersionUi();
                    TrimMemory(false);
                });
            });
        }

        private void OnUiTick()
        {
            if (_isUpdating && _updProc != null)
            {
                bool exited = false;
                try { exited = _updProc.HasExited; } catch { exited = true; }
                if (exited)
                {
                    _updProc = null;
                    _isUpdating = false;
                    _verBusyText = "更新中…";
                    _logVer.Invalidate();
                    _currentVersion = _logVer.Get(_logFile);
                    _lblCurVer.Text = _currentVersion;
                    ResetProtectionState();
                    StartVersionCheck();
                }
            }

            UpdateServiceUi();

            if (_lastState == "Running")
            {
                if (!_protChecking && !_toggling)
                {
                    Cred c = CredStore.Load();
                    if (c != null)
                    {
                        if ((DateTime.UtcNow - _protLastStart).TotalSeconds >= 8) StartProtectionProbe();
                    }
                    else
                    {
                        if (_protKnown != null || _protNeedAuth || _protErr.Length > 0)
                        {
                            _protKnown = null;
                            _protNeedAuth = false;
                            _protErr = "";
                            UpdateProtectionUi();
                        }
                    }
                }
            }
            else
            {
                if (_protKnown != null || _protChecking || _protErr.Length > 0)
                {
                    _protKnown = null;
                    _protChecking = false;
                    _protErr = "";
                    UpdateProtectionUi();
                }
            }

            _pollTicks++;
            if ((_pollTicks % 5) == 0)
            {
                string v = _logVer.Get(_logFile);
                if (v != "—" && v != _currentVersion)
                {
                    _currentVersion = v;
                    _lblCurVer.Text = v;
                    UpdateVersionUi();
                }
            }
            if ((_pollTicks % 15) == 0) TrimMemory(false);
        }

        private void InvokeUpdateAttempt()
        {
            if (_isUpdating) return;
            if (_verState == VerState.Done && !string.IsNullOrEmpty(_verLatest) && VersionUtil.Compare(_verLatest, _currentVersion) <= 0)
            {
                MessageBox.Show(this, "当前已经是 " + _currentVersion + "，是最新版本，无需更新。", "无需更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Cred cred = CredStore.Load();
            if (cred == null)
            {
                string pwd = PasswordDialog.Ask(this, "「内置更新」");
                if (pwd == null) return;
                cred = new Cred("admin", pwd);
            }
            _isUpdating = true;
            _verBusy = true;
            _verBusyText = "内置更新中…";
            UpdateVersionUi();
            UpdateServiceUi();

            Cred c = cred;
            string baseUrl = _webUrl;
            string oldVer = _currentVersion;
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateResult res = UpdateWorker.Run(baseUrl, c, oldVer);
                PostUi(delegate { OnBuiltinUpdateDone(res, c); });
            });
        }

        private void OnBuiltinUpdateDone(UpdateResult res, Cred cred)
        {
            if (res.AuthOk) CredStore.Save(cred);
            if (res.AuthFailed) CredStore.Clear();
            _isUpdating = false;
            _verBusy = false;
            _verBusyText = "更新中…";

            if (res.Ok)
            {
                if (!string.IsNullOrEmpty(res.NewVersion))
                {
                    _currentVersion = res.NewVersion;
                    _lblCurVer.Text = _currentVersion;
                }
                ResetProtectionState();
                UpdateVersionUi();
                UpdateServiceUi();
                StartVersionCheck();
                MessageBox.Show(this, "AdGuard Home 内置更新成功，当前版本：" + _currentVersion + "。", "更新完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                UpdateServiceUi();
                return;
            }

            UpdateVersionUi();
            UpdateServiceUi();

            if (res.AuthFailed)
            {
                MessageBox.Show(this, "面板密码验证失败，已清除本机保存的旧密码。\n\n请重新点击「更新版本」（或「切换保护」）再输入一次。", "验证失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string why = string.IsNullOrEmpty(res.Message) ? "未知原因" : res.Message;
            string relUrl = string.IsNullOrEmpty(res.ReleaseUrl) ? AppInfo.ReleasesLatest : res.ReleaseUrl;
            DialogResult r = MessageBox.Show(this,
                "AdGuard Home 内置更新没有成功：\n" + why + "\n\n是否打开 GitHub 发布页，自己下载最新安装包？\n下载完成后，再回到这里选择 zip 文件进行离线更新。",
                "内置更新不可用", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1);
            if (r == DialogResult.Yes) InvokeManualUpdateFlow(relUrl);
        }

        private void InvokeManualUpdateFlow(string releaseUrl)
        {
            if (string.IsNullOrEmpty(releaseUrl)) releaseUrl = AppInfo.ReleasesLatest;
            try { Process.Start(new ProcessStartInfo(releaseUrl) { UseShellExecute = true }); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法自动打开浏览器：\n" + ex.Message + "\n\n可以手动访问：\n" + releaseUrl, "打开失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            DialogResult go = MessageBox.Show(this,
                "已打开 GitHub 发布页（Release）。\n请在浏览器里下载 Windows 版安装包（一般叫 AdGuardHome_windows_amd64.zip）。\n\n下载完成后点击「确定」，选择刚下载的 zip 文件进行更新；还没下载好也可以先点「取消」。",
                "下载安装包", MessageBoxButtons.OKCancel, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1);
            if (go != DialogResult.OK) return;

            string zip = SelectUpdatePackage();
            if (string.IsNullOrEmpty(zip)) return;
            if (!File.Exists(zip))
            {
                MessageBox.Show(this, "文件不存在：\n" + zip, "找不到文件", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            string bad = Misc.TestUpdatePackage(zip);
            if (bad.Length > 0)
            {
                MessageBox.Show(this, bad + "\n\n" + zip, "不是有效的安装包", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SaveLastZipDir(Path.GetDirectoryName(zip));

            string updater = Misc.GetUpdaterPath(_exeDir);
            if (!File.Exists(updater))
            {
                MessageBox.Show(this, "找不到更新脚本：\n" + updater + "\n\n无法继续。", "缺少组件", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            double sizeMb = Math.Round(new FileInfo(zip).Length / 1048576.0, 1);
            string msg = "已选择安装包：\n" + zip + "\n（" + sizeMb.ToString("0.0", CultureInfo.InvariantCulture) + " MB）\n\n将用它做离线升级。升级时服务会停止约 3-10 秒，DNS 短暂中断。\n\n继续吗？";
            DialogResult r2 = MessageBox.Show(this, msg, "离线更新", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (r2 != DialogResult.Yes) return;

            string args = "-NoProfile -ExecutionPolicy Bypass -File \"" + updater + "\" -Zip \"" + zip + "\" -InstallDir \"" + _installDir + "\"";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = args;
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Normal;
                _updProc = Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法启动更新进程：\n" + ex.Message + "\n\n可以双击目录中的「更新 AdGuard Home.bat」。", "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            _isUpdating = true;
            _verBusy = true;
            _verBusyText = "更新中…";
            UpdateVersionUi();
            UpdateServiceUi();
        }

        private static string GetLastZipDir()
        {
            try
            {
                if (File.Exists(AppInfo.LastZipFile))
                {
                    string d = File.ReadAllLines(AppInfo.LastZipFile)[0].Trim();
                    if (d.Length > 0 && Directory.Exists(d)) return d;
                }
            }
            catch { }
            return "";
        }

        private static void SaveLastZipDir(string dir)
        {
            try
            {
                Directory.CreateDirectory(AppInfo.AppDir);
                File.WriteAllText(AppInfo.LastZipFile, dir ?? "", new UTF8Encoding(false));
            }
            catch { }
        }

        private string SelectUpdatePackage()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 AdGuard Home 安装包";
                dlg.Filter = "安装包 (*.zip)|*.zip|所有文件 (*.*)|*.*";
                dlg.FilterIndex = 1;
                dlg.CheckFileExists = true;
                dlg.CheckPathExists = true;
                dlg.Multiselect = false;
                dlg.RestoreDirectory = true;
                string init = GetLastZipDir();
                if (init.Length == 0)
                {
                    string auto = Misc.FindUpdatePackage(_exeDir);
                    if (auto != null) init = Path.GetDirectoryName(auto);
                }
                if (init.Length == 0)
                {
                    foreach (string d in Misc.GetDefaultZipDirs(_exeDir)) { if (Directory.Exists(d)) { init = d; break; } }
                }
                if (init.Length > 0) dlg.InitialDirectory = init;
                try
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK) return dlg.FileName;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "无法打开文件选择框：\n" + ex.Message, "选择失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return "";
            }
        }

        // ---------------- 自检 / 诊断 ----------------

        public bool IsSelfTestReady()
        {
            ProcSnapshot snap = _procWatcher.Snapshot;
            if (_protChecking) return false;
            if (_verState == VerState.Checking) return false;
            if (_lastState == "Running" && (snap.Pid <= 0 || snap.WorkingSetBytes <= 0)) return false;
            return true;
        }

        public string BuildSelfTestReport()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("InstallDir            : " + _installDir);
            sb.AppendLine("lblInstallDir.Text    : " + _lblInstallDir.Text);
            sb.AppendLine("lblDetail.Text        : " + _lblDetail.Text);
            sb.AppendLine("lblState.Text         : " + _lblState.Text);
            sb.AppendLine("lblWeb.Text           : " + _lblWeb.Text);
            sb.AppendLine("lblDns.Text           : " + _lblDns.Text);
            sb.AppendLine("lblStartMode.Text     : " + _lblStartMode.Text);
            sb.AppendLine("lblProt.Text          : " + _lblProt.Text);
            sb.AppendLine("btnProtect.Text       : " + _btnProtect.Text);
            sb.AppendLine("WebUrl                : " + _webUrl);
            sb.AppendLine("lblChangeDir.Text     : " + _lblChangeDir.Text);
            sb.AppendLine("verCanUpdate          : " + (_verCanUpdate ? "True" : "False"));
            sb.AppendLine("lblLatest.Text        : " + _lblLatest.Text);
            sb.AppendLine("lblVerAct.Text        : " + _lblVerAct.Text);
            sb.AppendLine("lblVerAct.Underline   : " + _lblVerAct.Font.Underline);
            sb.AppendLine("lblVerAct.Cursor      : " + _lblVerAct.Cursor.ToString());
            return sb.ToString();
        }

        public void SaveSelfTestShot(string path)
        {
            using (Bitmap bmp = new Bitmap(Width, Height))
            {
                DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
