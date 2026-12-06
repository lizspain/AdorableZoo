using UnityEngine;

namespace RainbowZoo.Animals
{
    /// <summary>
    /// Lives on a habitat's FoodDish. Holds the empty and full versions of that habitat's food bowl and swaps
    /// between them (same transform and collider, just a different mesh/material). Bowls are empty by default;
    /// the feed sequence (FeedBagFx) fills one while the bag pours, and AnimalController empties it again once
    /// the animal finishes its eat animation.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class FoodBowlVisual : MonoBehaviour
    {
        [SerializeField] private Mesh emptyMesh;
        [SerializeField] private Material emptyMaterial;
        [SerializeField] private Mesh fullMesh;
        [SerializeField] private Material fullMaterial;

        public bool IsFull { get; private set; }

        /// <summary>World-space bounds of whichever version is showing -- the feed bag aims its pour at the top of this.</summary>
        public Bounds WorldBounds => GetComponent<MeshRenderer>().bounds;

        public void SetFull(bool full)
        {
            IsFull = full;
            var mesh = full ? fullMesh : emptyMesh;
            var material = full ? fullMaterial : emptyMaterial;
            if (mesh == null || material == null) return; // an unconfigured bowl (base habitat's plain dish) just stays as authored

            GetComponent<MeshFilter>().sharedMesh = mesh;
            GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        /// <summary>Editor/builder hook: assigns both states and shows the empty one (the default state).</summary>
        public void Configure(Mesh empty, Material emptyMat, Mesh full, Material fullMat)
        {
            emptyMesh = empty;
            emptyMaterial = emptyMat;
            fullMesh = full;
            fullMaterial = fullMat;
            SetFull(false);
        }
    }
}
