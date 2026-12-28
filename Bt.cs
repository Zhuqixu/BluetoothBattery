// 蓝牙音频连接，以及 vivo 耳机左右耳电量
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Net;
using System.Net.Sockets;
using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator {
    [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection c);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d);
}
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection {
    [PreserveSig] int GetCount(out int c);
    [PreserveSig] int Item(int i, out IMMDevice d);
}
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice {
    [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}
[ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDeviceTopology {
    [PreserveSig] int GetConnectorCount(out uint c);
    [PreserveSig] int GetConnector(uint i, out IConnector c);
}
[ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IConnector {
    [PreserveSig] int GetConnectorType(out int t);
    [PreserveSig] int GetDataFlow(out int f);
    [PreserveSig] int ConnectTo(IConnector c);
    [PreserveSig] int Disconnect();
    [PreserveSig] int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool b);
    [PreserveSig] int GetConnectedTo(out IConnector c);
    [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
}
[StructLayout(LayoutKind.Sequential)] struct KSPROPERTY { public Guid Set; public uint Id; public uint Flags; }
[ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IKsControl {
    [PreserveSig] int KsProperty(ref KSPROPERTY p, uint len, IntPtr data, uint dataLen, out uint ret);
}

class Endpoint { public string KsId; public int State; public IMMDevice Ks; }

static class Bt {

    static readonly Guid BtAudio = new Guid("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");

    public static List<Endpoint> List() {
        var res = new List<Endpoint>();
        var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        IMMDeviceCollection col;
        if (en.EnumAudioEndpoints(2, 15, out col) != 0) return res;
        int n; col.GetCount(out n);
        for (int i = 0; i < n; i++) {
            try {
                IMMDevice d; if (col.Item(i, out d) != 0) continue;
                int st; d.GetState(out st);
                object o; Guid iid = typeof(IDeviceTopology).GUID;
                if (d.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) continue;
                IConnector c; if (((IDeviceTopology)o).GetConnector(0, out c) != 0) continue;
                string id; if (c.GetDeviceIdConnectedTo(out id) != 0 || id == null) continue;
                if (id.IndexOf("bth", StringComparison.OrdinalIgnoreCase) < 0) continue;
                IMMDevice ks; if (en.GetDevice(id, out ks) != 0) continue;
                res.Add(new Endpoint { KsId = id, State = st, Ks = ks });
            } catch { }
        }
        return res;
    }
    public static bool IsTarget(Endpoint e, string mac) { return e.KsId.IndexOf(mac, StringComparison.OrdinalIgnoreCase) >= 0; }

    public static bool AnyConnected(List<Endpoint> l) { return l.Exists(e => e.State == 1); }

    // id 0 = 连接, 1 = 断开
    public static string Send(List<Endpoint> l, string mac, uint id) {
        var sb = new StringBuilder();
        foreach (var e in l) {
            if (!IsTarget(e, mac)) continue;
            object o; Guid iid = typeof(IKsControl).GUID;
            int hr = e.Ks.Activate(ref iid, 23, IntPtr.Zero, out o);
            if (hr == 0) {
                var p = new KSPROPERTY { Set = BtAudio, Id = id, Flags = 1 };
                uint r; hr = ((IKsControl)o).KsProperty(ref p, (uint)Marshal.SizeOf(typeof(KSPROPERTY)), IntPtr.Zero, 0, out r);
            }
            sb.AppendFormat("0x{0:X8} ", hr);
        }
        return sb.ToString();
    }
}

class BthEndPoint : EndPoint {
    readonly ulong addr; readonly Guid svc;
    public BthEndPoint(ulong a, Guid s) { addr = a; svc = s; }
    public override AddressFamily AddressFamily { get { return (AddressFamily)32; } }
    public override SocketAddress Serialize() {
        var sa = new SocketAddress((AddressFamily)32, 30);
        byte[] a = BitConverter.GetBytes(addr), g = svc.ToByteArray();
        for (int i = 0; i < 8; i++) sa[2 + i] = a[i];
        for (int i = 0; i < 16; i++) sa[10 + i] = g[i];
        return sa; // 端口为 0：由系统按服务 UUID 查找
    }
    public override EndPoint Create(SocketAddress s) { return this; }
}

class Battery {
    public int Left = -1, Right = -1, Case = -1, Charging;
    static readonly Guid Service = new Guid("00000837-d102-11e1-9b23-00025b00a5a5");

    // 协议资料来自 Zhaoyi-ya/TWS-Pods-PC：FF 版本 标志 长度 厂商(2) 命令(2) 数据
    public static Battery Read(string mac) {
        using (var s = new Socket((AddressFamily)32, SocketType.Stream, (ProtocolType)3)) {
            var ar = s.BeginConnect(new BthEndPoint(Convert.ToUInt64(mac, 16), Service), null, null);
            if (!ar.AsyncWaitHandle.WaitOne(10000)) throw new Exception("连接数据通道超时");
            s.EndConnect(ar);
            s.SendTimeout = 3000; s.ReceiveTimeout = 1500;
            s.Send(new byte[] { 0xFF, 4, 0, 0, 0x00, 0x0A, 0x03, 0x00 });
            Pump(s, 0x8300, 2000);
            for (int i = 0; i < 2; i++) {
                s.Send(new byte[] { 0xFF, 4, 0, 0, 0x00, 0x1B, 0x02, 0x07 });
                byte[] p = Pump(s, 0x8207, 3000);
                if (p == null || p.Length < 5) continue;
                return new Battery { Left = V(p[1]), Right = V(p[2]), Case = V(p[3]), Charging = p[4] };
            }
            throw new Exception("耳机没有回复电量");
        }
    }
    static int V(byte b) { return b <= 100 ? b : -1; }

    static byte[] Pump(Socket s, int want, int ms) {
        var buf = new List<byte>(); var tmp = new byte[512]; int end = Environment.TickCount + ms;
        while (Environment.TickCount - end < 0) {
            int n;
            try { n = s.Receive(tmp); } catch (SocketException e) { if (e.SocketErrorCode == SocketError.TimedOut) continue; throw; }
            if (n == 0) break;
            for (int i = 0; i < n; i++) buf.Add(tmp[i]);
            while (true) {
                int st = buf.IndexOf(0xFF);
                if (st < 0) { buf.Clear(); break; }
                if (st > 0) buf.RemoveRange(0, st);
                if (buf.Count < 8) break;
                bool wide = (buf[2] & 2) != 0; int h = wide ? 5 : 4;
                int len = wide ? buf[3] << 8 | buf[4] : buf[3];
                int total = h + 4 + len + ((buf[2] & 1) != 0 ? 1 : 0);
                if (buf.Count < total) break;
                int cmd = buf[h + 2] << 8 | buf[h + 3];
                byte[] p = buf.GetRange(h + 4, len).ToArray();
                buf.RemoveRange(0, total);
                if (cmd == want) return p;
            }
        }
        return null;
    }
}
