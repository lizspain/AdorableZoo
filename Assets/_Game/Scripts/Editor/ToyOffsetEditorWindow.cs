using System.Collections.Generic;
using System.Linq;
using RainbowZoo.Core;
using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// Rainbow Zoo > Content > Toy Offsets > Toy Offset Editor.
    ///
    /// Pick an animal from the list and a copy of it appears in the Scene view with the toy where it will be
    /// carried. Drag the yellow-ringed toy's arrows (they point along the animal's own forward / up / right),
    /// type numbers, or use the nudge buttons; optionally pose the animal in its run clip, since that's the
    /// pose it carries the toy in. Save writes the position onto the AnimalDefinition (marking it HandTuned so
    /// Auto-Place never overwrites it) and, by default, onto any twin definitions that use the same model.
    ///
    /// The preview copy is DontSave, can't be clicked in the Scene view, and is destroyed when you switch
    /// animal, close the window, enter Play Mode or recompile -- it never ends up in the scene file.
    /// </summary>
    public sealed class ToyOffsetEditorWindow : EditorWindow
    {
        private const string PreviewPrefix = "[Preview] ToyOffset ";

        [SerializeField] private Vector3 previewPosition = new Vector3(0f, 0f, -60f);
        [SerializeField] private float nudgeStep = 0.02f;
        [SerializeField] private bool saveToTwins = true;
        [SerializeField] private string search = "";
        [SerializeField] private bool usePose = true;

        private List<AnimalDefinition> definitions = new List<AnimalDefinition>();
        private Vector2 listScroll;
        private Vector2 detailScroll;
        private AnimalDefinition definition;

        private GameObject previewAnimalRoot;
        private GameObject previewToy;
        private Transform bone;
        private bool useSnoutTip;
        private List<(Transform t, Vector3 p, Quaternion r, Vector3 s)> bindPose;

        private Animator previewAnimator;
        private AnimationClip[] clips = new AnimationClip[0];
        private int clipIndex;
        private float clipTime;

        private static GUIStyle tagStyle;

        [MenuItem(ToyOffsetAutoPlacer.MenuRoot + "Toy Offset Editor", priority = 0)]
        public static void Open()
        {
            GetWindow<ToyOffsetEditorWindow>("Toy Offset Editor");
        }

        private void OnEnable()
        {
            minSize = new Vector2(560f, 420f);
            DestroyOrphanedPreviews();
            RefreshList();
            SceneView.duringSceneGui += OnSceneGUI;
            Undo.undoRedoPerformed += OnUndoRedo;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            ClearPreview();
        }

        private void OnUndoRedo() => Repaint();

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) ClearPreview();
        }

        private void RefreshList()
        {
            definitions = ToyOffsetAutoPlacer.LoadAllDefinitions();
        }

        // ---------------------------------------------------------------- GUI

        private void OnGUI()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("Exit Play Mode to edit toy positions.", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawList();
                using (new EditorGUILayout.VerticalScope())
                {
                    detailScroll = EditorGUILayout.BeginScrollView(detailScroll);
                    DrawDetail();
                    EditorGUILayout.EndScrollView();
                }
            }
        }

        private void DrawList()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(230f)))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
                    if (GUILayout.Button("↻", GUILayout.Width(24f))) RefreshList();
                }

                if (tagStyle == null)
                {
                    tagStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
                }

                listScroll = EditorGUILayout.BeginScrollView(listScroll);
                foreach (var d in definitions)
                {
                    if (d == null) continue;
                    var label = string.IsNullOrEmpty(d.DisplayName) ? d.name : d.DisplayName;
                    if (!string.IsNullOrEmpty(search) &&
                        label.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) < 0 &&
                        (d.Id ?? "").IndexOf(search, System.StringComparison.OrdinalIgnoreCase) < 0) continue;

                    var rect = EditorGUILayout.GetControlRect(GUILayout.Height(18f));
                    if (d == definition) EditorGUI.DrawRect(rect, new Color(0.24f, 0.48f, 0.9f, 0.35f));
                    var (tag, color) = Status(d);
                    var oldColor = GUI.contentColor;
                    GUI.contentColor = color;
                    GUI.Label(rect, tag, tagStyle);
                    GUI.contentColor = oldColor;
                    if (GUI.Button(rect, label + "  ", EditorStyles.label)) Select(d);
                }
                EditorGUILayout.EndScrollView();

                EditorGUILayout.LabelField("starter / hand-tuned: kept by Auto-Place", EditorStyles.miniLabel);
            }
        }

        private void DrawDetail()
        {
            if (definition == null)
            {
                EditorGUILayout.HelpBox(
                    "Pick an animal on the left. A copy appears in the Scene view with its toy; drag the toy's arrows " +
                    "(they follow the animal's forward / up / right), then Save.\n\n" +
                    "Tip: run Rainbow Zoo > Content > Toy Offsets > Auto-Place Unset Animals first, so every animal starts somewhere sensible.",
                    MessageType.Info);
                previewPosition = EditorGUILayout.Vector3Field("Preview spot in scene", previewPosition);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("◀ Prev", GUILayout.Width(70f))) Step(-1);
                GUILayout.Label(definition.DisplayName, EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Next ▶", GUILayout.Width(70f))) Step(1);
            }

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Definition", definition, typeof(AnimalDefinition), false);
                EditorGUILayout.TextField("Carry bone", bone != null ? bone.name : "(none: toy rides on the animal's root)");
                EditorGUILayout.TextField("Offset source", Status(definition).tag);
            }

            if (previewAnimalRoot == null)
            {
                if (GUILayout.Button("Show Preview")) SpawnPreview();
                return;
            }

            if (bone == null)
            {
                EditorGUILayout.HelpBox("This animal has no carry bone, so the toy rides at its feet. Run Rainbow Zoo > Content > Assign Toy Attachment Points first.", MessageType.Warning);
            }

            EditorGUILayout.Space();
            DrawPose();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Toy position", EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            useSnoutTip = EditorGUILayout.ToggleLeft("Find the beak/snout tip automatically at runtime (ignores the position below)", useSnoutTip);
            if (EditorGUI.EndChangeCheck()) ApplyToyPlacement(fromDefinition: false);

            using (new EditorGUI.DisabledScope(useSnoutTip))
            {
                var toy = previewToy.transform;
                EditorGUI.BeginChangeCheck();
                var pos = EditorGUILayout.Vector3Field(new GUIContent("Offset (bone space)", "Local position relative to the carry bone; what's saved."), toy.localPosition);
                var rot = EditorGUILayout.Vector3Field(new GUIContent("Rotation (bone space)", "Mostly matters for non-round toys (banana, tumbleweed)."), toy.localEulerAngles);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(toy, "Adjust Toy Offset");
                    toy.localPosition = pos;
                    toy.localEulerAngles = rot;
                }

                EditorGUILayout.Space(4f);
                nudgeStep = EditorGUILayout.Slider("Nudge step (m)", nudgeStep, 0.005f, 0.1f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    NudgeButton("Forward", Vector3.forward);
                    NudgeButton("Back", Vector3.back);
                    NudgeButton("Up", Vector3.up);
                    NudgeButton("Down", Vector3.down);
                    NudgeButton("Left", Vector3.left);
                    NudgeButton("Right", Vector3.right);
                }

                EditorGUILayout.Space(4f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent("Auto-Place", "Recompute a starting point from the model's head geometry (not saved until you press Save).")))
                    {
                        AutoPlaceHere();
                    }
                    if (GUILayout.Button(new GUIContent("Copy From Starter Animal…", "Use the offset of a hand-tuned animal with the same model."))) ShowCopyMenu();
                }
            }

            EditorGUILayout.Space();
            var twins = ToyOffsetAutoPlacer.FindTwins(definition, definitions);
            if (twins.Count > 0)
            {
                saveToTwins = EditorGUILayout.ToggleLeft(
                    $"Also save to {twins.Count} other definition(s) using this model: {string.Join(", ", twins.Select(t => t.Id))}",
                    saveToTwins, EditorStyles.wordWrappedLabel);
            }

            bool dirty = IsDirty();
            if (dirty) EditorGUILayout.HelpBox("Unsaved changes.", MessageType.None);

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!dirty))
                {
                    if (GUILayout.Button("Revert")) ApplyToyPlacement(fromDefinition: true);
                }
                var old = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.6f, 0.85f, 0.6f);
                if (GUILayout.Button("Save")) Save();
                if (GUILayout.Button("Save & Next ▶")) { Save(); Step(1); }
                GUI.backgroundColor = old;
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Frame In Scene View")) FrameAnimal();
                if (GUILayout.Button("Hide Preview")) ClearPreview();
            }
            EditorGUI.BeginChangeCheck();
            previewPosition = EditorGUILayout.Vector3Field("Preview spot in scene", previewPosition);
            if (EditorGUI.EndChangeCheck() && previewAnimalRoot != null) previewAnimalRoot.transform.position = previewPosition;
        }

        private void DrawPose()
        {
            EditorGUILayout.LabelField("Pose", EditorStyles.boldLabel);
            if (clips.Length == 0 || previewAnimator == null)
            {
                EditorGUILayout.LabelField("No animation clips found; showing the model's default pose.", EditorStyles.miniLabel);
                return;
            }

            EditorGUI.BeginChangeCheck();
            usePose = EditorGUILayout.ToggleLeft("Pose the animal with a clip (it carries the toy while running)", usePose);
            using (new EditorGUI.DisabledScope(!usePose))
            {
                clipIndex = EditorGUILayout.Popup("Clip", clipIndex, clips.Select(c => c.name).ToArray());
                clipTime = EditorGUILayout.Slider("Time", clipTime, 0f, Mathf.Max(0.01f, clips[clipIndex].length));
            }
            if (EditorGUI.EndChangeCheck()) ApplyPose();
        }

        private void NudgeButton(string label, Vector3 animalDirection)
        {
            if (!GUILayout.Button(label, EditorStyles.miniButton)) return;
            var toy = previewToy.transform;
            Undo.RecordObject(toy, "Nudge Toy");
            toy.position += previewAnimalRoot.transform.TransformDirection(animalDirection) * nudgeStep;
        }

        private static (string tag, Color color) Status(AnimalDefinition d)
        {
            if (d.ToyAtSnoutTip) return ("snout tip", new Color(0.5f, 0.8f, 1f));
            if (d.IsIntroductory) return ("starter", new Color(0.5f, 0.9f, 0.5f));
            switch (d.ToyOffsetSource)
            {
                case ToyOffsetSource.HandTuned: return ("hand-tuned", new Color(0.5f, 0.9f, 0.5f));
                case ToyOffsetSource.Auto: return ("auto", new Color(1f, 0.85f, 0.4f));
                case ToyOffsetSource.CopiedFromTwin: return ("twin copy", new Color(0.8f, 0.9f, 0.6f));
            }
            return d.ToyAttachmentOffset != Vector3.zero
                ? ("set earlier", new Color(0.75f, 0.85f, 0.75f))
                : ("not set", new Color(1f, 0.55f, 0.5f));
        }

        // ---------------------------------------------------------------- Scene view

        private void OnSceneGUI(SceneView sceneView)
        {
            if (previewToy == null || previewAnimalRoot == null) return;

            var toy = previewToy.transform;
            var center = toy.position;
            var animalRotation = previewAnimalRoot.transform.rotation;

            Handles.color = new Color(1f, 0.85f, 0.2f, 0.95f);
            float r = ToyOffsetAutoPlacer.ToyWorldRadius;
            Handles.DrawWireDisc(center, animalRotation * Vector3.up, r);
            Handles.DrawWireDisc(center, animalRotation * Vector3.forward, r);
            Handles.DrawWireDisc(center, animalRotation * Vector3.right, r);
            if (bone != null)
            {
                Handles.color = new Color(1f, 0.4f, 0.8f, 0.8f);
                Handles.DrawDottedLine(bone.position, center, 3f);
                if (Event.current.type == EventType.Repaint)
                {
                    Handles.SphereHandleCap(0, bone.position, Quaternion.identity, 0.03f, EventType.Repaint);
                }
            }
            Handles.Label(center + animalRotation * Vector3.up * (r + 0.08f), useSnoutTip ? "toy (snout tip, automatic)" : "toy: drag the arrows");

            if (useSnoutTip) return;

            EditorGUI.BeginChangeCheck();
            var newPos = Handles.PositionHandle(center, animalRotation);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(toy, "Move Toy");
                toy.position = newPos;
                Repaint();
            }
        }

        // ---------------------------------------------------------------- Preview lifecycle

        private void Select(AnimalDefinition d)
        {
            if (d == definition) return;
            if (IsDirty())
            {
                int choice = EditorUtility.DisplayDialogComplex("Unsaved toy position",
                    $"Save the toy position for {definition.DisplayName} first?", "Save", "Cancel", "Discard");
                if (choice == 1) return;
                if (choice == 0) Save();
            }
            definition = d;
            SpawnPreview();
        }

        private void Step(int delta)
        {
            var visible = definitions.Where(d => d != null).ToList();
            if (visible.Count == 0) return;
            int i = definition != null ? visible.IndexOf(definition) : -1;
            i = ((i + delta) % visible.Count + visible.Count) % visible.Count;
            Select(visible[i]);
        }

        private void SpawnPreview()
        {
            ClearPreview();
            if (definition == null) return;
            if (definition.AnimalPrefab == null)
            {
                Debug.LogWarning($"[ToyOffsetEditor] '{definition.Id}' has no AnimalPrefab.");
                return;
            }

            previewAnimalRoot = Instantiate(definition.AnimalPrefab);
            previewAnimalRoot.name = PreviewPrefix + definition.Id;
            previewAnimalRoot.transform.SetPositionAndRotation(previewPosition, Quaternion.identity);
            foreach (var t in previewAnimalRoot.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.hideFlags = HideFlags.DontSave;
            }

            // A still reference model: nothing should path, animate or run game logic in the Editor.
            foreach (var behaviour in previewAnimalRoot.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
            foreach (var agent in previewAnimalRoot.GetComponentsInChildren<UnityEngine.AI.NavMeshAgent>(true)) agent.enabled = false;
            previewAnimator = previewAnimalRoot.GetComponentInChildren<Animator>(true);
            if (previewAnimator != null) previewAnimator.enabled = false;

            bindPose = previewAnimalRoot.GetComponentsInChildren<Transform>(true)
                .Select(t => (t, t.localPosition, t.localRotation, t.localScale)).ToList();

            bone = ToyOffsetAutoPlacer.ResolveBone(previewAnimalRoot.transform, definition);
            var parent = bone != null ? bone : previewAnimalRoot.transform;

            previewToy = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            previewToy.name = PreviewPrefix + "Toy";
            previewToy.hideFlags = HideFlags.DontSave;
            var toyCollider = previewToy.GetComponent<Collider>();
            if (toyCollider != null) DestroyImmediate(toyCollider);
            var appearance = definition.ToyAppearance;
            if (appearance.mesh != null) previewToy.GetComponent<MeshFilter>().sharedMesh = appearance.mesh;
            if (appearance.materials != null && appearance.materials.Length > 0) previewToy.GetComponent<MeshRenderer>().sharedMaterials = appearance.materials;

            // World size first, then parent keeping world scale -- the same way AnimalController parents the
            // real toy (SetParent(bone, true)), so a rig's own bone scale doesn't inflate it.
            previewToy.transform.localScale = Vector3.one * (ToyOffsetAutoPlacer.ToyWorldRadius * 2f);
            previewToy.transform.SetParent(parent, true);

            var sceneVisibility = SceneVisibilityManager.instance;
            sceneVisibility.DisablePicking(previewAnimalRoot, true);

            LoadClips();
            useSnoutTip = definition.ToyAtSnoutTip;
            ApplyPose();
            ApplyToyPlacement(fromDefinition: true);

            if (Selection.activeGameObject != null && Selection.activeGameObject.name.StartsWith("[Preview]")) Selection.activeGameObject = null;
            FrameAnimal();
        }

        private void LoadClips()
        {
            clips = new AnimationClip[0];
            if (previewAnimator == null) return;
            var controller = definition.AnimatorController != null ? definition.AnimatorController : previewAnimator.runtimeAnimatorController;
            if (controller == null) return;

            clips = controller.animationClips.Where(c => c != null).GroupBy(c => c.name).Select(g => g.First()).OrderBy(c => c.name).ToArray();
            clipIndex = 0;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i].name.IndexOf("run", System.StringComparison.OrdinalIgnoreCase) >= 0) { clipIndex = i; break; }
            }
            clipTime = clips.Length > 0 ? clips[clipIndex].length * 0.25f : 0f;
        }

        private void ApplyPose()
        {
            if (previewAnimalRoot == null) return;
            RestoreBindPose();
            if (usePose && previewAnimator != null && clips.Length > 0)
            {
                clipIndex = Mathf.Clamp(clipIndex, 0, clips.Length - 1);
                clips[clipIndex].SampleAnimation(previewAnimator.gameObject, clipTime);
                // Clips can carry root motion; keep the animal on its preview spot.
                previewAnimalRoot.transform.SetPositionAndRotation(previewPosition, Quaternion.identity);
            }
            if (useSnoutTip) ApplyToyPlacement(fromDefinition: false);
            SceneView.RepaintAll();
        }

        private void RestoreBindPose()
        {
            if (bindPose == null) return;
            foreach (var (t, p, r, s) in bindPose)
            {
                if (t == null || (previewToy != null && t == previewToy.transform)) continue;
                t.localPosition = p;
                t.localRotation = r;
                t.localScale = s;
            }
            previewAnimalRoot.transform.position = previewPosition;
        }

        /// <summary>fromDefinition: reset to the saved values. Otherwise only re-evaluates the snout-tip spot.</summary>
        private void ApplyToyPlacement(bool fromDefinition)
        {
            if (previewToy == null) return;
            var toy = previewToy.transform;
            if (fromDefinition)
            {
                useSnoutTip = definition.ToyAtSnoutTip;
                toy.localPosition = definition.ToyAttachmentOffset;
                toy.localEulerAngles = definition.ToyAttachmentRotationOffset;
            }
            if (useSnoutTip && bone != null && ToyOffsetAutoPlacer.TryFindRuntimeSnoutTip(previewAnimalRoot.transform, bone, out var tip))
            {
                toy.localPosition = tip;
            }
            SceneView.RepaintAll();
        }

        private void AutoPlaceHere()
        {
            if (bone == null) return;
            // Compute from the default pose (as the batch Auto-Place does), then put the chosen pose back.
            var keepPose = usePose;
            usePose = false;
            ApplyPose();
            if (ToyOffsetAutoPlacer.TryPlace(previewAnimalRoot.transform, bone, out var placement))
            {
                Undo.RecordObject(previewToy.transform, "Auto-Place Toy");
                previewToy.transform.localPosition = placement.LocalOffset;
                previewToy.transform.localRotation = Quaternion.identity;
                Debug.Log($"[ToyOffsetEditor] Auto-placed {definition.Id}: {placement.Note}");
            }
            else
            {
                Debug.LogWarning($"[ToyOffsetEditor] Couldn't auto-place {definition.Id}: {placement.Note}");
            }
            usePose = keepPose;
            ApplyPose();
        }

        private void ShowCopyMenu()
        {
            var menu = new GenericMenu();
            var sources = definitions.Where(d => d != null && d != definition && !d.ToyAtSnoutTip &&
                (d.IsIntroductory || d.ToyOffsetSource == ToyOffsetSource.HandTuned)).ToList();
            var twins = new HashSet<AnimalDefinition>(ToyOffsetAutoPlacer.FindTwins(definition, definitions));
            foreach (var s in sources.OrderByDescending(s => twins.Contains(s)))
            {
                var src = s;
                var label = twins.Contains(src) ? $"{src.DisplayName} (same model)" : $"Other models/{src.DisplayName} (bone spaces differ; may need nudging)";
                menu.AddItem(new GUIContent(label), false, () =>
                {
                    Undo.RecordObject(previewToy.transform, "Copy Toy Offset");
                    useSnoutTip = false;
                    previewToy.transform.localPosition = src.ToyAttachmentOffset;
                    previewToy.transform.localEulerAngles = src.ToyAttachmentRotationOffset;
                    SceneView.RepaintAll();
                    Repaint();
                });
            }
            if (sources.Count == 0) menu.AddDisabledItem(new GUIContent("No starter or hand-tuned animals yet"));
            menu.ShowAsContext();
        }

        private bool IsDirty()
        {
            if (definition == null || previewToy == null) return false;
            if (useSnoutTip != definition.ToyAtSnoutTip) return true;
            if (useSnoutTip) return false;
            var toy = previewToy.transform;
            return (toy.localPosition - definition.ToyAttachmentOffset).sqrMagnitude > 1e-10f ||
                   Quaternion.Angle(toy.localRotation, Quaternion.Euler(definition.ToyAttachmentRotationOffset)) > 0.01f;
        }

        private void Save()
        {
            if (definition == null || previewToy == null) return;
            var toy = previewToy.transform;
            // With snout-tip on, keep the stored offset as it was (the runtime ignores it anyway).
            var pos = useSnoutTip ? definition.ToyAttachmentOffset : toy.localPosition;
            var rot = useSnoutTip ? definition.ToyAttachmentRotationOffset : toy.localEulerAngles;

            var targets = new List<AnimalDefinition> { definition };
            if (saveToTwins) targets.AddRange(ToyOffsetAutoPlacer.FindTwins(definition, definitions));
            foreach (var d in targets)
            {
                Undo.RecordObject(d, "Save Toy Offset");
                ToyOffsetAutoPlacer.Write(d, pos, rot, ToyOffsetSource.HandTuned, useSnoutTip);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[ToyOffsetEditor] Saved {string.Join(", ", targets.Select(t => t.Id))}: offset={pos}, rotation={rot}, snoutTip={useSnoutTip}");
            Repaint();
        }

        private void FrameAnimal()
        {
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || previewAnimalRoot == null) return;
            var renderers = previewAnimalRoot.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            sceneView.Frame(b, false);
        }

        private void ClearPreview()
        {
            var selected = Selection.activeGameObject;
            if (selected != null && (selected == previewToy || selected == previewAnimalRoot ||
                (previewAnimalRoot != null && selected.transform.IsChildOf(previewAnimalRoot.transform))))
            {
                Selection.activeGameObject = null;
            }

            if (previewAnimalRoot != null) DestroyImmediate(previewAnimalRoot);
            previewAnimalRoot = null;
            previewToy = null;
            previewAnimator = null;
            bone = null;
            bindPose = null;
            clips = new AnimationClip[0];
            SceneView.RepaintAll();
        }

        /// <summary>After a script recompile the window forgets its preview objects; clean up any left in open scenes.</summary>
        private static void DestroyOrphanedPreviews()
        {
            var orphans = Resources.FindObjectsOfTypeAll<GameObject>()
                .Where(go => go != null && go.scene.IsValid() && go.transform.parent == null && go.name.StartsWith(PreviewPrefix))
                .ToList();
            foreach (var go in orphans) DestroyImmediate(go);
        }
    }
}
