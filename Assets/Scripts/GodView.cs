using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v41.26 (experimental): god-view observer camera for the theater room.
    /// Two cameras only: the original ground camera (DesktopRig, always the audio listener)
    /// and this overhead observer camera. Press G to toggle.
    /// In god view: WASD move + Space/Ctrl up/down + RMB look controls the god camera;
    /// Shift + WASD/Space/Ctrl moves the ground camera position (rotation is NOT changed).
    /// Walls become semi-transparent (the wall facing the god camera is fully transparent),
    /// the ceiling hides, and a small marker shows the ground camera / listening position.
    /// Audio keeps following the ground camera (the AudioListener stays on DesktopRig).
    /// </summary>
    public class GodView : MonoBehaviour
    {
        public DesktopRig rig;
        public bool active = false;
        public GodRayTrace rayTrace;   // v42.26: experimental reflection ray visualisation
        public GodFieldMap fieldMap;   // v42.31: experimental sound field heat map
        public Transform Cam { get { return cam != null ? cam.transform : null; } }

        Camera cam;
        Transform room;
        Renderer[] walls;
        Renderer ceiling;
        Material[] origWallMats;
        Material semiMat;
        bool[] wallHidden;

        GameObject marker;
        PlacementController placement;
        bool groundDrag = false;
        bool blockerDrag = false;   // v42.31: dragging the virtual field blocker
        Plane blockerDragPlane;
        Vector3 blockerDragOffset;
        bool blockerHover = false;
        bool markerHover = false;
        Plane groundDragPlane;
        Vector3 groundDragStartHit;
        Vector3 groundDragStartRigPos;
        float yaw, pitch;
        float baseSpeed = 4.0f;
        // v42.25: keep the god camera pose for the whole app run (reset only on restart)
        Vector3 savedPos;
        float savedYaw, savedPitch;
        bool hasSavedPose;
        float lookSens = 0.16f;
        float lastReenter = -10f;   // v42.30: guard against placement exit loops while in god view
        // v42.20: look sensitivity comes from settings (editable in the keybindings tab)
        float LookSens { get { float v = SettingsStore.Current.godViewSens; return v > 0.001f ? v : 0.16f; } }

        public void Build(DesktopRig desktopRig, Transform roomRoot)
        {
            rig = desktopRig;
            room = roomRoot;

            var go = new GameObject("GodCamera");
            go.transform.SetParent(transform, false);
            cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.02f, 0.03f, 1f);
            cam.fieldOfView = 55f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 100f;
            cam.enabled = false;

            // semi-transparent cardboard-like wall material
            var sh = Shader.Find("Standard");
            semiMat = new Material(sh);
            semiMat.color = new Color(0.80f, 0.71f, 0.57f, 0.20f);
            semiMat.SetFloat("_Mode", 3f); // Transparent
            semiMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            semiMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            semiMat.SetInt("_ZWrite", 0);
            semiMat.DisableKeyword("_ALPHATEST_ON");
            semiMat.EnableKeyword("_ALPHABLEND_ON");
            semiMat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            semiMat.renderQueue = 3000;
            semiMat.SetFloat("_Cull", 0f); // double sided so the far walls are visible from outside

            if (room != null)
            {
                Transform[] wt = {
                    room.Find("WallLeft"), room.Find("WallRight"),
                    room.Find("WallFront"), room.Find("WallBack")
                };
                var list = new System.Collections.Generic.List<Renderer>();
                foreach (var t in wt) if (t != null) list.Add(t.GetComponent<Renderer>());
                walls = list.ToArray();
                wallHidden = new bool[walls.Length];
                origWallMats = new Material[walls.Length];
                for (int i = 0; i < walls.Length; i++)
                    origWallMats[i] = walls[i] != null ? walls[i].sharedMaterial : null;
                var ct = room.Find("Ceiling");
                if (ct != null) ceiling = ct.GetComponent<Renderer>();
            }

            // ground camera marker (only visible in god view)
            marker = new GameObject("GroundCamMarker");
            marker.transform.SetParent(transform, false);
            var sph = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sph.name = "MarkBody";
            sph.transform.SetParent(marker.transform, false);
            sph.transform.localScale = Vector3.one * 0.22f;
            sph.AddComponent<GroundCamHandle>();
            var mr = sph.GetComponent<Renderer>();
            var mMat = new Material(Shader.Find("Standard"));
            mMat.color = new Color(0.20f, 0.85f, 1f, 1f);
            mMat.EnableKeyword("_EMISSION");
            mMat.SetColor("_EmissionColor", new Color(0.1f, 0.5f, 0.7f));
            mr.sharedMaterial = mMat;
            var cone = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cone.name = "MarkDir";
            cone.transform.SetParent(marker.transform, false);
            cone.transform.localPosition = new Vector3(0f, 0f, 0.24f);
            cone.transform.localScale = new Vector3(0.07f, 0.07f, 0.34f);
            var c2 = cone.GetComponent<Collider>(); if (c2 != null) Destroy(c2);
            var cr = cone.GetComponent<Renderer>();
            cr.sharedMaterial = mMat;
            marker.SetActive(false);
        }

        void SetWalls(bool god)
        {
            if (walls != null)
                for (int i = 0; i < walls.Length; i++)
                {
                    if (walls[i] == null) continue;
                    walls[i].sharedMaterial = god ? semiMat : origWallMats[i];
                    walls[i].enabled = !god || !wallHidden[i];
                }
            if (ceiling != null) ceiling.enabled = !god;
        }

        public void SetActive(bool on)
        {
            if (active == on) return;
            active = on;
            if (active)
            {
                if (hasSavedPose)
                {
                    // v42.25: restore the last pose (position + look) from this run
                    cam.transform.position = savedPos;
                    yaw = savedYaw;
                    pitch = savedPitch;
                }
                else
                {
                    // default overview pose (first time only)
                    Vector3 center = new Vector3(0f, 0.9f, (RoomBuilder.FrontZ + RoomBuilder.BackZ) * 0.5f);
                    cam.transform.position = new Vector3(0f, 8.4f, RoomBuilder.BackZ - 5.2f);
                    Vector3 dir = (center - cam.transform.position).normalized;
                    cam.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                    yaw = cam.transform.eulerAngles.y;
                    pitch = cam.transform.eulerAngles.x; if (pitch > 180f) pitch -= 360f;
                    savedPos = cam.transform.position;
                    savedYaw = yaw;
                    savedPitch = pitch;
                    hasSavedPose = true;
                }
                if (rig != null)
                {
                    rig.inputDisabled = true;
                    if (rig.cam != null) rig.cam.enabled = false;
                    rig.SetCursor(false);
                }
                cam.enabled = true;
                // v42.31: make the god camera Camera.main while active so UI raycasts hit panels in front of it
                if (cam != null) cam.gameObject.tag = "MainCamera";
                if (rig != null && rig.cam != null) rig.cam.gameObject.tag = "Untagged";
                marker.SetActive(true);
                if (wallHidden != null) for (int i = 0; i < wallHidden.Length; i++) wallHidden[i] = false;
                SetWalls(true);
                if (placement == null) placement = FindObjectOfType<PlacementController>();
                if (placement != null)
                {
                    placement.overrideCam = cam;
                    if (!placement.Active) placement.Enter();
                }
                // v42.30: god view always needs a free cursor (placement may fail to enter / leave it locked)
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Debug.Log("[ST][God] entered god view");
            }
            else
            {
                // v42.25: remember the pose for the next activation in this run
                savedPos = cam.transform.position;
                savedYaw = yaw;
                savedPitch = pitch;
                hasSavedPose = true;
                Debug.Log(string.Format("[ST][God] pose saved pos=({0:F2},{1:F2},{2:F2}) yaw={3:F1} pitch={4:F1}",
                    savedPos.x, savedPos.y, savedPos.z, savedYaw, savedPitch));
                groundDrag = false; markerHover = false; blockerDrag = false; blockerHover = false; FieldBlockerHandle.draggingAny = false;
                if (placement != null)
                {
                    if (placement.Active) placement.Exit();
                    placement.overrideCam = null;
                    placement.blockInput = false;
                }
                cam.enabled = false;
                if (cam != null) cam.gameObject.tag = "Untagged";
                if (rig != null && rig.cam != null) rig.cam.gameObject.tag = "MainCamera";
                marker.SetActive(false);
                if (wallHidden != null) for (int i = 0; i < wallHidden.Length; i++) wallHidden[i] = false;
                SetWalls(false);
                if (rig != null)
                {
                    if (rig.cam != null) rig.cam.enabled = true;
                    rig.inputDisabled = false;
                    rig.SetCursor(true);
                }
                Debug.Log("[ST][God] back to ground camera");
            }
        }

        void Update()
        {
            if (ModeSwitcher.IsVR)
            {
                // v41.26: god view is desktop-only; ignore G in VR and leave god view if VR takes over
                if (active) SetActive(false);
                if (rayTrace != null) rayTrace.Tick(false);
                if (fieldMap != null) fieldMap.Tick(false);
                return;
            }
            if (Input.GetKeyDown(KeyCode.G)) SetActive(!active);
            if (rayTrace != null) rayTrace.Tick(active);
            if (fieldMap != null) fieldMap.Tick(active);
            if (!active) return;

            // v42.30: fixes "cursor disappears in god view" — if placement mode was exited while god
            // view is still active (ESC / P / engine.followCamera / reset), Exit() locks+hid the cursor
            // and DesktopRig is input-disabled, so nothing would ever restore it. Re-enter placement
            // (throttled) and force a free visible cursor every frame in god view.
            if (placement == null) placement = FindObjectOfType<PlacementController>();
            if (placement != null && !placement.Active && Time.unscaledTime - lastReenter > 0.5f)
            {
                lastReenter = Time.unscaledTime;
                placement.overrideCam = cam;
                if (placement.Enter()) Debug.Log("[ST][God] placement re-entered (cursor recovery)");
            }
            if (Cursor.lockState != CursorLockMode.None || !Cursor.visible)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                Debug.Log("[ST][God] cursor recovered -> unlocked/visible");
            }

            // v41.26: drag the ground camera marker directly (position only, rotation unchanged)
            bool overUi = UnityEngine.EventSystems.EventSystem.current != null &&
                          UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
            Ray mray = cam.ScreenPointToRay(Input.mousePosition);
            markerHover = false;
            RaycastHit mhit = default(RaycastHit);
            if (!overUi && marker != null)
            {
                RaycastHit[] hs = Physics.RaycastAll(mray, 60f);
                float best = float.MaxValue;
                for (int i = 0; i < hs.Length; i++)
                {
                    if (hs[i].collider == null) continue;
                    if (hs[i].collider.GetComponent<GroundCamHandle>() == null) continue;
                    if (hs[i].distance < best) { best = hs[i].distance; mhit = hs[i]; markerHover = true; }
                }
            }
            if (groundDrag)
            {
                if (Input.GetMouseButton(0))
                {
                    float enter;
                    if (groundDragPlane.Raycast(mray, out enter))
                    {
                        Vector3 hitP = mray.GetPoint(enter);
                        Vector3 p = groundDragStartRigPos + (hitP - groundDragStartHit);
                        p.x = Mathf.Clamp(p.x, -RoomBuilder.Width * 0.5f + 0.3f, RoomBuilder.Width * 0.5f - 0.3f);
                        p.z = Mathf.Clamp(p.z, RoomBuilder.BackZ + 0.4f, RoomBuilder.FrontZ - 0.4f);
                        p.y = Mathf.Clamp(p.y, 0f, RoomBuilder.Height - 0.4f);
                        rig.transform.position = p;
                    }
                }
                if (Input.GetMouseButtonUp(0)) { groundDrag = false; placementBlock(false); }
            }
            else if (markerHover && Input.GetMouseButtonDown(0) && !overUi && rig != null)
            {
                groundDrag = true;
                groundDragPlane = new Plane(-cam.transform.forward, mhit.point);
                groundDragStartHit = mhit.point;
                groundDragStartRigPos = rig.transform.position;
                placementBlock(true);
            }
            // v42.31: drag the virtual field blocker (horizontal plane, y kept at its centre height)
            blockerHover = false;
            RaycastHit bhit = default(RaycastHit);
            if (!overUi && !groundDrag && !markerHover && fieldMap != null && fieldMap.Blocker != null
                && fieldMap.Blocker.gameObject.activeInHierarchy)
            {
                RaycastHit[] bhs = Physics.RaycastAll(mray, 60f);
                float bestB = float.MaxValue;
                for (int i = 0; i < bhs.Length; i++)
                {
                    if (bhs[i].collider == null) continue;
                    if (bhs[i].collider.GetComponent<FieldBlockerHandle>() == null) continue;
                    if (bhs[i].distance < bestB) { bestB = bhs[i].distance; bhit = bhs[i]; blockerHover = true; }
                }
            }
            if (blockerDrag)
            {
                if (Input.GetMouseButton(0))
                {
                    float enter;
                    if (blockerDragPlane.Raycast(mray, out enter))
                    {
                        Vector3 hitP = mray.GetPoint(enter);
                        Vector3 p = hitP + blockerDragOffset;
                        p.x = Mathf.Clamp(p.x, -RoomBuilder.Width * 0.5f + 0.3f, RoomBuilder.Width * 0.5f - 0.3f);
                        p.z = Mathf.Clamp(p.z, RoomBuilder.BackZ + 0.4f, RoomBuilder.FrontZ - 0.4f);
                        p.y = 1.0f;
                        fieldMap.Blocker.position = p;
                    }
                }
                if (Input.GetMouseButtonUp(0))
                {
                    blockerDrag = false;
                    FieldBlockerHandle.draggingAny = false;
                    fieldMap.SaveBlockerSettings();
                    placementBlock(false);
                }
            }
            else if (blockerHover && Input.GetMouseButtonDown(0) && !overUi)
            {
                blockerDrag = true;
                blockerDragPlane = new Plane(-cam.transform.forward, bhit.point);
                blockerDragOffset = fieldMap.Blocker.position - bhit.point;
                FieldBlockerHandle.draggingAny = true;
                placementBlock(true);
            }
            if (placement != null) placement.blockInput = groundDrag || markerHover || blockerDrag || blockerHover;

            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            float h = 0f, v = 0f, u = 0f;
            if (Input.GetKey(KeyCode.A)) h -= 1f;
            if (Input.GetKey(KeyCode.D)) h += 1f;
            if (Input.GetKey(KeyCode.W)) v += 1f;
            if (Input.GetKey(KeyCode.S)) v -= 1f;
            if (Input.GetKey(KeyCode.Space)) u += 1f;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) u -= 1f;

            // v42.21: Shift = speed boost for the god camera (it no longer moves the ground camera;
            // drag the listener marker with the left mouse button instead)
            if (h != 0f || v != 0f || u != 0f)
            {
                Quaternion yawRot = Quaternion.Euler(0f, yaw, 0f);
                Vector3 move = (yawRot * new Vector3(h, 0f, v)) + Vector3.up * u;
                if (move.sqrMagnitude > 1f) move.Normalize();
                cam.transform.position += move * (baseSpeed * (shift ? 3.0f : 1.0f) * Time.unscaledDeltaTime);
            }

            // rotate god camera: RMB drag (cursor stays free for UI); arrow keys also work
            if (Input.GetMouseButton(1))
            {
                float dx = Input.GetAxis("Mouse X") * 120f * LookSens;
                float dy = Input.GetAxis("Mouse Y") * 120f * LookSens;
                yaw += dx; pitch -= dy;
            }
            if (Input.GetKey(KeyCode.LeftArrow)) yaw -= 80f * Time.unscaledDeltaTime;
            if (Input.GetKey(KeyCode.RightArrow)) yaw += 80f * Time.unscaledDeltaTime;
            if (Input.GetKey(KeyCode.UpArrow)) pitch -= 60f * Time.unscaledDeltaTime;
            if (Input.GetKey(KeyCode.DownArrow)) pitch += 60f * Time.unscaledDeltaTime;
            pitch = Mathf.Clamp(pitch, -85f, 85f);
            cam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

            // ground camera marker follows the listener / eye position
            if (rig != null && marker != null)
            {
                Transform eye = rig.cam != null ? rig.cam.transform : rig.transform;
                marker.transform.position = eye.position;
                Vector3 fwd = rig.transform.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.0001f) marker.transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            }

            // the wall most directly facing the god camera becomes fully transparent
            if (walls != null)
            {
                Vector3 cp = cam.transform.position;
                int best = -1; float bestDot = 0.2f;
                for (int i = 0; i < walls.Length; i++)
                {
                    if (walls[i] == null) continue;
                    Vector3 n = WallNormal(i);
                    Vector3 c = walls[i].transform.position;
                    float d = Vector3.Dot(n, (cp - c).normalized);
                    if (d > bestDot) { bestDot = d; best = i; }
                }
                bool changed = false;
                for (int i = 0; i < walls.Length; i++)
                {
                    bool hide = (i == best);
                    if (wallHidden[i] != hide) { wallHidden[i] = hide; changed = true; }
                }
                if (changed)
                    for (int i = 0; i < walls.Length; i++)
                        if (walls[i] != null) walls[i].enabled = !wallHidden[i];
            }
        }

        void placementBlock(bool b)
        {
            if (placement != null) placement.blockInput = b;
        }

        // wall order: WallLeft(-X), WallRight(+X), WallFront(+Z), WallBack(-Z)
        Vector3 WallNormal(int i)
        {
            switch (i)
            {
                case 0: return Vector3.left;
                case 1: return Vector3.right;
                case 2: return Vector3.forward;
                default: return Vector3.back;
            }
        }
    }

    public class GroundCamHandle : MonoBehaviour { }
}
