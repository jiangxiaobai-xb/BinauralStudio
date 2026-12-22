using UnityEngine;
using UnityEngine.XR;

namespace SpatialTheater
{
    /// <summary>Switches between the desktop rig and the XR rig at runtime (V key / controller menu button).</summary>
    public class ModeSwitcher : MonoBehaviour
    {
        public DesktopRig desktop;
        public XRRig xr;
        public bool vrMode = false;
        public static bool IsVR = false;

        bool prevMenu;

        public void Build(DesktopRig d, XRRig x)
        {
            desktop = d;
            xr = x;
            SetMode(false);
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.V)) Toggle();

            // controller menu button (polled, edge-triggered)
            bool menu = ReadMenuButton();
            if (vrMode && menu && !prevMenu) Toggle();
            prevMenu = menu;
        }

        static bool ReadMenuButton()
        {
            for (int i = 0; i < 2; i++)
            {
                XRNode node = i == 0 ? XRNode.LeftHand : XRNode.RightHand;
                var d = InputDevices.GetDeviceAtXRNode(node);
                if (!d.isValid) continue;
                bool pressed;
                if (d.TryGetFeatureValue(CommonUsages.menuButton, out pressed) && pressed) return true;
            }
            return false;
        }

        public void Toggle() { SetMode(!vrMode); }

        public void SetMode(bool vr)
        {
            vrMode = vr;
            IsVR = vr;

            if (desktop != null)
            {
                desktop.gameObject.SetActive(!vr);
                if (desktop.cam != null) desktop.cam.tag = vr ? "Untagged" : "MainCamera";
                if (desktop.listener != null) desktop.listener.enabled = !vr;
            }
            if (xr != null)
            {
                xr.gameObject.SetActive(vr);
                if (xr.cam != null) xr.cam.tag = vr ? "MainCamera" : "Untagged";
                if (xr.listener != null) xr.listener.enabled = vr;
            }
            Debug.Log("[ST][Mode] mode=" + (vr ? "VR" : "Desktop") + " hmdActive=" + XRSettings.isDeviceActive);
        }
    }
}
