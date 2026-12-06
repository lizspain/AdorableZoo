using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// Builds one "food bits pouring out of a bag" particle prefab per habitat type from the FoodBits sprite sheet
    /// (a 4-column x 7-row grid; each row is one habitat's food, top to bottom in HabitatOrder). The prefab is a
    /// short downward stream -- it plays once when instantiated or when Play() is called from the bag's PourPoint,
    /// and the pieces fall under gravity into the bowl. Idempotent: safe to re-run.
    /// </summary>
    public static class FoodPourVfxBuilder
    {
        private const string SheetPath = "Assets/_Game/Textures/Vfx/FoodBits.png";
        private const string OutputFolder = "Assets/_Game/Prefabs/Vfx";
        private const string MaterialPath = OutputFolder + "/FoodBits.mat";
        private const int Columns = 4;

        // Row order in the sprite sheet, top to bottom.
        private static readonly string[] HabitatOrder = { "Farm", "Woodland", "Jungle", "Savanna", "Wetland", "Desert", "Fantasy" };

        [MenuItem("Rainbow Zoo/Content/Build Food Pour VFX")]
        private static void BuildMenu() => Build();

        /// <summary>Builds every FoodPour_&lt;Habitat&gt; prefab. Returns false if the sprite sheet or shader is missing.</summary>
        internal static bool Build()
        {
            var sheet = AssetDatabase.LoadAssetAtPath<Texture2D>(SheetPath);
            if (sheet == null)
            {
                Debug.LogError($"[FoodPourVfxBuilder] No sprite sheet at '{SheetPath}'.");
                return false;
            }

            if (AssetImporter.GetAtPath(SheetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false; // tiny sprites, no need; avoids bleeding between grid cells
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }

            EnsureFolder("Assets/_Game", "Prefabs");
            EnsureFolder("Assets/_Game/Prefabs", "Vfx");

            var material = BuildMaterial(sheet);
            if (material == null) return false;

            for (int row = 0; row < HabitatOrder.Length; row++)
            {
                BuildPrefab(HabitatOrder[row], row, material);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[FoodPourVfxBuilder] Built {HabitatOrder.Length} food pour prefabs in {OutputFolder}.");
            return true;
        }

        private static Material BuildMaterial(Texture2D sheet)
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null)
            {
                Debug.LogError("[FoodPourVfxBuilder] URP Particles/Unlit shader not found.");
                return null;
            }

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            material.shader = shader;
            material.SetTexture("_BaseMap", sheet);
            material.SetColor("_BaseColor", Color.white);
            // Alpha-blended transparent surface.
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 0f);
            material.SetOverrideTag("RenderType", "Transparent");
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void BuildPrefab(string habitat, int row, Material material)
        {
            var go = new GameObject($"FoodPour_{habitat}");
            // Particles emit along the system's local +Z; rotate so that points straight down.
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 1.2f;
            main.loop = false;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World; // pieces keep falling if the bag tilts or moves
            // Tuned for FeedBagFx.PourHeightAboveBowl (0.5 m): pieces reach the bowl rim in ~0.3 s and are gone on landing.
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.30f, 0.38f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.16f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.9f;
            main.maxParticles = 80;
            main.stopAction = ParticleSystemStopAction.None;

            var emission = ps.emission;
            emission.rateOverTime = 45f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 7f;
            shape.radius = 0.05f;

            var rotation = ps.rotationOverLifetime;
            rotation.enabled = true;
            rotation.z = new ParticleSystem.MinMaxCurve(-Mathf.PI, Mathf.PI);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            var shrink = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0.4f));
            size.size = new ParticleSystem.MinMaxCurve(1f, shrink);

            // Pick a random column of this habitat's row for each piece.
            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = Columns;
            sheet.numTilesY = HabitatOrder.Length;
            sheet.animation = ParticleSystemAnimationType.SingleRow;
            sheet.rowMode = ParticleSystemAnimationRowMode.Custom;
            sheet.rowIndex = row;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 1f);
            sheet.cycleCount = 1;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            string path = $"{OutputFolder}/FoodPour_{habitat}.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path, out bool success);
            Object.DestroyImmediate(go);
            if (!success) Debug.LogError($"[FoodPourVfxBuilder] Failed to save {path}.");
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{name}")) AssetDatabase.CreateFolder(parent, name);
        }
    }
}
