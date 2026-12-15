#include "VoidShadow.hlsl"
TEXTURE2D(_VoidDebris); SAMPLER(sampler_VoidDebris);
float _VoidNightmare;
// Only the asphalt sees the displaced coordinates. Steering, collision edges and
// the approaching headlights all stay in the unmodified world.
float DustHash(float2 p)
{
    float3 a = frac(float3(p.xyx) * float3(.1031, .1030, .0973));
    a += dot(a, a.yzx + 33.33);
    return frac((a.x + a.y) * a.z);
}

float Ash(float2 p, float stretch)
{
    float2 cell = floor(p);
    float2 offset = float2(DustHash(cell), DustHash(cell + 37));
    float2 grain = (frac(p) - .25 - .5 * offset) * float2(1, 1 - .86 * stretch);
    return (1 - smoothstep(.001, .014, length(grain))) * smoothstep(.58, .9, offset.x);
}

half4 VoidSurface(Varyings input, half4 color, float beam)
{
    float2 screen = input.positionCS.xy / _ScaledScreenParams.xy * 2 - 1;
    float2 delta = input.world - _RallyHeadlightPose.xy;
    float range = length(delta);
    float time = _VoidState.y, warp = _VoidState.z;
    float rim = smoothstep(.25, 1.15, length(screen));
    float value;
    if (_VoidRoad < .5)
    {
        // Retain the shape of coloured, emissive lenses in monochrome.
        float grey = dot(color.rgb, half3(.32,.55,.13));
        float lamp = max(color.r, max(color.g, color.b));
        value = lerp(grey, lamp, smoothstep(.55, .93, _NightEmission))
            * (.11 + .72 * _NightEmission + .18 * beam);
    }
    else
    {
        float2 road = input.uv;
        float along = road.y - _VoidFlow.x;
        float x = abs(road.x);
        float distanceFade = 1 - smoothstep(16, 39, range);
        float light = beam * distanceFade;
        if (_VoidFlow.z > .001)
        {
            float echoRange = distance(input.world, _VoidEcho.xy);
            float echoBeam = LampPair(input.world, _VoidEcho) * (1 - smoothstep(16, 39, echoRange));
            light = max(light, _VoidFlow.z * echoBeam);
            range = lerp(range, min(range, echoRange), _VoidFlow.z);
        }
        // Weathered, lightly scuffed aggregate, two intermittent broken lines.
        float aggregate = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.world * .16).g;
        float grit = DustHash(floor(road * float2(18, 6)));
        float grain = DustHash(floor(input.positionCS.xy) + floor(time * 22)) - .5;
        float worn = .5 + .3 * sin(.75 * along + x) + .18 * sin(2.4 * along) + .37 * grit;
        float width = max(.035, fwidth(road.x));
        float dashes = 1 - smoothstep(1.9, 2.08, abs(frac(along / 12) - .5) * 12);
        float paint = dashes * (1 - smoothstep(.065, .074 + width, abs(x - 4.55)));
        paint += 1 - smoothstep(.055, .065 + width, abs(x - 13.25));
        paint *= saturate(worn) * (1 - _VoidFlow.y);
        float haze = sin(.34 * road.x + .14 * along + time * .38 + sin(.37 * along - .27 * time));
        haze = smoothstep(-.76, .91, haze + .55 * sin(.18 * along - time * .44));
        value = (.12 + .82 * light) * aggregate + .0008 * grit + .0009 * grain;
        value += (.0018 + .005 * light) * haze;
        // A few suspended motes in the beams only during time distortion.
        if (warp > .001)
            value += Ash(float2(road.x * .19 + time * .056, along * .16 - .18 * time), warp) * .043 * warp * light;
        value += paint * (.024 + .115 * light);
        value *= (.54 + .46 * (1 - smoothstep(15, 55, range))) * (1 - .28 * _VoidFlow.w);
        value *= 1 - .71 * Eclipse(input.world);
        float chase = _VoidThreat.y;
        if (chase > .001)
        {
            float palms = min(distance(input.world, _VoidHands.xy), distance(input.world, _VoidHands.zw));
            value *= 1 - .67 * chase * (1 - smoothstep(2.5, 13, palms));
            value += .0018 * chase * haze;
        }

        // Leave a thin readable edge ahead of the beams, even in shadow.
        float2 margins = float2(road.x - input.edges.x, input.edges.y - road.x);
        float rear = road.y - _VoidThreat.z;
        float edge = min(min(margins.x, margins.y), rear);
        float fracture = saturate((28 - input.edges.y + input.edges.x) * .35);
        float side = margins.x < margins.y ? 1 : -1;
        float a = rear <= edge ? road.x * 1.33 + road.y * .28 : road.y + side * 72;
        float cell = floor(a);
        float jag = .5 * lerp(DustHash(float2(cell, side)), DustHash(float2(cell + 1, side)), frac(a))
                  + .15 * abs(frac(a * 1.2) - .5);
        float tear = (jag - .28) * fracture;
        float lip = edge - tear * (rear <= edge ? 3.6 : 1);
        color.a = 1;
        if (lip < 0)
        {
            // Only the moving debris below the bridge remains outside the lip.
            color.a = 0;
        }
        else
        {
            float seam = abs(frac((a + 1.7 * edge + jag) / 6) - .5);
            float crack = (1 - smoothstep(.007,.024,seam)) * saturate(1 - edge / 4) * fracture;
            value *= 1 - crack;
            float tearing = max(fracture, 1 - smoothstep(0, 8, rear));
            float stress = (1 - smoothstep(3, 18, rear)) * chase;
            float rip = abs(frac((road.x + jag + road.y*.71)*.17) - .5);
            value *= 1 - stress * (1 - smoothstep(.009,.034,rip));
            value += (.009 + .040 * tearing) * (1 - smoothstep(.05, .16 + width, lip));

            // Cuts stay in road space even when the paint slips backwards.
            float4 cut = input.cut;
            float radius = abs(cut.z);
            if (radius > .1 && abs(road.y - cut.y) < radius * 1.6 + 1)
            {
                float2 p = (road - cut.xy) / radius;
                if (cut.z < 0 && all(abs(p) < 1))
                {
                    float2 cellUV = .5 + .5 * p;
                    float2 atlas = float2(cellUV.x, (floor(cut.w + .5) + cellUV.y) * .25);
                    float face = SAMPLE_TEXTURE2D_LOD(_VoidDebris, sampler_VoidDebris, atlas, 0).r;
                    if (face > .1)
                    {
                        // Only the fracture planes slip. Never move the collision silhouette.
                        if (cut.w > 1.5 && face < .9)
                        {
                            float band = floor(cellUV.y * 4);
                            float shear = sin(time * 3.4 + cut.y + band) + .5 * sin(time * 5.1 + band);
                            float2 slip = float2(round(shear * .68) / 12, 0);
                            float adjacent = SAMPLE_TEXTURE2D_LOD(_VoidDebris, sampler_VoidDebris, atlas + slip, 0).r;
                            if (adjacent > .1) face = min(.67, adjacent);
                        }
                        value = face < .5 ? .00016 : (face < .9 ? .015 : .047);
                        value *= .82 + .34 * light;
                    }
                }
                else if (cut.z > 0 && abs(p.x) < 1 && abs(p.y * .66) < 1)
                {
                    // Same point-sampled silhouette before and after the plant.
                    // The last fraction of the reach brings the warning into view.
                    bool strike = cut.w > 0;
                    float tile = strike ? fmod(round(cut.w / 27.5), 4) : round(-cut.w);
                    float2 cellUV = .5 + .5 * p * float2(1, .66);
                    float face = SAMPLE_TEXTURE2D_LOD(_VoidDebris, sampler_VoidDebris,
                        float2(cellUV.x, (tile + cellUV.y) * .25), 0).r;
                    if (face > .1)
                    {
                        float untilPlant = cut.w - _VoidThreat.z;
                        if (strike && untilPlant > 0)
                        {
                            float warning = 1 - smoothstep(4 - 2 * _VoidNightmare, 14 - 5 * _VoidNightmare, untilPlant);
                            value = lerp(value, .0006 + .043 * face * face * face, warning);
                        }
                        else
                        {
                            // Deep void with a few charcoal facets at the broken lip.
                            value = .00015 + .032 * step(.9, face);
                            color.a = step(.9, face);
                        }
                    }
                }
            }
        }
    }
    value *= (1 - .79 * rim) * (1 - _VoidState.w);
    return half4(value.xxx, color.a);
}
