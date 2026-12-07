using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    [DefaultExecutionOrder(-80)]
    public sealed class RallyStage : MonoBehaviour
    {
        public enum StageState { WaitingForThrottle, Racing, Tunnel, Finished, Caught }
        struct PaceNote { public float Distance; public string Text; }
        readonly List<PaceNote> notes = new List<PaceNote>();
        public StageState State { get; private set; } = StageState.WaitingForThrottle;
        public bool HasStarted => State != StageState.WaitingForThrottle;
        public float Elapsed { get; private set; }
        public float ProgressDistance { get; private set; }
        public float FogDistance { get; private set; } = -200;
        public float FogGap => routeDistance - FogDistance;
        public string CurrentNote { get; private set; } = "STRAIGHT";
        public float NoteDistance { get; private set; }
        public RallyHazards Hazards { get; private set; }
        RedlineBootstrap game;
        float routeDistance, finishHold, fade;
        Texture2D pixel;
        GUIStyle text, small, button;
        Font font;

        public void Initialize(RedlineBootstrap owner) { game = owner; ConfigureRoute(); }

        public void ConfigureRoute()
        {
            Hazards = game.Track.IsRally ? game.Track.GetComponent<RallyHazards>() : null;
            if (game.Track.IsRally && !Hazards)
            {
                Hazards = game.Track.gameObject.AddComponent<RallyHazards>();
                Hazards.Initialize(game.Track);
            }
            game.Car.Hazards = Hazards;
            BuildNotes(); ResetStage();
        }

        public void ResetStage()
        {
            State = StageState.WaitingForThrottle; Elapsed = ProgressDistance = finishHold = fade = 0;
            routeDistance = game.Track.GetNearest(game.Car.transform.position).progress * game.Track.Length;
            FogDistance = -200; CurrentNote = "STRAIGHT";
            game.Car.HoldForThrottle = game.IsRally;
            if (game.Atmosphere) game.Atmosphere.SetFog(FogDistance, game.IsRally);
            UpdateNote();
        }

        public void Restart() { game.StartRally(); }
        public void ReturnToMenu() { game.ReturnToMenu(); }
        public void RecoverCar()
        {
            if (State == StageState.Finished || State == StageState.Caught) { Restart(); return; }
            var safe = game.Track.GetAtDistance(Mathf.Max(0, ProgressDistance-12));
            game.Car.ResetToStart();
            game.Car.Teleport(safe.point,Mathf.Atan2(safe.tangent.y,safe.tangent.x)*Mathf.Rad2Deg-90);
            game.Car.HoldForThrottle = State == StageState.WaitingForThrottle;
            game.View.transform.position = game.Car.RenderPosition + new Vector3(0,0,-10);
        }

        void FixedUpdate()
        {
            if (!game || !game.IsRally || !game.Started || game.Paused) return;
            float dt = Time.fixedDeltaTime;
            if (State == StageState.WaitingForThrottle)
            {
                if (game.Car.Throttle <= .05f) return;
                State = StageState.Racing;
            }
            if (State == StageState.Racing)
            {
                Elapsed += dt;
                var surface = game.Track.GetNearest(game.Car.transform.position);
                float distance = surface.progress * game.Track.Length;
                if (surface.distance < game.Track.roadHalfWidth + 7 && Mathf.Abs(distance - routeDistance) < 130)
                {
                    routeDistance = distance;
                    ProgressDistance = Mathf.Max(ProgressDistance, distance);
                }
                float fogSpeed = 12.5f + Mathf.Min(4, Elapsed / 45) + Mathf.Clamp((FogGap - 200) * .035f, 0, 8);
                FogDistance += fogSpeed * dt;
                game.Atmosphere.SetFog(FogDistance, true);
                UpdateNote();
                if (FogGap <= 6)
                {
                    State = StageState.Caught; game.Car.Running = false; game.Car.Engine.SetPaused(true);
                }
                else if (ProgressDistance > game.Track.Length - 85 && surface.distance < game.Track.roadHalfWidth + 3
                    && Vector2.Distance(game.Car.transform.position, Hazards.TunnelEntrance) < 24)
                {
                    State = StageState.Tunnel;
                    CurrentNote = "TUNNEL — YOU'RE SAFE";
                    game.Car.BeginTunnelDrive(distance);
                }
            }
            else if (State == StageState.Tunnel)
            {
                // The chase and stage clock stop at shelter; the car finishes the drive.
                if (game.Car.GuidedDistance >= game.Track.Length - .1f)
                {
                    finishHold += dt;
                    if (finishHold > .8f)
                    {
                        State = StageState.Finished; game.Car.Running = false; game.Car.Engine.SetPaused(true);
                    }
                }
            }
        }

        void Update()
        {
            bool ended = State == StageState.Finished || State == StageState.Caught;
            fade = Mathf.MoveTowards(fade, ended ? 1 : 0, Time.unscaledDeltaTime * 1.8f);
        }

        void BuildNotes()
        {
            notes.Clear();
            if (!game.Track.IsRally) return;
            // Group neighbouring curvature into plain co-driver instructions.
            float start = -1, last = 0, total = 0;
            int sign = 0;
            Vector2 previous = game.Track.GetAtDistance(0).tangent;
            for (float d = 10; d < game.Track.Length - 70; d += 10)
            {
                Vector2 tangent = game.Track.GetAtDistance(d).tangent;
                float angle = Vector2.SignedAngle(previous, tangent); previous = tangent;
                int direction = angle > 0 ? 1 : -1;
                bool turning = Mathf.Abs(angle) > 2.5f;
                if (start >= 0 && ((!turning && d - last > 32) || (turning && direction != sign)))
                {
                    AddTurn(start, last, total); start = -1; total = 0;
                }
                if (turning)
                {
                    if (start < 0) { start = d - 10; sign = direction; }
                    last = d; total += angle;
                }
            }
            if (start >= 0) AddTurn(start, last, total);
            if (Hazards)
                for (int i = 0; i < Hazards.HazardCount; i++)
                    notes.Add(new PaceNote { Distance = Hazards.HazardDistances[i], Text = Hazards.HazardLabels[i] });
            notes.Add(new PaceNote { Distance = game.Track.Length - 45, Text = "TUNNEL AHEAD — KEEP STRAIGHT" });
            notes.Sort((a,b) => a.Distance.CompareTo(b.Distance));
        }

        void AddTurn(float start, float end, float angle)
        {
            if (Mathf.Abs(angle) < 24) return;
            string side = angle > 0 ? "LEFT" : "RIGHT";
            string turn = Mathf.Abs(angle) > 140 && end-start < 165 ? "HAIRPIN " :
                Mathf.Abs(angle) > 75 && end-start < 100 ? "SHARP " : end-start > 110 ? "LONG " : "MEDIUM ";
            notes.Add(new PaceNote { Distance = start + Mathf.Min(20,(end-start)*.3f), Text = turn + side });
        }

        void UpdateNote()
        {
            float lookAhead = Mathf.Clamp(game.Car.SpeedMph * 1.3f + 110, 160, 330);
            foreach (var note in notes)
            {
                float ahead = note.Distance - routeDistance;
                if (ahead < -15) continue;
                NoteDistance = Mathf.Max(0, ahead);
                CurrentNote = ahead > lookAhead ? "STRAIGHT" : note.Text;
                return;
            }
            CurrentNote = "KEEP STRAIGHT — TUNNEL"; NoteDistance = Mathf.Max(0, game.Track.Length-routeDistance);
        }

        void PrepareGui()
        {
            if (pixel) return;
            pixel = new Texture2D(1,1); pixel.SetPixel(0,0,Color.white); pixel.Apply();
            font = Font.CreateDynamicFontFromOSFont(new[] { "Arial", "Liberation Sans" },28);
            text = new GUIStyle(GUI.skin.label) { font = font, fontSize = 26, alignment = TextAnchor.MiddleCenter };
            text.normal.textColor = new Color(.94f,.94f,.89f);
            small = new GUIStyle(text) { fontSize = 16 };
            button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 21 };
        }

        void OnGUI()
        {
            if (!game || !game.Started || !game.IsRally) return;
            PrepareGui();
            Color oldColor = GUI.color; Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            float scale = Mathf.Min(Screen.width/1600f,Screen.height/900f);
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width-1600*scale)*.5f,(Screen.height-900*scale)*.5f),Quaternion.identity,Vector3.one*scale);
            if (game.Paused)
            {
                GUI.color = new Color(.025f,.035f,.047f,.92f); GUI.DrawTexture(new Rect(540,300,520,250),pixel);
                GUI.color = Color.white; GUI.Label(new Rect(550,320,500,50),"PAUSED",text);
                if (GUI.Button(new Rect(580,410,200,50),"Resume",button)) game.TogglePause();
                if (GUI.Button(new Rect(820,410,200,50),"Main menu",button)) ReturnToMenu();
            }
            else if (State == StageState.Finished || State == StageState.Caught)
            {
                GUI.color = new Color(.025f,.031f,.038f,fade*.96f);
                GUI.DrawTexture(new Rect(-1600,-900,4800,2700),pixel); GUI.color=Color.white;
                GUI.Label(new Rect(400,320,800,56),State == StageState.Finished ? "STAGE COMPLETE" : "THE FOG CAUGHT YOU",text);
                GUI.Label(new Rect(500,380,600,32),TimeString(Elapsed),small);
                if (GUI.Button(new Rect(570,455,210,50),"Retry",button)) Restart();
                if (GUI.Button(new Rect(820,455,210,50),"Main menu",button)) ReturnToMenu();
            }
            else
            {
                GUI.color = new Color(.025f,.035f,.047f,.76f);
                GUI.DrawTexture(new Rect(480,30,640,90),pixel); GUI.color=Color.white;
                GUI.Label(new Rect(490,35,620,42),State == StageState.WaitingForThrottle ? "PRESS THE GAS TO START" : CurrentNote,text);
                string detail = State == StageState.WaitingForThrottle ? "W / ↑ or right trigger  ·  Reach the tunnel before the fog" :
                    State == StageState.Tunnel ? "Driving into shelter" :
                    (Mathf.CeilToInt(NoteDistance/10)*10) + " m    ·    " + TimeString(Elapsed) + "    ·    " +
                    Mathf.CeilToInt((game.Track.Length-ProgressDistance)/10)*10 + " m to tunnel";
                GUI.Label(new Rect(490,78,620,30),detail,small);
                if (State == StageState.Racing && FogGap < 110)
                {
                    small.normal.textColor = new Color(1,.57f,.39f);
                    GUI.Label(new Rect(520,128,560,30),"FOG CLOSING — KEEP MOVING",small);
                    small.normal.textColor = text.normal.textColor;
                }
            }
            GUI.matrix=oldMatrix; GUI.color=oldColor;
        }

        static string TimeString(float seconds) => Mathf.FloorToInt(seconds/60).ToString("00") + ":" + (seconds%60).ToString("00.0");
        void OnDestroy() { if (pixel) Destroy(pixel); if (font) Destroy(font); }
    }
}
