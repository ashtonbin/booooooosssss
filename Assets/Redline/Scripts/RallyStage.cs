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
        public bool RestrictedActive { get; private set; }
        public float RestrictedSecondsRemaining { get; private set; } = 10;
        public float RestrictionThreshold => game && game.Track ? game.Track.roadHalfWidth + 12 : 19;
        public bool HazardWarningActive { get; private set; }
        public string HazardWarningText { get; private set; } = "";
        public float HazardWarningDistance { get; private set; }
        public string NextTurnText { get; private set; } = "STRAIGHT";
        public float NextTurnDistance { get; private set; }
        public RallyHazards Hazards { get; private set; }
        RedlineBootstrap game;
        float routeDistance, finishHold, fade, warningFlash, roadClearUntil;
        int warningIndex = -1;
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
            FogDistance = -90; CurrentNote = "STRAIGHT";
            RestrictedActive = HazardWarningActive = false;
            RestrictedSecondsRemaining = 10; warningIndex = -1; warningFlash = roadClearUntil = 0;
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
            RestrictedActive = false; RestrictedSecondsRemaining = 10;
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
                if (surface.distance > RestrictionThreshold) RestrictedActive = true;
                else if (surface.distance <= game.Track.roadHalfWidth + game.Track.sidewalkWidth)
                { RestrictedActive = false; RestrictedSecondsRemaining = 10; }
                if (RestrictedActive)
                {
                    RestrictedSecondsRemaining = Mathf.Max(0,RestrictedSecondsRemaining - dt);
                    if (RestrictedSecondsRemaining <= 0)
                    {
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
                float fogSpeed = 12f + Mathf.Min(.8f, Elapsed / 180) + Mathf.Clamp((FogGap - 35) * .22f, 0, 11);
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
            font = Font.CreateDynamicFontFromOSFont(new[] { "Arial", "Liberation Sans" },28);
            text = new GUIStyle(GUI.skin.label) { font = font, fontSize = 34, fontStyle=FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter, padding = new RectOffset(), margin = new RectOffset() };
            text.normal.textColor = new Color(.94f,.94f,.89f);
            small = new GUIStyle(text) { fontSize = 20, fontStyle=FontStyle.Normal };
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
                GUI.Label(new Rect(400,320,800,56),State == StageState.Finished ? "STAGE COMPLETE" : "IT CAUGHT YOU",text);
                GUI.Label(new Rect(500,380,600,32),TimeString(Elapsed),small);
                if (GUI.Button(new Rect(570,455,210,50),"Retry",button)) Restart();
                if (GUI.Button(new Rect(820,455,210,50),"Main menu",button)) ReturnToMenu();
            }
            else
            {
                DrawPaceCard();
                if (RestrictedActive && State == StageState.Racing) DrawRestrictedZone();
                if (State == StageState.Racing && FogGap < 110)
                {
                    small.normal.textColor = new Color(1,.57f,.39f);
                    GUI.Label(new Rect(520,193,560,30),"IT'S RIGHT BEHIND YOU - KEEP MOVING",small);
                    small.normal.textColor = text.normal.textColor;
                }
            }
            GUI.matrix=oldMatrix; GUI.color=oldColor;
        }

        void DrawPaceCard()
        {
            bool racing = State == StageState.Racing;
            bool hazard = racing && HazardWarningActive;
            bool clear = racing && !hazard && Time.unscaledTime < roadClearUntil;
            Color accent = hazard ? (HazardWarningDistance < 45 ? new Color(1,.31f,.16f) : new Color(1,.72f,.20f)) :
                clear ? new Color(.46f,.86f,.62f) : new Color(.83f,.87f,.80f);
            if (hazard) accent = Color.Lerp(accent,Color.white,warningFlash*.35f);
            Fill(new Rect(350,25,900,136),new Color(.018f,.024f,.031f,.93f));
            Fill(new Rect(350,25,7,136),accent);
            Fill(new Rect(376,45,86,86),new Color(accent.r,accent.g,accent.b,.14f));
            string icon = hazard ? "!" : State == StageState.WaitingForThrottle ? ">" :
                CurrentNote.Contains("HAIRPIN") ? "U" : CurrentNote.Contains("LEFT") ? "L" : CurrentNote.Contains("RIGHT") ? "R" : ">";
            Type(new Rect(376,40,86,91),icon,64,accent,true);
            string heading = hazard ? "OBSTACLES ON ROAD" : clear ? "ROAD CLEAR" :
                State == StageState.WaitingForThrottle ? "PRESS THE GAS TO START" :
                State == StageState.Tunnel ? "TUNNEL - YOU'RE SAFE" : CurrentNote;
            Type(new Rect(488,39,610,45),heading,32,Color.white,true,TextAnchor.MiddleLeft);
            string instruction = hazard ? HazardWarningText.Replace(" / ","  -  ") :
                State == StageState.WaitingForThrottle ? "W / Up arrow / Right trigger" :
                State == StageState.Tunnel ? "Automatic drive into shelter" :
                clear ? "Look ahead for the next turn" : NextTurnDistance <= 15 ? "TURN NOW" : "Brake before the corner";
            Type(new Rect(488,88,610,37),instruction,24,accent,false,TextAnchor.MiddleLeft);
            if (racing)
            {
                float distance = hazard ? HazardWarningDistance : NoteDistance;
                Type(new Rect(1092,42,137,44),distance < 12 ? "NOW" : (Mathf.CeilToInt(distance/10)*10)+" m",29,accent,true);
                Type(new Rect(1094,89,133,29),hazard && distance<65 ? "SLOW DOWN" : "AHEAD",16,accent,true);
                float fill = 1-Mathf.Clamp01(distance/Mathf.Clamp(game.Car.SpeedMph*1.3f+110,160,330));
                Fill(new Rect(488,141,740,3),new Color(1,1,1,.13f));
                Fill(new Rect(488,141,740*fill,3),accent);
            }
            string secondary = State == StageState.WaitingForThrottle ? "Reach the tunnel before it catches you" :
                State == StageState.Tunnel ? "You're in shelter" :
                (hazard ? "NEXT: "+NextTurnText+"  /  "+(Mathf.CeilToInt(NextTurnDistance/10)*10)+" m     |     " : "")+
                TimeString(Elapsed)+"     |     "+Mathf.Max(0,(game.Track.Length-ProgressDistance)/1000).ToString("0.0")+" km to tunnel";
            Fill(new Rect(350,161,900,31),new Color(.018f,.024f,.031f,.82f));
            Type(new Rect(365,161,870,30),secondary,18,new Color(.84f,.88f,.89f),false);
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
            Type(new Rect(550,380,500,24),"Automatic recovery when the countdown expires",17,new Color(.94f,.78f,.78f),false);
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
        void OnDestroy() { if (pixel) Destroy(pixel); if (font) Destroy(font); }
    }
}
