using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Redline
{
    /// <summary>Home, settings, level selection and garage.</summary>
    public sealed class MainMenu : MonoBehaviour
    {
        public RedlineBootstrap Game;
        public bool ShowingVehicles { get; private set; }
        public bool ShowingStages { get; private set; }
        public bool ShowingSettings { get; private set; }
        public bool ShowingInfo { get; private set; }
        // This setting lasts through retries and menu visits, and resets on a new launch.
        public bool GrieferEnabled { get; private set; } = false;
        public void ToggleGriefer() => GrieferEnabled = !GrieferEnabled;
        public bool VehicleImageLoaded => vehicle != null;

        readonly string[] choices = { "Start", "Vehicles", "Settings", "Info", "Quit" };
        readonly string[] settings = { "Overhead shadow", "Noclip", "Modifiers", "Original Level 2", "Leave admin", "Back" };
        readonly string[] modifiers = { "Random obstacles", "Silver time limit", "Strict shoulders", "Level 2 lightning", "Back" };
        public RallyProgress Progress { get; internal set; } = new RallyProgress();
        public bool Admin { get; private set; }
        internal bool CanPlayVoid => Admin || Progress.VoidUnlocked;
        public bool Nightmare { get; private set; }
        bool difficultyAvailable;
        double adminOpened;
        internal bool GuardSettings => ShowingSettings && Time.unscaledTimeAsDouble - adminOpened < .45;
        internal bool SetNightmare(bool enabled)
        {
            if (Game.Started || (enabled && !Admin && !Progress.NightmareUnlocked)) return false;
            Nightmare = enabled;
            return true;
        }

        internal int GarageSize => Admin || Progress.Unlocked(VehicleSpec.All[3]) ? VehicleSpec.All.Length : 3;
        public bool RandomLayout { get; internal set; }
        public bool TightClock { get; private set; }
        public bool StrictShoulders { get; private set; }
        public bool LightningEnabled { get; internal set; }
        bool showingModifiers;
        int preview;
        Rect previewUV;
        public bool Noclip { get; private set; }
        internal void ToggleNoclip() { if (Admin) Noclip = !Noclip; }
        public bool OriginalLevelTwo { get; private set; }
        internal void ToggleOriginalLevelTwo() { if (Admin) OriginalLevelTwo = !OriginalLevelTwo; }
        readonly Queue<double> settingsPresses = new Queue<double>(5);
        const string ShadowKey = "Redline.ShadowEnabled";
        public static bool ShadowEnabled => PlayerPrefs.GetInt(ShadowKey, 1) == 1;
        public static bool JoeyEnabled { get; internal set; }

        public static void ToggleJoey()
        {
            JoeyEnabled = !JoeyEnabled;
            PlayerPrefs.SetInt("Redline.JoeyEnabled", JoeyEnabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        readonly string[] stages = { "Level 1", "Level 2", "Level 3", "Modifiers", "Back" };
        readonly string[] extendedStages = { "Level 1", "Level 2", "Level 3", "The Void", "Modifiers", "Back" };
        readonly string[] difficultyStages = { "Level 1", "Level 2", "Level 3", "The Void", "Difficulty", "Modifiers", "Back" };
        bool extended;
        int selected;
        string[] ActiveChoices => showingModifiers ? modifiers : ShowingStages ? (difficultyAvailable ? difficultyStages : extended ? extendedStages : stages) : ShowingSettings ? settings : choices;
        Texture2D white, clear, vehicle, portrait;
        GUIStyle label, button;
        Font font;

        void Awake()
        {
            JoeyEnabled = PlayerPrefs.GetInt("Redline.JoeyEnabled", 1) == 1;
            RandomLayout = PlayerPrefs.GetInt("Redline.RandomLayout", 0) != 0;
            TightClock = PlayerPrefs.GetInt("Redline.TightClock", 0) != 0;
            StrictShoulders = PlayerPrefs.GetInt("Redline.StrictShoulders", 0) != 0;
            LightningEnabled = PlayerPrefs.GetInt("Redline.Lightning", 1) != 0;
        }

        void Prepare()
        {
            if (white) return;
            white = new Texture2D(1, 1) { name = "Menu flat color" };
            white.SetPixel(0, 0, Color.white); white.Apply();
            clear = new Texture2D(1, 1) { name = "Menu transparent button" };
            clear.SetPixel(0, 0, Color.clear); clear.Apply();
            portrait = Resources.Load<Texture2D>("MenuPortrait");
            font = Font.CreateDynamicFontFromOSFont(new[] { "Arial", "Liberation Sans" }, 24);
            label = new GUIStyle(GUI.skin.label) {
                font = font, fontSize = 24, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(), margin = new RectOffset()
            };
            label.normal.textColor = new Color(.9f, .9f, .9f);
            button = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
            button.normal.background = clear;
            button.hover.background = clear;
            button.active.background = clear;
            button.focused.background = clear;
            button.hover.textColor = button.active.textColor = button.focused.textColor = Color.white;
        }

        void Update()
        {
            if (!Game || Game.Started) return;
#if ENABLE_INPUT_SYSTEM
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            bool back = (keys != null && keys.escapeKey.wasPressedThisFrame)
                || (pad != null && pad.buttonEast.wasPressedThisFrame);
            bool accept = (keys != null && keys.enterKey.wasPressedThisFrame)
                || (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame));
            if (ShowingInfo)
            {
                if (back || accept) CloseInfo();
                return;
            }
            if (ShowingVehicles)
            {
                bool left = (keys != null && (keys.leftArrowKey.wasPressedThisFrame || keys.aKey.wasPressedThisFrame))
                    || (pad != null && pad.dpad.left.wasPressedThisFrame);
                bool right = (keys != null && (keys.rightArrowKey.wasPressedThisFrame || keys.dKey.wasPressedThisFrame))
                    || (pad != null && pad.dpad.right.wasPressedThisFrame);
                if (left || right) Preview(preview + (right ? 1 : -1));
                if (back) ShowHome();
                else if (accept && ChooseVehicle(preview)) ShowLevels();
                return;
            }
            if (back && showingModifiers) { CloseModifiers(); return; }
            if (back) { ShowHome(); return; }
            bool up = (keys != null && (keys.upArrowKey.wasPressedThisFrame || keys.wKey.wasPressedThisFrame))
                || (pad != null && pad.dpad.up.wasPressedThisFrame);
            bool down = (keys != null && (keys.downArrowKey.wasPressedThisFrame || keys.sKey.wasPressedThisFrame))
                || (pad != null && pad.dpad.down.wasPressedThisFrame);
            int count = ActiveChoices.Length;
            if (up) selected = (selected + count - 1) % count;
            if (down) selected = (selected + 1) % count;
            if (accept && !GuardSettings) ActivateSelected();
#endif
        }

        internal void ActivateSelected()
        {
            if (showingModifiers)
            {
                switch (selected)
                {
                    case 0: SetOption("RandomLayout", RandomLayout = !RandomLayout); break;
                    case 1: SetOption("TightClock", TightClock = !TightClock); break;
                    case 2: SetOption("StrictShoulders", StrictShoulders = !StrictShoulders); break;
                    case 3: SetOption("Lightning", LightningEnabled = !LightningEnabled); break;
                    default: CloseModifiers(); break;
                }
                return;
            }
            if (ShowingSettings)
            {
                if (selected == 0)
                {
                    PlayerPrefs.SetInt(ShadowKey, ShadowEnabled ? 0 : 1);
                    PlayerPrefs.Save();
                }
                else if (selected == 1) ToggleNoclip();
                else if (selected == 2) { showingModifiers = true; selected = 0; }
                else if (selected == 3) ToggleOriginalLevelTwo();
                else if (selected == 4) EndAdmin();
                else ShowHome();
                return;
            }
            if (ShowingStages)
            {
                int levels = extended ? 4 : 3;
                if (selected < levels) PlayLevel((Course)(selected + 1));
                else if (difficultyAvailable && selected == levels) SetNightmare(!Nightmare);
                else if (selected == ActiveChoices.Length - 2) { showingModifiers = true; selected = 0; }
                else ShowHome();
                return;
            }
            if (selected == 0) ShowLevels();
            else if (selected == 1) OpenVehicles();
            else if (selected == 2) PressSettings(Time.unscaledTimeAsDouble);
            else if (selected == 3) ShowInfo();
            else QuitGame();
        }

        internal void ShowInfo()
        {
            if (Game.Started && !Game.Paused) return;
            settingsPresses.Clear();
            ShowingInfo = true;
        }

        internal void CloseInfo() => ShowingInfo = false;

        // Consume the closing key before it can also resume or reset the race.
        internal bool HandlePausedInfoInput()
        {
#if ENABLE_INPUT_SYSTEM
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            bool info = (keys != null && keys.iKey.wasPressedThisFrame)
                || (pad != null && pad.buttonNorth.wasPressedThisFrame);
            if (ShowingInfo)
            {
                if (info || (keys != null && (keys.escapeKey.wasPressedThisFrame || keys.enterKey.wasPressedThisFrame))
                    || (pad != null && (pad.buttonEast.wasPressedThisFrame || pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame)))
                    CloseInfo();
                return true;
            }
            if (info) ShowInfo();
#endif
            return ShowingInfo;
        }

        void CloseModifiers()
        {
            showingModifiers = false;
            selected = ShowingSettings ? 2 : ActiveChoices.Length - 2;
        }

        static void SetOption(string key, bool value)
        {
            PlayerPrefs.SetInt("Redline." + key, value ? 1 : 0);
            PlayerPrefs.Save();
        }

        internal void PressSettings(double now)
        {
            while (settingsPresses.Count > 0 && now - settingsPresses.Peek() > 2.0)
                settingsPresses.Dequeue();
            settingsPresses.Enqueue(now);
            if (settingsPresses.Count < 5) return;
            ShowHome();
            adminOpened = Time.unscaledTimeAsDouble;
            Admin = true;
            ShowingSettings = true;
        }

        internal void EndAdmin()
        {
            Admin = Noclip = Nightmare = OriginalLevelTwo = false;
            RestoreVehicle();
            ShowHome();
        }

        internal void RestoreVehicle()
        {
            var saved = Progress.SavedVehicle();
            if (Game.Car.Spec != saved) Game.Car.ConfigureVehicle(saved);
        }

        internal bool ChooseVehicle(int index)
        {
            if (Game.Started || index < 0 || index >= VehicleSpec.All.Length) return false;
            var spec = VehicleSpec.All[index];
            if (!Admin && !Progress.Unlocked(spec)) return false;
            if (Game.Car.Spec != spec) Game.Car.ConfigureVehicle(spec);
            if (!Admin) Progress.Remember(spec);
            return true;
        }

        public void ShowLevels()
        {
            ShowHome();
            extended = CanPlayVoid;
            // Keep the mode and its records intact while the menu is deferred.
            difficultyAvailable = false;
            ShowingStages = true;
        }

        public void OpenVehicles()
        {
            ShowHome();
            ShowingVehicles = true;
            Preview(Game.Car.Spec.Index);
        }

        void Preview(int index)
        {
            preview = (index + GarageSize) % GarageSize;
            vehicle = Resources.Load<Texture2D>(VehicleSpec.All[preview].Key);
            if (!vehicle) return;
            var crop = ChargerVisual.FindAlphaBounds(vehicle);
            previewUV = new Rect((float)crop.x / vehicle.width, (float)crop.y / vehicle.height,
                (float)crop.width / vehicle.width, (float)crop.height / vehicle.height);
        }

        public void ShowHome()
        {
            ShowingVehicles = ShowingStages = ShowingSettings = showingModifiers = ShowingInfo = false;
            settingsPresses.Clear();
            selected = 0;
        }

        public void StartRace() => PlayLevel(Course.Level1);
        public void StartGriefer() => PlayLevel(Course.Level2);
        public void StartLevelThree() => PlayLevel(Course.Level3);

        void PlayLevel(Course layout)
        {
            if (!Game) return;
            ShowHome();
            // Level 2 chooses its own artwork. Keep the original Level 1 Joey selection.
            if (layout == Course.Level1)
            {
                var entity = Game.GetComponent<RoadEntity>();
                if (entity) entity.SelectOriginalArtwork(false);
            }
            Game.StartLevel(layout);
        }

        public void StartCircuit()
        {
            if (!Game) return;
            ShowHome();
            Game.StartCircuit();
        }

        public void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void OnGUI()
        {
            if (!Game || (Game.Started && !(Game.Paused && ShowingInfo))) return;
            Prepare();
            Matrix4x4 previous = GUI.matrix;
            Color previousColor = GUI.color;
            GUI.matrix = Matrix4x4.identity;
            GUI.color = new Color(.065f, .065f, .065f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), white);
            GUI.color = Color.white;

            float scale = Mathf.Min(Screen.width / 1600f, Screen.height / 900f);
            Vector3 origin = new Vector3((Screen.width - 1600 * scale) * .5f,
                (Screen.height - 900 * scale) * .5f, 0);
            GUI.matrix = Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one * scale);
            if (ShowingInfo)
            {
                DrawInfo();
                GUI.matrix = previous;
                GUI.color = previousColor;
                return;
            }
            // Display the portrait on the home menu only.
            if (portrait && !ShowingVehicles && !ShowingStages && !ShowingSettings && !showingModifiers)
                GUI.DrawTexture(new Rect(1050, 220, 360, 480), portrait, ScaleMode.ScaleToFit, true);
            if (Admin)
            {
                Text(new Rect(48, 34, 710, 40), "Admin active  /  Progress and records off", 21);
                if (!ShowingSettings && PlainButton(new Rect(48, 84, 210, 48), "Leave admin", false)) EndAdmin();
            }

            if (ShowingVehicles) DrawVehicles();
            else
            {
                if (ShowingStages || ShowingSettings || showingModifiers)
                {
                    label.alignment = TextAnchor.MiddleCenter;
                    Text(new Rect(500, 155, 600, 60), showingModifiers ? "Modifiers" : ShowingSettings ? "Settings" : Game.Car.Spec.Name, 34);
                    label.alignment = TextAnchor.MiddleLeft;
                    if (showingModifiers)
                    {
                        Text(new Rect(586, 655, 620, 36), "With strict shoulders, return within 1 second.", 21);
                        Text(new Rect(586, 689, 620, 36), "Retry keeps the same obstacle layout.", 21);
                    }
                }
                var items = ActiveChoices;
                for (int i = 0; i < items.Length; i++)
                {
                    // Leave the home Settings hit area (455–511) empty after activation.
                    Rect rect = ShowingSettings && !showingModifiers ? new Rect(595, 222 + i * 72 + (i >= 3 ? 110 : 0), 410, 56)
                        : showingModifiers ? new Rect(595, 252 + i * 76, 410, 56)
                        : ShowingStages ? new Rect(450, 238 + i * 85, 290, 56)
                        : new Rect(655, 303 + i * 76, 290, 56);
                    string caption = items[i];
                    if (!showingModifiers && ShowingSettings && i < 2)
                        caption += (i == 0 ? ShadowEnabled : Noclip) ? ": on" : ": off";
                    if (!showingModifiers && ShowingSettings && i == 3)
                        caption += OriginalLevelTwo ? ": on" : ": off";
                    if (showingModifiers && i < 4)
                        caption += (i == 0 ? RandomLayout : i == 1 ? TightClock : i == 2 ? StrictShoulders : LightningEnabled) ? ": on" : ": off";
                    if (!showingModifiers && ShowingStages && difficultyAvailable && i == 4)
                        caption = Nightmare ? "Nightmare" : "Standard";
                    if (!showingModifiers && ShowingStages && i < (extended ? 4 : 3))
                    {
                        Course level = (Course)(i + 1);
                        float pb = Progress.Best(level, Game.Car.Spec, Nightmare);
                        if (pb > 0) RallyProgress.DrawMedal(white, 1178, rect.center.y, level, pb);
                        Text(new Rect(790, rect.y - 3, 510, 32), pb > 0
                            ? $"Best   {RallyStage.TimeString(pb)}    {RallyProgress.Medal(level, pb)}" : "No time yet", 23);
                        Text(new Rect(790, rect.y + 29, 510, 28),
                            $"Gold   {RallyStage.TimeString(RallyProgress.Gold(level))}     Silver   {RallyStage.TimeString(RallyProgress.Silver(level))}", 18);
                    }
                    if (!showingModifiers && ShowingStages && i == items.Length - 2)
                        Text(new Rect(790, rect.y, 640, 56), (RandomLayout ? "Random  " : "") + (TightClock ? "Silver limit  " : "") +
                            (StrictShoulders ? "Strict shoulders" : ""), 20);
                    if (ShowingStages && !showingModifiers && difficultyAvailable && i == 4)
                        Text(new Rect(790, rect.y, 650, 56), "Difficulty   /   separate times and medals", 20);
                    if (!PlainButton(rect, caption, selected == i)) continue;
                    selected = i;
                    ActivateSelected();
                    break;
                }
            }
            GUI.matrix = previous;
            GUI.color = previousColor;
        }

        void DrawInfo()
        {
            label.alignment = TextAnchor.MiddleCenter;
            Text(new Rect(100, 40, 1400, 54), "Info", 34);
            Text(new Rect(100, 95, 1400, 40),
                "Press the gas to start the clock. Reach the tunnel and the car takes over.", 24);
            label.alignment = TextAnchor.MiddleLeft;

            const int left = 145, right = 840;
            Text(new Rect(left, 170, 610, 36), "Controls", 28);
            void Control(int y, string action, string keys, string pad)
            {
                Text(new Rect(left, y, 218, 30), action, 23);
                Text(new Rect(left + 220, y, 230, 30), keys, 23);
                Text(new Rect(left + 462, y, 150, 30), pad, 23);
            }
            Control(214, "Accelerate", "W or Up", "Right trigger");
            Control(244, "Brake / reverse", "S or Down", "Left trigger");
            Control(274, "Steer", "A / D or Left / Right", "Left stick");
            Control(304, "Handbrake", "Space", "A button");

            InfoSection(right, 170, "Handling",
                "Tap to adjust your line. Hold to turn faster.\n" +
                "Brake before a bend and accelerate on the way out.\n" +
                "Use the handbrake briefly for a tighter turn.\n" +
                "Gears shift automatically. Hold the brake to reverse.");
            InfoSection(left, 370, "Road hazards",
                "Get back on the road in 2s, or 1s on strict shoulders.\n" +
                "Hitting a car or a solid obstacle ends the run.\n" +
                "Oil reduces grip. On Level 2 it can spin you out.\n" +
                "On Level 3, clear all 30 gates before time runs out.");
            InfoSection(right, 370, "Traffic and pursuit",
                "Oncoming cars honk. Faster cars pass from behind.\n" +
                "Keep the side named in the warning clear.\n" +
                "When chased, watch the gap. Stopping lets it close.\n" +
                "Take a clean line to keep your speed through turns.");
            InfoSection(left, 570, "Vehicles and records",
                "Start in the Lexus. Levels 2 and 3 each unlock a car.\n" +
                "Each car has a best time per level. Finish for bronze\n" +
                "or meet the silver or gold time on the level list.\n" +
                "Using R to recover blocks new times and unlocks.");
            InfoSection(right, 570, "Pause and modifiers",
                "Esc or Start pauses for audio, dash and chase options.\n" +
                "M mutes audio. Tab toggles the overhead view.\n" +
                "Use Modifiers for random obstacles, strict shoulders,\n" +
                "the silver time limit and Level 2 lightning.");
            if (PlainButton(new Rect(655, 784, 290, 56), Game.Paused ? "Back to pause" : "Back", true))
                CloseInfo();
        }

        void InfoSection(float x, float y, string heading, string copy)
        {
            Text(new Rect(x, y, 610, 36), heading, 28);
            label.alignment = TextAnchor.UpperLeft;
            Text(new Rect(x, y + 46, 620, 135), copy, 23);
            label.alignment = TextAnchor.MiddleLeft;
        }

        void DrawVehicles()
        {
            var spec = VehicleSpec.All[preview];
            bool owned = Progress.Unlocked(spec);
            float w = spec.Width * 102, h = spec.Length * 102;
            if (vehicle) GUI.DrawTextureWithTexCoords(new Rect(508 - w / 2, 420 - h / 2, w, h), vehicle, previewUV, true);
            if (PlainButton(new Rect(284, 392, 62, 56), "<", false)) Preview(preview - 1);
            if (PlainButton(new Rect(670, 392, 62, 56), ">", false)) Preview(preview + 1);
            Text(new Rect(824, 187, 560, 52), spec.Name, 34);
            string status = !owned ? (Admin ? "Temporary access" : "Complete Level " + (preview + 1) + " to unlock")
                : spec == Game.Car.Spec ? "Selected" : "Available";
            Text(new Rect(824, 246, 540, 36), status, 22);
            Rating(824, 311, "Acceleration", $"{spec.Acceleration:0.0} m/s²");
            Rating(824, 359, "Top speed", $"{spec.TopMph:0} mph");
            Rating(824, 407, "Braking", $"{spec.Braking:0.0} m/s²");
            Rating(824, 455, "Steering response", $"{spec.Response:0%}");
            Rating(824, 503, "Stability", $"{spec.Stability:0%}");
            Rating(824, 551, "Shift time", $"{spec.ShiftSeconds * 1000:0} ms");
            if ((owned || Admin) && PlainButton(new Rect(824, 640, 200, 52), spec == Game.Car.Spec ? "Drive" : "Select", true)
                && ChooseVehicle(preview)) ShowLevels();
            if (PlainButton(new Rect(1050, 640, 200, 52), "Back", false)) ShowHome();
        }

        void Rating(float x, float y, string name, string value)
        {
            Text(new Rect(x, y, 290, 36), name, 24);
            Text(new Rect(x + 300, y, 205, 36), value, 24);
        }

        void Text(Rect rect, string value, int size)
        {
            label.fontSize = size;
            GUI.Label(rect, value, label);
        }

        bool PlainButton(Rect rect, string value, bool keyboardSelected)
        {
            Color previous = GUI.color;
            bool hover = rect.Contains(Event.current.mousePosition);
            GUI.color = keyboardSelected || hover ? new Color(.23f, .23f, .23f) : new Color(.15f, .15f, .15f);
            GUI.DrawTexture(rect, white);
            GUI.color = previous;
            return !GuardSettings && GUI.Button(rect, value, button);
        }

        void OnDestroy()
        {
            if (white) Destroy(white);
            if (clear) Destroy(clear);
            if (font) Destroy(font);
        }
    }
}
