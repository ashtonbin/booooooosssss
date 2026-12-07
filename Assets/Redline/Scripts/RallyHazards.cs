using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    /// <summary>Sparse road contacts. Every obstacle leaves a clear way past.</summary>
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
            public float Distance;
        }
        readonly List<Hazard> hazards = new List<Hazard>();
        readonly List<Object> owned = new List<Object>();
        CircuitTrack track;
        Material material;
        Sprite rock, mud, fence, slab, glow;
        public int HazardCount => hazards.Count;
        public int MudCount { get; private set; }
        public int RockCount { get; private set; }
        public int FenceCount { get; private set; }
        public Vector2[] HazardPositions { get; private set; }
        public float[] HazardDistances { get; private set; }
        public string[] HazardLabels { get; private set; }
        public Vector2 TunnelEntrance { get; private set; }
        public Vector2 TunnelEnd { get; private set; }

        public void Initialize(CircuitTrack road)
        {
            track = road;
            material = new Material(Resources.Load<Shader>("RedlineUnlit")); owned.Add(material);
            rock = MakeSprite(0); mud = MakeSprite(1); fence = MakeSprite(2);
            slab = MakeSprite(3); glow = MakeSprite(4);
            Add(340, 3.7f, 0); Add(690, -2.2f, 1); Add(1040, 4.4f, 2);
            Add(1250, -3.7f, 0); Add(1610, 2.2f, 1); Add(1990, -4.4f, 2);
            Add(2220, 3.8f, 0); Add(2580, -1.7f, 1); Add(2910, 4.3f, 2);
            Add(3120, -3.6f, 0); Add(3450, 2.0f, 1); Add(3780, -3.8f, 0);
            HazardPositions = new Vector2[hazards.Count];
            HazardDistances = new float[hazards.Count]; HazardLabels = new string[hazards.Count];
            for (int i = 0; i < hazards.Count; i++)
            {
                HazardPositions[i] = hazards[i].Position; HazardDistances[i] = hazards[i].Distance;
                string side = Vector2.Dot(hazards[i].Position - track.GetAtDistance(hazards[i].Distance).point,
                    new Vector2(hazards[i].Forward.y, -hazards[i].Forward.x)) > 0 ? "RIGHT" : "LEFT";
                HazardLabels[i] = hazards[i].Kind == 1 ? "MUD — EASY ON THE GAS" :
                    (hazards[i].Kind == 0 ? "ROCKS " : "BROKEN FENCE ") + side + " — KEEP " + (side == "RIGHT" ? "LEFT" : "RIGHT");
            }
            BuildTunnel();
        }

        void Add(float distance, float lateral, int kind)
        {
            if (distance > track.Length - 120) return;
            var point = track.GetAtDistance(distance);
            var right = new Vector2(point.tangent.y, -point.tangent.x);
            Vector2 size = kind == 0 ? new Vector2(1.35f, 1.65f) : kind == 1 ? new Vector2(5.3f, 8.4f) : new Vector2(3.1f, .65f);
            var hazard = new Hazard { Position = point.point + right * lateral, Forward = point.tangent,
                Size = size, Kind = kind, Distance = distance };
            hazards.Add(hazard);
            Draw(kind == 0 ? "Loose rocks" : kind == 1 ? "Slippery mud" : "Broken roadside fence",
                kind == 0 ? rock : kind == 1 ? mud : fence, hazard.Position, point.tangent, size, Color.white, 5);
            if (kind == 0) RockCount++; else if (kind == 1) MudCount++; else FenceCount++;
        }

        public HazardSurface Sample(Vector2 position)
        {
            var result = new HazardSurface { GripMultiplier = 1 };
            foreach (var h in hazards)
            {
                Vector2 delta = position - h.Position, right = new Vector2(h.Forward.y, -h.Forward.x);
                float x = Vector2.Dot(delta, right), y = Vector2.Dot(delta, h.Forward);
                float radiusX = h.Size.x * .5f + .65f, radiusY = h.Size.y * .5f + .8f;
                if (x * x / (radiusX * radiusX) + y * y / (radiusY * radiusY) > 1) continue;
                if (h.Kind == 1) { result.IsMud = true; result.GripMultiplier = .34f; result.Drag = 2.8f; }
                else { result.Impact = h.Kind == 0 ? .68f : .48f; result.YawKick = x >= 0 ? 85 : -85; }
            }
            return result;
        }

        void BuildTunnel()
        {
            var entry = track.GetAtDistance(track.Length - 35);
            Vector2 f = entry.tangent, r = new Vector2(f.y, -f.x);
            TunnelEntrance = entry.point; TunnelEnd = track.GetAtDistance(track.Length).point;
            Draw("Tunnel dark interior", slab, entry.point + f * 21, f, new Vector2(12, 42), new Color(.045f,.052f,.062f), 6);
            for (int side = -1; side <= 1; side += 2)
            {
                Draw("Tunnel concrete wall", slab, entry.point + f * 20 + r * (side * 7.2f), f,
                    new Vector2(2.4f, 46), new Color(.48f,.49f,.49f), 18);
                Draw("Tunnel entrance pillar", slab, entry.point + r * (side * 7.2f), f,
                    new Vector2(3, 4), new Color(.59f,.59f,.54f), 19);
                Draw("Warm tunnel marker", glow, entry.point - f * 1.2f + r * (side * 6.3f), f,
                    new Vector2(1, 1.8f), new Color(1,.84f,.49f,.9f), 21, true);
            }
            // The car is visibly swallowed by the roof during its guided finish.
            Draw("Tunnel roof", slab, entry.point + f * 27, f, new Vector2(17, 36), new Color(.20f,.23f,.25f), 20);
            Draw("Tunnel portal lintel", slab, entry.point + f * 8.6f, f, new Vector2(17, 2.4f), new Color(.47f,.48f,.45f), 21);
        }

        void Draw(string title, Sprite sprite, Vector2 position, Vector2 forward, Vector2 size, Color tint, int order, bool emissive = false)
        {
            var child = new GameObject(title); child.transform.SetParent(transform, false);
            child.transform.position = new Vector3(position.x, position.y, -order * .01f);
            child.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(forward.y, forward.x) * Mathf.Rad2Deg - 90);
            child.transform.localScale = new Vector3(size.x, size.y, 1);
            var renderer = child.AddComponent<SpriteRenderer>(); renderer.sprite = sprite;
            renderer.sharedMaterial = material; renderer.color = tint; renderer.sortingOrder = order;
            if (emissive)
            {
                var lamp = new Material(material); lamp.SetFloat("_NightEmission", 1); owned.Add(lamp);
                renderer.sharedMaterial = lamp;
            }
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
                    float edge=.87f+.045f*Mathf.Sin(Mathf.Atan2(py,px)*7);
                    c=new Color(.49f+noise*.09f-py*.10f,.50f+noise*.08f-py*.09f,.48f+noise*.08f-py*.08f,
                        1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(edge-.045f,edge+.015f,radius)));
                }
                else if (kind==1)
                {
                    float edge=.85f+.045f*Mathf.Sin(py*16+px*9);
                    float rut=Mathf.Pow(Mathf.Sin(px*15+py*.9f),12)*.04f;
                    c=new Color(.24f+noise*.035f-rut,.18f+noise*.025f-rut,.115f+noise*.025f-rut,
                        (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(edge-.09f,edge+.05f,radius)))*.88f);
                }
                else if (kind==2)
                {
                    bool wood=Mathf.Abs(py)<.2f || Mathf.Abs(px+.66f)<.09f || Mathf.Abs(px-.58f)<.09f;
                    c=new Color(.43f+noise*.06f,.33f+noise*.045f,.22f+noise*.035f,wood?1:0);
                }
                else if (kind==4) c=new Color(1,1,1,Mathf.Pow(Mathf.Clamp01(1-radius*radius),2));
                else c=new Color(1+noise*.07f,1+noise*.07f,1+noise*.07f,1);
                pixels[y*n+x]=c;
            }
            texture.SetPixels(pixels); texture.Apply(true,false); owned.Add(texture);
            var sprite=Sprite.Create(texture,new Rect(0,0,n,n),Vector2.one*.5f,n); owned.Add(sprite); return sprite;
        }

        void OnDestroy() { foreach (var asset in owned) if (asset) Destroy(asset); }
    }
}
