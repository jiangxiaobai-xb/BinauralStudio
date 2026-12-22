Shader "SpatialTheater/GlassUI"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Rect ("Rect (w,h,radius,0)", Vector) = (400,300,18,0)
        _Blur ("Blur", Float) = 7.0
        _Refraction ("Refraction", Float) = 0.020
        _Edge ("Edge Width", Float) = 26.0
        _Sat ("Saturation", Float) = 1.35
        _Bright ("Brightness", Float) = 1.04
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        GrabPass { }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _GrabTexture;
            float4 _GrabTexture_TexelSize;
            fixed4 _Color;
            float4 _Rect;
            float _Blur, _Refraction, _Edge, _Sat, _Bright;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 texcoord : TEXCOORD0;
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 grabPos : TEXCOORD0;
                float2 local : TEXCOORD1;
                float2 uvq : TEXCOORD2;
                fixed4 color : COLOR;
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

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.grabPos = ComputeGrabScreenPos(o.pos);
                o.local = v.vertex.xy;
                o.uvq = v.texcoord.xy;
                o.color = v.color * _Color;
                return o;
            }

            // distance to rounded rect (negative inside)
            float sdRoundBox(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - b + r;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float w = _Rect.x, h = _Rect.y, rad = _Rect.z;
                float2 lp = (i.uvq - 0.5) * float2(w, h);   // centered quad-space px
                float2 half = float2(w, h) * 0.5;
                float sdf = sdRoundBox(lp, half, rad);
                float aa = 1.0;
                float alpha = saturate(-sdf / aa + 0.5);
                if (alpha <= 0.001) discard;

                // screen UV with platform flip handling
                float2 suv = i.grabPos.xy / i.grabPos.w;

                // ---- glass edge lens / refraction: bend samples near the border (wider, smoother bevel)
                float edgeDist = saturate(-sdf / _Edge);                 // 1 at border → 0 inside
                float bevel = 1.0 - edgeDist;
                float2 nrm = normalize(lp + 1e-4) * bevel;
                nrm += float2(vnoise(suv * 55.0) - 0.5, vnoise(suv * 55.0 + 37.0) - 0.5) * 0.25;
                float bendAmt = smoothstep(0.0, 0.7, bevel) * (bevel * bevel);
                float2 offs = nrm * _Refraction * bendAmt;

                // ---- frosted blur: 3-ring gaussian taps (soft, heavy diffusion)
                float2 texel = _GrabTexture_TexelSize.xy;
                float3 acc = 0;
                float wsum = 0;
                float2 c0 = suv + offs;
                acc += tex2D(_GrabTexture, c0).rgb * 1.15;
                wsum += 1.15;
                for (int k = 0; k < 8; k++)
                {
                    float ang = k * 0.785398 + 0.2;
                    float2 dir = float2(cos(ang), sin(ang));
                    acc += tex2D(_GrabTexture, c0 + dir * (texel * _Blur * 1.0)).rgb * 1.0;
                    wsum += 1.0;
                    float ang2 = ang + 0.3927;
                    float2 dir2 = float2(cos(ang2), sin(ang2));
                    acc += tex2D(_GrabTexture, c0 + dir2 * (texel * _Blur * 1.9)).rgb * 0.7;
                    wsum += 0.7;
                    acc += tex2D(_GrabTexture, c0 + dir * (texel * _Blur * 2.9)).rgb * 0.4;
                    wsum += 0.4;
                }
                float3 glass = acc / wsum;
                // subtle chromatic dispersion along the refracting edge
                float ca = bendAmt * _Refraction * 1.8;
                float3 glassR = tex2D(_GrabTexture, c0 + nrm * (ca + _Refraction * 0.0)).rgb;
                float3 glassB = tex2D(_GrabTexture, c0 - nrm * ca).rgb;
                glass.r = lerp(glass.r, glassR.r, 0.35 * bendAmt);
                glass.b = lerp(glass.b, glassB.b, 0.35 * bendAmt);

                // ---- Apple vibrancy: boost saturation + slight brightness
                float lum = dot(glass, float3(0.2126, 0.7152, 0.0722));
                glass = lerp(float3(lum, lum, lum), glass, _Sat) * _Bright;
                // fine frosted grain / dither so the blur never bands
                glass += (hash21(suv * 512.0 + _Time.y * 0.13) - 0.5) * 0.012;

                // ---- dark tinted glass overlay (Image vertex color is the glass tint)
                float tintA = i.color.a;
                float3 tint = i.color.rgb;
                fixed4 col;
                col.rgb = lerp(glass * 0.72, tint, 0.55 * tintA);

                // ---- soft edge sheen instead of a hard white line (wide gradient, strongest on top edge)
                float topLight = saturate(lp.y / half.y * 0.5 + 0.55);
                float sheen = pow(bevel, 3.0) * (0.045 + 0.075 * topLight);
                col.rgb += float3(1.0, 1.0, 1.0) * sheen;
                // gentle outer darkening (bevel thickness)
                col.rgb *= 1.0 - pow(bevel, 5.0) * 0.12;

                col.a = alpha * saturate(tintA * 0.90 + 0.10);
                return col;
            }
            ENDCG
        }
    }
    Fallback Off
}
