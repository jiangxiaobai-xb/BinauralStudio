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

                // wet band near / below the waterline
                float h = i.worldPos.y - _WaterLevel;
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

                // lapping foam at the waterline
                float t = _Time.y;
                float lap = sin(wp.x * 0.35 + t * 0.7) * 0.12 + sin(wp.x * 0.11 - t * 0.45) * 0.18;
                float foamLine = smoothstep(0.75, 0.0, abs(h - 0.06 - lap));
                float foamNoise = fbm(wp * 1.3 + float2(t * 0.25, -t * 0.4));
                float foam = saturate(foamLine * smoothstep(0.15, 0.55, foamNoise) * 2.6);
                foam = max(foam, saturate(smoothstep(0.16, 0.0, abs(h - 0.04 - lap)) * 0.85));

                float3 N = normalize(i.worldN);
                float3 L = normalize(_WorldSpaceLightPos0.xyz);
                float ndl = saturate(dot(N, L));
                float3 light = _LightColor0.rgb * (0.25 + ndl * 0.85) + ShadeSH9(float4(N, 1)) * 0.6;
                float3 lit = sand * light;
                // v42.3: shoreline foam follows the scene light (was hardcoded white -> glowed at night)
                lit = lerp(lit, float3(0.97, 0.99, 1.0) * light * 1.35, foam);

                fixed4 o = fixed4(lit, 1);
                UNITY_APPLY_FOG(i.fogCoord, o);
                return o;
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
