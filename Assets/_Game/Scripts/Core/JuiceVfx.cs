using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace RainbowZoo.Core
{
    /// <summary>The shapes on the juice sprite sheet, one row each (same order as JuiceVfxBuilder.Kinds).</summary>
    public enum JuiceKind
    {
        Heart,
        Star,
        PuffCloud,
        Exclamation,
        Leaf,
        Coin,
        Snowflake,
        Glimmer,
        Note,
        Droplet,
        Flower,
        Bubble,
        PawPrint,
        Lightning,
        Feather,
        Rainbow,
    }

    /// <summary>Maps each JuiceKind to its particle prefab. Built by JuiceVfxBuilder; reached through HabitatCareKit.</summary>
    [CreateAssetMenu(menuName = "Rainbow Zoo/Juice VFX Library", fileName = "JuiceVfxLibrary")]
    public sealed class JuiceVfxLibrary : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public JuiceKind kind;
            public GameObject prefab;
        }

        [SerializeField] private List<Entry> entries = new List<Entry>();

        public GameObject PrefabFor(JuiceKind kind)
        {
            foreach (var entry in entries)
            {
                if (entry.kind == kind) return entry.prefab;
            }
            return null;
        }

        /// <summary>Editor/builder hook.</summary>
        public void SetEntries(List<Entry> newEntries) => entries = newEntries;
    }

    /// <summary>
    /// One-call "juice" particles (hearts, stars, glimmers...) built from the twisting-shape sprite sheet.
    /// Bursts are pooled per kind, like DebugInteractionVfx, so repeated taps never pay Instantiate/Destroy.
    /// The library arrives with the first placed habitat (HabitatRuntime hands over its HabitatCareKit's);
    /// until then, or if a kind has no prefab, Play just returns false and the caller can fall back.
    /// </summary>
    public static class JuiceVfx
    {
        private static JuiceVfxLibrary library;
        private static readonly Dictionary<JuiceKind, Queue<ParticleSystem>> pools = new Dictionary<JuiceKind, Queue<ParticleSystem>>();
        private static Host host;

        public static void SetLibrary(JuiceVfxLibrary newLibrary)
        {
            if (newLibrary != null) library = newLibrary;
        }

        /// <summary>Plays one burst of this kind at position (scale shrinks or grows the whole burst). Returns false if nothing could be played.</summary>
        public static bool Play(JuiceKind kind, Vector3 position, float scale = 1f)
        {
            var ps = Rent(kind);
            if (ps == null) return false;

            ps.transform.position = position;
            ps.transform.localScale = Vector3.one * scale; // pooled, so always reset
            ps.Clear(true);
            ps.Play(true);

            var main = ps.main;
            float lifetime = main.duration + main.startLifetime.constantMax + 0.1f;
            EnsureHost().StartCoroutine(ReturnAfter(kind, ps, lifetime));
            return true;
        }

        private static ParticleSystem Rent(JuiceKind kind)
        {
            if (!pools.TryGetValue(kind, out var pool))
            {
                pool = new Queue<ParticleSystem>();
                pools[kind] = pool;
            }

            while (pool.Count > 0)
            {
                var candidate = pool.Dequeue();
                if (candidate == null) continue; // destroyed externally (scene unload)
                candidate.gameObject.SetActive(true);
                return candidate;
            }

            var prefab = library != null ? library.PrefabFor(kind) : null;
            if (prefab == null) return null;

            var instance = UnityEngine.Object.Instantiate(prefab, EnsureHost().transform);
            return instance.GetComponent<ParticleSystem>();
        }

        private static IEnumerator ReturnAfter(JuiceKind kind, ParticleSystem ps, float seconds)
        {
            yield return new WaitForSeconds(seconds);
            if (ps == null) yield break;
            ps.gameObject.SetActive(false);
            pools[kind].Enqueue(ps);
        }

        private static Host EnsureHost()
        {
            if (host == null)
            {
                var go = new GameObject("JuiceVfxPool");
                host = go.AddComponent<Host>();
            }
            return host;
        }

        private sealed class Host : MonoBehaviour { }
    }
}
