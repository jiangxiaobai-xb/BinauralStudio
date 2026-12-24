using UnityEngine;

namespace SpatialTheater
{
    /// <summary>Desktop first-person rig: WASD move, mouse look, Shift sprint, ESC lock/unlock cursor.</summary>
    public class DesktopRig : MonoBehaviour
    {
        public Camera cam;
        public AudioListener listener;
        public Transform headAudio;   // v41.15: separate listener node for experimental head micro-motion
        public float eyeHeight = 1.6f;
        public float walkSpeed = 2.4f;
        public float runSpeed = 5.5f;
        public float mouseSensitivity = 2.2f;
        public float mousePositionSensitivity = 0.12f;
        public float pitch = 0f;
        public float yaw = 0f;
        public bool suspended = false;   // v39: placement mode freezes camera input (cursor used to drag speakers)
        public bool inputDisabled = false; // v41.26: god view owns the camera; ignore all movement/look input

        float boundX, boundZMin, boundZMax;
        Vector3 lastMousePos;
        bool hadLockFocus;
        float inputLogTimer;
        string lastInputState = "";
        int zeroAxisFrames;

        public void Build(Camera camera)
        {
            cam = camera;
            listener = camera.GetComponentInChildren<AudioListener>();
            headAudio = listener != null ? listener.transform : null;
            cam.transform.SetParent(transform, false);   // camera must follow the rig!
            boundX = RoomBuilder.Width * 0.5f - 0.35f;
            boundZMin = RoomBuilder.BackZ + 0.5f;
            boundZMax = RoomBuilder.FrontZ - 0.6f;
            transform.position = new Vector3(0f, 0f, 0f);
            transform.rotation = Quaternion.Euler(0f, 0f, 0f);
            cam.transform.localPosition = new Vector3(0f, eyeHeight, 0f);
            cam.transform.localRotation = Quaternion.Euler(0f, 0f, 0f);
            yaw = 0f;
            pitch = 0f;
            lastMousePos = Input.mousePosition;
            hadLockFocus = true;
        }

        void LateUpdate()
        {
            if (headAudio == null) return;
            SettingsData st = SettingsStore.Current;
            if (!st.headMotion)
            {
                if (headAudio.localPosition != Vector3.zero) headAudio.localPosition = Vector3.zero;
                if (headAudio.localRotation != Quaternion.identity) headAudio.localRotation = Quaternion.identity;
                return;
            }
            float s = Mathf.Clamp01(st.headMotionStrength);
            float t = Time.unscaledTime;
            const float kMotionAmp = 2.5f; // v41.19: raised upper bound (max ~±3° yaw / ±1.75° pitch / ±3.75 cm)
            float lvlMult = st.headMotionLevel == 0 ? 0.5f : (st.headMotionLevel >= 2 ? 2f : 1f); // v41.20: level as multiplier on slider value
            s *= kMotionAmp * lvlMult;
            // Sum of slow, incommensurate sines: smooth continuous micro-motion, no snaps.
            float yaw = (Mathf.Sin(t * 0.37f) * 0.6f + Mathf.Sin(t * 0.71f + 1.3f) * 0.35f) * 1.2f * s;
            float pitch = (Mathf.Sin(t * 0.29f + 2.1f) * 0.5f + Mathf.Sin(t * 0.53f) * 0.3f) * 0.7f * s;
            float x = (Mathf.Sin(t * 0.23f + 0.6f) * 0.6f + Mathf.Sin(t * 0.41f) * 0.4f) * 0.012f * s;
            float y = (Mathf.Sin(t * 0.31f + 1.9f) * 0.5f + Mathf.Sin(t * 0.47f) * 0.3f) * 0.008f * s;
            float z = (Mathf.Sin(t * 0.19f + 3.0f) * 0.6f + Mathf.Sin(t * 0.43f) * 0.4f) * 0.015f * s;
            headAudio.localPosition = new Vector3(x, y, z);
            headAudio.localRotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        void OnEnable()
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            lastMousePos = Input.mousePosition;
            hadLockFocus = true;
        }

        void OnApplicationFocus(bool focus)
        {
            // Unity may drop the cursor lock when the window loses/regains focus. Restore it.
            if (focus && hadLockFocus && !suspended)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                lastMousePos = Input.mousePosition;
                Debug.Log("[ST][Input] focus regained -> cursor relocked");
            }
        }

        public void SetCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
            hadLockFocus = locked;
            lastMousePos = Input.mousePosition;
        }

        void Update()
        {
            if (inputDisabled)
            {
                lastMousePos = Input.mousePosition;
                return;
            }
            if (suspended)
            {
                // v40.1: placement mode keeps the cursor free for dragging, but still allows the
                // camera to look around / walk so speakers behind the viewer are reachable:
                // RMB-drag look, Shift+Q/E turn, WASD walk.
                float sh = 0f, sv = 0f;
                if (Input.GetKey(KeyCode.A)) sh -= 1f;
                if (Input.GetKey(KeyCode.D)) sh += 1f;
                if (Input.GetKey(KeyCode.W)) sv += 1f;
                if (Input.GetKey(KeyCode.S)) sv -= 1f;
                if (sh != 0f || sv != 0f)
                {
                    float sspeed = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) ? runSpeed : walkSpeed;
                    MoveStep(sh, sv, sspeed, Time.deltaTime);
                }
                UpdateGround();
                if (cam != null && Input.GetMouseButton(1))
                {
                    Vector3 mp = Input.mousePosition;
                    Vector3 d = mp - lastMousePos;
                    if (d.sqrMagnitude > 0.0001f)
                        TurnStep(d.x * mousePositionSensitivity, -d.y * mousePositionSensitivity);
                }
                if (cam != null)
                {
                    float turn = 0f;
                    bool shf = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                    if (Input.GetKey(KeyCode.LeftArrow)) turn -= 1f;
                    if (Input.GetKey(KeyCode.RightArrow)) turn += 1f;
                    if (shf && Input.GetKey(KeyCode.Q)) turn -= 1f;
                    if (shf && Input.GetKey(KeyCode.E)) turn += 1f;
                    if (turn != 0f) TurnStep(turn * 90f * Time.deltaTime, 0f);
                }
                lastMousePos = Input.mousePosition;
                zeroAxisFrames = 0;
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                bool locked = Cursor.lockState == CursorLockMode.Locked;
                Cursor.lockState = locked ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = locked;
                hadLockFocus = !locked;
                lastMousePos = Input.mousePosition;
                Debug.Log("[ST][Input] ESC -> lockState=" + Cursor.lockState);
            }

            // WASD / arrow keys
            float h = 0f, v = 0f;
            if (Input.GetKey(KeyCode.A)) h -= 1f;
            if (Input.GetKey(KeyCode.D)) h += 1f;
            if (Input.GetKey(KeyCode.W)) v += 1f;
            if (Input.GetKey(KeyCode.S)) v -= 1f;
            if (h != 0f || v != 0f)
            {
                float speed = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) ? runSpeed : walkSpeed;
                MoveStep(h, v, speed, Time.deltaTime);
            }
            UpdateGround();

            if (Cursor.lockState == CursorLockMode.Locked && cam != null)
            {
                // Standard (smoothed) mouse axes: Unity's Mouse X/Y axes already apply the
                // Input Manager sensitivity (0.1) and smoothing; raw deltas are ~10x larger
                // and feel jittery when sensitivity is tuned for GetAxis.
                float mx = Input.GetAxis("Mouse X");
                float my = Input.GetAxis("Mouse Y");
                if (mx != 0f || my != 0f)
                {
                    TurnStep(mx * mouseSensitivity, -my * mouseSensitivity);
                    zeroAxisFrames = 0;
                    lastMousePos = Input.mousePosition;
                }
                else if (++zeroAxisFrames > 15)
                {
                    // Fallback for environments where relative mouse deltas are not delivered
                    // while the cursor is locked (remote desktop / virtual display / game viewers):
                    // use raw mousePosition deltas while locked.
                    Vector3 mp = Input.mousePosition;
                    Vector3 d = mp - lastMousePos;
                    if (d.sqrMagnitude > 0.0001f)
                        TurnStep(d.x * mousePositionSensitivity, -d.y * mousePositionSensitivity);
                    lastMousePos = mp;
                }
                else
                {
                    lastMousePos = Input.mousePosition;
                }
            }
            else
            {
                lastMousePos = Input.mousePosition;
                zeroAxisFrames = 0;
            }

            // Right mouse button drag: look works even when cursor is unlocked (UI mode / remote tools).
            if (cam != null && Cursor.lockState != CursorLockMode.Locked && Input.GetMouseButton(1))
            {
                Vector3 mp = Input.mousePosition;
                Vector3 d = mp - lastMousePos;
                if (d.sqrMagnitude > 0.0001f)
                    TurnStep(d.x * mousePositionSensitivity, -d.y * mousePositionSensitivity);
                lastMousePos = mp;
            }

            // Shift+Q/E keyboard turn (plain Q/E is the crossover shortcut in TheaterUI).
            if (cam != null)
            {
                float turn = 0f;
                if (Input.GetKey(KeyCode.Q) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))) turn -= 1f;
                if (Input.GetKey(KeyCode.E) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))) turn += 1f;
                if (turn != 0f) TurnStep(turn * 90f * Time.deltaTime, 0f);
            }

            // Input diagnostics (every 3 s, only when something is unusual or on first frames).
            inputLogTimer += Time.unscaledDeltaTime;
            if (inputLogTimer >= 3f)
            {
                inputLogTimer = 0f;
                string st = string.Format("lock={0} focus={1} mouseX={2:F2} mouseY={3:F2} mpos={4}",
                    Cursor.lockState, Application.isFocused,
                    Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"),
                    Input.mousePosition);
                if (st != lastInputState)
                {
                    lastInputState = st;
                    Debug.Log("[ST][Input] " + st);
                }
            }
        }

        /// <summary>Same movement code path used by WASD (also driven by the -stdemo walk).</summary>
        public void MoveStep(float h, float v, float speed, float dt)
        {
            Vector3 pos = transform.position;
            Vector3 fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
            Vector3 dir = fwd * v + right * h;
            if (dir.sqrMagnitude > 0.0001f) dir.Normalize();
            pos += dir * speed * dt;
            var oc = OceanScene.Instance;
            if (oc != null && oc.isOcean)
            {
                // free roam the beach: soft shore boundary + walkable ground following
                pos.x = Mathf.Clamp(pos.x, -44f, 44f);
                pos.z = Mathf.Clamp(pos.z, -48f, 22f);
                if (oc.GroundHeight(pos.x, pos.z) < -0.95f) return;   // too deep to wade
                pos.y = Mathf.Lerp(transform.position.y, oc.GroundHeight(pos.x, pos.z), 1f - Mathf.Exp(-12f * dt));
                transform.position = pos;
                return;
            }
            pos.x = Mathf.Clamp(pos.x, -boundX, boundX);
            pos.z = Mathf.Clamp(pos.z, boundZMin, boundZMax);
            pos.y = Mathf.Lerp(transform.position.y, 0f, 1f - Mathf.Exp(-12f * dt));
            transform.position = pos;
        }

        void UpdateGround()
        {
            var oc = OceanScene.Instance;
            if (oc == null || !oc.isOcean) return;
            float gh = oc.GroundHeight(transform.position.x, transform.position.z);
            if (gh < -0.95f) gh = -0.9f;
            Vector3 p = transform.position;
            p.y = Mathf.Lerp(p.y, gh, 1f - Mathf.Exp(-10f * Time.deltaTime));
            transform.position = p;
        }

        public void TurnStep(float dYaw, float dPitch)
        {
            yaw += dYaw;
            pitch = Mathf.Clamp(pitch + dPitch, -80f, 80f);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (cam != null) cam.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        public void ApplyPose(float x, float z, float newYaw, float newPitch)
        {
            var oc = OceanScene.Instance;
            if (oc != null && oc.isOcean)
            {
                float cx = Mathf.Clamp(x, -44f, 44f), cz = Mathf.Clamp(z, -48f, 22f);
                transform.position = new Vector3(cx, Mathf.Max(-0.9f, oc.GroundHeight(cx, cz)), cz);
            }
            else transform.position = new Vector3(Mathf.Clamp(x, -boundX, boundX), 0f, Mathf.Clamp(z, boundZMin, boundZMax));
            yaw = newYaw;
            TurnStep(0f, newPitch - pitch);
        }
    }
}
