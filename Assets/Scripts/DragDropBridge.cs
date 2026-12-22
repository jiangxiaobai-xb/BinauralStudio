using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>Windows WM_DROPFILES bridge: dropping a file/m3u on the window opens it.</summary>
    public class DragDropBridge : MonoBehaviour
    {
        public TheaterBootstrap controller;
        delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll", EntryPoint = "CallWindowProcW")] static extern IntPtr CallWindowProc(IntPtr prev, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern void DragAcceptFiles(IntPtr hWnd, bool accept);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder lpszFile, uint cch);
        [DllImport("shell32.dll")] static extern void DragFinish(IntPtr hDrop);
        IntPtr hwnd, oldProc;
        WndProcDelegate del;

        void Start()
        {
            try
            {
                hwnd = FindWindow("UnityWndClass", null);
                if (hwnd == IntPtr.Zero) return;
                DragAcceptFiles(hwnd, true);
                del = new WndProcDelegate(Proc);
                oldProc = SetWindowLongPtr(hwnd, -4, Marshal.GetFunctionPointerForDelegate(del));
                Debug.Log("[ST][Drop] WM_DROPFILES bridge installed");
            }
            catch (Exception e) { Debug.LogWarning("[ST][Drop] install failed: " + e.Message); }
        }

        void OnDestroy()
        {
            try { if (hwnd != IntPtr.Zero) { DragAcceptFiles(hwnd, false); if (oldProc != IntPtr.Zero) SetWindowLongPtr(hwnd, -4, oldProc); } } catch { }
        }

        IntPtr Proc(IntPtr wnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == 0x0233)
            {
                try
                {
                    uint n = DragQueryFile(wParam, 0xFFFFFFFF, null, 0);
                    for (uint i = 0; i < n; i++)
                    {
                        uint len = DragQueryFile(wParam, i, null, 0);
                        var sb = new StringBuilder((int)len + 2);
                        DragQueryFile(wParam, i, sb, (uint)sb.Capacity);
                        string p = sb.ToString();
                        if (Directory.Exists(p))
                        {
                            string[] files = Directory.GetFiles(p);
                            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                            p = null;
                            foreach (string f in files)
                            {
                                string e = Path.GetExtension(f).ToLowerInvariant();
                                if ((e == ".m3u" || e == ".m3u8") || Array.IndexOf(new[] { ".wav", ".flac", ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".ac3", ".dts", ".mka", ".mp4", ".mkv", ".mov", ".webm", ".ts", ".m2ts", ".m4v" }, e) >= 0) { p = f; break; }
                            }
                        }
                        if (!string.IsNullOrEmpty(p) && controller != null) controller.LoadFile(p);
                        break;
                    }
                    DragFinish(wParam);
                    return IntPtr.Zero;
                }
                catch (Exception e) { Debug.LogWarning("[ST][Drop] " + e.Message); }
            }
            return CallWindowProc(oldProc, wnd, msg, wParam, lParam);
        }
    }
}
