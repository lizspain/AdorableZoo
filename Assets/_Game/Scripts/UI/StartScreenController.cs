using RainbowZoo.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace RainbowZoo.UI
{
    /// <summary>
    /// The start screen shown each time the game opens: the title on a birch sign above one big
    /// round green "play" peg. Made for pre-readers, so nothing on it needs reading -- the peg
    /// gently breathes to invite a tap, and a tap anywhere on the screen starts the game, not just
    /// on the peg. The live zoo stays visible behind a light whitewash, so the child already sees
    /// their animals; zoo input (InputRouter) is switched off until the screen has faded away.
    ///
    /// It builds itself at runtime (see <see cref="CreateOnZooSceneLoad"/>) in any scene with a
    /// ZooManager, so the main scene needs no new GameObject. It borrows the scene's existing UI
    /// Toolkit PanelSettings and draws above the other UI documents.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class StartScreenController : MonoBehaviour
    {
        private const string LayoutResourcePath = "UI/StartScreen";
        private const int SortingOrderAboveGameUi = 100;

        private const float BreathePeriodSeconds = 1.6f;
        private const float BreatheScale = 0.05f;
        private const float FadeOutSeconds = 0.45f;
        private const float PressedPopScale = 1.12f;

        private UIDocument document;
        private VisualElement root, playWell;
        private Button playButton;
        private InputRouter[] pausedRouters = new InputRouter[0];
        private bool starting;
        private float fadeElapsed;

        /// <summary>True while the start screen is up (other systems can wait on this).</summary>
        public static bool IsShowing { get; private set; }

        // AfterSceneLoad runs after the scene's Awake/OnEnable but before any Start/Update, so the
        // zoo can't take a tap before the start screen is up.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateOnZooSceneLoad()
        {
            if (Object.FindFirstObjectByType<ZooManager>() == null) return;

            var layout = Resources.Load<VisualTreeAsset>(LayoutResourcePath);
            if (layout == null)
            {
                Debug.LogError($"[StartScreen] Missing Resources/{LayoutResourcePath}.uxml -- start screen skipped.");
                return;
            }

            var existingDocument = Object.FindFirstObjectByType<UIDocument>();
            if (existingDocument == null || existingDocument.panelSettings == null)
            {
                Debug.LogError("[StartScreen] No UIDocument with PanelSettings in the scene to borrow -- start screen skipped.");
                return;
            }

            var host = new GameObject("StartScreen");
            host.SetActive(false); // configure the document fully before it builds its tree
            var doc = host.AddComponent<UIDocument>();
            doc.panelSettings = existingDocument.panelSettings;
            doc.visualTreeAsset = layout;
            doc.sortingOrder = SortingOrderAboveGameUi;
            host.AddComponent<StartScreenController>();
            host.SetActive(true);
        }

        private void Awake()
        {
            document = GetComponent<UIDocument>();
            IsShowing = true;

            pausedRouters = FindObjectsByType<InputRouter>(FindObjectsSortMode.None);
            foreach (var router in pausedRouters) router.enabled = false;
        }

        // Start, not OnEnable: the UIDocument builds its tree in its own OnEnable, and component
        // OnEnable order on one GameObject isn't guaranteed.
        private void Start()
        {
            var docRoot = document.rootVisualElement;
            root = docRoot.Q<VisualElement>("start-root");
            playWell = docRoot.Q<VisualElement>("start-play-well");
            playButton = docRoot.Q<Button>("start-play");
            var title = docRoot.Q<Label>("start-title");

            if (root == null || playButton == null)
            {
                Debug.LogError("[StartScreen] StartScreen.uxml is missing 'start-root' or 'start-play' -- skipping straight into the zoo.", this);
                Finish();
                return;
            }

            if (title != null) title.text = GameBranding.Title;
            if (playButton.Q<PlayIcon>() == null) playButton.Add(new PlayIcon());

            // The peg is the visual target, but a tap anywhere starts -- a small child's aim
            // shouldn't decide whether the game opens.
            playButton.clicked += BeginStart;
            root.RegisterCallback<PointerUpEvent>(_ => BeginStart());
        }

        private void Update()
        {
            if (root == null) return;

            if (!starting)
            {
                // Slow "breathing" pulse on the peg so it reads as the thing to touch.
                float s = 1f + BreatheScale * 0.5f * (1f - Mathf.Cos(Time.unscaledTime * 2f * Mathf.PI / BreathePeriodSeconds));
                SetScale(playWell, s);
                return;
            }

            fadeElapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(fadeElapsed / FadeOutSeconds);
            root.style.opacity = 1f - t * t;
            SetScale(playWell, Mathf.Lerp(PressedPopScale, PressedPopScale * 1.15f, t));

            if (t >= 1f) Finish();
        }

        private void BeginStart()
        {
            if (starting) return;
            starting = true;
            fadeElapsed = 0f;
            // Stop catching taps the moment play is pressed; the fade is just a goodbye.
            root.pickingMode = PickingMode.Ignore;
            foreach (var child in root.Children()) child.pickingMode = PickingMode.Ignore;
            playButton.pickingMode = PickingMode.Ignore;
            SetScale(playWell, PressedPopScale);
        }

        private void Finish()
        {
            IsShowing = false;
            foreach (var router in pausedRouters)
            {
                if (router != null) router.enabled = true;
            }
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            // Never leave the zoo's input switched off, whatever tore the screen down.
            if (!IsShowing) return;
            IsShowing = false;
            foreach (var router in pausedRouters)
            {
                if (router != null) router.enabled = true;
            }
        }

        private static void SetScale(VisualElement element, float s)
        {
            if (element != null) element.style.scale = new Scale(new Vector2(s, s));
        }

        /// <summary>
        /// A rounded "play" triangle carved into the peg, in the peg's light painted-mark colour
        /// with a faint dark cut along its lower edge -- same Painter2D approach as the settings
        /// gear, no texture asset needed.
        /// </summary>
        private sealed class PlayIcon : VisualElement
        {
            private const float SizeOfBox = 0.42f;      // triangle height as a share of the peg
            private const float OpticalNudge = 0.06f;   // shift right so it looks centred in the circle
            private const float CornerRadius = 0.14f;   // as a share of the triangle height

            private static readonly Color MarkColor = new Color(0xE4 / 255f, 0xF4 / 255f, 0xDF / 255f, 1f);
            private static readonly Color CutColor = new Color(0x23 / 255f, 0x3D / 255f, 0x26 / 255f, 0.55f);

            public PlayIcon()
            {
                name = "start-play-icon";
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute;
                style.left = 0f;
                style.top = 0f;
                style.right = 0f;
                style.bottom = 0f;
                generateVisualContent += OnGenerateVisualContent;
            }

            private void OnGenerateVisualContent(MeshGenerationContext mgc)
            {
                var rect = contentRect;
                if (rect.width <= 0f || rect.height <= 0f) return;

                float h = Mathf.Min(rect.width, rect.height) * SizeOfBox;
                var center = rect.center + new Vector2(h * OpticalNudge * 2f, 0f);
                var painter = mgc.painter2D;

                DrawTriangle(painter, center + new Vector2(0f, 3f), h, CutColor);
                DrawTriangle(painter, center, h, MarkColor);
            }

            private static void DrawTriangle(Painter2D painter, Vector2 center, float height, Color color)
            {
                // Right-pointing equilateral-ish triangle centred on its centroid.
                float w = height * 0.92f;
                var a = center + new Vector2(-w / 3f, -height / 2f);
                var b = center + new Vector2(w * 2f / 3f, 0f);
                var c = center + new Vector2(-w / 3f, height / 2f);
                float r = height * CornerRadius;

                painter.fillColor = color;
                painter.BeginPath();
                painter.MoveTo(Vector2.Lerp(c, a, 0.5f));
                painter.ArcTo(a, b, r);
                painter.ArcTo(b, c, r);
                painter.ArcTo(c, a, r);
                painter.ClosePath();
                painter.Fill();
            }
        }
    }
}
