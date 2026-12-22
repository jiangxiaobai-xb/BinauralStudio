using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpatialTheater
{
    /// <summary>Enumerates SMB network computers and shares (\\server, \\server\share) via mpr.dll.</summary>
    public static class NetShares
    {
        [StructLayout(LayoutKind.Sequential)]
        struct NETRESOURCE
        {
            public int dwScope;
            public int dwType;
            public int dwDisplayType;
            public int dwUsage;
            public IntPtr lpLocalName;
            public IntPtr lpRemoteName;
            public IntPtr lpComment;
            public IntPtr lpProvider;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetOpenEnum(int dwScope, int dwType, int dwUsage, ref NETRESOURCE lpNetResource, out IntPtr lphEnum);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetOpenEnum(int dwScope, int dwType, int dwUsage, IntPtr lpNetResource, out IntPtr lphEnum);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetEnumResource(IntPtr hEnum, ref uint lpcCount, IntPtr lpBuffer, ref uint lpBufferSize);
        [DllImport("mpr.dll")]
        static extern int WNetCloseEnum(IntPtr hEnum);

        const int RESOURCE_GLOBALNET = 2;
        const int RESOURCE_CONTEXT = 0;
        const int RESOURCETYPE_DISK = 1;
        const int ERROR_MORE_DATA = 234;
        const int NO_ERROR = 0;

        public struct Entry
        {
            public string name;
            public int displayType; // 1 domain, 2 server, 3 share, ...
        }

        static List<Entry> Enum(IntPtr hEnum)
        {
            var list = new List<Entry>();
            int structSize = Marshal.SizeOf(typeof(NETRESOURCE));
            uint bufSize = 32768;
            IntPtr buf = Marshal.AllocHGlobal((int)bufSize);
            try
            {
                while (true)
                {
                    uint count = 0xFFFFFFFF;
                    uint size = bufSize;
                    int rc = WNetEnumResource(hEnum, ref count, buf, ref size);
                    if (rc == NO_ERROR || rc == ERROR_MORE_DATA)
                    {
                        for (uint i = 0; i < count; i++)
                        {
                            IntPtr p = new IntPtr(buf.ToInt64() + i * structSize);
                            NETRESOURCE nr = (NETRESOURCE)Marshal.PtrToStructure(p, typeof(NETRESOURCE));
                            if (nr.lpRemoteName != IntPtr.Zero)
                            {
                                string name = Marshal.PtrToStringUni(nr.lpRemoteName);
                                if (string.IsNullOrEmpty(name)) continue;
                                bool dup = false;
                                for (int k = 0; k < list.Count; k++) if (list[k].name == name) { dup = true; break; }
                                if (!dup) list.Add(new Entry { name = name, displayType = nr.dwDisplayType });
                            }
                        }
                        if (rc == NO_ERROR) continue; // more entries may follow
                        // ERROR_MORE_DATA: retry with the size the API reported
                        if (size > bufSize)
                        {
                            bufSize = size + 4096;
                            buf = Marshal.ReAllocHGlobal(buf, (IntPtr)bufSize);
                        }
                        continue;
                    }
                    break; // includes ERROR_NO_MORE_ITEMS (259)
                }
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning("[ST][Net] enum failed: " + ex.Message);
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
            return list;
        }

        /// <summary>List network computers visible in the network neighborhood (\\HOST).</summary>
        public static List<string> Servers()
        {
            var res = new List<string>();
            try
            {
                IntPtr h;
                int rc = WNetOpenEnum(RESOURCE_CONTEXT, RESOURCETYPE_DISK, 0, IntPtr.Zero, out h);
                if (rc != NO_ERROR)
                {
                    // fall back to remembered (mapped) connections
                    rc = WNetOpenEnum(RESOURCE_GLOBALNET, RESOURCETYPE_DISK, 0, IntPtr.Zero, out h);
                }
                if (rc != NO_ERROR) return res;
                try
                {
                    var all = Enum(h);
                    var raw = new List<string>();
                    foreach (var n in all)
                    {
                        // keep only real \\host entries (skip containers like "Microsoft Windows Network")
                        string s = n.name;
                        if (!s.StartsWith("\\\\")) continue;
                        int slash = s.IndexOf('\\', 2);
                        if (slash > 0) s = s.Substring(0, slash);
                        if (!res.Contains(s)) res.Add(s);
                    }
                }
                finally { WNetCloseEnum(h); }
            }
            catch (Exception ex) { UnityEngine.Debug.LogWarning("[ST][Net] servers failed: " + ex.Message); }
            if (res.Count == 0)
            {
                // Workgroup browse is often disabled / SMB1-less: fall back to a quick port-445
                // sweep of the local /24 so NAS and PCs still show up as \\<ip>.
                try
                {
                    foreach (var s in ScanSmbHosts()) if (!res.Contains(s)) res.Add(s);
                }
                catch (Exception ex) { UnityEngine.Debug.LogWarning("[ST][Net] smb scan failed: " + ex.Message); }
            }
            res.Sort(StringComparer.OrdinalIgnoreCase);
            return res;
        }

        static List<string> ScanSmbHosts()
        {
            var hosts = new List<string>();
            var prefixes = new List<string>();
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        byte[] b = ua.Address.GetAddressBytes();
                        string pre = b[0] + "." + b[1] + "." + b[2] + ".";
                        if (!prefixes.Contains(pre)) prefixes.Add(pre);
                    }
                }
            }
            catch { }
            foreach (var pre in prefixes)
            {
                var list = new List<string>();
                object gate = new object();
                var threads = new List<System.Threading.Thread>();
                for (int i = 1; i < 255; i += 16)
                {
                    int start = i, end = Math.Min(255, i + 16);
                    var t = new System.Threading.Thread(delegate ()
                    {
                        for (int h = start; h < end; h++)
                        {
                            string ip = pre + h;
                            try
                            {
                                using (var c = new System.Net.Sockets.TcpClient())
                                {
                                    var ar = c.BeginConnect(ip, 445, null, null);
                                    if (ar.AsyncWaitHandle.WaitOne(220) && c.Connected)
                                        lock (gate) list.Add(ip);
                                }
                            }
                            catch { }
                        }
                    });
                    t.IsBackground = true;
                    t.Start();
                    threads.Add(t);
                }
                foreach (var t in threads) t.Join(4000);
                list.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var ip in list) hosts.Add("\\\\" + ip);
            }
            return hosts;
        }

        /// <summary>List disk shares on a server (e.g. "\\\\192.168.31.251").</summary>
        public static List<string> Shares(string server)
        {
            var res = new List<string>();
            IntPtr remote = IntPtr.Zero;
            try
            {
                NETRESOURCE nr = new NETRESOURCE();
                nr.dwType = RESOURCETYPE_DISK;
                remote = Marshal.StringToHGlobalUni(server);
                nr.lpRemoteName = remote;
                IntPtr h;
                int rc = WNetOpenEnum(RESOURCE_GLOBALNET, RESOURCETYPE_DISK, 0, ref nr, out h);
                if (rc != NO_ERROR) return res;
                try
                {
                    foreach (var n in Enum(h)) if (!res.Contains(n.name)) res.Add(n.name);
                }
                finally { WNetCloseEnum(h); }
            }
            catch (Exception ex) { UnityEngine.Debug.LogWarning("[ST][Net] shares failed: " + ex.Message); }
            finally { if (remote != IntPtr.Zero) Marshal.FreeHGlobal(remote); }
            res.Sort(StringComparer.OrdinalIgnoreCase);
            return res;
        }
    }
}
