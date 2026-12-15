using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    // Everything here belongs to the road. Retrying re-arms the same sites and
    // keeps their randomized clear lanes in sync with the traffic planner.
    internal sealed class StormRoad
    {
        internal static readonly (float distance, float lateral, bool oil, bool strike)[] Layout =
        {
            (67, 2.7f, false, false), (255, -2.6f, false, false), (300, -2.5f, true, false),
            (500, -2.4f, false, true), (595, 2.6f, false, true),
            (909, 2.6f, false, false),
            (1167, -2.5f, false, true), (1610, 2.3f, false, true), (1772, -2.6f, false, true)
        };

        internal sealed class StrikeSite
        {
            internal float Station, Age, Reach;
            internal Vector2 Base, Inward;
            internal Transform Pole;
            internal GameObject Rubble, Beacon;
            internal bool Pending => Age < FallTime;
        }

        const float FallTime = .22f;
        readonly List<StrikeSite> sites = new List<StrikeSite>(5);
        readonly RallyHazards hazards;
        readonly CircuitTrack track;
        readonly RedlineBootstrap game;
        readonly List<Object> owned;
        readonly float start, end, wall;

        internal StormRoad(RallyHazards hazards, CircuitTrack track, RedlineBootstrap game, List<Object> owned)
        {
            this.hazards = hazards;
            this.track = track;
            this.game = game;
            this.owned = owned;
            start = track.Length * StormProfile.TunnelStart;
            end = track.Length * StormProfile.TunnelEnd;
            wall = track.roadHalfWidth + track.sidewalkWidth;
        }

        internal void BuildSite(StrikeSite site, float station, float offset, SpriteRenderer rubble, Sprite slab)
        {
            var road = track.GetAtDistance(station);
            site.Station = station;
            site.Inward = new Vector2(-road.tangent.y, road.tangent.x) * Mathf.Sign(offset);
            site.Base = road.point - site.Inward * (wall + .7f);
            site.Reach = wall + .7f - Mathf.Abs(offset);
            site.Rubble = rubble.gameObject;
            hazards.Draw("Pylon foot", slab, site.Base, road.tangent, new Vector2(1.7f, 2.2f),
                new Color(.42f,.35f,.33f), 5);
            site.Pole = hazards.Draw("Steel mast", slab, site.Base, site.Inward, Vector2.one,
                new Color(.52f,.46f,.44f), 6).transform;
            site.Beacon = hazards.Draw("Pylon lamp", slab, site.Base, road.tangent, new Vector2(.38f,.85f),
                new Color(.94f,.16f,.08f), 7, true).gameObject;
            var brace = hazards.Draw("Broken crossarm", slab, rubble.transform.position, road.tangent + site.Inward * .25f,
                new Vector2(.48f, 3f), new Color(.64f,.57f,.52f), 7);
            brace.transform.SetParent(rubble.transform, true);
            sites.Add(site);
        }

        internal void Reset()
        {
            foreach (var site in sites)
            {
                site.Age = game.Menu.LightningEnabled ? -1 : FallTime;
                site.Beacon.SetActive(site.Pending);
                site.Rubble.SetActive(!site.Pending);
                Pose(site);
            }
        }

        static void Pose(StrikeSite site)
        {
            float t = Mathf.Clamp01(site.Age / FallTime);
            float length = Mathf.Lerp(.7f, site.Reach, t * t);
            site.Pole.position = (Vector3)(site.Base + site.Inward * (.5f * length)) + Vector3.back * .06f;
            site.Pole.localScale = new Vector3(.46f, length, 1);
        }

        internal bool Step(float station, float lateral)
        {
            // Trigger near the forward edge of the camera. No area damage from
            // the bolt itself. Only the settled wreckage enters Sample().
            float lead = Mathf.Clamp(32 + game.Car.Velocity.magnitude * .33f, 32, 50);
            foreach (var site in sites)
            {
                if (!site.Pending) continue;
                if (site.Age < 0)
                {
                    float gap = site.Station - station;
                    if (gap > lead) break;
                    if (gap < 20) continue; // never drop onto a recovered car
                    site.Age = 0;
                    site.Beacon.SetActive(false);
                    game.Atmosphere.Strike(site.Base);
                }
                site.Age += Time.fixedDeltaTime;
                Pose(site);
                if (!site.Pending) site.Rubble.SetActive(true);
            }
            return station >= start && station <= end && lateral > wall - .8f;
        }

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
