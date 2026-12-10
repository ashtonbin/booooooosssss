Shader "Redline/Unlit"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _NightEmission ("Night visibility", Range(0,1)) = 0
        _NightHazard ("Headlight dependent visibility", Range(0,1)) = 0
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
            float _GrieferNight;
            float _GrieferHairpinReveal;
            float4 _RallyHeadlightPose;
            float4 _RallyLampPower;
            float4 _RallyFog;
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _NightEmission;
                half _NightHazard;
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
                float2 delta = worldPoint - (_RallyHeadlightPose.xy + forward * 2.13 + right * side);
                float along = dot(delta, forward);
                float across = abs(dot(delta, right));
                float ahead = max(along, 0);
                float coneWidth = .48 + ahead * .34;
                float spread = 1 - smoothstep(.54, 1, across / coneWidth);
                float attenuation = 1 / (1 + .00115 * ahead * ahead);
                float distanceFade = 1 - smoothstep(37, 62, along);
                return spread * attenuation * distanceFade * smoothstep(.20, 1.6, along);
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * input.color;
                if (_RallyNight > .5)
                {
                    float light = saturate((Headlight(input.world, -.72) * _RallyLampPower.x
                        + Headlight(input.world, .72) * _RallyLampPower.y) * .67);
                    if (_GrieferNight > .5)
                    {
                        float shade = dot(color.rgb, half3(.25, .65, .10));
                        float bands = .5 + .5 * sin(input.world.x * .052 + input.world.y * .035 + _RallyFog.w * .42
                            + sin(input.world.y * .069 - _RallyFog.w * .19));
                        half3 ambient = half3(.31, .105, .125) * (.66 + .34 * bands);
                        half3 ground = shade * (ambient + half3(1.15, .15, .09) * light);
                        float pursuit = 1 - smoothstep(12, 61, distance(input.world, _RallyFog.xy));
                        ground += shade * half3(.20, .014, .019) * pursuit;
                        if (_GrieferHairpinReveal > .001)
                        {
                            // A brief reflected wash across the inside of the bend frames his actual position.
                            float2 acrossBend = _RallyFog.xy - _RallyHeadlightPose.xy;
                            float2 axis = acrossBend * rsqrt(max(dot(acrossBend, acrossBend), .001));
                            float2 delta = input.world - _RallyFog.xy;
                            float2 spillUV = float2(dot(delta, axis) / 27, dot(delta, float2(-axis.y, axis.x)) / 14);
                            float reflection = 1 - smoothstep(.14, 1, length(spillUV));
                            ground += shade * half3(.69, .21, .16) * reflection * _GrieferHairpinReveal;
                        }
                        float2 screen = input.positionCS.xy / _ScaledScreenParams.xy * 2 - 1;
                        ground *= 1 - .46 * smoothstep(.24, 1.25, length(screen));
                        ground *= lerp(1, lerp(.23, 1.08, smoothstep(.015, .27, light)), _NightHazard);
                        color.rgb = lerp(ground, color.rgb, _NightEmission);
                        return color;
                    }
                    half3 ambient = half3(.23, .28, .37);
                    half3 lighting = max(ambient, _NightEmission.xxx) + half3(.72, .69, .54) * light;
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
