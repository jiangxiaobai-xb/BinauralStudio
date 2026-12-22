Shader "SpatialTheater/Firefly"
{
    Properties
    {
        _Intensity ("Intensity", Float) = 1.05
        _WindStrength ("Wind Strength", Float) = 0.9
        _Size ("Size", Float) = 0.13
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+20" "IgnoreProjector"="True" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            float _Intensity, _WindStrength, _Size;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;     // corner offset (-0.5..0.5)
                fixed4 color : COLOR;      // rgb = tint, a = phase
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                float phase : TEXCOORD1;
                float twinkle : TEXCOORD2;
                UNITY_FOG_COORDS(3)
            };

            float hash11(float p) { return frac(sin(p * 127.1) * 43758.5453); }

            v2f vert(appdata v)
            {
                v2f o;
                float3 center = mul(unity_ObjectToWorld, v.vertex).xyz;
                float ph = v.color.a * 6.2831853;
                float t = _Time.y;

                // drift: follows the same rolling wind as the grass + lazy float/bob
                float gust = sin(t * 1.45 + center.x * 0.16 + center.z * 0.11)
                           + 0.45 * sin(t * 1.45 * 2.3 + center.x * 0.55 - center.z * 0.4);
                center.x += (gust * 0.30 + sin(t * 0.7 + ph) * 0.35) * _WindStrength;
                center.z += (gust * 0.16 + cos(t * 0.6 + ph * 1.7) * 0.30) * _WindStrength;
                center.y += sin(t * 1.2 + ph) * 0.22 + sin(t * 2.7 + ph * 2.1) * 0.07;

                // camera-facing billboard
                float3 rightW = normalize(float3(UNITY_MATRIX_V[0][0], UNITY_MATRIX_V[1][0], UNITY_MATRIX_V[2][0]));
                float3 upW = normalize(float3(UNITY_MATRIX_V[0][1], UNITY_MATRIX_V[1][1], UNITY_MATRIX_V[2][1]));
                float sz = _Size * (0.65 + 0.7 * hash11(center.x * 3.1 + center.z * 7.7));
                float3 wp = center + rightW * v.uv.x * sz + upW * v.uv.y * sz;

                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                o.uv = v.uv;
                o.color = v.color;
                o.phase = ph;
                o.twinkle = 0.55 + 0.45 * sin(t * 2.1 + ph * 1.3);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float r = length(i.uv) * 2.0;
                if (r > 1.0) discard;
                float core = saturate(1.0 - r);
                float halo = pow(core, 2.4);
                float a = saturate(pow(core, 2.6) * 1.15 + pow(core, 8.0) * 0.35) * i.twinkle;
                float3 col = i.color.rgb * ((0.85 + 0.45 * halo) * _Intensity);
                fixed4 o = fixed4(col, a);
                UNITY_APPLY_FOG(i.fogCoord, o);
                return o;
            }
            ENDCG
        }
    }
    Fallback Off
}
