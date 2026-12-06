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

        public GameObject FoodBagPrefab => foodBagPrefab;
        public GameObject FoodPourPrefab => foodPourPrefab;
        public GameObject PetToolPrefab => petToolPrefab;
        public JuiceVfxLibrary JuiceLibrary => juiceLibrary;

        /// <summary>Editor/builder hook.</summary>
        public void Configure(GameObject foodBag, GameObject foodPour, GameObject petTool, JuiceVfxLibrary juice)
        {
            foodBagPrefab = foodBag;
            foodPourPrefab = foodPour;
            petToolPrefab = petTool;
            juiceLibrary = juice;
        }
    }
}
