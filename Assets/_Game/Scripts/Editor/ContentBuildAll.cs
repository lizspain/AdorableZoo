using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// One menu item that runs every content builder in dependency order, so pulling new models/scripts doesn't mean remembering
    /// which of the separate "Build ..." items to run. Each builder is idempotent, so running this twice is harmless.
    /// </summary>
    public static class ContentBuildAll
    {
        // Order matters: the Dragon's AnimalDefinition must exist before Habitat Props wires species into habitats.
        private static readonly string[] Steps =
        {
            "Rainbow Zoo/Content/Build Dragon Mythical",
            "Rainbow Zoo/Content/Build Elephant Eat Animation",
            "Rainbow Zoo/Content/Build Habitat Props",
            "Rainbow Zoo/Content/Build Habitat Divider",
        };

        [MenuItem("Rainbow Zoo/Content/Build All")]
        private static void BuildAll()
        {
            foreach (var step in Steps)
            {
                if (!EditorApplication.ExecuteMenuItem(step)) Debug.LogWarning($"[ContentBuildAll] Couldn't run '{step}' (is the menu item missing, or did the project fail to compile?).");
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[ContentBuildAll] Done. Commit the regenerated assets and .meta files.");
        }
    }
}
