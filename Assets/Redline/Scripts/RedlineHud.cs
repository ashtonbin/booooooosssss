using UnityEngine;

namespace Redline
{
    /// <summary>Optional live instrument cluster shared by all player vehicles.</summary>
    public sealed class RedlineHud : MonoBehaviour
    {
        public RedlineBootstrap Game;
        const float Width = 1000, Height = 340;
        static readonly Vector2 TachCenter = new Vector2(165, 170), SpeedCenter = new Vector2(824, 170);
        static readonly Color White = new Color(.92f, .96f, .96f), SoftWhite = new Color(.63f, .73f, .79f);
        static readonly Color Red = new Color(.94f, .135f, .10f), Cyan = new Color(.12f, .69f, 1f);
        Texture2D face, details, stroke, rpmMask;
        VehicleSpec badgeVehicle;
        string badgeMake, badgeModel;
        Material rpmMaterial;
        Font font;
        GUIStyle type;
        float shownRpm = 850, shownSpeed, logoOpacity;
        public float LogoOpacity => logoOpacity;
        public bool EmblemLoaded => !string.IsNullOrEmpty(badgeModel);
        public float RpmFillFraction => Mathf.Clamp01(shownRpm / 8000f);

        public Rect ScreenBounds
        {
            get
            {
                float scale = Mathf.Min(Screen.width / 1600f, Screen.height / 900f);
                float width = 620 * scale, height = width * Height / Width, margin = 20 * scale;
                return new Rect(margin, Screen.height - height - margin, width, height);
            }
        }

        void Prepare()
        {
            if (face) return;
            font = Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Arial", "Liberation Sans" }, 36);
            type = new GUIStyle(GUI.skin.label) { font = font, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(), margin = new RectOffset() };
            stroke = MakeNeedleTexture();
            face = BakeFace(false);
            details = BakeFace(true);
            rpmMask = BakeRpmMask();
            Shader fillShader = Resources.Load<Shader>("DashboardFill");
            if (fillShader) rpmMaterial = new Material(fillShader) { name = "Continuous red RPM fill" };
            else Debug.LogError("DashboardFill.shader is missing from Resources.");
        }

        void Update()
        {
            if (!Game || !Game.Car) return;
            if (badgeVehicle != Game.Car.Spec)
            {
                badgeVehicle = Game.Car.Spec;
                int split = badgeVehicle.Name.IndexOf(' ');
                badgeMake = split < 0 ? "" : badgeVehicle.Name.Substring(0, split);
                badgeModel = badgeVehicle.Name.Substring(split + 1);
                logoOpacity = 0;
            }
            float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 13);
            shownRpm = Mathf.Lerp(shownRpm, Game.Car.Rpm, blend);
            shownSpeed = Mathf.Lerp(shownSpeed, Game.Car.SpeedMph, blend);
            float goal = Mathf.InverseLerp(60, badgeVehicle.TopMph, Game.Car.SpeedMph) * .13f;
            logoOpacity = Mathf.Lerp(logoOpacity, goal, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 4));
        }

        void OnGUI()
        {
            if (!Game || !Game.Car || !Game.Started || !Game.DashboardVisible || Game.Paused || Event.current.type != EventType.Repaint) return;
            if (Game.Intro.Active || Game.Track.IsVoid) return;
            if (Game.IsRally && Game.Rally.State == RallyStage.StageState.Crashed) return;
            Prepare(); Rect bounds = ScreenBounds;
            Matrix4x4 previous = GUI.matrix; Color previousColor = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(bounds, face, ScaleMode.StretchToFill, true);
            if (rpmMaterial)
            {
                rpmMaterial.SetFloat("_Fill", RpmFillFraction);
                rpmMaterial.SetColor("_Color", new Color(.90f, .025f, .015f, .61f));
                Graphics.DrawTexture(bounds, rpmMask, rpmMaterial);
            }
            GUI.matrix = previous * Matrix4x4.TRS(new Vector3(bounds.x, bounds.y), Quaternion.identity, Vector3.one * (bounds.width / Width));
            if (EmblemLoaded && logoOpacity > .0001f)
            {
                Color badge = new Color(1f, .035f, .02f, logoOpacity);
                Label(new Rect(126, 113, 179, 26), badgeMake, 20, badge);
                Label(new Rect(126, 138, 179, 44), badgeModel, 40, badge);
            }
            // The fill and badge sit behind all ticks, pointers and white readouts.
            GUI.DrawTexture(new Rect(0, 0, Width, Height), details, ScaleMode.StretchToFill, true);
            DrawTachometer(); DrawSpeedometer(); DrawAuxiliaryGauges(); DrawLowerStrip();
            GUI.matrix = previous; GUI.color = previousColor;
        }

        void DrawTachometer()
        {
            for (int number = 0; number <= 8; number++)
            {
                Vector2 p = TachPoint(number, 110);
                Label(new Rect(p.x - 25, p.y - 24, 50, 48), number.ToString(), 35, White);
            }
            Label(new Rect(115, 238, 190, 28), "RPM x 1000", 23, SoftWhite);
            Label(new Rect(169, 190, 156, 45), (Mathf.RoundToInt(shownRpm / 10) * 10).ToString(), 37, White);
            float revs = Mathf.Clamp(shownRpm / 1000, 0, 8);
            Vector2 inner = TachPoint(revs, 123), outer = TachPoint(revs, 146);
            LiveLine(inner, outer, 7, new Color(.55f, .82f, 1, .15f)); LiveLine(inner, outer, 3.6f, White);
            LiveLine(TachPoint(revs, 120), TachPoint(revs, 130), 6, White);
        }

        void DrawSpeedometer()
        {
            int[] numbers = { 0, 20, 40, 60, 80, 100, 130, 160, 190, 220 };
            foreach (int number in numbers)
            {
                Vector2 p = OnCircle(SpeedCenter, 110, SpeedAngle(number));
                Label(new Rect(p.x - 30, p.y - 22, 60, 44), number.ToString(), 29, White);
            }
            Label(new Rect(761, 101, 126, 31), "MPH", 28, White);
            Label(new Rect(747, 125, 154, 94), Mathf.RoundToInt(shownSpeed).ToString(), 87, White);
            Label(new Rect(775, 217, 98, 26), Game.Car.ForwardSpeed < -.5f ? "REVERSE" : "D" + Game.Car.Gear, 24, SoftWhite);
            float angle = SpeedAngle(shownSpeed);
            Vector2 a = OnCircle(SpeedCenter, 117, angle), b = OnCircle(SpeedCenter, 145, angle);
            LiveLine(a, b, 9, new Color(.60f, .81f, 1, .12f)); LiveLine(a, b, 4.6f, White);
        }

        void DrawAuxiliaryGauges()
        {
            Label(new Rect(320, 234, 88, 27), "OIL  F", 20, SoftWhite);
            Label(new Rect(435, 234, 94, 27), "COOLANT", 20, SoftWhite);
            Label(new Rect(551, 234, 98, 27), "BOOST PSI", 20, SoftWhite);
            Label(new Rect(318, 211, 27, 21), "100", 16, SoftWhite); Label(new Rect(386, 211, 29, 21), "350", 16, SoftWhite);
            Label(new Rect(436, 211, 26, 21), "0", 16, SoftWhite); Label(new Rect(504, 211, 28, 21), "240", 16, SoftWhite);
            Label(new Rect(548, 211, 37, 21), "-30", 16, SoftWhite); Label(new Rect(621, 211, 27, 21), "30", 16, SoftWhite);
        }

        void DrawLowerStrip()
        {
            Label(new Rect(300, 282, 75, 27), Mathf.RoundToInt(shownRpm).ToString("N0"), 23, White);
            Label(new Rect(376, 285, 54, 24), "RPM", 18, SoftWhite);
            string[] modes = { "P", "R", "N", "D", "M" };
            string selected = !Game.Started || Game.Paused ? "P" : Game.Car.ForwardSpeed < -.5f ? "R" : "D";
            for (int i = 0; i < modes.Length; i++) Label(new Rect(456 + i * 30, 280, 30, 31), modes[i], 26, modes[i] == selected ? White : new Color(.35f, .44f, .49f));
            if (Game.Paused) Label(new Rect(630, 284, 88, 26), "PAUSED", 19, new Color(1, .32f, .18f));
            else if (Game.Car.Brake > .05f || Game.Car.Handbrake) Label(new Rect(629, 283, 91, 26), "BRAKE", 19, new Color(1, .31f, .12f));
            else if (Game.Muted) Label(new Rect(635, 284, 78, 25), "MUTED", 18, SoftWhite);
        }

        void Label(Rect rect, string value, int size, Color color)
        {
            type.fontSize = size; type.normal.textColor = color; GUI.Label(rect, value, type);
        }
        void LiveLine(Vector2 a, Vector2 b, float thickness, Color color)
        {
            Matrix4x4 previous = GUI.matrix; Color old = GUI.color;
            float angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
            GUI.matrix = previous * Matrix4x4.TRS(new Vector3(a.x, a.y, 0), Quaternion.Euler(0, 0, angle), Vector3.one);
            GUI.color = color;
            GUI.DrawTexture(new Rect(0, -thickness * .5f, Vector2.Distance(a, b), thickness), stroke);
            GUI.color = old; GUI.matrix = previous;
        }
        static Vector2 Direction(float angle) => new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
        static Vector2 OnCircle(Vector2 center, float radius, float angle) => center + Direction(angle) * radius;
        static float SpeedAngle(float mph) => 135 + (mph <= 100 ? mph / 20 : 5 + (mph - 100) / 30) * 30;
        static Vector2 TachPoint(float thousands, float radius)
        {
            if (thousands <= 3) return OnCircle(TachCenter, radius, 135 + thousands * 45);
            return new Vector2(Mathf.Lerp(165, 665, (thousands - 3) / 5), TachCenter.y - radius);
        }

        static Texture2D MakeNeedleTexture()
        {
            const int w = 128, h = 32;
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Vector2 p = new Vector2(Mathf.Abs(x + .5f - w * .5f) - (w * .5f - h * .5f), y + .5f - h * .5f);
                float distance = new Vector2(Mathf.Max(p.x, 0), p.y).magnitude - (h * .5f - 2);
                byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(.5f - distance) * 255);
                pixels[y * w + x] = new Color32(255, 255, 255, alpha);
            }
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, true) {
                name = "Smooth instrument needle", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp
            };
            texture.SetPixels32(pixels); texture.Apply(true, true); return texture;
        }

        static Texture2D BakeRpmMask()
        {
            const int density = 2, width = 2000, height = 680;
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float px = (x + .5f) / density, py = (y + .5f) / density;
                float coverage = 0, progress = 1;
                if (px < TachCenter.x)
                {
                    Vector2 delta = new Vector2(px, py) - TachCenter;
                    float radius = delta.magnitude;
                    float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
                    if (angle < 0) angle += 360;
                    float angularEdge = Mathf.Min(angle - 135, 270 - angle) * Mathf.Deg2Rad * radius;
                    coverage = Mathf.Clamp01((radius - 80) * density + .5f) *
                        Mathf.Clamp01((144 - radius) * density + .5f) * Mathf.Clamp01(angularEdge * density + .5f);
                    progress = Mathf.Clamp01((angle - 135) / (45 * 8));
                }
                else if (px <= 665.5f)
                {
                    coverage = Mathf.Clamp01((py - 26) * density + .5f) *
                        Mathf.Clamp01((90 - py) * density + .5f) * Mathf.Clamp01((665 - px) * density + .5f);
                    progress = Mathf.Clamp01((3 + (px - 165) / 100) / 8);
                }
                if (coverage > 0) pixels[(height - 1 - y) * width + x] = new Color(progress * coverage, 0, 0, coverage);
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBAHalf, true, true) {
                name = "Supersampled RPM path mask", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp
            };
            texture.SetPixels(pixels); texture.Apply(true, true); return texture;
        }

        static Texture2D BakeFace(bool detailsOnly)
        {
            var c = new InstrumentCanvas(1000, 340, 2);
            if (!detailsOnly) { c.Face(); return c.Texture(); }
            for (int layer = 0; layer < 3; layer++)
            {
                float thickness = 9 - layer * 3; Color color = layer == 2 ? Red : new Color(1, .12f, .075f, .11f);
                c.Arc(TachCenter, 151, 135, 270, thickness, color); c.Line(new Vector2(165, 19), new Vector2(824, 19), thickness, color);
                c.Arc(SpeedCenter, 151, 135, 405, thickness, color); c.Arc(TachCenter, 76, 135, 270, thickness, color);
                c.Line(new Vector2(165, 94), new Vector2(662, 94), thickness, color); c.Arc(SpeedCenter, 78, 0, 360, thickness, color);
            }
            c.Line(new Vector2(281, 278), new Vector2(677, 278), 2.3f, Red);
            int redlineTick = Mathf.RoundToInt(RedeyeCar.RedlineRpm / 100);
            for (int tick = 0; tick <= 80; tick++)
            {
                float value = tick / 10f; bool major = tick % 10 == 0, half = tick % 5 == 0;
                Color color = tick >= redlineTick ? new Color(1, .28f, .12f) : new Color(.82f, .91f, .94f, major ? 1 : .74f);
                c.Line(TachPoint(value, 143), TachPoint(value, major ? 126 : half ? 132 : 136), major ? 2.6f : 1.5f, color);
            }
            for (int tick = redlineTick; tick <= 80; tick += 2) c.Line(TachPoint(tick / 10f, 118), TachPoint(tick / 10f, 142), 3.1f, new Color(1, .19f, .07f, .90f));
            for (int tick = 0; tick <= 44; tick++)
            {
                float mph = tick * 5, angle = SpeedAngle(mph); bool major = mph <= 100 ? tick % 4 == 0 : (mph - 100) % 30 == 0;
                c.Line(OnCircle(SpeedCenter, 142, angle), OnCircle(SpeedCenter, major ? 124 : 133, angle), major ? 2.9f : 1.6f, new Color(.85f, .93f, .95f, major ? 1 : .83f));
            }
            Vector2[] small = { new Vector2(364, 181), new Vector2(482, 181), new Vector2(600, 181) };
            foreach (Vector2 center in small)
            {
                c.Disc(center, 52, new Color(.045f, .078f, .11f)); c.Arc(center, 51, 0, 360, 1.6f, new Color(.62f, .72f, .71f, .85f));
                c.Arc(center, 46, 135, 252, 5.4f, new Color(.025f, .31f, .67f)); c.Arc(center, 45, 135, 224, 2.2f, Cyan);
                for (int i = 0; i <= 18; i++)
                {
                    float a = 135 + i * 15;
                    c.Line(OnCircle(center, 46, a), OnCircle(center, i % 3 == 0 ? 37 : 41, a), i % 3 == 0 ? 1.8f : 1.1f, i > 15 ? new Color(1, .40f, .13f) : White);
                }
                c.Disc(center, 3.2f, White);
            }
            c.Polyline(new[] { new Vector2(352,171),new Vector2(349,185),new Vector2(369,185),new Vector2(378,175),new Vector2(367,173),new Vector2(352,171) },2,White);
            c.Line(new Vector2(356,168),new Vector2(367,168),2,White); c.Disc(new Vector2(379,187),2.4f,White);
            c.Line(new Vector2(480,169),new Vector2(480,184),3,White); c.Disc(new Vector2(480,185),4,White);
            for(int i=0;i<3;i++) c.Polyline(new[] { new Vector2(487,176+i*5),new Vector2(491,174+i*5),new Vector2(495,177+i*5),new Vector2(500,175+i*5) },1.7f,White);
            c.Polyline(new[] { new Vector2(583,174),new Vector2(613,174),new Vector2(617,179),new Vector2(613,187),new Vector2(584,187),new Vector2(581,180),new Vector2(583,174) },2,White);
            c.Arc(new Vector2(592,181),4.4f,0,360,1.6f,White); c.Arc(new Vector2(605,181),4.4f,0,360,1.6f,White);
            // These three instruments are intentionally static artwork.
            BakeSmallNeedle(c, new Vector2(364, 181), .54f);
            BakeSmallNeedle(c, new Vector2(482, 181), .51f);
            BakeSmallNeedle(c, new Vector2(600, 181), .37f);
            return c.Texture();
        }

        static void BakeSmallNeedle(InstrumentCanvas canvas, Vector2 center, float amount)
        {
            Vector2 direction = Direction(Mathf.Lerp(135, 405, amount));
            canvas.Line(center - direction * 5, center + direction * 32, 2.7f, White);
            canvas.Disc(center, 3, White);
        }

        public static string TimeText(float seconds)
        {
            if(seconds<=0)return "--:--.---";
            return string.Format("{0:00}:{1:00}.{2:000}",Mathf.FloorToInt(seconds/60),Mathf.FloorToInt(seconds)%60,Mathf.FloorToInt(seconds*1000)%1000);
        }
        void OnDestroy(){if(face)Destroy(face);if(details)Destroy(details);if(stroke)Destroy(stroke);if(rpmMask)Destroy(rpmMask);if(rpmMaterial)Destroy(rpmMaterial);if(font)Destroy(font);}

        sealed class InstrumentCanvas
        {
            readonly int width,height,density; readonly Color[] pixels;
            public InstrumentCanvas(int w,int h,int supersampling){density=supersampling;width=w*density;height=h*density;pixels=new Color[width*height];}
            void Blend(int x,int y,Color color,float coverage)
            {
                if(x<0||y<0||x>=width||y>=height||coverage<=0)return;
                int index=(height-1-y)*width+x; Color dst=pixels[index]; float a=color.a*Mathf.Clamp01(coverage),outAlpha=a+dst.a*(1-a);
                if(outAlpha<.00001f)return;
                pixels[index]=new Color((color.r*a+dst.r*dst.a*(1-a))/outAlpha,(color.g*a+dst.g*dst.a*(1-a))/outAlpha,(color.b*a+dst.b*dst.a*(1-a))/outAlpha,outAlpha);
            }
            public void Face()
            {
                for(int y=0;y<height;y++) for(int x=0;x<width;x++)
                {
                    float px=(x+.5f)/density,py=(y+.5f)/density,closestX=Mathf.Clamp(px,165,824);
                    float distance=new Vector2(px-closestX,py-170).magnitude,shadow=Mathf.Clamp01((163-distance)/10)*.62f;
                    if(shadow>0)Blend(x,y,new Color(.003f,.004f,.008f,shadow),1);
                    float face=Mathf.Clamp01((153-distance)*density);if(face<=0)continue;
                    float gradient=Mathf.Clamp01(1-Mathf.Abs(py-155)/185),glow=Mathf.Exp(-((px-400)*(px-400)/170000+(py-160)*(py-160)/17000));
                    float grain=(((x*13+y*37)&31)/31f-.5f)*.0025f;
                    Blend(x,y,new Color(.022f+gradient*.016f+grain,.038f+gradient*.029f+glow*.006f+grain,.064f+gradient*.062f+glow*.017f+grain,.985f),face);
                }
            }
            public void Line(Vector2 a,Vector2 b,float thickness,Color color)
            {
                float radius=thickness*.5f;
                int minX=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.x,b.x)-radius-1)*density)),maxX=Mathf.Min(width-1,Mathf.CeilToInt((Mathf.Max(a.x,b.x)+radius+1)*density));
                int minY=Mathf.Max(0,Mathf.FloorToInt((Mathf.Min(a.y,b.y)-radius-1)*density)),maxY=Mathf.Min(height-1,Mathf.CeilToInt((Mathf.Max(a.y,b.y)+radius+1)*density));
                Vector2 delta=b-a;float length2=delta.sqrMagnitude;
                for(int y=minY;y<=maxY;y++)for(int x=minX;x<=maxX;x++)
                {
                    Vector2 p=new Vector2((x+.5f)/density,(y+.5f)/density);float t=length2<.00001f?0:Mathf.Clamp01(Vector2.Dot(p-a,delta)/length2);
                    Blend(x,y,color,(radius-Vector2.Distance(p,a+delta*t))*density+.5f);
                }
            }
            public void Polyline(Vector2[] points,float thickness,Color color){for(int i=1;i<points.Length;i++)Line(points[i-1],points[i],thickness,color);}
            public void Arc(Vector2 center,float radius,float start,float end,float thickness,Color color)
            {
                int count=Mathf.Max(2,Mathf.CeilToInt(Mathf.Abs(end-start)*radius/120));Vector2 previous=OnCircle(center,radius,start);
                for(int i=1;i<=count;i++){Vector2 next=OnCircle(center,radius,Mathf.Lerp(start,end,i/(float)count));Line(previous,next,thickness,color);previous=next;}
            }
            public void Disc(Vector2 center,float radius,Color color)
            {
                int minX=Mathf.Max(0,Mathf.FloorToInt((center.x-radius-1)*density)),maxX=Mathf.Min(width-1,Mathf.CeilToInt((center.x+radius+1)*density));
                int minY=Mathf.Max(0,Mathf.FloorToInt((center.y-radius-1)*density)),maxY=Mathf.Min(height-1,Mathf.CeilToInt((center.y+radius+1)*density));
                for(int y=minY;y<=maxY;y++)for(int x=minX;x<=maxX;x++)Blend(x,y,color,(radius-Vector2.Distance(new Vector2((x+.5f)/density,(y+.5f)/density),center))*density+.5f);
            }
            public Texture2D Texture()
            {
                var result=new Texture2D(width,height,TextureFormat.RGBA32,true){name="Digital instrument cluster",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,anisoLevel=2};
                result.SetPixels(pixels);result.Apply(true,true);return result;
            }
        }
    }
}
