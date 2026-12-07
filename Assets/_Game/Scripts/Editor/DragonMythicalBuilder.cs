using System.Collections.Generic;
using System.Linq;
using RainbowZoo.Core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// One-shot builder that takes the rigged Dragon.fbx (Blender-authored skeleton + Idle/Walk/Run/Eat/Rest/Jump
    /// clips, Hyper3D mesh/texture) and wires it into the game as a mythical animal: importer settings, material
    /// (cloned from the Unicorn's so it renders like every other animal), Animator Controller (cloned from the
    /// Mermaid's state machine -- same Base/Idle/Eat/Rest/Move/Jump contract ControllerPetZoo hardcodes), Agent
    /// prefab, AnimalDefinition and AnimalRoster entry. Idempotent: safe to re-run.
    /// </summary>
    public static class DragonMythicalBuilder
    {
        private const string ModelDir = "Assets/_Game/Models/Dragon";
        private const string FbxPath = ModelDir + "/Dragon.fbx";
        private const string TexturePath = ModelDir + "/Dragon_BaseColor.jpg";
        private const string MaterialPath = ModelDir + "/Dragon.mat";
        private const string TemplateControllerPath = "Assets/_Game/Animators/Controller_Mermaid.controller";
        private const string ControllerPath = "Assets/_Game/Animators/Controller_Dragon.controller";
        private const string TemplateMaterialPath = "Assets/Suriyun/Unicorn/Materials/Unicorn/Unicon00.mat";
        private const string DefinitionPath = "Assets/_Game/Data/AnimalDefinition_Dragon.asset";
        private const string RosterPath = "Assets/_Game/Data/AnimalRoster.asset";
        private const string PrefabPath = "Assets/_Game/Prefabs/Agent-Dragon.prefab";

        private static readonly string[] LoopingClips = { "Idle", "Walk", "Run", "Rest" };
        private static readonly string[] RequiredClips = { "Idle", "Walk", "Run", "Eat", "Rest", "Jump" };

        [MenuItem("Rainbow Zoo/Content/Build Dragon Mythical")]
        private static void BuildAll()
        {
            if (!ConfigureImporter()) return;
            var material = BuildMaterial();
            if (material == null) return;
            var controller = BuildController();
            if (controller == null) return;

            MythicalAgentPrefabBuilder.Build("Agent-Dragon", FbxPath, ControllerPath, material);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) { Debug.LogError("[DragonMythicalBuilder] Agent-Dragon prefab wasn't created."); return; }

            AddFlight(prefab);
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);

            var definition = BuildDefinition(prefab);
            AddToRoster(definition);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorGUIUtility.PingObject(definition);
            Debug.Log("[DragonMythicalBuilder] Dragon built: Agent-Dragon prefab, Controller_Dragon, AnimalDefinition_Dragon, added to AnimalRoster.");
        }

        private static bool ConfigureImporter()
        {
            AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(FbxPath) is not ModelImporter importer)
            {
                Debug.LogError($"[DragonMythicalBuilder] No ModelImporter at '{FbxPath}'. Is Dragon.fbx in the project?");
                return false;
            }

            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = true;
            importer.optimizeGameObjects = false; // the Head bone must stay addressable as the toy attachment point
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;

            var found = importer.defaultClipAnimations.Select(c => c.name).ToArray();
            Debug.Log($"[DragonMythicalBuilder] Clips found in FBX: {string.Join(", ", found)}");

            var clips = new List<ModelImporterClipAnimation>();
            foreach (var clip in importer.defaultClipAnimations)
            {
                // Blender may name takes "Armature|Action"; keep just the action name.
                string clean = clip.name.Contains("|") ? clip.name.Substring(clip.name.LastIndexOf('|') + 1) : clip.name;
                if (!RequiredClips.Contains(clean)) continue;
                clip.name = clean;
                clip.loopTime = LoopingClips.Contains(clean);
                clip.loopPose = clip.loopTime;
                clips.Add(clip);
            }

            var missing = RequiredClips.Where(r => clips.All(c => c.name != r)).ToArray();
            if (missing.Length > 0)
            {
                Debug.LogError($"[DragonMythicalBuilder] Missing clips in Dragon.fbx: {string.Join(", ", missing)}. Found: {string.Join(", ", found)}");
                return false;
            }

            importer.clipAnimations = clips.ToArray();
            importer.SaveAndReimport();
            return true;
        }

        private static Material BuildMaterial()
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
            var template = AssetDatabase.LoadAssetAtPath<Material>(TemplateMaterialPath);
            if (texture == null || template == null)
            {
                Debug.LogError($"[DragonMythicalBuilder] Missing texture ('{TexturePath}') or template material ('{TemplateMaterialPath}').");
                return null;
            }

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(template);
                AssetDatabase.CreateAsset(material, MaterialPath);
            }

            // Start from the Unicorn's (the game's standard animal look) but drop its texture slots.
            foreach (var prop in material.GetTexturePropertyNames()) material.SetTexture(prop, null);
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
            HabitatPropsBuilder.ApplyToonOutline(material); // dark outline instead of the template's white (which glows)
            // The Hyper3D body has parts that touch (wings, legs, tail against the torso); at the standard width the outline hull of one part
            // pokes through its neighbour as dark triangles when the dragon moves, so keep the edge thin.
            if (material.HasProperty("_Outline_Width")) material.SetFloat("_Outline_Width", 1.5f);
            HabitatPropsBuilder.ApplyToonShading(material, texture); // shadows = darkened colours, not the template's flat white
            EditorUtility.SetDirty(material);
            return material;
        }

        private static AnimatorController BuildController()
        {
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) == null &&
                !AssetDatabase.CopyAsset(TemplateControllerPath, ControllerPath))
            {
                Debug.LogError($"[DragonMythicalBuilder] Couldn't copy '{TemplateControllerPath}' to '{ControllerPath}'.");
                return null;
            }

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var clips = AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__"))
                .ToDictionary(c => c.name, c => c);

            foreach (var required in RequiredClips)
            {
                if (!clips.ContainsKey(required))
                {
                    Debug.LogError($"[DragonMythicalBuilder] Imported Dragon.fbx has no '{required}' clip. Have: {string.Join(", ", clips.Keys)}");
                    return null;
                }
            }

            foreach (var child in controller.layers[0].stateMachine.states)
            {
                var state = child.state;
                switch (state.name)
                {
                    case "Idle": state.motion = clips["Idle"]; break;
                    case "Eat": state.motion = clips["Eat"]; break;
                    case "Rest": state.motion = clips["Rest"]; break;
                    case "Jump": state.motion = clips["Jump"]; break;
                    case "Move":
                        if (state.motion is BlendTree tree)
                        {
                            var kids = tree.children; // thresholds 0 / 0.2 / 1 inherited from the template
                            kids[0].motion = clips["Idle"];
                            kids[1].motion = clips["Walk"];
                            kids[2].motion = clips["Run"];
                            tree.children = kids;
                            EditorUtility.SetDirty(tree);
                        }
                        break;
                }
                EditorUtility.SetDirty(state);
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        /// <summary>The Dragon flies (rises up to 1 m) while it runs; see <see cref="RainbowZoo.Animals.FlightHover"/>.</summary>
        private static void AddFlight(GameObject prefabAsset)
        {
            string path = AssetDatabase.GetAssetPath(prefabAsset);
            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (contents.GetComponent<RainbowZoo.Animals.FlightHover>() == null)
                {
                    contents.AddComponent<RainbowZoo.Animals.FlightHover>();
                }
                PrefabUtility.SaveAsPrefabAsset(contents, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static AnimalDefinition BuildDefinition(GameObject prefab)
        {
            var definition = AssetDatabase.LoadAssetAtPath<AnimalDefinition>(DefinitionPath);
            if (definition == null)
            {
                definition = ScriptableObject.CreateInstance<AnimalDefinition>();
                AssetDatabase.CreateAsset(definition, DefinitionPath);
            }

            var head = prefab.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Head");
            if (head == null) Debug.LogWarning("[DragonMythicalBuilder] No 'Head' bone found for the toy attachment point; leaving it unset.");

            var so = new SerializedObject(definition);
            so.FindProperty("id").stringValue = "Dragon";
            so.FindProperty("displayName").stringValue = "Dragon";
            so.FindProperty("animalPrefab").objectReferenceValue = prefab;
            so.FindProperty("attachmentPoint").objectReferenceValue = head;
            so.FindProperty("isMythical").boolValue = true;
            so.FindProperty("rarityTag").stringValue = "standard";
            so.FindProperty("isIntroductory").boolValue = false;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(definition);
            return definition;
        }

        private static void AddToRoster(AnimalDefinition definition)
        {
            var roster = AssetDatabase.LoadAssetAtPath<AnimalRoster>(RosterPath);
            if (roster == null) { Debug.LogError($"[DragonMythicalBuilder] No AnimalRoster at '{RosterPath}'."); return; }

            var so = new SerializedObject(roster);
            var list = so.FindProperty("animals");
            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == definition) return; // already registered
            }
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = definition;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(roster);
        }
    }
}
