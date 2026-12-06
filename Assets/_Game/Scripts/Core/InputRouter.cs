using RainbowZoo.Animals;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RainbowZoo.Core
{
    /// <summary>
    /// Resolves raw pointer input into Pet/Play/Feed, enforcing the screen-edge dead zone before
    /// any per-animal logic runs. Built on the Input System's device-agnostic Pointer so the same
    /// code path drives mouse-in-Editor and touch-on-device testing.
    ///
    /// Pressing directly on the animal's body or the food dish always resolves to Pet/Feed on
    /// release, regardless of hold duration or drag distance -- Play never claims those presses.
    /// A press starting on empty habitat floor (neither the animal nor the dish) is a Play
    /// candidate: once it exceeds the tap duration/movement thresholds (and that habitat's own
    /// Toy is free -- each habitat has its own, so Play on one never blocks Play on another), it
    /// becomes a hold, following the touch on the habitat's ground plane until release, then
    /// throwing the toy proportional to the total drag distance.
    ///
    /// Single-touch-only (doc, section 4): Pointer.current already collapses mouse/touch into
    /// one current pointer for the common single-finger/single-cursor case this drives today.
    /// Explicitly *rejecting* a second simultaneous finger while the first is still down needs
    /// Touchscreen.current's per-touch array, which hasn't been exercised without a physical
    /// touch device -- verify this specifically during device QA (Phase 11).
    /// </summary>
    public sealed class InputRouter : MonoBehaviour
    {
        [SerializeField] private Camera worldCamera;
        [SerializeField] private float screenEdgeDeadZonePixels = 40f;
        [SerializeField] private float tapMaxDurationSeconds = 0.3f;
        [SerializeField] private float tapMaxMovementPixels = 20f;
        [Tooltip("Height above the habitat's ground plane the toy is held at while dragging.")]
        [SerializeField] private float dragHeightOffset = 0.3f;
        [Tooltip("Kept clear of the habitat's actual walls (HabitatRuntime.HalfExtent) so the held toy never visually clips into them.")]
        [SerializeField] private float dragClampMargin = 0.3f;
        [Tooltip("Scales the total drag distance (hold start -> release point) into throw speed -- the farther the drag, the harder the throw.")]
        [SerializeField] private float dragThrowForceMultiplier = 3f;
        [SerializeField] private float throwUpwardBoost = 1.5f;
        [SerializeField] private float maxThrowSpeed = 6f;

        // Habitat walls sit on Ignore Raycast (HabitatPrefabBuilder) since they exist purely as
        // physical containment for the thrown Toy, never as an interaction target -- excluding
        // that layer here is the other half of making that structural. Set in Awake(), not as a
        // static/field initializer -- Unity doesn't allow LayerMask.NameToLayer to be called from
        // a MonoBehaviour's static initializer context.
        private int raycastMask;

        private bool gestureActive;
        private bool playModeActive;
        private Vector2 pressScreenPos;
        private float pressTime;
        private AnimalController pressedAnimal;
        private HabitatRuntime pressedHabitat;
        private HabitatRuntime pressedFoodDishHabitat;
        private Vector3 holdStartPoint;
        private Vector3 lastDragPoint;

        private void Awake()
        {
            if (worldCamera == null) worldCamera = Camera.main;
            raycastMask = ~(1 << LayerMask.NameToLayer("Ignore Raycast"));
        }

        private void Update()
        {
            var pointer = Pointer.current;
            if (pointer == null || worldCamera == null) return;

            if (!gestureActive)
            {
                if (pointer.press.wasPressedThisFrame)
                {
                    BeginGesture(pointer.position.ReadValue());
                }
                return;
            }

            var screenPos = pointer.position.ReadValue();

            if (!playModeActive)
            {
                TryPromoteToPlayHold(screenPos);
            }
            else
            {
                DragToy(screenPos);
            }

            if (pointer.press.wasReleasedThisFrame)
            {
                EndGesture(screenPos);
            }
        }

        private void BeginGesture(Vector2 screenPos)
        {
            if (IsInDeadZone(screenPos)) return;

            gestureActive = true;
            playModeActive = false;
            pressScreenPos = screenPos;
            pressTime = Time.time;
            pressedAnimal = null;
            pressedHabitat = null;
            pressedFoodDishHabitat = null;

            var ray = worldCamera.ScreenPointToRay(screenPos);
            if (!Physics.Raycast(ray, out var hit, 500f, raycastMask, QueryTriggerInteraction.Collide)) return;

            pressedHabitat = hit.collider.GetComponentInParent<HabitatRuntime>();
            pressedAnimal = hit.collider.GetComponentInParent<AnimalController>();

            // A habitat currently faded into the background (HabitatOcclusionFader, e.g. a closer
            // row blocking the view of a focused interaction) shouldn't be interactable while it's
            // visibly faded -- but any OTHER habitat that's simply not the current focus target,
            // and isn't faded, stays fully interactable. Treat a press on a faded one as if it hit
            // nothing at all.
            var fader = HabitatOcclusionFader.Instance;
            if (fader != null && pressedHabitat != null && fader.IsHabitatFaded(pressedHabitat.gameObject))
            {
                pressedHabitat = null;
                pressedAnimal = null;
                return;
            }

            if (pressedHabitat != null && pressedHabitat.FoodDish != null && hit.collider.transform == pressedHabitat.FoodDish)
            {
                pressedFoodDishHabitat = pressedHabitat;
            }
        }

        private void TryPromoteToPlayHold(Vector2 screenPos)
        {
            // Pressing the animal directly is always Pet, never upgrades to Play, regardless of
            // hold duration or drag distance -- Play only starts from empty habitat floor, well
            // clear of the animal's own body collider. Without this, an ordinary Pet click that
            // drifted a few pixels or lasted a touch long (easy to do by accident) would silently
            // launch the several-seconds-long Toy sequence instead of the instant Pet reaction.
            if (pressedAnimal != null) return;
            if (pressedHabitat == null || pressedFoodDishHabitat != null) return;

            var toy = pressedHabitat.Toy;
            if (toy == null || toy.IsBusy) return;

            float duration = Time.time - pressTime;
            float movement = Vector2.Distance(pressScreenPos, screenPos);
            bool becameHold = duration > tapMaxDurationSeconds || movement > tapMaxMovementPixels;
            if (!becameHold) return;

            var worldPoint = ProjectToHabitatPlane(pressedHabitat, screenPos);
            if (!worldPoint.HasValue) return;

            toy.BeginHold(worldPoint.Value);
            pressedHabitat.Animal?.WakeFromSleep(); // picking up the toy is an interaction with the habitat
            playModeActive = true;
            holdStartPoint = worldPoint.Value;
            lastDragPoint = worldPoint.Value;
        }

        private void DragToy(Vector2 screenPos)
        {
            var worldPoint = ComputeDragPoint(pressedHabitat, screenPos);
            pressedHabitat.Toy?.UpdateHoldPosition(worldPoint);
            lastDragPoint = worldPoint;
        }

        private void EndGesture(Vector2 screenPos)
        {
            gestureActive = false;

            if (playModeActive)
            {
                playModeActive = false;
                // Throw force is a function of total drag distance (start of hold -> release),
                // not last-frame velocity -- a slow, long drag throws just as hard as a fast
                // flick covering the same distance, which reads more predictably to a child than
                // velocity-based flicking would.
                var dragDelta = lastDragPoint - holdStartPoint;
                var throwVelocity = dragDelta * dragThrowForceMultiplier + Vector3.up * throwUpwardBoost;
                pressedHabitat.Toy?.Release(Vector3.ClampMagnitude(throwVelocity, maxThrowSpeed));
                FocusCameraOnPressedHabitat();
            }
            else if (pressedFoodDishHabitat != null)
            {
                // Unconditional, not tap-gated: Play can never claim a press that started on the
                // dish or the animal's body (see TryPromoteToPlayHold), so any release reaching
                // here from one of those presses should resolve as Feed/Pet regardless of how
                // long it was held or how far it drifted while still over the target.
                if (pressedFoodDishHabitat.Animal != null && pressedFoodDishHabitat.Animal.TryFeed())
                {
                    FocusCameraOnPressedHabitat();
                }
            }
            else if (pressedAnimal != null)
            {
                if (pressedAnimal.TryPet())
                {
                    FocusCameraOnPressedHabitat();
                }
            }
            else if (pressedHabitat != null)
            {
                // A tap on bare habitat floor: nothing to pet or feed, but it still disturbs a sleeping animal.
                pressedHabitat.Animal?.WakeFromSleep();
            }

            pressedAnimal = null;
            pressedHabitat = null;
            pressedFoodDishHabitat = null;
        }

        /// <summary>Gentle camera zoom toward whichever habitat this gesture landed on (design: "zoom in on an animal habitat when an interaction is clicked or tapped"), only fired once the interaction actually registers -- never on a tap that TryPet/TryFeed rejected (e.g. still on cooldown).</summary>
        private void FocusCameraOnPressedHabitat()
        {
            if (pressedHabitat == null) return;
            CameraRig.Instance?.FocusOnHabitat(pressedHabitat.transform.position);
        }

        /// <summary>
        /// Ray-plane intersection at the habitat's ground height, clamped to the habitat's actual
        /// footprint. Used only to establish the ONE-OFF starting point of a hold (where the
        /// finger first crossed the tap thresholds) -- see ComputeDragPoint for why continuous
        /// per-frame dragging no longer uses this.
        /// </summary>
        private Vector3? ProjectToHabitatPlane(HabitatRuntime habitat, Vector2 screenPos)
        {
            float planeHeight = habitat.transform.position.y + dragHeightOffset;
            var plane = new Plane(Vector3.up, new Vector3(0f, planeHeight, 0f));
            var ray = worldCamera.ScreenPointToRay(screenPos);
            if (!plane.Raycast(ray, out float distance)) return null;

            return ClampToHabitatFloor(habitat, ray.GetPoint(distance));
        }

        /// <summary>
        /// Slingshot drag: the toy's position is holdStartPoint plus the screen-space drag delta
        /// (since the hold began) converted to world units along the camera's own ground-projected
        /// right/forward axes, at a FIXED world-units-per-pixel scale -- not a fresh ground-plane
        /// raycast every frame. A per-frame raycast is nonlinear for a camera pitched down at a
        /// fixed angle: the same screen-pixel delta covers very different world distances
        /// depending on whether the ray is nearer the horizon (shallow, covers lots of ground) or
        /// nearer straight-down (steep, covers little), which is exactly why dragging toward the
        /// top of the screen reached the habitat wall almost immediately while dragging toward the
        /// bottom barely moved the toy at all before this fix. A uniform linear scale is symmetric
        /// in every screen direction by construction, gains more world displacement (and therefore
        /// throw speed, in EndGesture) the further the drag goes -- exactly the "pull back on a
        /// rubber band" feel asked for -- and is still clamped to the habitat's own footprint, so
        /// the toy never passes through a wall regardless of how far the finger drags.
        /// </summary>
        private Vector3 ComputeDragPoint(HabitatRuntime habitat, Vector2 screenPos)
        {
            var camTransform = worldCamera.transform;
            Vector3 groundRight = camTransform.right;
            Vector3 groundForward = new Vector3(camTransform.forward.x, 0f, camTransform.forward.z).normalized;

            float planeHeight = habitat.transform.position.y + dragHeightOffset;
            float distanceToGround = Mathf.Max(0.01f, Mathf.Abs(camTransform.position.y - planeHeight));
            float worldUnitsPerPixel = 2f * distanceToGround * Mathf.Tan(worldCamera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;

            Vector2 screenDelta = screenPos - pressScreenPos;
            Vector3 worldDelta = groundRight * (screenDelta.x * worldUnitsPerPixel) + groundForward * (screenDelta.y * worldUnitsPerPixel);

            return ClampToHabitatFloor(habitat, holdStartPoint + worldDelta);
        }

        /// <summary>Clamps a world point's X/Z to the habitat's actual footprint (HabitatRuntime.HalfExtent, minus a small margin so the toy doesn't visually clip into the walls) and pins Y to the habitat's drag-height plane.</summary>
        private Vector3 ClampToHabitatFloor(HabitatRuntime habitat, Vector3 point)
        {
            var center = habitat.transform.position;
            float limit = HabitatRuntime.HalfExtent - dragClampMargin;
            float clampedX = Mathf.Clamp(point.x - center.x, -limit, limit);
            float clampedZ = Mathf.Clamp(point.z - center.z, -limit, limit);

            return new Vector3(center.x + clampedX, center.y + dragHeightOffset, center.z + clampedZ);
        }

        private bool IsInDeadZone(Vector2 screenPos)
        {
            return screenPos.x < screenEdgeDeadZonePixels || screenPos.x > Screen.width - screenEdgeDeadZonePixels
                || screenPos.y < screenEdgeDeadZonePixels || screenPos.y > Screen.height - screenEdgeDeadZonePixels;
        }
    }
}
