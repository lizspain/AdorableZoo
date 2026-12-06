using System.Collections.Generic;
using UnityEngine;

namespace RainbowZoo.Core
{
    /// <summary>
    /// Lays a row of stones along every edge two habitats share, covering the seam between them and reading as the low
    /// border a zoo would put up to keep animals in their own habitat. One divider per shared edge, however many times
    /// it is asked for. The prefab (Resources/HabitatDivider, built by HabitatDividerBuilder) is one edge long, centred
    /// on its origin and running along local X.
    /// </summary>
    public sealed class HabitatDividers
    {
        private const string PrefabResource = "HabitatDivider";
        private const float GroundY = 0.02f; // the habitat Floor's top surface

        private static readonly PlotCoordinate[] Neighbours =
        {
            new PlotCoordinate(-1, 0), new PlotCoordinate(1, 0), new PlotCoordinate(0, -1), new PlotCoordinate(0, 1),
        };

        private readonly Transform parent;
        private readonly System.Func<PlotCoordinate, Vector3> plotToWorld;
        private readonly HashSet<(int, int, int, int)> placedEdges = new HashSet<(int, int, int, int)>();
        private readonly HashSet<(int, int)> occupied = new HashSet<(int, int)>();
        private GameObject prefab;
        private bool prefabLookedUp;

        public HabitatDividers(Transform parent, System.Func<PlotCoordinate, Vector3> plotToWorld)
        {
            this.parent = parent;
            this.plotToWorld = plotToWorld;
        }

        /// <summary>Records that a habitat now stands on plot, and puts a divider on each of its edges that borders another habitat.</summary>
        public void OnHabitatPlaced(PlotCoordinate plot)
        {
            occupied.Add((plot.Column, plot.Row));
            foreach (var offset in Neighbours)
            {
                var other = new PlotCoordinate(plot.Column + offset.Column, plot.Row + offset.Row);
                if (!occupied.Contains((other.Column, other.Row))) continue;
                PlaceBetween(plot, other);
            }
        }

        private void PlaceBetween(PlotCoordinate a, PlotCoordinate b)
        {
            var key = a.Column < b.Column || (a.Column == b.Column && a.Row < b.Row)
                ? (a.Column, a.Row, b.Column, b.Row)
                : (b.Column, b.Row, a.Column, a.Row);
            if (!placedEdges.Add(key)) return;

            if (!prefabLookedUp)
            {
                prefab = Resources.Load<GameObject>(PrefabResource);
                prefabLookedUp = true;
                if (prefab == null) Debug.LogWarning($"[HabitatDividers] No '{PrefabResource}' prefab under a Resources folder -- run Rainbow Zoo > Content > Build Habitat Divider. Habitats will have no stone borders.");
            }
            if (prefab == null) return;

            var midpoint = (plotToWorld(a) + plotToWorld(b)) * 0.5f;
            midpoint.y = GroundY;
            // Plots side by side (same row) share an edge that runs along Z; plots one above the other share one along X.
            float yaw = a.Row == b.Row ? 90f : 0f;
            var divider = Object.Instantiate(prefab, midpoint, Quaternion.Euler(0f, yaw, 0f), parent);
            divider.name = $"Divider_{a}_{b}";
        }
    }
}
