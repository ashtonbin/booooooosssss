using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    [DefaultExecutionOrder(-80)]
    public sealed class RallyStage : MonoBehaviour
    {
        public enum StageState { WaitingForThrottle, Racing, Tunnel, Finished, Crashed = 5 }
        struct PaceNote { public float Distance; public string Text; }
        readonly List<PaceNote> notes = new List<PaceNote>();
        public StageState State { get; private set; } = StageState.WaitingForThrottle;
        public bool HasStarted => State != StageState.WaitingForThrottle;
        double elapsed;
        public float Elapsed => (float)elapsed;
        public const float LevelThreeLimit = 120f;
        public int GatesCleared { get; private set; }
        bool Timed => game.Track.IsLevelThree || game.Menu.TightClock;
        public float TimeLeft => Mathf.Max(0, (game.Menu.TightClock ? RallyProgress.Silver(game.Track.Layout) : LevelThreeLimit) - Elapsed);
        VehicleSpec runVehicle;
        bool assisted;
        string resultDetail;
        string crashReason;
        public float ProgressDistance { get; private set; }
        internal float RouteDistance => routeDistance;
        public int CompletionPercent => State==StageState.Finished ? 100 : Mathf.Clamp(Mathf.FloorToInt(
            (State==StageState.Tunnel ? game.Car.GuidedDistance : ProgressDistance)/game.Track.Length*100),0,99);
        public string CurrentNote { get; private set; } = "STRAIGHT";
        public bool RestrictedActive { get; private set; }
        float ReturnTime => game.Menu.StrictShoulders ? 1f : 2f;
        public float RestrictedSecondsRemaining { get; private set; } = 2f;
        // Match the grass boundary used by RedeyeCar, including the paved shoulder.
        public float RestrictionThreshold => game.Track.roadHalfWidth + game.Track.sidewalkWidth;
        public bool HazardWarningActive { get; private set; }
        public string HazardWarningText { get; private set; } = "";
        public float HazardWarningDistance { get; private set; }
        public RallyHazards Hazards { get; private set; }
        public GrieferTraffic Traffic { get; private set; }
        public VoidStage Void { get; private set; }
        RedlineBootstrap game;
        CrashBurst burst;
        float routeDistance, finishHold, fade;
        float crashTime;
        Texture2D pixel;
        GUIStyle text, small, button;
        Font font;

        public void Initialize(RedlineBootstrap owner) { game = owner; ConfigureRoute(); }

        public void ConfigureRoute()
        {
            Hazards = game.Track.IsRally ? game.Track.GetComponent<RallyHazards>() : null;
            if (game.Track.IsRally && !game.Track.IsVoid && !Hazards)
            {
                Hazards = game.Track.gameObject.AddComponent<RallyHazards>();
                Hazards.Initialize(game.Track);
            }
            Traffic = null;
            if (game.Track.IsRally && !game.Track.IsVoid)
            {
                Traffic = game.Track.gameObject.AddComponent<GrieferTraffic>();
                Traffic.Initialize(game.Track);
            }
            Void = game.Track.IsVoid ? game.Track.gameObject.AddComponent<VoidStage>() : null;
            BuildNotes(); ResetStage();
        }

        public void ResetStage()
        {
            bool resume = Void && State == StageState.Crashed && Void.CanRetry;
            runVehicle = game.Car.Spec;
            assisted = resume || game.Menu.Admin || game.Menu.Noclip || game.Car.ExternalInput;
            resultDetail = "";
            game.Car.Hazards = game.Menu.Noclip ? null : Hazards;
            State = StageState.WaitingForThrottle; elapsed = ProgressDistance = finishHold = fade = 0;
            GatesCleared = 0;
            if (game.Track.IsLevelThree) game.Track.GetComponent<LevelThreeAtmosphere>().ResetPass();
            crashReason = "YOU CRASHED";
            routeDistance = game.Track.GetNearest(game.Car.transform.position).progress * game.Track.Length;
            CurrentNote = "STRAIGHT";
            RestrictedActive = HazardWarningActive = false;
            RestrictedSecondsRemaining = ReturnTime;
            game.Car.Visual.gameObject.SetActive(true);
            ClearCrash();
            if (Traffic) Traffic.ResetTraffic();
            game.Car.HoldForThrottle = game.IsRally;
            if (Hazards) Hazards.ResetStorm();
            if (Void)
            {
                if (resume)
                {
                    State = StageState.Racing;
                    elapsed = Void.CheckpointElapsed;
                    routeDistance = ProgressDistance = Void.Checkpoint;
                    game.Car.RollingStart(game.Track.GetAtDistance(routeDistance), 26);
                    game.View.transform.position = game.Car.RenderPosition + new Vector3(0,0,-10);
                }
                if (game.Started) Void.Begin(game, resume);
                return;
            }
            UpdateNote();
        }

        public void Restart() { game.StartLevel(game.Track.Layout); }
        public void ReturnToMenu() { game.ReturnToMenu(); }
        public void RecoverCar()
        {
            if (State == StageState.Finished || State == StageState.Crashed) { Restart(); return; }
            if (game.Car.IsOilSpinning || State == StageState.Tunnel) return;
            if (HasStarted) assisted = true;
            float recovery = Mathf.Max(Void ? 5 : 0, ProgressDistance-12);
            var safe = game.Track.GetAtDistance(recovery);
            if (Void)
            {
                Void.Recover(recovery);
                safe.point += new Vector2(safe.tangent.y, -safe.tangent.x) * Void.Road.At(recovery).lane;
            }
            game.Car.ResetToStart();
            game.Car.Teleport(safe.point,Mathf.Atan2(safe.tangent.y,safe.tangent.x)*Mathf.Rad2Deg-90);
            game.Car.HoldForThrottle = State == StageState.WaitingForThrottle;
            game.View.transform.position = game.Car.RenderPosition + new Vector3(0,0,-10);
            if (game.Track.ForwardGriefer) game.ResetRoadCamera(recovery);
            RestrictedActive = false; RestrictedSecondsRemaining = ReturnTime;
        }

        bool OffRoadTimeExpired(float distanceFromCenter, float dt)
        {
            RestrictedActive = distanceFromCenter > RestrictionThreshold;
            if (!RestrictedActive)
            {
                RestrictedSecondsRemaining = ReturnTime;
                return false;
            }
            RestrictedSecondsRemaining -= dt;
            // Avoid an extra physics step from float rounding at 100 Hz.
            if (RestrictedSecondsRemaining > .0001f) return false;
            RestrictedSecondsRemaining = 0;
            return true;
        }

        bool CheckGates()
        {
            if (game.Menu.Noclip)
            {
                while (GatesCleared < Hazards.GateCount && ProgressDistance >= Hazards.GateDistance(GatesCleared))
                    GatesCleared++;
                return true;
            }
            if (GatesCleared == Hazards.GateCount) return true;
            if (Hazards.InGate(GatesCleared, game.Car.transform.position))
            {
                GatesCleared++;
                return true;
            }
            // A driver who goes around the end of a rail still has to pass through the slot.
            if (routeDistance <= Hazards.GateDistance(GatesCleared) + 4) return true;
            crashReason = "MISSED GATE";
            return false;
        }

        void FixedUpdate()
        {
            if (!game || !game.IsRally || !game.Started || game.Paused || game.Intro.Active) return;
            assisted |= game.Menu.Admin || game.Menu.Noclip || game.Car.ExternalInput || game.Car.Spec != runVehicle;
            float dt = Time.fixedDeltaTime;
            if (State == StageState.WaitingForThrottle)
            {
                if (game.Car.Throttle <= .05f) return;
                State = StageState.Racing;
            }
            if (State == StageState.Racing)
            {
                elapsed += dt;
                if (game.Car.IsOilSpinning)
                {
                    if (game.Car.OilSpinFinished) Crash();
                    return;
                }
                if(game.Car.LastHazardImpact>0)
                {
                    Crash();
                    return;
                }
                var surface = game.Track.GetNearest(game.Car.transform.position);
                if (!game.Menu.Noclip && (Void ? Void.Fell(surface) : OffRoadTimeExpired(surface.distance, dt)))
                {
                    Crash();
                    return;
                }
                float distance = surface.progress * game.Track.Length;
                if (surface.distance < game.Track.roadHalfWidth + 7 && Mathf.Abs(distance - routeDistance) < 130)
                {
                    routeDistance = distance;
                    ProgressDistance = Mathf.Max(ProgressDistance, distance);
                }
                if (game.Track.IsGriefer && Hazards.StepStorm(routeDistance, surface.distance) && !game.Menu.Noclip)
                {
                    Crash();
                    return;
                }
                if (game.Track.IsLevelThree && !CheckGates())
                {
                    Crash();
                    return;
                }
                if (Traffic && Traffic.Step(routeDistance, game.Car.transform.position, game.Car.Velocity, surface, dt)
                    && !game.Menu.Noclip)
                {
                    Crash();
                    return;
                }
                if (Void)
                {
                    Void.Step(ProgressDistance, surface, dt);
                    if (routeDistance >= game.Track.Length - 102)
                    {
                        State = StageState.Tunnel;
                        game.Car.BeginTunnelDrive(routeDistance);
                    }
                    return;
                }
                UpdateNote();
                if (!RestrictedActive && GatesCleared == Hazards.GateCount && ProgressDistance > game.Track.Length - 85
                    && Vector2.Distance(game.Car.transform.position, Hazards.TunnelEntrance) < 24)
                {
                    State = StageState.Tunnel;
                    if (Traffic) Traffic.StopTraffic();
                    CurrentNote = "TUNNEL — YOU'RE SAFE";
                    game.Car.BeginTunnelDrive(distance);
                }
                else if (!game.Menu.Noclip && Timed && TimeLeft <= 0)
                {
                    crashReason = "OUT OF TIME";
                    Crash();
                }
            }
            else if (State == StageState.Tunnel)
            {
                if (Void) Void.Ending(game.Car.GuidedDistance);
                if (Traffic) Traffic.DriveAway(game.Car.GuidedDistance, dt);
                if (game.Car.GuidedDistance >= game.Track.Length - .1f)
                {
                    // The car is fully under the roof (or in black). End the
                    // drive here so it can't reappear beyond the portal during the hold.
                    if (finishHold == 0) { game.Car.Running = false; game.Car.Engine.SetPaused(true); }
                    finishHold += dt;
                    if (finishHold > (Void ? 2.2f : .8f))
                    {
                        State = StageState.Finished; game.Car.Running = false; game.Car.Engine.SetPaused(true);
                        resultDetail = game.Menu.Progress.Finish(game.Track.Layout, runVehicle, Elapsed, assisted, game.Track.Nightmare);
                        if (Void) ReturnToMenu();
                    }
                }
            }
        }

        internal void ClearCrash()
        {
            if (burst) burst.Hide();
        }

        void Crash()
        {
            if (Void) Void.Fall();
            else
            {
                if (!burst) burst = CrashBurst.Create(game);
                burst.Show();
            }
            if (Traffic) Traffic.StopTraffic();
            State = StageState.Crashed;
            if (game.Track.IsGriefer) game.Atmosphere.StopStorm();
            crashTime = Time.unscaledTime;
            game.Car.Visual.gameObject.SetActive(Void && Void.Engulfed);
            game.Car.Running = false;
            game.Car.Engine.SetPaused(true);
        }

        void Update()
        {
            bool ended = State == StageState.Finished || State == StageState.Crashed;
            bool showEnd = State!=StageState.Crashed || Time.unscaledTime-crashTime>1.4f;
            fade = Mathf.MoveTowards(fade, ended&&showEnd ? 1 : 0, Time.unscaledDeltaTime * (State==StageState.Crashed?.6f:1.8f));
        }

        void BuildNotes()
        {
            notes.Clear();
            if (!game.Track.IsRally || Void) return;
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
            UpdateHazardWarning(lookAhead);
            foreach (var note in notes)
            {
                float ahead = note.Distance - routeDistance;
                if (ahead < -15) continue;
                CurrentNote = ahead > lookAhead ? "STRAIGHT" : note.Text;
                return;
            }
            CurrentNote = "KEEP STRAIGHT — TUNNEL";
        }

        void UpdateHazardWarning(float range)
        {
            int next = -1;
            if (Hazards)
                for (int i=0;i<Hazards.HazardCount;i++)
                {
                    float distance = Hazards.HazardDistances[i] - routeDistance;
                    if (distance < (game.Track.IsLevelThree ? -2.2f : -22f)) continue;
                    if (distance <= range) next = i;
                    break;
                }
            HazardWarningActive = next >= 0;
            HazardWarningText = next >= 0 ? Hazards.HazardLabels[next] : "";
            HazardWarningDistance = next >= 0 ? Mathf.Max(0,Hazards.HazardDistances[next]-routeDistance) : 0;
        }

        void PrepareGui()
        {
            if (pixel) return;
            pixel = new Texture2D(1,1); pixel.SetPixel(0,0,Color.white); pixel.Apply();
            font = Font.CreateDynamicFontFromOSFont(new[] { "Arial", "Liberation Sans" },28);
            text = new GUIStyle(GUI.skin.label) { font = font, fontSize = 34, fontStyle=FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter, padding = new RectOffset(), margin = new RectOffset() };
            text.normal.textColor = new Color(.94f,.94f,.89f);
            small = new GUIStyle(text) { fontSize = 20, fontStyle=FontStyle.Normal };
            button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 21 };
        }

        void OnGUI()
        {
            if (!game || !game.Started || game.Intro.Active || (!game.IsRally && !game.Paused)) return;
            if (game.Menu.ShowingInfo) return;
            if (Void && !game.Paused && State != StageState.Crashed) return;
            if (!game.Paused && State != StageState.Finished && State != StageState.Crashed &&
                Event.current.type != EventType.Repaint) return;
            PrepareGui();
            Color oldColor = GUI.color; Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            float scale = Mathf.Min(Screen.width/1600f,Screen.height/900f);
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width-1600*scale)*.5f,(Screen.height-900*scale)*.5f),Quaternion.identity,Vector3.one*scale);
            if (game.Paused)
            {
                DrawPauseMenu();
            }
            else if (Void)
            {
                if (Time.unscaledTime - crashTime > .85f)
                {
                    GUI.color = Color.white;
                    if (GUI.Button(new Rect(570,425,210,50),"Retry",button)) Restart();
                    if (GUI.Button(new Rect(820,425,210,50),"Main menu",button)) ReturnToMenu();
                }
            }
            else if (State==StageState.Crashed && Time.unscaledTime-crashTime<1.4f) { }
            else if (State == StageState.Finished || State == StageState.Crashed)
            {
                GUI.color = new Color(.025f,.031f,.038f,fade*.96f);
                GUI.DrawTexture(new Rect(-1600,-900,4800,2700),pixel);
                GUI.color = Color.white;
                string result = State == StageState.Finished ? "STAGE COMPLETE" : crashReason;
                GUI.Label(new Rect(400,320,800,56), result, text);
                GUI.Label(new Rect(500,380,600,32),TimeString(Elapsed),small);
                if (State == StageState.Finished)
                {
                    if (!assisted && game.Menu.Progress.Unlocked(runVehicle))
                        RallyProgress.DrawMedal(pixel, 800, 290, game.Track.Layout, Elapsed);
                    GUI.Label(new Rect(275,412,1050,32),resultDetail,small);
                }
                if (GUI.Button(new Rect(570,455,210,50),"Retry",button)) Restart();
                if (GUI.Button(new Rect(820,455,210,50),"Main menu",button)) ReturnToMenu();
            }
            else
            {
                DrawPaceCard();
                if (RestrictedActive && State == StageState.Racing) DrawRestrictedZone();
            }
            if(!Void && game.IsRally && (State!=StageState.Crashed || Time.unscaledTime-crashTime>=1.4f))
            {
                Type(new Rect(30,20,200,76),CompletionPercent+"%",54,Color.white,true,TextAnchor.MiddleLeft);
                if (Timed && (State == StageState.WaitingForThrottle || State == StageState.Racing))
                {
                    Color clock = TimeLeft <= 15 ? new Color(1, .23f, .17f) : Color.white;
                    Type(new Rect(34,98,230,38), TimeString(TimeLeft), 28, clock, true, TextAnchor.MiddleLeft);
                    if (game.Track.IsLevelThree) Type(new Rect(34,139,230,28), $"GATES  {GatesCleared}/{Hazards.GateCount}", 19,
                        new Color(.65f, 1, .91f), true, TextAnchor.MiddleLeft);
                }
                else Type(new Rect(34,98,230,38), TimeString(Elapsed), 28, Color.white, true, TextAnchor.MiddleLeft);
            }
            GUI.matrix=oldMatrix; GUI.color=oldColor;
        }

        void DrawPauseMenu()
        {
            GUI.color = Void ? new Color(.025f,.025f,.025f,.94f) : new Color(.025f,.035f,.047f,.94f);
            GUI.DrawTexture(new Rect(520,242,560,416),pixel);
            GUI.color = Color.white;
            GUI.Label(new Rect(550,262,500,50),"PAUSED",text);
            game.Master = VolumeRow(330, game.Muted ? "Master (M muted)" : "Master", game.Master);
            game.EngineVolume = VolumeRow(382, "Engine", game.EngineVolume);
            game.CrashVolume = VolumeRow(434, "Crash SFX", game.CrashVolume);

            var dashboard = new Rect(560,504,480,48);
            if (!Void && GUI.Button(dashboard, game.DashboardVisible ? "Dashboard: on" : "Dashboard: off",button))
                game.ToggleDashboard();
            if (GUI.Button(new Rect(560,572,150,50),"Resume",button)) game.TogglePause();
            if (GUI.Button(new Rect(725,572,150,50),"Info  (I / Y)",button)) game.Menu.ShowInfo();
            if (GUI.Button(new Rect(890,572,150,50),"Main menu",button)) ReturnToMenu();
        }

        float VolumeRow(float y, string label, float value)
        {
            Type(new Rect(560,y,166,38), label, 20, Color.white, false, TextAnchor.MiddleLeft);
            value = GUI.HorizontalSlider(new Rect(730,y+11,238,20), value, 0f, 1f);
            Type(new Rect(974,y,66,38), Mathf.RoundToInt(value * 100) + "%", 20,
                Color.white, false, TextAnchor.MiddleRight);
            return value;
        }

        void DrawPaceCard()
        {
            if (State == StageState.Racing && Traffic && Traffic.WarningActive)
                Type(new Rect(250,30,1100,40),
                    (Traffic.Overtaking ? "car behind" : "oncoming car") + " / passing on " + Traffic.PassingSide + " - " + Mathf.CeilToInt(Traffic.Gap) + " m",
                    30, new Color(1, .30f, .23f), true);
        }

        void DrawRestrictedZone()
        {
            float seconds = Mathf.Ceil(RestrictedSecondsRemaining * 10f - .001f) / 10f;
            Type(new Rect(1090, 422, 474, 56), $"RETURN TO ROAD   {seconds:0.0}s",
                28, new Color(1, .16f, .13f), true, TextAnchor.MiddleRight);
        }

        void Type(Rect rect,string value,int size,Color color,bool bold,TextAnchor alignment=TextAnchor.MiddleCenter)
        {
            small.fontSize=size; small.fontStyle=bold?FontStyle.Bold:FontStyle.Normal; small.alignment=alignment;
            small.normal.textColor=new Color(0,0,0,.9f); GUI.Label(new Rect(rect.x+1,rect.y+2,rect.width,rect.height),value,small);
            small.normal.textColor=color; GUI.Label(rect,value,small);
            small.fontSize=20; small.fontStyle=FontStyle.Normal; small.alignment=TextAnchor.MiddleCenter;
        }

        internal static string TimeString(float seconds)
        {
            int hundredths = Mathf.Max(0, Mathf.RoundToInt(seconds * 100f));
            return (hundredths / 6000).ToString("00") + ":" + ((hundredths / 100) % 60).ToString("00") + "." + (hundredths % 100).ToString("00");
        }
        void OnDestroy() { if (pixel) Destroy(pixel); if (font) Destroy(font); }
    }
}
