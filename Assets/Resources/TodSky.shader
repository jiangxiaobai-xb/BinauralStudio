// v42 — self-written procedural time-of-day skybox.
// Driven by global shader parameters set from TimeOfDayController (TimeOfDay.ApplyGlobals):
//   _ST_TodZenith / _ST_TodHorizon / _ST_TodGround (Color)
//   _ST_TodSunDir (Vector xyz) / _ST_TodSunColor (Color) / _ST_TodSunIntensity (Float)
//   _ST_TodStars (Float 0..1) / _ST_TodCloudAmount (Float 0..1) / _ST_TodCloudColor (Color)
// Gradient sky + sun disk & glow + procedural stars + simple animated fbm clouds.
Shader "SpatialTheater/TodSky"
{
    Properties
    {
        _Zenith ("Zenith (fallback)", Color) = (0.16, 0.36, 0.68, 1)
        _Horizon ("Horizon (fallback)", Color) = (0.62, 0.74, 0.86, 1)
        _Ground ("Ground (fallback)", Color) = (0.05, 0.11, 0.16, 1)
        _SunColor ("Sun Color (fallback)", Color) = (1, 0.95, 0.85, 1)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            // globals (set by TimeOfDayController)
            float4 _ST_TodZenith;
            float4 _ST_TodHorizon;
            float4 _ST_TodGround;
            float4 _ST_TodSunDir;
            float4 _ST_TodSunColor;
            float _ST_TodSunIntensity;
            float _ST_TodStars;
            float _ST_TodCloudAmount;
            float4 _ST_TodCloudColor;

            // per-material fallbacks (unused when globals are driven, kept for editor preview)
            float4 _Zenith;
            float4 _Horizon;
            float4 _Ground;
            float4 _SunColor;

            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            float hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float vnoise(float2 p)
            {
                float2 ip = floor(p);
                float2 fp = frac(p);
                fp = fp * fp * (3.0 - 2.0 * fp);
                float a = hash13(float3(ip, 0.0));
                float b = hash13(float3(ip + float2(1.0, 0.0), 0.0));
                float c = hash13(float3(ip + float2(0.0, 1.0), 0.0));
                float d = hash13(float3(ip + float2(1.0, 1.0), 0.0));
                return lerp(lerp(a, b, fp.x), lerp(c, d, fp.x), fp.y);
            }

            float fbm(float2 p)
            {
                float s = 0.0, a = 0.5;
                for (int i = 0; i < 5; i++)
                {
                    s += a * vnoise(p);
                    p = p * 2.03 + float2(11.7, 5.3);
                    a *= 0.5;
                }
                return s;
            }

            // one layer of procedural stars on a direction-space grid
            float starLayer(float3 d, float scale, float density, float t, float seed)
            {
                float3 p = d * scale + seed;
                float3 ip = floor(p);
                float3 fp = frac(p) - 0.5;
                float h = hash13(ip);
                float on = step(1.0 - density, h);
                float dist = length(fp);
                float b = smoothstep(0.34, 0.02, dist);
                float tw = 0.65 + 0.35 * sin(t * 2.2 + h * 173.0);
                return on * b * b * tw * (0.4 + 0.6 * frac(h * 37.0));
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 sdir = normalize(_ST_TodSunDir.xyz + float3(0.0001, 0.0001, 0.0001));
                float h = saturate(d.y);

                // --- gradient sky
                float3 col = lerp(_ST_TodHorizon.rgb, _ST_TodZenith.rgb, pow(h, 0.45));
                if (d.y < 0.0)
                    col = lerp(_ST_TodHorizon.rgb * 0.75, _ST_TodGround.rgb, saturate(-d.y * 3.0));

                // --- sun disk + halo (fades out below the horizon)
                float sunUp = saturate(sdir.y * 8.0 + 0.25);
                float sd = saturate(dot(d, sdir));
                float3 sunGlow = _ST_TodSunColor.rgb * _ST_TodSunIntensity;
                col += sunGlow * sunUp * (pow(sd, 1600.0) * 16.0 + pow(sd, 48.0) * 0.42 + pow(sd, 5.0) * 0.10);

                // warm band on the horizon around the sun azimuth (only near horizon)
                float2 dxz = d.xz / max(length(d.xz), 0.0001);
                float2 sxz = sdir.xz / max(length(sdir.xz), 0.0001);
                float az = saturate(dot(dxz, sxz));
                col += _ST_TodSunColor.rgb * _ST_TodSunIntensity * 0.22 * pow(az, 4.0) * pow(saturate(1.0 - h), 4.0) * saturate(sdir.y * 5.0 + 0.35);

                // --- stars (above horizon, hidden by clouds)
                float stars = 0.0;
                float starMask = _ST_TodStars * saturate(d.y * 6.0);
                if (starMask > 0.001)
                {
                    float t = _Time.y;
                    stars += starLayer(d, 120.0, 0.10, t, 0.0);
                    stars += starLayer(d, 210.0, 0.07, t, 17.0) * 0.8;
                    stars += starLayer(d, 340.0, 0.05, t, 41.0) * 0.55;
                }

                // --- simple procedural clouds (fbm on a planar projection, drifting with time)
                float cloud = 0.0;
                if (_ST_TodCloudAmount > 0.001 && d.y > -0.02)
                {
                    float2 cuv = d.xz / max(d.y + 0.18, 0.08) * 0.55;
                    cuv += float2(_Time.y * 0.006, _Time.y * 0.0025);
                    float n = fbm(cuv * 1.25 + 13.7);
                    float thr = lerp(0.88, 0.42, saturate(_ST_TodCloudAmount));
                    cloud = smoothstep(thr, thr + 0.22, n);
                    cloud *= saturate(d.y * 5.0 + 0.15);
                    float3 ccol = lerp(_ST_TodCloudColor.rgb * 0.72, _ST_TodCloudColor.rgb, saturate(d.y * 2.5));
                    // a little golden edge towards the sun
                    ccol += _ST_TodSunColor.rgb * _ST_TodSunIntensity * pow(saturate(dot(d, sdir)), 3.0) * 0.25;
                    col = lerp(col, ccol, cloud * 0.82);
                }

                // stars behind clouds
                col += stars * starMask * (1.0 - cloud * 0.92) * float3(0.85, 0.90, 1.0);

                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
