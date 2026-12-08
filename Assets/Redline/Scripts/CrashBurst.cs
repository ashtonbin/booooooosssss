using UnityEngine;
namespace Redline
{
 public sealed class CrashBurst:MonoBehaviour
 {
  Texture2D texture;Material material;
  public static void Create(Vector3 position)
  {
   var go=new GameObject("Car explosion");go.transform.position=position;
   go.AddComponent<CrashBurst>();
  }
  void Start()
  {
   texture=new Texture2D(32,32,TextureFormat.RGBA32,false);
   for(int y=0;y<32;y++)for(int x=0;x<32;x++){var p=new Vector2((x+.5f)/16-1,(y+.5f)/16-1);texture.SetPixel(x,y,new Color(1,1,1,Mathf.Pow(Mathf.Clamp01(1-p.sqrMagnitude),2)));}texture.Apply();
   material=new Material(Resources.Load<Shader>("RedlineUnlit"));material.mainTexture=texture;material.SetFloat("_NightEmission",1);
   var ps=gameObject.AddComponent<ParticleSystem>();ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
   var main=ps.main;main.loop=false;main.simulationSpace=ParticleSystemSimulationSpace.World;main.maxParticles=100;
   var emission=ps.emission;emission.enabled=false;var shape=ps.shape;shape.enabled=false;
   var renderer=ps.GetComponent<ParticleSystemRenderer>();renderer.sharedMaterial=material;renderer.sortingOrder=35;
   var color=ps.colorOverLifetime;color.enabled=true;var gradient=new Gradient();gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(new Color(1,.18f,.01f),.4f),new GradientColorKey(new Color(.13f,.04f,.025f),1)},new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(0,1)});color.color=gradient;
   var size=ps.sizeOverLifetime;size.enabled=true;size.size=new ParticleSystem.MinMaxCurve(1,new AnimationCurve(new Keyframe(0,.3f),new Keyframe(.2f,1),new Keyframe(1,2.2f)));
   ps.Play();
   for(int i=0;i<90;i++){Vector2 direction=Random.insideUnitCircle;ps.Emit(new ParticleSystem.EmitParams{position=transform.position,velocity=(Vector3)(direction*Random.Range(3,12)),startLifetime=Random.Range(.4f,1.3f),startSize=Random.Range(.4f,1.5f),startColor=new Color(1,Random.Range(.25f,.8f),.04f)},1);}
   Destroy(gameObject,3);
  }
  void OnDestroy(){if(texture)Destroy(texture);if(material)Destroy(material);}
 }
}
