using System.Collections.Generic;
using RainbowZoo.Core;
using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// Builds the "juice" particle prefabs (hearts, stars, puffs, coins...) from JuiceShapes.png and the
    /// JuiceVfxLibrary asset that maps each JuiceKind to its prefab. The sheet is one row per shape (row order =
    /// JuiceKind order) and 8 columns: that shape turning once around its vertical axis, so playing the row across a
    /// particle's life makes it twist in 3D. Idempotent: safe to re-run.
    /// </summary>
    public static class JuiceVfxBuilder
    {
        private const string SheetPath = "Assets/_Game/Textures/Vfx/JuiceShapes.png";
        private const string OutputFolder = "Assets/_Game/Prefabs/Vfx";
        private const string MaterialPath = OutputFolder + "/JuiceShapes.mat";
        private const string LibraryPath = OutputFolder + "/JuiceVfxLibrary.asset";
        internal const string SpongeBubblesPath = OutputFolder + "/SpongeBubbles.prefab";
        private const int Columns = 8;

        private struct Recipe
        {
            public int count;        // pieces per burst
            public float lifetime;   // seconds
            public float speed;      // initial speed
            public float size;       // world size of a piece
            public float gravity;    // + falls, - floats
            public float spread;     // cone half-angle in degrees (emits upward)
            public float twists;     // turns completed over a piece's life
            public SizeStyle style;
        }

        private enum SizeStyle { Pop, Grow, Pulse }

        // One recipe per JuiceKind, in enum order.
        private static readonly Recipe[] Recipes =
        {
            new Recipe { count = 3, lifetime = 1.1f, speed = 0.9f, size = 0.30f, gravity = -0.10f, spread = 25f, twists = 1.5f, style = SizeStyle.Pop },  // Heart
            new Recipe { count = 5, lifetime = 0.9f, speed = 1.4f, size = 0.24f, gravity = 0.45f,  spread = 40f, twists = 2.0f, style = SizeStyle.Pop },  // Star
            new Recipe { count = 4, lifetime = 0.8f, speed = 0.6f, size = 0.34f, gravity = 0f,     spread = 60f, twists = 0.5f, style = SizeStyle.Grow }, // PuffCloud
            new Recipe { count = 1, lifetime = 0.9f, speed = 0.5f, size = 0.40f, gravity = 0f,     spread = 0f,  twists = 0.5f, style = SizeStyle.Pop },  // Exclamation
            new Recipe { count = 5, lifetime = 1.6f, speed = 0.7f, size = 0.22f, gravity = 0.18f,  spread = 70f, twists = 2.5f, style = SizeStyle.Pop },  // Leaf
            new Recipe { count = 4, lifetime = 1.0f, speed = 2.3f, size = 0.22f, gravity = 1.7f,   spread = 30f, twists = 4.0f, style = SizeStyle.Pop },  // Coin
            new Recipe { count = 6, lifetime = 1.8f, speed = 0.45f, size = 0.22f, gravity = 0.08f, spread = 90f, twists = 1.5f, style = SizeStyle.Pop }, // Snowflake
            new Recipe { count = 6, lifetime = 0.7f, speed = 0.8f, size = 0.24f, gravity = 0f,     spread = 90f, twists = 2.0f, style = SizeStyle.Pulse }, // Glimmer
            new Recipe { count = 3, lifetime = 1.3f, speed = 0.8f, size = 0.28f, gravity = -0.05f, spread = 30f, twists = 1.5f, style = SizeStyle.Pop },  // Note
            new Recipe { count = 5, lifetime = 0.8f, speed = 1.5f, size = 0.20f, gravity = 1.9f,   spread = 60f, twists = 0.5f, style = SizeStyle.Pop },  // Droplet
            new Recipe { count = 4, lifetime = 1.4f, speed = 0.7f, size = 0.26f, gravity = 0.10f,  spread = 60f, twists = 2.0f, style = SizeStyle.Pop },  // Flower
            new Recipe { count = 5, lifetime = 1.5f, speed = 0.55f, size = 0.26f, gravity = -0.06f, spread = 60f, twists = 1.0f, style = SizeStyle.Pop }, // Bubble
            new Recipe { count = 3, lifetime = 1.0f, speed = 0.4f, size = 0.30f, gravity = 0f,     spread = 20f, twists = 0.5f, style = SizeStyle.Pop },  // PawPrint
            new Recipe { count = 2, lifetime = 0.5f, speed = 0.8f, size = 0.32f, gravity = 0f,     spread = 40f, twists = 1.0f, style = SizeStyle.Pulse }, // Lightning
            new Recipe { count = 4, lifetime = 1.8f, speed = 0.5f, size = 0.28f, gravity = 0.10f,  spread = 70f, twists = 2.5f, style = SizeStyle.Pop },  // Feather
            new Recipe { count = 1, lifetime = 1.0f, speed = 0.5f, size = 0.46f, gravity = 0f,     spread = 0f,  twists = 0.75f, style = SizeStyle.Pop }, // Rainbow
        };

        [MenuItem("Rainbow Zoo/Content/Build Juice VFX")]
        private static void BuildMenu() => Build();

        internal static JuiceVfxLibrary Build()
        {
            var sheet = AssetDatabase.LoadAssetAtPath<Texture2D>(SheetPath);
            if (sheet == null)
            {
                Debug.LogError($"[JuiceVfxBuilder] No sprite sheet at '{SheetPath}'.");
                return null;
            }

            if (AssetImporter.GetAtPath(SheetPath) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false; // avoids bleeding between grid cells
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }

            EnsureFolder("Assets/_Game", "Prefabs");
            EnsureFolder("Assets/_Game/Prefabs", "Vfx");

            var material = BuildMaterial(sheet);
            if (material == null) return null;

            var kinds = (JuiceKind[])System.Enum.GetValues(typeof(JuiceKind));
            if (kinds.Length != Recipes.Length)
            {
                Debug.LogError($"[JuiceVfxBuilder] {kinds.Length} JuiceKinds but {Recipes.Length} recipes.");
                return null;
            }

            var entries = new List<JuiceVfxLibrary.Entry>();
            for (int i = 0; i < kinds.Length; i++)
            {
                var prefab = BuildPrefab(kinds[i], (int)kinds[i], kinds.Length, Recipes[(int)kinds[i]], material);
                if (prefab != null) entries.Add(new JuiceVfxLibrary.Entry { kind = kinds[i], prefab = prefab });
            }

            var library = AssetDatabase.LoadAssetAtPath<JuiceVfxLibrary>(LibraryPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<JuiceVfxLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            library.SetEntries(entries);
            EditorUtility.SetDirty(library);
            BuildSpongeBubbles(kinds.Length, material);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[JuiceVfxBuilder] Built {entries.Count} juice prefabs + library in {OutputFolder}.");
            return library;
        }

        private static Material BuildMaterial(Texture2D sheet)
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null)
            {
                Debug.LogError("[JuiceVfxBuilder] URP Particles/Unlit shader not found.");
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
            material.SetFloat("_Surface", 1f); // transparent, alpha-blended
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

        private static GameObject BuildPrefab(JuiceKind kind, int row, int rowCount, Recipe recipe, Material material)
        {
            var go = new GameObject($"Juice_{kind}");
            go.transform.rotation = Quaternion.Euler(-90f, 0f, 0f); // emit along +Y

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 0.1f;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(recipe.lifetime * 0.85f, recipe.lifetime);
            main.startSpeed = new ParticleSystem.MinMaxCurve(recipe.speed * 0.7f, recipe.speed);
            main.startSize = new ParticleSystem.MinMaxCurve(recipe.size * 0.85f, recipe.size * 1.1f);
            main.startRotation = 0f; // the sprites are upright: keep them so
            main.gravityModifier = recipe.gravity;
            main.maxParticles = 32;
            main.stopAction = ParticleSystemStopAction.None;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)recipe.count) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = recipe.spread;
            shape.radius = 0.06f;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, SizeCurve(recipe.style));

            // Fade out over the last third.
            var color = ps.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.65f), new GradientAlphaKey(0f, 1f) });
            color.color = gradient;

            // The twist: play this shape's row of turn frames across the piece's life, a random phase per piece.
            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = Columns;
            sheet.numTilesY = rowCount;
            sheet.animation = ParticleSystemAnimationType.SingleRow;
            sheet.rowMode = ParticleSystemAnimationRowMode.Custom;
            sheet.rowIndex = row;
            // cycleCount is an int, so whole turns go there; a fractional turn (< 1) plays only part of the row instead.
            float partialTurn = Mathf.Min(1f, recipe.twists);
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, partialTurn));
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 1f);
            sheet.cycleCount = Mathf.Max(1, Mathf.RoundToInt(recipe.twists));

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            string path = $"{OutputFolder}/Juice_{kind}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path, out bool success);
            Object.DestroyImmediate(go);
            if (!success)
            {
                Debug.LogError($"[JuiceVfxBuilder] Failed to save {path}.");
                return null;
            }
            return prefab;
        }

        /// <summary>
        /// The sponges' foam: small bubbles that keep appearing around the sponge and pop within a moment. Unlike the
        /// one-shot juice bursts this loops, and simulates in local space so the bubbles ride along as it scrubs.
        /// </summary>
        private static void BuildSpongeBubbles(int rowCount, Material material)
        {
            var go = new GameObject("SpongeBubbles");
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy; // grows and shrinks with the tool
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.10f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
            main.gravityModifier = -0.02f;
            main.maxParticles = 40;

            var emission = ps.emission;
            emission.rateOverTime = 22f;

            var shape = ps.shape; // a shell just around a 0.5-long sponge
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 1f;
            shape.radiusThickness = 0f;
            shape.scale = new Vector3(0.28f, 0.16f, 0.24f);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.2f), new Keyframe(0.25f, 1f), new Keyframe(0.85f, 1.15f), new Keyframe(1f, 0f)));

            var sheet = ps.textureSheetAnimation; // the bubble's face-on frame from the juice sheet
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = Columns;
            sheet.numTilesY = rowCount;
            sheet.animation = ParticleSystemAnimationType.SingleRow;
            sheet.rowMode = ParticleSystemAnimationRowMode.Custom;
            sheet.rowIndex = (int)JuiceKind.Bubble;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f);

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            PrefabUtility.SaveAsPrefabAsset(go, SpongeBubblesPath);
            Object.DestroyImmediate(go);
        }

        private static AnimationCurve SizeCurve(SizeStyle style)
        {
            switch (style)
            {
                case SizeStyle.Grow:
                    return new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 1.4f));
                case SizeStyle.Pulse:
                    return new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.4f, 1.2f), new Keyframe(1f, 0f));
                default: // Pop: overshoot in, settle, shrink a little at the end
                    return new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.15f, 1.15f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.7f));
            }
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder($"{parent}/{name}")) AssetDatabase.CreateFolder(parent, name);
        }
    }
}
