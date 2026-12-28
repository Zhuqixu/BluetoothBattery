// 蓝牙电量：在任务栏常驻显示蓝牙耳机、鼠标、键盘、手柄、音箱的电量。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("蓝牙电量")]
[assembly: AssemblyProduct("蓝牙电量")]
[assembly: AssemblyDescription("在任务栏显示蓝牙设备电量")]
[assembly: AssemblyVersion("1.0.0.0")]

enum Kind { Headset, Mouse, Keyboard, Gamepad, Speaker, Other }

class Dev {
    public string Mac, Name; public Kind Kind; public bool On;
    public int Level = -1;          // Windows 记录的总电量
    public Battery Split;           // 左右耳电量，只有支持的耳机才有
    public bool HasData { get { return Level >= 0 || Split != null; } }
}

// 只读取 Windows 已保存的信息，不和设备额外通信
static class Scanner {
    [StructLayout(LayoutKind.Sequential)] struct Key { public Guid g; public uint p; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint d, string id, uint f);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint d, ref Key k, out uint t, byte[] b, ref uint s, uint f);
    static readonly Guid BatteryKey = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), BtKey = new Guid("83DA6326-97A6-4088-9453-A1923F573B29");
    const string Enum = @"SYSTEM\CurrentControlSet\Enum\";

    static int Prop(string id, Guid g, uint p) {
        uint dev; if (CM_Locate_DevNodeW(out dev, id, 0) != 0) return -1;
        var k = new Key { g = g, p = p }; uint t, s = 64; var b = new byte[64];
        return CM_Get_DevNode_PropertyW(dev, ref k, out t, b, ref s, 0) == 0 && s > 0 ? b[0] : -1;
    }

    public static List<Dev> Scan() {
        var map = new Dictionary<string, Dev>();
        foreach (var bus in new[] { "BTHLE", "BTHENUM" })
            using (var r = Registry.LocalMachine.OpenSubKey(Enum + bus)) {
                if (r == null) continue;
                foreach (var a in r.GetSubKeyNames()) {
                    if (!a.StartsWith("Dev_", StringComparison.OrdinalIgnoreCase) || a.Length < 16) continue;
                    string mac = a.Substring(4, 12).ToLowerInvariant();
                    using (var k = r.OpenSubKey(a)) foreach (var i in k.GetSubKeyNames()) using (var n = k.OpenSubKey(i)) {
                        string id = bus + "\\" + a + "\\" + i;
                        Dev d; if (!map.TryGetValue(mac, out d)) map[mac] = d = new Dev { Mac = mac };
                        var nm = n.GetValue("FriendlyName") as string; if (!string.IsNullOrEmpty(nm)) d.Name = nm;
                        if (Prop(id, BtKey, 15) > 0) d.On = true;
                        Take(d, Prop(id, BatteryKey, 2));
                    }
                }
                // 传统蓝牙设备的电量记在各个服务节点上
                if (bus == "BTHENUM") foreach (var a in r.GetSubKeyNames()) {
                    if (!a.StartsWith("{")) continue;
                    using (var k = r.OpenSubKey(a)) foreach (var i in k.GetSubKeyNames()) {
                        var m = Regex.Match(i, "&([0-9A-Fa-f]{12})_"); Dev d;
                        if (m.Success && map.TryGetValue(m.Groups[1].Value.ToLowerInvariant(), out d) && d.On) Take(d, Prop(bus + "\\" + a + "\\" + i, BatteryKey, 2));
                    }
                }
            }
        var res = new List<Dev>();
        foreach (var d in map.Values) {
            if (string.IsNullOrEmpty(d.Name)) d.Name = "蓝牙设备";
            bool skip; d.Kind = KindOf(d, out skip); if (!skip) res.Add(d);
        }
        return res;
    }
    static void Take(Dev d, int v) { if (v >= 0 && v <= 100 && d.Level < 0) d.Level = v; }

    static Kind KindOf(Dev d, out bool skip) {
        skip = false; int cod = 0, app = 0;
        using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\" + d.Mac)) if (k != null) {
            try { cod = Convert.ToInt32(k.GetValue("COD", 0)); app = Convert.ToInt32(k.GetValue("LEAppearance", 0)); } catch { }
        }
        int major = cod >> 8 & 0x1f, minor = cod >> 2 & 0x3f;
        if (major == 1 || major == 2 || app >> 6 == 1 || app >> 6 == 2) { skip = true; return Kind.Other; } // 电脑、手机
        if (Regex.IsMatch(d.Name, "遥控|remote", RegexOptions.IgnoreCase)) return Kind.Other;
        if (major == 4) {
            if (minor == 5 || minor == 7 || minor == 10) return Kind.Speaker;
            if (minor == 8) return Kind.Other; // 车载
            return Regex.IsMatch(d.Name, "音箱|音响|speaker|soundbar|soundlink|boom", RegexOptions.IgnoreCase) ? Kind.Speaker : Kind.Headset;
        }
        if (major == 5) {
            int low = minor & 15; if (low == 1 || low == 2) return Kind.Gamepad;
            if ((minor & 32) != 0 && (minor & 16) == 0) return Kind.Mouse;
            if ((minor & 16) != 0) return Kind.Keyboard;
        }
        if (app == 0x3C1) return Kind.Keyboard;
        if (app == 0x3C2) return Kind.Mouse;
        if (app == 0x3C3 || app == 0x3C4) return Kind.Gamepad;
        if (app >> 6 == 0x21) return Kind.Speaker;
        if (app >> 6 == 0x25) return Kind.Headset;
        return Kind.Other;
    }
}

static class Settings {
    static readonly Dictionary<string, string> d = new Dictionary<string, string>();
    static string F { get { return Path.Combine(Program.Dir, "settings.txt"); } }
    public static void Load() { try { foreach (var l in File.ReadAllLines(F)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); } } catch { } }
    public static string Get(string k) { lock (d) { string v; return d.TryGetValue(k, out v) ? v : null; } }
    public static void Set(string k, string v) {
        lock (d) {
            if (v == null) d.Remove(k); else d[k] = v;
            var l = new List<string>(); foreach (var p in d) l.Add(p.Key + "=" + p.Value);
            try { File.WriteAllLines(F, l.ToArray()); } catch { }
        }
    }
}

static class Program {
    // 程序放在哪就从哪运行；这里只存设置和日志
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BluetoothBattery");
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "BluetoothBattery", Title = "蓝牙电量";
    static readonly string[] KindName = { "耳机", "鼠标", "键盘", "手柄", "音箱", "其他" };

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    static Control ui; static ContextMenuStrip menu; static volatile bool quit, refresh;
    static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static volatile List<Dev> shown = new List<Dev>();
    static readonly Dictionary<string, NotifyIcon> icons = new Dictionary<string, NotifyIcon>();
    static readonly Dictionary<string, string> drawn = new Dictionary<string, string>();
    static readonly HashSet<string> warned = new HashSet<string>();

    static void Log(string s) {
        try {
            string f = Path.Combine(Dir, "log.txt");
            if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
            File.AppendAllText(f, DateTime.Now.ToString("MM-dd HH:mm:ss ") + s + Environment.NewLine, Encoding.UTF8);
        } catch { }
    }

    [MTAThread]
    static void Main(string[] a) {
        SetProcessDPIAware();
        if (a.Length > 1 && a[0] == "preview") { Preview(a[1]); return; }
        if (a.Length > 1 && a[0] == "icon") { MakeIco(a[1]); return; }
        if (a.Length > 1 && a[0] == "scan") {
            var sb = new StringBuilder();
            foreach (var d in Scanner.Scan()) sb.AppendLine(KindName[(int)d.Kind] + " | " + (d.On ? "已连接" : "未连接") + " | " + d.Level + " | " + d.Name);
            File.WriteAllText(a[1], sb.ToString(), Encoding.UTF8); return;
        }
        if (Application.ExecutablePath.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) {
            MessageBox.Show("请先把「蓝牙电量.exe」从压缩包里拖到桌面，再双击打开。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information); return;
        }
        if (a.Length > 0 && a[0] == "uninstall") { StopRunning(); Uninstall(); return; }
        bool silent = a.Length > 0 && a[0] == "auto"; // 开机启动时不弹窗
        StopRunning();
        bool first; var mtx = new Mutex(true, "BluetoothBattery_app", out first);
        if (!first) return;
        try { Directory.CreateDirectory(Dir); } catch { }
        Settings.Load(); Log("启动");
        try {
            if (Settings.Get("ready") == null) { SetAutoStart(true); Settings.Set("ready", "1"); }
            else if (AutoStart) SetAutoStart(true); // 文件换了位置时更新路径
        } catch (Exception ex) { Log("设置自启失败: " + ex.Message); }
        if (!silent) new Thread(delegate() {
            MessageBox.Show("已经打开了！\n\n看屏幕右下角：小图标下面的数字就是电量。\n没看到的话，点一下右下角的「^」，把图标拖到任务栏上。\n\n" + (AutoStart ? "以后开机会自动启动，所以请不要删除或移动这个文件。\n" : "") + "不想用了，右键点图标，选「卸载」。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }) { IsBackground = true }.Start();
        var t = new Thread(Ui); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        quit = true; Log("退出"); GC.KeepAlive(mtx);
    }

    // ---------- 启动与卸载 ----------
    static bool StopRunning() {
        using (var ev = new EventWaitHandle(false, EventResetMode.AutoReset, "BluetoothBattery_quit")) {
            for (int i = 0; i < 50; i++) {
                bool free; using (new Mutex(false, "BluetoothBattery_app", out free)) { }
                if (free) { ev.Reset(); return true; }
                ev.Set(); Thread.Sleep(200);
            }
        }
        return false;
    }
    static bool AutoStart { get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; } }
    static void SetAutoStart(bool on) {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" auto"); else k.DeleteValue(RunName, false);
    }
    // 关掉自启并删除设置；程序文件由用户自己删
    static void Uninstall() {
        SetAutoStart(false);
        foreach (var f in new[] { "settings.txt", "log.txt" }) try { File.Delete(Path.Combine(Dir, f)); } catch { }
        try { Directory.Delete(Dir); } catch { }
    }
    // ---------- 后台读取 ----------
    static void Worker() {
        var seen = new Dictionary<string, DateTime>(); var last = new Dictionary<string, Dev>();
        var nextSplit = new Dictionary<string, DateTime>(); var goodSplit = new Dictionary<string, DateTime>();
        var fails = new Dictionary<string, int>(); string lastLog = null;
        while (!quit) {
            int wait = 15000;
            try {
                bool force = refresh; refresh = false;
                var all = Scanner.Scan(); var now = DateTime.Now; var list = new List<Dev>();
                foreach (var d in all) {
                    Kind k; if (Enum.TryParse(Settings.Get("kind." + d.Mac), out k)) d.Kind = k;
                    Dev old; last.TryGetValue(d.Mac, out old);
                    if (d.On) {
                        if (d.Kind == Kind.Headset && Regex.IsMatch(d.Name, "vivo|iqoo", RegexOptions.IgnoreCase)) {
                            if (old != null && old.On) d.Split = old.Split;
                            DateTime n; if (force || !nextSplit.TryGetValue(d.Mac, out n) || now >= n) {
                                int f; fails.TryGetValue(d.Mac, out f);
                                try { d.Split = Battery.Read(d.Mac); goodSplit[d.Mac] = now; f = 0; }
                                catch (Exception ex) {
                                    if (f++ == 0) Log("读左右耳失败: " + ex.Message);
                                    DateTime g; if (!goodSplit.TryGetValue(d.Mac, out g) || now - g > TimeSpan.FromMinutes(10)) d.Split = null;
                                }
                                fails[d.Mac] = f; nextSplit[d.Mac] = now.AddSeconds(f >= 3 ? 600 : 60); // 不支持的型号少打扰
                            }
                        }
                        if (d.HasData) { seen[d.Mac] = now; last[d.Mac] = d; }
                        list.Add(d);
                    } else {
                        // 鼠标等休眠时会短暂断开，10 分钟内保留上次的数字；耳机断开就收起
                        DateTime s; if (old != null && d.Kind != Kind.Headset && d.Kind != Kind.Speaker && seen.TryGetValue(d.Mac, out s) && now - s < TimeSpan.FromMinutes(10)) { d.Level = old.Level; list.Add(d); }
                        else last.Remove(d.Mac);
                    }
                }
                list.Sort((x, y) => x.Kind != y.Kind ? y.Kind.CompareTo(x.Kind) : string.CompareOrdinal(x.Mac, y.Mac));
                shown = list;
                var sb = new StringBuilder(); foreach (var d in list) sb.Append(KindName[(int)d.Kind] + " " + d.Name + " " + Text(d) + (d.On ? "" : "(休眠)") + "; ");
                if (sb.ToString() != lastLog) Log("设备: " + (lastLog = sb.ToString()));
                Show();
                // 自动连接：默认关闭，用户在菜单里为某副耳机打开后才生效
                List<Endpoint> eps = null;
                foreach (var d in all) if (!d.On && Settings.Get("auto." + d.Mac) == "1") {
                    if (eps == null) eps = Bt.List();
                    if (Bt.AnyConnected(eps)) wait = 45000;
                    Bt.Send(eps, d.Mac, 0);
                }
            } catch (Exception ex) { Log("出错: " + ex.Message); }
            GC.Collect(); GC.WaitForPendingFinalizers();
            wake.WaitOne(wait);
        }
    }
    static string T(int v) { return v < 0 ? "–" : v + "%"; }
    static string Text(Dev d) { return d.Split != null ? "左 " + T(d.Split.Left) + "  右 " + T(d.Split.Right) + "  盒 " + T(d.Split.Case) : d.Level >= 0 ? T(d.Level) : "读不到电量"; }

    // ---------- 界面 ----------
    static void Ui() {
        ui = new Control(); ui.CreateControl(); IntPtr handle = ui.Handle;
        menu = new ContextMenuStrip(); menu.Items.Add("…"); menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { BuildMenu(); e.Cancel = false; };
        var ev = new EventWaitHandle(false, EventResetMode.AutoReset, "BluetoothBattery_quit");
        ThreadPool.RegisterWaitForSingleObject(ev, delegate { try { ui.BeginInvoke((MethodInvoker)Application.Exit); } catch { } }, null, -1, true);
        SystemEvents.UserPreferenceChanged += delegate { Show(); };
        var w = new Thread(Worker); w.IsBackground = true; w.SetApartmentState(ApartmentState.MTA); w.Start();
        Application.Run();
        foreach (var i in icons.Values) { i.Visible = false; i.Dispose(); }
        GC.KeepAlive(ev);
    }

    static void BuildMenu() {
        menu.Items.Clear();
        foreach (var dev in shown) {
            var d = dev; string hk = "hide." + d.Mac;
            var m = new ToolStripMenuItem(d.Name.Replace("&", "&&") + "    " + Text(d));
            if (d.HasData) {
                var show = new ToolStripMenuItem("在任务栏显示") { Checked = Settings.Get(hk) != "1" };
                show.Click += delegate { Settings.Set(hk, Settings.Get(hk) == "1" ? null : "1"); Render(); };
                m.DropDownItems.Add(show);
                var type = new ToolStripMenuItem("换个图标");
                for (int i = 0; i < KindName.Length; i++) {
                    var k = (Kind)i; var it = new ToolStripMenuItem(KindName[i]) { Checked = d.Kind == k };
                    it.Click += delegate { Settings.Set("kind." + d.Mac, k.ToString()); wake.Set(); };
                    type.DropDownItems.Add(it);
                }
                m.DropDownItems.Add(type);
            }
            if (d.Kind == Kind.Headset || d.Kind == Kind.Speaker) {
                string ak = "auto." + d.Mac; var au = new ToolStripMenuItem("打开后自动连接这台电脑") { Checked = Settings.Get(ak) == "1" };
                au.Click += delegate { Settings.Set(ak, Settings.Get(ak) == "1" ? null : "1"); wake.Set(); };
                m.DropDownItems.Add(au);
            }
            menu.Items.Add(m);
        }
        if (shown.Count == 0) menu.Items.Add(new ToolStripMenuItem("现在没有连接蓝牙设备") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("刷新电量", null, delegate { refresh = true; wake.Set(); });
        var start = new ToolStripMenuItem("开机自动启动") { Checked = AutoStart };
        start.Click += delegate { SetAutoStart(!AutoStart); };
        menu.Items.Add(start);
        menu.Items.Add("退出", null, delegate { Application.Exit(); });
        menu.Items.Add("卸载", null, delegate {
            if (MessageBox.Show("确定要卸载「蓝牙电量」吗？", Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) { Uninstall(); MessageBox.Show("已经卸载，以后不会再自动启动。\n\n最后把「蓝牙电量.exe」这个文件删掉就可以了。", Title); Application.Exit(); }
        });
    }

    static void Show() { try { ui.BeginInvoke((MethodInvoker)Render); } catch { } }

    static void Render() {
        bool light = LightTaskbar(); int sz = SystemInformation.SmallIconSize.Width; bool added = false;
        var keep = new HashSet<string>();
        foreach (var d in shown) {
            if (!d.HasData || Settings.Get("hide." + d.Mac) == "1") continue;
            string tip = d.Name + "\n" + Text(d) + (d.On ? "" : "（休眠中，上次读数）");
            if (d.Split != null) {
                // 先加右耳：新图标排在左边，最终顺序为 左、右
                added |= Put(d.Mac + "R", "R", d.Split.Right, (d.Split.Charging & 2) != 0, light, sz, tip, keep);
                added |= Put(d.Mac + "L", "L", d.Split.Left, (d.Split.Charging & 1) != 0, light, sz, tip, keep);
            } else added |= Put(d.Mac, d.Kind.ToString(), d.Level, false, light, sz, tip, keep);
            Warn(d);
        }
        if (keep.Count == 0) added |= Put("none", "Other", -1, false, light, sz, "蓝牙电量\n没有可显示电量的蓝牙设备", keep);
        foreach (var p in icons) if (!keep.Contains(p.Key) && p.Value.Visible) p.Value.Visible = false;
        if (added) { int n = 0; var tm = new System.Windows.Forms.Timer { Interval = 3000 }; tm.Tick += delegate { Promote(); if (++n >= 5) { tm.Stop(); tm.Dispose(); } }; tm.Start(); } // 系统登记图标有快有慢，多确认几次
    }
    static bool Put(string key, string glyph, int v, bool chg, bool light, int sz, string tip, HashSet<string> keep) {
        keep.Add(key); NotifyIcon ni; bool fresh = false;
        if (!icons.TryGetValue(key, out ni)) { icons[key] = ni = new NotifyIcon { ContextMenuStrip = menu }; fresh = true; }
        string sig = glyph + v + chg + light + sz, was;
        if (!drawn.TryGetValue(key, out was) || was != sig) {
            IntPtr h; using (var bmp = Draw(glyph, v, chg, light, sz)) h = bmp.GetHicon();
            var old = ni.Icon; ni.Icon = (Icon)Icon.FromHandle(h).Clone(); if (old != null) old.Dispose(); DestroyIcon(h); drawn[key] = sig;
        }
        if (tip.Length > 63) tip = tip.Substring(0, 62) + "…";
        if (ni.Text != tip) ni.Text = tip;
        if (!ni.Visible) ni.Visible = true;
        return fresh;
    }
    // 降到 20% 提醒一次，回到 25% 以上才会再次提醒
    static void Warn(Dev d) {
        int v = d.Level; bool chg = false;
        if (d.Split != null) { v = 101; if (d.Split.Left >= 0) v = d.Split.Left; if (d.Split.Right >= 0) v = Math.Min(v, d.Split.Right); chg = (d.Split.Charging & 3) != 0; }
        if (v > 25) warned.Remove(d.Mac);
        if (!d.On || chg || v < 0 || v > 20 || !warned.Add(d.Mac)) return;
        icons[d.Split != null ? d.Mac + "L" : d.Mac].ShowBalloonTip(5000, d.Name + " 快没电了", "还剩 " + v + "%", ToolTipIcon.None);
    }
    // Windows 11：让图标常驻任务栏，而不是收进「^」。用户自己改过的不动。
    static void Promote() {
        try {
            using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", true)) {
                if (root == null) return;
                foreach (var n in root.GetSubKeyNames()) using (var k = root.OpenSubKey(n, true)) {
                    var p = k.GetValue("ExecutablePath") as string;
                    if (p != null && p.EndsWith("\\" + Path.GetFileName(Application.ExecutablePath), StringComparison.OrdinalIgnoreCase) && k.GetValue("IsPromoted") == null) k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                }
            }
        } catch (Exception ex) { Log("设置常驻失败: " + ex.Message); }
    }
    static bool LightTaskbar() {
        try { return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0)) == 1; } catch { return false; }
    }

    // ---------- 图标：上方图案，下方数字；20% 及以下红色，充电绿色 ----------
    static Bitmap Draw(string glyph, int v, bool chg, bool light, int sz) {
        var bmp = new Bitmap(sz, sz); Color fg = light ? Color.Black : Color.White;
        Color c = v < 0 ? Color.Gray : chg ? (light ? Color.Green : Color.LightGreen) : v <= 20 ? (light ? Color.Red : Color.FromArgb(255, 110, 110)) : fg;
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var st = g.Save(); g.PixelOffsetMode = PixelOffsetMode.Half; g.ScaleTransform(sz / 24f, sz / 24f); Picture(g, glyph, c); g.Restore(st);
            Number(g, v < 0 ? "–" : v.ToString(), v < 0 ? new RectangleF(sz * 0.29f, sz * 0.5f, sz * 0.42f, sz * 0.5f) : new RectangleF(0, sz * 0.5f, sz, sz * 0.5f), c, v < 0);
        }
        return bmp;
    }
    static void Round(GraphicsPath p, float x, float y, float w, float h, float r) {
        float d = r * 2; p.StartFigure();
        p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90); p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90); p.CloseFigure();
    }
    static void Dot(GraphicsPath p, float x, float y, float r) { p.StartFigure(); p.AddEllipse(x - r, y - r, r * 2, r * 2); }
    static void Box(GraphicsPath p, float x, float y, float w, float h) { p.StartFigure(); p.AddRectangle(new RectangleF(x, y, w, h)); }
    static void Picture(Graphics g, string k, Color c) {
        using (var br = new SolidBrush(c)) using (var p = new GraphicsPath(FillMode.Alternate)) { // 重叠部分自动镂空
            if (k == "L" || k == "R") {
                if (k == "R") { g.TranslateTransform(24, 0); g.ScaleTransform(-1, 1); }
                g.FillEllipse(br, 7, 0, 7, 7); g.FillRectangle(br, 11, 3, 3, 6); g.FillEllipse(br, 11, 7.5f, 3, 3); return;
            }
            if (k == "Headset") {
                using (var pen = new Pen(c, 2)) g.DrawArc(pen, 5, 1, 14, 14, 180, 180);
                Round(p, 4, 6, 4, 5, 1.5f); Round(p, 16, 6, 4, 5, 1.5f);
            } else if (k == "Mouse") {
                p.AddArc(8, 0, 8, 8, 180, 180); p.AddArc(8, 2.5f, 8, 8, 0, 180); p.CloseFigure(); Box(p, 11, 2, 2, 3);
            } else if (k == "Keyboard") {
                Round(p, 1, 1, 22, 9, 1.8f); foreach (var x in new[] { 3, 7, 11, 15, 19 }) Box(p, x, 3, 2, 2); Box(p, 7, 7, 10, 1);
            } else if (k == "Speaker") {
                Round(p, 7, 0, 10, 11, 1.8f); Dot(p, 12, 2.5f, 1.1f); Dot(p, 12, 7, 2.7f); Dot(p, 12, 7, 1);
            } else if (k == "Gamepad") {
                p.AddLine(7, 0.6f, 17, 0.6f); p.AddBezier(17, 0.6f, 19.6f, 0.6f, 21, 2.6f, 21.6f, 6); p.AddBezier(21.6f, 6, 22, 8.4f, 21.8f, 10.8f, 20, 10.8f);
                p.AddBezier(20, 10.8f, 18.5f, 10.8f, 17.7f, 9.2f, 16.6f, 7.9f); p.AddLine(16.6f, 7.9f, 7.4f, 7.9f); p.AddBezier(7.4f, 7.9f, 6.3f, 9.2f, 5.5f, 10.8f, 4, 10.8f);
                p.AddBezier(4, 10.8f, 2.2f, 10.8f, 2, 8.4f, 2.4f, 6); p.AddBezier(2.4f, 6, 3, 2.6f, 4.4f, 0.6f, 7, 0.6f); p.CloseFigure();
                Box(p, 7, 2, 1, 5); Box(p, 5, 4, 2, 1); Box(p, 8, 4, 2, 1); Dot(p, 15, 5.5f, 1); Dot(p, 17.5f, 3.2f, 1);
            } else { Round(p, 3, 2, 16, 8, 2); Round(p, 5, 4, 12, 4, 0.6f); Box(p, 19, 4, 2, 4); }
            g.FillPath(br, p);
        }
    }
    static void Number(Graphics g, string s, RectangleF r, Color c, bool keep) {
        using (var p = new GraphicsPath()) using (var ff = new FontFamily("Segoe UI")) using (var br = new SolidBrush(c)) using (var m = new Matrix()) {
            p.AddString(s, ff, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
            var b = p.GetBounds(); float sx = r.Width / b.Width, sy = r.Height / b.Height;
            if (keep) sx = sy = Math.Min(sx, sy); else sx = Math.Min(sx, sy * 1.15f);
            m.Translate(r.X + (r.Width - b.Width * sx) / 2, r.Y + (r.Height - b.Height * sy) / 2); m.Scale(sx, sy); m.Translate(-b.X, -b.Y); p.Transform(m); g.FillPath(br, p);
        }
    }

    // ---------- 开发时检查用 ----------
    static void Preview(string path) {
        string[] ks = { "Gamepad", "Speaker", "Keyboard", "Mouse", "Headset", "L", "R", "Other" }; int[] vs = { 80, 45, 92, 65, 15, 71, 72, -1 };
        using (var big = new Bitmap(1100, 560)) using (var g = Graphics.FromImage(big)) {
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; int y = 0;
            foreach (var sz in new[] { 16, 20, 24, 32 }) { // 对应 100%、125%、150%、200% 缩放
                bool light = sz == 32; g.FillRectangle(light ? Brushes.Gainsboro : new SolidBrush(Color.FromArgb(28, 28, 28)), 0, y, 1100, 140);
                for (int i = 0; i < 8; i++) using (var b = Draw(ks[i], vs[i], false, light, sz)) g.DrawImage(b, new Rectangle(20 + i * 135, y + 20, 96, 96), 0, 0, sz, sz, GraphicsUnit.Pixel);
                y += 140;
            }
            big.Save(path);
        }
    }
    static void MakeIco(string path) {
        using (var b = new Bitmap(256, 256)) using (var g = Graphics.FromImage(b)) using (var p = new GraphicsPath()) using (var ms = new MemoryStream()) {
            g.SmoothingMode = SmoothingMode.AntiAlias; Round(p, 8, 8, 240, 240, 52); g.FillPath(new SolidBrush(Color.FromArgb(36, 107, 220)), p);
            g.TranslateTransform(32, 28); g.ScaleTransform(8, 8); Picture(g, "Headset", Color.White); g.ResetTransform();
            Number(g, "80", new RectangleF(56, 128, 144, 84), Color.White, false);
            b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            using (var w = new BinaryWriter(File.Create(path))) { w.Write((short)0); w.Write((short)1); w.Write((short)1); w.Write(0); w.Write((short)1); w.Write((short)32); w.Write((int)ms.Length); w.Write(22); w.Write(ms.ToArray()); }
        }
    }
}
