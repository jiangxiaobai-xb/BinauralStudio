Shader "SpatialTheater/Sand"
{
    Properties
    {
        _ColorDry ("Dry Sand", Color) = (0.92, 0.82, 0.63, 1)
        _ColorWet ("Wet Sand", Color) = (0.42, 0.33, 0.22, 1)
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

                // v42.5: real ocean wave height at this xz (same two cascades + shore attenuation as Ocean.shader)
                float2 o_uv0 = wp / _ST_Lengths.x + 0.5;
                float2 o_uv1 = wp / _ST_Lengths.y + 0.5;
                float4 o_d0 = tex2D(_ST_Disp0, o_uv0);
                float4 o_d1 = tex2D(_ST_Disp1, o_uv1);
                float shoreW = -2.0 + 2.5 * (0.5 - 0.5 * cos(wp.x * 0.06)) + 0.6 * sin(wp.x * 0.19 + 0.5);
                float shoreAtten = lerp(0.18, 1.0, smoothstep(0.0, 32.0, wp.y - shoreW));
                float waveY = (o_d0.y + o_d1.y * 0.35) * _ST_WaveAmp * shoreAtten;

                // wet band near / below the waterline (waterline follows the displaced wave surface)
                float h = i.worldPos.y - _WaterLevel - waveY;
                float wet = smoothstep(0.85, 0.06, h);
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

                // ---- shoreline foam (v42.4): two soft, noise-eroded lapping bands + fine bubbles
                float t = _Time.y;
                // small residual swash on top of the real wave field (was the only motion before, now just a fine offset)
                float rim1 = sin(wp.x * 0.23 + t * 0.55) * 0.05 + o_d1.y * _ST_WaveAmp * 0.35;
                float rim2 = sin(wp.x * 0.31 - t * 0.47 + 2.3) * 0.04 + sin(wp.x * 0.12 + t * 0.23) * 0.06;
                float d1 = h - 0.085 - rim1;
                float d2 = h - 0.20 - rim2;
                float n1 = fbm(wp * float2(1.6, 2.4) + float2(t * 0.22, -t * 0.35));
                float n2 = fbm(wp * 5.5 + float2(-t * 0.15, t * 0.28) + 7.3);
                float n = n1 * 0.62 + n2 * 0.38;
                float aa = max(fwidth(h), 0.015);
                // main band: feathered, eroded by noise -> lacey, translucent instead of a solid stripe
                float band1 = smoothstep(0.26 + aa, 0.02, abs(d1));
                float lace1 = smoothstep(0.30, 0.68, n + (0.55 - abs(d1) * 1.6) * 0.30);
                float foam1 = band1 * lace1;
                // thin secondary swash line further up the sand
                float band2 = smoothstep(0.13 + aa, 0.0, abs(d2));
                float lace2 = smoothstep(0.44, 0.80, n2 + (0.45 - abs(d2) * 2.2) * 0.28);
                float foam2 = band2 * lace2 * 0.5;
                float foam = saturate(max(foam1, foam2));
                // fade foam as it dries/further above the waterline
                foam *= saturate(1.0 - smoothstep(0.22, 0.40, h));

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
