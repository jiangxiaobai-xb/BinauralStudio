Shader "SpatialTheater/WindowGlass"
{
    Properties
    {
        _Color ("Tint", Color) = (0.62, 0.80, 0.94, 0.14)
        _Reflect ("Reflection Color", Color) = (0.78, 0.88, 0.98, 1)
        _Fresnel ("Fresnel Strength", Range(0, 1)) = 0.65
        _SunDir ("Sun Dir", Vector) = (-0.35, 0.38, 0.86, 0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            fixed4 _Reflect;
            float _Fresnel;
            float4 _SunDir;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldN : TEXCOORD1;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldN = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 V = normalize(_WorldSpaceCameraPos - i.worldPos);
                float3 N = normalize(i.worldN);
                if (dot(N, V) < 0.0) N = -N;
                float ndv = saturate(dot(N, V));
                float fres = pow(1.0 - ndv, 3.0);
                float3 refl = reflect(-V, N);
                float3 sunDir = normalize(_SunDir.xyz);
                float sd = saturate(dot(reflect(-V, N), sunDir));
                float3 sky = lerp(fixed3(0.62, 0.74, 0.86), fixed3(0.18, 0.38, 0.68), saturate(abs(refl.y)));
                float3 col = lerp(_Color.rgb, _Reflect.rgb * sky * 1.35, fres * _Fresnel);
                col += fixed3(1.0, 0.95, 0.85) * pow(sd, 300.0) * 1.5;
                float alpha = saturate(lerp(_Color.a, 0.55, fres * _Fresnel) + pow(sd, 300.0) * 0.4);
                return fixed4(col, alpha);
            }
            ENDCG
        }
    }
    FallBack Off
}
