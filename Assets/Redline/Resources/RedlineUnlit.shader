Shader "Redline/Unlit"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _NightEmission ("Night visibility", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "CanUseSpriteAtlas"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; float2 world : TEXCOORD1; };
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float _RallyNight;
            float4 _RallyHeadlightPose;
            float4 _RallyFog;
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _NightEmission;
            CBUFFER_END
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.color = input.color * _Color;
                output.world = TransformObjectToWorld(input.positionOS.xyz).xy;
                return output;
            }
            float Headlight(float2 worldPoint, float side)
            {
                float2 forward = _RallyHeadlightPose.zw;
                float2 right = float2(forward.y, -forward.x);
                float2 delta = worldPoint - (_RallyHeadlightPose.xy + forward * 2.35 + right * side);
                float along = dot(delta, forward);
                float across = abs(dot(delta, right));
                float width = .65 + max(along, 0) * .185;
                float cone = 1 - smoothstep(width * .52, width, across);
                float distanceFade = 1 - smoothstep(17, 62, along);
                return cone * distanceFade * smoothstep(-.5, 1.1, along);
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * input.color;
                if (_RallyNight > .5)
                {
                    float light = saturate((Headlight(input.world, -.78) + Headlight(input.world, .78)) * .72);
                    half3 ambient = half3(.23, .28, .37);
                    half3 lighting = max(ambient, _NightEmission.xxx) + half3(.84, .81, .62) * light;
                    color.rgb *= lighting;
                    float distanceToFog = distance(input.world, _RallyFog.xy);
                    float cloud = 1 - smoothstep(32, 150, distanceToFog);
                    float wisps = .86 + .14 * sin(input.world.x * .047 + input.world.y * .021 + _RallyFog.w * .21)
                        * sin(input.world.y * .065 - input.world.x * .017 - _RallyFog.w * .16);
                    float fog = saturate(cloud * wisps * _RallyFog.z * .91);
                    half3 mist = half3(.23, .27, .31) + light * half3(.075, .071, .047);
                    color.rgb = lerp(color.rgb, mist, fog);
                }
                return color;
            }
            ENDHLSL
        }
    }
}
