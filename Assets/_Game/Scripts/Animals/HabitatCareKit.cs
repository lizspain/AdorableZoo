using RainbowZoo.Core;
using UnityEngine;

namespace RainbowZoo.Animals
{
    /// <summary>
    /// Authored per habitat type (on each Habitat_&lt;Type&gt; prefab, wired by HabitatPropsBuilder): the props the
    /// Feed and Pet interactions bring into the habitat -- the burlap food bag, the pour VFX that matches this
    /// habitat's food, and this habitat's pet brush/sponge -- plus the shared juice VFX library.
    /// Any of these may be null (e.g. the plain base habitat); the interactions then just skip that visual.
    /// </summary>
    public sealed class HabitatCareKit : MonoBehaviour
    {
        [SerializeField] private GameObject foodBagPrefab;
        [SerializeField] private GameObject foodPourPrefab;
        [SerializeField] private GameObject petToolPrefab;
        [SerializeField] private JuiceVfxLibrary juiceLibrary;
        [Tooltip("Extra rotation (Euler degrees, in the tool's own frame) applied after the tool is turned to face the camera -- e.g. (90, 0, 0) tips a flat brush so its bristles point down at the animal.")]
        [SerializeField] private Vector3 petToolEulerDegrees;
        [Tooltip("Multiplies the pet tool's size for this habitat (1 = the default size worked out from the animal).")]
        [SerializeField] private float petToolScale = 1f;
        [Tooltip("Looping particles carried on the pet tool while it scrubs (the sponges' bubbles). Empty for brushes.")]
        [SerializeField] private GameObject petToolVfxPrefab;

        [Tooltip("Juice particles for this habitat's toy (thrown, picked up, dropped). Unused unless Has Toy Juice is ticked.")]
        [SerializeField] private JuiceKind toyJuiceKind = JuiceKind.Star;
        [SerializeField] private bool hasToyJuice;

        public bool HasToyJuice => hasToyJuice;
        public JuiceKind ToyJuiceKind => toyJuiceKind;

        /// <summary>Editor/builder hook: the juice kind that plays around this habitat's toy.</summary>
        public void SetToyJuice(JuiceKind kind)
        {
            toyJuiceKind = kind;
            hasToyJuice = true;
        }

        public GameObject FoodBagPrefab => foodBagPrefab;
        public GameObject FoodPourPrefab => foodPourPrefab;
        public GameObject PetToolPrefab => petToolPrefab;
        public JuiceVfxLibrary JuiceLibrary => juiceLibrary;
        public Vector3 PetToolEulerDegrees => petToolEulerDegrees;
        public float PetToolScale => petToolScale;
        public GameObject PetToolVfxPrefab => petToolVfxPrefab;

        /// <summary>Editor/builder hook: particles that travel with the pet tool (null for none).</summary>
        public void SetPetToolVfx(GameObject vfx) => petToolVfxPrefab = vfx;

        /// <summary>Editor/builder hook.</summary>
        public void Configure(GameObject foodBag, GameObject foodPour, GameObject petTool, JuiceVfxLibrary juice, Vector3 petToolEuler = default, float petToolScaleMultiplier = 1f)
        {
            foodBagPrefab = foodBag;
            foodPourPrefab = foodPour;
            petToolPrefab = petTool;
            juiceLibrary = juice;
            petToolEulerDegrees = petToolEuler;
            petToolScale = petToolScaleMultiplier;
        }
    }
}
