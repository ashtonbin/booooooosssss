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
        Material mistMaterial;
        AudioSource presence;
        public float Proximity { get; private set; }
        public float PresenceVolume => presence ? presence.volume : 0;
        public bool ArtworkLoaded { get; private set; }
        public Vector2 WorldPosition { get; private set; }
        public int CurrentFrame { get; private set; }
        [SerializeField, Tooltip("Use Griefer, the original three-face monster.")]
        bool useOriginalArtwork;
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
            presence=gameObject.AddComponent<AudioSource>();presence.clip=Resources.Load<AudioClip>("EntityAudio/Presence");
            presence.loop=true;presence.spatialBlend=0;presence.volume=0;presence.playOnAwake=false;presence.Play();
            useOriginalArtwork = PlayerPrefs.GetInt("OriginalChaser", useOriginalArtwork ? 1 : 0) == 1;
            LoadArtwork();
        }
        public bool UsesOriginalArtwork => useOriginalArtwork;

        public void SelectOriginalArtwork(bool original)
        {
            if (useOriginalArtwork == original) return;
            useOriginalArtwork = original;
            PlayerPrefs.SetInt("OriginalChaser", original ? 1 : 0);
            PlayerPrefs.Save();
            LoadArtwork();
        }

        void LoadArtwork()
        {
            animationDuration = 0;
            CurrentFrame = 0;
            Texture2D atlas=useOriginalArtwork ? null : Resources.Load<Texture2D>("Joey");
            joeyArtwork=atlas;
            if(joeyArtwork)joeyAspect=(float)atlas.width/atlas.height;
            else if(!useOriginalArtwork)atlas=Resources.Load<Texture2D>("A5EntityAtlas");
            var timing=Resources.Load<TextAsset>("A5EntityTiming");
            animatedGif=atlas&&timing&&!useOriginalArtwork&&!joeyArtwork;
            if(animatedGif)
            {
                var lines=timing.text.Trim().Split('\n'); frameEnds=new float[lines.Length];
                var bounds=Resources.Load<TextAsset>("A5EntityBounds").text.Trim().Split('\n');
                frameBounds=new Vector4[lines.Length];
                for(int i=0;i<lines.Length;i++)
                {
                    animationDuration+=float.Parse(lines[i],System.Globalization.CultureInfo.InvariantCulture);
                    frameEnds[i]=animationDuration;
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
            face.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (useOriginalArtwork && !mist)
            {
                mist = GameObject.CreatePrimitive(PrimitiveType.Quad);
                mist.name = "Griefer red mist";
                mist.transform.SetParent(transform, false);
                Destroy(mist.GetComponent<Collider>());
                mistMaterial = new Material(Resources.Load<Shader>("EntityMist"));
                var renderer = mist.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = mistMaterial;
                renderer.sortingOrder = 24;
            }
            if (mist) mist.SetActive(false);
        }
        void LateUpdate()
        {
            if(!face || !material || !game.Rally) return;
            bool visible=game.IsRally&&game.Started&&game.Rally.HasStarted&&game.Rally.State!=RallyStage.StageState.Finished;
            face.SetActive(visible);
            if (mist) mist.SetActive(visible && useOriginalArtwork);
            Proximity=visible?Mathf.InverseLerp(100,8,game.Rally.FogGap):0;
            float level=visible&&!game.Paused&&game.Rally.State==RallyStage.StageState.Racing ? .11f+.21f*Proximity*Proximity : 0;
            if(presence)presence.volume=Mathf.Lerp(presence.volume,game.Muted?0:level*game.Master,1-Mathf.Exp(-Time.unscaledDeltaTime*5));
            if(!visible)return;
            float distance=game.Rally.FogDistance;
            var road=game.Track.GetAtDistance(Mathf.Max(0,distance));
            WorldPosition=road.point+road.tangent*Mathf.Min(0,distance);
            if(animatedGif)
            {
                float playhead=Mathf.Repeat(Time.time,animationDuration);
                CurrentFrame=System.Array.BinarySearch(frameEnds,playhead);
                if(CurrentFrame<0)CurrentFrame=~CurrentFrame;
                CurrentFrame=Mathf.Min(CurrentFrame,frameEnds.Length-1);
                material.SetFloat("_Frame",CurrentFrame);
                material.SetVector("_ContentRect",frameBounds[CurrentFrame]);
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
                int poseIndex = Mathf.FloorToInt(game.Rally.Elapsed * 14) % GrieferPoses.Length;
                var pose = GrieferPoses[poseIndex];
                Vector2 snappedPosition = WorldPosition + pose.offset;
                face.transform.position = new Vector3(snappedPosition.x, snappedPosition.y, -.30f);
                face.transform.localScale = new Vector3(17 * pose.scale, 17 * pose.scale, 1);
                face.transform.rotation = Quaternion.Euler(0, 0, pose.angle);
                mist.transform.position = new Vector3(snappedPosition.x, snappedPosition.y, -.28f);
                mist.transform.localScale = new Vector3(44 * pose.scale, 44 * pose.scale, 1);
                mistMaterial.SetFloat("_Clock", game.Rally.Elapsed);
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
            if(!game.Paused&&game.Rally.State==RallyStage.StageState.Racing&&!game.Overview)
            {
                float amount=Proximity*Proximity*.18f;
                game.View.transform.position+=new Vector3(Mathf.Sin(Time.time*47)+.4f*Mathf.Sin(Time.time*79),Mathf.Sin(Time.time*53),0)*amount;
            }
        }
        void OnDestroy()
        {
            if (material) Destroy(material);
            if (face) Destroy(face);
            if (mistMaterial) Destroy(mistMaterial);
            if (mist) Destroy(mist);
        }
    }
}
