using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// ADM BWF (axml + chna) reader for v40.8 object playback.
    /// oadec / Dolby Atmos masters export the ADM XML (axml) and channel table (chna) at the END
    /// of a WAV/BW64 file. We scan RIFF chunks, map WAV channels -> audioTrackUID -> channelFormat,
    /// and read every audioBlockFormat position keyframe so the engine can move Steam Audio voices.
    /// </summary>
    public class AdmBlock
    {
        public double rtime;
        public double duration;
        public Vector3 adm;        // raw ADM Cartesian coordinates (X right, Y front, Z up)
        public bool hasJump;
        public double interpLen;
    }

    public class AdmTrack
    {
        public int channel;          // 0-based WAV channel index
        public string uid;
        public string name;
        public string typeDef;
        public bool isObject;
        public bool isLfe;
        public List<AdmBlock> blocks = new List<AdmBlock>();

        const float ScaleXY = 2.4f;
        const float ScaleZ = 1.5f;

        public static Vector3 AdmToUnity(Vector3 a)
        {
            // ADM: X -1 left .. +1 right; Y -1 back .. +1 front; Z 0 listener plane .. +1 up
            return new Vector3(a.x * ScaleXY, RoomBuilder.ListenerHeight + a.z * ScaleZ, a.y * ScaleXY);
        }

        Vector3 BlockUnity(int i) { return AdmToUnity(blocks[i].adm); }

        public Vector3 StaticPosition
        {
            get { return blocks.Count > 0 ? BlockUnity(0) : new Vector3(0f, RoomBuilder.ListenerHeight, 0f); }
        }

        /// <summary>Position at absolute media time t (seconds). Handles jumpPosition interpolation.</summary>
        public Vector3 Evaluate(double t)
        {
            int n = blocks.Count;
            if (n == 0) return new Vector3(0f, RoomBuilder.ListenerHeight, 0f);
            if (n == 1 || t <= blocks[0].rtime) return BlockUnity(0);
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (blocks[mid].rtime <= t + 1e-6) lo = mid; else hi = mid - 1;
            }
            int i = lo;
            if (i >= n - 1) return BlockUnity(n - 1);
            AdmBlock b = blocks[i];
            AdmBlock nx = blocks[i + 1];
            if (b.hasJump)
            {
                double len = b.interpLen > 1e-6 ? b.interpLen : 0.0;
                if (len > 0.0 && t < b.rtime + len)
                {
                    float a = (float)Math.Max(0.0, Math.Min(1.0, (t - b.rtime) / len));
                    Vector3 prev = i > 0 ? BlockUnity(i - 1) : BlockUnity(i);
                    return Vector3.Lerp(prev, BlockUnity(i), a);
                }
                return BlockUnity(i);
            }
            // no jumpPosition: linear glide across the block toward the next block position
            double span = nx.rtime - b.rtime;
            float f = span > 1e-6 ? (float)Math.Max(0.0, Math.Min(1.0, (t - b.rtime) / span)) : 1f;
            return Vector3.Lerp(BlockUnity(i), BlockUnity(i + 1), f);
        }
    }

    public class AdmProgram
    {
        public readonly List<AdmTrack> tracks = new List<AdmTrack>();
        public AdmTrack[] byChannel;
        public int objectCount;
        public int bedCount;
        public int keyframeCount;
        public string name = "";
    }

    public static class AdmBwf
    {
        public static AdmProgram TryLoad(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                string axml, chna;
                if (!ReadChunks(path, out axml, out chna)) return null;
                if (string.IsNullOrEmpty(axml) || string.IsNullOrEmpty(chna)) return null;
                return Parse(axml, chna);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][ADM] parse failed: " + e.Message);
                return null;
            }
        }

        static bool ReadChunks(string path, out string axml, out string chna)
        {
            axml = null; chna = null;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var hdr = new byte[12];
                if (fs.Read(hdr, 0, 12) != 12) return false;
                string magic = Encoding.ASCII.GetString(hdr, 0, 4);
                string wave = Encoding.ASCII.GetString(hdr, 8, 4);
                if ((magic != "RIFF" && magic != "RF64" && magic != "BW64") || wave != "WAVE") return false;
                long dataSize = -1;
                long riffSize = -1;
                var ch = new byte[8];
                while (fs.Position + 8 <= fs.Length)
                {
                    if (fs.Read(ch, 0, 8) != 8) break;
                    string id = Encoding.ASCII.GetString(ch, 0, 4);
                    uint size = BitConverter.ToUInt32(ch, 4);
                    long body = fs.Position;
                    if (id == "ds64")
                    {
                        var d = new byte[Math.Min((long)size, 32L)];
                        fs.Read(d, 0, d.Length);
                        if (d.Length >= 24)
                        {
                            riffSize = BitConverter.ToInt64(d, 0);
                            dataSize = BitConverter.ToInt64(d, 8);
                        }
                    }
                    else if (id == "chna")
                    {
                        if (size > 16 * 1024 * 1024) return false;
                        var b = new byte[size];
                        fs.Read(b, 0, (int)size);
                        chna = Encoding.ASCII.GetString(b);
                    }
                    else if (id == "axml")
                    {
                        if (size > 64 * 1024 * 1024) return false;
                        var b = new byte[size];
                        fs.Read(b, 0, (int)size);
                        axml = Encoding.UTF8.GetString(b);
                    }
                    long skip = size;
                    if (id == "data" && size == 0xFFFFFFFFu && dataSize >= 0) skip = dataSize;
                    if (id == "RIFF" && size == 0xFFFFFFFFu && riffSize >= 0) skip = riffSize;
                    long next = body + skip + (skip & 1L);
                    if (next <= fs.Position) next = body + skip;
                    if (next > fs.Length) break;
                    fs.Seek(next, SeekOrigin.Begin);
                    if (axml != null && chna != null) break;
                }
            }
            return axml != null || chna != null;
        }

        static string ChildText(XmlElement parent, string localName)
        {
            foreach (XmlNode n in parent.ChildNodes)
            {
                var e = n as XmlElement;
                if (e != null && e.LocalName == localName) return e.InnerText;
            }
            return null;
        }

        static List<XmlElement> Children(XmlElement parent, string localName)
        {
            var list = new List<XmlElement>();
            foreach (XmlNode n in parent.ChildNodes)
            {
                var e = n as XmlElement;
                if (e != null && e.LocalName == localName) list.Add(e);
            }
            return list;
        }

        static double ParseTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0.0;
            string[] p = s.Trim().Split(':');
            double sec = 0.0;
            if (p.Length == 3)
                sec = int.Parse(p[0], CultureInfo.InvariantCulture) * 3600.0 +
                      int.Parse(p[1], CultureInfo.InvariantCulture) * 60.0;
            double frac;
            if (!double.TryParse(p[p.Length - 1], NumberStyles.Float, CultureInfo.InvariantCulture, out frac))
                frac = 0.0;
            return sec + frac;
        }

        static double ParseDouble(string s)
        {
            double v;
            if (double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return 0.0;
        }

        /// <summary>Channel table: trackIndex(16) + UID(12) + trackFormat(14) + packFormat(11) + pad(1) = 40 bytes/entry (CHNA v2).</summary>
        static Dictionary<int, string> ParseChna(string chna)
        {
            var map = new Dictionary<int, string>();
            if (chna.Length < 4) return map;
            try
            {
                int nt = chna[0] | (chna[1] << 8);
                if (nt <= 0 || 4 + nt * 40 > chna.Length) return map;
                for (int i = 0; i < nt; i++)
                {
                    int o = 4 + i * 40;
                    int trackIndex = chna[o] | (chna[o + 1] << 8);
                    string uid = chna.Substring(o + 2, 12).TrimEnd('\0', ' ');
                    if (trackIndex > 0 && uid.Length > 0) map[trackIndex] = uid;
                }
            }
            catch { }
            return map;
        }

        static AdmProgram Parse(string axml, string chna)
        {
            var doc = new XmlDocument();
            doc.XmlResolver = null;
            doc.LoadXml(axml);

            var prog = new AdmProgram();
            var xp = doc.SelectSingleNode("//*[local-name()='audioProgramme']");
            if (xp != null) prog.name = ((XmlElement)xp).GetAttribute("audioProgrammeName");

            // ---- channel formats (position keyframes)
            var cfName = new Dictionary<string, string>();
            var cfType = new Dictionary<string, string>();
            var cfBlocks = new Dictionary<string, List<AdmBlock>>();
            foreach (XmlNode n in doc.SelectNodes("//*[local-name()='audioChannelFormat']"))
            {
                var e = (XmlElement)n;
                string id = e.GetAttribute("audioChannelFormatID");
                cfName[id] = e.GetAttribute("audioChannelFormatName");
                cfType[id] = e.GetAttribute("typeDefinition");
                var blocks = new List<AdmBlock>();
                foreach (XmlElement b in Children(e, "audioBlockFormat"))
                {
                    string rt = b.GetAttribute("rtime");
                    string du = b.GetAttribute("duration");
                    var blk = new AdmBlock
                    {
                        rtime = ParseTime(rt),
                        duration = ParseTime(du),
                    };
                    float x = 0f, y = 0f, z = 0f;
                    bool cart = false;
                    float az = 0f, el = 0f, dist = 1f;
                    foreach (XmlElement p in Children(b, "position"))
                    {
                        string c = p.GetAttribute("coordinate");
                        float v = (float)ParseDouble(p.InnerText);
                        if (c == "X") { x = v; cart = true; }
                        else if (c == "Y") { y = v; cart = true; }
                        else if (c == "Z") { z = v; cart = true; }
                        else if (c == "azimuth") az = v;
                        else if (c == "elevation") el = v;
                        else if (c == "distance") dist = v;
                    }
                    if (!cart)
                    {
                        double ar = az * Math.PI / 180.0, er = el * Math.PI / 180.0;
                        x = (float)(Math.Sin(ar) * Math.Cos(er) * dist);
                        y = (float)(Math.Cos(ar) * Math.Cos(er) * dist);
                        z = (float)(Math.Sin(er) * dist);
                    }
                    blk.adm = new Vector3(x, y, z);
                    foreach (XmlElement jp in Children(b, "jumpPosition"))
                    {
                        blk.hasJump = jp.InnerText.Trim() == "1";
                        blk.interpLen = ParseDouble(jp.GetAttribute("interpolationLength"));
                    }
                    blocks.Add(blk);
                }
                blocks.Sort(delegate (AdmBlock a, AdmBlock c) { return a.rtime.CompareTo(c.rtime); });
                cfBlocks[id] = blocks;
            }

            // ---- pack formats
            var packType = new Dictionary<string, string>();
            var packCfs = new Dictionary<string, List<string>>();
            foreach (XmlNode n in doc.SelectNodes("//*[local-name()='audioPackFormat']"))
            {
                var e = (XmlElement)n;
                string id = e.GetAttribute("audioPackFormatID");
                packType[id] = e.GetAttribute("typeDefinition");
                var cfs = new List<string>();
                foreach (XmlElement r in Children(e, "audioChannelFormatIDRef")) cfs.Add(r.InnerText.Trim());
                packCfs[id] = cfs;
            }

            // ---- track/stream formats
            var tfStream = new Dictionary<string, string>();
            foreach (XmlNode n in doc.SelectNodes("//*[local-name()='audioTrackFormat']"))
            {
                var e = (XmlElement)n;
                tfStream[e.GetAttribute("audioTrackFormatID")] = ChildText(e, "audioStreamFormatIDRef");
            }
            var sfChannel = new Dictionary<string, string>();
            foreach (XmlNode n in doc.SelectNodes("//*[local-name()='audioStreamFormat']"))
            {
                var e = (XmlElement)n;
                sfChannel[e.GetAttribute("audioStreamFormatID")] = ChildText(e, "audioChannelFormatIDRef");
            }
            var uidRefs = new Dictionary<string, KeyValuePair<string, string>>();
            foreach (XmlNode n in doc.SelectNodes("//*[local-name()='audioTrackUID']"))
            {
                var e = (XmlElement)n;
                uidRefs[e.GetAttribute("UID")] = new KeyValuePair<string, string>(
                    ChildText(e, "audioTrackFormatIDRef"), ChildText(e, "audioPackFormatIDRef"));
            }

            // ---- objects: uid -> object name / type / pack
            var uidObj = new Dictionary<string, KeyValuePair<string, string>>(); // uid -> (objectName, packId)
            foreach (XmlNode n in doc.SelectNodes("//*[local-name()='audioObject']"))
            {
                var e = (XmlElement)n;
                string objName = e.GetAttribute("audioObjectName");
                string pack = ChildText(e, "audioPackFormatIDRef");
                foreach (XmlElement r in Children(e, "audioTrackUIDRef"))
                    uidObj[r.InnerText.Trim()] = new KeyValuePair<string, string>(objName, pack);
            }

            // ---- map WAV channels through chna
            var chnaMap = ParseChna(chna);
            int maxCh = 0;
            foreach (int k in chnaMap.Keys) if (k > maxCh) maxCh = k;
            if (maxCh <= 0) return null;
            prog.byChannel = new AdmTrack[maxCh];
            for (int c = 0; c < maxCh; c++)
            {
                string uid;
                if (!chnaMap.TryGetValue(c + 1, out uid)) continue;
                var tr = new AdmTrack { channel = c, uid = uid, name = "CH" + (c + 1) };
                KeyValuePair<string, string> refs;
                if (uidRefs.TryGetValue(uid, out refs))
                {
                    string sf, pack = refs.Value;
                    tfStream.TryGetValue(refs.Key ?? "", out sf);
                    string cf = null;
                    if (!string.IsNullOrEmpty(sf)) sfChannel.TryGetValue(sf, out cf);
                    if (string.IsNullOrEmpty(cf) && !string.IsNullOrEmpty(pack))
                    {
                        List<string> cfs;
                        if (packCfs.TryGetValue(pack, out cfs) && cfs.Count > 0) cf = cfs[0];
                    }
                    if (!string.IsNullOrEmpty(cf))
                    {
                        string nm, td;
                        cfName.TryGetValue(cf, out nm);
                        cfType.TryGetValue(cf, out td);
                        List<AdmBlock> bl;
                        if (cfBlocks.TryGetValue(cf, out bl)) tr.blocks = bl;
                        tr.name = string.IsNullOrEmpty(nm) ? ("CH" + (c + 1)) : nm;
                        tr.typeDef = td ?? "";
                    }
                }
                KeyValuePair<string, string> oi;
                if (uidObj.TryGetValue(uid, out oi))
                {
                    if (!string.IsNullOrEmpty(oi.Key)) tr.name = oi.Key + "·" + tr.name;
                    string pt;
                    if (!string.IsNullOrEmpty(oi.Value) && packType.TryGetValue(oi.Value, out pt))
                        tr.typeDef = pt;
                }
                tr.isObject = tr.typeDef == "Objects";
                tr.isLfe = (tr.name ?? "").IndexOf("LFE", StringComparison.OrdinalIgnoreCase) >= 0;
                if (tr.isObject) prog.objectCount++; else prog.bedCount++;
                prog.keyframeCount += tr.blocks.Count;
                prog.tracks.Add(tr);
                prog.byChannel[c] = tr;
            }
            return prog.tracks.Count > 0 ? prog : null;
        }
    }
}
