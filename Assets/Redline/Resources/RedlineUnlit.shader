Shader "Redline/Unlit"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _NightEmission ("Night visibility", Range(0,1)) = 0
        _NightHazard ("Headlight dependent visibility", Range(0,1)) = 0
        _StormGround ("Ground outside tunnel walls", Float) = 0
        _VoidRoad ("Void asphalt", Float) = 0
        _VoidDebris ("Void fragments", 2D) = "black" {}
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
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float2 edges : TEXCOORD1; float4 cut : TEXCOORD2; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; float2 world : TEXCOORD1; float2 edges : TEXCOORD2; float4 cut : TEXCOORD3; };
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_OverheadMask); SAMPLER(sampler_OverheadMask);
            float4 _OverheadPose;   // position and direction in road coordinates
            float4 _OverheadFlight; // strength, inverse scale, phase, pass number
            float _RallyNight;
            float _GrieferNight;
            float4 _LevelThreeTint;
            float4 _PassPressure; // stage seconds, gate progression, relay pulse, countdown pressure
            float4 _StormState; // weather time, intensity, gust, integrated rain travel
            float4 _StormRoof;  // xy inward facing portal normal, z signed offset
            float4 _GrieferLightning; // sheet strength, world direction and close stroke
            float4 _StormStrike; // hit point and outward branch direction
            float4 _RallyHeadlightPose;
            float4 _RallyLampPower; // left/right power, lateral and forward offsets in metres
            float4 _VoidState; // active, local time, time stretch, darkness
            float4 _VoidFlow;  // paint displacement, paint loss, echo, silence
            float4 _VoidEcho;
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _NightEmission;
                half _NightHazard;
                half _StormGround;
                half _VoidRoad;
            CBUFFER_END
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                output.edges = input.edges;
                output.cut = input.cut;
                output.color = input.color * _Color;
                output.world = TransformObjectToWorld(input.positionOS.xyz).xy;
                return output;
            }
            float Headlight(float2 worldPoint, float side, float4 pose)
            {
                float2 forward = pose.zw;
                float2 right = float2(forward.y, -forward.x);
                float2 delta = worldPoint - (pose.xy + forward * _RallyLampPower.w + right * side);
                float along = dot(delta, forward);
                float across = abs(dot(delta, right));
                float ahead = max(along, 0);
                float coneWidth = .48 + ahead * .34;
                float spread = 1 - smoothstep(.54, 1, across / coneWidth);
                float attenuation = 1 / (1 + .00115 * ahead * ahead);
                float distanceFade = 1 - smoothstep(37, 62, along);
                return spread * attenuation * distanceFade * smoothstep(.20, 1.6, along);
            }
            float LampPair(float2 worldPoint, float4 pose)
            {
                return saturate((Headlight(worldPoint, -_RallyLampPower.z, pose) * _RallyLampPower.x
                    + Headlight(worldPoint, _RallyLampPower.z, pose) * _RallyLampPower.y) * .67);
            }
            half2 OverheadOcclusion(float2 world)
            {
                float2 delta = world - _OverheadPose.xy;
                float2 axis = _OverheadPose.zw;
                float2 local = float2(dot(delta, float2(axis.y, -axis.x)), dot(delta, axis)) * _OverheadFlight.y;
                // Wings lead the wake. The trailing points flex independently of the
                // forward sweep so they do not move like the edge of a screen wipe.
                float t = _OverheadFlight.z * 10 + _OverheadFlight.w * 2.7;
                float span = abs(local.x);
                float trailing = smoothstep(10, 84, -local.y);
                local.y += min(span * .26, 13) * sin(t - span * .049) + 3 * sin(local.x * .085 + t);
                local.x += trailing * (8 * sin(t * 1.4 + local.y * .108) + 3 * sin(local.x * .16 - t));
                float2 uv = local / 256 + .5;
                float softness = 2.2 - .35 * _OverheadFlight.w + .65 * trailing;
                half core = SAMPLE_TEXTURE2D_LOD(_OverheadMask, sampler_OverheadMask, uv, softness).r;
                half penumbra = SAMPLE_TEXTURE2D_LOD(_OverheadMask, sampler_OverheadMask, uv, softness + 2.4).r;
                return half2(core, penumbra) * _OverheadFlight.x;
            }
            #include "VoidSurface.hlsl"
            // Wind in world space, drawn with the terrain rather than a particle
            // system. Empty cells and staggered streaks leave long clear breaks.
            float WindStreak(float2 coordinates)
            {
                float2 cell = floor(coordinates);
                float n = DustHash(cell);
                float2 delta = abs(frac(coordinates) - (.21 + .58 * frac(n * float2(17, 53))));
                return smoothstep(.73, .98, n) * (1 - smoothstep(.005, .063, delta.x))
                    * (1 - smoothstep(.014, .15, delta.y));
            }

            // One fixed world grid. Vary exposure and the length of individual
            // drops without stretching the grid as the downpour builds.
            float StormRain(float2 p, float storm, float gust)
            {
                float2 wind = float2(dot(p, float2(.91, .41)),
                    dot(p, float2(-.41, .91)) + _StormState.w) * float2(1.1, .25);
                float n = DustHash(floor(wind));
                float2 drop = frac(wind) - (.24 + .52 * frac(n * float2(17, 53)));
                drop.x += drop.y * (1.24 * gust - .21) * storm;
                float amount = smoothstep(.83, .99, n + .42 * storm);
                float rain = amount * (1 - smoothstep(.012, .092, abs(drop.x)))
                    * (1 - smoothstep(.012, .09 + .12 * storm, abs(drop.y)));
                // Long streaks driven across the shorter rain by gusts after
                // the tunnel. This second, sparse grid travels faster and lower.
                if (storm > .66)
                {
                    float2 crosswind = float2(dot(p, float2(.64, .77)),
                        dot(p, float2(-.77, .64)) + _StormState.w * 1.46);
                    float drive = smoothstep(.66, 1, storm) * (.72 + .87 * gust);
                    rain += drive * WindStreak(crosswind * float2(.74, .085));
                }
                return rain;
            }

            // A short, angular fork grounded at the actual damaged roadside prop.
            float StormFork(float2 delta)
            {
                float2 axis = _StormStrike.zw;
                float t = dot(delta, axis);
                float side = dot(delta, float2(-axis.y, axis.x));
                float bend = 3.6 * abs(frac(t * .11) - .5) + .68 * abs(frac(t * .47) - .5) - 2.14;
                float x = side - bend;
                float core = 1 - smoothstep(.064, .24, abs(x));
                float offshoot = (1 - smoothstep(.02, .16, abs(x - (t - 4) * .58)))
                    * smoothstep(3.9, 4.2, t) * (1 - smoothstep(6, 11, t));
                return (core + .72 * offshoot) * smoothstep(-.15, .02, t);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * input.color;
                if (_RallyNight > .5)
                {
                    float light = LampPair(input.world, _RallyHeadlightPose);
                    if (_VoidState.x > .5) return VoidSurface(input, color, light);
                    if (_LevelThreeTint.a > .5)
                    {
                        // Map the grass midtone to the swatch. Keep asphalt dark and lane paint bright.
                        half lum = dot(color.rgb, half3(.25, .65, .10));
                        half3 dusk = _LevelThreeTint.rgb * (.055 + 8.0 * lum);
                        // Long bands of cold shadow cross the pass. Keep the headlights,
                        // reflectors and warning stripes independent of the moving shade.
                        float2 p = input.world;
                        float t = _PassPressure.x;
                        float bank = sin(dot(p, float2(.079, .128)) - t * .43
                            + 1.45 * sin(p.x * .033 - p.y * .052 + t * .21));
                        float shadow = smoothstep(-.86, .68, bank);
                        float2 frame = input.positionCS.xy / _ScaledScreenParams.xy * 2 - 1;
                        float tension = .67 * _PassPressure.y + .33 * _PassPressure.w;
                        float rim = smoothstep(.34 - tension * .16, 1.24, length(frame));
                        float darkness = (.84 + .11 * tension) * rim;
                        dusk *= (1 - darkness) * lerp(.97, .42 - .18 * tension, shadow);
                        dusk *= 1 - .18 * tension - (.04 + .12 * tension) * _PassPressure.z * rim;
                        // A low crosswind picks up ice along the margins of the pass.
                        float snow = WindStreak(float2((p.y + p.x * .16) * .65, (p.x - t * 8) * .49));
                        dusk += half3(.012,.032,.036) * snow * rim * (.32 + .68 * shadow);
                        // A trace of the timer's red in the corners during the final seconds.
                        dusk += half3(.054, .002, .002) * rim * rim * _PassPressure.w
                            * (.36 + .64 * _PassPressure.z);
                        half3 beam = color.rgb * half3(.70, 1.08, 1.03) * light;
                        // Preserve the actual colors of the car, reflectors and warning stripes.
                        half preserve = saturate(_NightEmission * 2.45);
                        half3 detail = color.rgb * lerp(.60, 1.0, _NightEmission);
                        if (_OverheadFlight.x > 0)
                        {
                            half2 cast = OverheadOcclusion(p);
                            half shade = saturate(.77 * cast.x + .23 * cast.y);
                            // The last sliver of cold light catches the outer edge.
                            // Only ambient light is eclipsed. The car's own beam, gate
                            // lights and reflectors remain readable in the umbra.
                            half fringe = saturate(cast.y - cast.x);
                            dusk *= 1 + half3(.35, .94, 1.17) * fringe;
                            half stripe = smoothstep(.35, .49, lum);
                            half3 umbra = half3(.056,.044,.115) + stripe * half3(.10,.18,.17);
                            dusk *= lerp(half3(1,1,1), umbra, shade);
                            detail *= 1 - shade * .43 * (1 - _NightEmission);
                        }
                        color.rgb = lerp(dusk, detail, preserve) + beam;
                        return color;
                    }
                    if (_GrieferNight > .5)
                    {
                        float shade = dot(color.rgb, half3(.25, .65, .10));
                        float2 p = input.world;
                        float outside = 1 - smoothstep(-2.4, 0, dot(p, _StormRoof.xy) + _StormRoof.z);
                        half3 ambient = half3(.12, .024, .024);
                        float flash = 0;
                        half3 weather = 0;
                        if (outside > 0)
                        {
                            float storm = _StormState.y;
                            float gust = _StormState.z;
                            float bands = .5 + .5 * sin(p.x * .052 + p.y * .035 + _StormState.x * .42
                                + sin(p.y * .069 - _StormState.x * .19));
                            half3 sky = half3(.31, .105, .125) * (.66 + .34 * bands);
                            sky += half3(.09, .007, .012) * storm * gust;
                            ambient = lerp(ambient, sky, outside);
                            flash = _GrieferLightning.x * saturate(.68 + .18 * bands
                                + .009 * dot(p - _RallyHeadlightPose.xy, _GrieferLightning.yz));
                            if (_GrieferLightning.w > 0)
                            {
                                float2 delta = p - _StormStrike.xy;
                                flash += _GrieferLightning.w * (1 - smoothstep(0, 256, dot(delta, delta)));
                                weather += half3(.94, .33, .23) * StormFork(delta) * _GrieferLightning.w;
                            }
                            float rain = storm > 0 ? StormRain(p, storm, gust) * (.52 + .48 * bands) : 0;
                            weather += shade * half3(.83, .38, .45) * flash;
                            weather += half3(.10, .032, .035) * rain * (.32 + .72 * storm + .56 * light + 1.25 * flash);
                        }
                        half3 ground = shade * (ambient + half3(1.15, .15, .09) * light) + weather * outside;
                        // The open verge disappears behind the concrete. No
                        // finite cover quad can expose an edge on wide displays.
                        if (_StormGround > .5) ground = lerp(half3(.0024, .0012, .0016), ground, outside);
                        float2 screen = input.positionCS.xy / _ScaledScreenParams.xy * 2 - 1;
                        ground *= 1 - .46 * smoothstep(.24, 1.25, length(screen));
                        ground *= lerp(1, lerp(.23, 1.08, smoothstep(.015, .27, max(light, .32 * flash))), _NightHazard);
                        color.rgb = lerp(ground, color.rgb, _NightEmission);
                        return color;
                    }
                    half3 ambient = half3(.23, .28, .37);
                    // Pockets of deep shade outside the highway. Headlights and
                    // retroreflective markings cut through the darkness unchanged.
                    float2 frame = input.positionCS.xy / _ScaledScreenParams.xy * 2 - 1;
                    float edge = smoothstep(.31, 1.2, length(frame));
                    float canopy = sin(dot(input.world, float2(.23,.10))
                        + 1.8 * sin(input.world.y * .21 + input.world.x * .09));
                    ambient *= 1 - edge * (.40 + .35 * smoothstep(-.47,.7,canopy));
                    half3 lighting = max(ambient, _NightEmission.xxx) + half3(.72, .69, .54) * light;
                    color.rgb *= lighting;
                }
                return color;
            }
            ENDHLSL
        }
    }
}
