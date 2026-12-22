Shader "Hidden/AtelierCloveria/HairSeamBlend"
{
    Properties
    {
        _BaseTex ("Base", 2D) = "white" {}
        _Mode ("Mode", Int) = 0
        _BaseSRGB ("Base sRGB", Int) = 1
    }
    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Blend Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _BaseTex;
            int _Mode;
            int _BaseSRGB;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            float3 ToGamma(float3 c) { return float3(LinearToGammaSpaceExact(c.r), LinearToGammaSpaceExact(c.g), LinearToGammaSpaceExact(c.b)); }
            float3 ToLinear(float3 c) { return float3(GammaToLinearSpaceExact(c.r), GammaToLinearSpaceExact(c.g), GammaToLinearSpaceExact(c.b)); }

            static const float3 LumaWeight = float3(0.3, 0.59, 0.11);

            float3 KeepLuma(float3 c, float luma)
            {
                c += luma - dot(c, LumaWeight);
                float lo = min(c.r, min(c.g, c.b));
                float hi = max(c.r, max(c.g, c.b));
                if (lo < 0.0) c = luma + (c - luma) * luma / (luma - lo);
                if (hi > 1.0) c = luma + (c - luma) * (1.0 - luma) / (hi - luma);
                return c;
            }

            float3 Composite(float3 backdrop, float3 source)
            {
                float3 lighter = 1.0 - (1.0 - backdrop) * (1.0 - source);
                float3 darker = backdrop * source;
                float luma = dot(backdrop, LumaWeight);
                switch (_Mode)
                {
                    case 1: return source > 0.5 ? 2.0 * lighter - 1.0 : 2.0 * darker;
                    case 2: return saturate(backdrop + 2.0 * source - 1.0);
                    case 3: return backdrop > 0.5 ? 2.0 * lighter - 1.0 : 2.0 * darker;
                    case 4: return lighter;
                    case 5: return source > 0.5 ? backdrop + (2.0 * source - 1.0) * (sqrt(backdrop) - backdrop) : backdrop - (1.0 - 2.0 * source) * backdrop * (1.0 - backdrop);
                    case 6: return KeepLuma(source, luma);
                    case 7:
                    {
                        float lo = min(source.r, min(source.g, source.b));
                        float chroma = max(source.r, max(source.g, source.b)) - lo;
                        float target = max(backdrop.r, max(backdrop.g, backdrop.b)) - min(backdrop.r, min(backdrop.g, backdrop.b));
                        return KeepLuma(chroma > 0.0 ? (source - lo) * target / chroma : float3(0.0, 0.0, 0.0), luma);
                    }
                    case 8: return darker;
                    case 9: return source > 0.5 ? max(backdrop, 2.0 * source - 1.0) : min(backdrop, 2.0 * source);
                    default: return source;
                }
            }

            float4 frag(v2f i) : SV_Target
            {
                float4 base = tex2D(_BaseTex, i.uv);
                float3 b = base.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                if (_BaseSRGB == 1) b = ToGamma(b);
                #endif
                float3 a = i.color.rgb;
                float3 c = base.a > 0.0 ? lerp(a, Composite(b, a), base.a) : a;
                #ifndef UNITY_COLORSPACE_GAMMA
                if (_BaseSRGB == 1) c = ToLinear(c);
                #endif
                return float4(c, 1.0);
            }
            ENDCG
        }
    }
}
