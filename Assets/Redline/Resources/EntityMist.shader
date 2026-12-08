Shader "Redline/EntityMist"
{
 Properties {_Clock("Clock",Float)=0}
 SubShader {
 Tags {"Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline"}
 Blend SrcAlpha One ZWrite Off Cull Off
 Pass {
 Tags {"LightMode"="Universal2D"}
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 struct A{float4 p:POSITION;float2 uv:TEXCOORD0;};struct V{float4 p:SV_POSITION;float2 uv:TEXCOORD0;};float _Clock;
 V vert(A i){V o;o.p=TransformObjectToHClip(i.p.xyz);o.uv=i.uv;return o;}
 half4 frag(V i):SV_Target{
 float2 p=i.uv*2-1;float radius=length(p);float angle=atan2(p.y,p.x);
 float spiral=sin(angle*5-radius*19+_Clock*5)*sin(p.x*13+p.y*9-_Clock*4);
 float clouds=.48+.30*spiral+.16*sin(p.y*22+sin(p.x*12+_Clock*3)*3);
 float edge=1-smoothstep(.28,.98,radius);
 return half4(1,.012,.006,saturate(clouds)*edge*(.32+.10*sin(_Clock*15)));
 }
 ENDHLSL
 }
 }
}
