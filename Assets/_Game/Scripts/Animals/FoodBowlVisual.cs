using UnityEngine;

namespace RainbowZoo.Animals
{
    /// <summary>
    /// Lives on a habitat's FoodDish. The empty bowl mesh is always what the dish shows; "full" just switches on a
    /// child object holding only the food (the Hyper3D "full bowl" model with the bowl itself cut away and the rest
    /// fitted into the empty bowl's opening -- see Tools/Blender/bowlfill.py). So filling the bowl adds food to the
    /// bowl that is already there instead of swapping in a differently shaped/rotated bowl. Bowls are empty by
    /// default; the feed sequence (FeedBagFx) fills one while the bag pours, and AnimalController empties it again
    /// once the animal finishes its eat animation.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class FoodBowlVisual : MonoBehaviour
    {
        private const string FillName = "Fill";

        [SerializeField] private Mesh emptyMesh;
        [SerializeField] private Material emptyMaterial;
        [SerializeField] private Mesh fillMesh;
        [SerializeField] private Material fillMaterial;
        [SerializeField] private GameObject fillObject;

        public bool IsFull { get; private set; }

        /// <summary>World-space bounds of the bowl itself -- the feed bag aims its pour at the top of this.</summary>
        public Bounds WorldBounds => GetComponent<MeshRenderer>().bounds;

        public void SetFull(bool full)
        {
            IsFull = full;
            if (fillObject != null) fillObject.SetActive(full);
        }

        /// <summary>Editor/builder hook: assigns the empty bowl and the food-only fill, and shows the empty state (the default).</summary>
        public void Configure(Mesh empty, Material emptyMat, Mesh fill, Material fillMat)
        {
            emptyMesh = empty;
            emptyMaterial = emptyMat;
            fillMesh = fill;
            fillMaterial = fillMat;

            if (emptyMesh != null && emptyMaterial != null)
            {
                GetComponent<MeshFilter>().sharedMesh = emptyMesh;
                GetComponent<MeshRenderer>().sharedMaterial = emptyMaterial;
            }

            if (fillObject == null)
            {
                var existing = transform.Find(FillName);
                fillObject = existing != null ? existing.gameObject : new GameObject(FillName);
                fillObject.transform.SetParent(transform, false); // same local frame as the bowl: the fill was fitted to it
                fillObject.layer = gameObject.layer;
            }
            var filter = fillObject.GetComponent<MeshFilter>();
            if (filter == null) filter = fillObject.AddComponent<MeshFilter>();
            var renderer = fillObject.GetComponent<MeshRenderer>();
            if (renderer == null) renderer = fillObject.AddComponent<MeshRenderer>();
            filter.sharedMesh = fillMesh;
            renderer.sharedMaterial = fillMaterial;
            SetFull(false);
        }
    }
}
