using System.Collections;
using RainbowZoo.Core;
using UnityEngine;

namespace RainbowZoo.Animals
{
    /// <summary>
    /// The Feed "bag pours food into the bowl" beat. A burlap food bag pops in above the habitat's bowl, tips over
    /// it, the habitat's food-pour particles fall into the bowl (which flips from its empty to its full version
    /// partway through), then the bag tips back up and disappears. Runs as a coroutine hosted on the
    /// HabitatRuntime so it keeps going independently of the animal's own walk-to-the-bowl sequence.
    /// </summary>
    public static class FeedBagFx
    {
        private const float PourHeightAboveBowl = 0.5f; // pour point's height over the bowl rim; matches the pour VFX's fall time
        private const float PopInSeconds = 0.2f;
        private const float TiltSeconds = 0.35f;
        private const float PourSeconds = 1.2f;
        private const float BowlFillsAtSeconds = 0.5f; // into the pour, i.e. once the first pieces have landed
        private const float UntiltSeconds = 0.25f;
        private const float PopOutSeconds = 0.15f;
        private const float TiltDegrees = 125f;

        /// <summary>Fills the habitat's bowl. Without a configured bag/VFX it just fills the bowl so Feed still works.</summary>
        public static IEnumerator PourIntoBowl(HabitatRuntime habitat)
        {
            var bowl = habitat.FoodBowl;
            if (bowl == null) yield break;

            var kit = habitat.CareKit;
            if (kit == null || kit.FoodBagPrefab == null)
            {
                bowl.SetFull(true);
                yield break;
            }

            var cam = Camera.main;
            Vector3 camForward = cam != null ? cam.transform.forward : Vector3.forward;
            Vector3 camRight = cam != null ? cam.transform.right : Vector3.right;
            Vector3 flatForward = Vector3.ProjectOnPlane(camForward, Vector3.up);
            if (flatForward.sqrMagnitude < 0.0001f) flatForward = Vector3.forward;
            flatForward.Normalize();

            var bounds = bowl.WorldBounds;
            Vector3 pourTarget = new Vector3(bounds.center.x, bounds.max.y + PourHeightAboveBowl, bounds.center.z);

            // Tip the bag so its body ends up on the side of the pour point that faces the habitat's middle.
            float towardMiddle = Vector3.Dot(habitat.transform.position - pourTarget, camRight);
            // A positive turn about the view axis is counter-clockwise on screen: mouth swings left, body to the right.
            float tiltSign = towardMiddle >= 0f ? 1f : -1f;

            var bag = Object.Instantiate(kit.FoodBagPrefab);
            bag.name = "FoodBag (feed fx)";
            var baseRotation = Quaternion.LookRotation(-flatForward); // its front faces the camera
            var pourPoint = bag.transform.Find("PourPoint");
            Vector3 pourLocal = pourPoint != null ? pourPoint.localPosition : Vector3.up * 0.4f;

            void Place(float tilt, float scale)
            {
                var rotation = Quaternion.AngleAxis(tiltSign * tilt, camForward) * baseRotation;
                bag.transform.localScale = Vector3.one * scale;
                bag.transform.rotation = rotation;
                // Keep the pour point pinned over the bowl while the bag swings about it.
                bag.transform.position = pourTarget - rotation * (pourLocal * scale);
            }

            // Pop in.
            for (float t = 0f; t < PopInSeconds; t += Time.deltaTime)
            {
                Place(0f, EaseOutBack(t / PopInSeconds));
                yield return null;
            }

            // Tip over the bowl.
            for (float t = 0f; t < TiltSeconds; t += Time.deltaTime)
            {
                Place(TiltDegrees * Mathf.SmoothStep(0f, 1f, t / TiltSeconds), 1f);
                yield return null;
            }
            Place(TiltDegrees, 1f);

            // Pour: the VFX prefab bakes in its own downward rotation, so it's placed unparented at the bag's mouth.
            GameObject pourFx = null;
            if (kit.FoodPourPrefab != null)
            {
                pourFx = Object.Instantiate(kit.FoodPourPrefab, pourTarget, kit.FoodPourPrefab.transform.rotation);
                Object.Destroy(pourFx, PourSeconds + 2f);
            }

            bool filled = false;
            for (float t = 0f; t < PourSeconds; t += Time.deltaTime)
            {
                if (!filled && t >= BowlFillsAtSeconds)
                {
                    filled = true;
                    bowl.SetFull(true);
                    JuiceVfx.Play(JuiceKind.Glimmer, pourTarget - Vector3.up * (PourHeightAboveBowl * 0.6f));
                    habitat.StartCoroutine(PunchScale(bowl.transform));
                }
                yield return null;
            }
            if (!filled)
            {
                bowl.SetFull(true);
            }

            // Tip back up and disappear.
            for (float t = 0f; t < UntiltSeconds; t += Time.deltaTime)
            {
                Place(TiltDegrees * (1f - Mathf.SmoothStep(0f, 1f, t / UntiltSeconds)), 1f);
                yield return null;
            }
            for (float t = 0f; t < PopOutSeconds; t += Time.deltaTime)
            {
                Place(0f, 1f - t / PopOutSeconds);
                yield return null;
            }

            Object.Destroy(bag);
        }

        /// <summary>Quick squash-and-settle on the bowl as it fills.</summary>
        private static IEnumerator PunchScale(Transform target)
        {
            Vector3 baseScale = target.localScale;
            const float seconds = 0.25f;
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                float k = Mathf.Sin(t / seconds * Mathf.PI);
                target.localScale = baseScale * (1f + 0.12f * k);
                yield return null;
            }
            target.localScale = baseScale;
        }

        private static float EaseOutBack(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.70158f, c3 = c1 + 1f;
            float p = t - 1f;
            return 1f + c3 * p * p * p + c1 * p * p;
        }
    }
}
