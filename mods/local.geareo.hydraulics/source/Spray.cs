using UnityEngine;
namespace Hydraulics;

// One renderer per simulation. The steam emitters are only used as port
// transforms and material references, so pooled steam pipes retain their settings.
internal sealed class Spray
{
    ParticleSystem particles;
    readonly System.Random random = new();
    bool failed;

    public void Dispose()
    {
        if (particles != null) UnityEngine.Object.Destroy(particles.gameObject);
    }

    public void Emit(ParticleSystem port, bool start, float flow, int count)
    {
        if (failed || port == null || count == 0) return;
        try
        {
            if (particles == null)
            {
                var go = new GameObject("Hydraulic oil droplets");
                go.layer = port.gameObject.layer;
                particles = go.AddComponent<ParticleSystem>();
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = particles.main;
                main.loop = true;
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(.82f, .47f, .09f, .95f));
                main.maxParticles = 384;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.gravityModifier = new ParticleSystem.MinMaxCurve(.85f);
                var emission = particles.emission;
                emission.enabled = false;
                var shape = particles.shape;
                shape.enabled = false;
                var renderer = go.GetComponent<ParticleSystemRenderer>();
                renderer.sharedMaterial = port.GetComponent<ParticleSystemRenderer>().sharedMaterial;
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
                particles.Play();
            }
            float RandomUnit() => (float)random.NextDouble();
            var t = port.transform;
            float speed = .6f + 2.7f * Mathf.Clamp01(Mathf.Sqrt(flow * 4));
            for (int i = 0; i < count; i++)
            {
                var direction = t.up * (start ? -1f : 1f) + (t.forward * (RandomUnit() - .5f) + t.right * (RandomUnit() - .5f)) * .22f;
                var drop = new ParticleSystem.EmitParams();
                drop.position = t.position + direction * .012f;
                drop.velocity = direction * speed * (.7f + .4f * RandomUnit());
                drop.startLifetime = .15f + RandomUnit() * .18f;
                drop.startSize = .026f + RandomUnit() * .038f;
                particles.Emit(drop, 1);
            }
        }
        catch (Exception ex)
        {
            failed = true;
            Dispose();
            Mod.Log.LogWarning("Oil spray unavailable. " + ex.Message);
        }
    }
}
