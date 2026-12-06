using System.Collections;
using RainbowZoo.Animals;
using UnityEngine;

namespace RainbowZoo.Core
{
    /// <summary>
    /// This habitat's own Toy. Each habitat gets its own instance (reversed from the original
    /// "one toy for the whole zoo" design once that turned out to make Play interactions on
    /// different habitats contend with each other) -- Play on one habitat never blocks or steals
    /// from Play on another. Rigidbody-driven, re-skinned per species. Owns its full lifecycle:
    /// follows the touch while held, gets thrown on release, hands off immediately to this
    /// habitat's AnimalController to chase/carry/drop it, then despawns a few seconds after
    /// being dropped.
    /// </summary>
    [RequireComponent(typeof(HabitatRuntime))]
    public sealed class ToyController : MonoBehaviour
    {
        private HabitatRuntime habitatRuntime;
        private ZooEconomyConfig economyConfig;
        private GameObject toy;
        private Rigidbody toyRigidbody;
        private MeshFilter toyMeshFilter;
        private MeshRenderer toyMeshRenderer;

        public bool IsBusy { get; private set; }

        private void Awake()
        {
            habitatRuntime = GetComponent<HabitatRuntime>();
            BuildToy();
        }

        /// <summary>Called by ZooManager right after AddComponent -- ToyDropDurationSeconds previously had no way to reach this class at all, so it sat unused while a separate hardcoded default did the actual job.</summary>
        public void Initialize(ZooEconomyConfig config)
        {
            economyConfig = config;
        }

        private void BuildToy()
        {
            toy = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            toy.name = "Toy";
            toy.transform.SetParent(transform, false);
            toy.transform.localScale = Vector3.one * 0.3f;

            toyMeshFilter = toy.GetComponent<MeshFilter>();
            toyMeshRenderer = toy.GetComponent<MeshRenderer>();
            toyRigidbody = toy.AddComponent<Rigidbody>();

            // CreatePrimitive's SphereCollider has no PhysicMaterial at all by default, which
            // means collisions against the habitat's Floor/Walls (also unmaterialed) fall back to
            // Unity's zero-bounciness default -- the toy just deadened on contact instead of
            // bouncing, no matter how hard it was thrown. bounceCombine: Maximum means this alone
            // is enough regardless of what the Floor/Walls colliders end up with.
            var toyCollider = toy.GetComponent<SphereCollider>();
            toyCollider.material = new PhysicsMaterial("ToyBounce")
            {
                bounciness = 0.75f,
                dynamicFriction = 0.4f,
                staticFriction = 0.4f,
                bounceCombine = PhysicsMaterialCombine.Maximum,
                frictionCombine = PhysicsMaterialCombine.Average,
            };

            toy.SetActive(false);
        }

        /// <summary>Begins a Play hold: activates and re-skins the toy, positions it at worldPoint, and holds it kinematic until Release.</summary>
        public void BeginHold(Vector3 worldPoint)
        {
            if (IsBusy) return;
            IsBusy = true;

            ApplyAppearance(habitatRuntime.Animal.Definition.ToyAppearance);

            toy.transform.SetParent(transform, false);
            toy.transform.position = worldPoint;
            toyRigidbody.isKinematic = true;
            toy.SetActive(true);
        }

        /// <summary>Called every frame while held, to follow the touch.</summary>
        public void UpdateHoldPosition(Vector3 worldPoint)
        {
            if (!IsBusy) return;
            toy.transform.position = worldPoint;
        }

        /// <summary>
        /// Throws the toy with the given velocity and immediately sends the animal after it --
        /// previously this waited for the toy's Rigidbody to settle below a velocity threshold
        /// (up to 5s) before even starting the chase, which read as the animal ignoring the throw
        /// and continuing to wander for a long, unexplained stretch. AnimalController.ChaseSequence
        /// re-targets the toy's live position every frame regardless, so it tracks a still-bouncing
        /// toy just fine -- by the time the animal is actually close enough to pick it up, the toy
        /// has virtually always settled on its own anyway.
        /// </summary>
        public void Release(Vector3 throwVelocity)
        {
            if (!IsBusy) return;
            toyRigidbody.isKinematic = false;
            toyRigidbody.linearVelocity = throwVelocity;
            PlayToyJuice(toy.transform.position);
            habitatRuntime.Animal.ChaseAndFetchToy(toy.transform, habitatRuntime.ToyDropPoint, OnDropped);
        }

        /// <summary>This habitat type's own juice around its toy (leaves for the Jungle banana, droplets for the Wetland frog ring...); the plain debug burst only if the habitat has none configured.</summary>
        private void PlayToyJuice(Vector3 position)
        {
            var kit = habitatRuntime.CareKit;
            if (kit != null && kit.HasToyJuice && JuiceVfx.Play(kit.ToyJuiceKind, position)) return;
            DebugInteractionVfx.SpawnBurst(position, DebugInteractionVfx.PlayColor);
        }

        private void OnDropped()
        {
            PlayToyJuice(toy.transform.position);
            StartCoroutine(DespawnAfterDelay());
        }

        private IEnumerator DespawnAfterDelay()
        {
            yield return new WaitForSeconds(economyConfig.ToyDropDurationSeconds);
            toy.SetActive(false);
            toy.transform.SetParent(transform, false);
            IsBusy = false;
        }

        private void ApplyAppearance(ToyAppearance appearance)
        {
            if (appearance.mesh != null) toyMeshFilter.mesh = appearance.mesh;
            if (appearance.materials != null && appearance.materials.Length > 0) toyMeshRenderer.materials = appearance.materials;
        }
    }
}
