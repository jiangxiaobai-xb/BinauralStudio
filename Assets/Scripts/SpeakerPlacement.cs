using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SpatialTheater
{
    /// <summary>v42.22: where speaker boxes may be moved. On the seaside platform the range is
    /// much wider (beach + sand + water side); indoors it stays inside the theater room.</summary>
    public static class PlaceBounds
    {
        public static bool Ocean
        {
            get { return OceanScene.Instance != null && OceanScene.Instance.isOcean; }
        }
        // v42.23: seaside platform has NO practical limits (all islands reachable); indoor keeps the room box
        public static float XMin { get { return Ocean ? -1e4f : -RoomBuilder.Width * 0.5f + 0.3f; } }
        public static float XMax { get { return Ocean ? 1e4f : RoomBuilder.Width * 0.5f - 0.3f; } }
        public static float YMin { get { return Ocean ? -1e3f : 0.25f; } }
        public static float YMax { get { return Ocean ? 1e3f : RoomBuilder.Height - 0.2f; } }
        public static float ZMin { get { return Ocean ? -1e4f : RoomBuilder.BackZ + 0.5f; } }
        public static float ZMax { get { return Ocean ? 1e4f : RoomBuilder.FrontZ - 0.2f; } }

        public static Vector3 ClampWorld(Vector3 p)
        {
            p.x = Mathf.Clamp(p.x, XMin, XMax);
            p.y = Mathf.Clamp(p.y, YMin, YMax);
            p.z = Mathf.Clamp(p.z, ZMin, ZMax);
            return p;
        }
        // base (pre-rangeScale) bounds that let the scaled world position stay inside ClampWorld
        public static Vector3 ClampBase(Vector3 p, float rangeScale)
        {
            float rs = Mathf.Max(0.01f, rangeScale);
            Vector3 r = AudioEngine.ListenerReference;
            Vector3 lo = r + (new Vector3(XMin, YMin, ZMin) - r) / rs;
            Vector3 hi = r + (new Vector3(XMax, YMax, ZMax) - r) / rs;
            p.x = Mathf.Clamp(p.x, lo.x, hi.x);
            p.y = Mathf.Clamp(p.y, lo.y, hi.y);
            p.z = Mathf.Clamp(p.z, lo.z, hi.z);
            return p;
        }
    }

    /// <summary>Per-speaker saved world positions (base layout positions, before rangeScale).</summary>
    public static class SpeakerPlacement
    {
        public static bool TryGet(string name, out Vector3 pos)
        {
            pos = Vector3.zero;
            if (string.IsNullOrEmpty(name)) return false;
            SettingsData d = SettingsStore.Current;
            if (d.channelPosNames == null) return false;
            for (int i = 0; i < d.channelPosNames.Length; i++)
            {
                if (d.channelPosNames[i] != name) continue;
                if (i >= d.channelPosX.Length || i >= d.channelPosY.Length || i >= d.channelPosZ.Length) return false;
                pos = new Vector3(d.channelPosX[i], d.channelPosY[i], d.channelPosZ[i]);
                return true;
            }
            return false;
        }

        public static bool TryGetRot(string name, out float yawDeg)
        {
            float pitch;
            return TryGetRot(name, out yawDeg, out pitch);
        }

        public static bool TryGetRot(string name, out float yawDeg, out float pitchDeg)
        {
            yawDeg = 0f;
            pitchDeg = 0f;
            if (string.IsNullOrEmpty(name)) return false;
            SettingsData d = SettingsStore.Current;
            if (d.channelPosNames == null) return false;
            for (int i = 0; i < d.channelPosNames.Length; i++)
            {
                if (d.channelPosNames[i] != name) continue;
                bool any = false;
                if (d.channelRotY != null && i < d.channelRotY.Length && Mathf.Abs(d.channelRotY[i]) >= 0.001f) { yawDeg = d.channelRotY[i]; any = true; }
                if (d.channelRotX != null && i < d.channelRotX.Length && Mathf.Abs(d.channelRotX[i]) >= 0.001f) { pitchDeg = d.channelRotX[i]; any = true; }
                return any;
            }
            return false;
        }

        // ---- v41.12: experimental ADM object drag offsets (stored per channel name) ----
        public static Vector3 GetAdmOffset(string name)
        {
            if (string.IsNullOrEmpty(name)) return Vector3.zero;
            SettingsData d = SettingsStore.Current;
            if (d.admOffsetNames == null) return Vector3.zero;
            for (int i = 0; i < d.admOffsetNames.Length; i++)
            {
                if (d.admOffsetNames[i] != name) continue;
                if (i >= d.admOffsetX.Length || i >= d.admOffsetY.Length || i >= d.admOffsetZ.Length) return Vector3.zero;
                return new Vector3(d.admOffsetX[i], d.admOffsetY[i], d.admOffsetZ[i]);
            }
            return Vector3.zero;
        }

        public static void SaveAdmOffset(string name, Vector3 off)
        {
            if (string.IsNullOrEmpty(name)) return;
            SettingsData d = SettingsStore.Current;
            if (d.admOffsetNames == null) d.admOffsetNames = new string[0];
            if (d.admOffsetX == null) d.admOffsetX = new float[0];
            if (d.admOffsetY == null) d.admOffsetY = new float[0];
            if (d.admOffsetZ == null) d.admOffsetZ = new float[0];
            int idx = -1;
            for (int i = 0; i < d.admOffsetNames.Length; i++)
                if (d.admOffsetNames[i] == name) { idx = i; break; }
            if (idx < 0)
            {
                int n = d.admOffsetNames.Length;
                var nn = new string[n + 1]; var nx = new float[n + 1]; var ny = new float[n + 1]; var nz = new float[n + 1];
                for (int i = 0; i < n; i++)
                {
                    nn[i] = d.admOffsetNames[i];
                    nx[i] = i < d.admOffsetX.Length ? d.admOffsetX[i] : 0f;
                    ny[i] = i < d.admOffsetY.Length ? d.admOffsetY[i] : 0f;
                    nz[i] = i < d.admOffsetZ.Length ? d.admOffsetZ[i] : 0f;
                }
                idx = n;
                nn[idx] = name;
                d.admOffsetNames = nn; d.admOffsetX = nx; d.admOffsetY = ny; d.admOffsetZ = nz;
            }
            EnsureLen(ref d.admOffsetX, d.admOffsetNames.Length);
            EnsureLen(ref d.admOffsetY, d.admOffsetNames.Length);
            EnsureLen(ref d.admOffsetZ, d.admOffsetNames.Length);
            d.admOffsetX[idx] = off.x; d.admOffsetY[idx] = off.y; d.admOffsetZ[idx] = off.z;
            SettingsStore.MarkDirty();
        }

        public static void ClearAdmOffsets()
        {
            SettingsData d = SettingsStore.Current;
            d.admOffsetNames = new string[0];
            d.admOffsetX = new float[0];
            d.admOffsetY = new float[0];
            d.admOffsetZ = new float[0];
        }

        /// <summary>Save yaw for a channel (creates the name slot if needed via Save).</summary>
        public static void SaveRot(string name, float yawDeg, float pitchDeg = 0f)
        {
            if (string.IsNullOrEmpty(name)) return;
            SettingsData d = SettingsStore.Current;
            if (d.channelPosNames == null) d.channelPosNames = new string[0];
            int idx = -1;
            for (int i = 0; i < d.channelPosNames.Length; i++)
                if (d.channelPosNames[i] == name) { idx = i; break; }
            if (idx < 0)
            {
                // reuse Save's slot creation with the current position (or zero if unknown)
                Vector3 p;
                if (!TryGet(name, out p)) p = Vector3.zero;
                Save(name, p);
                idx = d.channelPosNames.Length - 1;
            }
            if (d.channelRotY == null) d.channelRotY = new float[0];
            if (d.channelRotY.Length != d.channelPosNames.Length)
            {
                var nr = new float[d.channelPosNames.Length];
                for (int i = 0; i < nr.Length && i < d.channelRotY.Length; i++) nr[i] = d.channelRotY[i];
                d.channelRotY = nr;
            }
            d.channelRotY[idx] = yawDeg;
            if (d.channelRotX == null || d.channelRotX.Length != d.channelPosNames.Length)
            {
                var nx = new float[d.channelPosNames.Length];
                for (int i = 0; i < nx.Length && d.channelRotX != null && i < d.channelRotX.Length; i++) nx[i] = d.channelRotX[i];
                d.channelRotX = nx;
            }
            d.channelRotX[idx] = pitchDeg;
            SettingsStore.MarkDirty();
        }

        public static void Save(string name, Vector3 pos)
        {
            if (string.IsNullOrEmpty(name)) return;
            SettingsData d = SettingsStore.Current;
            if (d.channelPosNames == null) d.channelPosNames = new string[0];
            int idx = -1;
            for (int i = 0; i < d.channelPosNames.Length; i++)
                if (d.channelPosNames[i] == name) { idx = i; break; }
            if (idx < 0)
            {
                int n = d.channelPosNames.Length;
                var nn = new string[n + 1];
                var nx = new float[n + 1]; var ny = new float[n + 1]; var nz = new float[n + 1];
                for (int i = 0; i < n; i++)
                {
                    nn[i] = d.channelPosNames[i];
                    nx[i] = i < d.channelPosX.Length ? d.channelPosX[i] : 0f;
                    ny[i] = i < d.channelPosY.Length ? d.channelPosY[i] : 1.2f;
                    nz[i] = i < d.channelPosZ.Length ? d.channelPosZ[i] : 0f;
                }
                idx = n;
                nn[idx] = name;
                d.channelPosNames = nn; d.channelPosX = nx; d.channelPosY = ny; d.channelPosZ = nz;
                if (d.channelRotY != null && d.channelRotY.Length != nn.Length)
                {
                    var nr = new float[nn.Length];
                    for (int i = 0; i < n && i < d.channelRotY.Length; i++) nr[i] = d.channelRotY[i];
                    d.channelRotY = nr;
                }
            }
            EnsureLen(ref d.channelPosX, d.channelPosNames.Length);
            EnsureLen(ref d.channelPosY, d.channelPosNames.Length);
            EnsureLen(ref d.channelPosZ, d.channelPosNames.Length);
            d.channelPosX[idx] = pos.x;
            d.channelPosY[idx] = pos.y;
            d.channelPosZ[idx] = pos.z;
            SettingsStore.MarkDirty();
        }

        static void EnsureLen(ref float[] a, int n)
        {
            if (a != null && a.Length == n) return;
            var b = new float[n];
            if (a != null) for (int i = 0; i < n && i < a.Length; i++) b[i] = a[i];
            a = b;
        }

        /// <summary>Clear all saved overrides and restore default speaker positions (scene switch).</summary>
        public static void ResetAll(string reason = "scene")
        {
            SettingsData d = SettingsStore.Current;
            int n = d.channelPosNames != null ? d.channelPosNames.Length : 0;
            d.channelPosNames = new string[0];
            d.channelPosX = new float[0];
            d.channelPosY = new float[0];
            d.channelPosZ = new float[0];
            d.channelRotY = new float[0];
            ClearAdmOffsets();
            if (n > 0) SettingsStore.MarkDirty();
            ResetVisualRotations();
            AudioEngine engD = AudioEngine.Instance;
            if (engD != null) engD.ApplySourceDirectivity();
            AudioEngine eng = AudioEngine.Instance;
            if (eng != null) eng.ResetSpeakerPositions();
            PlacementController plc = Object.FindObjectOfType<PlacementController>();
            if (plc != null && plc.Active) plc.Exit();
            Debug.Log("[ST][Place] reset to defaults: reason=" + reason + " clearedOverrides=" + n);
        }

        /// <summary>Apply saved yaw to speaker visuals (visual-only; audio is a point source).</summary>
        public static void ApplyRotations(AudioEngine eng)
        {
            if (eng == null) return;
            for (int i = 0; i < eng.voices.Count; i++)
            {
                AudioEngine.Voice v = eng.voices[i];
                if (v.go == null) continue;
                var vis = v.go.GetComponentInChildren<SpeakerVisual>(true);
                if (vis == null) continue;
                float yaw, pitch;
                if (TryGetRot(v.info.name, out yaw, out pitch)) { vis.yawOffset = yaw; vis.pitchOffset = pitch; }
                else { vis.yawOffset = 0f; vis.pitchOffset = 0f; }
            }
        }

        public static void ResetVisualRotations()
        {
            AudioEngine eng = AudioEngine.Instance;
            if (eng == null) return;
            for (int i = 0; i < eng.voices.Count; i++)
            {
                AudioEngine.Voice v = eng.voices[i];
                if (v.go == null) continue;
                var vis = v.go.GetComponentInChildren<SpeakerVisual>(true);
                if (vis != null) { vis.yawOffset = 0f; vis.pitchOffset = 0f; }
            }
        }

        /// <summary>Apply saved positions onto freshly built ChannelInfo list. Returns how many were applied.</summary>
        public static int Apply(List<ChannelInfo> channels)
        {
            if (channels == null) return 0;
            int n = 0;
            for (int i = 0; i < channels.Count; i++)
            {
                Vector3 p;
                if (TryGet(channels[i].name, out p))
                {
                    channels[i].position = p;
                    n++;
                }
            }
            return n;
        }
    }

    /// <summary>Drag handle component placed on each speaker's visual box.</summary>
    public class SpeakerHandle : MonoBehaviour
    {
        public int voiceIndex;
    }

    /// <summary>v40.2: collider marker for the placement gizmo handles (0=X,1=Y,2=Z,3=yaw ring).</summary>
    public class GizmoHandle : MonoBehaviour
    {
        public int voiceIndex;
        public int axis;
    }

    /// <summary>
    /// "摆位模式" (speaker placement mode): P key / SPATIAL card button toggles it.
    /// Left-drag a speaker box on a camera-facing plane; release saves the position to
    /// settings.json and AudioEngine recomputes Steam Audio distance attenuation and the
    /// geometric per-channel delay. Exits automatically on scene switch / follow-camera.
    /// </summary>
    public class PlacementController : MonoBehaviour
    {
        public AudioEngine engine;
        public DesktopRig rig;
        public TheaterUI ui;
        public Camera cam;
        public Camera overrideCam;   // v41.26: god view uses its own observer camera for picking/dragging
        public bool blockInput;      // v41.26: god view is dragging the ground camera

        public bool Active { get; private set; }
        public int hoverIndex = -1;
        public int dragIndex = -1;

        int draggingIndex = -1;
        Vector3 dragOffset;
        Plane dragPlane;
        Vector3 dragStartBase;
        Vector3 dragStartWorld;
        Vector3 dragStartOffset;
        bool dragIsObject;
        bool hidWasOff;
        string placeHintDefault = "";
        int lastObjHover = -1;
        float lastObjHintTime = -10f;
        readonly Dictionary<int, Renderer> boxRenderers = new Dictionary<int, Renderer>();
        readonly Dictionary<int, TextMesh> labels = new Dictionary<int, TextMesh>();
        MaterialPropertyBlock mpb;

        // ---- v40.2 precision gizmo (R key): 3 world axes + yaw ring, 1cm / 1 deg snapping
        public bool gizmoOn { get; private set; }
        public int selectedIndex = -1;
        GameObject gizmoRoot;
        int gizmoHoverAxis = -1;
        int gizmoDragAxis = -1;
        int gizmoDragVoice = -1;
        float gizmoDragStartT;
        float gizmoDragStartYaw;
        float gizmoDragStartAngle;
        Vector3 gizmoDragStartBase;
        Vector3 gizmoDragAxisDir;
        Vector3 gizmoDragCenter;
        readonly List<GameObject> gizmoObjects = new List<GameObject>();
        LineRenderer gizmoRing;
        LineRenderer gizmoPitchRing;   // v42.16: vertical ring for pitch
        Vector3 gizmoPitchFwd;
        float gizmoPitchYawBase;
        float gizmoDragStartPitch;
        float gizmoDragStartAngleP;

        static readonly Color HighlightColor = new Color(1f, 0.78f, 0.20f, 1f);
        static readonly Color HoverColor = new Color(1f, 0.93f, 0.55f, 1f);
        static readonly Color LabelHiColor = new Color(1f, 0.90f, 0.35f, 1f);

        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        public bool Toggle()
        {
            if (Active) { Exit(); return false; }
            return Enter();
        }

        public bool Enter()
        {
            if (Active) return true;
            if (ModeSwitcher.IsVR)
            {
                Debug.LogWarning("[ST][Place] refused: VR mode not supported (desktop only)");
                if (ui != null) ui.ShowPlacementHint("摆位模式仅支持桌面模式");
                return false;
            }
            if (engine == null || engine.voices.Count == 0)
            {
                Debug.LogWarning("[ST][Place] refused: no speakers loaded");
                if (ui != null) ui.ShowPlacementHint("先播放一个多声道文件再摆位");
                return false;
            }
            // v42.1: placement is allowed on the seaside platform too (bounds still fit inside the deck)
            if (engine.followCamera)
            {
                engine.SetFollowCamera(false);
                if (ui != null) ui.RefreshFollowUI();
                Debug.Log("[ST][Place] follow-camera was ON -> turned OFF for placement");
            }
            if (cam == null && Camera.main != null) cam = Camera.main;
            if (cam == null && overrideCam == null) return false;

            Active = true;
            selectedIndex = -1;
            lastObjHover = -1;
            gizmoDragAxis = -1;
            gizmoHoverAxis = -1;
            hidWasOff = !SettingsStore.Current.speakerVisible;
            if (hidWasOff)
            {
                // temporarily force-show speaker boxes (setting itself is not changed)
                var list = FindObjectsOfType<SpeakerVisual>(true);
                for (int i = 0; i < list.Length; i++) list[i].SetVisible(true);
            }
            CollectVisuals();
            FreezeVisualFacing(true);
            ApplyHighlight(-1);
            if (rig != null) rig.suspended = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            placeHintDefault = "摆位模式: 左键拖动音箱 · 右键转视角 · WASD 走动 · " + KeyBindings.NameOf("gizmo") + " 三轴手柄 · P/ESC 退出";
            if (ui != null)
            {
                ui.SetPlacementUI(true);
                ui.ShowPlacementHint(placeHintDefault);
            }
            Debug.Log(string.Format("[ST][Place] enter: speakers={0} range={1:0.00}x visualsForced={2} cursor=unlocked",
                engine.voices.Count, engine.rangeScale, hidWasOff));
            return true;
        }

        public void Exit()
        {
            if (!Active) return;
            EndDrag(false);
            gizmoDragAxis = -1;
            HideGizmo();
            selectedIndex = -1;
            Active = false;
            hoverIndex = -1;
            lastObjHover = -1;
            ClearHighlight();
            FreezeVisualFacing(false);
            if (rig != null) rig.suspended = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (hidWasOff && ui != null) ui.ApplySpeakerVisibility();
            hidWasOff = false;
            boxRenderers.Clear();
            labels.Clear();
            if (ui != null)
            {
                ui.SetPlacementUI(false);
                ui.ShowPlacementHint(null);
            }
            SettingsStore.Save(true);
            Debug.Log("[ST][Place] exit: cursor=locked, positions saved -> " + SettingsStore.FilePath);
        }

        // v42.16: placement mode stops the auto-facing so the user can aim speakers with the yaw/pitch gizmo
        void FreezeVisualFacing(bool on)
        {
            var list = FindObjectsOfType<SpeakerVisual>(true);
            for (int i = 0; i < list.Length; i++)
            {
                SpeakerVisual vis = list[i];
                if (vis == null) continue;
                if (on)
                {
                    vis.manualBase = vis.BaseFacing();
                    vis.manualFwdH = vis.HToTarget();
                    vis.manual = true;
                }
                else vis.manual = false;
            }
            Debug.Log("[ST][Place] visual auto-facing frozen=" + on);
        }

        void CollectVisuals()
        {
            boxRenderers.Clear();
            labels.Clear();
            for (int i = 0; i < engine.voices.Count; i++)
            {
                AudioEngine.Voice v = engine.voices[i];
                if (v.go == null) continue;
                Transform vis = v.go.transform.Find("Visual");
                if (vis == null) continue;
                Transform box = vis.Find("Box");
                if (box != null)
                {
                    var r = box.GetComponent<Renderer>();
                    if (r != null) boxRenderers[i] = r;
                    var h = box.GetComponent<SpeakerHandle>();
                    if (h == null) h = box.gameObject.AddComponent<SpeakerHandle>();
                    h.voiceIndex = i;
                }
                Transform lab = vis.Find("Label");
                if (lab != null)
                {
                    var tm = lab.GetComponent<TextMesh>();
                    if (tm != null) labels[i] = tm;
                }
            }
        }

        void ApplyHighlight(int hover)
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();
            foreach (var kv in boxRenderers)
            {
                Renderer r = kv.Value;
                if (r == null) continue;
                r.GetPropertyBlock(mpb);
                if (kv.Key == draggingIndex) mpb.SetColor(ColorId, HoverColor);
                else if (kv.Key == hover) mpb.SetColor(ColorId, HighlightColor);
                else mpb.SetColor(ColorId, HighlightColor * 0.92f);
                r.SetPropertyBlock(mpb);
            }
            foreach (var kv in labels)
            {
                if (kv.Value == null) continue;
                kv.Value.color = LabelHiColor;
            }
        }

        void ClearHighlight()
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();
            foreach (var kv in boxRenderers)
            {
                if (kv.Value != null) kv.Value.SetPropertyBlock(null);
            }
            foreach (var kv in labels)
            {
                if (kv.Value != null) kv.Value.color = new Color(1f, 0.95f, 0.55f, 1f);
            }
        }

        void Update()
        {
            if (!Active) return;
            if (engine == null || engine.voices.Count == 0) { Exit(); return; }
            if (engine.followCamera) { Exit(); return; }
            if (blockInput) return;
            Camera useCam = overrideCam != null ? overrideCam : cam;
            if (useCam == null) { cam = Camera.main; useCam = cam; if (useCam == null) return; }
            if (gizmoOn && gizmoRoot != null && selectedIndex >= 0 && selectedIndex < engine.voices.Count)
            {
                AudioEngine.Voice gv = engine.voices[selectedIndex];
                if (gv.go != null) gizmoRoot.transform.position = gv.go.transform.position;
                // v42.17: the pitch ring must follow the speaker's current yaw
                if (gizmoPitchRing != null)
                {
                    var pvis = gv.go != null ? gv.go.GetComponentInChildren<SpeakerVisual>(true) : null;
                    float yawNow = pvis != null ? pvis.yawOffset : 0f;
                    gizmoPitchRing.transform.localRotation = Quaternion.Euler(0f, gizmoPitchYawBase + yawNow, 0f);
                    gizmoPitchFwd = Quaternion.Euler(0f, gizmoPitchYawBase + yawNow, 0f) * Vector3.forward;
                }
                // v42.14: keep the coordinate / yaw readout live while the gizmo is shown
                UpdateGizmoHint(selectedIndex);
            }

            if (Input.GetKeyDown(KeyCode.Escape) && (ui == null || !ui.BrowserOpen))
            {
                Debug.Log("[ST][Place] ESC -> exit placement");
                Exit();
                return;
            }

            // v40.2: R toggles the precision gizmo on the selected (or hovered) speaker
            if (KeyBindings.Down("gizmo"))
            {
                ToggleGizmo();
                return;
            }

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            Ray ray = useCam.ScreenPointToRay(Input.mousePosition);
            int hitIndex = -1;
            int hitGizmo = -1;
            int hitObjIndex = -1;
            RaycastHit hit = default(RaycastHit);
            if (!overUi)
            {
                RaycastHit[] hits = Physics.RaycastAll(ray, 40f);
                float bestSpeaker = float.MaxValue;
                float bestGizmo = float.MaxValue;
                for (int hi = 0; hi < hits.Length; hi++)
                {
                    Collider c = hits[hi].collider;
                    if (c == null) continue;
                    var g = c.GetComponent<GizmoHandle>();
                    if (g != null && g.voiceIndex == selectedIndex && hits[hi].distance < bestGizmo)
                    {
                        bestGizmo = hits[hi].distance;
                        hitGizmo = g.axis;
                        continue;
                    }
                    var h = c.GetComponent<SpeakerHandle>();
                    if (h != null && h.voiceIndex >= 0 && h.voiceIndex < engine.voices.Count && hits[hi].distance < bestSpeaker)
                    {
                        bestSpeaker = hits[hi].distance;
                        hit = hits[hi];
                        // v41.8b: the nearest box wins the pick. If it is a locked ADM object,
                        // block the drag instead of falling through to a BED speaker behind it
                        // (otherwise clicking an object box still drags an overlapping BED box).
                        if (engine.voices[h.voiceIndex].isObject && !SettingsStore.Current.admObjectOffsetDrag)
                            hitObjIndex = h.voiceIndex;
                        else { hitObjIndex = -1; hitIndex = h.voiceIndex; }
                    }
                }
                // v42.15: generous analytic gizmo pick (axes + yaw ring) that wins over the speaker box
                if (gizmoOn && selectedIndex >= 0 && gizmoRoot != null)
                {
                    int ag = AnalyticGizmoHit(ray, gizmoRoot.transform.position);
                    if (ag >= 0) hitGizmo = ag;
                }
                if (hitGizmo >= 0 && gizmoDragAxis < 0) hitIndex = -1;
            }
            if (gizmoHoverAxis != hitGizmo) { gizmoHoverAxis = hitGizmo; }

            // v41.8: hovering / clicking a locked ADM object channel explains why it cannot move
            if (hitIndex < 0 && hitObjIndex >= 0 && !SettingsStore.Current.admObjectOffsetDrag)
            {
                if (lastObjHover != hitObjIndex)
                {
                    lastObjHover = hitObjIndex;
                    if (ui != null) ui.ShowPlacementHint("ADM 对象声道由全景声元数据驱动，不可拖动");
                    Debug.Log("[ST][Place] locked ADM object: " + engine.voices[hitObjIndex].info.name);
                }
                if (ui != null) ui.ShowToast("ADM 对象声道由全景声元数据驱动，不可拖动", 0.35f);
                if (Input.GetMouseButtonDown(0) && !overUi && Time.unscaledTime - lastObjHintTime > 0.5f)
                {
                    lastObjHintTime = Time.unscaledTime;
                    if (ui != null) ui.ShowToast("ADM 对象声道由全景声元数据驱动，不可拖动", 2.5f);
                    Debug.Log("[ST][Place] blocked drag (ADM object): " + engine.voices[hitObjIndex].info.name);
                }
            }
            else if (lastObjHover >= 0 && hitIndex < 0)
            {
                lastObjHover = -1;
                if (ui != null && !string.IsNullOrEmpty(placeHintDefault)) ui.ShowPlacementHint(placeHintDefault);
            }

            if (draggingIndex < 0 && hitIndex != hoverIndex)
            {
                hoverIndex = hitIndex;
                ApplyHighlight(hoverIndex);
                if (hoverIndex >= 0)
                    Debug.Log("[ST][Place] hover " + engine.voices[hoverIndex].info.name);
            }

            if (gizmoDragAxis >= 0)
            {
                if (Input.GetMouseButton(0)) UpdateGizmoDrag(ray);
                if (Input.GetMouseButtonUp(0)) EndGizmoDrag(true);
                return;
            }
            if (gizmoOn && hitGizmo >= 0 && Input.GetMouseButtonDown(0) && selectedIndex >= 0)
            {
                BeginGizmoDrag(hitGizmo, ray);
                return;
            }

            if (draggingIndex < 0 && Input.GetMouseButtonDown(0) && hoverIndex >= 0 && !overUi)
            {
                BeginDrag(hoverIndex, ray.origin, ray.direction, hit.point, useCam);
            }
            else if (draggingIndex >= 0)
            {
                if (Input.GetMouseButton(0)) UpdateDrag(ray.origin, ray.direction);
                if (Input.GetMouseButtonUp(0)) EndDrag(true);
            }
        }

        // ------------------------------------------------------------ v42.15 analytic gizmo picking
        static float RaySegDist(Ray ray, Vector3 a, Vector3 b)
        {
            Vector3 u = ray.direction.normalized;
            Vector3 v = b - a;
            Vector3 w = a - ray.origin;
            float aa = Vector3.Dot(u, u), bb = Vector3.Dot(u, v), cc = Vector3.Dot(v, v);
            float dd = Vector3.Dot(u, w), ee = Vector3.Dot(v, w);
            float den = aa * cc - bb * bb;
            float tc = den < 1e-6f ? (bb > 1e-6f ? dd / bb : 0f) : (aa * ee - bb * dd) / den;
            tc = Mathf.Clamp01(tc);
            float sc = Mathf.Max(0f, Vector3.Dot(u, a + v * tc - ray.origin) / aa);
            return (ray.origin + u * sc - (a + v * tc)).magnitude;
        }

        // generous hit test: 3 axes (0.40m) + yaw ring (r=0.46 in XZ). Returns axis 0/1/2, 3=ring, -1=miss.
        int AnalyticGizmoHit(Ray ray, Vector3 c)
        {
            float bestT = float.MaxValue;
            int best = -1;
            Vector3[] dirs = { Vector3.right, Vector3.up, Vector3.forward };
            for (int a = 0; a < 3; a++)
            {
                Vector3 p0 = c;
                Vector3 p1 = c + dirs[a] * 0.40f;
                if (RaySegDist(ray, p0, p1) < 0.075f)
                {
                    float t = Vector3.Dot(ray.origin - c, ray.direction.normalized);
                    if (t > 0f && t < bestT) { bestT = t; best = a; }
                }
            }
            if (best >= 0) return best;
            {
                Vector3 up = Vector3.up;
                Vector3 fwd = gizmoPitchFwd;
                if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
                fwd = new Vector3(fwd.x, 0f, fwd.z).normalized;
                Vector3 n = Vector3.Cross(up, fwd);
                float dn = Vector3.Dot(ray.direction, n);
                if (Mathf.Abs(dn) > 1e-5f)
                {
                    float t = Vector3.Dot(c - ray.origin, n) / dn;
                    if (t > 0.01f)
                    {
                        Vector3 p = ray.origin + ray.direction * t;
                        float r = (p - c).magnitude;
                        if (Mathf.Abs(r - 0.46f) < 0.085f) return 4;
                    }
                }
            }
            float dy = ray.direction.y;
            if (Mathf.Abs(dy) > 1e-5f)
            {
                float t = (c.y - ray.origin.y) / dy;
                if (t > 0.01f)
                {
                    Vector3 p = ray.origin + ray.direction * t;
                    float r = new Vector2(p.x - c.x, p.z - c.z).magnitude;
                    if (Mathf.Abs(r - 0.46f) < 0.085f) return 3;
                }
            }
            return -1;
        }

        // ------------------------------------------------------------ v40.2 precision gizmo
        public void ToggleGizmo()
        {
            if (!Active) return;
            if (gizmoOn) { HideGizmo(); return; }
            int idx = selectedIndex >= 0 ? selectedIndex : hoverIndex;
            if (idx < 0)
            {
                if (ui != null) ui.ShowPlacementHint("先左键点击或拖动一个音箱选中，再按 " + KeyBindings.NameOf("gizmo") + " 显示三轴手柄");
                Debug.Log("[ST][Place] gizmo: nothing selected");
                return;
            }
            selectedIndex = idx;
            ShowGizmo(idx);
        }

        void ShowGizmo(int idx)
        {
            HideGizmo();
            if (idx < 0 || idx >= engine.voices.Count) return;
            AudioEngine.Voice v = engine.voices[idx];
            if (v.go == null) return;
            gizmoOn = true;
            gizmoRoot = new GameObject("PlaceGizmo");
            gizmoObjects.Clear();

            Material mx = GizmoMat(new Color(1f, 0.25f, 0.25f, 1f));
            Material my = GizmoMat(new Color(0.35f, 1f, 0.35f, 1f));
            Material mz = GizmoMat(new Color(0.35f, 0.55f, 1f, 1f));
            Color[] cols = { new Color(1f, 0.25f, 0.25f), new Color(0.35f, 1f, 0.35f), new Color(0.35f, 0.55f, 1f) };
            Material[] mats = { mx, my, mz };
            Vector3[] dirs = { Vector3.right, Vector3.up, Vector3.forward };

            for (int a = 0; a < 3; a++)
            {
                var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                shaft.name = "GizmoAxis" + a;
                shaft.transform.SetParent(gizmoRoot.transform, false);
                shaft.transform.localScale = new Vector3(0.035f, 0.14f, 0.035f);
                shaft.transform.localPosition = dirs[a] * 0.20f;
                if (a == 0) shaft.transform.localRotation = Quaternion.Euler(0f, 0f, -90f);
                else if (a == 2) shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                var sr = shaft.GetComponent<Renderer>(); sr.sharedMaterial = mats[a]; sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; sr.receiveShadows = false;
                Object.Destroy(shaft.GetComponent<Collider>());
                var tip = GameObject.CreatePrimitive(PrimitiveType.Cube);
                tip.name = "GizmoTip" + a;
                tip.transform.SetParent(gizmoRoot.transform, false);
                tip.transform.localScale = new Vector3(0.075f, 0.075f, 0.075f);
                tip.transform.localPosition = dirs[a] * 0.36f;
                var tr = tip.GetComponent<Renderer>(); tr.sharedMaterial = mats[a]; tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; tr.receiveShadows = false;
                Object.Destroy(tip.GetComponent<Collider>());
                var hit = new GameObject("GizmoHit" + a);
                hit.transform.SetParent(gizmoRoot.transform, false);
                hit.transform.localPosition = dirs[a] * 0.24f;
                var bc = hit.AddComponent<BoxCollider>();
                bc.size = a == 0 ? new Vector3(0.42f, 0.16f, 0.16f) : a == 1 ? new Vector3(0.16f, 0.42f, 0.16f) : new Vector3(0.16f, 0.16f, 0.42f);
                var gh = hit.AddComponent<GizmoHandle>();
                gh.voiceIndex = idx; gh.axis = a;
                gizmoObjects.Add(shaft); gizmoObjects.Add(tip); gizmoObjects.Add(hit);
            }

            // yaw rotation ring + 4 invisible handles
            const float R = 0.46f;
            var ringGo = new GameObject("GizmoRing");
            ringGo.transform.SetParent(gizmoRoot.transform, false);
            gizmoRing = ringGo.AddComponent<LineRenderer>();
            gizmoRing.useWorldSpace = false;
            gizmoRing.loop = true;
            gizmoRing.positionCount = 48;
            gizmoRing.startWidth = 0.018f;
            gizmoRing.endWidth = 0.018f;
            var rm = new Material(Shader.Find("Sprites/Default"));
            rm.color = new Color(1f, 0.72f, 0.25f, 1f);
            gizmoRing.sharedMaterial = rm;
            gizmoRing.startColor = new Color(1f, 0.72f, 0.25f, 1f);
            gizmoRing.endColor = new Color(1f, 0.72f, 0.25f, 1f);
            gizmoRing.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            for (int i = 0; i < 48; i++)
            {
                float t = i / 48f * Mathf.PI * 2f;
                gizmoRing.SetPosition(i, new Vector3(Mathf.Cos(t) * R, 0f, Mathf.Sin(t) * R));
            }
            gizmoObjects.Add(ringGo);
            // v42.15: 8 bigger hit boxes around the ring (physical fallback; analytic pick is primary)
            for (int i = 0; i < 8; i++)
            {
                float t = i / 8f * Mathf.PI * 2f;
                var hit = new GameObject("GizmoRotHit" + i);
                hit.transform.SetParent(gizmoRoot.transform, false);
                hit.transform.localPosition = new Vector3(Mathf.Cos(t) * R, 0f, Mathf.Sin(t) * R);
                var bc = hit.AddComponent<BoxCollider>();
                bc.size = new Vector3(0.24f, 0.24f, 0.24f);
                var gh = hit.AddComponent<GizmoHandle>();
                gh.voiceIndex = idx; gh.axis = 3;
                gizmoObjects.Add(hit);
            }

            // v42.16: vertical pitch ring (in the plane of the speaker's forward / up)
            {
                var vis0 = v.go.GetComponentInChildren<SpeakerVisual>(true);
                float yaw0 = vis0 != null ? vis0.yawOffset : 0f;
                // v42.18: horizontal aim (works for overhead speakers too; pitch axis = cross(up, fwdH))
                Vector3 fwd = vis0 != null ? vis0.manualFwdH : Vector3.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
                fwd.Normalize();
                gizmoPitchFwd = fwd;
                // v42.17: pitch ring lives under a yaw-rotated pivot so it follows the yaw ring
                float yawBase = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                gizmoPitchYawBase = yawBase;
                var pgo = new GameObject("GizmoPitchRing");
                pgo.transform.localRotation = Quaternion.Euler(0f, yawBase, 0f);
                Vector3 fwdL = Vector3.forward;
                pgo.transform.SetParent(gizmoRoot.transform, false);
                gizmoPitchRing = pgo.AddComponent<LineRenderer>();
                gizmoPitchRing.useWorldSpace = false;
                gizmoPitchRing.loop = true;
                gizmoPitchRing.positionCount = 48;
                gizmoPitchRing.startWidth = 0.016f;
                gizmoPitchRing.endWidth = 0.016f;
                var pm = new Material(Shader.Find("Sprites/Default"));
                Color pc = new Color(0.35f, 0.85f, 1f, 1f);
                pm.color = pc;
                gizmoPitchRing.sharedMaterial = pm;
                gizmoPitchRing.startColor = pc; gizmoPitchRing.endColor = pc;
                gizmoPitchRing.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                for (int i = 0; i < 48; i++)
                {
                    float t = i / 48f * Mathf.PI * 2f;
                    Vector3 q = (Vector3.up * Mathf.Cos(t) + fwdL * Mathf.Sin(t)) * R;
                    gizmoPitchRing.SetPosition(i, q);
                }
                gizmoObjects.Add(pgo);
                for (int i = 0; i < 8; i++)
                {
                    float t = i / 8f * Mathf.PI * 2f;
                    var hit = new GameObject("GizmoPitchHit" + i);
                    hit.transform.SetParent(pgo.transform, false);
                    hit.transform.localPosition = (Vector3.up * Mathf.Cos(t) + fwdL * Mathf.Sin(t)) * R;
                    var bc = hit.AddComponent<BoxCollider>();
                    bc.size = new Vector3(0.22f, 0.22f, 0.22f);
                    var gh = hit.AddComponent<GizmoHandle>();
                    gh.voiceIndex = idx; gh.axis = 4;
                    gizmoObjects.Add(hit);
                }
            }

            gizmoRoot.transform.position = v.go.transform.position;
            UpdateGizmoHint(idx);
            Debug.Log(string.Format("[ST][Place] gizmo ON selected={0} ({1}) world=({2:F3},{3:F3},{4:F3})",
                idx, v.info.name, v.go.transform.position.x, v.go.transform.position.y, v.go.transform.position.z));
        }

        static Material GizmoMat(Color c)
        {
            Shader sh = Shader.Find("Unlit/Color");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh);
            m.color = c;
            return m;
        }

        void HideGizmo()
        {
            if (gizmoRoot != null) Object.Destroy(gizmoRoot);
            gizmoRoot = null;
            gizmoRing = null;
            gizmoPitchRing = null;
            gizmoObjects.Clear();
            gizmoOn = false;
            gizmoDragAxis = -1;
            gizmoHoverAxis = -1;
            if (Active && ui != null) ui.ShowPlacementHint("摆位模式: 左键拖动音箱 · 右键转视角 · WASD 走动 · " + KeyBindings.NameOf("gizmo") + " 三轴手柄 · P/ESC 退出");
        }

        void UpdateGizmoHint(int idx)
        {
            if (ui == null || idx < 0 || idx >= engine.voices.Count) return;
            AudioEngine.Voice v = engine.voices[idx];
            var vis = v.go != null ? v.go.GetComponentInChildren<SpeakerVisual>(true) : null;
            float yaw = vis != null ? vis.yawOffset : 0f;
            float pitch = vis != null ? vis.pitchOffset : 0f;
            ui.ShowPlacementHint(string.Format("{0}: X={1:F3} Y={2:F3} Z={3:F3} · YAW={4:F1}° PITCH={5:F1}° · 拖箭头移动(1cm) · 黄环水平 · 蓝环俯仰 · Shift=精密 · {6} 关闭",
                v.info.name, v.info.position.x, v.info.position.y, v.info.position.z, yaw, pitch, KeyBindings.NameOf("gizmo")));
        }

        void BeginGizmoDrag(int axis, Ray ray)
        {
            if (selectedIndex < 0 || selectedIndex >= engine.voices.Count) return;
            AudioEngine.Voice v = engine.voices[selectedIndex];
            Vector3 center = v.go != null ? v.go.transform.position : EnginePos(v);
            gizmoDragVoice = selectedIndex;
            gizmoDragAxis = axis;
            gizmoDragStartBase = v.info.position;
            gizmoDragCenter = center;
            if (axis <= 2)
            {
                gizmoDragAxisDir = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
                float t;
                if (!ClosestT(ray, center, gizmoDragAxisDir, out t)) { gizmoDragAxis = -1; return; }
                gizmoDragStartT = t;
                Debug.Log("[ST][Place] gizmo drag axis=" + axis + " " + v.info.name);
            }
            else if (axis == 4)
            {
                var vis = v.go != null ? v.go.GetComponentInChildren<SpeakerVisual>(true) : null;
                gizmoDragStartPitch = vis != null ? vis.pitchOffset : 0f;
                Plane pl = new Plane(PitchRingNormal(), center);
                float d;
                if (!pl.Raycast(ray, out d)) { gizmoDragAxis = -1; return; }
                Vector3 p = ray.GetPoint(d) - center;
                gizmoDragStartAngleP = PitchAngle(p);
                Debug.Log("[ST][Place] gizmo drag pitch " + v.info.name + " start=" + gizmoDragStartPitch.ToString("F1"));
            }
            else
            {
                var vis = v.go != null ? v.go.GetComponentInChildren<SpeakerVisual>(true) : null;
                gizmoDragStartYaw = vis != null ? vis.yawOffset : 0f;
                Plane pl = new Plane(Vector3.up, center);
                float d;
                if (!pl.Raycast(ray, out d)) { gizmoDragAxis = -1; return; }
                Vector3 p = ray.GetPoint(d) - center;
                gizmoDragStartAngle = Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg;
                Debug.Log("[ST][Place] gizmo drag yaw " + v.info.name + " start=" + gizmoDragStartYaw.ToString("F1"));
            }
        }

        Vector3 PitchFwd() { Vector3 f = gizmoPitchFwd; f.y = 0f; if (f.sqrMagnitude < 0.001f) f = Vector3.forward; return f.normalized; }
        Vector3 PitchRingNormal() { return Vector3.Cross(Vector3.up, PitchFwd()).normalized; }
        float PitchAngle(Vector3 q) { return Mathf.Atan2(Vector3.Dot(q, -Vector3.up), Vector3.Dot(q, PitchFwd())) * Mathf.Rad2Deg; }

        static bool ClosestT(Ray ray, Vector3 linePoint, Vector3 lineDir, out float t)
        {
            Vector3 w0 = linePoint - ray.origin;
            float a = Vector3.Dot(lineDir, lineDir);
            float b = Vector3.Dot(lineDir, ray.direction);
            float c = Vector3.Dot(ray.direction, ray.direction);
            float d0 = Vector3.Dot(lineDir, w0);
            float e = Vector3.Dot(ray.direction, w0);
            float denom = a * c - b * b;
            if (Mathf.Abs(denom) < 1e-7f) { t = 0f; return false; }
            t = (b * e - c * d0) / denom;
            return true;
        }

        void UpdateGizmoDrag(Ray ray)
        {
            if (gizmoDragVoice < 0 || gizmoDragVoice >= engine.voices.Count) return;
            AudioEngine.Voice v = engine.voices[gizmoDragVoice];
            bool fine = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (gizmoDragAxis <= 2)
            {
                float t;
                if (!ClosestT(ray, gizmoDragCenter, gizmoDragAxisDir, out t)) return;
                float step = fine ? 0.001f : 0.01f;
                float delta = Mathf.Round((t - gizmoDragStartT) / step) * step;
                Vector3 worldTarget = gizmoDragCenter + gizmoDragAxisDir * delta;
                Vector3 basePos;
                if (v.info.isLfe) basePos = worldTarget;
                else
                {
                    float rs = Mathf.Max(0.01f, engine.rangeScale);
                    basePos = AudioEngine.ListenerReference + (worldTarget - AudioEngine.ListenerReference) / rs;
                }
                basePos = PlaceBounds.ClampBase(basePos, engine.rangeScale);
                engine.MoveSpeaker(gizmoDragVoice, basePos, false);
            }
            else if (gizmoDragAxis == 4)
            {
                Plane pl = new Plane(PitchRingNormal(), gizmoDragCenter);
                float d;
                if (!pl.Raycast(ray, out d)) return;
                Vector3 p = ray.GetPoint(d) - gizmoDragCenter;
                float ang = PitchAngle(p);
                float delta = Mathf.DeltaAngle(gizmoDragStartAngleP, ang);
                float step = fine ? 0.1f : 1f;
                float pitch = Mathf.Round((gizmoDragStartPitch + delta) / step) * step;
                pitch = Mathf.Clamp(pitch, -89f, 89f);
                var vis = v.go != null ? v.go.GetComponentInChildren<SpeakerVisual>(true) : null;
                if (vis != null) vis.pitchOffset = pitch;
                engine.ApplySourceDirectivity();
            }
            else
            {
                Plane pl = new Plane(Vector3.up, gizmoDragCenter);
                float d;
                if (!pl.Raycast(ray, out d)) return;
                Vector3 p = ray.GetPoint(d) - gizmoDragCenter;
                float ang = Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg;
                float delta = Mathf.DeltaAngle(gizmoDragStartAngle, ang);
                float step = fine ? 0.1f : 1f;
                float yaw = Mathf.Round((gizmoDragStartYaw + delta) / step) * step;
                yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, yaw), -180f, 180f);
                var vis = v.go != null ? v.go.GetComponentInChildren<SpeakerVisual>(true) : null;
                if (vis != null) vis.yawOffset = yaw;
                engine.ApplySourceDirectivity();
            }
            if (gizmoRoot != null && v.go != null) gizmoRoot.transform.position = v.go.transform.position;
            UpdateGizmoHint(gizmoDragVoice);
        }

        void EndGizmoDrag(bool commit)
        {
            if (gizmoDragAxis < 0) return;
            int idx = gizmoDragVoice;
            int axis = gizmoDragAxis;
            gizmoDragAxis = -1;
            gizmoDragVoice = -1;
            if (!commit || idx < 0 || idx >= engine.voices.Count) return;
            AudioEngine.Voice v = engine.voices[idx];
            if (axis <= 2)
            {
                SpeakerPlacement.Save(v.info.name, v.info.position);
                engine.MoveSpeaker(idx, v.info.position, true);
                SettingsStore.MarkDirty();
                Debug.Log(string.Format("[ST][Place] gizmo moved {0}: base=({1:F3},{2:F3},{3:F3}) saved=1",
                    v.info.name, v.info.position.x, v.info.position.y, v.info.position.z));
            }
            else
            {
                var vis = v.go != null ? v.go.GetComponentInChildren<SpeakerVisual>(true) : null;
                float yaw = vis != null ? vis.yawOffset : 0f;
                float pitch = vis != null ? vis.pitchOffset : 0f;
                SpeakerPlacement.SaveRot(v.info.name, yaw, pitch);
                SettingsStore.Save(true);
                engine.ApplySourceDirectivity();
                Debug.Log(string.Format("[ST][Place] gizmo rotated {0}: yaw={1:F1} pitch={2:F1} saved=1", v.info.name, yaw, pitch));
            }
            UpdateGizmoHint(idx);
        }

        void BeginDrag(int idx, Vector3 origin, Vector3 dir, Vector3 hitPoint, Camera useCam = null)
        {
            draggingIndex = idx;
            dragIndex = idx;
            AudioEngine.Voice v = engine.voices[idx];
            dragStartBase = v.info.position;
            Vector3 world = v.go != null ? v.go.transform.position : EnginePos(v);
            dragStartWorld = world;
            dragIsObject = v.isObject;
            dragStartOffset = v.isObject ? v.admOffset : Vector3.zero;
            Camera planeCam = useCam != null ? useCam : cam;
            dragPlane = new Plane(-planeCam.transform.forward, world);
            dragOffset = hitPoint - world;
            ApplyHighlight(hoverIndex);
            Debug.Log(string.Format("[ST][Place] drag start: {0} ({1}) world=({2:F2},{3:F2},{4:F2})",
                idx, v.info.name, world.x, world.y, world.z));
        }

        Vector3 EnginePos(AudioEngine.Voice v)
        {
            if (v.info.isLfe) return v.info.position;
            return AudioEngine.ListenerReference + (v.info.position - AudioEngine.ListenerReference) * engine.rangeScale;
        }

        void UpdateDrag(Vector3 origin, Vector3 dir)
        {
            float dist;
            if (!dragPlane.Raycast(new Ray(origin, dir), out dist)) return;
            Vector3 target = origin + dir * dist - dragOffset;
            target = PlaceBounds.ClampWorld(target);

            AudioEngine.Voice v = engine.voices[draggingIndex];
            if (dragIsObject)
            {
                // v41.12: experimental manual offset relative to the ADM keyframe trajectory
                Vector3 delta = target - dragStartWorld;
                float admRs = Mathf.Max(0.01f, engine.rangeScale);
                v.admOffset = dragStartOffset + delta / admRs;
                v.admOffset.x = Mathf.Clamp(v.admOffset.x, -4f, 4f);
                v.admOffset.y = Mathf.Clamp(v.admOffset.y, -4f, 4f);
                v.admOffset.z = Mathf.Clamp(v.admOffset.z, -4f, 4f);
                if (engine.hasObjectVoices) engine.UpdateObjectPositions(engine.CurrentTime);
                return;
            }
            Vector3 basePos;
            if (v.info.isLfe) basePos = target;
            else
            {
                float rs = Mathf.Max(0.01f, engine.rangeScale);
                basePos = AudioEngine.ListenerReference + (target - AudioEngine.ListenerReference) / rs;
            }
            engine.MoveSpeaker(draggingIndex, basePos, false);
        }

        bool v_infoMovable(int idx)
        {
            if (idx < 0 || idx >= engine.voices.Count) return false;
            AudioEngine.Voice v = engine.voices[idx];
            return !(v.isObject && !SettingsStore.Current.admObjectOffsetDrag);
        }

        void EndDrag(bool commit)
        {
            if (draggingIndex < 0) return;
            int idx = draggingIndex;
            draggingIndex = -1;
            dragIndex = -1;
            if (idx < 0 || idx >= engine.voices.Count) return;
            if (commit)
            {
                selectedIndex = idx;
                // v42.14: selecting a speaker shows the XYZ / yaw gizmo + readout automatically
                if (v_infoMovable(idx)) ShowGizmo(idx);
            }
            AudioEngine.Voice v = engine.voices[idx];
            if (commit)
            {
                if (v.isObject)
                {
                    SpeakerPlacement.SaveAdmOffset(v.info.name, v.admOffset);
                    SettingsStore.Save(true);
                    Debug.Log(string.Format("[ST][Place] released ADM object {0}: offset=({1:F2},{2:F2},{3:F2}) saved=1",
                        v.info.name, v.admOffset.x, v.admOffset.y, v.admOffset.z));
                }
                else
                {
                    SpeakerPlacement.Save(v.info.name, v.info.position);
                    engine.MoveSpeaker(idx, v.info.position, true);
                    SettingsStore.MarkDirty();
                    Debug.Log(string.Format("[ST][Place] released {0}: base=({1:F2},{2:F2},{3:F3}) saved=1",
                        v.info.name, v.info.position.x, v.info.position.y, v.info.position.z));
                }
            }
            ApplyHighlight(hoverIndex);
        }

        void OnDisable()
        {
            if (Active) Exit();
        }
    }
}
