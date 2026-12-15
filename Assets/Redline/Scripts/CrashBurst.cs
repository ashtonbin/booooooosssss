using UnityEngine;
namespace Redline
{
    // Deliberately abrupt meme cutaway: one still image and one oversized impact.
    public sealed class CrashBurst : MonoBehaviour
    {
        RedlineBootstrap game;
        AudioSource impact;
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
            impact=gameObject.AddComponent<AudioSource>();
            impact.clip=Resources.Load<AudioClip>("EntityAudio/CrashImpact");
            impact.spatialBlend=0;
            ApplyVolume();
            impact.Play();Destroy(gameObject,3.2f);
        }
        void ApplyVolume()
        {
            // 100% retains the original impact mix.
            impact.volume = game && !game.Muted ? game.Master * game.CrashVolume * .85f : 0;
        }
        void LateUpdate()
        {
            age += Time.deltaTime;
            ApplyVolume();
        }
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
