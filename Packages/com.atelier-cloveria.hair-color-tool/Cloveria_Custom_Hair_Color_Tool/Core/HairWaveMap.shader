Shader "Hidden/AtelierCloveria/HairWaveMap"
{
    Properties
    {
        _MainTex ("Map", 2D) = "black" {}
        _MapSRGB ("Map sRGB", Int) = 1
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
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            int _MapSRGB;

            float4 frag(v2f_img i) : SV_Target
            {
                float3 c = tex2D(_MainTex, i.uv).rgb;
                float light = max(c.r, max(c.g, c.b));
                #ifndef UNITY_COLORSPACE_GAMMA
                if (_MapSRGB == 1) light = LinearToGammaSpaceExact(light);
                #endif
                return float4(1.0, 1.0, 1.0, saturate(light * 2.0));
            }
            ENDCG
        }
    }
}
