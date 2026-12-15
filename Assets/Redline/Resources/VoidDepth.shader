Shader "Redline/VoidDepth"
{
    Properties
    {
        _Noise ("Grain", 2D) = "gray" {}
        _Arms ("Chainsmoker silhouette", 2D) = "black" {}
        _VoidDebris ("Void fragments", 2D) = "black" {}
        _Part ("Plane", Float) = 0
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
            #include "VoidShadow.hlsl"
            TEXTURE2D(_Noise); SAMPLER(sampler_Noise);
            TEXTURE2D(_Arms); SAMPLER(sampler_Arms);
            TEXTURE2D(_VoidDebris); SAMPLER(sampler_VoidDebris);
            float4 _VoidState;
            CBUFFER_START(UnityPerMaterial)
                float _Part;
                float _Engulf;
                float4 _Plume; // head relative to break, proximity, car distance
                float4 _Arms_TexelSize;
            CBUFFER_END
            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 world : TEXCOORD1;
                float2 fragmentUV : TEXCOORD2;
            };
            Varyings Vert(float4 vertex : POSITION, float4 uv : TEXCOORD0)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(vertex.xyz);
                o.uv = uv.xy;
                o.fragmentUV = float2(uv.x * .5 + .5, (uv.w + uv.z) * .25);
                o.world = TransformObjectToWorld(vertex.xyz).xy;
                return o;
            }
            float N(float2 p) { return SAMPLE_TEXTURE2D_LOD(_Noise, sampler_Noise, (p + .5) / 256, 0).r; }
            float Mist(float2 p)
            {
                float n = N(p);
                p = float2(.82*p.x - .58*p.y, .58*p.x + .82*p.y);
                return n * .48 + .31 * N(2.36*p + n) + .15 * N(5.6*p) + .06 * N(14*p);
            }
            half4 Consumption(float2 uv, float t)
            {
                // Metres from the fracture. The well follows the head, with
                // room behind it for the smoke to balloon in all directions.
                float2 p = (uv - .5) * 88 - float2(0,10);
                float pressure = _Plume.z;
                float2 d = p - _Plume.xy + float2(0, 4 + 2*pressure);
                float r = length(d);
                t += 1.2 * _Engulf;
                float sweep = _Plume.w - p.y + 38 * _Engulf;
                if (_Engulf > 0 && _Engulf < 1)
                    sweep += (Mist(.17 * p + float2(-3.4, 1.2)*t) - .5) * 80 * _Engulf * (1 - _Engulf);
                float clear = smoothstep(2.6, 6.3, sweep);
                float apron = 1 - smoothstep(34,42,length(p + float2(0,10)));
                clip(clear * apron - .001);

                // Opposed radial currents, bent locally by moving noise.
                // Each bank erupts and folds back independently of the others.
                float2 ray = d * rsqrt(1 + dot(d,d));
                float2 tangent = float2(-ray.y,ray.x);
                float2 q = d * .084;
                float2 curl = float2(N(q + float2(.89,-2.83)*t),
                                     N(q.yx + float2(-2.36,-.74)*t + 37)) - .5;
                float2 flow = q + 1.48*curl + tangent * (curl.x - curl.y);
                float plume = Mist(flow + float2(.73, -1.9)*t + ray * sin(.26*r - 8*t));
                float eddy = Mist(2.15*flow.yx + float2(-1.23,2.71)*t + 1.3*plume);
                float billow = .60*plume + .40*eddy;
                float burst = N(ray * 2.4 + float2(t*4.5, 17)) - .5;
                float radius = 21 + 5*pressure + 23*(billow - .5) + 7*burst + 21*_Engulf;
                float rim = r - radius;

                // A lightless centre, with charcoal folds losing definition
                // on both sides. Always bury the ragged edge under the plume.
                float cloud = 1 - smoothstep(-4, 5, rim);
                float seal = (1 - smoothstep(1.4, 4 + 4*eddy, abs(p.y))) * (1 - smoothstep(14,19,abs(p.x)));
                float opacity = max(seal, cloud * (.93 + .07*pressure));
                float hollow = smoothstep(.35,.82, r / max(10,radius) + .22*(eddy - .5));
                float soot = smoothstep(.22, .73, billow + .24*(eddy - .5));
                float shade = .000035 + (.0035 + .0021*pressure) * hollow * soot * soot;
                return half4(shade.xxx * (1 - _VoidState.w), opacity * apron * clear * max(_VoidThreat.y, _Engulf));
            }
            float Below(float2 local, float2 screen, float t)
            {
                float2 eye = _WorldSpaceCameraPos.xy;
                float chase = _VoidThreat.y;
                float2 drift = float2(.63,-.24) * t;
                float2 distant = local + eye * .036;
                float clouds = Mist((distant + drift) * float2(.022,.041));
                float haze = Mist((local + eye * .17 - drift) * float2(.051,.108));
                float light = .00055 + smoothstep(.17,.88,clouds) * (.0021 + .0008 * _VoidThreat.x);

                // Two depths, just the lost span of a rim and a row of arches.
                float2 q = distant + float2(23, 14);
                q.x += 13 * sin(q.y * .019);
                q.y = frac(q.y / 214 + .5) * 214 - 107;
                float rim = abs(length(q * float2(.85, 1.06)) - 63);
                light *= .43 + .57 * smoothstep(5, 8, rim);

                float2 p = local + eye * .118;
                p = float2(.88*p.x + .47*p.y, -.47*p.x + .88*p.y);
                float row = floor((p.y + 40) / 80);
                float x = abs(frac((p.x + 19 * row) / 67 + .5) * 67 - 33.5);
                float y = frac((p.y + 40) / 80) * 80 - 40;
                float flank = x - 6.3 - 2.2 * N(float2(row, y*.035));
                float vault = length(float2(33.5 - x, max(0, y - 6)));
                float pier = min(flank, 24 - vault);
                float occlusion = (1 - smoothstep(-.7,1,pier)) * smoothstep(-40,-24,y) * (1 - smoothstep(31,40,y));
                light *= 1 - .74 * occlusion;
                light += (.00076 + .0012 * chase) * smoothstep(.22,.82,haze);

                // A motion on the edge of sight goes back the way it came.
                if (_VoidGlimpse.w > 0)
                {
                    float a = _VoidGlimpse.x;
                    float2 g = float2(screen.x * _VoidGlimpse.y, screen.y - _VoidGlimpse.z);
                    g.x -= 1.24 - .54 * sin(3.14159 * a);
                    g.y += .14*sin(a*7 + g.x*5) + .28*g.x;
                    float hooked = max(-g.x, abs(g.y) - .02 - .64*g.x);
                    float blur = 1 - smoothstep(.0, .078, hooked);
                    light = lerp(light + .00042 * _VoidGlimpse.w * (1 - smoothstep(.04,.24,abs(hooked))), .0001, blur * .97 * _VoidGlimpse.w);
                }
                light *= 1 - .73 * Eclipse(local + eye);
                return light * (1 - .7 * _VoidThreat.w);
            }
            // A 40 by 50 silhouette. Only the crown and a hint of brow
            // catch light. The lower face disappears into the neck.
            float Head(float2 uv)
            {
                float2 p = (floor(uv * float2(20,50)) + .5) * float2(.05,.02);
                float x = abs(p.x), y = p.y;
                float skull = length(float2(p.x, (y - .53) * 2.1));
                float jaw = .22 + min(1.96*y, .45 + .58*y);
                clip(min(.98 - skull, jaw - x));
                float light = .00038 + .0045 * smoothstep(.21,.72,y - .21*p.x);
                float temple = smoothstep(.64,.94,skull) * smoothstep(.18,.71,y - .25*p.x);
                light += .0034 * temple;
                float brow = .46 + .085 * x;
                float socket = length(float2((x - .40) * 2.85, (y - brow + .05) * 8));
                light *= .03 + .97 * smoothstep(.69,1.23,socket);
                light += .0052 * (1 - smoothstep(.015,.08,abs(y - brow - .055))) * (1 - smoothstep(.37,.74,x));
                light += .0041 * (1 - smoothstep(.015,.16,abs(p.x + .056))) * smoothstep(.24,.44,y) * (1 - smoothstep(.55,.64,y));
                light += .0022 * (1 - smoothstep(.01,.10,abs(y - .23 - .24*x))) * smoothstep(.19,.60,-p.x);
                return light;
            }

            float Arm(float2 uv)
            {
                return SAMPLE_TEXTURE2D_LOD(_Arms, sampler_Arms, uv, 0).r;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                if (_Part > 1.5) return Consumption(i.uv, _VoidState.y);
                float2 local = i.world - _WorldSpaceCameraPos.xy;
                float2 screen = local / (unity_OrthoParams.xy * .5);
                float t = _VoidState.y;
                float invis = smoothstep(.36,1.28,length(screen));
                float light, alpha = 1;
                if (_Part < .5)
                {
                    light = Below(local, screen, t) * (1 - .88 * invis);
                }
                else
                {
                    if (i.uv.y > 7.5)
                    {
                        // Sample only the combined silhouette. One cell has one
                        // ink value, including where several fingers meet.
                        float2 uv = float2(.5 + .5*i.uv.x, i.uv.y - 8);
                        clip(Arm(uv) - .5);
                        float2 px = _Arms_TexelSize.xy;
                        float2 x = float2(px.x,0), y = float2(0,px.y);
                        float lit = 1 - min(Arm(uv + y), Arm(uv - x));
                        float edge = max(lit, 1 - min(Arm(uv - y), Arm(uv + x)));
                        float bevel = 1 - min(Arm(uv + 2*y), Arm(uv - 2*x));
                        float grain = N(floor(i.world * 2.5));
                        float ink = .00021 + .0031 * edge + .0017 * lit + .0019 * bevel;
                        float shade = floor(ink * (940 + 260 * grain)) / 1200;
                        shade *= (1 - .76 * invis) * (1 - _VoidState.w);
                        return half4(shade.xxx, _VoidThreat.y * (1 - .48 * invis));
                    }
                    // Broken patches of charcoal, snapped to a coarse grid.
                    // Shadows conceal different parts as each arm changes sides.
                    float2 block = floor(local * 2.5) * .4;
                    float veil = Mist(.048 * block + float2(.18,-.13) * t);
                    float ink = .42 + .58 * smoothstep(.29,.70,veil);
                    float s = abs(i.uv.x);
                    alpha = _VoidThreat.y;
                    if (i.uv.y > 5.5)
                    {
                        float depth = i.uv.y - 6;
                        float shoulder = 1 - smoothstep(.016,.11,abs(depth - .17 - .07*s));
                        light = .00015 + .0017 * smoothstep(.42,.92,s) + .0065 * shoulder;
                        alpha *= 1 - smoothstep(.23,.85,depth);
                    }
                    else if (i.uv.y > 3.5)
                    {
                        light = Head(float2(i.uv.x, i.uv.y - 4));
                    }
                    else
                    {
                        float age = i.uv.y - 2;
                        float shard = SAMPLE_TEXTURE2D_LOD(_VoidDebris, sampler_VoidDebris, i.fragmentUV, 0).r;
                        clip(shard - .1);
                        light = .014 * shard * shard * (1 - age);
                        alpha *= 1 - smoothstep(.22, .92, age);
                    }
                    float shade = light * ink * (1 - .72 * invis);
                    light = floor(shade * 1200 + .36 * N(block * 2.5)) / 1200;
                    alpha *= 1 - .48 * invis;
                }
                light *= (1 - _VoidState.w);
                return half4(light.xxx, alpha);
            }
            ENDHLSL
        }
    }
}
