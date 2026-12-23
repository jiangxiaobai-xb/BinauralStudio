using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v40.2: user-remappable keyboard shortcuts. Stored next to settings.json as
    /// keybindings.cfg (plain "action=KeyCode" lines), so it survives app restarts
    /// independently from SettingsData versioning.
    /// </summary>
    public static class KeyBindings
    {
        public class ActionDef
        {
            public string id;
            public string label;
            public KeyCode def;
            public ActionDef(string id, string label, KeyCode def) { this.id = id; this.label = label; this.def = def; }
        }

        public static readonly ActionDef[] Actions =
        {
            new ActionDef("play",      "播放 / 暂停",        KeyCode.Space),
            new ActionDef("restart",   "重播（非摆位）",      KeyCode.R),
            new ActionDef("next",      "下一曲",             KeyCode.PageDown),
            new ActionDef("prev",      "上一曲",             KeyCode.PageUp),
            new ActionDef("stop",      "停止",               KeyCode.Period),
            new ActionDef("seekBack",  "快退 5 秒",          KeyCode.LeftArrow),
            new ActionDef("seekFwd",   "快进 5 秒",          KeyCode.RightArrow),
            new ActionDef("prevCh",    "上一个声道",          KeyCode.LeftBracket),
            new ActionDef("nextCh",    "下一个声道",          KeyCode.RightBracket),
            new ActionDef("chDown",    "声道音量 -1dB",       KeyCode.Minus),
            new ActionDef("chUp",      "声道音量 +1dB",       KeyCode.Equals),
            new ActionDef("bass",      "低音管理开关",        KeyCode.B),
            new ActionDef("eqDown",    "EQ -1dB",           KeyCode.Q),
            new ActionDef("eqUp",      "EQ +1dB",           KeyCode.E),
            new ActionDef("rangeDown", "距离感 -",            KeyCode.Z),
            new ActionDef("rangeUp",   "距离感 +",            KeyCode.X),
            new ActionDef("panel",     "呼出 / 收起面板",      KeyCode.Tab),
            new ActionDef("spkVis",    "音箱显示开关",        KeyCode.C),
            new ActionDef("place",     "摆位模式",            KeyCode.P),
            new ActionDef("gizmo",     "摆位三轴 / 旋转手柄",  KeyCode.R),
            new ActionDef("lyrics",    "歌词开关",            KeyCode.L),
            new ActionDef("masterMute","主静音",             KeyCode.M),
            new ActionDef("hide",      "隐藏面板",            KeyCode.H),
            new ActionDef("browser",   "打开文件",            KeyCode.O),
            new ActionDef("vrMode",    "桌面 / VR 切换",      KeyCode.V),
            new ActionDef("mute1",     "静音声道 1",          KeyCode.Alpha1),
            new ActionDef("mute2",     "静音声道 2",          KeyCode.Alpha2),
            new ActionDef("mute3",     "静音声道 3",          KeyCode.Alpha3),
            new ActionDef("mute4",     "静音声道 4",          KeyCode.Alpha4),
            new ActionDef("mute5",     "静音声道 5",          KeyCode.Alpha5),
            new ActionDef("mute6",     "静音声道 6",          KeyCode.Alpha6),
            new ActionDef("mute7",     "静音声道 7",          KeyCode.Alpha7),
            new ActionDef("mute8",     "静音声道 8",          KeyCode.Alpha8),
        };

        static readonly Dictionary<string, KeyCode> map = new Dictionary<string, KeyCode>();
        static readonly Dictionary<string, ActionDef> defs = new Dictionary<string, ActionDef>();
        static bool loaded;

        public static string FilePath
        {
            get
            {
                string dir = Path.GetDirectoryName(SettingsStore.FilePath);
                return Path.Combine(dir, "keybindings.cfg");
            }
        }

        static void EnsureInit()
        {
            if (loaded) return;
            loaded = true;
            defs.Clear();
            map.Clear();
            for (int i = 0; i < Actions.Length; i++)
            {
                defs[Actions[i].id] = Actions[i];
                map[Actions[i].id] = Actions[i].def;
            }
            Load();
        }

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string ln in File.ReadAllLines(FilePath))
                {
                    string s = ln.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;
                    string id = s.Substring(0, eq).Trim();
                    string val = s.Substring(eq + 1).Trim();
                    if (!defs.ContainsKey(id)) continue;
                    try
                    {
                        KeyCode kc = (KeyCode)Enum.Parse(typeof(KeyCode), val, true);
                        map[id] = kc;
                    }
                    catch { }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Keys] load failed: " + e.Message);
            }
        }

        public static void Save()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("# SpatialTheater key bindings (action=KeyCode)");
                for (int i = 0; i < Actions.Length; i++)
                    sb.AppendLine(Actions[i].id + "=" + map[Actions[i].id]);
                File.WriteAllText(FilePath, sb.ToString());
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Keys] save failed: " + e.Message);
            }
        }

        public static KeyCode Get(string id)
        {
            EnsureInit();
            KeyCode kc;
            if (map.TryGetValue(id, out kc)) return kc;
            ActionDef d;
            if (defs.TryGetValue(id, out d)) return d.def;
            return KeyCode.None;
        }

        public static bool Down(string id)
        {
            KeyCode kc = Get(id);
            return kc != KeyCode.None && Input.GetKeyDown(kc);
        }

        public static bool Held(string id)
        {
            KeyCode kc = Get(id);
            return kc != KeyCode.None && Input.GetKey(kc);
        }

        /// <summary>Bind action to key; if another action already uses that key, swap their keys.</summary>
        public static void Set(string id, KeyCode kc)
        {
            EnsureInit();
            if (!defs.ContainsKey(id) || kc == KeyCode.None) return;
            string other = null;
            foreach (var kv in map)
                if (kv.Key != id && kv.Value == kc) { other = kv.Key; break; }
            KeyCode old = map[id];
            map[id] = kc;
            if (other != null) map[other] = old;
            Save();
            Debug.Log("[ST][Keys] bind " + id + "=" + kc + (other != null ? " (swapped with " + other + "=" + old + ")" : ""));
        }

        public static void ResetDefaults()
        {
            EnsureInit();
            for (int i = 0; i < Actions.Length; i++) map[Actions[i].id] = Actions[i].def;
            Save();
            Debug.Log("[ST][Keys] reset to defaults");
        }

        public static string NameOf(string id)
        {
            EnsureInit();
            return KeyName(Get(id));
        }

        public static string KeyName(KeyCode kc)
        {
            switch (kc)
            {
                case KeyCode.Alpha0: return "0";
                case KeyCode.Alpha1: return "1";
                case KeyCode.Alpha2: return "2";
                case KeyCode.Alpha3: return "3";
                case KeyCode.Alpha4: return "4";
                case KeyCode.Alpha5: return "5";
                case KeyCode.Alpha6: return "6";
                case KeyCode.Alpha7: return "7";
                case KeyCode.Alpha8: return "8";
                case KeyCode.Alpha9: return "9";
                case KeyCode.LeftArrow: return "←";
                case KeyCode.RightArrow: return "→";
                case KeyCode.UpArrow: return "↑";
                case KeyCode.DownArrow: return "↓";
                case KeyCode.Space: return "空格";
                case KeyCode.Period: return ".";
                case KeyCode.Comma: return ",";
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
                case KeyCode.PageUp: return "PgUp";
                case KeyCode.PageDown: return "PgDn";
                case KeyCode.Escape: return "ESC";
                case KeyCode.Return: return "回车";
                case KeyCode.Tab: return "Tab";
                case KeyCode.Backspace: return "退格";
                case KeyCode.LeftShift: return "左Shift";
                case KeyCode.RightShift: return "右Shift";
                case KeyCode.LeftControl: return "左Ctrl";
                case KeyCode.RightControl: return "右Ctrl";
                case KeyCode.LeftAlt: return "左Alt";
                case KeyCode.RightAlt: return "右Alt";
                default: return kc.ToString();
            }
        }
    }
}
