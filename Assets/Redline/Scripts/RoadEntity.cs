// Archive of the original pursuit component. No runtime or Inspector dependencies.
// The companion callbacks and shader are preserved in the pre-storm project checkpoint.
#if false
using UnityEngine;

namespace Redline
{
    [DefaultExecutionOrder(110)]
    public sealed class RoadEntity : MonoBehaviour
    {
        // Fixed poses, including brief holds, give Griefer hard cuts instead of a smooth wobble.
        static readonly (Vector2 offset, float angle, float scale)[] GrieferPoses =
        {
            (new Vector2(-1.4f, .5f), -9, 1),
            (new Vector2(2.2f, -.9f), 12, 1.13f),
            (new Vector2(-2.5f, -1.2f), -15, .94f),
            (new Vector2(.3f, 1.8f), 4, 1.04f),
            (new Vector2(.3f, 1.8f), 4, 1.04f),
            (new Vector2(1.7f, .7f), -6, 1.17f),
            (new Vector2(-1.8f, 1.3f), 13, 1),
            (new Vector2(.7f, -2), -11, 1.08f),
            (Vector2.zero, 0, .98f),
            (Vector2.zero, 0, .98f)
        };

        RedlineBootstrap game;
        Material material;
        GameObject face;
        GameObject mist;
        GameObject mistFront;
        Material mistMaterial;
        Material mistFrontMaterial;
        AudioSource presence, rattle;
        AudioClip rattleLoop;
        public float Proximity { get; private set; }
        public float PresenceVolume => presence ? presence.volume : 0;
        public bool ArtworkLoaded { get; private set; }
        public Vector2 WorldPosition { get; private set; }
        public int CurrentFrame { get; private set; }
        [SerializeField, Tooltip("Use Griefer, the original three-face monster.")]
        bool useOriginalArtwork;
        bool originalSelected;
        bool animatedGif;
        bool joeyArtwork;
        float joeyAspect=1;
        float[] frameEnds;
        float animationDuration;
        Vector4[] frameBounds;
        public void Initialize(RedlineBootstrap owner)
        {
            game=owner;
            face=GameObject.CreatePrimitive(PrimitiveType.Quad); face.name="Road-following entity";
            face.transform.SetParent(transform,false); Destroy(face.GetComponent<Collider>());
            var renderer=face.GetComponent<MeshRenderer>(); renderer.sortingOrder=25;
            presence=gameObject.AddComponent<AudioSource>();
            presence.loop=true;presence.spatialBlend=0;presence.volume=0;presence.playOnAwake=false;
            originalSelected = PlayerPrefs.GetInt("OriginalChaser", useOriginalArtwork ? 1 : 0) == 1;
            RefreshArtwork();
        }
        public bool UsesOriginalArtwork => originalSelected;
        public bool IsGrieferActive => useOriginalArtwork && game.Rally.ChaseEnabled;

        public void SelectOriginalArtwork(bool original)
        {
            if (originalSelected == original) return;
            originalSelected = original;
            PlayerPrefs.SetInt("OriginalChaser", original ? 1 : 0);
            PlayerPrefs.Save();
            RefreshArtwork();
        }

        public void RefreshArtwork()
        {
            if (game.Track.IsGriefer && !rattle) PrepareRattle();
            bool griefer = game.Track.IsGriefer || originalSelected;
            if (material && griefer == useOriginalArtwork) return;
            useOriginalArtwork = griefer;
            LoadArtwork();
            presence.Stop();
            presence.clip = Resources.Load<AudioClip>(griefer ? "EntityAudio/GrieferPresence" : "EntityAudio/Presence");
            presence.volume = 0;
            if (presence.clip) presence.Play();
        }

        void LoadArtwork()
        {
            animationDuration = 0;
            CurrentFrame = 0;
            string gifName = useOriginalArtwork ? "Griefer" : "A5Entity";
            Texture2D atlas = useOriginalArtwork ? null : Resources.Load<Texture2D>("Joey");
            joeyArtwork = atlas;
            if (joeyArtwork) joeyAspect = (float)atlas.width / atlas.height;
            else atlas = Resources.Load<Texture2D>(gifName + "Atlas");
            var timing = joeyArtwork ? null : Resources.Load<TextAsset>(gifName + "Timing");
            animatedGif = atlas && timing && !joeyArtwork;
            if(animatedGif)
            {
                var lines=timing.text.Trim().Split('\n'); frameEnds=new float[lines.Length];
                var bounds = useOriginalArtwork ? null : Resources.Load<TextAsset>("A5EntityBounds").text.Trim().Split('\n');
                frameBounds = bounds == null ? null : new Vector4[lines.Length];
                for(int i=0;i<lines.Length;i++)
                {
                    animationDuration+=float.Parse(lines[i],System.Globalization.CultureInfo.InvariantCulture);
                    frameEnds[i]=animationDuration;
                    if (bounds == null) continue;
                    var values=bounds[i].Split(',');
                    frameBounds[i]=new Vector4(float.Parse(values[0],System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(values[1],System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(values[2],System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(values[3],System.Globalization.CultureInfo.InvariantCulture));
                }
            }
            else if(!joeyArtwork)atlas=Resources.Load<Texture2D>("ChasingEntityAtlas");
            ArtworkLoaded=atlas;
            if(!atlas) { Debug.LogError("Chasing entity atlas is missing."); return; }
            if (material) Destroy(material);
            material=new Material(Resources.Load<Shader>(animatedGif||joeyArtwork?"A5Entity":"ChasingEntity")); material.mainTexture=atlas;
            if(joeyArtwork)material.SetFloat("_Columns",1);
            if (animatedGif && useOriginalArtwork) material.SetFloat("_Columns", 4);
            face.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (useOriginalArtwork && !mist)
            {
                var shader = Resources.Load<Shader>("EntityMist");
                mistMaterial = new Material(shader);
                mistFrontMaterial = new Material(shader);
                mistFrontMaterial.SetFloat("_Foreground", 1);
                mist = CreateGasLayer("Griefer gas", mistMaterial, 24);
                mistFront = CreateGasLayer("Griefer foreground tendrils", mistFrontMaterial, 26);
            }
            if (mist) mist.SetActive(false);
            if (mistFront) mistFront.SetActive(false);
        }

        GameObject CreateGasLayer(string layerName, Material gasMaterial, int sortingOrder)
        {
            var layer = GameObject.CreatePrimitive(PrimitiveType.Quad);
            layer.name = layerName;
            layer.transform.SetParent(transform, false);
            Destroy(layer.GetComponent<Collider>());
            var renderer = layer.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = gasMaterial;
            renderer.sortingOrder = sortingOrder;
            return layer;
        }

        void PrepareRattle()
        {
            const int sampleRate = 24000;
            const int samples = sampleRate * 4;
            var pcm = new float[samples];
            float low = 0, high = 0;
            // Repeat the same noise on the second pass so the filters are already warmed at the loop seam.
            for (int pass = 0; pass < 2; pass++)
            {
                uint noise = 0xe154a623;
                for (int i = 0; i < samples; i++)
                {
                    noise ^= noise << 13;
                    noise ^= noise >> 17;
                    noise ^= noise << 5;
                    float sample = (noise & 65535) / 32767.5f - 1;
                    low += (sample - low) * .038f;
                    high += (sample - high) * .34f;
                    if (pass == 0) continue;
                    float phase = i * (2 * Mathf.PI / samples);
                    float flutter = .5f + .5f * Mathf.Sin(73 * phase + 1.7f * Mathf.Sin(11 * phase));
                    float shudder = .54f + .46f * Mathf.Sin(13 * phase + Mathf.Sin(7 * phase));
                    float metal = Mathf.Sin(1127 * phase + 2.1f * Mathf.Sin(167 * phase))
                        + .63f * Mathf.Sin(1873 * phase + 1.8f * Mathf.Sin(237 * phase));
                    float roughness = (high - low) * .94f + metal * .19f;
                    pcm[i] = (roughness * (.16f + .84f * flutter * flutter) * shudder) * .85f;
                }
            }
            rattleLoop = AudioClip.Create("Griefer close-range rattle", samples, 1, sampleRate, false);
            rattleLoop.SetData(pcm, 0);
            rattle = gameObject.AddComponent<AudioSource>();
            rattle.playOnAwake = false;
            rattle.loop = true;
            rattle.spatialBlend = 0;
            rattle.volume = 0;
            rattle.clip = rattleLoop;
            rattle.Play();
        }

        void UpdateChaseAudio(bool visible)
        {
            var rally = game.Rally;
            bool grieferStage = game.Track.IsGriefer;
            bool guidedEntry = grieferStage && rally.State == RallyStage.StageState.Tunnel;
            float tunnelDepth = 0;
            if (guidedEntry)
            {
                Vector2 tunnelForward = (rally.Hazards.TunnelEnd - rally.Hazards.TunnelEntrance).normalized;
                tunnelDepth = Vector2.Dot((Vector2)game.Car.RenderPosition - rally.Hazards.TunnelEntrance, tunnelForward);
            }
            // The assisted drive begins outside the portal. Keep the chase audible until the car crosses it.
            bool sheltered = guidedEntry && tunnelDepth >= 0;
            bool audible = visible && !game.Paused && !game.Muted;
            bool chasing = audible && (rally.State == RallyStage.StageState.Racing || (guidedEntry && !sheltered));
            float room = audible && sheltered ? Mathf.Lerp(.52f, 1, Mathf.InverseLerp(0, 7, tunnelDepth)) : 0;
            game.Car.Engine.SetTunnelAcoustics(room);

            float bassReach = Mathf.InverseLerp(150, 8, rally.FogGap);
            float level = useOriginalArtwork ? .65f + .34f * bassReach * bassReach : .11f + .21f * Proximity * Proximity;
            float teeth = grieferStage && chasing ? Mathf.SmoothStep(0, 1, Mathf.InverseLerp(43, 10, rally.FogGap)) : 0;
            float fade = visible ? 1 - Mathf.Exp(-Time.unscaledDeltaTime * (sheltered ? 25 : 5)) : 1;
            if (presence)
            {
                float goal = chasing ? level * (1 - .12f * teeth) * game.Master : 0;
                presence.volume = Mathf.Lerp(presence.volume, goal, fade);
            }
            if (rattle) rattle.volume = Mathf.Lerp(rattle.volume, .47f * teeth * game.Master, fade);
        }

        void LateUpdate()
        {
            if(!face || !material || !game.Rally) return;
            bool visible = game.Started && game.Rally.ChaseEnabled && game.Rally.HasStarted
                && game.Rally.State != RallyStage.StageState.Finished;
            face.SetActive(visible);
            if (mist) mist.SetActive(visible && useOriginalArtwork);
            if (mistFront) mistFront.SetActive(visible && useOriginalArtwork);
            Proximity=visible?Mathf.InverseLerp(100,8,game.Rally.FogGap):0;
            UpdateChaseAudio(visible);
            if (!visible)
            {
                if (game.Started && game.Rally.Void)
                {
                    var stage = game.Rally.Void;
                    float rumble = .052f * stage.Proximity * stage.Proximity + .047f * stage.ImpactPulse;
                    ShakeCamera(1, rumble * Mathf.Min(1, Time.deltaTime * 60));
                }
                return;
            }
            float distance=game.Rally.FogDistance;
            var road=game.Track.GetAtDistance(Mathf.Max(0,distance));
            WorldPosition=road.point+road.tangent*Mathf.Min(0,distance);
            if(animatedGif)
            {
                float clock = useOriginalArtwork ? game.Rally.Elapsed : Time.time;
                float playhead=Mathf.Repeat(clock,animationDuration);
                CurrentFrame=System.Array.BinarySearch(frameEnds,playhead);
                if(CurrentFrame<0)CurrentFrame=~CurrentFrame;
                CurrentFrame=Mathf.Min(CurrentFrame,frameEnds.Length-1);
                material.SetFloat("_Frame",CurrentFrame);
                if (frameBounds != null) material.SetVector("_ContentRect",frameBounds[CurrentFrame]);
            }
            else if(!joeyArtwork)
            {
            float t=Time.time*2.2f;
            CurrentFrame=Mathf.FloorToInt(t)%3;
            float phase=t-Mathf.Floor(t);
            material.SetFloat("_Frame",CurrentFrame); material.SetFloat("_NextFrame",(CurrentFrame+1)%3);
            material.SetFloat("_Mix",phase);
            material.SetFloat("_Clock",Time.time);
            }
            if (useOriginalArtwork)
            {
                float animationStep = game.Rally.Elapsed * 14;
                int poseIndex = Mathf.FloorToInt(animationStep) % GrieferPoses.Length;
                var pose = GrieferPoses[poseIndex];
                // Anchor the chase to its real road distance. Keep the face
                // and its existing jump cuts upright as the view banks.
                Quaternion view = game.Track.ForwardGriefer ? game.View.transform.rotation : Quaternion.identity;
                Vector2 snappedPosition = WorldPosition + (Vector2)(view * (Vector3)pose.offset);
                face.transform.position = new Vector3(snappedPosition.x, snappedPosition.y, -.30f);
                face.transform.localScale = new Vector3(17 * pose.scale, 17 * pose.scale, 1);
                face.transform.rotation = view * Quaternion.Euler(0, 0, pose.angle);
                mist.transform.rotation = mistFront.transform.rotation = view;
                float burst = Mathf.Exp(-3 * (animationStep - Mathf.Floor(animationStep)));
                float cloudSize = 40 * pose.scale + 5 * burst;
                mist.transform.position = new Vector3(WorldPosition.x, WorldPosition.y, -.28f);
                mist.transform.localScale = new Vector3(cloudSize, cloudSize, 1);
                mistFront.transform.position = new Vector3(snappedPosition.x, snappedPosition.y, -.32f);
                mistFront.transform.localScale = new Vector3(28 * pose.scale, 28 * pose.scale, 1);
                mistMaterial.SetFloat("_Clock", game.Rally.Elapsed);
                mistMaterial.SetFloat("_Burst", burst);
                mistFrontMaterial.SetFloat("_Clock", game.Rally.Elapsed);
                mistFrontMaterial.SetFloat("_Burst", burst);
            }
            else if (joeyArtwork)
            {
                face.transform.position = new Vector3(WorldPosition.x, WorldPosition.y, -.30f);
                float longest = Mathf.Max(joeyAspect, 1f);
                face.transform.localScale = new Vector3(17f * joeyAspect / longest, 17f / longest, 1f);
                face.transform.rotation = Quaternion.identity;
            }
            else
            {
                face.transform.position=new Vector3(WorldPosition.x,WorldPosition.y,-.30f);
                float size=17+Mathf.Sin(Time.time*11)*1.1f;
                Vector4 bounds=animatedGif?frameBounds[CurrentFrame]:new Vector4(0,0,joeyArtwork?joeyAspect:1,1);
                float longest=Mathf.Max(bounds.z,bounds.w);
                face.transform.localScale=new Vector3(size*bounds.z/longest*(1+.06f*Mathf.Sin(Time.time*17)),size*bounds.w/longest,1);
                face.transform.rotation=Quaternion.Euler(0,0,Mathf.Sin(Time.time*9)*7);
            }
            ShakeCamera(Proximity, .18f);
        }

        void ShakeCamera(float proximity, float strength)
        {
            if (proximity <= 0 || game.Paused || game.Overview || game.Rally.State != RallyStage.StageState.Racing) return;
            float amount = proximity * proximity * strength;
            game.View.transform.position += new Vector3(Mathf.Sin(Time.time*47) + .4f*Mathf.Sin(Time.time*79),
                Mathf.Sin(Time.time*53), 0) * amount;
        }
        void OnDestroy()
        {
            if (material) Destroy(material);
            if (face) Destroy(face);
            if (mistMaterial) Destroy(mistMaterial);
            if (mistFrontMaterial) Destroy(mistFrontMaterial);
            if (mist) Destroy(mist);
            if (mistFront) Destroy(mistFront);
            if (rattle) rattle.Stop();
            if (rattleLoop) Destroy(rattleLoop);
        }
    }
}
#endif
