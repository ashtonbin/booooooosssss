float4 _VoidThreat;  // pressure, chase, collapsing station, release
float4 _VoidShadow;  // sweep phase, direction, silhouette, weight
float4 _VoidGlimpse;
float4 _VoidHands;

// A mass passing between the viewer and the road. Soft occlusion only:
// the broken lip and the car are lit independently.
float Eclipse(float2 world)
{
    if (_VoidShadow.w < .001) return 0;
    float2 p = world - _WorldSpaceCameraPos.xy;
    float kind = _VoidShadow.z;
    float x = _VoidShadow.y * p.x + .55 * p.y + 174 * (.5 - _VoidShadow.x);
    float y = p.y - p.x * .41 * _VoidShadow.y;
    float bend = .007 * y * y + 4 * sin(.082 * y + 9 * kind);
    float d = x + bend;
    float penumbra = 2.4 + 4 * kind;
    float span = 9 + kind * 13 + 4 * sin(.13 * y);
    float bulk = abs(d) - span;
    // Long jointed projections, or a second trailing bank of narrow ribs.
    float taper = smoothstep(-48, 24, y);
    float tines = abs(frac((d + 3 * sin(.12 * y)) * .078) - .5) * 12.82;
    float fringe = (1 - smoothstep(1, 4, tines)) * (1 - smoothstep(span, span + 35, abs(d - 10)));
    float crossing = saturate(1 - smoothstep(-penumbra, penumbra, bulk) + fringe * (.82 - .5 * taper));
    return crossing * _VoidShadow.w;
}
