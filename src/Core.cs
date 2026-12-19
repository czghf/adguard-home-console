using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AdgConsole
{
    internal static class AppInfo
    {
        public const string ServiceName = "AdGuardHome";
        public const string VersionUrl = "https://static.adtidy.org/adguardhome/release/version.json";
        public const string ReleasesLatest = "https://github.com/AdguardTeam/AdGuardHome/releases/latest";
        public const string AppTitle = "AdGuard Home 控制台";

        public static readonly string AppDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AdGuardHomeControl");
        public static readonly string CredFile = Path.Combine(AppDir, "cred.bin");
        public static readonly string OldCredFile = Path.Combine(AppDir, "cred.dat");
        public static readonly string InstallDirFile = Path.Combine(AppDir, "installdir.txt");
        public static readonly string LastZipFile = Path.Combine(AppDir, "lastzip.txt");
    }

    internal sealed class Cred
    {
        public readonly string User;
        public readonly string Pass;
        public Cred(string user, string pass) { User = user; Pass = pass; }
    }

    internal sealed class ConfigInfo
    {
        public string HttpHost = "127.0.0.1";
        public int HttpPort = 3000;
        public bool Tls = false;
        public int DnsPort = 53;

        public string GetWebHost()
        {
            string h = HttpHost ?? "";
            h = h.Trim();
            if (h.Length == 0 || h == "0.0.0.0" || h == "::" || h == "*" || h == "localhost") return "127.0.0.1";
            return h;
        }

        public string BuildWebUrl()
        {
            string h = GetWebHost();
            string hostForUrl = h.IndexOf(':') >= 0 ? "[" + h + "]" : h;
            return (Tls ? "https" : "http") + "://" + hostForUrl + ":" + HttpPort.ToString(CultureInfo.InvariantCulture);
        }

        public string DnsText
        {
            get { return DnsPort.ToString(CultureInfo.InvariantCulture) + "（TCP / UDP）"; }
        }
    }

    internal static class ConfigReader
    {
        public static ConfigInfo Parse(string dir)
        {
            ConfigInfo res = new ConfigInfo();
            try
            {
                if (string.IsNullOrEmpty(dir)) return res;
                string cfg = Path.Combine(dir, "AdGuardHome.yaml");
                if (!File.Exists(cfg)) return res;
                string[] lines = File.ReadAllLines(cfg);
                string section = "", sub = "";
                foreach (string raw in lines)
                {
                    if (raw == null) continue;
                    string t = raw.Trim();
                    if (t.Length == 0 || t.StartsWith("#")) continue;
                    int indent = raw.Length - raw.TrimStart().Length;
                    if (indent == 0)
                    {
                        Match m0 = Regex.Match(t, "^([A-Za-z0-9_]+):");
                        section = m0.Success ? m0.Groups[1].Value : "";
                        sub = "";
                        continue;
                    }
                    if (section == "http")
                    {
                        if (indent == 2)
                        {
                            Match mk = Regex.Match(t, "^([A-Za-z0-9_]+):\\s*(.*)$");
                            if (mk.Success)
                            {
                                string k = mk.Groups[1].Value;
                                string v = mk.Groups[2].Value.Trim();
                                sub = k;
                                if (k == "address" && v.Length > 0)
                                {
                                    v = v.Trim('"').Trim('\'');
                                    string h = "";
                                    int p = 0;
                                    Match m6 = Regex.Match(v, "^\\[([^\\]]+)\\]:(\\d+)$");
                                    Match m4 = Regex.Match(v, "^([^:]*):(\\d+)$");
                                    if (m6.Success) { h = m6.Groups[1].Value; p = int.Parse(m6.Groups[2].Value, CultureInfo.InvariantCulture); }
                                    else if (m4.Success) { h = m4.Groups[1].Value; p = int.Parse(m4.Groups[2].Value, CultureInfo.InvariantCulture); }
                                    else if (Regex.IsMatch(v, "^\\d+$")) { p = int.Parse(v, CultureInfo.InvariantCulture); }
                                    if (p > 0) { res.HttpPort = p; if (h.Length > 0) res.HttpHost = h; }
                                }
                            }
                        }
                        else if (indent >= 4 && sub == "tls")
                        {
                            Match mt = Regex.Match(t, "^enabled:\\s*(true|false)");
                            if (mt.Success && mt.Groups[1].Value == "true") res.Tls = true;
                        }
                    }
                    else if (section == "dns" && indent == 2)
                    {
                        Match mp = Regex.Match(t, "^port:\\s*(\\d+)");
                        if (mp.Success) res.DnsPort = int.Parse(mp.Groups[1].Value, CultureInfo.InvariantCulture);
                        Match mk2 = Regex.Match(t, "^([A-Za-z0-9_]+):");
                        if (mk2.Success) sub = mk2.Groups[1].Value;
                    }
                }
            }
            catch { }
            return res;
        }

        public static string GetStartModeText(string serviceName)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName))
                {
                    if (k == null) return "—";
                    object startObj = k.GetValue("Start");
                    if (startObj == null) return "—";
                    int start = Convert.ToInt32(startObj, CultureInfo.InvariantCulture);
                    if (start == 2)
                    {
                        object delayed = k.GetValue("DelayedAutostart");
                        if (delayed != null && Convert.ToInt32(delayed, CultureInfo.InvariantCulture) == 1) return "自动（延迟启动）";
                        return "自动";
                    }
                    if (start == 3) return "手动";
                    if (start == 4) return "禁用";
                    if (start == 0) return "引导启动";
                    if (start == 1) return "系统启动";
                    return "未知(" + start.ToString(CultureInfo.InvariantCulture) + ")";
                }
            }
            catch { return "—"; }
        }

        public static string GetServiceInstallDir(string serviceName)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName))
                {
                    if (k == null) return "";
                    string p = Convert.ToString(k.GetValue("ImagePath"), CultureInfo.InvariantCulture);
                    if (string.IsNullOrEmpty(p)) return "";
                    p = p.Trim();
                    Match mq = Regex.Match(p, "^\"([^\"]+)\"");
                    if (mq.Success) p = mq.Groups[1].Value;
                    else
                    {
                        Match me = Regex.Match(p, "^(.*?\\.exe)(\\s|$)");
                        if (me.Success) p = me.Groups[1].Value;
                    }
                    if (p.Length == 0) return "";
                    return Path.GetDirectoryName(p) ?? "";
                }
            }
            catch { return ""; }
        }
    }

    internal static class VersionUtil
    {
        private sealed class VerInfo
        {
            public int[] Nums;
            public string Pre;
        }

        private static VerInfo ParseVer(string v)
        {
            string s = (v ?? "").Trim();
            if (s.StartsWith("v") || s.StartsWith("V")) s = s.Substring(1);
            int plus = s.IndexOf('+');
            if (plus >= 0) s = s.Substring(0, plus);
            string pre = "";
            int dash = s.IndexOf('-');
            if (dash >= 0) { pre = s.Substring(dash + 1); s = s.Substring(0, dash); }
            string[] parts = s.Split('.');
            int[] nums = new int[] { 0, 0, 0 };
            for (int i = 0; i < 3; i++)
            {
                int n = 0;
                if (i < parts.Length) int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                nums[i] = n;
            }
            return new VerInfo { Nums = nums, Pre = pre };
        }

        private static int ComparePre(string a, string b)
        {
            string[] pa = string.IsNullOrEmpty(a) ? new string[0] : a.Split('.');
            string[] pb = string.IsNullOrEmpty(b) ? new string[0] : b.Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                if (i >= pa.Length) return -1;
                if (i >= pb.Length) return 1;
                string x = pa[i], y = pb[i];
                int nx, ny;
                bool ix = int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out nx);
                bool iy = int.TryParse(y, NumberStyles.Integer, CultureInfo.InvariantCulture, out ny);
                if (ix && iy)
                {
                    if (nx < ny) return -1;
                    if (nx > ny) return 1;
                }
                else if (ix && !iy) return -1;
                else if (!ix && iy) return 1;
                else
                {
                    int c = string.CompareOrdinal(x, y);
                    if (c < 0) return -1;
                    if (c > 0) return 1;
                }
            }
            return 0;
        }

        public static int Compare(string a, string b)
        {
            VerInfo pa = ParseVer(a), pb = ParseVer(b);
            for (int i = 0; i < 3; i++)
            {
                if (pa.Nums[i] > pb.Nums[i]) return 1;
                if (pa.Nums[i] < pb.Nums[i]) return -1;
            }
            bool hasA = !string.IsNullOrEmpty(pa.Pre), hasB = !string.IsNullOrEmpty(pb.Pre);
            if (!hasA && !hasB) return 0;
            if (!hasA) return 1;
            if (!hasB) return -1;
            return ComparePre(pa.Pre, pb.Pre);
        }

        private static readonly Regex VerBannerRe = new Regex(
            "AdGuard Home, version (v[0-9]+\\.[0-9]+\\.[0-9]+)|current_version=(v?[0-9]+\\.[0-9]+\\.[0-9]+)", RegexOptions.Compiled);
        private static readonly Regex LogLatestRe = new Regex("new_version=v?([0-9]+\\.[0-9]+\\.[0-9]+)", RegexOptions.Compiled);

        public static string GetLatestFromLog(string logPath)
        {
            try
            {
                if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath)) return null;
                string last = null;
                using (FileStream fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        Match m = LogLatestRe.Match(line);
                        if (m.Success) last = "v" + m.Groups[1].Value;
                    }
                }
                return last;
            }
            catch { return null; }
        }
    }

    internal sealed class LogVersionCache
    {
        private string _path;
        private string _key;
        private string _val;

        public void Invalidate() { _path = null; _key = null; _val = null; }

        public string Get(string logPath)
        {
            try
            {
                if (string.IsNullOrEmpty(logPath) || !File.Exists(logPath)) return "—";
                FileInfo fi = new FileInfo(logPath);
                string key = fi.Length.ToString(CultureInfo.InvariantCulture) + "|" + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
                if (_path == logPath && _key == key && !string.IsNullOrEmpty(_val)) return _val;
                string val = null;
                using (FileStream fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        if (line.IndexOf("version", StringComparison.OrdinalIgnoreCase) < 0 && line.IndexOf("current_version", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        Match m = LogVersionRegex.Match(line);
                        if (!m.Success) continue;
                        if (m.Groups[1].Success) val = m.Groups[1].Value;
                        else if (m.Groups[2].Success) val = "v" + m.Groups[2].Value.TrimStart('v');
                    }
                }
                if (!string.IsNullOrEmpty(val))
                {
                    _path = logPath; _key = key; _val = val;
                    return val;
                }
                if (_path == logPath && !string.IsNullOrEmpty(_val)) return _val;
            }
            catch { }
            return "—";
        }

        private static readonly Regex LogVersionRegex = new Regex(
            "AdGuard Home, version (v[0-9]+\\.[0-9]+\\.[0-9]+)|current_version=(v?[0-9]+\\.[0-9]+\\.[0-9]+)", RegexOptions.Compiled);
    }

    /// <summary>极简 JSON 解析器：只处理标准对象/数组/字符串/数字/布尔/null，避免引入额外程序集。</summary>
    internal static class MiniJson
    {
        public static object Parse(string s)
        {
            if (s == null) return null;
            int i = 0;
            return ParseValue(s, ref i);
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't') { if (i + 4 <= s.Length && s.Substring(i, 4) == "true") { i += 4; return true; } }
            if (c == 'f') { if (i + 5 <= s.Length && s.Substring(i, 5) == "false") { i += 5; return false; } }
            if (c == 'n') { if (i + 4 <= s.Length && s.Substring(i, 4) == "null") { i += 4; return null; } }
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            if (i > start)
            {
                double d;
                if (double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            }
            i++;
            return null;
        }

        private static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
            i++; // {
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == '}') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                if (s[i] != '"') { i++; continue; }
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ':') i++;
                object val = ParseValue(s, ref i);
                d[key] = val;
            }
            return d;
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            List<object> list = new List<object>();
            i++; // [
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == ']') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                list.Add(ParseValue(s, ref i));
            }
            return list;
        }

        private static string ParseString(string s, ref int i)
        {
            StringBuilder sb = new StringBuilder();
            i++; // opening quote
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') break;
                if (c == '\\' && i < s.Length)
                {
                    char e = s[i++];
                    if (e == '"') sb.Append('"');
                    else if (e == '\\') sb.Append('\\');
                    else if (e == '/') sb.Append('/');
                    else if (e == 'b') sb.Append('\b');
                    else if (e == 'f') sb.Append('\f');
                    else if (e == 'n') sb.Append('\n');
                    else if (e == 'r') sb.Append('\r');
                    else if (e == 't') sb.Append('\t');
                    else if (e == 'u' && i + 4 <= s.Length)
                    {
                        int code;
                        if (int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        {
                            sb.Append((char)code);
                            i += 4;
                        }
                    }
                    else sb.Append(e);
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static Dictionary<string, object> AsDict(object o)
        {
            return o as Dictionary<string, object>;
        }

        public static string GetString(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return null;
            return v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static bool? GetBool(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return null;
            if (v is bool) return (bool)v;
            return null;
        }
    }

    internal static class CredStore
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("AGHC1\n");
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AdGuardHomeConsole");
        private static bool _loaded;
        private static Cred _cache;

        public static Cred Load()
        {
            if (_loaded) return _cache;
            _loaded = true;
            _cache = LoadNew();
            if (_cache == null) _cache = LoadOldClixml();
            return _cache;
        }

        public static bool HasCred() { return Load() != null; }

        public static void Save(Cred c)
        {
            if (c == null) return;
            _cache = c;
            _loaded = true;
            try
            {
                Directory.CreateDirectory(AppInfo.AppDir);
                byte[] user = Encoding.UTF8.GetBytes(c.User ?? "admin");
                byte[] pw = Encoding.UTF8.GetBytes(c.Pass ?? "");
                byte[] enc = ProtectedData.Protect(pw, Entropy, DataProtectionScope.CurrentUser);
                using (MemoryStream ms = new MemoryStream())
                using (BinaryWriter bw = new BinaryWriter(ms))
                {
                    bw.Write(Magic);
                    bw.Write(user.Length);
                    bw.Write(user);
                    bw.Write(enc.Length);
                    bw.Write(enc);
                    bw.Flush();
                    File.WriteAllBytes(AppInfo.CredFile, ms.ToArray());
                }
            }
            catch { }
        }

        public static void SaveIfMissing(Cred c)
        {
            if (c == null) return;
            if (!File.Exists(AppInfo.CredFile)) Save(c);
        }

        public static void Clear()
        {
            _cache = null;
            _loaded = true;
            try { if (File.Exists(AppInfo.CredFile)) File.Delete(AppInfo.CredFile); } catch { }
            try { if (File.Exists(AppInfo.OldCredFile)) File.Delete(AppInfo.OldCredFile); } catch { }
        }

        private static Cred LoadNew()
        {
            try
            {
                if (!File.Exists(AppInfo.CredFile)) return null;
                byte[] all = File.ReadAllBytes(AppInfo.CredFile);
                if (all.Length < Magic.Length + 8) return null;
                for (int i = 0; i < Magic.Length; i++) if (all[i] != Magic[i]) return null;
                int pos = Magic.Length;
                int ulen = BitConverter.ToInt32(all, pos); pos += 4;
                if (ulen < 0 || ulen > 1024 || pos + ulen + 4 > all.Length) return null;
                string user = Encoding.UTF8.GetString(all, pos, ulen); pos += ulen;
                int elen = BitConverter.ToInt32(all, pos); pos += 4;
                if (elen < 0 || pos + elen > all.Length) return null;
                byte[] enc = new byte[elen];
                Buffer.BlockCopy(all, pos, enc, 0, elen);
                byte[] plain = ProtectedData.Unprotect(enc, Entropy, DataProtectionScope.CurrentUser);
                return new Cred(user, Encoding.UTF8.GetString(plain));
            }
            catch { return null; }
        }

        // 兼容旧版 PowerShell Export-Clixml 保存的 PSCredential（仅用于平滑迁移）
        private static Cred LoadOldClixml()
        {
            try
            {
                if (!File.Exists(AppInfo.OldCredFile)) return null;
                string xml = File.ReadAllText(AppInfo.OldCredFile);
                Match mu = Regex.Match(xml, "<S N=\"UserName\">(.*?)</S>", RegexOptions.Singleline);
                Match mp = Regex.Match(xml, "<SS N=\"Password\">(.*?)</SS>", RegexOptions.Singleline);
                if (!mp.Success) return null;
                string user = mu.Success ? XmlUnescape(mu.Groups[1].Value) : "admin";
                string hex = Regex.Replace(mp.Groups[1].Value, "\\s+", "");
                if (hex.Length == 0 || (hex.Length % 2) != 0) return null;
                byte[] enc = new byte[hex.Length / 2];
                for (int i = 0; i < enc.Length; i++)
                {
                    enc[i] = (byte)Convert.ToInt32(hex.Substring(i * 2, 2), 16);
                }
                byte[] plain = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                string pass = Encoding.Unicode.GetString(plain);
                if (pass.Length == 0) return null;
                return new Cred(user, pass);
            }
            catch { return null; }
        }

        private static string XmlUnescape(string s)
        {
            return s.Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'").Replace("&amp;", "&");
        }
    }

    internal sealed class ApiException : Exception
    {
        public int StatusCode;
        public string BodyText;
        public ApiException(int code, string message) : base(message)
        {
            StatusCode = code;
            BodyText = message;
        }
    }

    internal static class HttpApi
    {
        private static readonly Regex HtmlRe = new Regex("<[^>]+>", RegexOptions.Compiled);

        public static string Request(string baseUrl, string method, string path, string body, Cred cred, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(baseUrl + path);
            req.Method = method;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null; // 本机面板直连
            req.KeepAlive = false;
            req.UserAgent = "AdGuardHomeConsole/2.0";
            if (cred != null)
            {
                string pair = (cred.User ?? "admin") + ":" + (cred.Pass ?? "");
                req.Headers["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(pair));
            }
            if (body != null)
            {
                req.ContentType = "application/json";
                byte[] data = Encoding.UTF8.GetBytes(body);
                req.ContentLength = data.Length;
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            }
            try
            {
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch (WebException ex)
            {
                int code = 0;
                string text = "";
                HttpWebResponse hr = ex.Response as HttpWebResponse;
                if (hr != null)
                {
                    code = (int)hr.StatusCode;
                    try
                    {
                        using (StreamReader sr = new StreamReader(hr.GetResponseStream(), Encoding.UTF8)) text = sr.ReadToEnd();
                    }
                    catch { }
                    try { hr.Close(); } catch { }
                }
                string msg = CleanErrorText(text);
                if (msg.Length == 0) msg = ex.Message;
                if (msg.Length > 200) msg = msg.Substring(0, 200) + "…";
                throw new ApiException(code, msg);
            }
        }

        private static string CleanErrorText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string t = HtmlRe.Replace(text, " ");
            t = Regex.Replace(t, "\\s+", " ").Trim();
            return t;
        }

        public static string FetchString(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.KeepAlive = false;
            req.UserAgent = "AdGuardHomeConsole/2.0";
            // 不覆盖 Proxy：沿用系统代理设置
            using (WebResponse resp = req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }
    }

    /// <summary>缓存上次在线检测成功的最新版本号：启动时先展示缓存，后台静默刷新。</summary>
    internal static class VersionCache
    {
        private static readonly string FilePath = Path.Combine(AppInfo.AppDir, "latest.txt");

        public static string Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    string s = File.ReadAllLines(FilePath)[0].Trim();
                    if (s.Length > 0 && s.Length <= 32) return s;
                }
            }
            catch { }
            return "";
        }

        public static void Save(string version)
        {
            try
            {
                if (string.IsNullOrEmpty(version)) return;
                Directory.CreateDirectory(AppInfo.AppDir);
                File.WriteAllText(FilePath, version.Trim(), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    internal sealed class UpdateResult
    {        public bool Ok;
        public string Message = "";
        public string ReleaseUrl = AppInfo.ReleasesLatest;
        public string NewVersion = "";
        public bool AuthFailed;
        public bool AuthOk;
    }

    internal static class UpdateWorker
    {
        public static UpdateResult Run(string baseUrl, Cred cred, string oldVer)
        {
            UpdateResult res = new UpdateResult();
            Dictionary<string, object> vinfo = null;
            try
            {
                string txt = HttpApi.Request(baseUrl, "POST", "/control/version.json", "{\"recheck_now\":true}", cred, 20000);
                vinfo = MiniJson.Parse(txt) as Dictionary<string, object>;
                res.AuthOk = true;
            }
            catch (ApiException ex)
            {
                if (ex.StatusCode == 401 || ex.StatusCode == 403)
                {
                    res.AuthFailed = true;
                    res.Message = "面板密码验证失败（HTTP " + ex.StatusCode.ToString(CultureInfo.InvariantCulture) + "），请重新输入一次";
                }
                else if (ex.StatusCode >= 500)
                {
                    res.Message = "AdGuard Home 检查更新失败：" + ex.BodyText;
                }
                else
                {
                    res.Message = "无法连接 AdGuard Home 的更新接口：" + ex.BodyText;
                }
                return res;
            }
            catch (Exception ex)
            {
                res.Message = "无法连接 AdGuard Home 的更新接口：" + ex.Message;
                return res;
            }

            if (vinfo != null)
            {
                string ann = MiniJson.GetString(vinfo, "announcement_url");
                if (!string.IsNullOrEmpty(ann) && ann.StartsWith("https://github.com/AdguardTeam/AdGuardHome/releases", StringComparison.OrdinalIgnoreCase))
                    res.ReleaseUrl = ann;
                bool? disabled = MiniJson.GetBool(vinfo, "disabled");
                if (disabled == true) { res.Message = "AdGuard Home 已禁用更新功能"; return res; }
            }
            string newVer = vinfo != null ? MiniJson.GetString(vinfo, "new_version") : null;
            if (newVer == null) newVer = "";
            res.NewVersion = newVer;
            if (newVer.Length == 0 || VersionUtil.Compare(newVer, oldVer) <= 0)
            {
                res.Message = "AdGuard Home 自己检查后没有发现比当前 " + oldVer + " 更新的版本";
                return res;
            }
            if (vinfo != null)
            {
                bool? canAuto = MiniJson.GetBool(vinfo, "can_autoupdate");
                if (canAuto.HasValue && !canAuto.Value)
                {
                    res.Message = "AdGuard Home 表示当前环境不允许自动更新（can_autoupdate=false）";
                    return res;
                }
            }

            string updateErr = "";
            bool rejected = false;
            try
            {
                HttpApi.Request(baseUrl, "POST", "/control/update", null, cred, 180000);
            }
            catch (ApiException ex)
            {
                if (ex.StatusCode == 401 || ex.StatusCode == 403)
                {
                    res.AuthFailed = true;
                    res.Message = "面板密码验证失败（HTTP " + ex.StatusCode.ToString(CultureInfo.InvariantCulture) + "）";
                    return res;
                }
                if (ex.StatusCode == 400)
                {
                    rejected = true;
                    updateErr = "AdGuard Home 拒绝了更新请求：" + ex.BodyText;
                }
                else
                {
                    updateErr = "更新请求未正常返回（" + ex.BodyText + "）";
                }
            }
            catch (Exception ex)
            {
                updateErr = "更新请求未正常返回（" + ex.Message + "）";
            }
            if (rejected) { res.Message = updateErr; return res; }

            DateTime deadline = DateTime.UtcNow.AddSeconds(90);
            string lastSeen = "";
            while (DateTime.UtcNow < deadline)
            {
                System.Threading.Thread.Sleep(2000);
                try
                {
                    string txt = HttpApi.Request(baseUrl, "GET", "/control/status", null, cred, 5000);
                    Dictionary<string, object> st = MiniJson.Parse(txt) as Dictionary<string, object>;
                    string sv = st != null ? MiniJson.GetString(st, "version") : null;
                    if (!string.IsNullOrEmpty(sv))
                    {
                        lastSeen = sv;
                        if (VersionUtil.Compare(sv, oldVer) > 0)
                        {
                            res.Ok = true;
                            res.NewVersion = sv;
                            res.Message = "已更新到 " + sv;
                            res.AuthOk = true;
                            return res;
                        }
                    }
                }
                catch (ApiException ex)
                {
                    if (ex.StatusCode == 401 || ex.StatusCode == 403)
                    {
                        res.AuthFailed = true;
                        res.Message = "面板密码验证失败（HTTP 401），请重新输入一次";
                        return res;
                    }
                }
                catch { }
            }
            string seen = lastSeen.Length > 0 ? "当前仍是 " + lastSeen : "服务暂时没有响应";
            if (updateErr.Length > 0) res.Message = updateErr + "，且 90 秒内未确认新版本上线（" + seen + "）";
            else res.Message = "内置更新接口返回成功，但 90 秒内没有等到新版本上线（" + seen + "）";
            return res;
        }
    }

    internal static class ServiceUtil
    {
        public static string GetState(string serviceName)
        {
            try
            {
                using (ServiceController sc = new ServiceController(serviceName))
                {
                    return sc.Status.ToString();
                }
            }
            catch (InvalidOperationException) { return "Missing"; }
            catch { return "Missing"; }
        }

        public static bool WaitState(string serviceName, string want, int timeoutSec)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSec);
            while (DateTime.UtcNow < deadline)
            {
                if (GetState(serviceName) == want) return true;
                System.Threading.Thread.Sleep(300);
            }
            return GetState(serviceName) == want;
        }

        public static bool RunAction(string serviceName, string act)
        {
            string st = GetState(serviceName);
            if (st == "Missing") throw new Exception("没有找到名为 " + serviceName + " 的服务");
            if (act == "start")
            {
                if (st == "Running") return true;
                using (ServiceController sc = new ServiceController(serviceName))
                {
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(25));
                }
                return WaitState(serviceName, "Running", 5);
            }
            if (act == "stop")
            {
                if (st != "Running") return true;
                using (ServiceController sc = new ServiceController(serviceName))
                {
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                }
                return WaitState(serviceName, "Stopped", 5);
            }
            if (act == "restart")
            {
                if (st == "Running")
                {
                    using (ServiceController sc = new ServiceController(serviceName))
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                    }
                    WaitState(serviceName, "Stopped", 5);
                }
                using (ServiceController sc = new ServiceController(serviceName))
                {
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(25));
                }
                return WaitState(serviceName, "Running", 5);
            }
            throw new Exception("未知操作: " + act);
        }
    }

    internal static class Misc
    {
        public static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal pr = new WindowsPrincipal(id);
                    return pr.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        public static string FormatUptime(DateTime startLocal)
        {
            TimeSpan d = DateTime.Now - startLocal;
            if (d.TotalSeconds < 0) d = TimeSpan.Zero;
            if (d.TotalDays >= 1) return ((int)d.TotalDays).ToString(CultureInfo.InvariantCulture) + " 天 " + d.Hours.ToString(CultureInfo.InvariantCulture) + " 小时";
            if (d.TotalHours >= 1) return ((int)d.TotalHours).ToString(CultureInfo.InvariantCulture) + " 小时 " + d.Minutes.ToString(CultureInfo.InvariantCulture) + " 分";
            int mins = (int)Math.Max(1, d.TotalMinutes);
            return mins.ToString(CultureInfo.InvariantCulture) + " 分钟";
        }

        public static bool TestInstallDir(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir)) return false;
                return File.Exists(Path.Combine(dir, "AdGuardHome.exe"));
            }
            catch { return false; }
        }

        public static string GetSavedInstallDir()
        {
            try
            {
                if (File.Exists(AppInfo.InstallDirFile))
                {
                    string d = File.ReadAllLines(AppInfo.InstallDirFile)[0].Trim();
                    if (d.Length > 0) return d;
                }
            }
            catch { }
            return "";
        }

        public static void SaveInstallDir(string dir)
        {
            try
            {
                Directory.CreateDirectory(AppInfo.AppDir);
                File.WriteAllText(AppInfo.InstallDirFile, dir, new UTF8Encoding(false));
            }
            catch { }
        }

        public static string GetInstallDirHint()
        {
            List<string> cands = new List<string>();
            string env = Environment.GetEnvironmentVariable("ADGUARD_HOME");
            if (!string.IsNullOrEmpty(env)) cands.Add(env);
            string svcDir = ConfigReader.GetServiceInstallDir(AppInfo.ServiceName);
            if (!string.IsNullOrEmpty(svcDir)) cands.Add(svcDir);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(pf)) cands.Add(Path.Combine(pf, "AdGuardHome"));
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf86)) cands.Add(Path.Combine(pf86, "AdGuardHome"));
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(lad)) cands.Add(Path.Combine(lad, "AdGuardHome"));
            foreach (string c in cands)
            {
                if (TestInstallDir(c))
                {
                    try { return Path.GetFullPath(c).TrimEnd('\\'); } catch { return c; }
                }
            }
            if (!string.IsNullOrEmpty(svcDir)) return svcDir;
            return "";
        }

        public static List<string> GetDefaultZipDirs(string exeDir)
        {
            List<string> list = new List<string>();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                {
                    if (k != null)
                    {
                        string dl = Convert.ToString(k.GetValue("{374DE290-123F-4565-9164-39C4925E467B}"), CultureInfo.InvariantCulture);
                        if (!string.IsNullOrEmpty(dl))
                        {
                            dl = Environment.ExpandEnvironmentVariables(dl);
                            if (dl.Length > 0 && !list.Contains(dl)) list.Add(dl);
                        }
                    }
                }
            }
            catch { }
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile))
            {
                string dl = Path.Combine(profile, "Downloads");
                if (Directory.Exists(dl) && !list.Contains(dl)) list.Add(dl);
                string desk = Path.Combine(profile, "Desktop");
                if (Directory.Exists(desk) && !list.Contains(desk)) list.Add(desk);
            }
            if (!string.IsNullOrEmpty(exeDir) && Directory.Exists(exeDir) && !list.Contains(exeDir)) list.Add(exeDir);
            if (Directory.Exists(AppInfo.AppDir) && !list.Contains(AppInfo.AppDir)) list.Add(AppInfo.AppDir);
            return list;
        }

        public static string FindUpdatePackage(string exeDir)
        {
            foreach (string d in GetDefaultZipDirs(exeDir))
            {
                try
                {
                    if (!Directory.Exists(d)) continue;
                    string[] files = Directory.GetFiles(d, "*AdGuardHome*.zip");
                    string best = null;
                    DateTime bestTime = DateTime.MinValue;
                    foreach (string f in files)
                    {
                        DateTime wt = File.GetLastWriteTime(f);
                        if (wt > bestTime) { bestTime = wt; best = f; }
                    }
                    if (best != null) return best;
                }
                catch { }
            }
            return null;
        }

        public static string GetUpdaterPath(string exeDir)
        {
            string p = Path.Combine(exeDir, "Update-AdGuardHome.ps1");
            if (File.Exists(p)) return p;
            p = Path.Combine(AppInfo.AppDir, "Update-AdGuardHome.ps1");
            if (File.Exists(p)) return p;
            return Path.Combine(exeDir, "Update-AdGuardHome.ps1");
        }

        public static string TestUpdatePackage(string zipPath)
        {
            try
            {
                using (ZipArchive z = ZipFile.OpenRead(zipPath))
                {
                    bool hit = false;
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        string n = e.FullName.Replace('\\', '/');
                        if (n.EndsWith("/AdGuardHome.exe", StringComparison.OrdinalIgnoreCase) || n.Equals("AdGuardHome.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            hit = true;
                            break;
                        }
                    }
                    if (!hit) return "这个压缩包里没有找到 AdGuardHome.exe，可能选错了文件。";
                }
                return "";
            }
            catch (Exception ex)
            {
                return "无法打开这个压缩包：" + ex.Message;
            }
        }
    }
}
