Shader "SpatialTheater/Ocean"
{
    Properties
    {
        _Disp0 ("Disp0", 2D) = "black" {}
        _Disp1 ("Disp1", 2D) = "black" {}
        _Disp2 ("Disp2", 2D) = "black" {}
        _Disp3 ("Disp3", 2D) = "black" {}
        _Slope0 ("Slope0", 2D) = "black" {}
        _Slope1 ("Slope1", 2D) = "black" {}
        _Slope2 ("Slope2", 2D) = "black" {}
        _Slope3 ("Slope3", 2D) = "black" {}
        _Lengths ("Cascade Lengths", Vector) = (600, 85, 12, 2.1)
        _SunDir ("Sun Dir", Vector) = (0.3, 0.5, 0.8, 0)
        _SunColor ("Sun Color", Color) = (1, 0.95, 0.85, 1)
        _Deep ("Deep Color", Color) = (0.010, 0.050, 0.075, 1)
        _Shallow ("Shallow Color", Color) = (0.03, 0.16, 0.20, 1)
        _FoamColor ("Foam Color", Color) = (0.85, 0.92, 0.95, 1)
        _Horizon ("Horizon Color", Color) = (0.62, 0.74, 0.86, 1)
        _Zenith ("Zenith Color", Color) = (0.16, 0.36, 0.68, 1)
        _FoamBias ("Foam Bias", Float) = 0.35
        _WaveAmp ("Wave Amp", Float) = 0.55
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            sampler2D _Disp0, _Disp1, _Disp2, _Disp3;
            sampler2D _Slope0, _Slope1, _Slope2, _Slope3;
            float4 _Lengths;
            float4 _SunDir;
            float4 _SunColor;
            float4 _Deep;
            float4 _Shallow;
            float4 _FoamColor;
            float4 _Horizon;
            float4 _Zenith;
            float _FoamBias;
            float _WaveAmp;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float4 projPos : TEXCOORD1;
                float3 cascadeDisp : TEXCOORD2;
            };

            float CascadeLength(int i)
            {
                return i == 0 ? _Lengths.x : (i == 1 ? _Lengths.y : (i == 2 ? _Lengths.z : _Lengths.w));
            }

            float3 SkyColor(float3 d, float3 sunDir)
            {
                float h = saturate(d.y);
                float3 c = lerp(_Horizon.rgb, _Zenith.rgb, pow(h, 0.45));
                float sd = saturate(dot(d, sunDir));
                c += _SunColor.rgb * (pow(sd, 900.0) * 12.0 + pow(sd, 24.0) * 0.35 + pow(sd, 3.0) * 0.08);
                return c;
            }

            // wave amplitude fades out near the beach (same shoreline as OceanScene.BeachShoreZ)
            float ShoreAtten(float2 xz)
            {
                float shore = -2.0 + 2.5 * (0.5 - 0.5 * cos(xz.x * 0.06)) + 0.6 * sin(xz.x * 0.19 + 0.5);
                float offshore = xz.y - shore;          // >0 = out at sea
                return lerp(0.18, 1.0, smoothstep(0.0, 32.0, offshore));
            }

            v2f vert(appdata_base v)
            {
                v2f o;
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float2 xz = wp.xz;
                // large-scale vertex displacement (cascade 0 + 1)
                float2 uv0 = xz / _Lengths.x + 0.5;
                float4 d0 = tex2Dlod(_Disp0, float4(uv0, 0, 0));
                float2 uv1 = xz / _Lengths.y + 0.5;
                float4 d1 = tex2Dlod(_Disp1, float4(uv1, 0, 0));
                float2 off = d0.xz + d1.xz * 0.6;
                // limit horizontal fold so the grid never self-intersects wildly
                off = clamp(off, float2(-18.0, -18.0), float2(18.0, 18.0));
                float amp = _WaveAmp * ShoreAtten(xz);
                off *= amp;
                wp.xz += off;
                wp.y += (d0.y + d1.y * 0.35) * amp;
                // never let a wave crest rise above the deck / window sill level
                wp.y = min(wp.y, -0.06);
                o.worldPos = wp;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                o.projPos = ComputeScreenPos(o.pos);
                o.cascadeDisp = float3(off.x, (d0.y + d1.y * 0.35) * amp, off.y);
                return o;
            }

            // sample one cascade slope at world xz
            float2 SampleSlope(int i, float2 xz)
            {
                float L = CascadeLength(i);
                float4 s;
                if (i == 0) s = tex2D(_Slope0, xz / L + 0.5);
                else if (i == 1) s = tex2D(_Slope1, xz / L + 0.5);
                else if (i == 2) s = tex2D(_Slope2, xz / L + 0.5);
                else s = tex2D(_Slope3, xz / L + 0.5);
                return s.xy;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 wp = i.worldPos;
                float3 toCam = _WorldSpaceCameraPos - wp;
                float dist = length(toCam);
                float3 V = toCam / max(dist, 0.001);
                float3 sunDir = normalize(_SunDir.xyz);

                // blend slope cascades by distance
                float2 slope = SampleSlope(0, wp.xz);
                float w1 = saturate((dist / 120.0) + 0.15);
                float w2 = saturate((dist / 28.0) + 0.10);
                float w3 = saturate((dist / 6.0) + 0.05);
                slope += SampleSlope(1, wp.xz) * w1;
                slope += SampleSlope(2, wp.xz) * w2;
                slope += SampleSlope(3, wp.xz) * w3;
                slope *= _WaveAmp * ShoreAtten(wp.xz);
                float3 N = normalize(float3(-slope.x, 1.0, -slope.y));

                // reflection
                float3 R = reflect(-V, N);
                R.y = abs(R.y) + 0.02;
                R = normalize(R);
                float3 refl = SkyColor(R, sunDir);
                float NdotV = saturate(dot(N, V));
                float F = 0.02 + 0.98 * pow(1.0 - NdotV, 5.0);

                // water body colour + subsurface glow toward the sun
                float3 body = lerp(_Deep.rgb, _Shallow.rgb, saturate(N.y * 0.5 + 0.45));
                float sss = pow(saturate(dot(V, -sunDir) * 0.5 + 0.5), 3.0) * 0.20;
                body += _Shallow.rgb * sss;

                // sun specular
                float3 H = normalize(V + sunDir);
                float spec = pow(saturate(dot(N, H)), 700.0) * 9.0 + pow(saturate(dot(N, H)), 80.0) * 0.5;
                float3 col = lerp(body, refl, F) + _SunColor.rgb * spec;

                // foam from turbulence (alpha channel of disp0)
                float turb = tex2D(_Disp0, wp.xz / _Lengths.x + 0.5).a;
                float foam = saturate((1.0 - turb) * 3.2 - _FoamBias);
                foam = smoothstep(0.0, 0.85, foam) * saturate(1.0 - dist / 260.0);
                // v42.2: foam brightness follows the sun height so it does not glow white at night
                float foamLight = lerp(0.16, 1.0, saturate(sunDir.y * 3.0));
                col = lerp(col, _FoamColor.rgb * foamLight * (0.55 + 0.45 * saturate(dot(N, sunDir) * 0.5 + 0.5)), foam * 0.85);

                // aerial fog into the horizon
                float fog = 1.0 - exp(-dist * 0.0022);
                col = lerp(col, _Horizon.rgb * 0.95, saturate(fog));
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
