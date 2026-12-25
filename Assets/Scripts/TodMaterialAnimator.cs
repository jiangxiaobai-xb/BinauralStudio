using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v42: drives arbitrary Material properties from the time-of-day keyframes.
    /// Each track stores one value per keyframe (same order as <see cref="TimeOfDay.Keys"/>);
    /// <see cref="TimeOfDayController"/> calls <see cref="Apply"/> every frame with the
    /// interpolated state so the track is sampled with the exact same segment/weight as the sky.
    /// </summary>
    public class TodMaterialAnimator : MonoBehaviour
    {
        [Serializable]
        public class Track
        {
            public string name = "";
            public Material material;
            public string property = "";
            public int type = 0; // 0 = Color, 1 = Float, 2 = Vector
            public Color[] colors;
            public float[] floats;
            public Vector4[] vectors;
        }

        public List<Track> tracks = new List<Track>();
        public bool enabledTracks = true;

        public static TodMaterialAnimator Create(Transform parent)
        {
            var go = new GameObject("TodMaterialAnimator");
            go.transform.SetParent(parent, false);
            return go.AddComponent<TodMaterialAnimator>();
        }

        public void Clear() { tracks.Clear(); }

        public Track AddColor(string name, Material mat, string prop, params Color[] perKey)
        {
            if (mat == null || string.IsNullOrEmpty(prop)) return null;
            var t = new Track { name = name, material = mat, property = prop, type = 0, colors = perKey };
            tracks.Add(t);
            return t;
        }

        public Track AddFloat(string name, Material mat, string prop, params float[] perKey)
        {
            if (mat == null || string.IsNullOrEmpty(prop)) return null;
            var t = new Track { name = name, material = mat, property = prop, type = 1, floats = perKey };
            tracks.Add(t);
            return t;
        }

        public Track AddVector(string name, Material mat, string prop, params Vector4[] perKey)
        {
            if (mat == null || string.IsNullOrEmpty(prop)) return null;
            var t = new Track { name = name, material = mat, property = prop, type = 2, vectors = perKey };
            tracks.Add(t);
            return t;
        }

        /// <summary>Apply all tracks for the given state (segment keyA..keyB, smoothstepped t).</summary>
        public void Apply(TodState s)
        {
            if (!enabledTracks) return;
            for (int i = 0; i < tracks.Count; i++)
            {
                var t = tracks[i];
                if (t == null || t.material == null || string.IsNullOrEmpty(t.property)) continue;
                if (t.type == 0 && t.colors != null && t.colors.Length > 0)
                {
                    Color c = SampleColor(t.colors, s);
                    if (t.material.HasProperty(t.property)) t.material.SetColor(t.property, c);
                }
                else if (t.type == 1 && t.floats != null && t.floats.Length > 0)
                {
                    float f = SampleFloat(t.floats, s);
                    if (t.material.HasProperty(t.property)) t.material.SetFloat(t.property, f);
                }
                else if (t.type == 2 && t.vectors != null && t.vectors.Length > 0)
                {
                    Vector4 v = SampleVector(t.vectors, s);
                    if (t.material.HasProperty(t.property)) t.material.SetVector(t.property, v);
                }
            }
        }

        // Track arrays are addressed by keyframe index; short arrays repeat their last entry.
        static int Idx(int len, int key) { return len <= 0 ? 0 : Mathf.Clamp(key, 0, len - 1); }

        public static Color SampleColor(Color[] arr, TodState s)
        {
            return Color.Lerp(arr[Idx(arr.Length, s.keyA)], arr[Idx(arr.Length, s.keyB)], s.t);
        }

        public static float SampleFloat(float[] arr, TodState s)
        {
            return Mathf.Lerp(arr[Idx(arr.Length, s.keyA)], arr[Idx(arr.Length, s.keyB)], s.t);
        }

        public static Vector4 SampleVector(Vector4[] arr, TodState s)
        {
            return Vector4.Lerp(arr[Idx(arr.Length, s.keyA)], arr[Idx(arr.Length, s.keyB)], s.t);
        }

        /// <summary>
        /// Built-in example tracks for the ocean material: the sea gets colder and darker at night,
        /// warms up at dawn/dusk and foam is reduced after dark. Order matches TimeOfDay.BuildDefaults():
        /// 0 Night, 1 Dawn, 2 Noon, 3 Dusk, 4 Night(wrap).
        /// </summary>
        public void BuildOceanExamples(Material oceanMat)
        {
            if (oceanMat == null) return;
            AddColor("ocean.deep", oceanMat, "_Deep",
                new Color(0.004f, 0.012f, 0.026f),
                new Color(0.020f, 0.060f, 0.090f),
                new Color(0.010f, 0.050f, 0.075f),
                new Color(0.022f, 0.048f, 0.070f),
                new Color(0.004f, 0.012f, 0.026f));
            AddColor("ocean.shallow", oceanMat, "_Shallow",
                new Color(0.010f, 0.038f, 0.065f),
                new Color(0.16f, 0.18f, 0.20f),
                new Color(0.03f, 0.16f, 0.20f),
                new Color(0.18f, 0.13f, 0.13f),
                new Color(0.010f, 0.038f, 0.065f));
            AddColor("ocean.foam", oceanMat, "_FoamColor",
                new Color(0.10f, 0.13f, 0.20f),
                new Color(0.95f, 0.80f, 0.72f),
                new Color(0.85f, 0.92f, 0.95f),
                new Color(0.98f, 0.78f, 0.66f),
                new Color(0.10f, 0.13f, 0.20f));
            AddFloat("ocean.foamBias", oceanMat, "_FoamBias", 0.52f, 0.33f, 0.35f, 0.33f, 0.52f);
        }
    }
}
