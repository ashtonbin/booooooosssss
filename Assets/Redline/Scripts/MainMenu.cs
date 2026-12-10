using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Redline
{
    /// <summary>A deliberately plain start menu and the single-car vehicle page.</summary>
    public sealed class MainMenu : MonoBehaviour
    {
        public RedlineBootstrap Game;
        public bool ShowingVehicles { get; private set; }
        public bool ShowingStages { get; private set; }
        public bool ShowingDifficulty { get; private set; }
        public bool VehicleImageLoaded => vehicle != null;

        readonly string[] choices = { "Start", "Vehicles", "Config", "Quit" };
        readonly string[] stages = { "Main game", "Griefer", "Placeholder", "Back" };
        readonly string[] chasers = { "joey", "griefer", "Back" };
        bool showingConfig;
        bool grieferStage;
        int selected;
        string[] ActiveChoices => showingConfig ? chasers : ShowingStages ? stages : choices;
        Texture2D white, clear, vehicle;
        GUIStyle label, button;
        Font font;

        void Prepare()
        {
            if (white) return;
            white = new Texture2D(1, 1) { name = "Menu flat color" };
            white.SetPixel(0, 0, Color.white); white.Apply();
            clear = new Texture2D(1, 1) { name = "Menu transparent button" };
            clear.SetPixel(0, 0, Color.clear); clear.Apply();
            vehicle = Resources.Load<Texture2D>("ChargerBlackPink");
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
            if (keys != null)
            {
                if(ShowingDifficulty)
                {
                    if(keys.escapeKey.wasPressedThisFrame) ShowHome();
                    if(keys.enterKey.wasPressedThisFrame) ContinueRally();
                    return;
                }
                if (ShowingVehicles)
                {
                    if (keys.escapeKey.wasPressedThisFrame || keys.enterKey.wasPressedThisFrame)
                        ShowHome();
                }
                else
                {
                    if ((ShowingStages || showingConfig) && keys.escapeKey.wasPressedThisFrame) { ShowHome(); return; }
                    if (keys.upArrowKey.wasPressedThisFrame || keys.wKey.wasPressedThisFrame)
                        selected = (selected + ActiveChoices.Length - 1) % ActiveChoices.Length;
                    if (keys.downArrowKey.wasPressedThisFrame || keys.sKey.wasPressedThisFrame)
                        selected = (selected + 1) % ActiveChoices.Length;
                    if (keys.enterKey.wasPressedThisFrame) ActivateSelected();
                }
            }
            var pad = Gamepad.current;
            if (pad != null)
            {
                if(ShowingDifficulty)
                {
                    if(pad.buttonEast.wasPressedThisFrame) ShowHome();
                    else if(pad.buttonSouth.wasPressedThisFrame) ContinueRally();
                    return;
                }
                if (ShowingVehicles)
                {
                    if (pad.buttonEast.wasPressedThisFrame || pad.buttonSouth.wasPressedThisFrame) ShowHome();
                }
                else
                {
                    if (showingConfig && pad.buttonEast.wasPressedThisFrame) { ShowHome(); return; }
                    if (pad.dpad.up.wasPressedThisFrame) selected = (selected + ActiveChoices.Length - 1) % ActiveChoices.Length;
                    if (pad.dpad.down.wasPressedThisFrame) selected = (selected + 1) % ActiveChoices.Length;
                    if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) ActivateSelected();
                }
            }
#endif
        }

        void ActivateSelected()
        {
            if (showingConfig)
            {
                if (selected < 2)
                    Game.GetComponent<RoadEntity>().SelectOriginalArtwork(selected == 1);
                ShowHome();
                return;
            }
            if (ShowingStages)
            {
                if (selected == 0) StartRace();
                else if (selected == 1) StartGriefer();
                else if (selected == 2) StartCircuit();
                else ShowHome();
                return;
            }
            switch (selected)
            {
                case 0: ShowingStages = true; selected = 0; break;
                case 1: OpenVehicles(); break;
                case 2: showingConfig = true; selected = Game.GetComponent<RoadEntity>().UsesOriginalArtwork ? 1 : 0; break;
                case 3: QuitGame(); break;
            }
        }

        public void OpenVehicles()
        {
            ShowingVehicles = true;
            ShowingStages = false;
            selected = 1;
        }

        public void ShowHome()
        {
            if (showingConfig && Game) Game.SaveMix();
            showingConfig = ShowingDifficulty = ShowingVehicles = ShowingStages = false;
            selected = 0;
        }

        public void StartRace() => ShowStageWarning(false);
        public void StartGriefer() => ShowStageWarning(true);

        void ShowStageWarning(bool griefer)
        {
            if (!Game) return;
            grieferStage = griefer;
            ShowingVehicles = ShowingStages = false;
            ShowingDifficulty = true;
        }

        public void ContinueRally()
        {
            if(!Game || !ShowingDifficulty) return;
            ShowingDifficulty = false;
            Game.StartRally(grieferStage);
        }

        public void StartCircuit()
        {
            if (!Game) return;
            ShowingVehicles = ShowingStages = false;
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
            if (!Game || Game.Started) return;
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
            if(ShowingDifficulty)
            {
                label.alignment=TextAnchor.MiddleCenter;
                label.normal.textColor = grieferStage ? new Color(1, .27f, .24f) : Color.white;
                Text(new Rect(350,285,900,70),grieferStage ? "griefer" : "this is hard",42);
                label.normal.textColor=new Color(.9f,.9f,.9f);
                Text(new Rect(350,365,900,38),"you are being chased",24);
                Text(new Rect(350,407,900,38),"keep moving and follow the road.",24);
                Text(new Rect(350,449,900,38),"crash and you explode",24);
                if(PlainButton(new Rect(650,535,300,58),"Continue",true)) ContinueRally();
                if(PlainButton(new Rect(650,615,300,48),"Back",false)) ShowHome();
                label.alignment=TextAnchor.MiddleLeft;
            }
            else if (ShowingVehicles) DrawVehicles();
            else
            {
                for (int i = 0; i < ActiveChoices.Length; i++)
                    if (PlainButton(new Rect(655, 340 + i * 76, 290, 56), ActiveChoices[i], selected == i))
                    {
                        selected = i;
                        ActivateSelected();
                    }
            }
            if (showingConfig)
            {
                label.alignment = TextAnchor.MiddleCenter;
                Text(new Rect(630, 607, 340, 32), "Hellcat volume " + Mathf.RoundToInt(Game.EngineVolume * 100) + "%", 24);
                label.alignment = TextAnchor.MiddleLeft;
                Game.EngineVolume = GUI.HorizontalSlider(new Rect(655, 654, 290, 28), Game.EngineVolume, 0, 1);
            }
            GUI.matrix = previous;
            GUI.color = previousColor;
        }

        void DrawVehicles()
        {
            if (vehicle) GUI.DrawTexture(new Rect(386, 207, 260, 460), vehicle, ScaleMode.ScaleToFit, true);
            Text(new Rect(748, 239, 510, 44), "Charger SRT Hellcat Redeye", 28);
            Rating(748, 330, "Acceleration", "8/10");
            Rating(748, 382, "Top speed", "9/10");
            Rating(748, 434, "Handling", "5/10");
            Rating(748, 486, "Braking", "7/10");
            Text(new Rect(748, 568, 480, 32), $"797 HP   /   RWD   /   {RedeyeCar.TopSpeedMph:0} MPH", 20);
            if (PlainButton(new Rect(700, 725, 200, 52), "Back", false)) ShowHome();
        }

        void Rating(float x, float y, string name, string value)
        {
            Text(new Rect(x, y, 290, 36), name, 24);
            Text(new Rect(x + 300, y, 100, 36), value, 24);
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
            return GUI.Button(rect, value, button);
        }

        void OnDestroy()
        {
            if (white) Destroy(white);
            if (clear) Destroy(clear);
            if (font) Destroy(font);
        }
    }
}
