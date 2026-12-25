Shader "SpatialTheater/Sand"
{
    Properties
    {
        _ColorDry ("Dry Sand", Color) = (0.92, 0.82, 0.63, 1)
        _ColorWet ("Wet Sand", Color) = (0.64, 0.54, 0.38, 1)
        _GrassA ("Grass A", Color) = (0.40, 0.69, 0.29, 1)
        _GrassB ("Grass B", Color) = (0.62, 0.83, 0.40, 1)
        _WaterLevel ("Water Level", Float) = -0.5
        _GrainScale ("Grain Scale", Float) = 3.5
        _FoamWidth ("Foam Width", Float) = 1.2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 150

        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            #include "Lighting.cginc"

            fixed4 _ColorDry, _ColorWet, _GrassA, _GrassB;
            float _WaterLevel, _GrainScale, _FoamWidth;
            // v42.5: ocean wave field (set globally by OceanScene) so surf follows the real waves
            sampler2D _ST_Disp0, _ST_Disp1;
            float4 _ST_Lengths;
            float _ST_WaveAmp;
            float _ST_SwashY;   // v42.11: user slider offset for foam/wet waterline
            // v42.7: persistent swash history map (R foam timer, G wet timer) + box mapping
            sampler2D _ST_Swash;
            float4 _ST_SwashBox;   // x0, z0, invW, invH
            float _ST_SwashOn;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldN : TEXCOORD1;
                UNITY_FOG_COORDS(2)
            };

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i), b = hash21(i + float2(1, 0));
                float c = hash21(i + float2(0, 1)), d = hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }
            float fbm(float2 p)
            {
                float v = 0.0, a = 0.5;
                for (int i = 0; i < 4; i++) { v += a * vnoise(p); p = p * 2.03 + 17.1; a *= 0.5; }
                return v;
            }

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldN = UnityObjectToWorldNormal(v.normal);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 wp = i.worldPos.xz;
                float2 gp = wp * _GrainScale;
                // fine grain speckle
                float grain = vnoise(gp * 7.0) * 0.10 + vnoise(gp * 23.0) * 0.06 + fbm(gp * 0.9) * 0.06;
                // wind ripples / sand streaks along shore
                float rip = fbm(wp * float2(0.55, 0.28) + float2(0.0, fbm(wp * 0.12) * 3.0));
                float bands = sin(wp.y * 2.4 + rip * 6.0) * 0.5 + 0.5;
                float shade = 0.86 + 0.10 * rip + 0.05 * bands + grain - 0.05;

                // v42.6: real ocean wave height here (same 2 cascades + shore attenuation as Ocean.shader).
                // Waves travel from sea (+z) to shore, so the seaward sample ~= where this point was a moment ago;
                // the high-water mark of that window gives the run-up line.
                float2 o_uv0 = wp / _ST_Lengths.x + 0.5;
                float2 o_uv1 = wp / _ST_Lengths.y + 0.5;
                float4 o_d0 = tex2D(_ST_Disp0, o_uv0);
                float4 o_d1 = tex2D(_ST_Disp1, o_uv1);
                float2 seaOff = float2(0.0, 2.5);
                float4 o_d0p = tex2D(_ST_Disp0, (wp + seaOff) / _ST_Lengths.x + 0.5);
                float4 o_d1p = tex2D(_ST_Disp1, (wp + seaOff) / _ST_Lengths.y + 0.5);
                float shoreW = -2.0 + 2.5 * (0.5 - 0.5 * cos(wp.x * 0.06)) + 0.6 * sin(wp.x * 0.19 + 0.5);
                float shoreAtten = lerp(0.18, 1.0, smoothstep(0.0, 32.0, wp.y - shoreW));
                // v42.10: exact ocean vertex height: oceanRoot is at y=_WaterLevel(-0.5) and the
                // vert shader clamps the relative displacement at -0.06
                float surfY = _WaterLevel + min((o_d0.y + o_d1.y * 0.35) * _ST_WaveAmp * shoreAtten, -0.06) + _ST_SwashY;
                float surfYp = _WaterLevel + min((o_d0p.y + o_d1p.y * 0.35) * _ST_WaveAmp * shoreAtten, -0.06) + _ST_SwashY;

                // height relative to the current surface and to the run-up line (hRun <= h)
                float h = i.worldPos.y - surfY;
                float hRun = i.worldPos.y - max(surfY, surfYp);
                // v42.7: swash history map (foam lingers for a few seconds after the water leaves)
                float2 suv = (wp - _ST_SwashBox.xy) * _ST_SwashBox.zw;
                float2 sw = tex2D(_ST_Swash, suv).rg;
                float inSw = saturate(min(min(suv.x, 1.0 - suv.x), min(suv.y, 1.0 - suv.y)) * 300.0);
                sw *= inSw;
                float wet = max(smoothstep(0.85, 0.06, hRun), smoothstep(0.05, 0.85, sw.g));
                float3 sand = lerp(_ColorDry.rgb * shade, _ColorWet.rgb * (0.8 + 0.25 * grain), wet);

                // Sky-style soft green meadow inland (shore curve matches OceanScene.BeachShoreZ)
                float shore = -2.0 + 2.5 * (0.5 - 0.5 * cos(wp.x * 0.06)) + 0.6 * sin(wp.x * 0.19 + 0.5);
                float inland = shore - wp.y;
                float gn = fbm(wp * 0.09 + 11.0);
                float grassMask = smoothstep(8.5, 14.5, inland + (gn - 0.5) * 7.0);
                float patch = fbm(wp * 0.38 + 3.0);
                float3 grass = lerp(_GrassA.rgb, _GrassB.rgb, patch) * (0.82 + 0.30 * rip + 0.10 * bands + grain * 0.6);
                // tiny stylized flowers / light flecks in the grass
                float fl = hash21(floor(wp * 9.0));
                float2 cell = frac(wp * 9.0) - 0.5;
                float fdot = saturate(1.0 - length(cell) * 6.0);
                float flower = step(0.965, fl) * fdot * grassMask;
                grass = lerp(grass, float3(0.98, 0.95, 0.72), flower * 0.9);
                sand = lerp(sand, grass, grassMask);

                // ---- shoreline foam (v42.6): appears on the sand the wave has just left behind
                // (between the current waterline and the run-up line), i.e. while the water is receding;
                // no white band while the wave is still rising.
                float t = _Time.y;
                float n1 = fbm(wp * float2(1.6, 2.4) + float2(t * 0.22, -t * 0.35));
                float n2 = fbm(wp * 5.5 + float2(-t * 0.15, t * 0.28) + 7.3);
                float n = n1 * 0.62 + n2 * 0.38;
                float aa = max(fwidth(h), 0.015);

                // v42.7: foam lives where the swash map's timer is still warm (water has just left),
                // eroded by noise into a lacey pattern; a thin edge stays at the live waterline.
                float foamHist = smoothstep(0.06, 0.55, sw.r);
                float lace = smoothstep(0.26, 0.72, n + 0.40 * sw.r);
                float foamHistLace = foamHist * lace * saturate(sw.r * 1.4);
                float foamEdge = smoothstep(0.040 + aa, 0.0, abs(h)) * smoothstep(0.22, 0.58, n2) * 0.45;
                float foam = saturate(max(foamHistLace, foamEdge));
                // fallback when the swash map is unavailable (shader missing): simple fading band
                if (_ST_SwashOn < 0.5)
                {
                    float inBand = smoothstep(aa, 0.05, h) * smoothstep(aa, 0.06, -hRun);
                    foam = saturate(max(inBand * smoothstep(0.28, 0.72, n) * saturate((max(surfY, surfYp) - surfY) / 0.10), foamEdge));
                }


                float3 N = normalize(i.worldN);
                float3 L = normalize(_WorldSpaceLightPos0.xyz);
                float ndl = saturate(dot(N, L));
                float3 light = _LightColor0.rgb * (0.25 + ndl * 0.85) + ShadeSH9(float4(N, 1)) * 0.6;
                float3 lit = sand * light;
                // v42.3/v42.4: foam is lit by the scene (no hardcoded white) and slightly translucent
                float3 foamCol = lerp(float3(0.76, 0.83, 0.90), float3(0.95, 0.97, 1.0), saturate(n1 * 1.2));
                lit = lerp(lit, foamCol * light * 1.25, foam * 0.8);

                fixed4 o = fixed4(lit, 1);
                UNITY_APPLY_FOG(i.fogCoord, o);
                return o;
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
