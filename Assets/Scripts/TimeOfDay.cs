using System;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>v42: one time-of-day keyframe (all visual values are plain sRGB colors / linear scalars).</summary>
    [Serializable]
    public class TodKey
    {
        public string name = "";
        public float time = 0f;          // hours 0..24
        public Color zenith = Color.blue;
        public Color horizon = Color.gray;
        public Color ground = Color.black;
        public Color sunColor = Color.white;
        public float sunIntensity = 1f;
        public float sunAzimuth = 0f;    // degrees, 0 = +Z, positive toward +X
        public float sunElevation = 20f; // degrees above the horizon
        public Color ambientColor = Color.white;
        public float ambientIntensity = 1f;
        public Color fogColor = Color.gray;
        public float fogDensity = 0f;    // 0 = no fog
        public float starIntensity = 0f; // 0..1
        public float cloudAmount = 0f;   // 0..1
        public Color cloudColor = Color.white;
    }

    /// <summary>Evaluated (interpolated) time-of-day state + which keyframe segment it came from.</summary>
    public struct TodState
    {
        public int keyA, keyB;
        public float t;                  // 0..1 (already smoothstepped)
        public Color zenith, horizon, ground, sunColor, ambientColor, fogColor, cloudColor;
        public float sunIntensity, sunAzimuth, sunElevation, ambientIntensity, fogDensity, starIntensity, cloudAmount;
        public Vector3 sunDir;
    }

    /// <summary>
    /// v42: lightweight time-of-day system. Keyframes are defined in code (dawn / noon / dusk / night),
    /// a time in 0..24 h is interpolated between the two neighbouring keys with a smoothstep.
    /// Shared global shader parameters are written with <see cref="ApplyGlobals"/> so the sky shader
    /// (SpatialTheater/TodSky) and any other TOD-aware shader pick them up without per-material wiring.
    /// </summary>
    public static class TimeOfDay
    {
        public const float DayLengthHours = 24f;

        // global shader parameter names (read by TodSky.shader)
        public const string GZenith = "_ST_TodZenith";
        public const string GHorizon = "_ST_TodHorizon";
        public const string GGround = "_ST_TodGround";
        public const string GSunDir = "_ST_TodSunDir";
        public const string GSunColor = "_ST_TodSunColor";
        public const string GSunIntensity = "_ST_TodSunIntensity";
        public const string GStars = "_ST_TodStars";
        public const string GCloudAmount = "_ST_TodCloudAmount";
        public const string GCloudColor = "_ST_TodCloudColor";

        public static readonly Color DayZenith = new Color(0.16f, 0.36f, 0.68f);
        public static readonly Color DayHorizon = new Color(0.62f, 0.74f, 0.86f);
        public static readonly Color DayGround = new Color(0.05f, 0.11f, 0.16f);
        public static readonly Color DaySunColor = new Color(1.0f, 0.93f, 0.82f);

        static TodKey[] _keys;

        /// <summary>Keyframes sorted by time. The last key (24 h) mirrors the first (0 h) for a clean wrap.</summary>
        public static TodKey[] Keys
        {
            get
            {
                if (_keys == null) _keys = BuildDefaults();
                return _keys;
            }
        }

        public static TodKey[] BuildDefaults()
        {
            var night = new TodKey
            {
                name = "夜晚",
                time = 0f,
                zenith = new Color(0.008f, 0.014f, 0.040f),
                horizon = new Color(0.030f, 0.045f, 0.085f),
                ground = new Color(0.010f, 0.014f, 0.024f),
                sunColor = new Color(0.62f, 0.70f, 0.92f),   // moonlight
                sunIntensity = 0.10f,
                sunAzimuth = -22f,
                sunElevation = -28f,                           // below the horizon
                ambientColor = new Color(0.10f, 0.13f, 0.22f),
                ambientIntensity = 0.42f,
                fogColor = new Color(0.030f, 0.040f, 0.070f),
                fogDensity = 0.004f,
                starIntensity = 1.0f,
                cloudAmount = 0.22f,
                cloudColor = new Color(0.060f, 0.075f, 0.120f),
            };

            var dawn = new TodKey
            {
                name = "黎明",
                time = 5.5f,
                zenith = new Color(0.10f, 0.17f, 0.42f),
                horizon = new Color(0.98f, 0.56f, 0.34f),
                ground = new Color(0.05f, 0.08f, 0.12f),
                sunColor = new Color(1.0f, 0.62f, 0.36f),
                sunIntensity = 0.62f,
                sunAzimuth = 55f,
                sunElevation = 3f,
                ambientColor = new Color(0.55f, 0.42f, 0.42f),
                ambientIntensity = 0.70f,
                fogColor = new Color(0.86f, 0.58f, 0.42f),
                fogDensity = 0.0025f,
                starIntensity = 0.12f,
                cloudAmount = 0.38f,
                cloudColor = new Color(0.96f, 0.66f, 0.50f),
            };

            var noon = new TodKey
            {
                name = "正午",
                time = 12.5f,
                zenith = new Color(0.16f, 0.36f, 0.68f),
                horizon = new Color(0.62f, 0.74f, 0.86f),
                ground = new Color(0.05f, 0.11f, 0.16f),
                sunColor = new Color(1.0f, 0.95f, 0.85f),
                sunIntensity = 1.25f,
                sunAzimuth = -22f,
                sunElevation = 24f,
                ambientColor = new Color(0.55f, 0.62f, 0.72f),
                ambientIntensity = 1.0f,
                fogColor = new Color(0.62f, 0.74f, 0.86f),
                fogDensity = 0f,
                starIntensity = 0f,
                cloudAmount = 0.32f,
                cloudColor = new Color(1.0f, 1.0f, 1.0f),
            };

            var dusk = new TodKey
            {
                name = "黄昏",
                time = 18.5f,
                zenith = new Color(0.12f, 0.15f, 0.40f),
                horizon = new Color(1.0f, 0.46f, 0.26f),
                ground = new Color(0.045f, 0.06f, 0.10f),
                sunColor = new Color(1.0f, 0.48f, 0.24f),
                sunIntensity = 0.55f,
                sunAzimuth = -88f,
                sunElevation = 4f,
                ambientColor = new Color(0.50f, 0.36f, 0.38f),
                ambientIntensity = 0.62f,
                fogColor = new Color(0.88f, 0.50f, 0.34f),
                fogDensity = 0.003f,
                starIntensity = 0.18f,
                cloudAmount = 0.45f,
                cloudColor = new Color(0.95f, 0.56f, 0.44f),
            };

            var night2 = new TodKey
            {
                name = "夜晚",
                time = 24f,
                zenith = night.zenith,
                horizon = night.horizon,
                ground = night.ground,
                sunColor = night.sunColor,
                sunIntensity = night.sunIntensity,
                sunAzimuth = night.sunAzimuth,
                sunElevation = night.sunElevation,
                ambientColor = night.ambientColor,
                ambientIntensity = night.ambientIntensity,
                fogColor = night.fogColor,
                fogDensity = night.fogDensity,
                starIntensity = night.starIntensity,
                cloudAmount = night.cloudAmount,
                cloudColor = night.cloudColor,
            };

            return new[] { night, dawn, noon, dusk, night2 };
        }

        public static float WrapHour(float h)
        {
            h = h % 24f;
            if (h < 0f) h += 24f;
            return h;
        }

        public static Vector3 Direction(float azimuthDeg, float elevationDeg)
        {
            float az = azimuthDeg * Mathf.Deg2Rad;
            float el = elevationDeg * Mathf.Deg2Rad;
            float ce = Mathf.Cos(el);
            return new Vector3(ce * Mathf.Sin(az), Mathf.Sin(el), ce * Mathf.Cos(az)).normalized;
        }

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        /// <summary>Interpolate the keyframes at the given hour (0..24, wraps).</summary>
        public static TodState Evaluate(float hour)
        {
            var keys = Keys;
            hour = WrapHour(hour);
            int a = keys.Length - 2, b = keys.Length - 1;
            for (int i = 0; i < keys.Length - 1; i++)
            {
                if (hour >= keys[i].time && hour <= keys[i + 1].time) { a = i; b = i + 1; break; }
            }
            float span = keys[b].time - keys[a].time;
            float raw = span > 0.0001f ? Mathf.Clamp01((hour - keys[a].time) / span) : 0f;
            float t = Smooth(raw);
            TodKey k0 = keys[a], k1 = keys[b];
            var s = new TodState();
            s.keyA = a; s.keyB = b; s.t = t;
            s.zenith = Color.Lerp(k0.zenith, k1.zenith, t);
            s.horizon = Color.Lerp(k0.horizon, k1.horizon, t);
            s.ground = Color.Lerp(k0.ground, k1.ground, t);
            s.sunColor = Color.Lerp(k0.sunColor, k1.sunColor, t);
            s.sunIntensity = Mathf.Lerp(k0.sunIntensity, k1.sunIntensity, t);
            s.sunAzimuth = Mathf.LerpAngle(k0.sunAzimuth, k1.sunAzimuth, t);
            s.sunElevation = Mathf.Lerp(k0.sunElevation, k1.sunElevation, t);
            s.ambientColor = Color.Lerp(k0.ambientColor, k1.ambientColor, t);
            s.ambientIntensity = Mathf.Lerp(k0.ambientIntensity, k1.ambientIntensity, t);
            s.fogColor = Color.Lerp(k0.fogColor, k1.fogColor, t);
            s.fogDensity = Mathf.Lerp(k0.fogDensity, k1.fogDensity, t);
            s.starIntensity = Mathf.Lerp(k0.starIntensity, k1.starIntensity, t);
            s.cloudAmount = Mathf.Lerp(k0.cloudAmount, k1.cloudAmount, t);
            s.cloudColor = Color.Lerp(k0.cloudColor, k1.cloudColor, t);
            s.sunDir = Direction(s.sunAzimuth, s.sunElevation);
            return s;
        }

        /// <summary>Push the state to global shader parameters (read by TodSky.shader).</summary>
        public static void ApplyGlobals(TodState s)
        {
            Shader.SetGlobalColor(GZenith, s.zenith);
            Shader.SetGlobalColor(GHorizon, s.horizon);
            Shader.SetGlobalColor(GGround, s.ground);
            Shader.SetGlobalVector(GSunDir, s.sunDir);
            Shader.SetGlobalColor(GSunColor, s.sunColor);
            Shader.SetGlobalFloat(GSunIntensity, s.sunIntensity);
            Shader.SetGlobalFloat(GStars, s.starIntensity);
            Shader.SetGlobalFloat(GCloudAmount, s.cloudAmount);
            Shader.SetGlobalColor(GCloudColor, s.cloudColor);
        }

        public static string Clock(float hour)
        {
            hour = WrapHour(hour);
            int mins = Mathf.RoundToInt(hour * 60f) % (24 * 60);
            return (mins / 60).ToString("00") + ":" + (mins % 60).ToString("00");
        }

        public static string NameOf(float hour)
        {
            var s = Evaluate(hour);
            return NameOf(s);
        }

        public static string NameOf(TodState s)
        {
            var keys = Keys;
            // pick the nearest keyframe name (so dawn/dusk/noon/night labels read naturally)
            float h0 = keys[s.keyA].time, h1 = keys[s.keyB].time;
            float h = Mathf.Lerp(h0, h1, s.t);
            float d0 = Mathf.Abs(h - h0), d1 = Mathf.Abs(h - h1);
            return d0 <= d1 ? keys[s.keyA].name : keys[s.keyB].name;
        }
    }
}
