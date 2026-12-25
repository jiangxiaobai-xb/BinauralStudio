// v42.7 — persistent swash/foam history map (top-down over the beach).
// R = foam timer (1 = just wetted / underwater, decays to 0 after the water leaves)
// G = wetness timer (slower decay, keeps the wet-sand look after the wave receded)
// Updated every frame by OceanScene via Graphics.Blit(prev -> dst, this material).
Shader "SpatialTheater/Swash"
{
    Properties
    {
        _Prev ("Previous", 2D) = "black" {}
        _Box ("Box (x0,z0,sizeX,sizeZ)", Vector) = (-32, -8, 64, 16)
        _WaterLevel ("Water Level", Float) = -0.5
        _FoamLinger ("Foam Linger (s)", Float) = 3.0
        _WetLinger ("Wet Linger (s)", Float) = 5.0
        _Dt ("Delta Time", Float) = 0.016
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _Prev;
            float4 _Box;
            float _WaterLevel, _FoamLinger, _WetLinger, _Dt;
            sampler2D _ST_Disp0, _ST_Disp1;
            float4 _ST_Lengths;
            float _ST_WaveAmp;
            float _ST_SwashY;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            // same terrain formula as OceanScene.BeachShoreZ / BeachHeight
            float ShoreZ(float x)
            {
                return -2.0 + 2.5 * (0.5 - 0.5 * cos(x * 0.06)) + 0.6 * sin(x * 0.19 + 0.5);
            }
            float BeachH(float x, float z)
            {
                float d = ShoreZ(x) - z;
                float h;
                if (d < 0.0) { h = -0.55 + d * 0.9; h = max(h, -9.0); }
                else if (d < 3.0) { float t = d / 3.0; h = lerp(-0.55, 0.0, t * t * (3.0 - 2.0 * t)); }
                else
                {
                    h = min(1.2, (d - 3.0) * 0.05);
                    float bump = saturate((d - 3.0) / 10.0);
                    h += bump * (sin(x * 0.11) * 0.16 + sin(z * 0.07 + 1.3) * 0.12);
                    h += bump * sin(x * 0.47 + z * 0.33) * 0.04;
                }
                if (x >= -6.3 && x <= 6.3 && z >= -5.75 && z <= 4.95 && h > -0.07) h = -0.07;
                float side = max(0.0, abs(x) - 52.0);
                h -= side * 0.22;
                return h;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 wp = float2(_Box.x + i.uv.x * _Box.z, _Box.y + i.uv.y * _Box.w);
                float sandY = BeachH(wp.x, wp.y);

                float4 d0 = tex2D(_ST_Disp0, wp / _ST_Lengths.x + 0.5);
                float4 d1 = tex2D(_ST_Disp1, wp / _ST_Lengths.y + 0.5);
                float shoreW = ShoreZ(wp.x);
                float atten = lerp(0.18, 1.0, smoothstep(0.0, 32.0, wp.y - shoreW));
                // v42.9: mirror the ocean mesh vertex exactly: y = displacement, crests clamped at -0.06
                // (same as Ocean.shader vert) so the swash area stops where the water really stops,
                // including when the user changes the wave-height multiplier.
                // oceanRoot sits at y = _WaterLevel (-0.5); the vert shader clamps its (relative)
                // displacement at -0.06 -> world surface = _WaterLevel + min(disp, -0.06)
                float disp = (d0.y + d1.y * 0.35) * _ST_WaveAmp * atten;
                // Ocean.shader vert clamps AFTER the object transform: world y = min(-0.5 + disp, -0.06)
                float surfY = min(_WaterLevel + disp, -0.06) + _ST_SwashY;
                float h = sandY - surfY;   // < 0 = underwater

                float2 prev = tex2D(_Prev, i.uv).rg;
                float flooded = smoothstep(0.012, -0.012, h);
                // when the water is here the timers are reset to 1; after it leaves they tick down
                float foam = lerp(max(prev.r - _Dt / max(0.1, _FoamLinger), 0.0), 1.0, flooded);
                float wet = lerp(max(prev.g - _Dt / max(0.1, _WetLinger), 0.0), 1.0, flooded);
                return fixed4(foam, wet, 0.0, 1.0);
            }
            ENDCG
        }
    }
}
