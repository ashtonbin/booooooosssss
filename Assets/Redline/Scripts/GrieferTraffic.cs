using UnityEngine;

namespace Redline
{
    /// <summary>One oncoming car at a time, with a fixed escape side and a limited lateral lunge.</summary>
    public sealed class GrieferTraffic : MonoBehaviour
    {
        static readonly float[] Encounters = { 118, 335, 635, 780, 998, 1218, 1435, 1648 };
        const float SpawnLead = 112;
        const float SquealRange = 102;
        const float WarningRange = 90;
        const float BaseOffset = 3.7f;
        const float MaxLunge = 2.3f;
        const float LateralSpeed = 4.4f;

        CircuitTrack track;
        RedlineBootstrap game;
        ChargerVisual car;
        AudioSource tireWarning;
        AudioClip tireSqueal;
        bool warningPaused, warningPlayed;
        Material paint, lamps;
        Texture2D lensTexture;
        Sprite lens;
        int nextEncounter;
        int laneSide;
        float along, lateral, speed, driveTime, yaw;
        Vector2 position;
        public float Gap { get; private set; }
        public int PassedCount { get; private set; }
        public bool WarningActive => car && car.gameObject.activeSelf && Gap >= 0 && Gap <= WarningRange;
        public string EscapeSide => laneSide > 0 ? "left" : "right";

        public static bool IsTrafficZone(float distance)
        {
            foreach (float encounter in Encounters)
                if (distance >= encounter - 14 && distance <= encounter + 110) return true;
            return false;
        }

        public void Initialize(CircuitTrack road)
        {
            track = road;
            game = road.GetComponentInParent<RedlineBootstrap>();
            car = ChargerVisual.Create(transform);
            car.name = "Oncoming griefer car";
            Shader shader = Resources.Load<Shader>("RedlineUnlit");
            paint = new Material(shader);
            paint.SetFloat("_NightEmission", .85f);
            paint.SetColor("_Color", new Color(1, .45f, .35f));
            car.Body.sharedMaterial = paint;

            lamps = new Material(shader);
            lamps.SetFloat("_NightEmission", 1);
            lamps.SetColor("_Color", new Color(1, .035f, .022f));
            const int size = 24;
            lensTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var uv = new Vector2(x + .5f, y + .5f) * (2f / size) - Vector2.one;
                    pixels[y * size + x] = new Color(1, 1, 1, 1 - Mathf.SmoothStep(.05f, 1, uv.magnitude));
                }
            lensTexture.SetPixels(pixels);
            lensTexture.Apply();
            lens = Sprite.Create(lensTexture, new Rect(0, 0, size, size), Vector2.one * .5f, size);
            for (int side = -1; side <= 1; side += 2)
            {
                var light = new GameObject("Red oncoming lens").AddComponent<SpriteRenderer>();
                light.transform.SetParent(car.transform, false);
                light.transform.localPosition = new Vector3(side * .71f, 2.15f, -.12f);
                light.transform.localScale = new Vector3(.85f, 1.05f, 1);
                light.sprite = lens;
                light.sharedMaterial = lamps;
                light.sortingOrder = 13;
            }
            tireSqueal = BuildTireSqueal();
            tireWarning = gameObject.AddComponent<AudioSource>();
            tireWarning.playOnAwake = false;
            tireWarning.spatialBlend = 0;
            tireWarning.priority = 96;
            tireWarning.clip = tireSqueal;
            ResetTraffic();
        }

        public void ResetTraffic()
        {
            nextEncounter = PassedCount = 0;
            StopTraffic();
        }

        public void StopTraffic()
        {
            Gap = float.PositiveInfinity;
            if (car) car.gameObject.SetActive(false);
            if (tireWarning) tireWarning.Stop();
            warningPaused = false;
        }

        public bool Step(float playerDistance, Vector2 playerPosition, Vector2 playerVelocity,
            CircuitTrack.Surface playerRoad, float dt)
        {
            if (!car.gameObject.activeSelf)
            {
                if (nextEncounter >= Encounters.Length || playerDistance < Encounters[nextEncounter]) return false;
                along = playerDistance + SpawnLead;
                laneSide = (nextEncounter & 1) == 0 ? 1 : -1;
                lateral = laneSide * BaseOffset;
                driveTime = yaw = 0;
                speed = 17 + nextEncounter % 3 * 2;
                nextEncounter++;
                warningPlayed = false;
                car.gameObject.SetActive(true);
                PlaceCar();
            }

            Vector2 previousPosition = position;
            Gap = along - playerDistance;
            driveTime += dt;
            float previousLateral = lateral;
            if (Gap > 13)
            {
                var right = new Vector2(playerRoad.tangent.y, -playerRoad.tangent.x);
                float playerOffset = Vector2.Dot(playerPosition - playerRoad.point, right);
                float attack = Mathf.Clamp(playerOffset * laneSide, BaseOffset - MaxLunge, BaseOffset + .7f);
                float weave = 2.2f * Mathf.Sin(driveTime * 3.8f + nextEncounter)
                    + .85f * Mathf.Sin(driveTime * 8.1f);
                float target = Mathf.Clamp(attack + weave, .8f, track.roadHalfWidth - 1.4f);
                lateral = Mathf.MoveTowards(lateral, laneSide * target, LateralSpeed * dt);
            }
            float steer = Mathf.Atan2((lateral - previousLateral) / dt, speed) * Mathf.Rad2Deg;
            yaw = Mathf.MoveTowards(yaw, steer, 170 * dt);
            along -= speed * dt;
            Vector2 forward = PlaceCar();
            Gap = along - playerDistance;
            if (!warningPlayed && Gap <= SquealRange)
            {
                warningPlayed = true;
                PlayTireWarning(playerPosition);
            }

            // Sweep the combined car footprint so fast opposing cars cannot pass through each other.
            var sideAxis = new Vector2(forward.y, -forward.x);
            Vector2 start = playerPosition - playerVelocity * dt - previousPosition;
            Vector2 end = playerPosition - position;
            start = new Vector2(Vector2.Dot(start, sideAxis) / 2.05f, Vector2.Dot(start, forward) / 4.55f);
            end = new Vector2(Vector2.Dot(end, sideAxis) / 2.05f, Vector2.Dot(end, forward) / 4.55f);
            Vector2 delta = end - start;
            float closest = Mathf.Clamp01(-Vector2.Dot(start, delta) / Mathf.Max(.0001f, delta.sqrMagnitude));
            if ((start + delta * closest).sqrMagnitude <= 1) return true;

            if (Gap < -35 || along < 0)
            {
                PassedCount++;
                StopTraffic();
            }
            return false;
        }

        Vector2 PlaceCar()
        {
            var road = track.GetAtDistance(along);
            Vector2 right = new Vector2(road.tangent.y, -road.tangent.x);
            position = road.point + right * lateral;
            Vector2 forward = -road.tangent;
            car.transform.SetPositionAndRotation(position,
                Quaternion.Euler(0, 0, Mathf.Atan2(forward.y, forward.x) * Mathf.Rad2Deg - 90 + yaw));
            return forward;
        }

        // The cue sounds from ahead before the oncoming car gets close enough to see clearly.
        void PlayTireWarning(Vector2 playerPosition)
        {
            if (!tireWarning || !game) return;
            tireWarning.panStereo = Mathf.Clamp((position.x - playerPosition.x) / 55f, -.46f, .46f);
            tireWarning.pitch = laneSide > 0 ? 1.035f : .965f;
            tireWarning.volume = game.Muted ? 0 : game.Master * .57f;
            tireWarning.Play();
        }

        void Update()
        {
            if (!tireWarning || !game) return;
            if (!game.Started)
            {
                if (tireWarning.isPlaying || warningPaused) StopTraffic();
                return;
            }
            tireWarning.volume = game.Muted ? 0 : game.Master * .57f;
            if (game.Paused && tireWarning.isPlaying)
            {
                tireWarning.Pause();
                warningPaused = true;
            }
            else if (!game.Paused && warningPaused)
            {
                tireWarning.UnPause();
                warningPaused = false;
            }
        }

        static AudioClip BuildTireSqueal()
        {
            const int rate = 24000;
            const float length = .86f;
            var samples = new float[Mathf.RoundToInt(rate * length)];
            float phase = 0, slowerPhase = 0, fastNoise = 0, slowNoise = 0;
            uint state = 9247;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = i / (float)rate;
                float rise = Mathf.SmoothStep(0, 1, Mathf.Clamp01(t / .14f));
                float release = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.30f, length, t));
                float pitch = 680 + 430 * rise - 355 * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.31f, length, t));
                pitch += 47 * Mathf.Sin(t * 63) + 21 * Mathf.Sin(t * 107);
                phase += pitch * (2 * Mathf.PI / rate);
                slowerPhase += pitch * .64f * (2 * Mathf.PI / rate);

                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                float noise = (state & 65535) / 32768f - 1;
                fastNoise += (noise - fastNoise) * .42f;
                slowNoise += (noise - slowNoise) * .07f;
                float scrub = (fastNoise - slowNoise) * .24f;
                float squeal = Mathf.Sin(phase) * .49f + Mathf.Sin(phase * 2) * .14f
                    + Mathf.Sin(slowerPhase + 1.5f) * .16f + scrub;
                samples[i] = Mathf.Clamp(squeal * rise * release * (.82f + .18f * Mathf.Sin(t * 111)), -.78f, .78f);
            }
            var clip = AudioClip.Create("Oncoming tires", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        void OnDestroy()
        {
            if (tireSqueal) Destroy(tireSqueal);
            if (paint) Destroy(paint);
            if (lamps) Destroy(lamps);
            if (lens) Destroy(lens);
            if (lensTexture) Destroy(lensTexture);
        }
    }
}
