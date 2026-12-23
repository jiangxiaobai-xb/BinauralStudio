using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SpatialTheater
{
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
            if (n > 0) SettingsStore.MarkDirty();
            AudioEngine eng = AudioEngine.Instance;
            if (eng != null) eng.ResetSpeakerPositions();
            PlacementController plc = Object.FindObjectOfType<PlacementController>();
            if (plc != null && plc.Active) plc.Exit();
            Debug.Log("[ST][Place] reset to defaults: reason=" + reason + " clearedOverrides=" + n);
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

        public bool Active { get; private set; }
        public int hoverIndex = -1;
        public int dragIndex = -1;

        int draggingIndex = -1;
        Vector3 dragOffset;
        Plane dragPlane;
        Vector3 dragStartBase;
        bool hidWasOff;
        readonly Dictionary<int, Renderer> boxRenderers = new Dictionary<int, Renderer>();
        readonly Dictionary<int, TextMesh> labels = new Dictionary<int, TextMesh>();
        MaterialPropertyBlock mpb;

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
            if (OceanScene.Instance != null && OceanScene.Instance.isOcean)
            {
                Debug.LogWarning("[ST][Place] refused: scene=ocean (switch to theater/window first)");
                if (ui != null) ui.ShowPlacementHint("海边场景不可摆位，请切回影院/落地窗场景");
                return false;
            }
            if (engine.followCamera)
            {
                engine.SetFollowCamera(false);
                if (ui != null) ui.RefreshFollowUI();
                Debug.Log("[ST][Place] follow-camera was ON -> turned OFF for placement");
            }
            if (cam == null && Camera.main != null) cam = Camera.main;
            if (cam == null) return false;

            Active = true;
            hidWasOff = !SettingsStore.Current.speakerVisible;
            if (hidWasOff)
            {
                // temporarily force-show speaker boxes (setting itself is not changed)
                var list = FindObjectsOfType<SpeakerVisual>(true);
                for (int i = 0; i < list.Length; i++) list[i].SetVisible(true);
            }
            CollectVisuals();
            ApplyHighlight(-1);
            if (rig != null) rig.suspended = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (ui != null)
            {
                ui.SetPlacementUI(true);
                ui.ShowPlacementHint("摆位模式: 左键拖动音箱 · 右键拖转视角 · WASD 走动 · P/ESC 退出");
            }
            Debug.Log(string.Format("[ST][Place] enter: speakers={0} range={1:0.00}x visualsForced={2} cursor=unlocked",
                engine.voices.Count, engine.rangeScale, hidWasOff));
            return true;
        }

        public void Exit()
        {
            if (!Active) return;
            EndDrag(false);
            Active = false;
            hoverIndex = -1;
            ClearHighlight();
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
            if (OceanScene.Instance != null && OceanScene.Instance.isOcean) { Exit(); return; }
            if (engine.followCamera) { Exit(); return; }
            if (cam == null) { cam = Camera.main; if (cam == null) return; }

            if (Input.GetKeyDown(KeyCode.Escape) && (ui == null || !ui.BrowserOpen))
            {
                Debug.Log("[ST][Place] ESC -> exit placement");
                Exit();
                return;
            }

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            Ray ray = cam.ScreenPointToRay(Input.mousePosition);
            int hitIndex = -1;
            RaycastHit hit = default(RaycastHit);
            if (!overUi && Physics.Raycast(ray, out hit, 40f))
            {
                var h = hit.collider.GetComponent<SpeakerHandle>();
                if (h != null && h.voiceIndex >= 0 && h.voiceIndex < engine.voices.Count) hitIndex = h.voiceIndex;
            }

            if (draggingIndex < 0 && hitIndex != hoverIndex)
            {
                hoverIndex = hitIndex;
                ApplyHighlight(hoverIndex);
                if (hoverIndex >= 0)
                    Debug.Log("[ST][Place] hover " + engine.voices[hoverIndex].info.name);
            }

            if (draggingIndex < 0 && Input.GetMouseButtonDown(0) && hoverIndex >= 0 && !overUi)
            {
                BeginDrag(hoverIndex, ray.origin, ray.direction, hit.point);
            }
            else if (draggingIndex >= 0)
            {
                if (Input.GetMouseButton(0)) UpdateDrag(ray.origin, ray.direction);
                if (Input.GetMouseButtonUp(0)) EndDrag(true);
            }
        }

        void BeginDrag(int idx, Vector3 origin, Vector3 dir, Vector3 hitPoint)
        {
            draggingIndex = idx;
            dragIndex = idx;
            AudioEngine.Voice v = engine.voices[idx];
            dragStartBase = v.info.position;
            Vector3 world = v.go != null ? v.go.transform.position : EnginePos(v);
            dragPlane = new Plane(-cam.transform.forward, world);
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
            target.x = Mathf.Clamp(target.x, -RoomBuilder.Width * 0.5f + 0.3f, RoomBuilder.Width * 0.5f - 0.3f);
            target.y = Mathf.Clamp(target.y, 0.25f, RoomBuilder.Height - 0.2f);
            target.z = Mathf.Clamp(target.z, RoomBuilder.BackZ + 0.5f, RoomBuilder.FrontZ - 0.2f);

            AudioEngine.Voice v = engine.voices[draggingIndex];
            Vector3 basePos;
            if (v.info.isLfe) basePos = target;
            else
            {
                float rs = Mathf.Max(0.01f, engine.rangeScale);
                basePos = AudioEngine.ListenerReference + (target - AudioEngine.ListenerReference) / rs;
            }
            engine.MoveSpeaker(draggingIndex, basePos, false);
        }

        void EndDrag(bool commit)
        {
            if (draggingIndex < 0) return;
            int idx = draggingIndex;
            draggingIndex = -1;
            dragIndex = -1;
            if (idx < 0 || idx >= engine.voices.Count) return;
            AudioEngine.Voice v = engine.voices[idx];
            if (commit)
            {
                SpeakerPlacement.Save(v.info.name, v.info.position);
                engine.MoveSpeaker(idx, v.info.position, true);
                SettingsStore.MarkDirty();
                Debug.Log(string.Format("[ST][Place] released {0}: base=({1:F2},{2:F2},{3:F3}) saved=1",
                    v.info.name, v.info.position.x, v.info.position.y, v.info.position.z));
            }
            ApplyHighlight(hoverIndex);
        }

        void OnDisable()
        {
            if (Active) Exit();
        }
    }
}
