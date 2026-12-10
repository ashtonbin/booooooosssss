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
        public bool IsRally => Track && Track.IsRally;
        public float HairpinReveal => Started && !Overview && Track && Rally && Rally.State == RallyStage.StageState.Racing
            ? Track.GrieferRevealWeight(Rally.ProgressDistance) : 0;
        public bool Started { get; private set; }
        public bool Paused { get; private set; }
        public bool Overview { get; private set; }
        public int Laps { get; private set; }
        public float LapTime { get; private set; }
        public float BestLap { get; private set; }
        public float LastLap { get; private set; }
        public bool Muted;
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
            var carObject = new GameObject("Charger SRT Hellcat Redeye - Black / Pink widebody");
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
            Atmosphere = gameObject.AddComponent<NightAtmosphere>();
            Atmosphere.Initialize(this); Atmosphere.SetEnabled(true);
            Rally = gameObject.AddComponent<RallyStage>(); Rally.Initialize(this);
            gameObject.AddComponent<RoadEntity>().Initialize(this);
            BestLap = PlayerPrefs.GetFloat("Redline.BestLap", 0);
            Master = PlayerPrefs.GetFloat("Redline.Master", .8f);
            Rumble = PlayerPrefs.GetFloat("Redline.Rumble", 1);
            Whine = PlayerPrefs.GetFloat("Redline.Whine", .22f);
            EngineVolume = PlayerPrefs.GetFloat("Redline.EngineVolume", .3f);
            DashboardVisible = PlayerPrefs.GetInt("Redline.Dashboard", 0) == 1;
            lastProgress = Track.GetNearest(Car.transform.position).progress;
        }

        public void StartEngine()
        {
            Car.ResetToStart();
            View.transform.position = Car.RenderPosition + new Vector3(0,0,-10);
            View.orthographicSize = 26; cameraVelocity = Vector3.zero;
            Started = true; Paused = false; Car.Paused = false; Car.Running = true;
            Overview = false;
            Rally.ResetStage();
            startedFrame = Time.frameCount;
            Car.Engine.SetPaused(false);
            ShowNotice("CIRCUIT OPEN", 2);
        }

        public void StartRally(bool griefer = false) { SelectTrack(true, griefer); StartEngine(); }
        public void StartCircuit() { SelectTrack(false); StartEngine(); }

        void SelectTrack(bool rally, bool griefer = false)
        {
            if (Track.IsRally != rally || Track.IsGriefer != griefer)
            {
                var old = Track;
                old.gameObject.SetActive(false);
                string trackName = griefer ? "Griefer road" : rally ? "Night rally road" : "Blacktop circuit";
                Track = new GameObject(trackName).AddComponent<CircuitTrack>();
                Track.transform.SetParent(transform,false);
                if (rally) Track.BuildRally(griefer); else Track.Build();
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
            SaveMix(); Started = false; Paused = false; Overview = false;
            Car.Running = false; Car.Paused = false; Car.Engine.SetPaused(true);
            Car.ExternalInput = false; Car.TestInput = Vector3.zero;
            Menu.ShowHome();
        }

        public void TogglePause()
        {
            if (!Started) return;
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
            PlayerPrefs.Save();
        }

        void Update()
        {
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            if (k != null)
            {
                if (Started && k.escapeKey.wasPressedThisFrame) TogglePause();
                if (Started && k.rKey.wasPressedThisFrame) Recover();
                if (Started && k.tabKey.wasPressedThisFrame) Overview = !Overview;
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
                if (BestLap == 0 || LastLap < BestLap)
                {
                    BestLap = LastLap; PlayerPrefs.SetFloat("Redline.BestLap", BestLap); PlayerPrefs.Save();
                    ShowNotice("PERSONAL BEST", 3);
                }
                else ShowNotice("LAP COMPLETE", 2);
            }
        }

        void LateUpdate()
        {
            if (!Car || !View) return;
            float reveal = HairpinReveal;
            float targetSize = Overview ? Mathf.Max(Track.Bounds.size.y * .56f, Track.Bounds.size.x / View.aspect * .56f) : Mathf.Lerp(26, 38, Car.SpeedMph / 203f);
            targetSize += 5 * reveal;
            View.orthographicSize = Mathf.Lerp(View.orthographicSize, targetSize, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 5));
            Vector3 target = Overview ? Track.Bounds.center : Car.RenderPosition + (Vector3)(Car.Velocity * .5f);
            if (reveal > 0 && Atmosphere)
            {
                // Keep the car and the real road-following pursuer in the same shot.
                Vector2 towardGriefer = Atmosphere.FogWorldPosition - (Vector2)target;
                target += (Vector3)Vector2.ClampMagnitude(towardGriefer * reveal * .32f, 11);
            }
            target.z = -10;
            View.transform.position = Vector3.SmoothDamp(View.transform.position, target, ref cameraVelocity, Overview ? .24f : .16f, Mathf.Infinity, Time.unscaledDeltaTime);
        }
    }
}
