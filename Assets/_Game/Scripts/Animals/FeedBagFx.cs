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
        private const float BowlClearance = 0.08f; // gap kept between the bag's lowest point and the bowl rim while it descends
        private const float MouthClearance = 0.2f; // how far out past the bag's gathered rim the stream starts, so it falls clear of the burlap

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

            // The bag hangs from its mouth, so while it's still upright its body would sit inside the bowl. Measure it so the
            // bag can start high and settle down to the pouring level as it tips.
            var bagMesh = kit.FoodBagPrefab.GetComponentInChildren<MeshFilter>();
            Bounds bagBounds = bagMesh != null && bagMesh.sharedMesh != null
                ? bagMesh.sharedMesh.bounds
                : new Bounds(new Vector3(0f, 0.3f, 0f), new Vector3(0.4f, 0.6f, 0.3f));
            float bagHeight = Mathf.Max(0.1f, pourLocal.y - bagBounds.min.y);
            float bagHalfWidth = bagBounds.extents.x;

            // How far above the pouring level the bag has to be, at this tilt, for its lowest corner to just clear the bowl.
            float LiftFor(float tilt, float scale)
            {
                float a = tilt * Mathf.Deg2Rad;
                float sin = Mathf.Sin(a), cos = Mathf.Cos(a);
                float lowest = 0f; // lowest corner of the bag's outline relative to the mouth, after tilting
                foreach (float x in new[] { -bagHalfWidth, bagHalfWidth })
                {
                    foreach (float y in new[] { -bagHeight, 0f })
                    {
                        lowest = Mathf.Min(lowest, (x * sin + y * cos) * scale);
                    }
                }
                return Mathf.Max(0f, -lowest - PourHeightAboveBowl + BowlClearance);
            }

            void Place(float tilt, float scale)
            {
                var rotation = Quaternion.AngleAxis(tiltSign * tilt, camForward) * baseRotation;
                bag.transform.localScale = Vector3.one * scale;
                bag.transform.rotation = rotation;
                // Keep the stream's start (the bag's mouth, pushed out past the bag's rim as it tips) pinned over the
                // bowl while the bag swings about it -- raised early on, dropping to the pouring level as it tips.
                Vector3 mouthClearance = rotation * Vector3.up * (MouthClearance * scale * Mathf.Clamp01(tilt / TiltDegrees));
                Vector3 mouth = pourTarget + Vector3.up * LiftFor(tilt, scale);
                bag.transform.position = mouth - rotation * (pourLocal * scale) - mouthClearance;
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
                    bowl.SetFull(true); // the pouring food is the whole effect -- no extra sparkles on top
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
