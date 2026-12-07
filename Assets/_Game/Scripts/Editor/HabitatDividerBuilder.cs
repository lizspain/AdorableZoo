using System.IO;
using RainbowZoo.Animals;
using RainbowZoo.Core;
using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// Builds the habitat divider: one edge's worth (a habitat is 4 m across) of the Hyper3D stone-row model, tiled
    /// along local X with alternating flips and slightly varied heights so the repeat doesn't show. Saved to
    /// Resources/HabitatDivider.prefab, which ZooManager (via HabitatDividers) places on every edge shared by two
    /// habitats. Uses the same toon material setup as the habitat props. Idempotent: safe to re-run.
    /// </summary>
    public static class HabitatDividerBuilder
    {
        private const string ModelDir = "Assets/_Game/Models/Props";
        private const string ModelName = "Stone_Divider";
        private const string TemplateMaterialPath = "Assets/Suriyun/Unicorn/Materials/Unicorn/Unicon00.mat";
        private const string ResourcesDir = "Assets/_Game/Resources";
        private const string PrefabPath = ResourcesDir + "/HabitatDivider.prefab";
        private const float EdgeLength = HabitatRuntime.HalfExtent * 2f;
        private static readonly float[] HeightVariation = { 1.0f, 1.12f, 0.94f, 1.06f, 0.98f, 1.1f };

        /// <summary>
        /// Builds the prefab by itself the first time the project loads without one (a fresh checkout, or before anyone has run the
        /// menu item), so habitats get their stone borders without a manual step. Re-run the menu item after changing the model.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void BuildIfMissing()
        {
            EditorApplication.delayCall += () =>
            {
                if (File.Exists(PrefabPath)) return;
                if (AssetDatabase.LoadAssetAtPath<Object>($"{ModelDir}/{ModelName}.fbx") == null) return;
                Build();
            };
        }

        [MenuItem("Rainbow Zoo/Content/Build Habitat Divider")]
        private static void Build()
        {
            var template = AssetDatabase.LoadAssetAtPath<Material>(TemplateMaterialPath);
            if (template == null) { Debug.LogError($"[HabitatDividerBuilder] Missing template material '{TemplateMaterialPath}'."); return; }

            var prop = HabitatPropsBuilder.LoadPropAt(ModelDir, ModelName, template);
            if (prop.mesh == null || prop.material == null)
            {
                Debug.LogError($"[HabitatDividerBuilder] Couldn't load {ModelDir}/{ModelName}.fbx and {ModelName}_BaseColor.png.");
                return;
            }

            var bounds = prop.mesh.bounds;
            if (bounds.size.z > bounds.size.x * 1.2f)
            {
                Debug.LogWarning($"[HabitatDividerBuilder] The stone row's longest side is Z, not X ({bounds.size}); the divider will tile it along X anyway.");
            }

            int count = Mathf.Max(1, Mathf.RoundToInt(EdgeLength / bounds.size.x));
            float pitch = EdgeLength / count;
            float stretch = pitch / bounds.size.x; // nudge the length so the segments meet exactly at the habitat corners

            if (!AssetDatabase.IsValidFolder(ResourcesDir)) AssetDatabase.CreateFolder("Assets/_Game", "Resources");

            var root = new GameObject("HabitatDivider");
            for (int i = 0; i < count; i++)
            {
                var segment = new GameObject($"Stones_{i}");
                segment.transform.SetParent(root.transform, false);
                // Centre the mesh's footprint on the slot (the model's pivot is bottom-centre, but don't rely on it).
                segment.transform.localPosition = new Vector3(-EdgeLength * 0.5f + pitch * (i + 0.5f) - bounds.center.x * stretch, 0f, 0f);
                segment.transform.localRotation = Quaternion.Euler(0f, i % 2 == 0 ? 0f : 180f, 0f);
                segment.transform.localScale = new Vector3(stretch, HeightVariation[i % HeightVariation.Length], 1f);
                if (i % 2 == 1) segment.transform.localPosition += new Vector3(2f * bounds.center.x * stretch, 0f, 0f);
                segment.AddComponent<MeshFilter>().sharedMesh = prop.mesh;
                var renderer = segment.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = prop.material;
            }

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool success);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            if (success)
            {
                EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
                Debug.Log($"[HabitatDividerBuilder] Built {PrefabPath}: {count} stone rows of {pitch:F2} m along a {EdgeLength:F0} m edge.");
            }
            else
            {
                Debug.LogError($"[HabitatDividerBuilder] Failed to save {PrefabPath}.");
            }
        }
    }
}
