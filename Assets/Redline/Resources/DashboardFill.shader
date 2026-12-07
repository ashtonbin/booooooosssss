Shader "Redline/Dashboard Fill"
{
    Properties
    {
        _MainTex ("RPM path and coverage", 2D) = "white" {}
        _Color ("Fill color", Color) = (0.9, 0.025, 0.015, 0.61)
        _Fill ("RPM fraction", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" }
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _Color;
            float _Fill;
            struct v2f { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_img input)
            {
                v2f output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.uv = input.texcoord;
                return output;
            }
            fixed4 frag(v2f input) : SV_Target
            {
                float4 mask = tex2D(_MainTex, input.uv);
                float progress = mask.r / max(mask.a, 0.0001);
                float edge = max(fwidth(progress), 1.0 / 8192.0);
                float filled = 1.0 - smoothstep(_Fill - edge, _Fill + edge, progress);
                return float4(_Color.rgb, _Color.a * mask.a * filled);
            }
            ENDCG
        }
    }
}
