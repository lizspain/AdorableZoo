using System;
using System.Collections;
using System.Collections.Generic;
using RainbowZoo.Core;
using Suriyun;
using UnityEngine;
using UnityEngine.AI;

namespace RainbowZoo.Animals
{
    /// <summary>
    /// Drives one placed animal's local state machine (Idle/Wander -> Rest/Eat/Chase -> Jump ->
    /// back to Idle/Wander), composed on top of Suriyun's ControllerPetZoo (NavMeshAgent +
    /// Animator speed bridge) rather than duplicating its movement logic. ControllerPetZoo's own
    /// trigger-zone Eat/Rest detection is intentionally unused -- interactions are tap-driven
    /// (InputRouter), so this drives the "eating"/"resting" Animator bools directly instead.
    /// </summary>
    [RequireComponent(typeof(ControllerPetZoo))]
    public sealed class AnimalController : MonoBehaviour
    {
        private enum State { IdleWander, Reacting, Chasing, Sleeping }
        private enum QueuedInteraction { None, Pet, Feed }

        [SerializeField] private float wanderRadius = 1.6f;
        [Tooltip("Multiplies the animal prefab's own NavMeshAgent.speed -- the vendor's baked-in ambient wander speed, tuned for their original open-field demo scale -- so ordinary wandering reads as casual/relaxed rather than brisk. Went 0.7 -> 0.45 -> 0.25 across three rounds of \"tune it down even more.\" Chase/Feed-approach speed (ZooEconomyConfig.ChaseSpeed, applied and restored around agent.speed elsewhere) is a separate absolute value and unaffected by this.")]
        [SerializeField] private float wanderSpeedMultiplier = 0.085f; // 6 * 0.085 = ~0.5 m/s: a clear Walk. At 0.25 (1.5 m/s) the squared-speed blend was always fully Run.
        [Tooltip("Overrides the animal prefab's own NavMeshAgent.stoppingDistance, which vendor prefabs set for their original open-field demo scale (e.g. 2 units) -- far too large for our 4x4 habitat, where it made the agent consider itself 'arrived' the instant SetDestination was called, before moving at all.")]
        [SerializeField] private float stoppingDistance = 0.15f;
        [SerializeField] private float waypointArrivalThreshold = 0.15f;
        [SerializeField] private float minIdlePauseSeconds = 0.5f;
        [SerializeField] private float maxIdlePauseSeconds = 2f;
        [Tooltip("How long the Jump celebration is given to play before returning to Idle/Wander.")]
        [SerializeField] private float jumpCelebrationSeconds = 0.6f;
        [Tooltip("How close (meters) counts as 'arrived' when chasing the toy or carrying it to the drop point.")]
        [SerializeField] private float pickupDistance = 0.5f;
        [Tooltip("Safety valve: gives up waiting to arrive at the toy or the drop point after this long, proceeding from wherever the agent actually got to, rather than risk stalling forever on an unreachable destination.")]
        [SerializeField] private float chaseTimeoutSeconds = 6f;
        [Tooltip("Minimum time after a fresh throw before the chase is allowed to consider the toy 'caught,' even if the animal is already standing within pickupDistance of it. A 4x4 habitat is small enough that the animal can otherwise reach a just-thrown toy in a couple of frames, catching it before its bounce/flight (ToyController's PhysicMaterial) is ever actually visible -- this just makes the chase keep tracking it for a beat first.")]
        [SerializeField] private float minToyFlightSecondsBeforePickup = 0.5f;
        [Tooltip("How many random legs the animal runs around the habitat with the toy (still at ChaseSpeed) after picking it up, before heading to the Toy Drop Point -- purely a visual flourish so Play doesn't read as an instant pickup-and-drop.")]
        [SerializeField] private int playCarryAroundLegs = 2;
        [Tooltip("How close (meters) to its stand point beside the food bowl counts as 'arrived' when walking over to eat. The bowl is carved out of the NavMesh, so the animal stops at the nearest walkable spot next to it.")]
        [SerializeField] private float feedArrivalDistance = 0.3f;
        [Tooltip("How far from the bowl's centre to search the NavMesh for the animal's stand point.")]
        [SerializeField] private float feedStandSearchRadius = 2.5f;
        [Tooltip("Safety valve for Feed: the animal never waits longer than this for the food bag to finish filling the bowl before it starts eating anyway.")]
        [SerializeField] private float maxWaitForBowlSeconds = 4f;
        [Tooltip("Safety valve per carry-around leg -- same reasoning as chaseTimeoutSeconds.")]
        [SerializeField] private float playCarryAroundLegTimeoutSeconds = 1.5f;
        [Header("Sleep")]
        [Tooltip("Chance, each time the animal finishes a wander leg and its short pause, that it lies down for a nap instead of wandering on.")]
        [Range(0f, 1f)] [SerializeField] private float sleepChance = 0.35f;
        [SerializeField] private float minSleepSeconds = 10f;
        [SerializeField] private float maxSleepSeconds = 30f;
        [Tooltip("How long the get-up transition is given before the animal wanders (or reacts to whatever woke it).")]
        [SerializeField] private float sleepWakeSeconds = 0.7f;
        [Tooltip("Cross-fade time from the lying-down (Rest) or head-down (Eat) pose back to Idle. The animal holds still for this, and only walks off once it is standing.")]
        [SerializeField] private float standUpBlendSeconds = 0.35f;
        [Tooltip("Seconds between the little snore bubbles floating up while it sleeps (random between the two).")]
        [SerializeField] private Vector2 snoreBubbleSeconds = new Vector2(1.8f, 3.2f);

        private ControllerPetZoo controllerPetZoo;
        private NavMeshAgent agent;
        private AudioSource audioSource;
        private string lastAnimatorState;
        private AnimalDefinition definition;
        private ZooEconomyConfig economyConfig;
        private Transform runtimeAttachmentPoint;
        private Transform foodDishTransform;
        private HabitatRuntime habitat;
        private Vector3 habitatCenter;
        private float pauseTimer;
        private bool waitingAtWaypoint;
        private bool initialized;
        private State state = State.IdleWander;
        private QueuedInteraction queuedInteraction = QueuedInteraction.None;
        private float lastPetTime = float.NegativeInfinity;
        private float lastFeedTime = float.NegativeInfinity;
        private bool suppressNextJumpSfx;
        private bool isSimplified;
        private float sleepEndTime;
        private Coroutine snoreRoutine;
        private Coroutine calmNapRoutine;
        private Vector3 calmNapBaseScale;

        // Calm nap (AnimalDefinition.CalmSleepPose): Idle in slow motion plus a gentle breathing scale.
        private const float CalmNapAnimatorSpeed = 0.2f;
        private const float CalmNapBreathAmount = 0.018f;
        private const float CalmNapBreathSeconds = 3.6f;

        public AnimalDefinition Definition => definition;

        private static readonly int ParamEating = Animator.StringToHash("eating");
        private static readonly int ParamResting = Animator.StringToHash("resting");
        private static readonly int StateIdle = Animator.StringToHash("Base.Idle");
        private static readonly int StateRest = Animator.StringToHash("Base.Rest");
        private static readonly int StateEat = Animator.StringToHash("Base.Eat");

        private void Awake()
        {
            controllerPetZoo = GetComponent<ControllerPetZoo>();

            // [RequireComponent(typeof(ControllerPetZoo))] silently adds a *blank* one (agent and
            // mecanim both null) if this prefab doesn't already have a properly-wired instance --
            // which happens when an AnimalDefinition's Animal Prefab points at a plain cosmetic
            // Suriyun prefab (e.g. "BearA") instead of the Agent- variant (e.g. "Agent-BearA")
            // that actually has NavMeshAgent + ControllerPetZoo configured. Left unchecked, that
            // produces a cryptic NullReferenceException spamming from vendor code every frame
            // instead of pointing at the actual mistake.
            if (controllerPetZoo.agent == null || controllerPetZoo.mecanim == null)
            {
                string agentStatus = controllerPetZoo.agent != null ? "ok" : "NULL";
                string mecanimStatus = controllerPetZoo.mecanim != null ? "ok" : "NULL";
                Debug.LogError($"[Animal] '{name}' has an unconfigured ControllerPetZoo (agent={agentStatus}, mecanim={mecanimStatus}) -- " +
                    "its AnimalDefinition's Animal Prefab is very likely a plain cosmetic Suriyun prefab rather than an Agent-* variant. " +
                    "Disabling this instance to avoid a NullReferenceException spam.", this);
                controllerPetZoo.enabled = false; // its own Update() would otherwise keep crashing on the same null agent every frame
                enabled = false;
                return;
            }

            agent = controllerPetZoo.agent;
            agent.stoppingDistance = stoppingDistance;
            agent.speed *= wanderSpeedMultiplier;

            audioSource = GetComponent<AudioSource>();
            if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
        }

        /// <summary>Called by ZooManager once this animal's habitat NavMesh has been baked.</summary>
        public void Initialize(Vector3 habitatWorldCenter, AnimalDefinition animalDefinition, ZooEconomyConfig config, Transform foodDish)
        {
            habitatCenter = habitatWorldCenter;
            definition = animalDefinition;
            economyConfig = config;
            foodDishTransform = foodDish;
            habitat = GetComponentInParent<HabitatRuntime>();
            runtimeAttachmentPoint = ResolveRuntimeAttachmentPoint();
            // A species-specific Animator (e.g. the elephant's head-sway eat animation) replaces the shared vendor controller.
            var animator = controllerPetZoo != null ? controllerPetZoo.mecanim : null;
            if (animator != null && definition.AnimatorController != null && animator.runtimeAnimatorController != definition.AnimatorController)
            {
                animator.runtimeAnimatorController = definition.AnimatorController;
            }
            initialized = true;
            PickNewWanderDestination();
        }

        /// <summary>
        /// AnimalDefinition.AttachmentPoint is a Transform on the *prefab asset*, not this
        /// instantiated animal -- Unity gives every instance its own copy of the hierarchy, so we
        /// resolve the equivalent child here by relative path rather than reusing the reference
        /// directly. Falls back to this animal's own root if unset or unresolvable, so Play still
        /// works (toy just carries at the root) before every AnimalDefinition has one authored.
        /// </summary>
        private Transform ResolveRuntimeAttachmentPoint()
        {
            if (definition.AttachmentPoint == null || definition.AnimalPrefab == null) return transform;

            var path = RelativePath(definition.AnimalPrefab.transform, definition.AttachmentPoint);
            var found = string.IsNullOrEmpty(path) ? transform : transform.Find(path);
            if (found == null)
            {
                Debug.LogWarning($"[Animal] {name}: couldn't resolve AttachmentPoint path '{path}' on the instantiated animal; falling back to the root transform for toy-carrying.", this);
                return transform;
            }
            return found;
        }

        private static string RelativePath(Transform root, Transform target)
        {
            if (target == root) return "";
            var segments = new List<string>();
            for (var current = target; current != null && current != root; current = current.parent)
            {
                segments.Insert(0, current.name);
            }
            return string.Join("/", segments);
        }

        private void Update()
        {
            if (!isSimplified)
            {
                PollAnimatorAudio(); // always runs, independent of our own state machine below
            }

            if (initialized && state == State.Sleeping)
            {
                // Off-camera animals hold their nap rather than burning through it where nobody can see.
                if (!isSimplified && Time.time >= sleepEndTime) WakeFromSleep();
                return;
            }

            if (!initialized || state != State.IdleWander || agent == null || !agent.isOnNavMesh || isSimplified) return;

            if (waitingAtWaypoint)
            {
                pauseTimer -= Time.deltaTime;
                if (pauseTimer <= 0f)
                {
                    waitingAtWaypoint = false;
                    if (UnityEngine.Random.value < sleepChance) BeginSleep();
                    else PickNewWanderDestination();
                }
                return;
            }

            if (!agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + waypointArrivalThreshold)
            {
                waitingAtWaypoint = true;
                pauseTimer = UnityEngine.Random.Range(minIdlePauseSeconds, maxIdlePauseSeconds);
            }
        }

        /// <summary>
        /// Audio Architecture (design doc section 9): SFX are fired from Animator state
        /// transitions, never directly from raw input. The vendor Animator Controllers can't be
        /// edited here to add Animation Events/StateMachineBehaviours, so this polls
        /// ControllerPetZoo's own friendly state name each frame and fires exactly once per
        /// transition -- the same sync guarantee (audio can't drift from what's animating),
        /// detected rather than authored. "Move" only triggers Play's SFX while we're actually
        /// Chasing (not during ordinary ambient wandering, which is also a "Move" state).
        /// </summary>
        private void PollAnimatorAudio()
        {
            if (controllerPetZoo == null || definition == null || AudioDirector.Instance == null) return;

            string current = controllerPetZoo.GetCurrentState();
            if (current == lastAnimatorState) return;
            lastAnimatorState = current;

            switch (current)
            {
                case "Rest":
                    // The same Rest animation is the nap pose, which shouldn't make the pet sound.
                    if (state != State.Sleeping) AudioDirector.Instance.PlaySfx(audioSource, definition.PetSfx);
                    break;
                case "Eat":
                    AudioDirector.Instance.PlaySfx(audioSource, definition.FeedSfx);
                    break;
                case "Move":
                    if (state == State.Chasing)
                    {
                        AudioDirector.Instance.PlaySfx(audioSource, definition.PlaySfx);
                    }
                    break;
                case "Jump":
                    // The zoo-wide Care Meter completion beat (PlayCelebration, called on every
                    // placed animal at once) also drives this same "Jump" state but must stay
                    // silent here -- that moment gets its own tableau-appear SFX instead (see
                    // AudioDirector.PlayTableauFanfare / OfferTableauController), not this
                    // per-animal clip layered N times over each other.
                    if (suppressNextJumpSfx)
                    {
                        suppressNextJumpSfx = false;
                    }
                    else
                    {
                        AudioDirector.Instance.PlaySfx(audioSource, definition.CelebrationSfx);
                    }
                    break;
            }
        }

        /// <summary>
        /// Tap on this animal's body collider. Rejected outright (not queued) if still within the
        /// anti-spam cooldown since the last Pet, regardless of whether the animal is otherwise
        /// free -- that cooldown is deliberately separate from how long the Rest animation plays.
        /// Otherwise: if free, reacts immediately; if mid-reaction or mid-chase, this is queued
        /// (replacing any previously queued interaction) and fires the instant the current one
        /// finishes -- no re-tap needed, and no waiting out a full extra lock on top of whatever's
        /// already in progress.
        /// </summary>
        public bool TryPet()
        {
            if (Time.time - lastPetTime < economyConfig.PetLockSeconds) return false;
            lastPetTime = Time.time;

            if (state == State.Sleeping)
            {
                // Already lying down in the Rest pose: the brush simply arrives over the sleeper, who then jumps up happy.
                EndSleepKeepingPose();
                if (definition != null && AudioDirector.Instance != null) AudioDirector.Instance.PlaySfx(audioSource, definition.PetSfx);
                BeginPet();
            }
            else if (state == State.IdleWander)
            {
                BeginPet();
            }
            else
            {
                queuedInteraction = QueuedInteraction.Pet;
            }
            return true;
        }

        /// <summary>Tap on this habitat's food dish. Same cooldown-then-immediate-or-queued rule as Pet.</summary>
        public bool TryFeed()
        {
            if (Time.time - lastFeedTime < economyConfig.FeedLockSeconds) return false;
            lastFeedTime = Time.time;

            if (state == State.Sleeping)
            {
                // Wake up first; the queued Feed fires as soon as the get-up transition is done.
                queuedInteraction = QueuedInteraction.Feed;
                WakeFromSleep();
            }
            else if (state == State.IdleWander)
            {
                BeginFeed();
            }
            else
            {
                queuedInteraction = QueuedInteraction.Feed;
            }
            return true;
        }

        // ---- Sleep ------------------------------------------------------------------------------
        // A nap is the species' own Rest animation (every vendor controller's Rest clip is a lie-down loop) held for
        // 10-30 s, with a snore bubble now and then. Pet reuses that same pose, so petting a sleeper needs no transition.

        private void BeginSleep()
        {
            if (controllerPetZoo == null || controllerPetZoo.mecanim == null) { PickNewWanderDestination(); return; }

            state = State.Sleeping;
            sleepEndTime = Time.time + UnityEngine.Random.Range(minSleepSeconds, maxSleepSeconds);
            if (agent != null && agent.isOnNavMesh)
            {
                agent.ResetPath();
                agent.isStopped = true; // held in place for the whole nap; StandUpInPlace releases it
            }
            if (definition != null && definition.CalmSleepPose)
            {
                // The vendor Rest clip for these species rolls/wiggles, so hold the calm Idle pose instead.
                calmNapRoutine = StartCoroutine(CalmNap());
            }
            else
            {
                controllerPetZoo.mecanim.SetBool(ParamResting, true);
            }
            snoreRoutine = StartCoroutine(SnoreBubbles());
        }

        private IEnumerator CalmNap()
        {
            var visual = controllerPetZoo.mecanim.transform;
            calmNapBaseScale = visual.localScale;
            controllerPetZoo.mecanim.speed = CalmNapAnimatorSpeed;
            float t = 0f;
            while (true)
            {
                t += Time.deltaTime;
                visual.localScale = calmNapBaseScale * (1f + CalmNapBreathAmount * Mathf.Sin(t * Mathf.PI * 2f / CalmNapBreathSeconds));
                yield return null;
            }
        }

        private void EndCalmNap()
        {
            if (calmNapRoutine == null) return;
            StopCoroutine(calmNapRoutine);
            calmNapRoutine = null;
            if (controllerPetZoo != null && controllerPetZoo.mecanim != null)
            {
                controllerPetZoo.mecanim.speed = 1f;
                controllerPetZoo.mecanim.transform.localScale = calmNapBaseScale;
            }
        }

        /// <summary>
        /// Ends a nap because the player interacted with this animal or its habitat (also called by InputRouter/ToyController
        /// for habitat taps and toy holds). Gets up, then carries on -- with whatever interaction was queued, or wandering.
        /// </summary>
        public void WakeFromSleep()
        {
            if (state != State.Sleeping) return;
            StopSnoring();
            EndCalmNap();
            controllerPetZoo.mecanim.SetBool(ParamResting, false);
            state = State.Reacting; // keeps new interactions queued until the get-up transition is done
            StartCoroutine(FinishWake());
        }

        private IEnumerator FinishWake()
        {
            yield return StandUpInPlace(sleepWakeSeconds);
            state = State.IdleWander;
            ResumeAfterFree();
        }

        /// <summary>
        /// Gets the animal back on its feet before it is allowed to move again. Every vendor controller's
        /// Rest -> Idle and Eat -> Idle transitions are gated on speed &gt; 0.1, not on the resting/eating
        /// bools, so clearing the bool alone left the animal lying (or head-down) until the NavMeshAgent
        /// had already started moving it -- it slid across the habitat while the pose blended out. This
        /// keeps the agent stopped, cross-fades straight to Idle, waits for that to finish (bounded by
        /// maxSeconds), and only then lets the agent move.
        /// </summary>
        private IEnumerator StandUpInPlace(float maxSeconds)
        {
            if (agent != null && agent.isOnNavMesh)
            {
                agent.ResetPath();
                agent.isStopped = true;
            }

            var animator = controllerPetZoo != null ? controllerPetZoo.mecanim : null;
            if (animator != null && animator.isActiveAndEnabled)
            {
                bool lyingOrEating = IsStillPose(animator.GetCurrentAnimatorStateInfo(0).fullPathHash)
                    || (animator.IsInTransition(0) && IsStillPose(animator.GetNextAnimatorStateInfo(0).fullPathHash));
                if (lyingOrEating && animator.HasState(0, StateIdle))
                {
                    animator.CrossFadeInFixedTime(StateIdle, standUpBlendSeconds, 0);
                }
                yield return null; // the cross-fade starts on the Animator's next update

                float waited = 0f;
                while (waited < maxSeconds && (animator.IsInTransition(0) || IsStillPose(animator.GetCurrentAnimatorStateInfo(0).fullPathHash)))
                {
                    waited += Time.deltaTime;
                    yield return null;
                }
            }

            if (agent != null && agent.isOnNavMesh) agent.isStopped = isSimplified;
        }

        private static bool IsStillPose(int fullPathHash) => fullPathHash == StateRest || fullPathHash == StateEat;

        /// <summary>Leaves the sleeping state without touching the Rest pose (the caller carries straight on in it).</summary>
        private void EndSleepKeepingPose()
        {
            StopSnoring();
            EndCalmNap();
            state = State.Reacting;
        }

        private void StopSnoring()
        {
            if (snoreRoutine != null) StopCoroutine(snoreRoutine);
            snoreRoutine = null;
        }

        // Where this animal's mouth/beak is: the toy's carry point, also where sleep bubbles come from.
        private const float SnoreBubbleScale = 0.45f;
        private const float SnoutSearchRadius = 0.6f;   // only mesh within this distance of the carry bone counts as "head"
        private const float SnoutTipInset = 0.02f;      // pull the point slightly back inside the tip
        private bool carryResolved;
        private Vector3 carryLocal;

        private Vector3 CarryWorldPosition() => runtimeAttachmentPoint != null ? runtimeAttachmentPoint.TransformPoint(CarryLocalPosition()) : transform.position + Vector3.up * 0.7f;

        private Vector3 CarryLocalPosition()
        {
            if (carryResolved) return carryLocal;
            carryLocal = definition.ToyAttachmentOffset;
            if (definition.ToyAtSnoutTip && runtimeAttachmentPoint != null && TryFindSnoutTipLocal(out var tip)) carryLocal = tip;
            carryResolved = true;
            return carryLocal;
        }

        /// <summary>Forward-most mesh vertex within SnoutSearchRadius of the carry bone, expressed in that bone's local space (so it follows the head through every animation).</summary>
        private bool TryFindSnoutTipLocal(out Vector3 local)
        {
            local = Vector3.zero;
            var head = runtimeAttachmentPoint.position;
            var forward = transform.forward;
            bool found = false;
            float best = float.NegativeInfinity;
            var tip = Vector3.zero;
            var baked = new Mesh();
            var verts = new List<Vector3>();
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                smr.BakeMesh(baked, true);
                baked.GetVertices(verts);
                var toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                foreach (var v in verts)
                {
                    var world = toWorld.MultiplyPoint3x4(v);
                    if ((world - head).sqrMagnitude > SnoutSearchRadius * SnoutSearchRadius) continue;
                    float along = Vector3.Dot(world - head, forward);
                    if (along > best) { best = along; tip = world; found = true; }
                }
            }
            UnityEngine.Object.Destroy(baked);
            if (!found) return false;
            local = runtimeAttachmentPoint.InverseTransformPoint(tip - forward * SnoutTipInset);
            return true;
        }

        private IEnumerator SnoreBubbles()
        {
            while (true)
            {
                yield return new WaitForSeconds(UnityEngine.Random.Range(snoreBubbleSeconds.x, snoreBubbleSeconds.y));
                if (!isSimplified) JuiceVfx.Play(JuiceKind.Bubble, CarryWorldPosition(), SnoreBubbleScale);
            }
        }

        private void BeginPet()
        {
            StartCoroutine(PetSequence());
        }

        private void BeginFeed()
        {
            StartCoroutine(FeedSequence());
        }

        /// <summary>Called whenever a reaction or chase finishes: fires whatever got queued during it, or resumes wandering if nothing did.</summary>
        private void ResumeAfterFree()
        {
            switch (queuedInteraction)
            {
                case QueuedInteraction.Pet:
                    queuedInteraction = QueuedInteraction.None;
                    BeginPet();
                    break;
                case QueuedInteraction.Feed:
                    queuedInteraction = QueuedInteraction.None;
                    BeginFeed();
                    break;
                default:
                    PickNewWanderDestination();
                    break;
            }
        }

        /// <summary>Zoo-wide Care Meter completion beat (section 7) -- every placed animal plays this together,
        /// regardless of individual state. Visual only: the audio beat for this moment is the tableau's own
        /// fanfare (AudioDirector.PlayTableauFanfare), not this animal's CelebrationSfx.</summary>
        public void PlayCelebration()
        {
            suppressNextJumpSfx = true;
            if (state == State.Sleeping)
            {
                // Rest has no direct transition into Jump: get up first, then celebrate with everyone else.
                WakeFromSleep();
                StartCoroutine(CelebrateAfterWake());
                return;
            }
            controllerPetZoo.Jump();
            JuiceVfx.Play(JuiceKind.Coin, transform.position + Vector3.up * 0.8f);
        }

        private IEnumerator CelebrateAfterWake()
        {
            yield return new WaitForSeconds(sleepWakeSeconds);
            controllerPetZoo.Jump();
            JuiceVfx.Play(JuiceKind.Coin, transform.position + Vector3.up * 0.8f);
        }

        /// <summary>
        /// Off-camera simplification (design doc section 13, Phase 9): pauses wander/audio-polling
        /// while this habitat is outside the camera's frustum (HabitatVisibilityLod), and stops the
        /// NavMeshAgent outright rather than leaving it to keep steering toward a destination no one
        /// can see. Only touches idle wandering -- an animal can't be mid-interaction (Reacting/
        /// Chasing) while off-camera, since the player can't tap something they can't see, so those
        /// coroutines are left alone regardless of this flag. Resuming visibility picks a fresh
        /// wander destination rather than resuming a possibly long-stale path.
        /// </summary>
        public void SetSimplified(bool simplified)
        {
            if (isSimplified == simplified) return;
            isSimplified = simplified;

            if (agent == null || !agent.isOnNavMesh) return;

            if (isSimplified)
            {
                agent.isStopped = true;
            }
            else if (state == State.IdleWander)
            {
                agent.isStopped = false;
                waitingAtWaypoint = false; // otherwise Update() ignores the fresh destination below and counts down a stale pause timer from before this animal went off-camera
                PickNewWanderDestination();
            }
        }

        /// <summary>
        /// Play interaction, called by this habitat's own ToyController once the thrown toy has
        /// settled: chase to it, carry it to dropPoint (the habitat's Toy Drop Point), drop it,
        /// then report hearts and resume wandering. Waits for any in-progress Pet/Feed reaction to
        /// finish first rather than interrupting it, since a throw could land while this animal
        /// happens to already be mid-reaction.
        /// </summary>
        public void ChaseAndFetchToy(Transform toy, Transform dropPoint, Action onDropped)
        {
            WakeFromSleep();
            StartCoroutine(WaitThenChase(toy, dropPoint, onDropped));
        }

        private IEnumerator WaitThenChase(Transform toy, Transform dropPoint, Action onDropped)
        {
            while (state != State.IdleWander) yield return null;
            yield return ChaseSequence(toy, dropPoint, onDropped);
        }

        private IEnumerator ChaseSequence(Transform toy, Transform dropPoint, Action onDropped)
        {
            state = State.Chasing;
            float originalSpeed = agent.speed;
            agent.speed = economyConfig.ChaseSpeed;

            // Bounded rather than an unconditional while-until-arrived: a destination that turns
            // out to be unreachable (e.g. right at a NavMesh-eroded edge, as ToyDropPoint was)
            // must never spin forever -- that stalls this animal in State.Chasing permanently,
            // which blocks Pet/Feed on it for the rest of the session. Give up and proceed from
            // wherever the agent actually got to instead.
            //
            // Also gated on minToyFlightSecondsBeforePickup regardless of distance -- otherwise an
            // animal already standing near the throw point catches a just-thrown toy almost
            // instantly, before its bounce is ever visible.
            float elapsed = 0f;
            while ((elapsed < minToyFlightSecondsBeforePickup || Vector3.Distance(transform.position, toy.position) > pickupDistance) && elapsed < chaseTimeoutSeconds)
            {
                controllerPetZoo.SetDestination(toy.position);
                elapsed += Time.deltaTime;
                yield return null;
            }

            var toyRigidbody = toy.GetComponent<Rigidbody>();
            if (toyRigidbody != null) toyRigidbody.isKinematic = true;
            toy.SetParent(runtimeAttachmentPoint, true);
            // Not just Vector3.zero -- a bone's own pivot isn't always where a toy should
            // visually rest (e.g. a head bone's pivot can sit at the top of the skull rather than
            // near the mouth). ToyAttachmentOffset/RotationOffset are tuned per species via
            // Rainbow Zoo > Content > Toy Attachment Preview.
            toy.localPosition = CarryLocalPosition();
            toy.localRotation = Quaternion.Euler(definition.ToyAttachmentRotationOffset);
            if (habitat != null && habitat.CareKit != null && habitat.CareKit.HasToyJuice)
            {
                JuiceVfx.Play(habitat.CareKit.ToyJuiceKind, toy.position);
            }

            yield return CarryAroundHabitat();

            elapsed = 0f;
            while (Vector3.Distance(transform.position, dropPoint.position) > pickupDistance && elapsed < chaseTimeoutSeconds)
            {
                controllerPetZoo.SetDestination(dropPoint.position);
                elapsed += Time.deltaTime;
                yield return null;
            }

            // worldPositionStays:true keeps the toy exactly where it was carried (the attach
            // point, e.g. mouth height) rather than snapping it to dropPoint -- there's nothing
            // left to make it fall to the ground if it's already teleported there. Un-kinematic
            // afterward hands it to physics from that carried position, so it drops naturally
            // under gravity instead of popping straight to the floor.
            toy.SetParent(null, true);
            if (toyRigidbody != null) toyRigidbody.isKinematic = false;

            agent.speed = originalSpeed;

            controllerPetZoo.Jump();
            JuiceVfx.Play(JuiceKind.Star, transform.position + Vector3.up * 0.8f);
            ZooManager.Instance.ReportInteractionHearts(economyConfig.PlayHearts);
            onDropped?.Invoke();

            yield return new WaitForSeconds(jumpCelebrationSeconds);

            state = State.IdleWander;
            ResumeAfterFree();
        }

        /// <summary>Runs a few random legs around the habitat (still carrying the toy, still at ChaseSpeed) between pickup and heading to the Toy Drop Point -- otherwise Play reads as an instant grab-and-drop with no sense of actually playing.</summary>
        private IEnumerator CarryAroundHabitat()
        {
            for (int leg = 0; leg < playCarryAroundLegs; leg++)
            {
                var offset2D = UnityEngine.Random.insideUnitCircle * wanderRadius;
                var candidate = habitatCenter + new Vector3(offset2D.x, 0f, offset2D.y);
                if (!NavMesh.SamplePosition(candidate, out var hit, 1f, NavMesh.AllAreas)) continue;

                float legElapsed = 0f;
                while (Vector3.Distance(transform.position, hit.position) > waypointArrivalThreshold && legElapsed < playCarryAroundLegTimeoutSeconds)
                {
                    controllerPetZoo.SetDestination(hit.position);
                    legElapsed += Time.deltaTime;
                    yield return null;
                }
            }
        }

        /// <summary>
        /// Pet: the Rest animation plays in place while this habitat's brush/sponge (HabitatCareKit.PetToolPrefab)
        /// scrubs across the animal's back with hearts floating up, then the animal jumps and the hearts are
        /// reported. A habitat without a pet tool just keeps the old placeholder burst.
        /// </summary>
        private IEnumerator PetSequence()
        {
            state = State.Reacting;

            // Stand still to be brushed. Without this an animal tapped mid-walk kept following its wander
            // path under the brush, then lay down wherever it happened to arrive.
            if (agent != null && agent.isOnNavMesh)
            {
                agent.ResetPath();
                agent.isStopped = true;
            }

            var petTool = habitat != null && habitat.CareKit != null ? habitat.CareKit.PetToolPrefab : null;
            if (petTool == null)
            {
                DebugInteractionVfx.SpawnBurst(transform.position + Vector3.up * 0.5f, DebugInteractionVfx.PetColor);
            }
            else
            {
                StartCoroutine(PetToolFx.Run(transform, petTool, economyConfig.PetAnimationSeconds, habitat.CareKit.PetToolEulerDegrees, habitat.CareKit.PetToolScale, habitat.CareKit.PetToolVfxPrefab));
            }

            controllerPetZoo.mecanim.SetBool(ParamResting, true);

            yield return new WaitForSeconds(economyConfig.PetAnimationSeconds);

            controllerPetZoo.mecanim.SetBool(ParamResting, false);
            controllerPetZoo.Jump();
            // Hearts pop off the animal with its jump, and a matching small burst comes off the Care Meter's heart peg.
            JuiceVfx.Play(JuiceKind.Heart, transform.position + Vector3.up * 0.9f);
            ZooManager.Instance.ReportInteractionHearts(economyConfig.PetHearts);
            ZooManager.Instance.RequestHeartBurst(); // after the report, so the peg is already at its new position

            yield return new WaitForSeconds(jumpCelebrationSeconds);

            if (agent != null && agent.isOnNavMesh) agent.isStopped = isSimplified;
            state = State.IdleWander;
            ResumeAfterFree();
        }

        /// <summary>
        /// Feed: jump immediately (acknowledging the tap) while the habitat's food bag pops in and
        /// pours into the (empty-by-default) bowl, walk to the dish, play the Eat animation once the
        /// bowl is full, empty the bowl again when Eat completes, then report hearts and resume
        /// wandering -- unlike Pet, this involves real movement rather than reacting in place.
        /// </summary>
        private IEnumerator FeedSequence()
        {
            state = State.Reacting;
            controllerPetZoo.Jump();

            var bowl = habitat != null ? habitat.FoodBowl : null;
            if (bowl != null)
            {
                bowl.SetFull(false); // defensive: always start from the empty bowl
                habitat.StartCoroutine(FeedBagFx.PourIntoBowl(habitat));
            }

            if (foodDishTransform != null)
            {
                // Boosted the same as Play's approach to the toy -- previously this walked at
                // ordinary wander speed, so a dish tap while the animal was on the far side of
                // the habitat read as a long, unexplained pause before Eat/VFX ever fired.
                float originalSpeed = agent.speed;
                agent.speed = economyConfig.ChaseSpeed;

                // The bowl itself is carved out of the NavMesh (the animal walks around it, never through it), so the
                // dish's own position is unreachable -- stand at the nearest walkable point beside it instead.
                Vector3 standPoint = foodDishTransform.position;
                if (NavMesh.SamplePosition(standPoint, out var standHit, feedStandSearchRadius, NavMesh.AllAreas))
                {
                    standPoint = standHit.position;
                }

                float elapsed = 0f;
                while (Vector3.Distance(transform.position, standPoint) > feedArrivalDistance && elapsed < chaseTimeoutSeconds)
                {
                    controllerPetZoo.SetDestination(standPoint);
                    elapsed += Time.deltaTime;
                    yield return null;
                }

                agent.speed = originalSpeed;
            }

            // Clear the current path and give one frame for ControllerPetZoo.Update() to feed the
            // resulting speed=0 into the Animator before triggering Eat -- if its Idle/Eat
            // transition is gated on speed being ~0 (as Idle/Move already are), setting the bool
            // while the agent still had residual velocity mid-deceleration could mean the
            // transition's condition wasn't met yet. Deliberately not touching agent.velocity
            // directly here (tried that, suspect it's what broke Feed and Pet across the board
            // last round -- ResetPath() alone is the well-established, safe way to stop an agent).
            agent.ResetPath();
            yield return null;

            // Turn to face the bowl before eating (the agent only rotates while it's moving).
            if (foodDishTransform != null)
            {
                Vector3 toBowl = Vector3.ProjectOnPlane(foodDishTransform.position - transform.position, Vector3.up);
                if (toBowl.sqrMagnitude > 0.0001f)
                {
                    var faceBowl = Quaternion.LookRotation(toBowl);
                    for (float turned = 0f; turned < 0.35f && Quaternion.Angle(transform.rotation, faceBowl) > 2f; turned += Time.deltaTime)
                    {
                        transform.rotation = Quaternion.RotateTowards(transform.rotation, faceBowl, 540f * Time.deltaTime);
                        yield return null;
                    }
                }
            }

            // The animal can beat the bag to it -- wait for the bowl to actually have food in it (bounded, so a
            // bag that never finishes can't wedge Feed forever).
            if (bowl != null)
            {
                float waited = 0f;
                while (!bowl.IsFull && waited < maxWaitForBowlSeconds)
                {
                    waited += Time.deltaTime;
                    yield return null;
                }
            }

            // Placeholder burst only for habitats with no bag/bowl setup -- the bag's pour is the feed VFX otherwise.
            if (bowl == null)
            {
                var burstPosition = foodDishTransform != null ? foodDishTransform.position : transform.position;
                DebugInteractionVfx.SpawnBurst(burstPosition + Vector3.up * 0.3f, DebugInteractionVfx.FeedColor);
            }

            controllerPetZoo.mecanim.SetBool(ParamEating, true);
            yield return new WaitForSeconds(economyConfig.FeedAnimationSeconds);
            controllerPetZoo.mecanim.SetBool(ParamEating, false);
            // Lift the head out of Eat before walking away, or the animal glides off in the eating pose.
            yield return StandUpInPlace(sleepWakeSeconds);

            // Eat finished: the bowl is empty again, ready for the next feed.
            if (bowl != null) bowl.SetFull(false);
            JuiceVfx.Play(JuiceKind.Heart, transform.position + Vector3.up * 0.8f);

            ZooManager.Instance.ReportInteractionHearts(economyConfig.FeedHearts);

            state = State.IdleWander;
            ResumeAfterFree();
        }

        private void PickNewWanderDestination()
        {
            const int maxAttempts = 5;
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                var offset2D = UnityEngine.Random.insideUnitCircle * wanderRadius;
                var candidate = habitatCenter + new Vector3(offset2D.x, 0f, offset2D.y);

                if (NavMesh.SamplePosition(candidate, out var hit, 1f, NavMesh.AllAreas))
                {
                    controllerPetZoo.SetDestination(hit.position);
                    return;
                }
            }

            Debug.LogWarning($"[Animal] {name} all {maxAttempts} SamplePosition attempts missed the NavMesh around {habitatCenter} (radius {wanderRadius}); isOnNavMesh={agent.isOnNavMesh}. Falling back to habitat center.", this);
            controllerPetZoo.SetDestination(habitatCenter);
        }
    }
}
