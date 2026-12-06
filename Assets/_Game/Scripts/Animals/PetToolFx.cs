using System.Collections;
using RainbowZoo.Core;
using UnityEngine;

namespace RainbowZoo.Animals
{
    /// <summary>
    /// The Pet "brush/sponge" beat. This habitat's pet tool pops in over the animal's back, scrubs back and forth
    /// across it for the length of the Pet animation (hearts floating up with the strokes), then pops out. The
    /// animal's own Rest animation plays underneath, unchanged -- this is purely an added prop.
    /// </summary>
    public static class PetToolFx
    {
        private const float PopSeconds = 0.18f;
        private const float StrokesPerSecond = 1.5f;
        private const float HeartEverySeconds = 0.5f;

        public static IEnumerator Run(Transform animal, GameObject toolPrefab, float totalSeconds)
        {
            if (toolPrefab == null || totalSeconds <= 0f) yield break;

            var cam = Camera.main;
            Vector3 camRight = cam != null ? cam.transform.right : Vector3.right;
            camRight = Vector3.ProjectOnPlane(camRight, Vector3.up).normalized;
            Vector3 towardCamera = cam != null ? -Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized : Vector3.back;

            if (!TryGetBodyBounds(animal, out var body))
            {
                body = new Bounds(animal.position + Vector3.up * 0.4f, Vector3.one * 0.8f);
            }

            float toolScale = Mathf.Clamp(body.size.magnitude / 1.2f, 0.8f, 2.2f);
            float sweep = Mathf.Clamp(body.extents.x * 0.6f, 0.15f, 0.5f * toolScale);
            Vector3 home = new Vector3(body.center.x, body.center.y + body.extents.y * 0.75f, body.center.z)
                           + towardCamera * Mathf.Min(body.extents.z, 0.4f);

            var tool = Object.Instantiate(toolPrefab, home, Quaternion.identity);
            tool.name = "PetTool (pet fx)";

            float nextHeart = 0.35f;
            for (float t = 0f; t < totalSeconds; t += Time.deltaTime)
            {
                if (animal == null) break; // animal removed mid-pet (scene reset)

                float scale = toolScale;
                if (t < PopSeconds) scale *= Mathf.SmoothStep(0f, 1f, t / PopSeconds);
                else if (t > totalSeconds - PopSeconds) scale *= Mathf.SmoothStep(0f, 1f, (totalSeconds - t) / PopSeconds);

                float phase = t * StrokesPerSecond * Mathf.PI * 2f;
                float stroke = Mathf.Sin(phase);
                Vector3 position = home + camRight * (stroke * sweep) + Vector3.up * (Mathf.Abs(Mathf.Cos(phase)) * 0.04f);

                tool.transform.position = position;
                tool.transform.rotation = Quaternion.LookRotation(towardCamera) *Quaternion.Euler(0f, 0f, -stroke * 18f); // leans into each stroke
                tool.transform.localScale = Vector3.one * scale;

                if (t >= nextHeart)
                {
                    nextHeart += HeartEverySeconds;
                    JuiceVfx.Play(JuiceKind.Heart, position + Vector3.up * 0.2f);
                }
                yield return null;
            }

            Object.Destroy(tool);
        }

        /// <summary>Union of the animal's visible mesh renderers (skinned meshes included); particle systems are ignored.</summary>
        private static bool TryGetBodyBounds(Transform animal, out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            foreach (var renderer in animal.GetComponentsInChildren<Renderer>())
            {
                if (renderer is ParticleSystemRenderer || !renderer.enabled) continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            return found;
        }
    }
}
