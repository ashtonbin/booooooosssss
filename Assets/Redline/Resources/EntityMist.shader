Shader "Redline/EntityMist"
{
    Properties
    {
        _Clock("Clock", Float) = 0
        _Burst("Burst", Float) = 0
        _Foreground("Foreground", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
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

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            float _Clock, _Burst, _Foreground;

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            float Hash(float2 cell)
            {
                return frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
            }

            float Noise(float2 position)
            {
                float2 cell = floor(position);
                float2 f = frac(position);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(cell), Hash(cell + float2(1, 0)), f.x),
                            lerp(Hash(cell + float2(0, 1)), Hash(cell + 1), f.x), f.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.uv * 2 - 1;
                float radius = length(p);
                float angle = atan2(p.y, p.x);
                float t = _Clock;
                float outwardFlow = radius * 6 - t * 3.7;
                // Sample noise in Cartesian space so the tendrils join cleanly across the angle seam.
                float2 drift = float2(t * .9, -t * .7);
                float turbulence = .64 * Noise(p * 7 + drift) + .36 * Noise(p * 15 - drift * 2);
                float coil = .5 + .5 * sin(3 * angle - outwardFlow * 2.6 + 5.5 * turbulence);
                float edge = 1 - smoothstep(.48, .98, radius + .18 * (turbulence - .5));
                float curled = smoothstep(.54, .92, coil * .68 + turbulence * .45);

                if (_Foreground > .5)
                {
                    float brokenRibbons = curled * smoothstep(.26, .6, turbulence);
                    float faceMask = lerp(.36, 1, smoothstep(.14, .62, radius));
                    return half4(lerp(half3(.42, .004, .019), half3(1, .045, .026), curled * .7),
                                 brokenRibbons * faceMask * edge * (.55 + .23 * _Burst));
                }

                float billows = smoothstep(.15, .76, turbulence * .77 + coil * .34);
                float hot = saturate(curled * .64 + _Burst * .18);
                return half4(lerp(half3(.095, .002, .012), half3(.86, .018, .022), hot),
                             edge * saturate(billows * (.88 + .34 * _Burst)));
            }
            ENDHLSL
        }
    }
}

