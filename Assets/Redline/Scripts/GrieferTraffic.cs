using UnityEngine;

namespace Redline
{
    // One pooled car owns each wave until it clears the camera. Gap counts
    // down to the pass from either direction. Only the first three stages use real traffic.
    public sealed class GrieferTraffic : MonoBehaviour
    {
        // One quiet crossing inside the emergency tunnel, then two closer
        // pairs. Both road variants and the hazard generator use these metres.
        static readonly (float trigger, bool overtake)[] StormEncounters =
        {
            (118, false), (335, true), (635, false), (750, false),
            (953, false),
            (1218, true), (1350, false), (1480, true), (1648, false)
        };
        const float MeetingOffset = 53f;
        const float MaxLaneSpeed = 7.5f;
        const float MaxTurnRate = 82f;

        readonly System.Random jitter = new System.Random();
        CircuitTrack track;
        RedlineBootstrap game;
        RallyHazards hazards;
        Transform car;
        SpriteRenderer[] parts;
        SpriteRenderer brakeLight;
        AudioSource horn;
        AudioClip sustain;
        Material paint, lamps;
        Texture2D lensTexture;
        Sprite lens;

        int nextEncounter, side, direction;
        float along, speed, cruise, lane, gain, age, heading, laneOffset;
        float meet, start, end, trigger, holdStart, holdEnd, outsideTime;
        float fade = -1, panic;
        bool retired, warningPaused, counted, plannedOvertake;
        Vector2 previousPose, currentPose, pathForward;
        float previousHeading;
        internal bool Active => direction != 0;
        internal float Speed => speed;
        internal float Lateral => laneOffset;
        internal float Heading => heading;
        internal Vector2 Position => currentPose;
        internal float BrakeDemand { get; private set; }
        internal float SlipDegrees { get; private set; }
        bool Hard => track.Nightmare;
        public float Gap { get; private set; }
        public int OncomingCount { get; private set; }
        public int OvertakingCount { get; private set; }
        public int PassedCount => OncomingCount + OvertakingCount;
        public bool HornLoaded => horn && horn.clip;
        public bool Overtaking => direction > 0;
        public bool WarningActive => direction != 0 && !retired && Gap >= 0 && Gap <= 110;
        public string PassingSide => side > 0 ? "right" : "left";

        public static bool IsTrafficZone(float distance)
        {
            foreach (var encounter in StormEncounters)
                if (distance >= encounter.trigger - 14 && distance <= encounter.trigger + 110) return true;
            return false;
        }

        public void Initialize(CircuitTrack road)
        {
            track = road;
            game = road.GetComponentInParent<RedlineBootstrap>();
            hazards = game.Rally.Hazards;
            var visual = ChargerVisual.Create(transform);
            car = visual.transform;
            car.name = "Traffic";
            Shader shader = Resources.Load<Shader>("RedlineUnlit");
            paint = new Material(shader);
            paint.SetFloat("_NightEmission", .85f);
            paint.SetColor("_Color", road.IsGriefer ? new Color(1, .45f, .35f) :
                road.IsLevelThree ? new Color(.45f, .87f, 1) : new Color(.79f, .80f, .85f));
            visual.Body.sharedMaterial = paint;
            lamps = new Material(shader);
            lamps.SetFloat("_NightEmission", 1);
            lamps.SetColor("_Color", road.IsGriefer ? new Color(1, .035f, .022f) :
                road.IsLevelThree ? new Color(.55f, .98f, 1) : new Color(1, .92f, .72f));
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
            lensTexture.Apply(false, true);
            lens = Sprite.Create(lensTexture, new Rect(0, 0, size, size), Vector2.one * .5f, size, 0, SpriteMeshType.FullRect);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var light = new GameObject("Traffic lens").AddComponent<SpriteRenderer>();
                light.transform.SetParent(car, false);
                light.transform.localPosition = new Vector3(sign * .71f, 2.15f, -.12f);
                light.transform.localScale = new Vector3(.85f, 1.05f, 1);
                light.sprite = lens;
                light.sharedMaterial = lamps;
                light.sortingOrder = 13;
            }
            parts = car.GetComponentsInChildren<SpriteRenderer>(true);
            // The traffic Charger has no fitted player brake lenses. Share
            // the same small lens and material as its headlights instead.
            if (road.IsGriefer)
            {
                brakeLight = new GameObject("Traffic brake strip").AddComponent<SpriteRenderer>();
                brakeLight.transform.SetParent(car, false);
                brakeLight.transform.localPosition = new Vector3(0, -2.24f, -.12f);
                brakeLight.transform.localScale = new Vector3(2.25f, .75f, 1);
                brakeLight.sprite = lens;
                brakeLight.sharedMaterial = lamps;
                brakeLight.sortingOrder = 13;
                brakeLight.enabled = false;
            }
            horn = car.gameObject.AddComponent<AudioSource>();
            horn.playOnAwake = false;
            horn.loop = true;
            horn.priority = 96;
            var source = Resources.Load<AudioClip>("EntityAudio/GrieferHorn");
            sustain = MakeSustain(source);
            horn.clip = sustain ? sustain : source;
            ResetTraffic();
        }

        // This recording includes silence and the release tail. Seam the held
        // note only, using a phase-matched length and a 115 ms overlap.
        static AudioClip MakeSustain(AudioClip source)
        {
            if (!source || source.length < .75f) return null;
            int rate = source.frequency, channels = source.channels;
            int frames = Mathf.RoundToInt(.34226757f * rate);
            int overlap = Mathf.RoundToInt(.115f * rate);
            var data = new float[(frames + overlap) * channels];
            if (!source.GetData(data, Mathf.RoundToInt(.23f * rate))) return null;
            var loop = new float[frames * channels];
            System.Array.Copy(data, loop, loop.Length);
            for (int i = 0; i < overlap * channels; i++)
                loop[i] = Mathf.SmoothStep(data[i + loop.Length], loop[i], (float)i / (overlap * channels));
            var clip = AudioClip.Create("Traffic horn sustain", frames, channels, rate, false);
            clip.SetData(loop, 0);
            return clip;
        }

        public void ResetTraffic()
        {
            StopTraffic();
            nextEncounter = OncomingCount = OvertakingCount = 0;
            Schedule();
        }

        public void StopTraffic()
        {
            direction = 0;
            panic = BrakeDemand = SlipDegrees = 0;
            if (brakeLight) brakeLight.enabled = false;
            Gap = float.PositiveInfinity;
            if (horn) horn.Stop();
            if (car) car.gameObject.SetActive(false);
            warningPaused = false;
        }

        float Range(float min, float max) => Mathf.Lerp(min, max, (float)jitter.NextDouble());

        void Schedule()
        {
            trigger = float.PositiveInfinity;
            if (track.IsGriefer)
            {
                if (nextEncounter >= StormEncounters.Length) return;
                (trigger, plannedOvertake) = StormEncounters[nextEncounter];
                meet = trigger + MeetingOffset;
                start = trigger + 8; end = trigger + 98;
                return;
            }

            // Meet between obstacles, never in a narrow slot. Prefer stretches
            // where both obstacles already leave the same side free.
            plannedOvertake = nextEncounter % 3 == 1;
            float spacing = track.IsLevelThree ? (Hard ? 253 : 350) : (Hard ? 246 : 355);
            float aim = (track.IsLevelThree ? 250 : 215) + spacing * nextEncounter;
            if (track.IsLevelThree)
            {
                // Two cars cannot safely overtake between 30 m slalom gates.
                // Leave overtaking for the clear straight after the last one.
                plannedOvertake = false;
                if (aim > track.Length - 145 && aim - spacing <= track.Length - 145)
                {
                    plannedOvertake = true;
                    start = hazards.HazardDistances[hazards.HazardCount - 1] + 6;
                    end = track.Length - 62;
                    trigger = start;
                    meet = start + 39;
                    return;
                }
            }
            if (aim > track.Length - 145) return;
            float best = float.PositiveInfinity;
            for (int i = 1; i < hazards.HazardCount; i++)
            {
                float a = hazards.HazardDistances[i-1] + 1.8f + hazards.HazardSizes[i-1].y * .5f;
                float b = hazards.HazardDistances[i] - 1.8f - hazards.HazardSizes[i].y * .5f;
                float center = (a + b) * .5f;
                if (b - a < 20 || center > track.Length - 120 || Mathf.Abs(center - aim) > spacing * .41f) continue;
                if (plannedOvertake && b - a < 68) continue;
                if (track.IsLevelThree && (hazards.HazardKinds[i-1] == 5 || hazards.HazardKinds[i] == 5
                    || hazards.HazardLateral(i-1) * hazards.HazardLateral(i) <= 0)) continue;
                float cost = Mathf.Abs(center - aim) - .7f * Mathf.Min(b - a, 60);
                if (cost >= best) continue;
                best = cost;
                meet = center;
                start = a; end = b;
                trigger = meet - 65;
            }
            // A shuffled layout can remove a window. Skip that encounter only.
            if (float.IsPositiveInfinity(trigger)) { nextEncounter++; Schedule(); }
        }

        void Spawn(float playerDistance, float pace)
        {
            float safe = track.IsGriefer ? 0 : hazards.SafeLateralOffsetAt(meet);
            nextEncounter++;
            // Pick a plausible cruise speed and work backwards from the clear
            // section to set the starting gap. Never race a much faster car.
            bool pass = plannedOvertake && pace <= 34;
            if (track.IsLevelThree && plannedOvertake)
            {
                if (!pass) { Schedule(); return; }
                safe = Clearance(hazards.HazardCount - 1);
            }
            direction = pass ? 1 : -1;
            side = Mathf.Abs(safe) < .5f ? (jitter.Next(2) == 0 ? 1 : -1) : safe > 0 ? -1 : 1;
            lane = track.IsLevelThree && !plannedOvertake ? -side * Range(.45f, .82f) : side * Range(2.2f, 2.65f);
            float expectedPace = Mathf.Max(pace, track.IsGriefer ? 14 : 20);
            cruise = pass ? Mathf.Clamp(expectedPace + Range(12, 14), 25, 44) : Range(16, 21);
            holdStart = holdEnd = meet;
            if (track.IsGriefer)
            {
                // Choose a line once, before the warning. A panicked driver
                // encroaches on the centre but never changes the announced side.
                float progress = meet / track.Length;
                float shelter = StormProfile.Shelter(progress);
                panic = StormProfile.Intensity(progress) * (1 - shelter)
                    * Mathf.InverseLerp(.20f, .31f, progress);
                lane -= side * panic * (pass ? .5f : 1.1f);
                if (!pass) cruise += 3 * panic - 3 * shelter;
                // A relative-speed pass takes longer than a head-on crossing.
                // Don't immediately steer back across a player accelerating away.
                holdStart = meet - 12;
                holdEnd = meet + (pass ? 26 : 12);
            }
            if (Hard) cruise += 1.5f;
            speed = cruise;
            float arrival = (meet - playerDistance) / expectedPace;
            along = meet - direction * speed * Mathf.Clamp(arrival, 1, 3.8f);
            if (pass) along = Mathf.Min(along, playerDistance - 17);
            laneOffset = LaneAt(along);
            previousPose = currentPose = RoutePoint(along, laneOffset);
            pathForward = DirectionAt(along);
            previousHeading = heading = Mathf.Atan2(pathForward.y, pathForward.x) * Mathf.Rad2Deg - 90;
            car.SetPositionAndRotation(currentPose, Quaternion.Euler(0, 0, heading));
            outsideTime = age = gain = 0;
            retired = counted = false;
            SetFade(0);
            car.gameObject.SetActive(true);
            if (!Overtaking && HornLoaded)
            {
                horn.volume = 0;
                horn.pitch = Range(.95f, 1.04f);
                horn.Play();
            }
        }

        float PassingLane(float distance)
        {
            float release = track.IsGriefer && Overtaking ? trigger + 110 : end;
            float t = distance < meet ? Mathf.InverseLerp(start, holdStart, distance)
                : Mathf.InverseLerp(release, holdEnd, distance);
            return Mathf.SmoothStep(0, 1, t);
        }

        // The opt-in driving check reads the warning and chooses the free
        // shoulder only inside this gap. Preserve its gate and obstacle line.
        public float GuideOffset(float aim, float safe)
        {
            if (!Active) return safe;
            // The chosen side already continues through the next slot on
            // the pass. Preserve the entry line until the previous gate clears.
            if (track.IsLevelThree) return safe;
            return Mathf.Lerp(safe, -side * 4.1f, PassingLane(aim));
        }

        // Plan through the actual clearance of each obstacle. A fixed +/-4.85 m
        // offset forced cars into abrupt side-to-side swings in the pass.
        float Clearance(int index)
        {
            float x = hazards.HazardLateral(index);
            if (hazards.HazardKinds[index] == 5) return x * .86f;
            float clearance = hazards.HazardSizes[index].x * .5f + 1.4f - Mathf.Abs(x);
            return -Mathf.Sign(x) * Mathf.Clamp(clearance, 2.15f, track.roadHalfWidth - 1.25f);
        }

        // The passing lane is a waypoint, not a moving target. Ease over the
        // full run between openings, reaching zero lateral speed at each one.
        float LaneAt(float station)
        {
            // The final overtaker appears beyond the last gate, already
            // lined up on the open side of the last obstruction.
            int last = hazards.HazardCount - 1;
            if (Overtaking && track.IsLevelThree && station <= hazards.HazardDistances[last])
                return Clearance(last);
            int lo = 0, hi = hazards.HazardCount;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (hazards.HazardDistances[mid] < station) lo = mid + 1;
                else hi = mid;
            }
            float a = lo == 0 ? -20 : hazards.HazardDistances[lo - 1];
            float b = lo == hazards.HazardCount ? track.Length + 20 : hazards.HazardDistances[lo];
            float left = lo == 0 ? 0 : Clearance(lo - 1);
            float right = lo == hazards.HazardCount ? 0 : Clearance(lo);
            if (a < meet && meet < b)
            {
                if (station < meet) { b = holdStart; right = lane; }
                else { a = holdEnd; left = lane; }
            }
            float offset = Mathf.SmoothStep(left, right, Mathf.InverseLerp(a, b, station));
            if (panic > 0)
            {
                // Swing wide, then cut inward under braking. This arc lives
                // entirely inside the protected gap and ends before contact.
                float approach = direction * (meet - station);
                float sweep = Overtaking ? 1.25f * Pulse(approach, 5, 31, 59)
                    : 2.1f * Pulse(approach, 5, 27, 52);
                offset += side * panic * sweep;
            }
            return offset;
        }

        static float Pulse(float x, float from, float peak, float to) =>
            Mathf.SmoothStep(0, 1, x < peak ? Mathf.InverseLerp(from, peak, x) : Mathf.InverseLerp(to, peak, x));

        // Average the road normal across several polyline segments so the
        // car cannot jump sideways or snap its heading at a segment join.
        Vector2 RoutePoint(float station, float offset)
        {
            var road = track.GetAtDistance(station);
            Vector2 axis = (track.GetAtDistance(station + 2.5f).point
                - track.GetAtDistance(station - 2.5f).point).normalized;
            if (axis.sqrMagnitude < .5f) axis = road.tangent;
            float extra = station - Mathf.Clamp(station, 0, track.Length);
            return road.point + new Vector2(axis.y, -axis.x) * offset + axis * extra;
        }

        Vector2 Path(float station) => RoutePoint(station, LaneAt(station));

        Vector2 DirectionAt(float station) => direction * (Path(station + 3) - Path(station - 3)).normalized;

        void Advance(float dt)
        {
            previousPose = currentPose;
            previousHeading = heading;
            // Advance in metres of the traffic car's own path, so outside
            // bends and lane changes don't give it a burst of extra speed.
            float metresPerStation = Vector2.Distance(Path(along + .5f), Path(along - .5f));
            along += direction * speed * dt / Mathf.Clamp(metresPerStation, .65f, 1.5f);
            laneOffset = Mathf.MoveTowards(laneOffset, LaneAt(along), dt * MaxLaneSpeed);
            currentPose = RoutePoint(along, laneOffset);
            pathForward = DirectionAt(along);
            // Yaw briefly into the cut, then recover grip. The same heading
            // drives both the rendered car and its swept collision footprint.
            SlipDegrees = panic > 0 ? side * direction * panic * 9 * Pulse(direction * (meet - along), 4, 16, 31) : 0;
            float target = Mathf.Atan2(pathForward.y, pathForward.x) * Mathf.Rad2Deg - 90 + SlipDegrees;
            heading = Mathf.MoveTowardsAngle(heading, target, MaxTurnRate * dt);
        }

        void LateUpdate()
        {
            if (!Active) return;
            float t = game.Paused ? 1 : Mathf.Clamp01((float)((Time.timeAsDouble - Time.fixedTimeAsDouble) / Time.fixedDeltaTime));
            car.SetPositionAndRotation(Vector2.Lerp(previousPose, currentPose, t),
                Quaternion.Euler(0, 0, Mathf.LerpAngle(previousHeading, heading, t)));
            if (brakeLight)
            {
                float power = BrakeDemand * fade;
                bool visible = power > .01f;
                if (brakeLight.enabled != visible) brakeLight.enabled = visible;
                if (visible) brakeLight.color = new Color(1, 1, 1, power);
            }
        }

        public bool Step(float playerDistance, Vector2 playerPosition, Vector2 playerVelocity,
            CircuitTrack.Surface playerRoad, float dt)
        {
            float pace = Mathf.Max(0, Vector2.Dot(playerVelocity, playerRoad.tangent));
            if (!Active)
            {
                while (playerDistance > trigger + 16)
                {
                    nextEncounter++;
                    Schedule();
                }
                if (playerDistance < trigger) return false;
                Spawn(playerDistance, pace);
                if (!Active) return false;
            }

            float remaining = meet - playerDistance;
            float distance = direction * (meet - along);
            // Small corrections to arrive in the clearing. Commit to the
            // pass before reaching the driver, even if they suddenly brake.
            float target = cruise;
            if (remaining > 7 && distance > 4)
            {
                float timing = distance * pace / remaining;
                target = Mathf.Clamp(timing, cruise - 4, cruise + 3);
            }
            float bend = Vector2.Angle(pathForward, DirectionAt(along + 17 * direction));
            target -= Mathf.InverseLerp(17, 57, bend) * (Overtaking ? 6 : 4);
            if (panic > 0)
            {
                // Oncoming cars brake into the skid. Overtakers wait until
                // they are safely clear, never brake-checking during the pass.
                BrakeDemand = panic * (Overtaking ? Pulse(along - playerDistance, 9, 15, 26)
                    : Pulse(distance, 6, 24, 33));
                if (BrakeDemand > 0) target = Mathf.Min(target, cruise - 8 * BrakeDemand);
            }
            if (Overtaking && !counted && along < playerDistance)
            {
                // Yield if the projected catch would be in a narrow opening.
                // Hard braking by the driver also cancels a close tail chase.
                float gap = playerDistance - along;
                float closure = Mathf.Max(.1f, speed - pace);
                float contact = playerDistance + pace * Mathf.Max(0, gap - 5) / closure;
                float offset = Vector2.Dot(playerPosition - playerRoad.point, new Vector2(playerRoad.tangent.y, -playerRoad.tangent.x));
                bool clear = Mathf.Abs(offset - LaneAt(playerDistance)) > 2.65f;
                if (!clear && (contact < start || game.Car.Brake > .5f || pace < 7 || playerDistance > end - 12))
                {
                    float closingLimit = Mathf.Sqrt(2 * 6 * Mathf.Max(0, gap - 8));
                    target = Mathf.Min(target, pace + closingLimit);
                    if (game.Car.Brake > .5f || gap < 8) target = 0;
                }
            }
            speed = Mathf.MoveTowards(speed, target, (speed < target ? 4 : 6.5f) * dt);
            Advance(dt);
            Gap = (playerDistance - along) * direction;
            age += dt;
            if (!retired) SetFade(Mathf.SmoothStep(0, 1, age * (Overtaking ? 1.7f : 3)));

            Vector2 forward = Quaternion.Euler(0, 0, heading) * Vector3.up;
            if (!counted && HitPlayer(previousPose, currentPose, forward, playerPosition, playerVelocity, dt))
                return true;
            if (!counted && Gap < -6)
            {
                counted = true;
                if (Overtaking) OvertakingCount++; else OncomingCount++;
            }
            // A car behind a faster player cannot hold up every later wave.
            if (!counted && Overtaking && (playerDistance > end - 6 || age > 8)) retired = true;
            if (counted)
            {
                if (Gap < -35 && !InView(currentPose)) outsideTime += dt;
                else outsideTime = 0;
                if (outsideTime > .15f || Gap < -100 || (Overtaking && (track.IsLevelThree || along > end + 33))) retired = true;
            }
            if (retired)
            {
                SetFade(Mathf.MoveTowards(fade, 0, dt * (Overtaking ? 1.4f : 3)));
                if (fade <= 0)
                {
                    StopTraffic();
                    Schedule();
                }
            }
            return false;
        }

        void SetFade(float value)
        {
            if (fade == value) return;
            fade = value;
            foreach (var part in parts) part.color = new Color(1, 1, 1, value);
        }

        public void DriveAway(float playerDistance, float dt)
        {
            if (!Active) return;
            Advance(dt);
            if (!InView(currentPose)) StopTraffic();
        }

        bool InView(Vector2 position)
        {
            var view = game.View;
            if (!view) return true;
            Vector3 point = view.WorldToViewportPoint(position);
            float margin = 9f / (2f * view.orthographicSize);
            return point.x >= -margin / view.aspect && point.x <= 1 + margin / view.aspect
                && point.y >= -margin && point.y <= 1 + margin;
        }

        static bool HitPlayer(Vector2 previous, Vector2 current, Vector2 forward,
            Vector2 playerPosition, Vector2 playerVelocity, float dt)
        {
            // Sweep both footprints to catch impacts even at high closing speeds.
            var sideAxis = new Vector2(forward.y, -forward.x);
            Vector2 start = playerPosition - playerVelocity * dt - previous;
            Vector2 end = playerPosition - current;
            start = new Vector2(Vector2.Dot(start, sideAxis) / 2.05f, Vector2.Dot(start, forward) / 4.55f);
            end = new Vector2(Vector2.Dot(end, sideAxis) / 2.05f, Vector2.Dot(end, forward) / 4.55f);
            Vector2 delta = end - start;
            float closest = Mathf.Clamp01(-Vector2.Dot(start, delta) / Mathf.Max(.0001f, delta.sqrMagnitude));
            return (start + delta * closest).sqrMagnitude <= 1;
        }

        void Update()
        {
            if (direction == 0 || !game) return;
            if (!game.Started) { StopTraffic(); return; }
            if (Overtaking || !HornLoaded) return;
            if (warningPaused != game.Paused)
            {
                warningPaused = game.Paused;
                if (warningPaused) horn.Pause(); else horn.UnPause();
            }
            if (warningPaused) return;
            Vector2 delta = car.position - game.Car.transform.position;
            float proximity = Mathf.SmoothStep(1, 0, Mathf.InverseLerp(4, 110, delta.magnitude));
            gain = Mathf.MoveTowards(gain, proximity, Time.deltaTime * 3);
            horn.volume = game.Muted ? 0 : game.Master * .57f * gain * fade;
            float pan = Vector2.Dot(delta, game.View.transform.right);
            horn.panStereo = Mathf.Clamp(pan / (16 + delta.magnitude), -.55f, .55f);
        }

        void OnDestroy()
        {
            if (sustain) Destroy(sustain);
            if (paint) Destroy(paint);
            if (lamps) Destroy(lamps);
            if (lens) Destroy(lens);
            if (lensTexture) Destroy(lensTexture);
        }
    }
}
