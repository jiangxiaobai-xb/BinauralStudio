// v40.7: screen material with aspect-fit (letterbox / pillarbox) support.
// _Aspect = (invSx, invSy, offX, offY): UV remap that shrinks the picture into the
// correct aspect region of the 16:9 quad; everything outside [0,1] is drawn black.
Shader "SpatialTheater/VideoScreen"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "black" {}
        _Aspect ("Aspect (invSx, invSy, offX, offY)", Vector) = (1, 1, 0, 0)
    }

    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv  : TEXCOORD0;
            };

            sampler2D _MainTex;
            float4 _Aspect;

            v2f vert (appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy * _Aspect.xy + _Aspect.zw;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv);
                float mask = step(0.0, i.uv.x) * step(i.uv.x, 1.0) * step(0.0, i.uv.y) * step(i.uv.y, 1.0);
                c.rgb *= mask;
                c.a = 1.0;
                return c;
            }
            ENDCG
        }
    }
}
