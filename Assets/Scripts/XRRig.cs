using UnityEngine;
using UnityEngine.XR;

namespace SpatialTheater
{
    /// <summary>
    /// Dependency-free OpenXR rig: Camera Offset -> Head camera (driven by InputTracking.CenterEye)
    /// plus two hand visuals driven by InputDevices. Sticks: left = move, right = turn.
    /// Safe to run with no HMD (pose stays at defaults).
    /// </summary>
    public class XRRig : MonoBehaviour
    {
        public Camera cam;
        public AudioListener listener;
        Transform camOffset;
        Transform leftHand, rightHand;
        public bool hmdActive;
        public float moveSpeed = 2.0f;
        public float turnSpeed = 70f;

        public void Build(Camera camera, AudioListener audioListener)
        {
            cam = camera;
            listener = audioListener;

            var off = new GameObject("Camera Offset");
            off.transform.SetParent(transform, false);
            off.transform.localPosition = new Vector3(0f, 1.4f, 0f);
            camOffset = off.transform;

            cam.transform.SetParent(camOffset, false);
            cam.transform.localPosition = Vector3.zero;
            cam.transform.localRotation = Quaternion.identity;
            listener.enabled = false;

            leftHand = MakeHand("LeftHand");
            rightHand = MakeHand("RightHand");
        }

        Transform MakeHand(string name)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(camOffset, false);
            go.transform.localScale = new Vector3(0.07f, 0.05f, 0.14f);
            var c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = TheaterAssets.Mats.screenFrame;
            return go.transform;
        }

        void OnEnable()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        static bool TryStick(XRNode node, out Vector2 v)
        {
            v = Vector2.zero;
            var d = InputDevices.GetDeviceAtXRNode(node);
            if (!d.isValid) return false;
            return d.TryGetFeatureValue(CommonUsages.primary2DAxis, out v);
        }

        static void DriveHand(XRNode node, Transform hand)
        {
            var d = InputDevices.GetDeviceAtXRNode(node);
            bool ok = false;
            Vector3 pos = Vector3.zero;
            Quaternion rot = Quaternion.identity;
            if (d.isValid)
            {
                ok = d.TryGetFeatureValue(CommonUsages.devicePosition, out pos) &&
                     d.TryGetFeatureValue(CommonUsages.deviceRotation, out rot);
            }
            if (hand.gameObject.activeSelf != ok) hand.gameObject.SetActive(ok);
            if (ok)
            {
                hand.localPosition = pos;
                hand.localRotation = rot;
            }
        }

        void Update()
        {
            hmdActive = XRSettings.isDeviceActive;

            // with a real HMD the tracking provides the floor-relative height; otherwise stand at eye height
            camOffset.localPosition = hmdActive ? Vector3.zero : new Vector3(0f, 1.4f, 0f);

            if (hmdActive)
            {
                Vector3 hp = InputTracking.GetLocalPosition(XRNode.CenterEye);
                Quaternion hr = InputTracking.GetLocalRotation(XRNode.CenterEye);
                cam.transform.localPosition = hp;
                cam.transform.localRotation = hr;
            }
            else
            {
                cam.transform.localPosition = Vector3.zero;
                cam.transform.localRotation = Quaternion.identity;
            }

            DriveHand(XRNode.LeftHand, leftHand);
            DriveHand(XRNode.RightHand, rightHand);

            // Locomotion
            Vector2 lv;
            if (TryStick(XRNode.LeftHand, out lv) && lv.sqrMagnitude > 0.02f)
            {
                float yaw = cam != null ? cam.transform.eulerAngles.y : transform.eulerAngles.y;
                Vector3 fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
                Vector3 move = fwd * lv.y + right * lv.x;
                Vector3 p = transform.position + move * moveSpeed * Time.deltaTime;
                p.x = Mathf.Clamp(p.x, -RoomBuilder.Width * 0.5f + 0.35f, RoomBuilder.Width * 0.5f - 0.35f);
                p.z = Mathf.Clamp(p.z, RoomBuilder.BackZ + 0.5f, RoomBuilder.FrontZ - 0.6f);
                p.y = 0f;
                transform.position = p;
            }

            Vector2 rv;
            if (TryStick(XRNode.RightHand, out rv) && Mathf.Abs(rv.x) > 0.2f)
            {
                transform.Rotate(Vector3.up, rv.x * turnSpeed * Time.deltaTime, Space.World);
            }
        }
    }
}
