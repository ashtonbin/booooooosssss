using UnityEngine;
namespace Redline
{
    // Deliberately abrupt meme cutaway: one still image and one oversized impact.
    public sealed class CrashBurst : MonoBehaviour
    {
        RedlineBootstrap game;
        Texture2D image;
        float age;
        public int EmittedParticles => 0;
        public bool ImageLoaded => image != null;
        public static void Create(Vector3 position)
        {
            var go=new GameObject("Explosion image cutaway");
            go.transform.position=position;go.AddComponent<CrashBurst>();
        }
        public static void ClearAll()
        {
            foreach(var burst in FindObjectsByType<CrashBurst>(FindObjectsSortMode.None))Destroy(burst.gameObject);
        }
        void Start()
        {
            game=FindFirstObjectByType<RedlineBootstrap>();
            image=Resources.Load<Texture2D>("CrashExplosionImage");
            var audio=gameObject.AddComponent<AudioSource>();
            audio.clip=Resources.Load<AudioClip>("EntityAudio/CrashImpact");
            audio.spatialBlend=0;audio.volume=game&&!game.Muted?game.Master*.85f:0;
            audio.Play();Destroy(gameObject,3.2f);
        }
        void Update(){age+=Time.deltaTime;}
        void OnGUI()
        {
            if(!image||!game||game.Rally.State!=RallyStage.StageState.Crashed||age>1.4f)return;
            int depth=GUI.depth;Color color=GUI.color;Matrix4x4 matrix=GUI.matrix;
            GUI.depth=-100;GUI.matrix=Matrix4x4.identity;GUI.color=Color.white;
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),image,ScaleMode.StretchToFill,false);
            GUI.depth=depth;GUI.color=color;GUI.matrix=matrix;
        }
    }
}
