Shader "Redline/ChasingEntity"
{
    Properties { _MainTex("Faces",2D)="white"{} _Frame("Frame",Float)=0 _NextFrame("Next",Float)=1 _Mix("Fade",Float)=0 _Clock("Clock",Float)=0 }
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
            float _Frame,_NextFrame,_Mix,_Clock;
            V Vert(A i){V o;o.positionCS=TransformObjectToHClip(i.positionOS.xyz);o.uv=i.uv;return o;}
            half4 Frag(V i):SV_Target
            {
                float2 uv=i.uv;
                float band=floor(uv.y*26);
                float glitch=sin(band*37+floor(_Clock*19)*13);
                uv.x+=sin(uv.y*33+_Clock*23)*.014+glitch*.018;
                uv=clamp(uv,.002,.998);
                half4 a=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,float2((uv.x+_Frame)/3,uv.y));
                half4 b=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,float2((uv.x+_NextFrame)/3,uv.y));
                // Independently fade the layers, keeping both faces visible during transition.
                float wa=pow(.5+.5*cos(_Mix*3.14159265),.68);
                float wb=pow(.5-.5*cos(_Mix*3.14159265),.68);
                float aa=a.a*wa,bb=b.a*wb;
                half4 color;
                color.rgb=(a.rgb*aa+b.rgb*bb)/max(.0001,aa+bb);
                color.a=saturate(aa+bb)*(.67+.18*sin(_Clock*3.7));
                color.rgb*=.95+.16*sin(_Clock*29+uv.y*51);
                color.a*=.78+.18*sin(_Clock*21);
                return color;
            }
            ENDHLSL
        }
    }
}
