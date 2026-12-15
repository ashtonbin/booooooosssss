using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Redline
{
    // A single unbroken shot that hands the camera back at its normal grid pose.
    public sealed class StageIntro
    {
        public bool Active { get; private set; }
        public float LampStrength { get; private set; } = 1f;
        RedlineBootstrap game;
        Vector3 grid;
        Quaternion rotation;
        float size, duration, elapsed, shade;
        int enteredFrame;

        public void Begin(RedlineBootstrap owner, bool retry)
        {
            Cancel();
            if (retry || !owner.IsRally || SkipForCheck()) return;
            game = owner;
            grid = game.View.transform.position;
            rotation = game.View.transform.rotation;
            size = game.View.orthographicSize;
            duration = game.Track.IsVoid ? 3.3f : game.Track.IsLevelThree ? 3f :
                game.Track.IsGriefer ? 2.65f : 2.35f;
            elapsed = 0;
            enteredFrame = Time.frameCount;
            Active = true;
            Frame(0);
        }

        static bool SkipForCheck()
        {
            bool check = false;
            foreach (string arg in System.Environment.GetCommandLineArgs())
            {
                if (arg == "--test-intros") return false;
                if (arg.StartsWith("--") && arg.EndsWith("-check")) check = true;
            }
            return check;
        }

        public void Tick()
        {
            if (!Active || Time.frameCount == enteredFrame) return;
            elapsed += Mathf.Min(.08f, Time.captureDeltaTime > 0 ? Time.deltaTime : Time.unscaledDeltaTime);
            if (elapsed >= duration || SkipPressed()) Cancel();
            else Frame(elapsed / duration);
        }

        static bool SkipPressed()
        {
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            var pad = Gamepad.current;
            return (k != null && (k.wKey.isPressed || k.upArrowKey.isPressed ||
                k.spaceKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame || k.escapeKey.wasPressedThisFrame))
                || (pad != null && (pad.rightTrigger.ReadValue() > .1f || pad.buttonSouth.wasPressedThisFrame ||
                    pad.startButton.wasPressedThisFrame))
                || (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame);
#else
            return Input.anyKeyDown;
#endif
        }

        public void Cancel()
        {
            if (!Active) return;
            Active = false;
            LampStrength = 1f;
            game.View.transform.SetPositionAndRotation(grid, rotation);
            game.View.orthographicSize = size;
        }

        static float Ease(float t, float start, float end) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, end, t));

        void Frame(float t)
        {
            var track = game.Track;
            Vector2 center = grid;
            Vector2 forward = track.GetAtDistance(0).tangent;
            float settle = Ease(t, .08f, 1);
            float arc = 4 * settle * (1 - settle);
            float zoom, roll = 0;
            shade = 1 - Ease(t, 0, track.IsVoid ? .39f : .17f);
            switch (track.Layout)
            {
                case Course.Level2:
                    // Sweep across the first roadside flare pair to the car.
                    var flare = track.GetAtDistance(track.Length * .025f);
                    Vector2 shoulder = new Vector2(flare.tangent.y, -flare.tangent.x) * (track.roadHalfWidth + .35f);
                    center = Vector2.Lerp(flare.point + shoulder, center, settle) - shoulder * (.65f * arc);
                    zoom = Mathf.Lerp(6, size, Ease(t, 0, .84f));
                    roll = -8 * (1 - settle);
                    LampStrength = 1 - .82f * Ease(t, .43f, .51f) * (1 - Ease(t, .51f, .65f));
                    break;
                case Course.Level3:
                    // Trace the approach backwards from the actual first gate.
                    var hazards = game.Rally.Hazards;
                    float gate = hazards.GateCount > 0 ? hazards.GateDistance(0) : 60;
                    float start = Vector2.Dot(center - track.GetAtDistance(0).point, forward);
                    center = track.GetAtDistance(Mathf.Lerp(gate, start, settle)).point;
                    zoom = Mathf.Lerp(9, size, settle) + 13 * arc;
                    LampStrength = Ease(t, .5f, .78f);
                    break;
                case Course.Level4:
                    // Drift inward through the empty verge before the beams wake up.
                    center += new Vector2(-forward.y, forward.x) * track.roadHalfWidth * (1 - settle);
                    zoom = Mathf.Lerp(48, size, settle);
                    LampStrength = Ease(t, .44f, .86f);
                    break;
                default:
                    // Come up from the hood, following the light pool as it opens.
                    center += forward * (.7f * (1 - settle) + 5 * arc);
                    zoom = Mathf.Lerp(4.2f, size, settle);
                    roll = 7 * (1 - settle);
                    LampStrength = Ease(t, .1f, .28f);
                    break;
            }
            game.View.orthographicSize = zoom;
            game.View.transform.SetPositionAndRotation(new Vector3(center.x, center.y, grid.z),
                rotation * Quaternion.Euler(0, 0, roll));
        }

        public void Draw()
        {
            if (!Active || shade <= 0 || Event.current.type != EventType.Repaint) return;
            Color old = GUI.color;
            GUI.color = new Color(0, 0, 0, shade);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
