using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SpatialTheater
{
    /// <summary>
    /// v41.16: minimal DAMF (Dolby Atmos Master Format, YAML + CAF audio) to ADM BWF
    /// converter. harletty writes DAMF; SpatialTheater already knows how to parse ADM
    /// BWF (axml/chna at the end of a WAV), so we project the DAMF bed channels and
    /// object trajectories into a small ADM XML + CHNA table and wrap the CAF PCM in
    /// an RF64/WAVE file. No external tooling is needed for the conversion itself.
    /// </summary>
    public static class DamfAdm
    {
        class Event
        {
            public double t;
            public double x, y, z;
            public double ramp;
        }

        class Channel
        {
            public string name;
            public bool isObject;
            public List<Event> blocks = new List<Event>();
        }

        public static bool Convert(string atmosPath, string outWav, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(atmosPath) || !File.Exists(atmosPath))
                {
                    error = "缺少 .atmos 文件";
                    return false;
                }
                string dir = Path.GetDirectoryName(Path.GetFullPath(atmosPath));
                string metaName, audioName;
                var bedNames = new List<string>();
                var objectIds = new List<int>();
                ParseHeader(atmosPath, out metaName, out audioName, bedNames, objectIds);
                if (string.IsNullOrEmpty(metaName) || string.IsNullOrEmpty(audioName))
                {
                    error = ".atmos 缺少 metadata/audio 字段";
                    return false;
                }
                string metaPath = ResolvePath(dir, metaName);
                string cafPath = ResolvePath(dir, audioName);
                if (!File.Exists(metaPath)) { error = "缺少 " + metaName; return false; }
                if (!File.Exists(cafPath)) { error = "缺少 " + audioName; return false; }

                var objSet = new HashSet<int>();
                for (int i = 0; i < objectIds.Count; i++) objSet.Add(objectIds[i]);

                int sampleRate;
                Dictionary<int, List<Event>> eventsById;
                ParseMetadata(metaPath, objSet, out sampleRate, out eventsById);
                if (sampleRate <= 0) sampleRate = 48000;

                var channels = new List<Channel>();
                for (int i = 0; i < bedNames.Count; i++)
                {
                    var ch = new Channel { name = bedNames[i], isObject = false };
                    double x, y, z;
                    BedPosition(bedNames[i], out x, out y, out z);
                    ch.blocks.Add(new Event { t = 0.0, x = x, y = y, z = z, ramp = 0.0 });
                    channels.Add(ch);
                }
                for (int i = 0; i < objectIds.Count; i++)
                {
                    var ch = new Channel { name = "Object " + (i + 1), isObject = true };
                    List<Event> ev;
                    if (eventsById.TryGetValue(objectIds[i], out ev) && ev.Count > 0)
                    {
                        ev.Sort(delegate (Event a, Event b) { return a.t.CompareTo(b.t); });
                        // coalesce repeated positions at the same timestamp (last wins)
                        var dedup = new List<Event>();
                        for (int k = 0; k < ev.Count; k++)
                        {
                            if (dedup.Count > 0 && Math.Abs(dedup[dedup.Count - 1].t - ev[k].t) < 1e-7)
                                dedup[dedup.Count - 1] = ev[k];
                            else
                                dedup.Add(ev[k]);
                        }
                        ch.blocks = dedup;
                    }
                    if (ch.blocks.Count == 0)
                        ch.blocks.Add(new Event { t = 0.0, x = 0.0, y = 0.0, z = 0.0, ramp = 0.0 });
                    channels.Add(ch);
                }
                if (channels.Count == 0)
                {
                    error = "DAMF 中没有任何声道";
                    return false;
                }

                string axml = BuildAxml(channels, bedNames.Count);
                byte[] chna = BuildChna(channels.Count);
                if (!WriteRf64(cafPath, outWav, channels.Count, sampleRate, axml, chna, out error))
                    return false;
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        static string ResolvePath(string dir, string name)
        {
            name = Unquote((name ?? "").Trim());
            if (Path.IsPathRooted(name)) return name;
            string p = Path.Combine(dir, name);
            if (File.Exists(p)) return p;
            return Path.Combine(dir, Path.GetFileName(name));
        }

        static void ParseHeader(string path, out string metaName, out string audioName,
            List<string> bedNames, List<int> objectIds)
        {
            metaName = null; audioName = null;
            int section = 0; // 1 = bedInstances, 2 = objects
            using (var sr = new StreamReader(path, Encoding.UTF8, true))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string t = line.Trim();
                    if (t.Length == 0 || t.StartsWith("#")) continue;
                    if (t.StartsWith("metadata:")) { metaName = t.Substring(9).Trim(); continue; }
                    if (t.StartsWith("audio:")) { audioName = t.Substring(6).Trim(); continue; }
                    if (t.StartsWith("bedInstances:")) { section = 1; continue; }
                    if (t.StartsWith("objects:"))
                    {
                        string rest = t.Substring(8).Trim();
                        section = rest.StartsWith("[]") ? 0 : 2;
                        continue;
                    }
                    if (section == 1)
                    {
                        if (t.StartsWith("- channel:"))
                        {
                            string nm = Unquote(t.Substring(10).Trim());
                            if (nm.Length > 0) bedNames.Add(nm);
                        }
                        else if (t.StartsWith("channel:"))
                        {
                            string nm = Unquote(t.Substring(8).Trim());
                            if (nm.Length > 0) bedNames.Add(nm);
                        }
                    }
                    else if (section == 2)
                    {
                        if (t.StartsWith("- ID:"))
                        {
                            int id;
                            if (int.TryParse(t.Substring(5).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                            {
                                if (!objectIds.Contains(id)) objectIds.Add(id);
                            }
                        }
                    }
                }
            }
        }

        static void ParseMetadata(string path, HashSet<int> objSet, out int sampleRate,
            out Dictionary<int, List<Event>> eventsById)
        {
            sampleRate = 0;
            var map = new Dictionary<int, List<Event>>();
            eventsById = map;
            int curId = -1;
            bool curObj = false, curHasPos = false, curActive = true;
            double curSamplePos = 0.0, curRamp = 0.0, cx = 0.0, cy = 0.0, cz = 0.0;

            Action flush = delegate
            {
                if (curObj && curHasPos && curActive && objSet.Contains(curId))
                {
                    List<Event> list;
                    if (!map.TryGetValue(curId, out list))
                    {
                        list = new List<Event>();
                        map[curId] = list;
                    }
                    list.Add(new Event { t = curSamplePos, x = cx, y = cy, z = cz, ramp = curRamp });
                }
            };

            using (var sr = new StreamReader(path, Encoding.UTF8, true))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string t = line.Trim();
                    if (t.Length == 0 || t.StartsWith("#")) continue;
                    if (t.StartsWith("sampleRate:"))
                    {
                        int.TryParse(t.Substring(11).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out sampleRate);
                        continue;
                    }
                    if (t.StartsWith("- ID:"))
                    {
                        flush();
                        curId = -1;
                        curObj = false; curHasPos = false; curActive = true;
                        curSamplePos = 0.0; curRamp = 0.0; cx = cy = cz = 0.0;
                        int.TryParse(t.Substring(5).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out curId);
                        curObj = objSet.Contains(curId);
                        continue;
                    }
                    if (curId < 0) continue;
                    if (t.StartsWith("samplePos:"))
                    {
                        double.TryParse(t.Substring(10).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out curSamplePos);
                    }
                    else if (t.StartsWith("rampLength:"))
                    {
                        double.TryParse(t.Substring(11).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out curRamp);
                    }
                    else if (t.StartsWith("active:"))
                    {
                        curActive = !t.Substring(7).Trim().StartsWith("false", StringComparison.OrdinalIgnoreCase);
                    }
                    else if (t.StartsWith("pos:"))
                    {
                        string v = t.Substring(4).Trim();
                        if (v.StartsWith("[") && v.EndsWith("]")) v = v.Substring(1, v.Length - 2);
                        string[] parts = v.Split(',');
                        if (parts.Length >= 3)
                        {
                            double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out cx);
                            double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out cy);
                            double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out cz);
                            curHasPos = true;
                        }
                    }
                }
            }
            flush();

            // samplePos is in samples; convert to seconds only after sampleRate is known
            int rate = sampleRate > 0 ? sampleRate : 48000;
            foreach (var kv in map)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    kv.Value[i].t = kv.Value[i].t / rate;
                    kv.Value[i].ramp = kv.Value[i].ramp / rate;
                }
            }
        }

        static string Unquote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            if (s.Length >= 2 && ((s[0] == '"' && s[s.Length - 1] == '"') || (s[0] == '\'' && s[s.Length - 1] == '\'')))
                return s.Substring(1, s.Length - 2);
            return s;
        }

        static void BedPosition(string name, out double x, out double y, out double z)
        {
            x = 0.0; y = 0.0; z = 0.0;
            string n = (name ?? "").Trim().ToUpperInvariant();
            switch (n)
            {
                case "L": x = -0.5; y = 0.866; z = 0; return;
                case "R": x = 0.5; y = 0.866; z = 0; return;
                case "C": x = 0; y = 1.0; z = 0; return;
                case "LFE": case "LFE2": x = 0; y = 1.0; z = 0; return;
                case "LS": case "LSS": x = -1.0; y = 0; z = 0; return;
                case "RS": case "RSS": x = 1.0; y = 0; z = 0; return;
                case "LRS": x = -0.707; y = -0.707; z = 0; return;
                case "RRS": x = 0.707; y = -0.707; z = 0; return;
                case "LW": x = -0.866; y = 0.5; z = 0; return;
                case "RW": x = 0.866; y = 0.5; z = 0; return;
                case "LFH": case "LTF": case "LTR": x = -0.5; y = 0.5; z = 0.707; return;
                case "RFH": case "RTF": case "RTR": x = 0.5; y = 0.5; z = 0.707; return;
                case "LRH": x = -0.5; y = -0.5; z = 0.707; return;
                case "RRH": x = 0.5; y = -0.5; z = 0.707; return;
                case "LTM": x = -0.707; y = 0; z = 0.707; return;
                case "RTM": x = 0.707; y = 0; z = 0.707; return;
                case "CFH": x = 0; y = 0.5; z = 0.707; return;
                case "CB": x = 0; y = -1.0; z = 0; return;
                case "LB": x = -0.707; y = -0.707; z = 0; return;
                case "RB": x = 0.707; y = -0.707; z = 0; return;
                case "LFE1": x = 0; y = 1.0; z = 0; return;
            }
            // fall back to a mild left/right placement rather than the origin
            if (n.StartsWith("L")) x = -0.707;
            else if (n.StartsWith("R")) x = 0.707;
            y = 0.0; z = 0.0;
        }

        static string Fmt(double v)
        {
            if (Math.Abs(v) < 1e-9) return "0";
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        static string TimeCode(double t)
        {
            if (t < 0) t = 0;
            long total = (long)Math.Round(t * 100000.0);
            long frac = total % 100000;
            long secs = total / 100000;
            long h = secs / 3600; secs %= 3600;
            long m = secs / 60; secs %= 60;
            return string.Format(CultureInfo.InvariantCulture, "{0:D2}:{1:D2}:{2:D2}.{3:D5}", h, m, secs, frac);
        }

        static string XmlEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        static string BuildAxml(List<Channel> channels, int bedCount)
        {
            var sb = new StringBuilder(1024 * 64);
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.Append("<ebuCoreMain xmlns=\"urn:ebu:metadata-schema:ebuCore_2014\"><coreMetadata><format><audioFormatExtended>\n");
            sb.Append("<audioProgramme audioProgrammeID=\"APR_1001\" audioProgrammeName=\"DTS:X\" start=\"00:00:00.00000\">\n");
            sb.Append("</audioProgramme>\n");

            // channel formats + blocks
            for (int i = 0; i < channels.Count; i++)
            {
                Channel ch = channels[i];
                string cfId = "AC_" + (1001 + i);
                string td = ch.isObject ? "Objects" : "DirectSpeakers";
                sb.Append("<audioChannelFormat audioChannelFormatID=\"").Append(cfId)
                  .Append("\" audioChannelFormatName=\"").Append(XmlEsc(ch.name))
                  .Append("\" typeDefinition=\"").Append(td).Append("\" typeLabel=\"0001\">\n");
                for (int k = 0; k < ch.blocks.Count; k++)
                {
                    Event b = ch.blocks[k];
                    double dur = 1.0;
                    if (k + 1 < ch.blocks.Count) dur = Math.Max(0.0, ch.blocks[k + 1].t - b.t);
                    sb.Append("<audioBlockFormat audioBlockFormatID=\"AB_")
                      .Append((1001 + i).ToString(CultureInfo.InvariantCulture)).Append("_")
                      .Append((k + 1).ToString("D6", CultureInfo.InvariantCulture)).Append("\" rtime=\"")
                      .Append(TimeCode(b.t)).Append("\" duration=\"").Append(TimeCode(dur)).Append("\">\n");
                    sb.Append("<position coordinate=\"X\">").Append(Fmt(b.x)).Append("</position>\n");
                    sb.Append("<position coordinate=\"Y\">").Append(Fmt(b.y)).Append("</position>\n");
                    sb.Append("<position coordinate=\"Z\">").Append(Fmt(b.z)).Append("</position>\n");
                    if (ch.isObject)
                    {
                        sb.Append("<jumpPosition interpolationLength=\"").Append(Fmt(Math.Max(0.0, b.ramp))).Append("\">1</jumpPosition>\n");
                    }
                    sb.Append("</audioBlockFormat>\n");
                }
                sb.Append("</audioChannelFormat>\n");
            }

            // pack formats
            if (bedCount > 0)
            {
                sb.Append("<audioPackFormat audioPackFormatID=\"AP_1001\" audioPackFormatName=\"Bed\" typeDefinition=\"DirectSpeakers\" typeLabel=\"0001\">\n");
                for (int i = 0; i < bedCount; i++)
                    sb.Append("<audioChannelFormatIDRef>AC_").Append(1001 + i).Append("</audioChannelFormatIDRef>\n");
                sb.Append("</audioPackFormat>\n");
            }
            for (int j = 0; j < channels.Count - bedCount; j++)
            {
                sb.Append("<audioPackFormat audioPackFormatID=\"AP_").Append(2001 + j)
                  .Append("\" audioPackFormatName=\"").Append(XmlEsc(channels[bedCount + j].name))
                  .Append("\" typeDefinition=\"Objects\" typeLabel=\"0001\">\n");
                sb.Append("<audioChannelFormatIDRef>AC_").Append(1001 + bedCount + j).Append("</audioChannelFormatIDRef>\n");
                sb.Append("</audioPackFormat>\n");
            }

            // stream / track formats
            for (int i = 0; i < channels.Count; i++)
            {
                sb.Append("<audioStreamFormat audioStreamFormatID=\"AS_").Append(3001 + i)
                  .Append("\" audioStreamFormatName=\"PCM\" formatLabel=\"0001\" typeLabel=\"0001\">\n");
                sb.Append("<audioChannelFormatIDRef>AC_").Append(1001 + i).Append("</audioChannelFormatIDRef>\n");
                sb.Append("</audioStreamFormat>\n");
                sb.Append("<audioTrackFormat audioTrackFormatID=\"AT_").Append(4001 + i)
                  .Append("\" audioTrackFormatName=\"").Append(XmlEsc(channels[i].name))
                  .Append("\" formatLabel=\"0001\" typeLabel=\"0001\">\n");
                sb.Append("<audioStreamFormatIDRef>AS_").Append(3001 + i).Append("</audioStreamFormatIDRef>\n");
                sb.Append("</audioTrackFormat>\n");
            }

            // track UIDs
            for (int i = 0; i < channels.Count; i++)
            {
                string uid = UidFor(i);
                string packId;
                if (i < bedCount) packId = "AP_1001";
                else packId = "AP_" + (2001 + i - bedCount).ToString(CultureInfo.InvariantCulture);
                sb.Append("<audioTrackUID UID=\"").Append(uid).Append("\" sampleRate=\"48000\" bitDepth=\"24\">\n");
                sb.Append("<audioTrackFormatIDRef>AT_").Append(4001 + i).Append("</audioTrackFormatIDRef>\n");
                sb.Append("<audioPackFormatIDRef>").Append(packId).Append("</audioPackFormatIDRef>\n");
                sb.Append("</audioTrackUID>\n");
            }

            // objects
            for (int j = 0; j < channels.Count - bedCount; j++)
            {
                int ci = bedCount + j;
                sb.Append("<audioObject audioObjectID=\"AO_").Append(2001 + j)
                  .Append("\" audioObjectName=\"\" start=\"00:00:00.00000\" duration=\"00:00:00.00000\">\n");
                sb.Append("<audioPackFormatIDRef>AP_").Append(2001 + j).Append("</audioPackFormatIDRef>\n");
                sb.Append("<audioTrackUIDRef>").Append(UidFor(ci)).Append("</audioTrackUIDRef>\n");
                sb.Append("</audioObject>\n");
            }

            sb.Append("</audioFormatExtended></format></coreMetadata></ebuCoreMain>\n");
            return sb.ToString();
        }

        static string UidFor(int i)
        {
            return "ATU" + (i + 1).ToString("D9", CultureInfo.InvariantCulture);
        }

        static byte[] BuildChna(int channels)
        {
            byte[] b = new byte[4 + channels * 40];
            b[0] = (byte)(channels & 0xff);
            b[1] = (byte)((channels >> 8) & 0xff);
            for (int i = 0; i < channels; i++)
            {
                int o = 4 + i * 40;
                int track = i + 1;
                b[o] = (byte)(track & 0xff);
                b[o + 1] = (byte)((track >> 8) & 0xff);
                WriteAscii(b, o + 2, UidFor(i), 12);
                WriteAscii(b, o + 14, "AT_" + (4001 + i).ToString(CultureInfo.InvariantCulture), 14);
                string packId = "AP_1001";
                // pack id is informational for the parser; the axml refs carry the real links
                WriteAscii(b, o + 28, packId, 11);
                b[o + 39] = 0;
            }
            return b;
        }

        static void WriteAscii(byte[] b, int off, string s, int len)
        {
            byte[] src = Encoding.ASCII.GetBytes(s ?? "");
            for (int i = 0; i < len; i++)
                b[off + i] = i < src.Length ? src[i] : (byte)0;
        }

        static ulong ReadBE64(byte[] b, int o)
        {
            return ((ulong)b[o] << 56) | ((ulong)b[o + 1] << 48) | ((ulong)b[o + 2] << 40) | ((ulong)b[o + 3] << 32) |
                   ((ulong)b[o + 4] << 24) | ((ulong)b[o + 5] << 16) | ((ulong)b[o + 6] << 8) | (ulong)b[o + 7];
        }

        static bool FindCafAudio(string path, out long audioOffset, out long audioBytes, out string error)
        {
            audioOffset = 0; audioBytes = 0; error = null;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hdr = new byte[8];
                if (fs.Read(hdr, 0, 8) != 8 || Encoding.ASCII.GetString(hdr, 0, 4) != "caff")
                {
                    error = ".atmos.audio 不是 CAF 格式";
                    return false;
                }
                byte[] ch = new byte[12];
                while (fs.Position + 12 <= fs.Length)
                {
                    long pos = fs.Position;
                    if (fs.Read(ch, 0, 12) != 12) break;
                    string id = Encoding.ASCII.GetString(ch, 0, 4);
                    ulong sz = ReadBE64(ch, 4);
                    long payload = pos + 12;
                    if (id == "data")
                    {
                        if (sz < 4 || sz > (ulong)long.MaxValue) { error = "CAF data 块大小异常"; return false; }
                        audioOffset = payload + 4; // skip edit count
                        audioBytes = (long)sz - 4;
                        long avail = fs.Length - audioOffset;
                        if (audioBytes > avail) audioBytes = avail;
                        if (audioBytes <= 0) { error = "CAF 音频为空"; return false; }
                        return true;
                    }
                    long next = payload + (long)sz;
                    if (next <= pos || next > fs.Length) break;
                    fs.Seek(next, SeekOrigin.Begin);
                }
            }
            error = "CAF 中未找到 data 块";
            return false;
        }

        static void WriteU16(Stream s, int v)
        {
            s.WriteByte((byte)(v & 0xff));
            s.WriteByte((byte)((v >> 8) & 0xff));
        }

        static void WriteU32(Stream s, uint v)
        {
            s.WriteByte((byte)(v & 0xff));
            s.WriteByte((byte)((v >> 8) & 0xff));
            s.WriteByte((byte)((v >> 16) & 0xff));
            s.WriteByte((byte)((v >> 24) & 0xff));
        }

        static void WriteU64(Stream s, ulong v)
        {
            WriteU32(s, (uint)(v & 0xffffffffUL));
            WriteU32(s, (uint)(v >> 32));
        }

        static void WriteChunk(Stream s, string id, byte[] data)
        {
            byte[] idb = Encoding.ASCII.GetBytes(id);
            s.Write(idb, 0, 4);
            WriteU32(s, (uint)data.Length);
            s.Write(data, 0, data.Length);
            if ((data.Length & 1) != 0) s.WriteByte(0);
        }

        static bool WriteRf64(string cafPath, string outWav, int channels, int sampleRate,
            string axml, byte[] chna, out string error)
        {
            error = null;
            long audioOffset, audioBytes;
            if (!FindCafAudio(cafPath, out audioOffset, out audioBytes, out error)) return false;
            int frameBytes = channels * 3;
            if (frameBytes <= 0) { error = "声道数无效"; return false; }

            try
            {
                using (var src = new FileStream(cafPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                using (var dst = new FileStream(outWav, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20))
                {
                    src.Seek(audioOffset, SeekOrigin.Begin);
                    dst.Write(Encoding.ASCII.GetBytes("RF64"), 0, 4);
                    WriteU32(dst, 0xFFFFFFFFu);
                    dst.Write(Encoding.ASCII.GetBytes("WAVE"), 0, 4);

                    // ds64
                    dst.Write(Encoding.ASCII.GetBytes("ds64"), 0, 4);
                    WriteU32(dst, 28);
                    long riffSizePos = dst.Position;
                    WriteU64(dst, 0); // patched at the end
                    WriteU64(dst, (ulong)audioBytes);
                    WriteU64(dst, (ulong)(audioBytes / frameBytes));
                    WriteU32(dst, 0);

                    // fmt
                    dst.Write(Encoding.ASCII.GetBytes("fmt "), 0, 4);
                    WriteU32(dst, 16);
                    WriteU16(dst, 1);
                    WriteU16(dst, channels);
                    WriteU32(dst, (uint)sampleRate);
                    WriteU32(dst, (uint)(sampleRate * frameBytes));
                    WriteU16(dst, frameBytes);
                    WriteU16(dst, 24);

                    // data
                    dst.Write(Encoding.ASCII.GetBytes("data"), 0, 4);
                    WriteU32(dst, 0xFFFFFFFFu);

                    byte[] buf = new byte[frameBytes * 2048];
                    long remain = audioBytes;
                    while (remain > 0)
                    {
                        int want = (int)Math.Min((long)buf.Length, remain);
                        want -= want % 3;
                        if (want <= 0) break;
                        int got = 0;
                        while (got < want)
                        {
                            int r = src.Read(buf, got, want - got);
                            if (r <= 0) break;
                            got += r;
                        }
                        if (got <= 0) break;
                        // CAF is big-endian 24-bit (s24be); WAV PCM is little-endian 24-bit.
                        for (int i = 0; i + 2 < got; i += 3)
                        {
                            byte a = buf[i];
                            buf[i] = buf[i + 2];
                            buf[i + 2] = a;
                        }
                        dst.Write(buf, 0, got);
                        remain -= got;
                    }
                    if ((audioBytes & 1) != 0) dst.WriteByte(0);

                    byte[] ax = Encoding.UTF8.GetBytes(axml);
                    WriteChunk(dst, "axml", ax);
                    WriteChunk(dst, "chna", chna);

                    long end = dst.Position;
                    dst.Seek(riffSizePos, SeekOrigin.Begin);
                    WriteU64(dst, (ulong)(end - 8));
                }
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }
    }
}
