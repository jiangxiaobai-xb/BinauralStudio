using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v42.31 (experimental, phase B of the god-view acoustic visualisation):
    /// SOUND FIELD MAP — a coloured horizontal slice through the room showing the relative
    /// sound pressure level computed geometrically from all speakers:
    ///   direct  : 1/r² with optional speaker directivity + occlusion (screen / virtual blocker)
    ///   reflect : 1st and 2nd order image sources, attenuated by the room material reflectivity
    /// Modes: 0 total SPL, 1 direct only, 2 reflected only, 3 reflection ratio (reflected / total).
    /// The grid is computed on a worker task (pure float math, no audio changes);
    /// only texture upload happens on the main thread. Visible only in god view while enabled.
    /// </summary>
    public class GodFieldMap : MonoBehaviour
    {
        public AudioEngine engine;
        public DesktopRig rig;
        public static GodFieldMap Instance;
        public string StatsLine = "";
        public string RangeLine = "";

        const float XMin = -4.5f, XMax = 4.5f;
        const float ZMin = RoomBuilder.BackZ, ZMax = RoomBuilder.FrontZ;
        const float BlockerHX = 0.8f, BlockerHY = 1.0f, BlockerHZ = 0.125f;

        Transform root;
        MeshRenderer mapRenderer;
        Mesh mapMesh;
        Texture2D tex;
        Color32[] pix;
        Material mapMat;

        GameObject blocker;
        public Transform Blocker { get { return blocker != null ? blocker.transform : null; } }

        float[] pDirect, pRefl1, pRefl2, dbVal;
        bool[] blocked;
        int curRes = 0;
        int curMode = -1;
        float curH = -999f;
        bool dirty = true;
        float nextAuto = 0f;
        float lastLog = -10f;

        // async compute state
        class Job
        {
            public int res, mode;
            public float h;
            public float rangeDb;
            public int dCount; public float[] dpx, dpy, dpz, dfx, dfy, dfz, dw; public bool[] ddir; public float[] dirW, dirP;
            public int i1Count, i2Count; public float[] i1x, i1y, i1z, i1a, i2x, i2y, i2z, i2a;
            public float[] fnx, fny, fnz, fd, frefl; // 6 faces
            public bool scrOn; public float scrZ, scrHW, scrY0, scrY1;
            public bool blkOn; public float bcx, bcy, bcz, bhx, bhy, bhz;
            public float lx, ly, lz;
            public float[] pD, pR1, pR2, db; public bool[] blk;
            public float ld, lr1, lr2; public bool lblk;
            public int ic1, ic2; // resolved image counts
            public double ms;
        }
        Job pendingJob;
        Task<Job> pendingTask;
        Job lastApplied;
        float reqStartMs;
        float lastMs;

        struct Src
        {
            public Vector3 pos, fwd;
            public float w;
            public bool useDir;
            public float dirW, dirP;
        }
        readonly List<Src> srcs = new List<Src>(16);
        readonly Vector3[] facesN = new Vector3[6];
        readonly float[] facesD = new float[6];
        readonly float[] facesR = new float[6];

        void Build()
        {
            if (root != null) return;
            Instance = this;
            root = new GameObject("GodFieldMapRoot").transform;
            root.SetParent(transform, false);

            Shader sh = Resources.Load<Shader>("FieldMap");
            if (sh == null) sh = Shader.Find("SpatialTheater/FieldMap");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            mapMat = new Material(sh);
            mapMat.renderQueue = 3010;

            var go = new GameObject("FieldMap");
            go.transform.SetParent(root, false);
            mapRenderer = go.AddComponent<MeshRenderer>();
            mapRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mapRenderer.receiveShadows = false;
            mapRenderer.sharedMaterial = mapMat;
            mapMesh = new Mesh();
            mapMesh.name = "FieldMapMesh";
            mapMesh.vertices = new[]
            {
                new Vector3(XMin, 0f, ZMin), new Vector3(XMax, 0f, ZMin),
                new Vector3(XMax, 0f, ZMax), new Vector3(XMin, 0f, ZMax)
            };
            mapMesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(1f, 1f), new Vector2(0f, 1f)
            };
            mapMesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mapMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mapMesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mapMesh;

            // virtual blocker (draggable in god view)
            blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
            blocker.name = "FieldBlocker";
            blocker.transform.SetParent(root, false);
            blocker.transform.localScale = new Vector3(BlockerHX * 2f, BlockerHY * 2f, BlockerHZ * 2f);
            var bc = blocker.GetComponent<Collider>();
            if (bc != null) bc.isTrigger = false;
            blocker.AddComponent<FieldBlockerHandle>();
            var br = blocker.GetComponent<Renderer>();
            var bm = new Material(Shader.Find("Standard"));
            bm.color = new Color(0.15f, 0.85f, 1.0f, 0.45f);
            bm.SetFloat("_Mode", 3f);
            bm.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            bm.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            bm.SetInt("_ZWrite", 0);
            bm.DisableKeyword("_ALPHATEST_ON");
            bm.EnableKeyword("_ALPHABLEND_ON");
            bm.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            bm.renderQueue = 2990;
            br.sharedMaterial = bm;

            facesN[0] = Vector3.right;   facesD[0] = -RoomBuilder.Width * 0.5f;
            facesN[1] = Vector3.left;    facesD[1] = -RoomBuilder.Width * 0.5f;
            facesN[2] = Vector3.back;    facesD[2] = -RoomBuilder.FrontZ;
            facesN[3] = Vector3.forward; facesD[3] = RoomBuilder.BackZ;
            facesN[4] = Vector3.up;      facesD[4] = 0f;
            facesN[5] = Vector3.down;    facesD[5] = -RoomBuilder.Height;

            root.gameObject.SetActive(false);
        }

        public void SaveBlockerSettings()
        {
            if (blocker == null) return;
            Vector3 p = blocker.transform.position;
            SettingsData st = SettingsStore.Current;
            st.godFieldBlockerX = p.x; st.godFieldBlockerZ = p.z; st.godFieldBlockerY = 1f;
            SettingsStore.MarkDirty();
        }

        void RefreshFaces()
        {
            SettingsData sd = SettingsStore.Current;
            float wall = RoomBuilder.Reflectivity(sd.roomWallMat);
            float floor = RoomBuilder.Reflectivity(sd.roomFloorMat);
            float ceil = RoomBuilder.Reflectivity(sd.roomCeilingMat);
            facesR[0] = wall; facesR[1] = wall; facesR[2] = wall; facesR[3] = wall;
            facesR[4] = floor; facesR[5] = ceil;
        }

        void CollectSources()
        {
            srcs.Clear();
            SettingsData sd = SettingsStore.Current;
            bool dirOn = sd.sourceDirectivity && !sd.abCompare;
            float dirW = Mathf.Clamp01(sd.directivityWeight);
            float dirP = Mathf.Clamp(sd.directivityPower, 0f, 4f);
            bool playing = engine.state == AudioEngine.State.Playing;
            for (int i = 0; i < engine.voices.Count; i++)
            {
                AudioEngine.Voice v = engine.voices[i];
                if (v == null || v.go == null || v.info == null || v.info.isLfe) continue;
                if (v.muted) continue;
                float gain = Mathf.Pow(10f, v.db / 20f);
                // v42.50: no floor — a silent channel must not paint a hotspot near its speaker.
                // Only channels that are actually sounding contribute (RMS gate at -70 dBFS).
                float act = 0f;
                if (playing && v.src != null && v.src.isPlaying)
                {
                    float rms = engine.ChannelRms(i);
                    act = rms > 0.000316f ? Mathf.Clamp01(rms * 10f) : 0f;
                }
                Src s;
                s.pos = v.go.transform.position;
                s.fwd = v.go.transform.forward;
                s.w = gain * act;
                s.useDir = dirOn;
                s.dirW = dirW; s.dirP = dirP;
                srcs.Add(s);
            }
        }

        static void Mirror(float px, float py, float pz, float nx, float ny, float nz, float d,
            out float ox, out float oy, out float oz)
        {
            float t = 2f * (nx * px + ny * py + nz * pz - d);
            ox = px - t * nx; oy = py - t * ny; oz = pz - t * nz;
        }

        void LaunchJob()
        {
            SettingsData sd = SettingsStore.Current;
            var j = new Job();
            j.res = Mathf.Clamp(sd.godFieldRes, 24, 72);
            j.mode = Mathf.Clamp(sd.godFieldMode, 0, 3);
            j.h = Mathf.Clamp(sd.godFieldHeight, 0f, RoomBuilder.Height - 0.05f);
            j.rangeDb = Mathf.Clamp(sd.godFieldRange, 6f, 90f);
            j.dCount = srcs.Count;
            int n = j.dCount;
            j.dpx = new float[n]; j.dpy = new float[n]; j.dpz = new float[n];
            j.dfx = new float[n]; j.dfy = new float[n]; j.dfz = new float[n];
            j.dw = new float[n]; j.ddir = new bool[n]; j.dirW = new float[n]; j.dirP = new float[n];
            for (int i = 0; i < n; i++)
            {
                Src s = srcs[i];
                j.dpx[i] = s.pos.x; j.dpy[i] = s.pos.y; j.dpz[i] = s.pos.z;
                j.dfx[i] = s.fwd.x; j.dfy[i] = s.fwd.y; j.dfz[i] = s.fwd.z;
                j.dw[i] = s.w; j.ddir[i] = s.useDir; j.dirW[i] = s.dirW; j.dirP[i] = s.dirP;
            }
            // precompute image sources on the main side (cheap: ~400 points)
            var i1 = new List<float>(n * 6); // xyz triplet + amp -> 4 per item
            var i2 = new List<float>(n * 30 * 4 + 16);
            for (int si = 0; si < n; si++)
            {
                float spx = j.dpx[si], spy = j.dpy[si], spz = j.dpz[si], w = j.dw[si];
                for (int a = 0; a < 6; a++)
                {
                    float im1x, im1y, im1z;
                    Mirror(spx, spy, spz, facesN[a].x, facesN[a].y, facesN[a].z, facesD[a], out im1x, out im1y, out im1z);
                    float rfa = facesR[a];
                    float amp = w * rfa * rfa;
                    if (amp > 1e-7f) { i1.Add(im1x); i1.Add(im1y); i1.Add(im1z); i1.Add(amp); }
                    for (int b = 0; b < 6; b++)
                    {
                        if (b == a) continue;
                        float rfb = facesR[b];
                        float amp2 = w * rfa * rfa * rfb * rfb;
                        if (amp2 <= 1e-7f) continue;
                        float im2x, im2y, im2z;
                        Mirror(im1x, im1y, im1z, facesN[b].x, facesN[b].y, facesN[b].z, facesD[b], out im2x, out im2y, out im2z);
                        i2.Add(im2x); i2.Add(im2y); i2.Add(im2z); i2.Add(amp2);
                    }
                }
            }
            j.i1Count = i1.Count / 4; j.i2Count = i2.Count / 4;
            j.i1x = new float[j.i1Count]; j.i1y = new float[j.i1Count]; j.i1z = new float[j.i1Count]; j.i1a = new float[j.i1Count];
            for (int i = 0; i < j.i1Count; i++) { j.i1x[i] = i1[i * 4]; j.i1y[i] = i1[i * 4 + 1]; j.i1z[i] = i1[i * 4 + 2]; j.i1a[i] = i1[i * 4 + 3]; }
            j.i2x = new float[j.i2Count]; j.i2y = new float[j.i2Count]; j.i2z = new float[j.i2Count]; j.i2a = new float[j.i2Count];
            for (int i = 0; i < j.i2Count; i++) { j.i2x[i] = i2[i * 4]; j.i2y[i] = i2[i * 4 + 1]; j.i2z[i] = i2[i * 4 + 2]; j.i2a[i] = i2[i * 4 + 3]; }

            j.fnx = new float[6]; j.fny = new float[6]; j.fnz = new float[6];
            for (int i = 0; i < 6; i++) { j.fnx[i] = facesN[i].x; j.fny[i] = facesN[i].y; j.fnz[i] = facesN[i].z; }
            j.fd = (float[])facesD.Clone(); j.frefl = (float[])facesR.Clone();

            j.scrOn = sd.godFieldScreen;
            j.scrZ = RoomBuilder.ScreenZ;
            j.scrHW = RoomBuilder.ScreenWidth * 0.5f;
            j.scrY0 = RoomBuilder.ScreenCenterY - RoomBuilder.ScreenHeight * 0.5f;
            j.scrY1 = RoomBuilder.ScreenCenterY + RoomBuilder.ScreenHeight * 0.5f;

            j.blkOn = sd.godFieldBlocker && blocker != null;
            if (j.blkOn)
            {
                Vector3 bp = blocker.transform.position;
                j.bcx = bp.x; j.bcy = bp.y; j.bcz = bp.z;
                j.bhx = BlockerHX; j.bhy = BlockerHY; j.bhz = BlockerHZ;
            }
            Vector3 lp = rig != null && rig.cam != null ? rig.cam.transform.position
                : new Vector3(0f, RoomBuilder.ListenerHeight, 0f);
            j.lx = lp.x; j.ly = lp.y; j.lz = lp.z;

            int nn = j.res * j.res;
            j.pD = new float[nn]; j.pR1 = new float[nn]; j.pR2 = new float[nn];
            j.db = new float[nn]; j.blk = new bool[nn];

            reqStartMs = Time.realtimeSinceStartup * 1000f;
            pendingJob = j;
            pendingTask = Task.Run(() => ComputeJob(j));
        }

        // ---- pure float math worker (no Unity API calls) ----
        static bool SegBlockedJob(Job j, float ax, float ay, float az, float bx, float by, float bz)
        {
            if (j.scrOn)
            {
                float dz = bz - az;
                if (dz > 1e-5f || dz < -1e-5f)
                {
                    float t = (j.scrZ - az) / dz;
                    if (t > 0f && t < 1f)
                    {
                        float qx = ax + (bx - ax) * t;
                        float qy = ay + (by - ay) * t;
                        if (qx >= -j.scrHW && qx <= j.scrHW && qy >= j.scrY0 && qy <= j.scrY1) return true;
                    }
                }
            }
            if (j.blkOn)
            {
                const float INF = 1e30f;
                float tmin = 0f, tmax = 1f;
                float dx = bx - ax, dy = by - ay, dz = bz - az;
                // x slab
                if (dx > -1e-6f && dx < 1e-6f) { if (ax < j.bcx - j.bhx || ax > j.bcx + j.bhx) return false; }
                else
                {
                    float t1 = (j.bcx - j.bhx - ax) / dx, t2 = (j.bcx + j.bhx - ax) / dx;
                    if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                    if (t1 > tmin) tmin = t1; if (t2 < tmax) tmax = t2;
                    if (tmin > tmax) return false;
                }
                if (dy > -1e-6f && dy < 1e-6f) { if (ay < j.bcy - j.bhy || ay > j.bcy + j.bhy) return false; }
                else
                {
                    float t1 = (j.bcy - j.bhy - ay) / dy, t2 = (j.bcy + j.bhy - ay) / dy;
                    if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                    if (t1 > tmin) tmin = t1; if (t2 < tmax) tmax = t2;
                    if (tmin > tmax) return false;
                }
                if (dz > -1e-6f && dz < 1e-6f) { if (az < j.bcz - j.bhz || az > j.bcz + j.bhz) return false; }
                else
                {
                    float t1 = (j.bcz - j.bhz - az) / dz, t2 = (j.bcz + j.bhz - az) / dz;
                    if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                    if (t1 > tmin) tmin = t1; if (t2 < tmax) tmax = t2;
                    if (tmin > tmax) return false;
                }
                return tmax >= tmin;
            }
            return false;
        }

        static void CalcPointJob(Job j, float px, float py, float pz, out float dir, out float r1, out float r2, out bool isBlk)
        {
            dir = 0f; r1 = 0f; r2 = 0f; isBlk = false;
            for (int i = 0; i < j.dCount; i++)
            {
                float sx = j.dpx[i], sy = j.dpy[i], sz = j.dpz[i];
                float dx = px - sx, dy = py - sy, dz = pz - sz;
                float r2sq = dx * dx + dy * dy + dz * dz;
                if (SegBlockedJob(j, sx, sy, sz, px, py, pz)) { isBlk = true; continue; }
                float f = 1f;
                if (j.ddir[i])
                {
                    float rr = (float)System.Math.Sqrt(r2sq);
                    float inv = rr > 1e-4f ? 1f / rr : 0f;
                    float cos = (j.dfx[i] * dx + j.dfy[i] * dy + j.dfz[i] * dz) * inv;
                    float c01 = 0.5f + 0.5f * cos;
                    if (c01 < 0f) c01 = 0f; else if (c01 > 1f) c01 = 1f;
                    float ff = (float)System.Math.Pow(c01, j.dirP[i]);
                    float wgt = j.dirW[i];
                    f = 1f + wgt * (ff - 1f);
                }
                float d2 = r2sq < 0.09f ? 0.09f : r2sq;
                dir += j.dw[i] * f / d2;
            }
            for (int i = 0; i < j.i1Count; i++)
            {
                float dx = px - j.i1x[i], dy = py - j.i1y[i], dz = pz - j.i1z[i];
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < 0.25f) d2 = 0.25f;
                r1 += j.i1a[i] / d2;
            }
            for (int i = 0; i < j.i2Count; i++)
            {
                float dx = px - j.i2x[i], dy = py - j.i2y[i], dz = pz - j.i2z[i];
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < 0.25f) d2 = 0.25f;
                r2 += j.i2a[i] / d2;
            }
        }

        static Job ComputeJob(Job j)
        {
            var sw = Stopwatch.StartNew();
            int res = j.res, mode = j.mode;
            float h = j.h;
            float dxz = (XMax - XMin) / res;
            float dzz = (ZMax - ZMin) / res;
            for (int iz = 0; iz < res; iz++)
            {
                float z = ZMin + (iz + 0.5f) * dzz;
                for (int ix = 0; ix < res; ix++)
                {
                    float x = XMin + (ix + 0.5f) * dxz;
                    float d, r1, r2; bool blk;
                    CalcPointJob(j, x, h, z, out d, out r1, out r2, out blk);
                    int k = iz * res + ix;
                    j.pD[k] = d; j.pR1[k] = r1; j.pR2[k] = r2; j.blk[k] = blk;
                    float v;
                    if (mode == 0) v = d + r1 + r2;
                    else if (mode == 1) v = d;
                    else if (mode == 2) v = r1 + r2;
                    else v = 0f;
                    j.db[k] = 10f * (float)System.Math.Log10(v + 1e-12f);
                }
            }
            CalcPointJob(j, j.lx, j.ly, j.lz, out j.ld, out j.lr1, out j.lr2, out j.lblk);
            sw.Stop();
            j.ms = sw.Elapsed.TotalMilliseconds;
            return j;
        }

        static Color Palette(float t)
        {
            t = Mathf.Clamp01(t);
            if (t < 0.25f) return Color.Lerp(new Color(0.02f, 0.06f, 0.30f), new Color(0.05f, 0.32f, 0.85f), t / 0.25f);
            if (t < 0.5f) return Color.Lerp(new Color(0.05f, 0.32f, 0.85f), new Color(0.10f, 0.82f, 0.78f), (t - 0.25f) / 0.25f);
            if (t < 0.72f) return Color.Lerp(new Color(0.10f, 0.82f, 0.78f), new Color(0.98f, 0.86f, 0.22f), (t - 0.5f) / 0.22f);
            if (t < 0.9f) return Color.Lerp(new Color(0.98f, 0.86f, 0.22f), new Color(1.0f, 0.38f, 0.12f), (t - 0.72f) / 0.18f);
            return Color.Lerp(new Color(1.0f, 0.38f, 0.12f), new Color(1.0f, 0.96f, 0.85f), (t - 0.9f) / 0.1f);
        }

        void ApplyJob(Job j)
        {
            int res = j.res, mode = j.mode, n = res * res;
            if (res != curRes)
            {
                curRes = res;
                pDirect = new float[n]; pRefl1 = new float[n]; pRefl2 = new float[n];
                dbVal = new float[n]; blocked = new bool[n]; pix = new Color32[n];
                if (tex != null) Destroy(tex);
                tex = new Texture2D(res, res, TextureFormat.RGBA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                if (mapMat != null) mapMat.mainTexture = tex;
            }
            System.Array.Copy(j.pD, pDirect, n);
            System.Array.Copy(j.pR1, pRefl1, n);
            System.Array.Copy(j.pR2, pRefl2, n);
            System.Array.Copy(j.db, dbVal, n);
            System.Array.Copy(j.blk, blocked, n);

            float lo = 0f, hi = 1f;
            if (mode != 3)
            {
                float[] sorted = (float[])dbVal.Clone();
                System.Array.Sort(sorted);
                hi = sorted[Mathf.Clamp(n * 98 / 100, 0, n - 1)];
                // v42.43: lo is purely hi - rangeDb (was clamped by the field's minimum, which made the
                // 强度范围 slider dead whenever the field spanned less than the slider value, e.g. 3 dB).
                lo = hi - j.rangeDb;
                RangeLine = string.Format("{0:0} ~ {1:0} dB", lo, hi);
            }
            else RangeLine = "0 ~ 100 %";

            for (int iz = 0; iz < res; iz++)
            {
                for (int ix = 0; ix < res; ix++)
                {
                    int k = iz * res + ix;
                    float d = pDirect[k], r1 = pRefl1[k], r2 = pRefl2[k];
                    float t, alpha;
                    if (mode == 3)
                    {
                        float tot = d + r1 + r2;
                        t = tot > 1e-12f ? (r1 + r2) / tot : 0f;
                        alpha = 0.12f + 0.82f * t;
                    }
                    else
                    {
                        t = Mathf.Clamp01((dbVal[k] - lo) / (hi - lo));
                        alpha = 0.12f + 0.82f * t;
                    }
                    Color c = Palette(t);
                    if (blocked[k] && (mode == 0 || mode == 1))
                    {
                        if (((ix + iz) & 1) == 0) { c.r *= 0.25f; c.g *= 0.25f; c.b *= 0.25f; alpha *= 0.6f; }
                        c.b = Mathf.Min(1f, c.b + 0.15f);
                    }
                    pix[k] = new Color32((byte)(c.r * 255f), (byte)(c.g * 255f), (byte)(c.b * 255f), (byte)(Mathf.Clamp01(alpha) * 255f));
                }
            }
            tex.SetPixels32(pix);
            tex.Apply(false, false);

            // slice height on the quad mesh
            Vector3[] verts = mapMesh.vertices;
            for (int i = 0; i < verts.Length; i++) verts[i].y = j.h;
            mapMesh.vertices = verts;
            mapMesh.RecalculateBounds();

            float ltot = j.ld + j.lr1 + j.lr2 + 1e-12f;
            lastMs = (float)j.ms;
            StatsLine = string.Format("听者处：直达 {0}% · 1阶 {1}% · 2阶 {2}% · 遮挡={3} · {4}×{4} · {5:F1}ms",
                Mathf.RoundToInt(j.ld / ltot * 100f), Mathf.RoundToInt(j.lr1 / ltot * 100f), Mathf.RoundToInt(j.lr2 / ltot * 100f),
                j.lblk ? "是" : "否", res, j.ms);
            curMode = mode;
            curH = j.h;
            lastApplied = j;
            float now = Time.unscaledTime;
            if (now - lastLog > 10f)
            {
                lastLog = now;
                UnityEngine.Debug.Log("[ST][Field] " + StatsLine + " mode=" + mode + " sources=" + j.dCount
                    + " imgs=" + (j.i1Count + j.i2Count) + " apply=" + (Time.realtimeSinceStartup * 1000f - reqStartMs).ToString("F0") + "ms");
            }
        }

        public void Tick(bool godActive)
        {
            Build();
            SettingsData sd = SettingsStore.Current;
            bool show = godActive && sd.godField;
            if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            if (!show) return;
            if (engine == null) engine = FindObjectOfType<AudioEngine>();
            if (rig == null) rig = FindObjectOfType<DesktopRig>();
            if (engine == null || engine.voices.Count == 0) return;

            if (blocker != null)
            {
                bool bOn = sd.godFieldBlocker;
                if (blocker.activeSelf != bOn) blocker.SetActive(bOn);
                if (bOn && !FieldBlockerHandle.draggingAny)
                {
                    Vector3 p = blocker.transform.position;
                    float sy = sd.godFieldBlockerY + BlockerHY;
                    if (Mathf.Abs(p.x - sd.godFieldBlockerX) > 0.001f || Mathf.Abs(p.z - sd.godFieldBlockerZ) > 0.001f || Mathf.Abs(p.y - sy) > 0.001f)
                        blocker.transform.position = new Vector3(sd.godFieldBlockerX, sy, sd.godFieldBlockerZ);
                }
            }

            // collect finished job first
            if (pendingTask != null && pendingTask.IsCompleted)
            {
                Job done = null;
                try { done = pendingTask.Result; } catch (System.Exception e) { UnityEngine.Debug.LogWarning("[ST][Field] job failed: " + e.Message); }
                pendingTask = null; pendingJob = null;
                if (done != null)
                {
                    bool stale = done.mode != Mathf.Clamp(sd.godFieldMode, 0, 3)
                        || done.res != Mathf.Clamp(sd.godFieldRes, 24, 72)
                        || Mathf.Abs(done.rangeDb - Mathf.Clamp(sd.godFieldRange, 6f, 90f)) > 0.01f
                        || Mathf.Abs(done.h - Mathf.Clamp(sd.godFieldHeight, 0f, RoomBuilder.Height - 0.05f)) > 0.01f;
                    if (!stale) ApplyJob(done);
                    else dirty = true;
                }
            }

            int mode = Mathf.Clamp(sd.godFieldMode, 0, 3);
            int res = Mathf.Clamp(sd.godFieldRes, 24, 72);
            float h = Mathf.Clamp(sd.godFieldHeight, 0f, RoomBuilder.Height - 0.05f);
            bool changed = mode != curMode || res != curRes || Mathf.Abs(h - curH) > 0.01f || settingsDirty();
            if (changed) dirty = true;
            float now2 = Time.unscaledTime;
            if (now2 >= nextAuto) { nextAuto = now2 + 0.4f; dirty = true; }
            if (dirty && pendingTask == null)
            {
                dirty = false;
                RefreshFaces();
                CollectSources();
                LaunchJob();
            }
        }

        int lastResC = -1, lastModeC = -1; float lastHC = -1; float lastRangeC = -1; bool lastScreen = true, lastBlocker = false;
        Vector3 lastBlockerPos;
        bool settingsDirty()
        {
            SettingsData sd = SettingsStore.Current;
            Vector3 bpos = blocker != null ? blocker.transform.position : Vector3.zero;
            bool ch = sd.godFieldRes != lastResC || sd.godFieldMode != lastModeC || Mathf.Abs(sd.godFieldHeight - lastHC) > 0.01f || Mathf.Abs(sd.godFieldRange - lastRangeC) > 0.01f
                      || sd.godFieldScreen != lastScreen || sd.godFieldBlocker != lastBlocker
                      || (blocker != null && (bpos - lastBlockerPos).sqrMagnitude > 0.0004f);
            if (ch)
            {
                lastResC = sd.godFieldRes; lastModeC = sd.godFieldMode; lastHC = sd.godFieldHeight; lastRangeC = sd.godFieldRange;
                lastScreen = sd.godFieldScreen; lastBlocker = sd.godFieldBlocker;
                lastBlockerPos = bpos;
            }
            return ch;
        }
    }

    public class FieldBlockerHandle : MonoBehaviour
    {
        public static bool draggingAny;
    }
}
