using UnityEngine;

namespace Redline
{
    [DefaultExecutionOrder(110)]
    public sealed class RoadEntity : MonoBehaviour
    {
        RedlineBootstrap game;
        Material material;
        GameObject face;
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
        }
        void LateUpdate()
        {
            if(!face || !game.Rally) return;
            bool visible=game.IsRally&&game.Started&&game.Rally.HasStarted&&game.Rally.State!=RallyStage.StageState.Finished;
            face.SetActive(visible); if(!visible) return;
            float distance=game.Rally.FogDistance;
            var road=game.Track.GetAtDistance(Mathf.Max(0,distance));
            WorldPosition=road.point+road.tangent*Mathf.Min(0,distance);
            float t=Time.time*5.5f;
            CurrentFrame=Mathf.FloorToInt(t)%3;
            float phase=t-Mathf.Floor(t);
            material.SetFloat("_Frame",CurrentFrame); material.SetFloat("_NextFrame",(CurrentFrame+1)%3);
            material.SetFloat("_Mix",Mathf.SmoothStep(0,1,Mathf.InverseLerp(.35f,1,phase)));
            material.SetFloat("_Clock",Time.time);
            face.transform.position=new Vector3(WorldPosition.x,WorldPosition.y,-.30f);
            // Faces stay readable from the overhead camera while their position follows every road bend.
            float size=17+Mathf.Sin(Time.time*11)*1.1f;
            face.transform.localScale=new Vector3(size*(1+.06f*Mathf.Sin(Time.time*17)),size,1);
            face.transform.rotation=Quaternion.Euler(0,0,Mathf.Sin(Time.time*9)*7);
        }
        void OnDestroy(){if(material)Destroy(material);if(face)Destroy(face);}
    }
}
