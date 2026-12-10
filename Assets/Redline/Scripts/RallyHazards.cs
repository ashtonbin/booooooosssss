using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    /// <summary>Substantial road hazards that require choosing a line through the stage.</summary>
    public sealed class RallyHazards : MonoBehaviour
    {
        public struct HazardSurface
        {
            public float GripMultiplier, Drag, Impact, YawKick;
            public bool IsMud;
        }
        struct Hazard
        {
            public Vector2 Position, Forward, Size;
            public int Kind;
            public float Distance, Lateral;
        }
        sealed class FlarePair
        {
            public float Distance;
            public float Intensity = 1;
            public Material Core, Spill;
        }
        static readonly int TintId = Shader.PropertyToID("_Color");
        static readonly Color FlareCore = new Color(1, .10f, .08f, .95f);
        static readonly Color FlareSpill = new Color(.68f, .012f, .025f, .39f);
        // Continue the existing clear side in each pocket, so a second rock does not demand a last-second lane change.
        static readonly (float Distance, float Lateral)[] AdditionalGrieferRocks =
        {
            (44, 2.5f),
            (303, 2.3f),
            (468, -2.4f),
            (909, 2.6f),
            (1122, -2.7f),
            (1382, -2.5f),
            (1576, 2.6f)
        };
        readonly List<Hazard> hazards = new List<Hazard>();
        readonly List<FlarePair> flarePairs = new List<FlarePair>();
        readonly List<Object> owned = new List<Object>();
        CircuitTrack track;
        RedlineBootstrap game;
        Material material, grieferHazardMaterial;
        Sprite rock, mud, fence, slab, glow;
        public int HazardCount => hazards.Count;
        public int MudCount { get; private set; }
        public int RockCount { get; private set; }
        public int FenceCount { get; private set; }
        public Vector2[] HazardPositions { get; private set; }
        public float[] HazardDistances { get; private set; }
        public string[] HazardLabels { get; private set; }
        public Vector2[] HazardSizes { get; private set; }
        public int[] HazardKinds { get; private set; }
        public float MinimumClearWidth { get; private set; } = float.MaxValue;
        public Vector2 TunnelEntrance { get; private set; }
        public Vector2 TunnelEnd { get; private set; }

        public void Initialize(CircuitTrack road)
        {
            track = road;
            game = track.GetComponentInParent<RedlineBootstrap>();
            material = new Material(Resources.Load<Shader>("RedlineUnlit"));
            material.SetFloat("_NightEmission", .24f); owned.Add(material);
            if (track.IsGriefer)
            {
                grieferHazardMaterial = new Material(material);
                grieferHazardMaterial.SetFloat("_NightEmission", 0);
                grieferHazardMaterial.SetFloat("_NightHazard", 1);
                owned.Add(grieferHazardMaterial);
            }
            rock = MakeSprite(0); mud = MakeSprite(1); fence = MakeSprite(2);
            slab = MakeSprite(3); glow = MakeSprite(4);
            // Spacing follows the route length. Alternating intrusions make the
            // driver change line rather than cruise past tiny shoulder props.
            int[] kinds = { 0, 1, 2, 0, 2, 1 };
            int count = track.IsGriefer ? 20 : 24;
            for (int i = 0; i < count; i++)
            {
                int kind = kinds[i % kinds.Length];
                if (track.IsGriefer && kind == 2) kind = 0;
                float side = (i & 1) == 0 ? 1 : -1;
                float lateral = side * (kind == 0 ? 1.5f : kind == 1 ? 1.55f : 1.7f);
                float fraction = track.IsGriefer ? .045f + i * .045f + (i % 4 == 2 ? .013f : 0) : .035f + i * .039f;
                float distance = track.Length * fraction;
                if (!track.IsGriefer || (!GrieferTraffic.IsTrafficZone(distance) && !track.IsGrieferRevealZone(distance)))
                    Add(distance, lateral, kind);
            }
            if (track.IsGriefer)
            {
                foreach (var placement in AdditionalGrieferRocks)
                {
                    if (GrieferTraffic.IsTrafficZone(placement.Distance) || track.IsGrieferRevealZone(placement.Distance))
                        continue;
                    if (hazards.Exists(hazard => Mathf.Abs(hazard.Distance - placement.Distance) < 24))
                        continue;
                    Add(placement.Distance, placement.Lateral, 0);
                }
                // The stage's warning display uses the first hazard ahead by distance.
                hazards.Sort((first, second) => first.Distance.CompareTo(second.Distance));
            }
            HazardPositions = new Vector2[hazards.Count];
            HazardDistances = new float[hazards.Count]; HazardLabels = new string[hazards.Count];
            HazardSizes = new Vector2[hazards.Count]; HazardKinds = new int[hazards.Count];
            for (int i = 0; i < hazards.Count; i++)
            {
                HazardPositions[i] = hazards[i].Position; HazardDistances[i] = hazards[i].Distance;
                HazardSizes[i] = hazards[i].Size; HazardKinds[i] = hazards[i].Kind;
                string escape = hazards[i].Lateral > 0 ? "LEFT" : "RIGHT";
                HazardLabels[i] = (hazards[i].Kind == 0 ? "ROCKS ON ROAD" : hazards[i].Kind == 1 ?
                    "MUD ON ROAD" : "FENCE ON ROAD") + " / KEEP " + escape;
            }
            BuildTunnel();
            if (track.IsGriefer) BuildRoadMarkers();
        }

        void BuildRoadMarkers()
        {
            // Leave the first hairpin and stretches between encounters free of fixed lights.
            foreach (float progress in new[] { .025f, .094f, .20f, .40f, .61f, .80f })
            {
                var pair = new FlarePair
                {
                    Distance = track.Length * progress,
                    Core = MakeEmissive(FlareCore),
                    Spill = MakeEmissive(FlareSpill)
                };
                flarePairs.Add(pair);
                var road = track.GetAtDistance(pair.Distance);
                Vector2 right = new Vector2(road.tangent.y, -road.tangent.x);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 position = road.point + right * (track.roadHalfWidth + .35f) * side;
                    Draw("Red road flare spill", glow, position, road.tangent, new Vector2(16, 23),
                        Color.white, 4).sharedMaterial = pair.Spill;
                    Draw("Red road flare", glow, position, road.tangent, new Vector2(.85f, 2.2f),
                        Color.white, 6).sharedMaterial = pair.Core;
                }
            }
        }

        void LateUpdate()
        {
            if (flarePairs.Count == 0 || !game || !game.Rally) return;
            float progress = game.Rally.ProgressDistance;
            foreach (var pair in flarePairs)
            {
                float intensity = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(pair.Distance + 1, pair.Distance + 28, progress));
                if (Mathf.Approximately(pair.Intensity, intensity)) continue;
                pair.Intensity = intensity;
                SetFlareIntensity(pair.Core, FlareCore, intensity);
                SetFlareIntensity(pair.Spill, FlareSpill, intensity);
            }
        }

        static void SetFlareIntensity(Material lamp, Color tint, float strength)
        {
            tint.a *= strength;
            lamp.SetColor(TintId, tint);
        }

        void Add(float distance, float lateral, int kind)
        {
            if (distance > track.Length - 120) return;
            var point = track.GetAtDistance(distance);
            var right = new Vector2(point.tangent.y, -point.tangent.x);
            Vector2 size = kind == 0 ? new Vector2(4.8f, 5.2f) : kind == 1 ? new Vector2(8.0f, 12.5f) : new Vector2(7.0f, 1.7f);
            var hazard = new Hazard { Position = point.point + right * lateral, Forward = point.tangent,
                Size = size, Kind = kind, Distance = distance, Lateral = lateral };
            MinimumClearWidth = Mathf.Min(MinimumClearWidth, track.roadHalfWidth + Mathf.Abs(lateral) - size.x * .5f);
            hazards.Add(hazard);
            var obstacle = Draw(kind == 0 ? "Loose rocks" : kind == 1 ? "Slippery mud" : "Broken roadside fence",
                kind == 0 ? rock : kind == 1 ? mud : fence, hazard.Position, point.tangent, size, Color.white, 5);
            if (grieferHazardMaterial) obstacle.sharedMaterial = grieferHazardMaterial;
            if (kind == 0) RockCount++; else if (kind == 1) MudCount++; else FenceCount++;
        }

        public HazardSurface Sample(Vector2 position)
        {
            var result = new HazardSurface { GripMultiplier = 1 };
            foreach (var h in hazards)
            {
                Vector2 delta = position - h.Position, right = new Vector2(h.Forward.y, -h.Forward.x);
                float x = Vector2.Dot(delta, right), y = Vector2.Dot(delta, h.Forward);
                float radiusX = h.Size.x * .5f + .88f, radiusY = h.Size.y * .5f + 1.65f;
                if (x * x / (radiusX * radiusX) + y * y / (radiusY * radiusY) > 1) continue;
                if (h.Kind == 1) { result.IsMud = true; result.GripMultiplier = .34f; result.Drag = 2.8f; }
                else { result.Impact = h.Kind == 0 ? .68f : .48f; result.YawKick = x >= 0 ? 85 : -85; }
            }
            return result;
        }

        /// <summary>A smooth clear-side line used by the optional complete-drive QA.</summary>
        public float SafeLateralOffsetAt(float distance)
        {
            float offset = 0, strongest = 0;
            foreach (var h in hazards)
            {
                float ahead = h.Distance - distance;
                float approach = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(80, 28, ahead));
                float release = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(12, 55, -ahead));
                float weight = approach * release;
                if (weight <= strongest) continue;
                strongest = weight;
                float clearance = h.Kind == 0 ? 4.2f : h.Kind == 1 ? 5.0f : 4.8f;
                offset = (h.Lateral > 0 ? -1 : 1) * clearance * weight;
            }
            return offset;
        }

        void BuildTunnel()
        {
            var entry = track.GetAtDistance(track.Length - 35);
            Vector2 f = entry.tangent, r = new Vector2(f.y, -f.x);
            float halfWidth = track.roadHalfWidth;
            TunnelEntrance = entry.point; TunnelEnd = track.GetAtDistance(track.Length).point;
            Draw("Tunnel dark interior", slab, entry.point + f * 21, f, new Vector2(halfWidth * 2, 42), new Color(.045f,.052f,.062f), 6);
            for (int side = -1; side <= 1; side += 2)
            {
                Draw("Tunnel concrete wall", slab, entry.point + f * 20 + r * (side * (halfWidth + 1.2f)), f,
                    new Vector2(2.4f, 46), new Color(.48f,.49f,.49f), 18);
                Draw("Tunnel entrance pillar", slab, entry.point + r * (side * (halfWidth + 1.2f)), f,
                    new Vector2(3, 4), new Color(.59f,.59f,.54f), 19);
                Color marker = track.IsGriefer ? new Color(1, .48f, .16f, .95f) : new Color(1,.84f,.49f,.9f);
                Draw("Tunnel marker", glow, entry.point - f * 1.2f + r * (side * (halfWidth + .3f)), f,
                    new Vector2(1, 1.8f), marker, 21, true);
            }
            // The car is visibly swallowed by the roof during its guided finish.
            Draw("Tunnel roof", slab, entry.point + f * 27, f, new Vector2(halfWidth * 2 + 5, 36), new Color(.20f,.23f,.25f), 20);
            Draw("Tunnel portal lintel", slab, entry.point + f * 8.6f, f, new Vector2(halfWidth * 2 + 5, 2.4f), new Color(.47f,.48f,.45f), 21);
            if (track.IsGriefer)
            {
                Draw("Warm tunnel approach", glow, entry.point - f * 45, f, new Vector2(54, 150),
                    new Color(.75f, .30f, .055f, .20f), 4, true);
                Draw("Tunnel threshold light", glow, entry.point - f * 6, f, new Vector2(halfWidth * 2.7f, 33),
                    new Color(1, .45f, .11f, .39f), 7, true);
                Draw("Steady tunnel lintel light", glow, entry.point + f * 8.4f, f, new Vector2(halfWidth * 1.75f, .78f),
                    new Color(1, .59f, .21f, .8f), 22, true);
            }
        }

        Material MakeEmissive(Color tint)
        {
            var lamp = new Material(material);
            lamp.SetFloat("_NightEmission", 1);
            lamp.SetColor(TintId, tint);
            owned.Add(lamp);
            return lamp;
        }

        SpriteRenderer Draw(string title, Sprite sprite, Vector2 position, Vector2 forward, Vector2 size, Color tint, int order, bool emissive = false)
        {
            var child = new GameObject(title); child.transform.SetParent(transform, false);
            child.transform.position = new Vector3(position.x, position.y, -order * .01f);
            child.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(forward.y, forward.x) * Mathf.Rad2Deg - 90);
            child.transform.localScale = new Vector3(size.x, size.y, 1);
            var renderer = child.AddComponent<SpriteRenderer>(); renderer.sprite = sprite;
            renderer.sharedMaterial = material; renderer.color = tint; renderer.sortingOrder = order;
            if (emissive)
            {
                renderer.color = Color.white;
                renderer.sharedMaterial = MakeEmissive(tint);
            }
            return renderer;
        }

        Sprite MakeSprite(int kind)
        {
            const int n = 128;
            var texture = new Texture2D(n,n,TextureFormat.RGBA32,true) { name = "Rally surface " + kind,
                filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[n*n]; uint seed = 43739u + (uint)kind * 73;
            for (int y=0;y<n;y++) for (int x=0;x<n;x++)
            {
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float noise = (seed & 65535)/65535f-.5f;
                float px=(x+.5f)/n*2-1, py=(y+.5f)/n*2-1;
                float radius=Mathf.Sqrt(px*px+py*py);
                Color c;
                if (kind==0)
                {
                    // Several differently sized stones form a broad loose cluster.
                    float a = Stone(px, py, -.28f, -.14f, .65f, .58f, 0);
                    float b = Stone(px, py, .38f, -.12f, .52f, .55f, 1);
                    float d = Stone(px, py, .02f, .45f, .57f, .49f, 2);
                    float e = Stone(px, py, .10f, -.60f, .40f, .35f, 3);
                    float alpha = Mathf.Max(Mathf.Max(a,b),Mathf.Max(d,e));
                    float face = d > .5f ? py-.45f : b > .5f ? py+.12f : a > .5f ? py+.14f : py+.60f;
                    float shade = .49f + noise*.065f + face*.12f;
                    // Thin cracks remain visible without making the rocks shiny.
                    if (a>.4f && b>.4f || d>.4f && (a>.4f || b>.4f)) shade-=.09f;
                    c = new Color(shade,shade+.015f,shade+.025f,alpha);
                }
                else if (kind==1)
                {
                    float edge=.85f+.045f*Mathf.Sin(py*16+px*9);
                    float rut=Mathf.Pow(Mathf.Sin(px*15+py*.9f),12)*.04f;
                    c=new Color(.30f+noise*.035f-rut,.225f+noise*.025f-rut,.135f+noise*.025f-rut,
                        (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(edge-.09f,edge+.05f,radius)))*.88f);
                }
                else if (kind==2)
                {
                    // Broken cross rails and posts, spread across part of a lane.
                    bool wood = Plank(px,py,-.22f,.12f,-.14f,.75f,.13f)
                        || Plank(px,py,-.25f,-.38f,.13f,.70f,.11f)
                        || Plank(px,py,.60f,.20f,.78f,.41f,.13f)
                        || Plank(px,py,-.64f,.04f,1.57f,.80f,.07f)
                        || Plank(px,py,.34f,-.02f,1.38f,.68f,.07f);
                    float grain = Mathf.Sin(px*120+py*9)*.025f;
                    c=new Color(.55f+noise*.065f+grain,.405f+noise*.045f+grain,.245f+noise*.035f,wood?1:0);
                }
                else if (kind==4) c=new Color(1,1,1,Mathf.Pow(Mathf.Clamp01(1-radius*radius),2));
                else c=new Color(1+noise*.07f,1+noise*.07f,1+noise*.07f,1);
                pixels[y*n+x]=c;
            }
            texture.SetPixels(pixels); texture.Apply(true,false); owned.Add(texture);
            var sprite=Sprite.Create(texture,new Rect(0,0,n,n),Vector2.one*.5f,n); owned.Add(sprite); return sprite;
        }

        static float Stone(float x, float y, float cx, float cy, float rx, float ry, float seed)
        {
            float px=(x-cx)/rx, py=(y-cy)/ry;
            float angle=Mathf.Atan2(py,px);
            float edge=.96f+.055f*Mathf.Sin(angle*5+seed*1.7f)+.025f*Mathf.Sin(angle*9+seed);
            float radius=Mathf.Sqrt(px*px+py*py);
            return 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(edge-.035f,edge+.015f,radius));
        }

        static bool Plank(float x, float y, float cx, float cy, float angle, float halfLength, float halfWidth)
        {
            float dx=x-cx, dy=y-cy, cosine=Mathf.Cos(angle), sine=Mathf.Sin(angle);
            float along=dx*cosine+dy*sine, across=-dx*sine+dy*cosine;
            return Mathf.Abs(along)<halfLength && Mathf.Abs(across)<halfWidth;
        }

        void OnDestroy() { foreach (var asset in owned) if (asset) Destroy(asset); }
    }
}
