Shader "SpatialTheater/OceanSky"
{
    Properties
    {
        _SunDir ("Sun Dir", Vector) = (0.3, 0.5, 0.8, 0)
        _SunColor ("Sun Color", Color) = (1, 0.95, 0.85, 1)
        _Horizon ("Horizon Color", Color) = (0.62, 0.74, 0.86, 1)
        _Zenith ("Zenith Color", Color) = (0.16, 0.36, 0.68, 1)
        _Ground ("Ground Color", Color) = (0.05, 0.11, 0.16, 1)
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

            float4 _SunDir;
            float4 _SunColor;
            float4 _Horizon;
            float4 _Zenith;
            float4 _Ground;

            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 sunDir = normalize(_SunDir.xyz);
                float h = saturate(d.y);
                float3 col = lerp(_Horizon.rgb, _Zenith.rgb, pow(h, 0.45));
                if (d.y < 0.0)
                    col = lerp(_Horizon.rgb * 0.75, _Ground.rgb, saturate(-d.y * 3.0));
                float sd = saturate(dot(d, sunDir));
                col += _SunColor.rgb * (pow(sd, 1400.0) * 18.0 + pow(sd, 40.0) * 0.45 + pow(sd, 4.0) * 0.12);
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
