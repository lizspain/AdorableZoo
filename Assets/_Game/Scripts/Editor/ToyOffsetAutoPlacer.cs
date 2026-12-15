using System.Collections.Generic;
using System.Linq;
using System.Text;
using RainbowZoo.Core;
using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// Seeds AnimalDefinition.ToyAttachmentOffset from each model's own geometry, so animals that were never
    /// hand-tuned stop carrying the toy at their carry bone's raw pivot (for most of the roster that bone is
    /// "Head_end", which sits on top of the skull -- the toy read as balanced on the head or floating above it).
    ///
    /// How a point is picked (all in the animal's own frame: root forward / up / right):
    ///   1. Head mesh = vertices whose strongest bone weight is the carry bone or anything under it. Head_end
    ///      is a leaf with no weights, so it climbs to the nearest ancestor (normally "Head") that has some.
    ///   2. Ignore the top third of the head (ears, horns, antlers) and find the forward-most vertex: the
    ///      snout / beak / muzzle tip.
    ///   3. Take a thin slice of the head behind that tip; the toy's centre goes a little way up from the
    ///      bottom of that slice (the mouth line), just behind the tip, so the ball sits in the mouth and
    ///      pokes out in front.
    ///   4. Convert that world point into the carry bone's local space, which is what the runtime applies.
    ///
    /// Never touches starters (isIntroductory), anything saved from the Toy Offset Editor (HandTuned), snout-tip
    /// animals (toyAtSnoutTip), or older non-zero offsets set before ToyOffsetSource existed. Definitions that
    /// share a model with one of those (e.g. AnimalDefinition_TigerA and the starter NewAnimalDefinition_TigerA)
    /// copy its offset instead of being computed.
    /// </summary>
    public static class ToyOffsetAutoPlacer
    {
        /// <summary>ToyController.BuildToy: a unit-diameter Sphere primitive at 0.3 world scale.</summary>
        public const float ToyWorldRadius = 0.15f;

        public const string MenuRoot = "Rainbow Zoo/Content/Toy Offsets/";
        private const string DataFolder = "Assets/_Game/Data";
        private const int MinHeadVertices = 20;
        private const int MaxBoneClimb = 3;
        private const float IgnoreTopOfHeadFraction = 0.35f;
        private const float SliceDepthFraction = 0.2f;
        private const float MouthHeightInSlice = 0.35f;

        // Mirrors AnimalController's runtime snout-tip finder so the editor can preview it.
        private const float RuntimeSnoutSearchRadius = 0.6f;
        private const float RuntimeSnoutTipInset = 0.02f;

        public struct Placement
        {
            public Vector3 LocalOffset;
            public string Note;
        }

        [MenuItem(MenuRoot + "Auto-Place Unset Animals", priority = 20)]
        private static void FillUnset() => Run(redoAutoPlaced: false);

        [MenuItem(MenuRoot + "Auto-Place Again (Redo Auto, Keep Hand-Tuned)", priority = 21)]
        private static void RedoAll() => Run(redoAutoPlaced: true);

        public static List<AnimalDefinition> LoadAllDefinitions()
        {
            return AssetDatabase.FindAssets("t:AnimalDefinition", new[] { DataFolder })
                .Select(guid => AssetDatabase.LoadAssetAtPath<AnimalDefinition>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(d => d != null)
                .OrderBy(d => d.DisplayName ?? d.name)
                .ToList();
        }

        /// <summary>A definition whose offset a person chose (or that the runtime snout-tip finder owns). Auto-place never writes these.</summary>
        public static bool IsProtected(AnimalDefinition d)
        {
            if (d.IsIntroductory || d.ToyAtSnoutTip) return true;
            if (d.ToyOffsetSource == ToyOffsetSource.HandTuned) return true;
            // Non-zero offsets from before ToyOffsetSource existed were all set by hand in the old preview window.
            return d.ToyOffsetSource == ToyOffsetSource.NotSet && d.ToyAttachmentOffset != Vector3.zero;
        }

        /// <summary>Other definitions that use the same model and the same carry bone, so the same offset fits them exactly.</summary>
        public static List<AnimalDefinition> FindTwins(AnimalDefinition d, IEnumerable<AnimalDefinition> all)
        {
            var key = TwinKey(d);
            if (key == null) return new List<AnimalDefinition>();
            return all.Where(o => o != d && TwinKey(o) == key).ToList();
        }

        private static string TwinKey(AnimalDefinition d)
        {
            if (d == null || d.AnimalPrefab == null || d.AttachmentPoint == null) return null;
            return AssetDatabase.GetAssetPath(d.AnimalPrefab) + "|" + RelativePath(d.AnimalPrefab.transform, d.AttachmentPoint);
        }

        private static void Run(bool redoAutoPlaced)
        {
            var all = LoadAllDefinitions();
            var log = new StringBuilder();
            int computed = 0, copied = 0, skipped = 0, failed = 0;

            try
            {
                for (int i = 0; i < all.Count; i++)
                {
                    var d = all[i];
                    EditorUtility.DisplayProgressBar("Auto-placing toy offsets", d.DisplayName, (float)i / all.Count);

                    if (IsProtected(d)) { skipped++; continue; }
                    if (!redoAutoPlaced && d.ToyOffsetSource != ToyOffsetSource.NotSet) { skipped++; continue; }

                    var twin = FindTwins(d, all).FirstOrDefault(t => IsProtected(t) && !t.ToyAtSnoutTip);
                    if (twin != null)
                    {
                        Write(d, twin.ToyAttachmentOffset, twin.ToyAttachmentRotationOffset, ToyOffsetSource.CopiedFromTwin);
                        copied++;
                        log.AppendLine($"  {d.Id}: copied from {twin.Id} {Fmt(twin.ToyAttachmentOffset)}");
                        continue;
                    }

                    if (TryPlace(d, out var placement))
                    {
                        Write(d, placement.LocalOffset, Vector3.zero, ToyOffsetSource.Auto);
                        computed++;
                        log.AppendLine($"  {d.Id}: {Fmt(placement.LocalOffset)}  ({placement.Note})");
                    }
                    else
                    {
                        failed++;
                        log.AppendLine($"  {d.Id}: FAILED ({placement.Note}) -- set it in the Toy Offset Editor");
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.SaveAssets();
            var summary = $"[ToyOffsetAutoPlacer] Computed {computed}, copied from a twin {copied}, left alone {skipped}, failed {failed}.";
            if (failed > 0) Debug.LogWarning(summary + "\n" + log);
            else Debug.Log(summary + "\n" + log);
        }

        public static void Write(AnimalDefinition d, Vector3 localOffset, Vector3 rotationOffset, ToyOffsetSource source, bool? toyAtSnoutTip = null)
        {
            var so = new SerializedObject(d);
            so.FindProperty("toyAttachmentOffset").vector3Value = localOffset;
            so.FindProperty("toyAttachmentRotationOffset").vector3Value = rotationOffset;
            so.FindProperty("toyOffsetSource").enumValueIndex = (int)source;
            if (toyAtSnoutTip.HasValue) so.FindProperty("toyAtSnoutTip").boolValue = toyAtSnoutTip.Value;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(d);
        }

        /// <summary>Loads the definition's prefab in isolation (no scene is touched) and places the toy from its default pose.</summary>
        public static bool TryPlace(AnimalDefinition d, out Placement placement)
        {
            placement = default;
            if (d.AnimalPrefab == null) { placement.Note = "no AnimalPrefab"; return false; }
            if (d.AttachmentPoint == null) { placement.Note = "no AttachmentPoint (run Assign Toy Attachment Points first)"; return false; }

            var path = AssetDatabase.GetAssetPath(d.AnimalPrefab);
            if (string.IsNullOrEmpty(path)) { placement.Note = "AnimalPrefab isn't an asset"; return false; }

            var contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var bone = ResolveBone(contents.transform, d);
                if (bone == null) { placement.Note = "couldn't find the carry bone on the prefab"; return false; }
                return TryPlace(contents.transform, bone, out placement);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>Places the toy on an already-instantiated animal, in whatever pose it's currently in.</summary>
        public static bool TryPlace(Transform root, Transform bone, out Placement placement)
        {
            placement = default;
            var samples = CollectVertices(root);
            if (samples.Count == 0) { placement.Note = "no skinned mesh vertices"; return false; }

            var head = HeadVertices(root, bone, samples, out var headNote);
            if (head.Count < 4) { placement.Note = "couldn't isolate the head mesh"; return false; }

            var origin = root.position;
            var forward = root.forward;
            var up = root.up;
            var right = root.right;
            float F(Vector3 v) => Vector3.Dot(v - origin, forward);
            float U(Vector3 v) => Vector3.Dot(v - origin, up);
            float R(Vector3 v) => Vector3.Dot(v - origin, right);

            float uMin = head.Min(U), uMax = head.Max(U);
            float cutoff = uMax - IgnoreTopOfHeadFraction * (uMax - uMin);
            var lower = head.Where(v => U(v) <= cutoff).ToList();
            if (lower.Count < 4) lower = head;

            float fTip = lower.Max(F);
            float fBack = head.Min(F);
            float depth = Mathf.Max(fTip - fBack, 0.0001f);

            var slice = lower.Where(v => F(v) >= fTip - SliceDepthFraction * depth).ToList();
            float sMin = slice.Min(U), sMax = slice.Max(U);
            float mouthU = Mathf.Lerp(sMin, sMax, MouthHeightInSlice);
            float mouthR = slice.Average(R);
            float centerF = fTip - Mathf.Min(0.3f * ToyWorldRadius, 0.25f * depth);

            var world = origin + forward * centerF + up * mouthU + right * mouthR;
            placement.LocalOffset = bone.InverseTransformPoint(world);
            placement.Note = $"{headNote}, {head.Count} head verts, head depth {depth:0.00}m";
            return true;
        }

        /// <summary>Same as AnimalController.TryFindSnoutTipLocal, so the editor can show where a toyAtSnoutTip animal really carries.</summary>
        public static bool TryFindRuntimeSnoutTip(Transform root, Transform bone, out Vector3 local)
        {
            local = Vector3.zero;
            var headPos = bone.position;
            var forward = root.forward;
            bool found = false;
            float best = float.NegativeInfinity;
            var tip = Vector3.zero;
            foreach (var s in CollectVertices(root))
            {
                if ((s.World - headPos).sqrMagnitude > RuntimeSnoutSearchRadius * RuntimeSnoutSearchRadius) continue;
                float along = Vector3.Dot(s.World - headPos, forward);
                if (along > best) { best = along; tip = s.World; found = true; }
            }
            if (!found) return false;
            local = bone.InverseTransformPoint(tip - forward * RuntimeSnoutTipInset);
            return true;
        }

        private struct VertexSample
        {
            public Vector3 World;
            public Transform DominantBone; // null when the mesh has no readable bone weights
        }

        private static List<VertexSample> CollectVertices(Transform root)
        {
            var result = new List<VertexSample>();
            var baked = new Mesh();
            var verts = new List<Vector3>();
            try
            {
                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var shared = smr.sharedMesh;
                    if (shared == null) continue;

                    // Same bake + transform AnimalController's runtime snout finder uses.
                    smr.BakeMesh(baked, true);
                    baked.GetVertices(verts);
                    var toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);

                    BoneWeight[] weights = null;
                    try { weights = shared.boneWeights; } catch { weights = null; }
                    var bones = smr.bones;
                    bool useWeights = weights != null && weights.Length == verts.Count && bones != null && bones.Length > 0;

                    for (int i = 0; i < verts.Count; i++)
                    {
                        Transform dominant = null;
                        if (useWeights)
                        {
                            int bi = weights[i].boneIndex0;
                            if (bi >= 0 && bi < bones.Length) dominant = bones[bi];
                        }
                        result.Add(new VertexSample { World = toWorld.MultiplyPoint3x4(verts[i]), DominantBone = dominant });
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
            return result;
        }

        private static List<Vector3> HeadVertices(Transform root, Transform bone, List<VertexSample> samples, out string note)
        {
            bool haveWeights = samples.Any(s => s.DominantBone != null);
            if (haveWeights)
            {
                var candidate = bone;
                for (int climb = 0; climb <= MaxBoneClimb && candidate != null && candidate != root; climb++)
                {
                    var c = candidate;
                    var inSubtree = new Dictionary<Transform, bool>();
                    var verts = new List<Vector3>();
                    foreach (var s in samples)
                    {
                        if (s.DominantBone == null) continue;
                        if (!inSubtree.TryGetValue(s.DominantBone, out var yes))
                        {
                            yes = s.DominantBone == c || s.DominantBone.IsChildOf(c);
                            inSubtree[s.DominantBone] = yes;
                        }
                        if (yes) verts.Add(s.World);
                    }
                    if (verts.Count >= MinHeadVertices)
                    {
                        note = $"head = '{c.name}' subtree";
                        return verts;
                    }
                    candidate = candidate.parent;
                }
            }

            // No usable weights: everything within a fifth of the animal's size of the carry bone.
            var b = new Bounds(samples[0].World, Vector3.zero);
            foreach (var s in samples) b.Encapsulate(s.World);
            float radius = 0.2f * Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            note = $"head = mesh within {radius:0.00}m of '{bone.name}'";
            var center = bone.position;
            return samples.Where(s => (s.World - center).sqrMagnitude <= radius * radius).Select(s => s.World).ToList();
        }

        /// <summary>definition.AttachmentPoint points into the prefab asset; find the same bone on another copy by relative path (as AnimalController does).</summary>
        public static Transform ResolveBone(Transform instanceRoot, AnimalDefinition d)
        {
            if (d.AttachmentPoint == null || d.AnimalPrefab == null) return null;
            var path = RelativePath(d.AnimalPrefab.transform, d.AttachmentPoint);
            return string.IsNullOrEmpty(path) ? instanceRoot : instanceRoot.Find(path);
        }

        public static string RelativePath(Transform root, Transform target)
        {
            if (target == root) return "";
            var segments = new List<string>();
            for (var current = target; current != null && current != root; current = current.parent)
            {
                segments.Insert(0, current.name);
            }
            return string.Join("/", segments);
        }

        private static string Fmt(Vector3 v) => $"({v.x:0.0000}, {v.y:0.0000}, {v.z:0.0000})";
    }
}
