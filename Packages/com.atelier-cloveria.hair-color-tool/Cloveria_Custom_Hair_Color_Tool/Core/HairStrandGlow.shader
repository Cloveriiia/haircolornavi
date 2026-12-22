Shader "Hidden/AtelierCloveria/HairStrandGlow"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _DirTex ("Direction", 2D) = "black" {}
        _StrandTex ("Strand", 2D) = "gray" {}
        _Sigma ("Sigma", Float) = 1
        _Along ("Along", Int) = 0
        _SourceSRGB ("Source sRGB", Int) = 1
    }
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off

        CGINCLUDE
        #pragma target 3.0
        #include "UnityCG.cginc"

        sampler2D _MainTex;
        float4 _MainTex_TexelSize;
        sampler2D _DirTex;
        sampler2D _StrandTex;
        float _Sigma;
        int _Along;
        int _SourceSRGB;

        static const float StrandGain = 6.0;

        float3 ToGamma(float3 c) { return float3(LinearToGammaSpaceExact(c.r), LinearToGammaSpaceExact(c.g), LinearToGammaSpaceExact(c.b)); }
        float3 ToLinear(float3 c) { return float3(GammaToLinearSpaceExact(c.r), GammaToLinearSpaceExact(c.g), GammaToLinearSpaceExact(c.b)); }

        float Blur(float2 uv)
        {
            float2 dir = tex2Dlod(_DirTex, float4(uv, 0.0, 0.0)).rg;
            float2 stride = (_Along == 1 ? dir : float2(dir.y, -dir.x)) * _MainTex_TexelSize.xy;
            int radius = (int)ceil(_Sigma * 3.0);
            float sum = 0.0;
            float total = 0.0;
            [loop]
            for (int i = -radius; i <= radius; i++)
            {
                float w = exp(-i * i / (2.0 * _Sigma * _Sigma));
                sum += tex2Dlod(_MainTex, float4(uv + stride * i, 0.0, 0.0)).r * w;
                total += w;
            }
            return sum / total;
        }
        ENDCG

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 dir : TEXCOORD0;
            };

            v2f vert(appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.texcoord;
                return o;
            }

            float4 frag(v2f i) : SV_Target { return float4(i.dir, 0.0, 1.0); }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            float4 frag(v2f_img i) : SV_Target
            {
                float3 c = tex2D(_MainTex, i.uv).rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                if (_SourceSRGB == 1) c = ToGamma(c);
                #endif
                return dot(c, float3(0.3, 0.59, 0.11));
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            float4 frag(v2f_img i) : SV_Target { return Blur(i.uv); }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            float4 frag(v2f_img i) : SV_Target
            {
                return saturate(0.5 + (tex2Dlod(_MainTex, float4(i.uv, 0.0, 0.0)).r - Blur(i.uv)) * StrandGain);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag

            float4 frag(v2f_img i) : SV_Target
            {
                float4 glow = tex2D(_MainTex, i.uv);
                float strand = tex2D(_StrandTex, i.uv).r;
                float3 c = glow.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                c = ToGamma(c);
                #endif
                float value = max(c.r, max(c.g, c.b));
                float saturation = value > 0.0 ? 1.0 - min(c.r, min(c.g, c.b)) / value : 0.0;
                float newValue = saturate(value * lerp(0.5, 1.6, strand));
                float newSaturation = saturation > 0.08 ? saturate(saturation * lerp(1.25, 0.85, strand)) : saturation;
                c = saturation > 0.0 ? newValue * (1.0 - (value - c) / (value * saturation) * newSaturation) : newValue;
                #ifndef UNITY_COLORSPACE_GAMMA
                c = ToLinear(c);
                #endif
                return float4(c, glow.a);
            }
            ENDCG
        }
    }
}
