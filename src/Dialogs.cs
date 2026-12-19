using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AdgConsole
{
    internal sealed class PasswordDialog : Form
    {
        private readonly TextBox _tb;

        public PasswordDialog(string purpose)
        {
            Text = "验证面板密码";
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.S(360), Theme.S(186));
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.White;
            Font = Theme.Body;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Theme.MakeLabel("首次使用" + purpose + "需要验证一次面板密码，", 20, 16, 322, 20, Theme.Small, Theme.Sub, this);
            Theme.MakeLabel("密码会加密保存在本机，之后不再询问。", 20, 36, 322, 20, Theme.Small, Theme.Sub, this);
            Theme.MakeLabel("密码", 20, 70, 40, 24, Theme.Body, Theme.Text, this);

            _tb = new TextBox();
            _tb.Location = new Point(Theme.S(64), Theme.S(68));
            _tb.Size = new Size(Theme.S(276), Theme.S(26));
            _tb.Font = Theme.Body;
            _tb.UseSystemPasswordChar = true;
            _tb.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(_tb);

            Button ok = Theme.MakeButton("确定", 200, 118, 66, 32, Theme.Text, Theme.Border, this);
            ok.DialogResult = DialogResult.OK;
            Button cancel = Theme.MakeButton("取消", 274, 118, 66, 32, Theme.Text, Theme.Border, this);
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = ok;
            CancelButton = cancel;

            Shown += delegate { try { _tb.Focus(); } catch { } };
        }

        public static string Ask(IWin32Window owner, string purpose)
        {
            using (PasswordDialog d = new PasswordDialog(purpose))
            {
                if (d.ShowDialog(owner) == DialogResult.OK)
                {
                    string v = d._tb.Text;
                    if (v != null && v.Trim().Length > 0) return v;
                }
            }
            return null;
        }
    }

    internal sealed class InstallDirDialog : Form
    {
        private readonly TextBox _tb;
        private readonly Label _hint;
        private readonly Label _note;
        private readonly Button _ok;
        public string PickedDir = "";

        public InstallDirDialog(string initialDir)
        {
            Text = "选择安装位置";
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Theme.S(520), Theme.S(292));
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.White;
            Font = Theme.Body;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Font fTitle = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            Theme.MakeLabel("选择 AdGuard Home 的安装位置", 24, 18, 472, 28, fTitle, Theme.Text, this);
            Theme.MakeLabel("请选择 AdGuard Home 所在的文件夹（里面应包含 AdGuardHome.exe），就像安装软件时选择安装目录一样。", 24, 52, 472, 38, Theme.Small, Theme.Sub, this);
            Theme.MakeLabel("安装位置", 24, 104, 64, 24, Theme.Body, Theme.Text, this);

            _tb = new TextBox();
            _tb.Location = new Point(Theme.S(92), Theme.S(102));
            _tb.Size = new Size(Theme.S(324), Theme.S(26));
            _tb.Font = Theme.Body;
            _tb.BorderStyle = BorderStyle.FixedSingle;
            _tb.Text = initialDir ?? "";
            Controls.Add(_tb);

            Button browse = Theme.MakeButton("浏览…", 424, 100, 72, 30, Theme.Text, Theme.Border, this);
            browse.Click += delegate
            {
                using (FolderBrowserDialog fb = new FolderBrowserDialog())
                {
                    fb.Description = "选择 AdGuard Home 安装目录（包含 AdGuardHome.exe）";
                    fb.ShowNewFolderButton = false;
                    string cur = (_tb.Text ?? "").Trim().Trim('"');
                    if (cur.Length > 0 && Directory.Exists(cur)) fb.SelectedPath = cur;
                    if (fb.ShowDialog(this) == DialogResult.OK) _tb.Text = fb.SelectedPath;
                }
            };

            _hint = Theme.MakeLabel("", 92, 136, 404, 20, Theme.Small, Theme.Sub, this);
            _note = Theme.MakeLabel("", 24, 166, 472, 34, Theme.Note, Theme.Sub, this);
            _note.TextAlign = ContentAlignment.TopLeft;
            Theme.MakeLabel("之后可在主界面「安装位置」一行点击「更改…」重新选择。", 24, 246, 300, 18, Theme.Note, Theme.Sub, this);

            _ok = Theme.MakeButton("确定", 336, 236, 76, 34, Theme.Green, Color.FromArgb(134, 239, 172), this);
            Button cancel = Theme.MakeButton("取消", 420, 236, 76, 34, Theme.Text, Theme.Border, this);
            AcceptButton = _ok;
            CancelButton = cancel;
            _tb.TextChanged += delegate { UpdateState(); };

            _ok.Click += delegate
            {
                string t = (_tb.Text ?? "").Trim().Trim('"');
                if (!Misc.TestInstallDir(t)) return;
                try { t = Path.GetFullPath(t).TrimEnd('\\'); } catch { }
                PickedDir = t;
                DialogResult = DialogResult.OK;
                Close();
            };
            cancel.Click += delegate
            {
                PickedDir = "";
                DialogResult = DialogResult.Cancel;
                Close();
            };
            Shown += delegate
            {
                try { _tb.Focus(); _tb.SelectionStart = _tb.Text.Length; } catch { }
            };
            UpdateState();
        }

        private void UpdateState()
        {
            string t = (_tb.Text ?? "").Trim().Trim('"');
            bool ok = false;
            string msg = "请选择或输入包含 AdGuardHome.exe 的文件夹";
            Color col = Theme.Sub;
            if (t.Length > 0)
            {
                if (!Directory.Exists(t))
                {
                    msg = "文件夹不存在，请检查路径是否写错";
                    col = Theme.Red;
                }
                else if (!File.Exists(Path.Combine(t, "AdGuardHome.exe")))
                {
                    msg = "这个文件夹里没有 AdGuardHome.exe，请重新选择";
                    col = Theme.Red;
                }
                else
                {
                    ok = true;
                    col = Theme.Green;
                    if (File.Exists(Path.Combine(t, "AdGuardHome.yaml")))
                        msg = "已找到 AdGuardHome.exe 和 AdGuardHome.yaml";
                    else
                        msg = "已找到 AdGuardHome.exe（该目录下未见 AdGuardHome.yaml）";
                }
            }
            _hint.Text = msg;
            _hint.ForeColor = col;
            _ok.Enabled = ok;

            string note = "";
            if (t.Length > 0)
            {
                string svcDir = ConfigReader.GetServiceInstallDir(AppInfo.ServiceName);
                if (!string.IsNullOrEmpty(svcDir))
                {
                    string a = t.TrimEnd('\\').ToLowerInvariant();
                    string b = svcDir.TrimEnd('\\').ToLowerInvariant();
                    if (a != b)
                        note = "提示：Windows 服务 " + AppInfo.ServiceName + " 当前登记的路径是 " + svcDir + "\n两者不一致时，版本 / 日志可能读不到正在运行的服务。";
                }
            }
            _note.Text = note;
        }

        public static string Ask(IWin32Window owner, string initialDir)
        {
            using (InstallDirDialog d = new InstallDirDialog(initialDir))
            {
                if (d.ShowDialog(owner) == DialogResult.OK && d.PickedDir.Length > 0) return d.PickedDir;
            }
            return "";
        }
    }
}
