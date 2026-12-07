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
        // Texture repeats across the 4x4 Floor (cube UVs are 0-1 per face). Positive tiling = the art as authored (a 180 degree
        // turn via negative tiling was tried and looked worse).
        private const float GroundTiles = 0.75f;
        private const float NavBlockPadding = 0.05f; // extra margin around a prop's footprint carved out of the NavMesh (the agent radius adds its own)
        // Scenery turn about the vertical (degrees). The generated scenery models face away from the game camera as authored, so every
        // habitat turns its scenery a half turn (checked on the Jungle palm with a render from the game camera, and on the Fantasy crystals,
        // which were reported still facing away at 0). Per-type overrides go in the dictionary.
        private const float DefaultSceneryYaw = 180f;
        private static readonly Dictionary<string, float> SceneryYaw = new Dictionary<string, float>();
        // Scenery sunk into the floor (metres): the crystals sit too proud of the ground otherwise.
        private static readonly Dictionary<string, float> ScenerySink = new Dictionary<string, float> { ["Fantasy"] = 0.12f };
        // Toon outline colour: the toon shader multiplies it by the base colour, so white (the Unicorn template's value) draws the
        // outline as the *undarkened* base colour -- lighter than the shaded surface beside it, i.e. a glow. A dark tone gives the
        // usual darkened edge between overlapping shapes.
        private static readonly Color ToonOutlineColor = new Color(0.30f, 0.20f, 0.27f, 1f);
        // What the toon shader multiplies a prop's own colours by in shadow (a cool, slightly purple darkening).
        private static readonly Color ToonShadeTint = new Color(0.62f, 0.56f, 0.72f, 1f);

        // Pet tool: extra rotation after it is turned to face the camera (Euler degrees, tool frame) and a per-habitat size multiplier.
        // Fantasy: (90,0,0) tips the flat hairbrush so its bristles point down at the animal's back.
        private static readonly Dictionary<string, Vector3> PetToolEuler = new Dictionary<string, Vector3> { ["Fantasy"] = new Vector3(90f, 0f, 0f) };
        private static readonly Dictionary<string, float> PetToolScale = new Dictionary<string, float> { ["Savanna"] = 0.3f, ["Wetland"] = 0.8f };

        // Juice particles that play around each habitat type's toy (thrown / picked up / dropped).
        private static readonly Dictionary<string, JuiceKind> ToyJuice = new Dictionary<string, JuiceKind>
        {
            ["Farm"] = JuiceKind.Feather, ["Woodland"] = JuiceKind.PawPrint, ["Jungle"] = JuiceKind.Leaf, ["Savanna"] = JuiceKind.PuffCloud,
            ["Wetland"] = JuiceKind.Droplet, ["Desert"] = JuiceKind.Flower, ["Fantasy"] = JuiceKind.Rainbow,
        };
        private static readonly Vector3 DishPosition = new Vector3(-1.2f, 0.02f, -1.2f);
        private static readonly Vector3 SceneryLocalPosition = new Vector3(1.1f, 0.02f, 0.6f); // anchor is at z=0.5 -> world z~1.1

        private static readonly string[] Types = { "Farm", "Woodland", "Jungle", "Savanna", "Wetland", "Desert", "Fantasy" };

        // Which species live in which habitat type. An id is the asset name minus "AnimalDefinition_"; the same id is
        // also matched against the older hand-made "NewAnimalDefinition_<id>" assets (CatA, ElephantA, OstrichA, PossumA,
        // TigerA, ZebraA), which are in the roster too and would otherwise be left on the plain base habitat.
        // All mythicals (Unicorn, Whale, Mermaid, Dragon) share the Fantasy habitat. Run "Build Dragon Mythical"
        // first so AnimalDefinition_Dragon exists.
        private static readonly string[] DefinitionPrefixes = { "AnimalDefinition_", "NewAnimalDefinition_" };
        private static readonly Dictionary<string, string[]> Species = new Dictionary<string, string[]>
        {
            ["Farm"] = new[] { "BullA", "BullB", "MuleA", "MuleB", "BoarA", "BoarB", "BuffaloA", "BuffaloB", "Bison_A", "Peacock", "CatA" },
            ["Woodland"] = new[] { "BearA", "BearB", "Deer", "Elk_A", "Fox", "WolfA", "WolfB", "Raccoon", "Skunk", "SquirrelA", "SquirrelB", "Chipmunk_A", "Porcupine", "Possum_A", "PossumA", "Mole", "OwlA", "OwlB", "OwlC", "Koala", "Redpanda_A" },
            ["Jungle"] = new[] { "GorillaA", "GorillaB", "MonkeyA", "MonkeyB", "TigerA", "TigerB", "TigerC", "LeopardA", "LeopardB", "Sloth_A", "Anteater_A", "Anteater_B", "Pangolin_A", "Malayan_A", "ChameleonA", "ChameleonB", "Iguana_A", "Iguana_B" },
            ["Savanna"] = new[] { "Lion", "Lioness", "Giraffe", "ElephantA", "ElephantB", "Rhino", "Kangaroo", "ZebraA", "OstrichA" },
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
                var fillMesh = LoadMeshOnly($"{ModelRoot}/{type}/{type}_FoodFill.fbx"); // the food alone, fitted into the empty bowl (Tools/Blender/bowlfill.py)
                var toy = LoadProp(type, "Toy", template);
                var scenery = LoadProp(type, "Scenery", template);
                var ground = BuildGroundMaterial(type, template);
                if (bowlFull.mesh == null || fillMesh == null || bowlEmpty.mesh == null || toy.mesh == null || scenery.mesh == null || ground == null)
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
                    petToolEuler = PetToolEuler.TryGetValue(type, out var euler) ? euler : Vector3.zero,
                    toyJuice = ToyJuice[type],
                    petToolScale = PetToolScale.TryGetValue(type, out var toolScale) ? toolScale : 1f,
                };
                var habitatPrefab = BuildHabitatVariant(type, baseHabitat, bowlFull, fillMesh, bowlEmpty, scenery, ground, kit);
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

        internal struct Prop
        {
            public Mesh mesh;
            public Material material;
        }

        private static Prop LoadProp(string type, string kind, Material template) =>
            LoadPropAt($"{ModelRoot}/{type}", $"{type}_{kind}", template);

        internal static Prop LoadPropAt(string dir, string name, Material template)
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
            ApplyToonOutline(material);
            ApplyToonShading(material, texture, glows: name == "Fantasy_Scenery");
            EditorUtility.SetDirty(material);

            return new Prop { mesh = mesh, material = material };
        }

        /// <summary>Just the first mesh in an FBX, imported with the same settings as the other props (no material needed).</summary>
        private static Mesh LoadMeshOnly(string fbx)
        {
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
            return AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Mesh>().FirstOrDefault();
        }

        /// <summary>
        /// The Unicorn template's toon shading leaves the 2nd shade colour white, so the darkest parts of a prop (the underside of
        /// tree foliage, say) render as a flat white patch -- and its rim light adds a white glow around silhouettes. Makes the
        /// shaded areas a darkened version of the prop's own colours instead, and drops the rim light. Props that are meant to glow
        /// (the Fantasy crystals) keep the template look.
        /// </summary>
        internal static void ApplyToonShading(Material material, Texture texture, bool glows = false)
        {
            if (glows || texture == null) return;
            if (material.HasProperty("_RimLight")) material.SetFloat("_RimLight", 0f);
            if (material.HasProperty("_Use_BaseAs1st")) material.SetFloat("_Use_BaseAs1st", 0f);
            if (material.HasProperty("_1st_ShadeMap")) material.SetTexture("_1st_ShadeMap", texture);
            if (material.HasProperty("_1st_ShadeColor")) material.SetColor("_1st_ShadeColor", ToonShadeTint);
            if (material.HasProperty("_Use_1stAs2nd")) material.SetFloat("_Use_1stAs2nd", 1f);
        }

        /// <summary>Darkens the toon shader's outline (see <see cref="ToonOutlineColor"/>). Also used for the Dragon's material.</summary>
        internal static void ApplyToonOutline(Material material)
        {
            if (material.HasProperty("_Outline_Color")) material.SetColor("_Outline_Color", ToonOutlineColor);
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
            // The floor is a flat slab: an outline hull around it would only draw a stray border.
            if (material.HasProperty("_Outline_Width")) material.SetFloat("_Outline_Width", 0f);
            ApplyToonShading(material, texture);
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
            public Vector3 petToolEuler;
            public JuiceKind toyJuice;
            public float petToolScale;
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

        private static GameObject BuildHabitatVariant(string type, GameObject baseHabitat, Prop bowlFull, Mesh fillMesh, Prop bowlEmpty, Prop scenery, Material ground, CareKitAssets kitAssets)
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
                var bounds = bowlEmpty.mesh.bounds;
                bounds.Encapsulate(fillMesh.bounds);
                box.center = bounds.center;
                box.size = bounds.size;
                var visual = dish.gameObject.GetComponent<FoodBowlVisual>();
                if (visual == null) visual = dish.gameObject.AddComponent<FoodBowlVisual>();
                visual.Configure(bowlEmpty.mesh, bowlEmpty.material, fillMesh, bowlFull.material); // the food-only fill uses the full bowl's texture/UVs

                // Ground: the shared Floor cube gets this habitat's seamless tiling texture.
                var floor = root.transform.Find("Floor");
                if (floor != null) floor.GetComponent<MeshRenderer>().sharedMaterial = ground;
                else Debug.LogWarning($"[HabitatPropsBuilder] Habitat_Base has no Floor -- Habitat_{type} keeps the default ground.");

                // Scenery: render-only (no collider), on Ignore Raycast so taps pass through to Floor/FoodDish, and
                // excluded from the habitat's NavMesh bake so animals don't path across its roof.
                int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");
                var prop = new GameObject($"Scenery_{type}");
                prop.transform.SetParent(anchor, false);
                float yaw = SceneryYaw.TryGetValue(type, out var yawOverride) ? yawOverride : DefaultSceneryYaw;
                var sceneryPosition = SceneryLocalPosition + Vector3.down * (ScenerySink.TryGetValue(type, out var sink) ? sink : 0f);
                prop.transform.localPosition = sceneryPosition;
                prop.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                prop.layer = ignoreRaycast;
                prop.AddComponent<MeshFilter>().sharedMesh = scenery.mesh;
                var renderer = prop.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = scenery.material;

                // Feed bag, pour VFX, pet tool and juice particles for this habitat (read by HabitatRuntime / FeedBagFx / PetToolFx).
                var careKit = root.GetComponent<HabitatCareKit>();
                if (careKit == null) careKit = root.AddComponent<HabitatCareKit>();
                careKit.Configure(kitAssets.foodBag, kitAssets.foodPour, kitAssets.petTool, kitAssets.juice, kitAssets.petToolEuler, kitAssets.petToolScale);
                careKit.SetToyJuice(kitAssets.toyJuice);

                // Animals walk around the bowl and the scenery, not through them: carve each footprint out of the
                // habitat's NavMesh bake with a "Not Walkable" modifier volume. (The scenery's own mesh is excluded from
                // the bake above, so it can't block on its own; volumes also don't need readable meshes at runtime.)
                AddNavBlock(root.transform, "NavBlock_FoodBowl", dish.localPosition, bounds, DishScale);
                // A half turn about the scenery's own origin mirrors its footprint centre in X and Z; no turn leaves it as is.
                var sceneryBounds = scenery.mesh.bounds;
                if (Mathf.Abs(Mathf.DeltaAngle(yaw, 180f)) < 1f)
                {
                    sceneryBounds.center = new Vector3(-sceneryBounds.center.x, sceneryBounds.center.y, -sceneryBounds.center.z);
                }
                AddNavBlock(anchor, $"NavBlock_Scenery_{type}", sceneryPosition, sceneryBounds, 1f);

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

        /// <summary>
        /// Adds a box that marks its footprint "Not Walkable" in the habitat's NavMesh bake. <paramref name="localOrigin"/>
        /// is the prop's position in <paramref name="parent"/>'s space and <paramref name="meshBounds"/> its mesh bounds
        /// (scaled by <paramref name="propScale"/>); the box reaches from just under the floor up past the prop's top so
        /// nothing can walk under or over it.
        /// </summary>
        private static void AddNavBlock(Transform parent, string name, Vector3 localOrigin, Bounds meshBounds, float propScale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localOrigin;

            float bottom = -0.2f;
            float top = meshBounds.max.y * propScale + 0.3f;
            var volume = go.AddComponent<NavMeshModifierVolume>();
            volume.area = 1; // built-in "Not Walkable"
            volume.center = new Vector3(meshBounds.center.x * propScale, (bottom + top) * 0.5f, meshBounds.center.z * propScale);
            volume.size = new Vector3(meshBounds.size.x * propScale + NavBlockPadding * 2f, top - bottom, meshBounds.size.z * propScale + NavBlockPadding * 2f);
        }

        private static bool WireDefinition(string id, GameObject habitatPrefab, Prop toy)
        {
            bool wiredAny = false;
            foreach (var prefix in DefinitionPrefixes)
            {
                var definition = AssetDatabase.LoadAssetAtPath<AnimalDefinition>($"{DataFolder}/{prefix}{id}.asset");
                if (definition == null) continue;

                var so = new SerializedObject(definition);
                so.FindProperty("habitatPrefabOverride").objectReferenceValue = habitatPrefab;
                so.FindProperty("toyAppearance.mesh").objectReferenceValue = toy.mesh;
                var materials = so.FindProperty("toyAppearance.materials");
                materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).objectReferenceValue = toy.material;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(definition);
                wiredAny = true;
            }

            if (!wiredAny) Debug.LogWarning($"[HabitatPropsBuilder] No AnimalDefinition_{id}.asset (or NewAnimalDefinition_{id}.asset) -- skipped.");
            return wiredAny;
        }
    }
}
