Shader "Redline/A5Entity"
{
    Properties { _MainTex("Animation",2D)="white"{} _Frame("Frame",Float)=0 _ContentRect("Visible frame",Vector)=(0,0,1,1) _Columns("Atlas columns",Float)=17 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Off
        Pass
        {
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A {float4 positionOS:POSITION;float2 uv:TEXCOORD0;};
            struct V {float4 positionCS:SV_POSITION;float2 uv:TEXCOORD0;};
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float _Frame;
            float _Columns;
            float4 _ContentRect;
            V Vert(A i){V o;o.positionCS=TransformObjectToHClip(i.positionOS.xyz);o.uv=i.uv;return o;}
            half4 Frag(V i):SV_Target
            {
                float2 tile=float2(fmod(_Frame,_Columns),_Columns-1-floor(_Frame/_Columns));
                float2 uv=_ContentRect.xy+i.uv*_ContentRect.zw;
                return SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,(tile+uv)/_Columns);
            }
            ENDHLSL
        }
    }
}
