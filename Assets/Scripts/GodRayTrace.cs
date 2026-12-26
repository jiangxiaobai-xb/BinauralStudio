using System.Collections.Generic;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v42.26 (experimental, phase A of the god-view acoustic visualisation):
    /// geometric reflection ray tracing inside the shoe-box theater room.
    /// Image-source method: for each displayed speaker we compute specular reflection paths
    /// (1st order = 6 walls, 2nd order = 30 wall pairs) from the speaker to the listener
    /// (ground camera eye position). The reflection points are drawn on the walls.
    /// Display modes: 0 = ripple (wavefront rings travelling along each path, rings at the
    /// reflection points), 1 = arrow (path lines + arrow heads + a light dot flowing along).
    /// Purely visual: no audio pipeline is touched. Only shown in god view while the
    /// EXPERIMENTS toggle is on.
    /// </summary>
    public class GodRayTrace : MonoBehaviour
    {
        public AudioEngine engine;
        public PlacementController placement;
        public DesktopRig rig;

        const int MaxPaths = 420;
        const int MaxDots = 48;
        const int MaxRings = 420;
        const int MaxArrows = 320;

        Material lineMat;
        Transform root;
        LineRenderer[] lines;
        int lineCount;
        LineRenderer[] rings;
        int ringCount;
        LineRenderer[] arrows;
        int arrowCount;
        Transform[] dots;
        Material[] dotMats;
        int dotCount;
        bool built;

        struct Face
        {
            public Vector3 n;      // inward normal
            public float d;        // plane: dot(n, p) = d
            public int kind;       // 0 wall, 1 floor, 2 ceiling
        }
        Face[] faces;

        // path polyline (world space)
        readonly List<Vector3> tmpPath = new List<Vector3>(4);
        readonly List<Vector3> tmpPulse = new List<Vector3>(8);

        float time;

        void Build()
        {
            if (built) return;
            built = true;
            root = new GameObject("GodRayTraceRoot").transform;
            root.SetParent(transform, false);

            var sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            lineMat = new Material(sh);

            lines = new LineRenderer[MaxPaths];
            for (int i = 0; i < MaxPaths; i++) lines[i] = MakeLine("L" + i);
            arrows = new LineRenderer[MaxArrows];
            for (int i = 0; i < MaxArrows; i++) arrows[i] = MakeLine("A" + i);
            rings = new LineRenderer[MaxRings];
            for (int i = 0; i < MaxRings; i++)
            {
                var lr = MakeLine("R" + i);
                lr.loop = true;
                rings[i] = lr;
            }
            dots = new Transform[MaxDots];
            dotMats = new Material[MaxDots];
            for (int i = 0; i < MaxDots; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "D" + i;
                var c = go.GetComponent<Collider>(); if (c != null) Destroy(c);
                go.transform.SetParent(root, false);
                go.transform.localScale = Vector3.one * 0.09f;
                var m = new Material(sh);
                go.GetComponent<Renderer>().sharedMaterial = m;
                dots[i] = go.transform;
                dotMats[i] = m;
            }

            // room faces (same AABB as RoomBuilder.Build)
            float hw = RoomBuilder.Width * 0.5f;
            faces = new[]
            {
                new Face { n = Vector3.right,   d = -hw,               kind = 0 }, // WallLeft  x = -hw
                new Face { n = Vector3.left,    d = -hw,               kind = 0 }, // WallRight x = +hw  (dot(left, p)=-x=d -> x=hw)
                new Face { n = Vector3.back,    d = -RoomBuilder.FrontZ, kind = 0 }, // WallFront z = FrontZ
                new Face { n = Vector3.forward, d = RoomBuilder.BackZ, kind = 0 }, // WallBack  z = BackZ
                new Face { n = Vector3.up,      d = 0f,                kind = 1 }, // Floor y = 0
                new Face { n = Vector3.down,    d = -RoomBuilder.Height, kind = 2 } // Ceiling y = Height
            };

            root.gameObject.SetActive(false);
        }

        LineRenderer MakeLine(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.material = lineMat;
            lr.textureMode = LineTextureMode.Stretch;
            lr.alignment = LineAlignment.View;
            lr.numCornerVertices = 1;
            lr.numCapVertices = 1;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.positionCount = 0;
            lr.enabled = false;
            return lr;
        }

        Color MatColor(Face f)
        {
            SettingsData sd = SettingsStore.Current;
            string nm = f.kind == 1 ? sd.roomFloorMat : (f.kind == 2 ? sd.roomCeilingMat : sd.roomWallMat);
            return new Color(1f, 1f, 1f, RoomBuilder.Reflectivity(nm));
        }

        // ---- geometry helpers -------------------------------------------------------------

        static Vector3 Mirror(Vector3 p, Face f)
        {
            return p - 2f * (Vector3.Dot(f.n, p) - f.d) * f.n;
        }

        // intersect segment a->b with the plane of face f; returns false if parallel / outside segment
        static bool Intersect(Vector3 a, Vector3 b, Face f, out Vector3 hit, out float t)
        {
            hit = a; t = 0f;
            float denom = Vector3.Dot(f.n, b - a);
            if (Mathf.Abs(denom) < 1e-6f) return false;
            t = (f.d - Vector3.Dot(f.n, a)) / denom;
            if (t < 1e-4f || t > 1f - 1e-4f) return false;
            hit = a + (b - a) * t;
            return true;
        }

        static bool OnFace(Vector3 p, Face f)
        {
            const float e = 0.01f;
            float hw = RoomBuilder.Width * 0.5f;
            if (Mathf.Abs(f.n.x) > 0.5f)
                return p.y >= -e && p.y <= RoomBuilder.Height + e && p.z >= RoomBuilder.BackZ - e && p.z <= RoomBuilder.FrontZ + e && Mathf.Abs(p.x) <= hw + e;
            if (Mathf.Abs(f.n.y) > 0.5f)
                return p.x >= -hw - e && p.x <= hw + e && p.z >= RoomBuilder.BackZ - e && p.z <= RoomBuilder.FrontZ + e;
            return p.x >= -hw - e && p.x <= hw + e && p.y >= -e && p.y <= RoomBuilder.Height + e;
        }

        // ---- pool helpers -----------------------------------------------------------------

        LineRenderer GetLine()
        {
            if (lineCount >= MaxPaths) return null;
            return lines[lineCount++];
        }

        static void SetLine(LineRenderer lr, List<Vector3> pts, Color c0, Color c1, float width)
        {
            if (lr == null) return;
            lr.enabled = true;
            lr.positionCount = pts.Count;
            for (int i = 0; i < pts.Count; i++) lr.SetPosition(i, pts[i]);
            lr.startColor = c0; lr.endColor = c1;
            lr.startWidth = width; lr.endWidth = width;
        }

        LineRenderer GetArrow()
        {
            if (arrowCount >= MaxArrows) return null;
            return arrows[arrowCount++];
        }

        LineRenderer GetRing()
        {
            if (ringCount >= MaxRings) return null;
            return rings[ringCount++];
        }

        void AddArrowHead(Vector3 tip, Vector3 dir, float size, Color c)
        {
            var lr = GetArrow();
            if (lr == null) return;
            dir.Normalize();
            Vector3 side = Vector3.Cross(dir, Vector3.up);
            if (side.sqrMagnitude < 0.001f) side = Vector3.Cross(dir, Vector3.right);
            side.Normalize();
            Vector3 up2 = Vector3.Cross(side, dir).normalized;
            lr.enabled = true;
            lr.positionCount = 3;
            lr.SetPosition(0, tip - dir * size + side * size * 0.55f);
            lr.SetPosition(1, tip);
            lr.SetPosition(2, tip - dir * size - side * size * 0.55f + up2 * 0f);
            lr.startColor = c; lr.endColor = c;
            lr.startWidth = 0.016f; lr.endWidth = 0.016f;
        }

        void AddRing(Vector3 center, Vector3 normal, float radius, Color c)
        {
            var lr = GetRing();
            if (lr == null) return;
            if (normal.sqrMagnitude < 1e-6f) normal = Vector3.up;
            Quaternion q = Quaternion.LookRotation(normal.normalized, Mathf.Abs(Vector3.Dot(normal.normalized, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up);
            const int N = 20;
            lr.enabled = true;
            lr.positionCount = N;
            for (int i = 0; i < N; i++)
            {
                float a = (i / (float)N) * Mathf.PI * 2f;
                Vector3 p = center + q * new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f);
                lr.SetPosition(i, p);
            }
            lr.startColor = c; lr.endColor = c;
            lr.startWidth = 0.014f; lr.endWidth = 0.014f;
        }

        void AddDot(Vector3 p, Color c)
        {
            if (dotCount >= MaxDots) return;
            dots[dotCount].position = p;
            dotMats[dotCount].color = c;
            dots[dotCount].gameObject.SetActive(true);
            dotCount++;
        }

        // ---- main tick --------------------------------------------------------------------

        public void Tick(bool godActive)
        {
            Build();
            bool show = godActive && SettingsStore.Current.godRayTrace;
            if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            if (!show) return;
            if (engine == null) engine = FindObjectOfType<AudioEngine>();
            if (placement == null) placement = FindObjectOfType<PlacementController>();
            if (rig == null) rig = FindObjectOfType<DesktopRig>();
            if (engine == null || engine.voices.Count == 0) return;

            time += Time.unscaledDeltaTime;
            int mode = SettingsStore.Current.godRayMode;

            // reset pools
            for (int i = 0; i < lineCount; i++) lines[i].enabled = false;
            for (int i = 0; i < arrowCount; i++) arrows[i].enabled = false;
            for (int i = 0; i < ringCount; i++) rings[i].enabled = false;
            for (int i = 0; i < dotCount; i++) dots[i].gameObject.SetActive(false);
            lineCount = 0; arrowCount = 0; ringCount = 0; dotCount = 0;

            Vector3 listener = rig != null && rig.cam != null ? rig.cam.transform.position
                : (rig != null ? rig.transform.position + Vector3.up * RoomBuilder.ListenerHeight : new Vector3(0f, RoomBuilder.ListenerHeight, 0f));

            int hi = placement != null ? placement.selectedIndex : -1;
            if (hi < 0 && placement != null) hi = placement.hoverIndex;
            // v42.27: no fallback to settings.selectedChannel — with nothing selected/hovered
            // only the speakers that are actually playing are drawn (no default FL highlight)
            if (hi >= engine.voices.Count) hi = -1;

            int capDots = mode == 1 ? MaxDots : 0;
            bool always = SettingsStore.Current.godRayAlways; // v42.28: always show every non-LFE speaker
            int otherBudget = always ? 16 : 6; // at most N other (non-highlighted) speakers get 1st-order paths
            int dotIdx = 0;

            for (int vi = 0; vi < engine.voices.Count; vi++)
            {
                AudioEngine.Voice v = engine.voices[vi];
                if (v == null || v.go == null || v.info == null || v.info.isLfe) continue;
                bool isHi = vi == hi;
                // v42.28: "sounding" now means the channel actually carries signal (post-fader RMS > -66 dB),
                // not just "the stream is running" — with 7.1.4 tracks every channel stream plays all the time
                // v42.42: threshold was 0.01 (-40 dBFS) which silently hid quiet-but-audible channels (e.g. -47 dB
                // in 16-ch mixes); comment said -66 dB, now it really is (-66 dBFS = 0.0005).
                bool playing = engine.state == AudioEngine.State.Playing && v.src != null && v.src.isPlaying && !v.muted
                               && engine.ChannelRms(vi) > 0.0005f;
                if (!isHi && !always && !playing) continue;
                if (!isHi && otherBudget <= 0) continue;
                if (!isHi) otherBudget--;

                Vector3 s = v.go.transform.position;
                if (isHi)
                {
                    Trace(s, listener, new Color(1.0f, 0.78f, 0.28f), 1f, true, true, mode, ref dotIdx, capDots);
                }
                else
                {
                    Trace(s, listener, new Color(0.35f, 0.80f, 1.0f), 0.45f, true, false, mode, ref dotIdx, capDots);
                }
            }
            if (time - lastDiag > 10f)
            {
                lastDiag = time;
                Debug.Log(string.Format("[ST][Ray] trace mode={0} hi={1} voices={2} lines={3} rings={4} dots={5} listener=({6:F2},{7:F2},{8:F2})",
                    mode, hi, engine.voices.Count, lineCount, ringCount, dotCount, listener.x, listener.y, listener.z));
            }
        }

        float lastDiag = -10f;

        void Trace(Vector3 s, Vector3 l, Color col, float alpha, bool drawLine, bool secondOrder, int mode, ref int dotIdx, int capDots)
        {
            if (drawLine)
            {
                for (int i = 0; i < faces.Length; i++)
                {
                    bool ok = Reflect1(s, l, i, out Vector3 P);
                    if (!ok) continue;
                    float r = MatColor(faces[i]).a;
                    tmpPath.Clear(); tmpPath.Add(s); tmpPath.Add(P); tmpPath.Add(l);
                    Color c = col; c.a = Mathf.Clamp01(alpha * (0.35f + 0.65f * r));
                    DrawPath(tmpPath, c, alpha, secondOrder, mode, i, ref dotIdx, capDots);
                }
            }
            if (secondOrder)
            {
                for (int i = 0; i < faces.Length; i++)
                {
                    for (int j = 0; j < faces.Length; j++)
                    {
                        if (i == j) continue;
                        if (!Reflect2(s, l, i, j, out Vector3 P1, out Vector3 P2)) continue;
                        float r = MatColor(faces[i]).a * MatColor(faces[j]).a;
                        tmpPath.Clear(); tmpPath.Add(s); tmpPath.Add(P1); tmpPath.Add(P2); tmpPath.Add(l);
                        Color c = col; c.a = Mathf.Clamp01(alpha * 0.55f * r);
                        DrawPath(tmpPath, c, alpha * 0.6f, secondOrder, mode, i, ref dotIdx, capDots);
                    }
                }
            }
        }

        void DrawPath(List<Vector3> pts, Color c, float alpha, bool secondOrder, int mode, int faceIdx, ref int dotIdx, int capDots)
        {
            // base line
            var lr = GetLine();
            if (lr != null)
            {
                Color c0 = c; Color c1 = c; c1.a *= 0.35f;
                SetLine(lr, pts, c0, c1, secondOrder ? 0.010f : 0.020f);
            }

            // total length
            float total = 0f;
            for (int i = 1; i < pts.Count; i++) total += Vector3.Distance(pts[i - 1], pts[i]);
            if (total < 0.05f) return;

            // v42.44: propagation animation — a bright pulse (head + fading tail) travels along the path
            // from the speaker to the listener, repeating. The full path stays visible as a faint ghost line,
            // so you see both the route and the sound "flying" along it.
            {
                float spd = secondOrder ? 3.0f : 3.6f;
                float phase = pts[0].x * 0.31f + pts[0].z * 0.17f + faceIdx * 0.11f;
                float period = total + 0.8f;
                float sHead = Mathf.Repeat(time * spd + phase, period);
                if (sHead <= total)
                {
                    float trail = Mathf.Min(total * 0.7f, secondOrder ? 1.1f : 1.7f);
                    float sTail = Mathf.Max(0f, sHead - trail);
                    var pl = GetLine();
                    if (pl != null)
                    {
                        Vector3 p0, d0, p1, d1;
                        SamplePath(pts, sTail, out p0, out d0);
                        SamplePath(pts, sHead, out p1, out d1);
                        tmpPulse.Clear();
                        tmpPulse.Add(p0);
                        float acc = 0f;
                        for (int i = 1; i < pts.Count - 1; i++)
                        {
                            acc += Vector3.Distance(pts[i - 1], pts[i]);
                            if (acc > sTail + 0.02f && acc < sHead - 0.02f) tmpPulse.Add(pts[i]);
                        }
                        tmpPulse.Add(p1);
                        Color cT = c; cT.a = 0.04f;
                        Color cH = c; cH.a = Mathf.Clamp01(alpha * 1.7f + 0.2f);
                        SetLine(pl, tmpPulse, cT, cH, secondOrder ? 0.026f : 0.042f);
                    }
                }
            }

            // reflection point markers
            for (int i = 1; i < pts.Count - 1; i++)
            {
                Vector3 dir = pts[i + 1] - pts[i];
                if (mode == 0)
                {
                    // ripple ring at the reflection point, pulsing
                    float pulse = 0.5f + 0.5f * Mathf.Sin(time * 3.2f + i * 1.3f + pts[i].x);
                    Color rc = c; rc.a = Mathf.Clamp01(c.a * (0.5f + 0.5f * pulse));
                    AddRing(pts[i], dir, 0.10f + 0.06f * pulse, rc);
                }
                else
                {
                    // dot marker at reflection point
                    AddDot(pts[i], c);
                }
            }

            if (mode == 0)
            {
                // wavefront ring travelling along the path (loops)
                float spd = secondOrder ? 4.6f : 5.4f;
                float sTravel = Mathf.Repeat(time * spd + pts[0].x * 0.31f + pts[0].z * 0.17f + faceIdx * 0.11f, total);
                Vector3 p; Vector3 dir;
                SamplePath(pts, sTravel, out p, out dir);
                Color rc2 = c; rc2.a = Mathf.Clamp01(c.a * 1.1f);
                AddRing(p, dir, 0.20f, rc2);
                // small source-side secondary ripple for the highlighted paths
                if (sTravel > 1.2f)
                {
                    Vector3 p2; Vector3 d2;
                    SamplePath(pts, Mathf.Max(0f, sTravel - 1.0f), out p2, out d2);
                    Color rc3 = c; rc3.a = Mathf.Clamp01(c.a * 0.5f);
                    AddRing(p2, d2, 0.14f, rc3);
                }
            }
            else
            {
                // arrows along each segment
                float size = secondOrder ? 0.09f : 0.13f;
                for (int i = 1; i < pts.Count; i++)
                {
                    Vector3 a = pts[i - 1], b = pts[i];
                    Vector3 d = b - a;
                    float segLen = d.magnitude;
                    if (segLen < 0.25f) continue;
                    Vector3 dir = d / segLen;
                    AddArrowHead(a + dir * (segLen * 0.55f), dir, size, c);
                    AddArrowHead(b - dir * 0.02f, dir, size, c);
                }
                // flowing light dot
                if (dotIdx < capDots)
                {
                    float spd = 2.6f;
                    float sTravel = Mathf.Repeat(time * spd + (pts[0].x + pts[0].z) * 0.53f, total);
                    Vector3 p; Vector3 dir;
                    SamplePath(pts, sTravel, out p, out dir);
                    Color dc = c; dc.a = 1f;
                    AddDot(p, dc);
                    dotIdx++;
                }
            }
        }

        static void SamplePath(List<Vector3> pts, float s, out Vector3 p, out Vector3 dir)
        {
            dir = Vector3.forward;
            float acc = 0f;
            for (int i = 1; i < pts.Count; i++)
            {
                float seg = Vector3.Distance(pts[i - 1], pts[i]);
                if (s <= acc + seg || i == pts.Count - 1)
                {
                    float t = seg > 1e-5f ? Mathf.Clamp01((s - acc) / seg) : 0f;
                    p = Vector3.Lerp(pts[i - 1], pts[i], t);
                    dir = seg > 1e-5f ? (pts[i] - pts[i - 1]) / seg : Vector3.forward;
                    return;
                }
                acc += seg;
            }
            p = pts[pts.Count - 1];
        }

        // ---- reflection solvers -----------------------------------------------------------

        // 1st order: mirror source across face, line image->listener crosses the face at P
        bool Reflect1(Vector3 s, Vector3 l, int fi, out Vector3 P)
        {
            P = Vector3.zero;
            Face f = faces[fi];
            Vector3 sImg = Mirror(s, f);
            if (!Intersect(sImg, l, f, out P, out float t)) return false;
            return OnFace(P, f);
        }

        // 2nd order: face i then face j (image source mirrored i, then j)
        bool Reflect2(Vector3 s, Vector3 l, int i, int j, out Vector3 P1, out Vector3 P2)
        {
            P1 = Vector3.zero; P2 = Vector3.zero;
            Face fi = faces[i], fj = faces[j];
            Vector3 s1 = Mirror(s, fi);
            Vector3 s2 = Mirror(s1, fj);
            if (!Intersect(s2, l, fj, out P2, out float t2)) return false;
            if (!OnFace(P2, fj)) return false;
            if (!Intersect(s1, P2, fi, out P1, out float t1)) return false;
            if (!OnFace(P1, fi)) return false;
            // reject paths whose middle segment passes outside the room (rare with box rooms)
            Vector3 mid = (P1 + P2) * 0.5f;
            if (!Inside(mid)) return false;
            return true;
        }

        static bool Inside(Vector3 p)
        {
            float hw = RoomBuilder.Width * 0.5f;
            const float e = 0.02f;
            return p.x > -hw - e && p.x < hw + e && p.y > -e && p.y < RoomBuilder.Height + e && p.z > RoomBuilder.BackZ - e && p.z < RoomBuilder.FrontZ + e;
        }
    }
}
