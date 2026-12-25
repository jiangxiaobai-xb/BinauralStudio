using System.Collections.Generic;
using UnityEngine;

namespace SpatialTheater
{
    public class ChannelInfo
    {
        public int index;
        public string name;
        public Vector3 position;   // meters in room (listener origin at (0,1.6,0))
        public bool isLfe;
    }

    /// <summary>
    /// ffprobe channel_layout string -> standard channel names (FFmpeg native order)
    /// -> room speaker coordinates (see SPEC.md).
    /// </summary>
    public static class ChannelLayout
    {
        static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            { "mono",       new[] { "FC" } },
            { "stereo",     new[] { "FL", "FR" } },
            { "2.1",        new[] { "FL", "FR", "LFE" } },
            { "3.0",        new[] { "FL", "FR", "FC" } },
            { "3.0(back)",  new[] { "FL", "FR", "BC" } },
            { "3.1",        new[] { "FL", "FR", "FC", "LFE" } },
            { "4.0",        new[] { "FL", "FR", "FC", "BC" } },
            { "quad",       new[] { "FL", "FR", "BL", "BR" } },
            { "quad(side)", new[] { "FL", "FR", "SL", "SR" } },
            { "4.1",        new[] { "FL", "FR", "FC", "LFE", "BC" } },
            { "5.0",        new[] { "FL", "FR", "FC", "BL", "BR" } },
            { "5.0(side)",  new[] { "FL", "FR", "FC", "SL", "SR" } },
            { "5.1",        new[] { "FL", "FR", "FC", "LFE", "BL", "BR" } },
            { "5.1(side)",  new[] { "FL", "FR", "FC", "LFE", "SL", "SR" } },
            { "6.0",        new[] { "FL", "FR", "FC", "BC", "SL", "SR" } },
            { "6.0(front)", new[] { "FL", "FR", "FLC", "FRC", "SL", "SR" } },
            { "hexagonal",  new[] { "FL", "FR", "FC", "BC", "SL", "SR" } },
            { "6.1",        new[] { "FL", "FR", "FC", "LFE", "BC", "SL", "SR" } },
            { "6.1(back)",  new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "BC" } },
            { "6.1(front)", new[] { "FL", "FR", "LFE", "FLC", "FRC", "SL", "SR" } },
            { "7.0",        new[] { "FL", "FR", "FC", "BL", "BR", "SL", "SR" } },
            { "7.0(front)", new[] { "FL", "FR", "FC", "FLC", "FRC", "SL", "SR" } },
            { "7.1",        new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR" } },
            { "7.1(wide)",  new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "FLC", "FRC" } },
            { "7.1(wide-side)", new[] { "FL", "FR", "FC", "LFE", "FLC", "FRC", "SL", "SR" } },
            { "5.1.2",      new[] { "FL", "FR", "FC", "LFE", "SL", "SR", "TFL", "TFR" } },
            { "5.1.2(back)",new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "TFL", "TFR" } },
            { "5.1.4",      new[] { "FL", "FR", "FC", "LFE", "SL", "SR", "TFL", "TFR", "TBL", "TBR" } },
            { "7.1.2",      new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR", "TFL", "TFR" } },
            { "7.1.4",      new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR", "TFL", "TFR", "TBL", "TBR" } },
            { "9.1.4",      new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "FLC", "FRC", "SL", "SR", "TFL", "TFR", "TBL", "TBR" } },
            { "9.1.6",      new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "FLC", "FRC", "SL", "SR", "TFL", "TFR", "TBL", "TBR", "TSL", "TSR" } },
        };

        static readonly Dictionary<string, Vector3> Positions = new Dictionary<string, Vector3>
        {
            { "FL",  new Vector3(-1.8f, 1.0f,  2.6f) },
            { "FR",  new Vector3( 1.8f, 1.0f,  2.6f) },
            { "FC",  new Vector3( 0.0f, 1.0f,  2.9f) },
            { "LFE", new Vector3( 0.0f, 0.4f,  2.6f) },
            { "BL",  new Vector3(-1.6f, 1.2f, -1.2f) },
            { "BR",  new Vector3( 1.6f, 1.2f, -1.2f) },
            { "BC",  new Vector3( 0.0f, 1.2f, -2.2f) },
            { "SL",  new Vector3(-2.6f, 1.2f,  0.0f) },
            { "SR",  new Vector3( 2.6f, 1.2f,  0.0f) },
            { "FLC", new Vector3(-2.4f, 1.0f,  1.6f) },
            { "FRC", new Vector3( 2.4f, 1.0f,  1.6f) },
            { "TFL", new Vector3(-1.5f, 2.8f,  1.5f) },
            { "TFR", new Vector3( 1.5f, 2.8f,  1.5f) },
            { "TRL", new Vector3(-1.5f, 2.8f, -1.5f) },
            { "TRR", new Vector3( 1.5f, 2.8f, -1.5f) },
            { "TBL", new Vector3(-1.5f, 2.8f, -1.5f) },
            { "TBR", new Vector3( 1.5f, 2.8f, -1.5f) },
            { "TFC", new Vector3( 0.0f, 2.8f,  1.5f) },
            { "TBC", new Vector3( 0.0f, 2.8f, -2.2f) },
            { "TSL", new Vector3(-2.8f, 2.8f,  0.0f) },
            { "TSR", new Vector3( 2.8f, 2.8f,  0.0f) },
        };

        static readonly string[] GenericOrder =
        {
            "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR",
            "TFL", "TFR", "TBL", "TBR", "FLC", "FRC", "BC"
        };

        public static string NormalizeRaw(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            return raw.Trim().ToLowerInvariant().Replace(" ", "");
        }

        /// <summary>ffprobe gives a layout name; fall back on channel count when empty/unknown.</summary>
        public static string Normalize(string rawLayout, int channels)
        {
            string raw = NormalizeRaw(rawLayout);
            if (raw.Length > 0 && Table.ContainsKey(raw)) return raw;
            if (raw.Length == 0 || raw == "unknown")
            {
                switch (channels)
                {
                    case 1: return "mono";
                    case 2: return "stereo";
                    case 6: return "5.1";
                    case 8: return "7.1";
                }
            }
            return "";
        }

        public static bool IsKnown(string layout)
        {
            return !string.IsNullOrEmpty(layout) && Table.ContainsKey(layout);
        }

        public static string[] NamesFor(string layout)
        {
            string[] names;
            if (Table.TryGetValue(layout ?? "", out names)) return names;
            return null;
        }

        public static Vector3 PositionOf(string name)
        {
            Vector3 p;
            if (Positions.TryGetValue(name ?? "", out p)) return p;
            // Generic fallback: spread unknown channels on a horizontal ring.
            return new Vector3(0f, 1.2f, -1.6f);
        }

        public static List<ChannelInfo> BuildChannelsFromNames(string[] names)
        {
            var list = new List<ChannelInfo>();
            if (names == null) return list;
            for (int i = 0; i < names.Length; i++)
            {
                string name = string.IsNullOrEmpty(names[i]) ? ("CH" + (i + 1)) : names[i];
                var ci = new ChannelInfo
                {
                    index = i,
                    name = name,
                    isLfe = name == "LFE",
                };
                ci.position = ci.isLfe ? new Vector3(0f, 0.4f, 2.6f) : PositionOf(name);
                list.Add(ci);
            }
            return list;
        }

        public static List<ChannelInfo> BuildChannels(string layout, int channels)
        {
            var list = new List<ChannelInfo>();
            string[] names = NamesFor(layout);
            for (int i = 0; i < channels; i++)
            {
                string name;
                if (names != null && i < names.Length) name = names[i];
                else name = i < GenericOrder.Length ? GenericOrder[i] : ("CH" + (i + 1));

                var ci = new ChannelInfo
                {
                    index = i,
                    name = name,
                    isLfe = name == "LFE",
                };
                ci.position = ci.isLfe ? new Vector3(0f, 0.4f, 2.6f) : PositionOf(name);
                list.Add(ci);
            }
            return list;
        }
    }
}
