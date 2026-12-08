using UnityEngine;

namespace Redline
{
    [DefaultExecutionOrder(110)]
    public sealed class RoadEntity : MonoBehaviour
    {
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
        public void Initialize(RedlineBootstrap owner)
        {
            game=owner;
            Texture2D atlas=Resources.Load<Texture2D>("ChasingEntityAtlas");
            ArtworkLoaded=atlas;
            if(!atlas) { Debug.LogError("Chasing entity atlas is missing."); return; }
            material=new Material(Resources.Load<Shader>("ChasingEntity")); material.mainTexture=atlas;
            face=GameObject.CreatePrimitive(PrimitiveType.Quad); face.name="Road-following entity";
            face.transform.SetParent(transform,false); Destroy(face.GetComponent<Collider>());
            var renderer=face.GetComponent<MeshRenderer>(); renderer.sharedMaterial=material; renderer.sortingOrder=25;
            mistMaterial=new Material(Resources.Load<Shader>("EntityMist"));
            mist=GameObject.CreatePrimitive(PrimitiveType.Quad); mist.name="Violent red entity mist";
            mist.transform.SetParent(transform,false);Destroy(mist.GetComponent<Collider>());
            var mistRenderer=mist.GetComponent<MeshRenderer>();mistRenderer.sharedMaterial=mistMaterial;mistRenderer.sortingOrder=24;
            presence=gameObject.AddComponent<AudioSource>();presence.clip=Resources.Load<AudioClip>("EntityAudio/Presence");
            presence.loop=true;presence.spatialBlend=0;presence.volume=0;presence.playOnAwake=false;presence.Play();
        }
        void LateUpdate()
        {
            if(!face || !game.Rally) return;
            bool visible=game.IsRally&&game.Started&&game.Rally.HasStarted&&game.Rally.State!=RallyStage.StageState.Finished;
            face.SetActive(visible);mist.SetActive(visible);
            Proximity=visible?Mathf.InverseLerp(100,8,game.Rally.FogGap):0;
            float level=visible&&!game.Paused&&game.Rally.State==RallyStage.StageState.Racing ? .025f+.295f*Proximity*Proximity : 0;
            if(presence)presence.volume=Mathf.Lerp(presence.volume,game.Muted?0:level*game.Master,1-Mathf.Exp(-Time.unscaledDeltaTime*5));
            if(!visible)return;
            float distance=game.Rally.FogDistance;
            var road=game.Track.GetAtDistance(Mathf.Max(0,distance));
            WorldPosition=road.point+road.tangent*Mathf.Min(0,distance);
            float t=Time.time*2.2f;
            CurrentFrame=Mathf.FloorToInt(t)%3;
            float phase=t-Mathf.Floor(t);
            material.SetFloat("_Frame",CurrentFrame); material.SetFloat("_NextFrame",(CurrentFrame+1)%3);
            material.SetFloat("_Mix",phase);
            material.SetFloat("_Clock",Time.time);
            face.transform.position=new Vector3(WorldPosition.x,WorldPosition.y,-.30f);
            // Faces stay readable from the overhead camera while their position follows every road bend.
            float size=17+Mathf.Sin(Time.time*11)*1.1f;
            face.transform.localScale=new Vector3(size*(1+.06f*Mathf.Sin(Time.time*17)),size,1);
            face.transform.rotation=Quaternion.Euler(0,0,Mathf.Sin(Time.time*9)*7);
            mist.transform.position=new Vector3(WorldPosition.x,WorldPosition.y,-.28f);
            mist.transform.localScale=Vector3.one*(size*2.7f);mistMaterial.SetFloat("_Clock",Time.time);
            if(!game.Paused&&game.Rally.State==RallyStage.StageState.Racing&&!game.Overview)
            {
                float amount=Proximity*Proximity*.65f;
                game.View.transform.position+=new Vector3(Mathf.Sin(Time.time*47)+.4f*Mathf.Sin(Time.time*79),Mathf.Sin(Time.time*53),0)*amount;
            }
        }
        void OnDestroy(){if(material)Destroy(material);if(face)Destroy(face);if(mist)Destroy(mist);if(mistMaterial)Destroy(mistMaterial);}
    }
}
