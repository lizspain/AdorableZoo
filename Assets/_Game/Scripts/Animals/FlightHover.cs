using UnityEngine;
using UnityEngine.AI;

namespace RainbowZoo.Animals
{
    /// <summary>
    /// Makes a creature fly while it runs: the cosmetic model (and the tap collider with it) is lifted up to
    /// <see cref="maxHeight"/> metres above the NavMesh as the agent speeds up into the Run animation, bobs gently on
    /// the way, and settles back to the ground when it slows to a walk or stops. The NavMeshAgent itself stays on the
    /// floor -- only the visuals rise -- so pathing, stand points and bowl avoidance are unaffected.
    /// Currently used by the Dragon (added by DragonMythicalBuilder).
    /// </summary>
    [DisallowMultipleComponent]
    public class FlightHover : MonoBehaviour
    {
        [Tooltip("The cosmetic model to lift. Defaults to the child that holds the Animator.")]
        [SerializeField] private Transform model;
        [Tooltip("Highest the creature gets above the ground, in metres (bobbing included).")]
        [SerializeField] private float maxHeight = 1f;
        [Tooltip("Of maxHeight, how much is a gentle up-and-down swell rather than steady altitude.")]
        [SerializeField] private float bobAmount = 0.15f;
        [Tooltip("Swells per second.")]
        [SerializeField] private float bobFrequency = 0.8f;
        [Tooltip("Squared flat speed at which lift-off begins. Matches the Animator's Idle -> Walk blend threshold (0.2).")]
        [SerializeField] private float liftOffSqrSpeed = 0.2f;
        [Tooltip("Squared flat speed at which it is at full altitude. Matches the Animator's Run blend threshold (1).")]
        [SerializeField] private float fullSqrSpeed = 1f;
        [Tooltip("Seconds to climb/settle; larger is floatier.")]
        [SerializeField] private float smoothTime = 0.35f;

        private NavMeshAgent agent;
        private BoxCollider box;
        private Vector3 modelRestLocal;
        private Vector3 boxRestCenter;
        private float lift;      // current smoothed 0..1 flight weight
        private float liftVelocity;
        private float bobPhase;

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            box = GetComponent<BoxCollider>();
            if (model == null)
            {
                var animator = GetComponentInChildren<Animator>();
                if (animator != null) model = animator.transform;
            }
            if (model != null) modelRestLocal = model.localPosition;
            if (box != null) boxRestCenter = box.center;
            bobPhase = Random.value * Mathf.PI * 2f;
        }

        private void LateUpdate()
        {
            if (model == null || agent == null) return;

            Vector3 flat = agent.velocity;
            flat.y = 0f;
            float target = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(liftOffSqrSpeed, fullSqrSpeed, flat.sqrMagnitude));
            lift = Mathf.SmoothDamp(lift, target, ref liftVelocity, smoothTime);

            float bob = 0.5f + 0.5f * Mathf.Sin(bobPhase + Time.time * bobFrequency * Mathf.PI * 2f);
            float bobRange = Mathf.Min(bobAmount, maxHeight);
            float height = lift * ((maxHeight - bobRange) + bob * bobRange);

            float parentScale = Mathf.Max(0.0001f, model.parent != null ? model.parent.lossyScale.y : 1f);
            model.localPosition = modelRestLocal + Vector3.up * (height / parentScale);
            if (box != null) box.center = boxRestCenter + Vector3.up * (height / parentScale);
        }
    }
}
