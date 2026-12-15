using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering.Universal;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Redline
{
    public sealed class RedlineBootstrap : MonoBehaviour
    {
        public CircuitTrack Track { get; private set; }
        public RedeyeCar Car { get; private set; }
        public Camera View { get; private set; }
        public MainMenu Menu { get; private set; }
        public RallyStage Rally { get; private set; }
        public NightAtmosphere Atmosphere { get; private set; }
        public StageIntro Intro { get; } = new StageIntro();
        public bool IsRally => Track && Track.IsRally;
        public float HairpinReveal => Started && !Overview && Track && Track.IsGriefer && Rally
            && Rally.ChaseEnabled && Rally.State == RallyStage.StageState.Racing
            ? Track.GrieferRevealWeight(Rally.ProgressDistance) : 0;
        public bool Started { get; private set; }
        public bool Paused { get; private set; }
        public bool Overview { get; private set; }
        public int Laps { get; private set; }
        public float LapTime { get; private set; }
        public float BestLap { get; private set; }
        public float LastLap { get; private set; }
        public bool Muted;
        public float CrashVolume { get; set; } = 1f;
        public bool DashboardVisible { get; private set; }
        // The engine component owns the live mix. These properties keep menu/code
        // callers on the same values as its Inspector sliders.
        public float Master
        {
            get => Car && Car.Engine ? Car.Engine.MasterVolume : .8f;
            set { if (Car && Car.Engine) Car.Engine.MasterVolume = Mathf.Clamp01(value); }
        }
        public float Rumble
        {
            get => Car && Car.Engine ? Car.Engine.RumbleVolume : 1f;
            set { if (Car && Car.Engine) Car.Engine.RumbleVolume = Mathf.Clamp01(value); }
        }
        public float EngineVolume
        {
            get => Car && Car.Engine ? Car.Engine.EngineVolume : .3f;
            set { if (Car && Car.Engine) Car.Engine.EngineVolume = Mathf.Clamp01(value); }
        }
        public float Whine
        {
            get => Car && Car.Engine ? Car.Engine.WhineVolume : .22f;
            set { if (Car && Car.Engine) Car.Engine.WhineVolume = Mathf.Clamp01(value); }
        }
        public float NoticeUntil;
        public string Notice = "";
        float lastProgress, lapTravel;
        Vector3 cameraVelocity;
        Vector3 roadCameraCenter;
        float roadCameraAngle, roadCameraTurn;
        int startedFrame = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Launch()
        {
            if (!FindFirstObjectByType<RedlineBootstrap>())
                new GameObject("REDEYE - Track prototype").AddComponent<RedlineBootstrap>();
        }

        void Awake()
        {
            Application.targetFrameRate = 120;
            QualitySettings.vSyncCount = 1;
            QualitySettings.globalTextureMipmapLimit = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            QualitySettings.antiAliasing = 4;
            Time.fixedDeltaTime = 1f / 100;
            Track = new GameObject("Blacktop circuit").AddComponent<CircuitTrack>();
            Track.transform.SetParent(transform, false); Track.BuildRally();
            var carObject = new GameObject("Player vehicle");
            carObject.transform.SetParent(transform, false);
            Car = carObject.AddComponent<RedeyeCar>(); Car.Build(Track);
            Car.Engine.SetPaused(true);
            View = Camera.main;
            if (!View)
            {
                View = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
                View.tag = "MainCamera";
            }
            if (!View.GetComponent<AudioListener>()) View.gameObject.AddComponent<AudioListener>();
            View.orthographic = true; View.orthographicSize = 26;
            View.transform.rotation = Quaternion.identity;
            View.transform.position = Car.transform.position + new Vector3(0, 7, -10);
            View.clearFlags = CameraClearFlags.SolidColor; View.backgroundColor = new Color(.19f, .24f, .16f);
            View.nearClipPlane = .1f; View.farClipPlane = 200;
            View.allowMSAA = true;
            var cameraData = View.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cameraData.antialiasingQuality = AntialiasingQuality.High;
            gameObject.AddComponent<RedlineHud>().Game = this;
            Menu = gameObject.AddComponent<MainMenu>();
            Menu.Game = this;
            Menu.RestoreVehicle();
            Atmosphere = gameObject.AddComponent<NightAtmosphere>();
            Atmosphere.Initialize(this); Atmosphere.SetEnabled(true);
            Rally = gameObject.AddComponent<RallyStage>(); Rally.Initialize(this);
            gameObject.AddComponent<RoadEntity>().Initialize(this);
            BestLap = PlayerPrefs.GetFloat("Redline.BestLap", 0);
            Master = PlayerPrefs.GetFloat("Redline.Master", .8f);
            Rumble = PlayerPrefs.GetFloat("Redline.Rumble", 1);
            Whine = PlayerPrefs.GetFloat("Redline.Whine", .22f);
            EngineVolume = PlayerPrefs.GetFloat("Redline.EngineVolume", .3f);
            CrashVolume = Mathf.Clamp01(PlayerPrefs.GetFloat("Redline.CrashVolume", 1f));
            DashboardVisible = PlayerPrefs.GetInt("Redline.Dashboard", 0) == 1;
            lastProgress = Track.GetNearest(Car.transform.position).progress;
        }

        public void StartEngine()
        {
            bool retry = Started;
            Intro.Cancel();
            Car.ResetToStart();
            View.transform.SetPositionAndRotation(Car.RenderPosition + new Vector3(0,0,-10), Quaternion.identity);
            View.orthographicSize = 26; cameraVelocity = Vector3.zero;
            Started = true; Paused = false; Car.Paused = false; Car.Running = true;
            Overview = false;
            Rally.ResetStage();
            if (Track.ForwardGriefer) ResetRoadCamera(Rally.RouteDistance);
            startedFrame = Time.frameCount;
            Car.Engine.SetPaused(false);
            Intro.Begin(this, retry);
            ShowNotice("CIRCUIT OPEN", 2);
        }

        public void StartRally(bool griefer = false) => StartLevel(griefer ? Course.Level2 : Course.Level1);
        public void StartCircuit() => StartLevel(Course.Circuit);

        public void StartLevel(Course layout)
        {
            if (layout == Course.Level4 && !Menu.CanPlayVoid) return;
            SelectTrack(layout);
            StartEngine();
        }

        void SelectTrack(Course layout)
        {
            bool rally = layout != Course.Circuit;
            bool freshLayout = !Started && rally && (Menu.RandomLayout || (Rally.Hazards && Rally.Hazards.LayoutSeed != 0));
            bool shadowChanged = !Started && Track.IsLevelThree && layout == Course.Level3 &&
                (Track.transform.Find("Overhead passage") != null) != MainMenu.ShadowEnabled;
            bool original = layout == Course.Level2 && Menu.Admin && Menu.OriginalLevelTwo;
            if (Track.Layout != layout || freshLayout || shadowChanged || Track.OriginalLevelTwo != original ||
                (rally && Track.Nightmare != Menu.Nightmare))
            {
                var old = Track;
                old.gameObject.SetActive(false);
                string trackName = layout == Course.Level4 ? "The Void" : layout == Course.Level3 ? "Teal pass" : layout == Course.Level2 ?
                    "Griefer road" : rally ? "Night rally road" : "Blacktop circuit";
                Track = new GameObject(trackName).AddComponent<CircuitTrack>();
                Track.transform.SetParent(transform,false);
                Track.Nightmare = rally && Menu.Nightmare;
                Track.OriginalLevelTwo = original;
                if (rally) Track.BuildRally(layout); else Track.Build();
                Car.Track = Track; Car.ResetToStart();
                Destroy(old.gameObject);
                Rally.ConfigureRoute();
            }
            Atmosphere.SetEnabled(rally);
            GetComponent<RoadEntity>().RefreshArtwork();
            View.transform.position = Car.RenderPosition + new Vector3(0,7,-10);
            View.orthographicSize = 26; cameraVelocity = Vector3.zero;
            lastProgress = Track.GetNearest(Car.transform.position).progress;
        }

        public void ReturnToMenu()
        {
            Intro.Cancel();
            View.transform.rotation = Quaternion.identity;
            SaveMix(); Started = false; Paused = false; Overview = false;
            Car.Running = false; Car.Paused = false; Car.Engine.SetPaused(true);
            if (Rally.Void) Rally.Void.Leave();
            if (Rally.Traffic) Rally.Traffic.StopTraffic();
            Car.ExternalInput = false; Car.TestInput = Vector3.zero;
            Menu.ShowHome();
        }

        public void TogglePause()
        {
            if (Paused && Menu.ShowingInfo) { Menu.CloseInfo(); return; }
            if (!Started || Intro.Active || (Track.IsVoid && Rally.State == RallyStage.StageState.Tunnel)) return;
            if (IsRally && (Rally.State == RallyStage.StageState.Finished || Rally.State == RallyStage.StageState.Caught || Rally.State==RallyStage.StageState.Crashed)) return;
            Paused = !Paused; Car.Paused = Paused;
            Car.Engine.SetPaused(Paused);
            if (!Paused) SaveMix();
        }

        public void Recover()
        {
            if (IsRally) { Rally.RecoverCar(); return; }
            Car.ResetToStart(); LapTime = 0; lapTravel = 0;
            lastProgress = Track.GetNearest(Car.transform.position).progress;
            View.transform.position = Car.transform.position + new Vector3(0, 7, -10);
            cameraVelocity = Vector3.zero;
            ShowNotice("BACK ON THE GRID", 2);
        }

        public void ShowNotice(string message, float seconds) { Notice = message; NoticeUntil = Time.unscaledTime + seconds; }
        public void ToggleDashboard()
        {
            DashboardVisible = !DashboardVisible;
            PlayerPrefs.SetInt("Redline.Dashboard", DashboardVisible ? 1 : 0);
            PlayerPrefs.Save();
        }

        public void SaveMix()
        {
            PlayerPrefs.SetFloat("Redline.Master", Master);
            PlayerPrefs.SetFloat("Redline.Rumble", Rumble);
            PlayerPrefs.SetFloat("Redline.Whine", Whine);
            PlayerPrefs.SetFloat("Redline.EngineVolume", EngineVolume);
            PlayerPrefs.SetFloat("Redline.CrashVolume", CrashVolume);
            PlayerPrefs.Save();
        }

        void OnApplicationQuit()
        {
            if (Paused) SaveMix();
        }

        void Update()
        {
            if (Intro.Active) { Intro.Tick(); return; }
            if (Paused && Menu.HandlePausedInfoInput()) return;
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            if (k != null)
            {
                if (Started && k.escapeKey.wasPressedThisFrame) TogglePause();
                if (Started && k.rKey.wasPressedThisFrame) Recover();
                if (Started && !Track.IsVoid && k.tabKey.wasPressedThisFrame) Overview = !Overview;
                if (k.mKey.wasPressedThisFrame) Muted = !Muted;
            }
            var pad = Gamepad.current;
            if (pad != null && Started && Time.frameCount > startedFrame && pad.startButton.wasPressedThisFrame) TogglePause();
#endif
            Car.Engine.Muted = Muted;
            if (!Started || Paused || IsRally) return;
            if (Car.SpeedMph > 1 || LapTime > 0) LapTime += Time.deltaTime;
            var surface = Track.GetNearest(Car.transform.position);
            float delta = Mathf.Repeat(surface.progress - lastProgress + .5f, 1) - .5f;
            lastProgress = surface.progress;
            // Reject shortcuts: only centreline progress made close to the road counts.
            if (surface.distance < Track.roadHalfWidth + 3 && Mathf.Abs(delta) < .025f)
                lapTravel += delta;
            if (lapTravel > .965f && surface.progress < .035f && LapTime > 20)
            {
                LastLap = LapTime; Laps++; LapTime = 0; lapTravel = 0;
                if (!Menu.Admin && !Car.ExternalInput && (BestLap == 0 || LastLap < BestLap))
                {
                    BestLap = LastLap; PlayerPrefs.SetFloat("Redline.BestLap", BestLap); PlayerPrefs.Save();
                    ShowNotice("PERSONAL BEST", 3);
                }
                else ShowNotice("LAP COMPLETE", 2);
            }
        }

        void OnGUI() { if (Intro.Active) Intro.Draw(); }

        internal void ResetRoadCamera(float station)
        {
            Vector2 axis = Track.GetAtDistance(station).tangent;
            roadCameraAngle = Vector2.SignedAngle(Vector2.up, axis);
            roadCameraTurn = 0;
            cameraVelocity = Vector3.zero;
            roadCameraCenter = Car.RenderPosition + (Vector3)axis * 5.2f + Vector3.back * 10;
            View.transform.SetPositionAndRotation(roadCameraCenter, Quaternion.Euler(0, 0, roadCameraAngle));
        }

        void FollowGrieferRoad(float dt)
        {
            if (Paused || dt <= 0) return;
            // Project the rendered pose onto the same section used for collisions.
            // Steering, oil spins and changes of lane never drive the camera yaw.
            float station = Car.AutoDriving ? Car.GuidedDistance : Rally.RouteDistance;
            var road = Track.GetAtDistance(station);
            Vector2 player = Car.RenderPosition;
            station += Mathf.Clamp(Vector2.Dot(player - road.point, road.tangent), -2, 2);
            float speed = Mathf.Max(0, Vector2.Dot(Car.Velocity, road.tangent));
            float sample = Mathf.Min(Track.Length - 1, station + speed * .24f);
            Vector2 chord = Track.GetAtDistance(sample + 15).point - Track.GetAtDistance(sample - 15).point;
            float heading = Overview ? 0 : Vector2.SignedAngle(Vector2.up, chord);
            roadCameraAngle = Mathf.SmoothDampAngle(roadCameraAngle, heading, ref roadCameraTurn, .21f, 36, dt);
            Quaternion rotation = Quaternion.Euler(0, 0, roadCameraAngle);

            const float followTime = .14f;
            // Give the camera a longer run-in than the brief reflected light.
            // At high speed the pursuer can be more than 40 m behind.
            float reveal = Rally.ChaseEnabled && Rally.State == RallyStage.StageState.Racing
                ? Mathf.SmoothStep(0, 1, Mathf.InverseLerp(505, 572, station)) *
                  Mathf.SmoothStep(0, 1, Mathf.InverseLerp(690, 610, station)) : 0;
            float size = 26 + .235f * speed + reveal * Mathf.Clamp(Rally.FogGap - 21, 5, 12);
            // Compensate for forward travel during smoothing. Keep some lateral
            // movement on screen and ease out for the existing pursuit reveal.
            float lead = Mathf.Lerp(5.2f + .135f * speed, 2.5f, reveal);
            Vector2 center = Vector2.Lerp(player, Track.GetAtDistance(station).point, .44f);
            Vector3 target = (Vector3)center + rotation * Vector3.up * (lead + speed * followTime);
            if (Overview)
            {
                target = Track.Bounds.center;
                size = Mathf.Max(Track.Bounds.size.y, Track.Bounds.size.x / View.aspect) * .56f;
            }
            target.z = -10;
            // Keep the base pose separate from Griefer's per-frame rumble.
            roadCameraCenter = Vector3.SmoothDamp(roadCameraCenter, target, ref cameraVelocity,
                Overview ? .24f : followTime, Mathf.Infinity, dt);
            View.orthographicSize = Mathf.Lerp(View.orthographicSize, size, 1 - Mathf.Exp(-dt * 5));
            View.transform.SetPositionAndRotation(roadCameraCenter, rotation);
        }

        void LateUpdate()
        {
            if (!Car || !View || Intro.Active) return;
            float reveal = HairpinReveal;
            // During fixed-rate capture, follow the same clock as the moving car.
            float cameraDelta = Time.captureDeltaTime > 0 ? Time.deltaTime : Time.unscaledDeltaTime;
            if (Track.ForwardGriefer && Started)
            {
                FollowGrieferRoad(cameraDelta);
                return;
            }
            float targetSize = Overview ? Mathf.Max(Track.Bounds.size.y * .56f, Track.Bounds.size.x / View.aspect * .56f) : Mathf.Lerp(26, 38, Car.SpeedMph / 203f);
            targetSize += 5 * reveal;
            float pursuit = Rally && Rally.Void ? Rally.Void.Chase : 0;
            targetSize += 7 * pursuit;
            View.orthographicSize = Mathf.Lerp(View.orthographicSize, targetSize, 1 - Mathf.Exp(-cameraDelta * 5));
            Vector3 target = Overview ? Track.Bounds.center : Car.RenderPosition + (Vector3)(Car.Velocity * (.5f - .34f * pursuit));
            if (Car.AutoDriving && !Overview && Rally.Hazards)
            {
                // Ease the existing follow camera into a view of the portal
                // rather than looking out past the far end of the roof.
                Vector2 portal = Rally.Hazards.TunnelEntrance;
                Vector2 axis = (Rally.Hazards.TunnelEnd - portal).normalized;
                float depth = Mathf.Max(0, Vector2.Dot((Vector2)target - portal, axis));
                target -= (Vector3)axis * (depth * depth / (14 + depth));
            }
            if (reveal > 0 && Atmosphere)
            {
                // Keep the car and the real road-following pursuer in the same shot.
                Vector2 towardGriefer = Atmosphere.FogWorldPosition - (Vector2)target;
                target += (Vector3)Vector2.ClampMagnitude(towardGriefer * reveal * .32f, 11);
            }
            target.z = -10;
            View.transform.position = Vector3.SmoothDamp(View.transform.position, target, ref cameraVelocity, Overview ? .24f : .16f, Mathf.Infinity, cameraDelta);
        }
    }
}
