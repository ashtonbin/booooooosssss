using System.Collections.Generic;
using UnityEngine;

namespace Redline
{
    [DefaultExecutionOrder(-80)]
    public sealed class RallyStage : MonoBehaviour
    {
        public enum StageState { WaitingForThrottle, Racing, Tunnel, Finished, Caught, Crashed }
        struct PaceNote { public float Distance; public string Text; }
        readonly List<PaceNote> notes = new List<PaceNote>();
        public StageState State { get; private set; } = StageState.WaitingForThrottle;
        public bool HasStarted => State != StageState.WaitingForThrottle;
        public float Elapsed { get; private set; }
        public float ProgressDistance { get; private set; }
        public int CompletionPercent => State==StageState.Finished ? 100 : Mathf.Clamp(Mathf.FloorToInt(
            (State==StageState.Tunnel ? game.Car.GuidedDistance : ProgressDistance)/game.Track.Length*100),0,99);
        public bool LaughingEmojiLoaded => laughingEmoji != null;
        public float FogDistance { get; private set; } = -200;
        public float FogGap => routeDistance - FogDistance;
        public string CurrentNote { get; private set; } = "STRAIGHT";
        public float NoteDistance { get; private set; }
        public bool RestrictedActive { get; private set; }
        public float RestrictedSecondsRemaining { get; private set; } = 10;
        float ReturnTime => game.Track.IsGriefer ? 5 : 10;
        public float RestrictionThreshold => game && game.Track ? game.Track.roadHalfWidth + (game.Track.IsGriefer ? 6 : 12) : 19;
        public bool HazardWarningActive { get; private set; }
        public string HazardWarningText { get; private set; } = "";
        public float HazardWarningDistance { get; private set; }
        public string NextTurnText { get; private set; } = "STRAIGHT";
        public float NextTurnDistance { get; private set; }
        public RallyHazards Hazards { get; private set; }
        public GrieferTraffic Traffic { get; private set; }
        RedlineBootstrap game;
        float routeDistance, finishHold, fade, warningFlash, roadClearUntil;
        int warningIndex = -1;
        float crashTime;
        Texture2D pixel, laughingEmoji, vignette;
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
            Traffic = null;
            if (game.Track.IsGriefer)
            {
                Traffic = game.Track.gameObject.AddComponent<GrieferTraffic>();
                Traffic.Initialize(game.Track);
            }
            BuildNotes(); ResetStage();
        }

        public void ResetStage()
        {
            State = StageState.WaitingForThrottle; Elapsed = ProgressDistance = finishHold = fade = 0;
            routeDistance = game.Track.GetNearest(game.Car.transform.position).progress * game.Track.Length;
            FogDistance = game.Track.IsGriefer ? -56 : -90; CurrentNote = "STRAIGHT";
            RestrictedActive = HazardWarningActive = false;
            RestrictedSecondsRemaining = ReturnTime; warningIndex = -1; warningFlash = roadClearUntil = 0;
            game.Car.Visual.gameObject.SetActive(true);
            CrashBurst.ClearAll();
            if (Traffic) Traffic.ResetTraffic();
            game.Car.HoldForThrottle = game.IsRally;
            if (game.Atmosphere) game.Atmosphere.SetFog(FogDistance, game.IsRally);
            UpdateNote();
        }

        public void Restart() { game.StartRally(game.Track.IsGriefer); }
        public void ReturnToMenu() { game.ReturnToMenu(); }
        public void RecoverCar()
        {
            if (State == StageState.Finished || State == StageState.Caught || State == StageState.Crashed) { Restart(); return; }
            if (game.Car.IsMudSpinning) return;
            var safe = game.Track.GetAtDistance(Mathf.Max(0, ProgressDistance-12));
            game.Car.ResetToStart();
            game.Car.Teleport(safe.point,Mathf.Atan2(safe.tangent.y,safe.tangent.x)*Mathf.Rad2Deg-90);
            game.Car.HoldForThrottle = State == StageState.WaitingForThrottle;
            game.View.transform.position = game.Car.RenderPosition + new Vector3(0,0,-10);
            RestrictedActive = false; RestrictedSecondsRemaining = ReturnTime;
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
                if (game.Car.IsMudSpinning)
                {
                    if (game.Car.MudSpinFinished) Crash();
                    return;
                }
                if(game.Car.LastHazardImpact>0)
                {
                    Crash();
                    return;
                }
                var surface = game.Track.GetNearest(game.Car.transform.position);
                if (surface.distance > RestrictionThreshold) RestrictedActive = true;
                else if (surface.distance <= game.Track.roadHalfWidth + game.Track.sidewalkWidth)
                { RestrictedActive = false; RestrictedSecondsRemaining = ReturnTime; }
                if (RestrictedActive)
                {
                    RestrictedSecondsRemaining = Mathf.Max(0,RestrictedSecondsRemaining - dt);
                    if (RestrictedSecondsRemaining <= 0)
                    {
                        if (game.Track.IsGriefer)
                        {
                            Crash();
                            return;
                        }
                        RecoverCar();
                        surface = game.Track.GetNearest(game.Car.transform.position);
                    }
                }
                float distance = surface.progress * game.Track.Length;
                if (surface.distance < game.Track.roadHalfWidth + 7 && Mathf.Abs(distance - routeDistance) < 130)
                {
                    routeDistance = distance;
                    ProgressDistance = Mathf.Max(ProgressDistance, distance);
                }
                float fogSpeed = 2f * (12f + Mathf.Min(.8f, Elapsed / 180) + Mathf.Clamp((FogGap - 35) * .22f, 0, 11));
                if (game.Track.IsGriefer)
                {
                    float forwardSpeed = Vector2.Dot(game.Car.Velocity, surface.tangent);
                    float followSpeed = Mathf.Max(12.5f, forwardSpeed * .9f);
                    float catchUp = Mathf.Clamp((FogGap - 22) * .26f, 0, 20);
                    fogSpeed = Mathf.Min(followSpeed + catchUp, 72);
                }
                if (Traffic && Traffic.Step(routeDistance, game.Car.transform.position, game.Car.Velocity, surface, dt))
                {
                    Crash();
                    return;
                }
                FogDistance += fogSpeed * dt;
                game.Atmosphere.SetFog(FogDistance, true);
                UpdateNote();
                if (FogGap <= 6)
                {
                    State = StageState.Caught; game.Car.Running = false; game.Car.Engine.SetPaused(true);
                    if (Traffic) Traffic.StopTraffic();
                }
                else if (ProgressDistance > game.Track.Length - 85 && surface.distance < game.Track.roadHalfWidth + 3
                    && Vector2.Distance(game.Car.transform.position, Hazards.TunnelEntrance) < 24)
                {
                    State = StageState.Tunnel;
                    if (Traffic) Traffic.StopTraffic();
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

        void Crash()
        {
            CrashBurst.Create(game.Car.RenderPosition);
            if (Traffic) Traffic.StopTraffic();
            State = StageState.Crashed;
            crashTime = Time.unscaledTime;
            game.Car.Visual.gameObject.SetActive(false);
            game.Car.Running = false;
            game.Car.Engine.SetPaused(true);
        }

        void Update()
        {
            bool ended = State == StageState.Finished || State == StageState.Caught || State == StageState.Crashed;
            bool showEnd = State!=StageState.Crashed || Time.unscaledTime-crashTime>1.4f;
            fade = Mathf.MoveTowards(fade, ended&&showEnd ? 1 : 0, Time.unscaledDeltaTime * (State==StageState.Crashed?.6f:1.8f));
            warningFlash = Mathf.MoveTowards(warningFlash,0,Time.unscaledDeltaTime*1.6f);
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
            UpdateHazardWarning(lookAhead);
            NextTurnText = "KEEP STRAIGHT"; NextTurnDistance = Mathf.Max(0,game.Track.Length-routeDistance);
            foreach (var turn in notes)
            {
                if (turn.Distance < routeDistance-15 || !(turn.Text.StartsWith("HAIRPIN") || turn.Text.StartsWith("SHARP")
                    || turn.Text.StartsWith("LONG") || turn.Text.StartsWith("MEDIUM"))) continue;
                NextTurnText = turn.Text; NextTurnDistance = Mathf.Max(0,turn.Distance-routeDistance); break;
            }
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

        void UpdateHazardWarning(float range)
        {
            int next = -1;
            if (Hazards)
                for (int i=0;i<Hazards.HazardCount;i++)
                {
                    float distance = Hazards.HazardDistances[i] - routeDistance;
                    if (distance < -22) continue;
                    if (distance <= range) next = i;
                    break;
                }
            if (next != warningIndex)
            {
                if (next >= 0) warningFlash = 1;
                else if (warningIndex >= 0) roadClearUntil = Time.unscaledTime + .9f;
                warningIndex = next;
            }
            HazardWarningActive = next >= 0;
            HazardWarningText = next >= 0 ? Hazards.HazardLabels[next] : "";
            HazardWarningDistance = next >= 0 ? Mathf.Max(0,Hazards.HazardDistances[next]-routeDistance) : 0;
        }

        void PrepareGui()
        {
            if (pixel) return;
            pixel = new Texture2D(1,1); pixel.SetPixel(0,0,Color.white); pixel.Apply();
            laughingEmoji = Resources.Load<Texture2D>("LaughingEmoji");
            font = Font.CreateDynamicFontFromOSFont(new[] { "Arial", "Liberation Sans" },28);
            text = new GUIStyle(GUI.skin.label) { font = font, fontSize = 34, fontStyle=FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter, padding = new RectOffset(), margin = new RectOffset() };
            text.normal.textColor = new Color(.94f,.94f,.89f);
            small = new GUIStyle(text) { fontSize = 20, fontStyle=FontStyle.Normal };
            button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 21 };
        }

        void OnGUI()
        {
            if (!game || !game.Started || (!game.IsRally && !game.Paused)) return;
            PrepareGui();
            Color oldColor = GUI.color; Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.identity;
            if (!game.Paused && State == StageState.Racing && FogGap < 21 && game.GetComponent<RoadEntity>().IsGrieferActive)
                DrawGrieferVignette();
            float scale = Mathf.Min(Screen.width/1600f,Screen.height/900f);
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width-1600*scale)*.5f,(Screen.height-900*scale)*.5f),Quaternion.identity,Vector3.one*scale);
            if (game.Paused)
            {
                GUI.color = new Color(.025f,.035f,.047f,.92f); GUI.DrawTexture(new Rect(540,300,520,274),pixel);
                GUI.color = Color.white; GUI.Label(new Rect(550,320,500,50),"PAUSED",text);
                if (GUI.Button(new Rect(580,410,200,50),"Resume",button)) game.TogglePause();
                if (GUI.Button(new Rect(820,410,200,50),"Main menu",button)) ReturnToMenu();
                string dashboard = game.DashboardVisible ? "Dashboard: on" : "Dashboard: off";
                if (GUI.Button(new Rect(650,480,300,48),dashboard,button)) game.ToggleDashboard();
            }
            else if (State==StageState.Crashed && Time.unscaledTime-crashTime<1.4f) { }
            else if (State == StageState.Finished || State == StageState.Caught || State == StageState.Crashed)
            {
                GUI.color = new Color(.025f,.031f,.038f,fade*.96f);
                GUI.DrawTexture(new Rect(-1600,-900,4800,2700),pixel); GUI.color=Color.white;
                if(State!=StageState.Finished && laughingEmoji)
                    GUI.DrawTexture(new Rect(720,145,160,160),laughingEmoji,ScaleMode.ScaleToFit,true);
                string result = State == StageState.Finished ? "STAGE COMPLETE" : State == StageState.Crashed ? "YOU CRASHED"
                    : game.Track.IsGriefer ? "GRIEFER CAUGHT YOU" : game.GetComponent<RoadEntity>().IsGrieferActive ? "IT CAUGHT YOU" : "JOEY CAUGHT YOU";
                GUI.Label(new Rect(400,320,800,56), result, text);
                GUI.Label(new Rect(500,380,600,32),TimeString(Elapsed),small);
                if (GUI.Button(new Rect(570,455,210,50),"Retry",button)) Restart();
                if (GUI.Button(new Rect(820,455,210,50),"Main menu",button)) ReturnToMenu();
            }
            else
            {
                DrawPaceCard();
                if (RestrictedActive && State == StageState.Racing) DrawRestrictedZone();
            }
            if(game.IsRally && (State!=StageState.Crashed || Time.unscaledTime-crashTime>=1.4f))
                Type(new Rect(30,20,200,76),CompletionPercent+"%",54,Color.white,true,TextAnchor.MiddleLeft);
            GUI.matrix=oldMatrix; GUI.color=oldColor;
        }

        void DrawGrieferVignette()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!vignette)
            {
                const int size = 128;
                vignette = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                var colors = new Color[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        var point = new Vector2(x + .5f, y + .5f) * (2f / size) - Vector2.one;
                        float edge = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.56f, 1.18f, point.magnitude));
                        colors[y * size + x] = new Color(.23f, .005f, .014f, edge);
                    }
                vignette.SetPixels(colors);
                vignette.Apply();
            }
            float strength = Mathf.SmoothStep(0, .83f, Mathf.InverseLerp(21, 7, FogGap));
            Color previous = GUI.color;
            GUI.color = new Color(1, 1, 1, strength);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), vignette);
            GUI.color = previous;
        }

        void DrawPaceCard()
        {
            string instruction=State==StageState.WaitingForThrottle ? "press the gas to start" : State==StageState.Tunnel ? "tunnel - you're safe" : HazardWarningActive ? HazardWarningText.ToLower()+" - "+Mathf.CeilToInt(HazardWarningDistance)+" m" : CurrentNote.ToLower()+" - "+Mathf.CeilToInt(NoteDistance)+" m";
            bool trafficWarning = State == StageState.Racing && Traffic && Traffic.WarningActive;
            if (trafficWarning)
                instruction = "oncoming car / keep " + Traffic.EscapeSide + " - " + Mathf.CeilToInt(Traffic.Gap) + " m";
            Type(new Rect(250,30,1100,40), instruction, trafficWarning ? 30 : 25,
                trafficWarning ? new Color(1, .30f, .23f) : Color.white, trafficWarning);
            if(State==StageState.Racing)
            {
                float danger=Mathf.InverseLerp(100,8,FogGap);
                float shake=danger*danger*1.5f;
                Color color=Color.Lerp(new Color(.9f,.9f,.9f),new Color(1,.05f,.02f),danger);
                Type(new Rect(1150+Mathf.Sin(Time.unscaledTime*47)*shake,82+Mathf.Sin(Time.unscaledTime*61)*shake,410,30),"entity: "+Mathf.Max(0,Mathf.RoundToInt(FogGap))+" m",19,color,false);
            }
        }

        void DrawRestrictedZone()
        {
            float pulse = .5f+.5f*Mathf.Sin(Time.unscaledTime*8);
            Color red = new Color(1,.12f,.095f,.74f+.26f*pulse);
            Fill(new Rect(535,215,530,195),new Color(.09f,.012f,.016f,.82f));
            Fill(new Rect(535,215,530,4),red); Fill(new Rect(535,406,530,4),red);
            Type(new Rect(550,225,500,39),"RESTRICTED ZONE",34,red,true);
            Type(new Rect(550,266,500,32),"RETURN TO THE ROAD",25,Color.white,true);
            Type(new Rect(550,299,500,81),Mathf.CeilToInt(RestrictedSecondsRemaining).ToString(),74,red,true);
            Type(new Rect(550,380,500,24),game.Track.IsGriefer ? "RETURN BEFORE ZERO" : "Automatic recovery when the countdown expires",17,new Color(.94f,.78f,.78f),false);
            float edgeAlpha=.025f+.045f*pulse;
            Fill(new Rect(0,0,12,900),new Color(1,0,0,edgeAlpha*4));
            Fill(new Rect(1588,0,12,900),new Color(1,0,0,edgeAlpha*4));
        }

        void Fill(Rect rect,Color color) { GUI.color=color; GUI.DrawTexture(rect,pixel); GUI.color=Color.white; }
        void Type(Rect rect,string value,int size,Color color,bool bold,TextAnchor alignment=TextAnchor.MiddleCenter)
        {
            small.fontSize=size; small.fontStyle=bold?FontStyle.Bold:FontStyle.Normal; small.alignment=alignment;
            small.normal.textColor=new Color(0,0,0,.9f); GUI.Label(new Rect(rect.x+1,rect.y+2,rect.width,rect.height),value,small);
            small.normal.textColor=color; GUI.Label(rect,value,small);
            small.fontSize=20; small.fontStyle=FontStyle.Normal; small.alignment=TextAnchor.MiddleCenter;
        }

        static string TimeString(float seconds) => Mathf.FloorToInt(seconds/60).ToString("00") + ":" + (seconds%60).ToString("00.0");
        void OnDestroy() { if (pixel) Destroy(pixel); if (vignette) Destroy(vignette); if (font) Destroy(font); }
    }
}
