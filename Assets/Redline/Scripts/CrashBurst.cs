using UnityEngine;
namespace Redline
{
    // One cutaway and impact source, reused across retries.
    public sealed class CrashBurst : MonoBehaviour
    {
        RedlineBootstrap game;
        AudioSource impact;
        Texture2D image;
        float age;
        public bool ImageLoaded => image != null;

        internal static CrashBurst Create(RedlineBootstrap owner)
        {
            var go = new GameObject("Explosion image cutaway");
            go.transform.SetParent(owner.transform, false);
            var burst = go.AddComponent<CrashBurst>();
            burst.game = owner;
            burst.image = Resources.Load<Texture2D>("CrashExplosionImage");
            burst.impact = go.AddComponent<AudioSource>();
            burst.impact.playOnAwake = false;
            burst.impact.clip = Resources.Load<AudioClip>("EntityAudio/CrashImpact");
            return burst;
        }

        internal void Show()
        {
            gameObject.SetActive(true);
            age = 0;
            ApplyVolume();
            impact.Play();
        }

        internal void Hide()
        {
            impact.Stop();
            gameObject.SetActive(false);
        }
        void ApplyVolume()
        {
            // 100% retains the original impact mix.
            impact.volume = game.Muted ? 0 : game.Master * game.CrashVolume * .85f;
        }
        void LateUpdate()
        {
            age += Time.deltaTime;
            if (age >= 3.2f) Hide();
            else ApplyVolume();
        }
        void OnGUI()
        {
            if (!image || age > 1.4f || Event.current.type != EventType.Repaint) return;
            int depth=GUI.depth;Color color=GUI.color;Matrix4x4 matrix=GUI.matrix;
            GUI.depth=-100;GUI.matrix=Matrix4x4.identity;GUI.color=Color.white;
            GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),image,ScaleMode.StretchToFill,false);
            GUI.depth=depth;GUI.color=color;GUI.matrix=matrix;
        }
    }
}
