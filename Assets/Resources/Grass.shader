Shader "SpatialTheater/Grass"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.19, 0.39, 0.12, 1)
        _TipColor ("Tip Color", Color) = (0.60, 0.83, 0.36, 1)
        _WindStrength ("Wind Strength", Float) = 0.16
        _WindSpeed ("Wind Speed", Float) = 1.45
        _MaskThreshold ("Mask Cutoff", Float) = 0.47
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+10" }
        Cull Off
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            #include "Lighting.cginc"

            fixed4 _BaseColor, _TipColor;
            float _WindStrength, _WindSpeed, _MaskThreshold;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float2 uv : TEXCOORD1;
                fixed4 color : COLOR;
                float mask : TEXCOORD2;
                UNITY_FOG_COORDS(3)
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
            float fbm3(float2 p)
            {
                float v = 0.0, a = 0.5;
                for (int i = 0; i < 3; i++) { v += a * vnoise(p); p = p * 2.03 + 17.1; a *= 0.5; }
                return v;
            }
            // Sky-style grass mask: large clumps + bare gaps + medium tufts
            float GrassMask(float2 p)
            {
                float big = fbm3(p * 0.075 + 4.0);          // 稀疏秃斑 / 茂密草团
                float mid = fbm3(p * 0.23 + 19.0);          // 中等草簇
                return saturate(big * 0.72 + mid * 0.28);
            }

            v2f vert(appdata v)
            {
                v2f o;
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float m = GrassMask(wp.xz);
                // 1) density mask: blades in sparse patches sink under the ground
                float keep = smoothstep(_MaskThreshold - 0.06, _MaskThreshold + 0.08, m);
                wp.y -= (1.0 - keep) * 3.0;
                // 2) height mask: shorter in sparse patches, taller in dense clumps (proxy shrink via tip pull)
                float bend = v.uv.y * v.uv.y;
                wp.y -= v.uv.y * (1.0 - lerp(0.45, 1.0, smoothstep(_MaskThreshold, 0.75, m))) * 0.12;
                // wind: travelling gust wave + flutter
                float t = _Time.y * _WindSpeed;
                float gust = sin(t + wp.x * 0.16 + wp.z * 0.11)
                           + 0.45 * sin(t * 2.3 + wp.x * 0.55 - wp.z * 0.4);
                float flutter = sin(t * 4.1 + wp.x * 2.7 + wp.z * 1.9) * 0.25;
                float sway = (gust * 0.75 + flutter) * _WindStrength * bend;
                wp.x += sway;
                wp.z += sway * 0.55;
                wp.y -= abs(sway) * 0.18 * bend;
                o.worldPos = wp;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                o.uv = v.uv;
                o.color = v.color;
                o.mask = m;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 col = lerp(_BaseColor.rgb, _TipColor.rgb, smoothstep(0.0, 1.0, i.uv.y));
                col *= i.color.rgb;
                // mask-driven tint: sparse patches more yellow/dry, dense clumps deep green
                float dm = smoothstep(0.45, 0.78, i.mask);
                col = lerp(col * float3(1.10, 1.02, 0.82), col * float3(0.92, 1.02, 0.92), dm);
                float3 L = normalize(_WorldSpaceLightPos0.xyz);
                float3 V = normalize(_WorldSpaceCameraPos - i.worldPos);
                float wrap = saturate(dot(float3(0, 1, 0), L) * 0.5 + 0.5);
                float trans = pow(saturate(dot(-L, V) * 0.5 + 0.5), 2.0);
                float3 lit = col * (_LightColor0.rgb * (0.35 + 0.65 * wrap) + ShadeSH9(float4(0, 1, 0, 1)) * 0.55);
                lit += col * float3(1.0, 0.95, 0.55) * trans * 0.22;
                fixed4 o = fixed4(lit, 1);
                UNITY_APPLY_FOG(i.fogCoord, o);
                return o;
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
