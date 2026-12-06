using System.Collections.Generic;
using System.Linq;
using RainbowZoo.Core;
using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// The elephants share the vendor's TypeA "Eat" clip, which ducks the head to the ground -- but an elephant's
    /// trunk already reaches the floor. This builds an elephant-only version of that clip in which the spine, neck
    /// and head stay at their standing pose and the head instead sways side to side while eating, wraps it in an
    /// AnimatorOverrideController over the vendor's ControllerA (every other state is untouched), and points the
    /// elephants' AnimalDefinitions at it (AnimalController swaps it in when the animal is placed).
    /// Idempotent: safe to re-run.
    /// </summary>
    public static class ElephantEatBuilder
    {
        private const string EatFbx = "Assets/Suriyun/Animations_Cute_Animals/TypeA/Animal_TypeA@Eat.fbx";
        private const string IdleFbx = "Assets/Suriyun/Animations_Cute_Animals/TypeA/Animal_TypeA@Idle.fbx";
        private const string BaseControllerPath = "Assets/Suriyun/Addon-PetZoo/Mecanim/ControllerA.controller";
        private const string ElephantPrefabPath = "Assets/Suriyun/Addon-PetZoo/Prefab/Zoo/Agent-ElephantA.prefab";
        private const string ClipPath = "Assets/_Game/Animators/Elephant_Eat.anim";
        private const string ControllerPath = "Assets/_Game/Animators/Controller_Elephant.overrideController";
        private static readonly string[] DefinitionPaths =
        {
            "Assets/_Game/Data/AnimalDefinition_ElephantA.asset",
            "Assets/_Game/Data/AnimalDefinition_ElephantB.asset",
            "Assets/_Game/Data/NewAnimalDefinition_ElephantA.asset",
        };

        // Bones that are pinned to the standing pose, and how much of the sway each adds (degrees of yaw about the vertical,
        // measured in world space, so the neck turns part-way and the head the rest -- the trunk follows the head).
        private static readonly string[] PinnedBones = { "Spine1", "Spine2", "Neck", "Head", "Head_end" };
        private static readonly Dictionary<string, float> SwayShare = new Dictionary<string, float> { ["Neck"] = 0.45f, ["Head"] = 1f, ["Head_end"] = 1f };
        private const float SwayDegrees = 26f;
        private const float SwayCyclesPerClip = 2f;
        private const int SamplesPerClip = 24;

        [MenuItem("Rainbow Zoo/Content/Build Elephant Eat Animation")]
        private static void Build()
        {
            var eat = LoadClip(EatFbx, "Eat");
            var idle = LoadClip(IdleFbx, "Idle");
            var baseController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(BaseControllerPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ElephantPrefabPath);
            if (eat == null || idle == null || baseController == null || prefab == null)
            {
                Debug.LogError($"[ElephantEatBuilder] Missing an input (eat={eat != null}, idle={idle != null}, controller={baseController != null}, prefab={prefab != null}).");
                return;
            }

            var clip = BuildClip(eat, idle, prefab);
            if (clip == null) return;

            var overrideController = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(ControllerPath);
            if (overrideController == null)
            {
                overrideController = new AnimatorOverrideController(baseController);
                AssetDatabase.CreateAsset(overrideController, ControllerPath);
            }
            overrideController.runtimeAnimatorController = baseController;
            var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            overrideController.GetOverrides(overrides);
            for (int i = 0; i < overrides.Count; i++)
            {
                if (overrides[i].Key != null && overrides[i].Key.name == "Eat")
                {
                    overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(overrides[i].Key, clip);
                }
            }
            overrideController.ApplyOverrides(overrides);
            EditorUtility.SetDirty(overrideController);

            int wired = 0;
            foreach (var path in DefinitionPaths)
            {
                var definition = AssetDatabase.LoadAssetAtPath<AnimalDefinition>(path);
                if (definition == null) continue;
                var so = new SerializedObject(definition);
                so.FindProperty("animatorController").objectReferenceValue = overrideController;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(definition);
                wired++;
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[ElephantEatBuilder] Built {ClipPath} and {ControllerPath}; wired {wired} elephant AnimalDefinitions.");
        }

        private static AnimationClip LoadClip(string fbxPath, string clipName) =>
            AssetDatabase.LoadAllAssetsAtPath(fbxPath).OfType<AnimationClip>().FirstOrDefault(c => c.name == clipName);

        private static AnimationClip BuildClip(AnimationClip eat, AnimationClip idle, GameObject prefab)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                var animator = instance.GetComponentInChildren<Animator>();
                if (animator == null) { Debug.LogError("[ElephantEatBuilder] The elephant prefab has no Animator."); return null; }
                var root = animator.transform;

                // Standing pose = the Idle clip's first frame.
                idle.SampleAnimation(root.gameObject, 0f);
                var bones = new Dictionary<string, Transform>();
                foreach (var name in PinnedBones)
                {
                    var t = root.GetComponentsInChildren<Transform>().FirstOrDefault(x => x.name == name);
                    if (t != null) bones[name] = t;
                }
                if (!bones.ContainsKey("Neck") || !bones.ContainsKey("Head"))
                {
                    Debug.LogError("[ElephantEatBuilder] Couldn't find the Neck/Head bones on the elephant prefab.");
                    return null;
                }
                var restLocal = bones.ToDictionary(p => p.Key, p => p.Value.localRotation);
                var restWorld = bones.ToDictionary(p => p.Key, p => p.Value.rotation);
                var parentRestWorld = bones.ToDictionary(p => p.Key, p => p.Value.parent != null ? p.Value.parent.rotation : Quaternion.identity);
                var paths = bones.ToDictionary(p => p.Key, p => AnimationUtility.CalculateTransformPath(p.Value, root));

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
                if (clip == null)
                {
                    clip = new AnimationClip();
                    AssetDatabase.CreateAsset(clip, ClipPath);
                }
                else
                {
                    clip.ClearCurves();
                }
                clip.frameRate = eat.frameRate;
                clip.wrapMode = WrapMode.Loop;

                // Everything the vendor clip animates except the pinned bones' rotations (body bob, legs, trunk base...).
                var pinnedPaths = new HashSet<string>(paths.Values);
                foreach (var binding in AnimationUtility.GetCurveBindings(eat))
                {
                    bool rotation = binding.propertyName.StartsWith("m_LocalRotation") || binding.propertyName.StartsWith("localEulerAngles");
                    if (rotation && pinnedPaths.Contains(binding.path)) continue;
                    AnimationUtility.SetEditorCurve(clip, binding, AnimationUtility.GetEditorCurve(eat, binding));
                }

                // The pinned bones: standing pose plus a yaw sway, resolved down the hierarchy (a bone's parent has already swayed).
                float length = eat.length;
                var keys = new Dictionary<string, AnimationCurve[]>();
                foreach (var name in bones.Keys) keys[name] = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
                for (int i = 0; i <= SamplesPerClip; i++)
                {
                    float t = length * i / SamplesPerClip;
                    float wave = Mathf.Sin(2f * Mathf.PI * SwayCyclesPerClip * i / SamplesPerClip);
                    var swayedWorld = new Dictionary<string, Quaternion>();
                    foreach (var name in PinnedBones.Where(bones.ContainsKey))
                    {
                        float share = SwayShare.TryGetValue(name, out var s) ? s : 0f;
                        var desiredWorld = Quaternion.AngleAxis(wave * SwayDegrees * share, Vector3.up) * restWorld[name];
                        var parent = bones[name].parent;
                        Quaternion parentWorld = parentRestWorld[name];
                        if (parent != null && swayedWorld.TryGetValue(parent.name, out var swayedParent)) parentWorld = swayedParent;
                        var local = Quaternion.Inverse(parentWorld) * desiredWorld;
                        // keep the quaternion on the same hemisphere as the standing pose so the curve never flips
                        if (Quaternion.Dot(local, restLocal[name]) < 0f) local = new Quaternion(-local.x, -local.y, -local.z, -local.w);
                        swayedWorld[name] = desiredWorld;
                        var c = keys[name];
                        c[0].AddKey(t, local.x); c[1].AddKey(t, local.y); c[2].AddKey(t, local.z); c[3].AddKey(t, local.w);
                    }
                }
                string[] props = { "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w" };
                foreach (var pair in keys)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        clip.SetCurve(paths[pair.Key], typeof(Transform), props[k], pair.Value[k]);
                    }
                }

                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = true;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
                EditorUtility.SetDirty(clip);
                return clip;
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
