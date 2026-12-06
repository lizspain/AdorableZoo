using UnityEngine;

namespace RainbowZoo.Animals
{
    /// <summary>
    /// Lives on a habitat's FoodDish. Holds the empty and full versions of that habitat's food bowl and swaps
    /// between them (same transform and collider, just a different mesh/material), so feed animations can fill
    /// and empty the bowl. Wired by HabitatPropsBuilder; nothing calls SetFull yet -- it starts Full, which is
    /// how the dish has always looked.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class FoodBowlVisual : MonoBehaviour
    {
        [SerializeField] private Mesh emptyMesh;
        [SerializeField] private Material emptyMaterial;
        [SerializeField] private Mesh fullMesh;
        [SerializeField] private Material fullMaterial;

        public bool IsFull { get; private set; } = true;

        public void SetFull(bool full)
        {
            IsFull = full;
            var meshFilter = GetComponent<MeshFilter>();
            var meshRenderer = GetComponent<MeshRenderer>();
            meshFilter.sharedMesh = full ? fullMesh : emptyMesh;
            meshRenderer.sharedMaterial = full ? fullMaterial : emptyMaterial;
        }

        /// <summary>Editor/builder hook: assigns both states and shows the full one.</summary>
        public void Configure(Mesh empty, Material emptyMat, Mesh full, Material fullMat)
        {
            emptyMesh = empty;
            emptyMaterial = emptyMat;
            fullMesh = full;
            fullMaterial = fullMat;
            SetFull(true);
        }
    }
}
