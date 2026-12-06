using System.Collections.Generic;
using System.Linq;
using RainbowZoo.Animals;
using RainbowZoo.Core;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// One-shot builder that wires the per-habitat-type props (full + empty food bowl, toy, scenery -- low-poly FBX +
    /// base-colour texture under Assets/_Game/Models/Habitats/&lt;Type&gt;; Farm scenery is hay bales) into the game:
    /// importer settings, materials (cloned from the Unicorn's so they render like every other animal), a tiled
    /// ground material from &lt;Type&gt;_Ground.png, the burlap FoodBag prefab (Models/Props/FoodBag.fbx), a
    /// Habitat_&lt;Type&gt; prefab variant of Habitat_Base (bowl replaces the FoodDish primitive with a FoodBowlVisual
    /// that swaps full/empty, scenery parented under DecorationAnchor), and every species' AnimalDefinition
    /// (habitatPrefabOverride + toyAppearance). Idempotent: safe to re-run.
    /// </summary>
    public static class HabitatPropsBuilder
    {
        private const string ModelRoot = "Assets/_Game/Models/Habitats";
        private const string BaseHabitatPath = "Assets/_Game/Prefabs/Habitat_Base.prefab";
        private const string PrefabFolder = "Assets/_Game/Prefabs";
        private const string DataFolder = "Assets/_Game/Data";
        private const string TemplateMaterialPath = "Assets/Suriyun/Unicorn/Materials/Unicorn/Unicon00.mat";

        // Local-space placement inside Habitat_Base (floor is +/-2, top surface y=0.02; FoodDish sits at (-1.2,-1.2),
        // ToyDropPoint at (0,-1)). Scenery goes in the far (+Z) corner so it never hides the animal or the dish.
        private const float DishScale = 0.8f;
        private const float GroundTiles = 2f; // texture repeats across the 4x4 Floor (cube UVs are 0-1 per face)
        private static readonly Vector3 DishPosition = new Vector3(-1.2f, 0.02f, -1.2f);
        private static readonly Vector3 SceneryLocalPosition = new Vector3(1.1f, 0.02f, 0.6f); // anchor is at z=0.5 -> world z~1.1

        private static readonly string[] Types = { "Farm", "Woodland", "Jungle", "Savanna", "Wetland", "Desert", "Fantasy" };

        // Which species live in which habitat type (AnimalDefinition ids == asset names minus "AnimalDefinition_").
        // All mythicals (Unicorn, Whale, Mermaid, Dragon) share the Fantasy habitat. Run "Build Dragon Mythical"
        // first so AnimalDefinition_Dragon exists.
        private static readonly Dictionary<string, string[]> Species = new Dictionary<string, string[]>
        {
            ["Farm"] = new[] { "BullA", "BullB", "MuleA", "MuleB", "BoarA", "BoarB", "BuffaloA", "BuffaloB", "Bison_A", "Peacock" },
            ["Woodland"] = new[] { "BearA", "BearB", "Deer", "Elk_A", "Fox", "WolfA", "WolfB", "Raccoon", "Skunk", "SquirrelA", "SquirrelB", "Chipmunk_A", "Porcupine", "Possum_A", "Mole", "OwlA", "OwlB", "OwlC", "Koala", "Redpanda_A" },
            ["Jungle"] = new[] { "GorillaA", "GorillaB", "MonkeyA", "MonkeyB", "TigerA", "TigerB", "TigerC", "LeopardA", "LeopardB", "Sloth_A", "Anteater_A", "Anteater_B", "Pangolin_A", "Malayan_A", "ChameleonA", "ChameleonB", "Iguana_A", "Iguana_B" },
            ["Savanna"] = new[] { "Lion", "Lioness", "Giraffe", "ElephantA", "ElephantB", "Rhino", "Kangaroo" },
            ["Wetland"] = new[] { "Hippo", "CrocodileA", "CrocodileB", "Turtle", "Flamingo", "PlatypusA", "PlatypusB", "Otter_A" },
            ["Desert"] = new[] { "Camel_A", "Camel_B", "Armadillo_A", "Armadillo_B", "Meerkat" },
            ["Fantasy"] = new[] { "Unicorn", "Whale", "Mermaid", "Dragon" },
        };

        [MenuItem("Rainbow Zoo/Content/Build Habitat Props")]
        private static void BuildAll()
        {
            var template = AssetDatabase.LoadAssetAtPath<Material>(TemplateMaterialPath);
            var baseHabitat = AssetDatabase.LoadAssetAtPath<GameObject>(BaseHabitatPath);
            if (template == null || baseHabitat == null)
            {
                Debug.LogError($"[HabitatPropsBuilder] Missing template material ('{TemplateMaterialPath}') or base habitat ('{BaseHabitatPath}').");
                return;
            }

            // Feed/pet effects first, so every habitat variant can point at them.
            FoodPourVfxBuilder.Build();
            var juice = JuiceVfxBuilder.Build();
            var foodBag = BuildFoodBag(template);

            int built = 0, wired = 0;
            foreach (var type in Types)
            {
                var bowlFull = LoadProp(type, "FoodBowl_Full", template);
                var bowlEmpty = LoadProp(type, "FoodBowl_Empty", template);
                var toy = LoadProp(type, "Toy", template);
                var scenery = LoadProp(type, "Scenery", template);
                var ground = BuildGroundMaterial(type, template);
                if (bowlFull.mesh == null || bowlEmpty.mesh == null || toy.mesh == null || scenery.mesh == null || ground == null)
                {
                    Debug.LogError($"[HabitatPropsBuilder] {type}: one or more props (full/empty bowl, toy, scenery, ground texture) missing under {ModelRoot}/{type} -- skipped.");
                    continue;
                }

                var kit = new CareKitAssets
                {
                    foodBag = foodBag,
                    foodPour = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabFolder}/Vfx/FoodPour_{type}.prefab"),
                    petTool = BuildPetTool(type, template),
                    juice = juice,
                };
                var habitatPrefab = BuildHabitatVariant(type, baseHabitat, bowlFull, bowlEmpty, scenery, ground, kit);
                if (habitatPrefab == null) continue;
                built++;

                foreach (var id in Species[type])
                {
                    if (WireDefinition(id, habitatPrefab, toy)) wired++;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[HabitatPropsBuilder] Built {built} habitat prefabs, wired {wired} AnimalDefinitions (habitat override + toy skin).");
        }

        private struct Prop
        {
            public Mesh mesh;
            public Material material;
        }

        private static Prop LoadProp(string type, string kind, Material template) =>
            LoadPropAt($"{ModelRoot}/{type}", $"{type}_{kind}", template);

        private static Prop LoadPropAt(string dir, string name, Material template)
        {
            string fbx = $"{dir}/{name}.fbx";
            string texPath = $"{dir}/{name}_BaseColor.png";

            AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(fbx) is ModelImporter importer)
            {
                importer.materialImportMode = ModelImporterMaterialImportMode.None;
                importer.animationType = ModelImporterAnimationType.None;
                importer.importAnimation = false;
                importer.importBlendShapes = false;
                importer.importCameras = false;
                importer.importLights = false;
                importer.isReadable = false;
                importer.SaveAndReimport();
            }

            var mesh = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().FirstOrDefault();
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (mesh == null || texture == null) return default;

            string matPath = $"{dir}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (material == null)
            {
                material = new Material(template);
                AssetDatabase.CreateAsset(material, matPath);
            }

            foreach (var prop in material.GetTexturePropertyNames()) material.SetTexture(prop, null);
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
            EditorUtility.SetDirty(material);

            return new Prop { mesh = mesh, material = material };
        }

        /// <summary>Seamless ground texture -> tiled material for the habitat's Floor (null if the texture is missing).</summary>
        private static Material BuildGroundMaterial(string type, Material template)
        {
            string dir = $"{ModelRoot}/{type}";
            string texPath = $"{dir}/{type}_Ground.png";
            AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(texPath) is TextureImporter importer)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.mipmapEnabled = true;
                importer.maxTextureSize = 512;
                importer.SaveAndReimport();
            }
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (texture == null) return null;

            string matPath = $"{dir}/{type}_Ground.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (material == null)
            {
                material = new Material(template);
                AssetDatabase.CreateAsset(material, matPath);
            }

            foreach (var prop in material.GetTexturePropertyNames()) material.SetTexture(prop, null);
            var tiling = new Vector2(GroundTiles, GroundTiles);
            foreach (var slot in new[] { "_BaseMap", "_MainTex" })
            {
                if (!material.HasProperty(slot)) continue;
                material.SetTexture(slot, texture);
                material.SetTextureScale(slot, tiling);
            }
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>What a habitat's HabitatCareKit points at (any of these may be null; the runtime falls back gracefully).</summary>
        private struct CareKitAssets
        {
            public GameObject foodBag;
            public GameObject foodPour;
            public GameObject petTool;
            public JuiceVfxLibrary juice;
        }

        /// <summary>
        /// The habitat's brush/sponge for the Pet animation: &lt;Type&gt;_PetTool.fbx (+ _BaseColor.png) under the habitat's
        /// model folder -> Prefabs/PetTools/PetTool_&lt;Type&gt;.prefab (null, with a warning, if the model isn't there yet).
        /// </summary>
        private static GameObject BuildPetTool(string type, Material template)
        {
            var tool = LoadProp(type, "PetTool", template);
            if (tool.mesh == null)
            {
                Debug.LogWarning($"[HabitatPropsBuilder] {type}: no {type}_PetTool.fbx/_BaseColor.png under {ModelRoot}/{type} -- Pet will use the debug burst for this habitat.");
                return null;
            }

            const string folder = PrefabFolder + "/PetTools";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(PrefabFolder, "PetTools");

            var go = new GameObject($"PetTool_{type}");
            go.AddComponent<MeshFilter>().sharedMesh = tool.mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = tool.material;
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{folder}/PetTool_{type}.prefab");
            Object.DestroyImmediate(go);
            return prefab;
        }

        /// <summary>Burlap food-bag prop (for the bowl-filling animation): imports the FBX and saves FoodBag.prefab.</summary>
        private static GameObject BuildFoodBag(Material template)
        {
            const string dir = "Assets/_Game/Models/Props";
            const string fbx = dir + "/FoodBag.fbx";
            const string prefabPath = "Assets/_Game/Prefabs/FoodBag.prefab";
            if (AssetDatabase.LoadAssetAtPath<Object>(fbx) == null)
            {
                Debug.LogWarning($"[HabitatPropsBuilder] No food bag at '{fbx}' -- skipped.");
                return null;
            }
            var bag = LoadPropAt(dir, "FoodBag", template);
            if (bag.mesh == null) return null;

            var go = new GameObject("FoodBag");
            go.AddComponent<MeshFilter>().sharedMesh = bag.mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = bag.material;

            // Where the food comes out: the middle of the open top (FoodPour_* VFX prefabs get parented/placed here).
            var pourPoint = new GameObject("PourPoint");
            pourPoint.transform.SetParent(go.transform, false);
            var bounds = bag.mesh.bounds;
            pourPoint.transform.localPosition = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            Object.DestroyImmediate(go);
            return prefab;
        }

        private static GameObject BuildHabitatVariant(string type, GameObject baseHabitat, Prop bowlFull, Prop bowlEmpty, Prop scenery, Material ground, CareKitAssets kitAssets)
        {
            if (!AssetDatabase.IsValidFolder(PrefabFolder)) AssetDatabase.CreateFolder("Assets/_Game", "Prefabs");

            // Instance of the base prefab, so saving it as a new asset produces a prefab *variant*: later edits to
            // Habitat_Base (walls, floor, drop point) still flow through to every habitat type.
            var root = (GameObject)PrefabUtility.InstantiatePrefab(baseHabitat);
            try
            {
                var dish = root.transform.Find("FoodDish");
                var anchor = root.transform.Find("DecorationAnchor");
                if (dish == null || anchor == null)
                {
                    Debug.LogError($"[HabitatPropsBuilder] Habitat_Base is missing FoodDish or DecorationAnchor -- can't build Habitat_{type}.");
                    return null;
                }

                // Food bowl: swap the cylinder primitive's mesh/material; keep the object (HabitatRuntime finds it by name).
                // FoodBowlVisual keeps both the full and empty versions so feed animations can swap between them;
                // bowls are empty until the feed bag fills them.
                dish.GetComponent<MeshFilter>().sharedMesh = bowlEmpty.mesh;
                dish.GetComponent<MeshRenderer>().sharedMaterial = bowlEmpty.material;
                dish.localPosition = DishPosition;
                dish.localScale = Vector3.one * DishScale;
                foreach (var c in dish.GetComponents<Collider>()) Object.DestroyImmediate(c);
                var box = dish.gameObject.AddComponent<BoxCollider>();
                box.isTrigger = true; // same as the primitive's: InputRouter raycasts still hit it, the animal walks through
                var bounds = bowlFull.mesh.bounds;
                bounds.Encapsulate(bowlEmpty.mesh.bounds);
                box.center = bounds.center;
                box.size = bounds.size;
                var visual = dish.gameObject.GetComponent<FoodBowlVisual>();
                if (visual == null) visual = dish.gameObject.AddComponent<FoodBowlVisual>();
                visual.Configure(bowlEmpty.mesh, bowlEmpty.material, bowlFull.mesh, bowlFull.material);

                // Ground: the shared Floor cube gets this habitat's seamless tiling texture.
                var floor = root.transform.Find("Floor");
                if (floor != null) floor.GetComponent<MeshRenderer>().sharedMaterial = ground;
                else Debug.LogWarning($"[HabitatPropsBuilder] Habitat_Base has no Floor -- Habitat_{type} keeps the default ground.");

                // Scenery: render-only (no collider), on Ignore Raycast so taps pass through to Floor/FoodDish, and
                // excluded from the habitat's NavMesh bake so animals don't path across its roof.
                int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
                var prop = new GameObject($"Scenery_{type}");
                prop.transform.SetParent(anchor, false);
                prop.transform.localPosition = SceneryLocalPosition;
                prop.layer = ignoreRaycast;
                prop.AddComponent<MeshFilter>().sharedMesh = scenery.mesh;
                var renderer = prop.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = scenery.material;

                // Feed bag, pour VFX, pet tool and juice particles for this habitat (read by HabitatRuntime / FeedBagFx / PetToolFx).
                var careKit = root.GetComponent<HabitatCareKit>();
                if (careKit == null) careKit = root.AddComponent<HabitatCareKit>();
                careKit.Configure(kitAssets.foodBag, kitAssets.foodPour, kitAssets.petTool, kitAssets.juice);

                var surface = root.GetComponent<NavMeshSurface>();
                if (surface != null) surface.layerMask = ~(1 << ignoreRaycast);

                string path = $"{PrefabFolder}/Habitat_{type}.prefab";
                var saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
                if (!success)
                {
                    Debug.LogError($"[HabitatPropsBuilder] Failed to save {path}.");
                    return null;
                }
                return saved;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static bool WireDefinition(string id, GameObject habitatPrefab, Prop toy)
        {
            var definition = AssetDatabase.LoadAssetAtPath<AnimalDefinition>($"{DataFolder}/AnimalDefinition_{id}.asset");
            if (definition == null)
            {
                Debug.LogWarning($"[HabitatPropsBuilder] No AnimalDefinition_{id}.asset -- skipped.");
                return false;
            }

            var so = new SerializedObject(definition);
            so.FindProperty("habitatPrefabOverride").objectReferenceValue = habitatPrefab;
            so.FindProperty("toyAppearance.mesh").objectReferenceValue = toy.mesh;
            var materials = so.FindProperty("toyAppearance.materials");
            materials.arraySize = 1;
            materials.GetArrayElementAtIndex(0).objectReferenceValue = toy.material;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(definition);
            return true;
        }
    }
}
