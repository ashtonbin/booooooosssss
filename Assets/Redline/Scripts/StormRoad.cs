using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    // Everything here belongs to the road. Retrying re-arms the same sites and
    // keeps their randomized clear lanes in sync with the traffic planner.
    internal sealed class StormRoad
    {
        internal static readonly (float distance, float lateral, bool oil)[] Layout =
        {
            (67, 2.7f, false), (255, -2.6f, false), (300, -2.5f, true),
            (500, -2.4f, false), (595, 2.6f, false),
            (909, 2.6f, false),
            (1167, -2.5f, false), (1610, 2.3f, false), (1772, -2.6f, false)
        };

        readonly RallyHazards hazards;
        readonly CircuitTrack track;
        readonly List<Object> owned;
        readonly float start, end, wall;

        internal StormRoad(RallyHazards hazards, CircuitTrack track, List<Object> owned)
        {
            this.hazards = hazards;
            this.track = track;
            this.owned = owned;
            start = track.Length * StormProfile.TunnelStart;
            end = track.Length * StormProfile.TunnelEnd;
            wall = track.roadHalfWidth + track.sidewalkWidth;
        }

        internal bool Step(float station, float lateral) =>
            station >= start && station <= end && lateral > wall - .8f;

        internal void BuildTunnel(Material material, Sprite slab, Sprite glow)
        {
            // One continuous mesh for both retaining walls, lips, expansion joints
            // and dark cutaway. Sample the same stations as the car and traffic.
            var vertices = new List<Vector3>();
            var colors = new List<Color32>();
            var indices = new List<int>();
            void Strip(Vector2 a, Vector2 b, Vector2 normalA, Vector2 normalB,
                float inner, float outer, Color32 color)
            {
                int i = vertices.Count;
                vertices.Add(a + normalA * inner);
                vertices.Add(a + normalA * outer);
                vertices.Add(b + normalB * inner);
                vertices.Add(b + normalB * outer);
                for (int j = 0; j < 4; j++) colors.Add(color);
                indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
                indices.Add(i + 1); indices.Add(i + 3); indices.Add(i + 2);
            }
            int panels = Mathf.CeilToInt((end - start) / 2);
            var prev = track.GetAtDistance(start);
            for (int i = 1; i <= panels; i++)
            {
                var next = track.GetAtDistance(Mathf.Lerp(start, end, (float)i / panels));
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 n = side * new Vector2(prev.tangent.y, -prev.tangent.x);
                    Vector2 m = side * new Vector2(next.tangent.y, -next.tangent.x);
                    bool rib = i % 5 == 0 || i == 1 || i == panels;
                    Strip(prev.point, next.point, n, m, wall, wall + .22f, new Color32(179,146,136,255));
                    Strip(prev.point, next.point, n, m, wall + .22f, wall + 1.65f, rib ?
                        new Color32(67,59,58,255) : new Color32(121,112,108,255));
                    Strip(prev.point, next.point, n, m, wall + 1.65f, wall + 3, new Color32(48,42,43,255));
                }
                prev = next;
            }
            var mesh = new Mesh { name = "Emergency tunnel walls" };
            owned.Add(mesh);
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
            mesh.UploadMeshData(true);
            var walls = new GameObject(mesh.name);
            walls.transform.SetParent(track.transform, false);
            walls.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = walls.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 4;
            int bays = Mathf.RoundToInt((end - start) / 22);
            var lamp = new Material(material);
            lamp.SetFloat("_NightEmission", 1);
            owned.Add(lamp);
            for (int i = 0; i <= bays; i++)
            {
                var road = track.GetAtDistance(Mathf.Lerp(start, end, (float)i / bays));
                Vector2 right = new Vector2(road.tangent.y, -road.tangent.x);
                bool portal = i == 0 || i == bays;
                if (portal)
                    hazards.Draw("Portal shadow", slab, road.point, road.tangent, new Vector2(wall * 2, 2),
                        new Color(.025f,.01f,.01f,.63f), 4);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 p = road.point + side * right * (wall + .18f);
                    if (portal)
                        hazards.Draw("Portal support", slab, p + side * right * 2, road.tangent,
                            new Vector2(4.2f, 3.8f), new Color(.54f,.47f,.45f), 5);
                    hazards.Draw("Emergency wash", glow, p, road.tangent, new Vector2(15, 18),
                        new Color(.59f,.008f,.012f,portal ? .54f : .30f), 6).sharedMaterial = lamp;
                    hazards.Draw("Emergency strip", slab, p, road.tangent, new Vector2(.23f, portal ? 3 : 1.4f),
                        new Color(.82f,.042f,.026f), 7).sharedMaterial = lamp;
                }
            }
        }
    }
}
