using UnityEngine;
using UnityEngine.Rendering;

namespace SpatialTheater
{
    /// <summary>
    /// v42: drives the whole time-of-day look from one hour value (0..24):
    ///   - global shader params -> SpatialTheater/TodSky skybox
    ///   - main directional sun (rotation / color / intensity)
    ///   - RenderSettings ambient + fog
    ///   - ocean material sky-reflection colors (_Horizon / _Zenith / _SunColor / _SunDir)
    ///   - optional material tracks (TodMaterialAnimator)
    /// Only outdoor scenes (ocean / window) are touched; the theater keeps its indoor lighting.
    /// State persists in SettingsStore.Current (todEnabled / todHour / todFlow / todDayMinutes).
    /// </summary>
    public class TimeOfDayController : MonoBehaviour
    {
        public static TimeOfDayController Instance;

        public OceanScene ocean;
        public TodMaterialAnimator matAnim;

        public bool todEnabled = true;
        public float hour = 12.5f;
        public bool flow = false;
        public float dayMinutes = 6f;

        bool outdoorApplied;
        float saveTimer;
        float lastLogHour = -999f;
        string lastApplyInfo = "";

        public static TimeOfDayController Create(Transform parent, OceanScene ocean)
        {
            var go = new GameObject("TimeOfDay");
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<TimeOfDayController>();
            c.ocean = ocean;
            c.Init();
            return c;
        }

        void Init()
        {
            if (ocean == null) ocean = OceanScene.Instance;
            var d = SettingsStore.Current;
            todEnabled = d.todEnabled;
            hour = TimeOfDay.WrapHour(d.todHour);
            flow = d.todFlow;
            dayMinutes = Mathf.Clamp(d.todDayMinutes, 1f, 60f);

            // example material tracks for the sea surface
            if (ocean != null && ocean.OceanMaterial != null)
            {
                matAnim = TodMaterialAnimator.Create(transform);
                matAnim.BuildOceanExamples(ocean.OceanMaterial);
            }
            // always keep the globals valid (even when disabled -> default midday sky)
            TimeOfDay.ApplyGlobals(TimeOfDay.Evaluate(todEnabled ? hour : 12.5f));
            Apply(forceLog: true);
            Debug.Log(string.Format("[ST][TOD] ready enabled={0} hour={1} ({2}) flow={3} dayMinutes={4:0.0} tracks={5} isOutdoor={6}",
                todEnabled, TimeOfDay.Clock(hour), TimeOfDay.NameOf(hour), flow, dayMinutes,
                matAnim != null ? matAnim.tracks.Count : 0, ocean != null && ocean.IsOutdoor));
        }

        // ------------------------------------------------------------------ public API (UI / CLI)

        public void SetEnabled(bool v)
        {
            if (todEnabled == v) return;
            todEnabled = v;
            SettingsStore.Current.todEnabled = v;
            SettingsStore.MarkDirty();
            Apply(forceLog: true);
            Debug.Log("[ST][TOD] enabled=" + v);
        }

        public void SetHour(float h)
        {
            h = TimeOfDay.WrapHour(h);
            if (Mathf.Abs(h - hour) < 0.0005f) return;
            hour = h;
            SettingsStore.Current.todHour = hour;
            SettingsStore.MarkDirty();
            saveTimer = 0f;
            Apply();
        }

        public void SetFlow(bool v)
        {
            if (flow == v) return;
            flow = v;
            SettingsStore.Current.todFlow = v;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][TOD] flow=" + v + " dayMinutes=" + dayMinutes.ToString("0.0"));
        }

        public void SetDayMinutes(float m)
        {
            m = Mathf.Clamp(m, 1f, 60f);
            if (Mathf.Abs(m - dayMinutes) < 0.001f) return;
            dayMinutes = m;
            SettingsStore.Current.todDayMinutes = m;
            SettingsStore.MarkDirty();
        }

        public TodState State { get { return TimeOfDay.Evaluate(hour); } }

        /// <summary>Short status string for the UI label.</summary>
        public string StatusLine()
        {
            if (!todEnabled) return "已关闭 · 使用默认日间外观";
            var s = TimeOfDay.Evaluate(hour);
            int el = Mathf.RoundToInt(s.sunElevation);
            return string.Format("{0} · 太阳高度 {1}{2}° · 强度 {3:0.00} · 星 {4:0}% · 云 {5:0}%",
                TimeOfDay.NameOf(s), el >= 0 ? "+" : "", el, s.sunIntensity, s.starIntensity * 100f, s.cloudAmount * 100f);
        }

        // ------------------------------------------------------------------ update

        void Update()
        {
            if (flow && todEnabled)
            {
                float dt = Time.unscaledDeltaTime;
                hour = TimeOfDay.WrapHour(hour + dt * (24f / Mathf.Max(0.1f, dayMinutes * 60f)));
                SettingsStore.Current.todHour = hour;
                saveTimer += dt;
                if (saveTimer >= 10f)
                {
                    saveTimer = 0f;
                    SettingsStore.MarkDirty();
                }
            }
            Apply();
        }

        void OnApplicationQuit() { if (todEnabled) SettingsStore.Save(true); }

        // ------------------------------------------------------------------ apply

        void Apply(bool forceLog = false)
        {
            bool outdoor = ocean != null && ocean.IsOutdoor;
            TodState s = TimeOfDay.Evaluate(todEnabled ? hour : 12.5f);
            TimeOfDay.ApplyGlobals(s);
            if (matAnim != null) matAnim.Apply(s);

            if (!outdoor)
            {
                outdoorApplied = false;
                return;
            }

            if (!todEnabled)
            {
                if (outdoorApplied || forceLog) RestoreOutdoorDefaults();
                outdoorApplied = false;
                return;
            }

            // --- sun light
            var sun = ocean.SunLight;
            if (sun != null)
            {
                sun.color = s.sunColor;
                sun.intensity = s.sunIntensity;
                sun.transform.rotation = Quaternion.LookRotation(-s.sunDir, Vector3.up);
            }
            // --- ambient + fog
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(s.ambientColor.r * s.ambientIntensity, s.ambientColor.g * s.ambientIntensity, s.ambientColor.b * s.ambientIntensity, 1f);
            RenderSettings.ambientIntensity = 1f;
            bool fogOn = s.fogDensity > 0.00025f;
            RenderSettings.fog = fogOn;
            if (fogOn)
            {
                RenderSettings.fogMode = FogMode.Exponential;
                RenderSettings.fogColor = s.fogColor;
                RenderSettings.fogDensity = s.fogDensity;
            }
            // --- ocean surface sky reflection
            var om = ocean.OceanMaterial;
            if (om != null)
            {
                om.SetColor("_Horizon", s.horizon);
                om.SetColor("_Zenith", s.zenith);
                om.SetColor("_SunColor", s.sunColor);
                om.SetVector("_SunDir", s.sunDir);
            }
            outdoorApplied = true;

            if (forceLog || Mathf.Abs(hour - lastLogHour) >= 0.25f)
            {
                lastLogHour = hour;
                string info = string.Format("[ST][TOD] apply hour={0} ({1}) sunEl={2:0}° sunI={3:0.00} ambient={4:0.00} fog={5:0.000} stars={6:0.00} clouds={7:0.00}",
                    TimeOfDay.Clock(hour), TimeOfDay.NameOf(s), s.sunElevation, s.sunIntensity, s.ambientIntensity, s.fogDensity, s.starIntensity, s.cloudAmount);
                if (info != lastApplyInfo) { lastApplyInfo = info; Debug.Log(info); }
            }
        }

        /// <summary>Put the outdoor look back to the v41 defaults when TOD is switched off.</summary>
        public void RestoreOutdoorDefaults()
        {
            var sun = ocean.SunLight;
            if (sun != null)
            {
                sun.color = OceanScene.DefaultSunColor;
                sun.intensity = OceanScene.DefaultSunIntensity;
                sun.transform.rotation = Quaternion.LookRotation(-OceanScene.DefaultSunDir, Vector3.up);
            }
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.fog = false;
            var om = ocean.OceanMaterial;
            if (om != null)
            {
                om.SetColor("_Horizon", OceanScene.DefaultHorizon);
                om.SetColor("_Zenith", OceanScene.DefaultZenith);
                om.SetColor("_SunColor", OceanScene.DefaultSunColor);
                om.SetVector("_SunDir", OceanScene.DefaultSunDir);
                om.SetColor("_Deep", OceanScene.DefaultDeep);
                om.SetColor("_Shallow", OceanScene.DefaultShallow);
                om.SetFloat("_FoamBias", OceanScene.DefaultFoamBias);
                om.SetColor("_FoamColor", new Color(0.85f, 0.92f, 0.95f));
            }
            Debug.Log("[ST][TOD] outdoor defaults restored");
        }
    }
}
