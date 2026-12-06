using RainbowZoo.Core;
using UnityEditor;
using UnityEngine;

namespace RainbowZoo.Editor
{
    /// <summary>
    /// TEMPORARY debug toggle: makes every Offer Tableau slot show (and offer) the Dragon, so its model and animations
    /// can be checked on the pedestals and, by picking a slot, in its habitat. The switch is an EditorPrefs flag read by
    /// ZooManager (editor-only code, so it can never ship). Delete this file and the matching block in ZooManager once
    /// the Dragon is signed off.
    /// </summary>
    public static class DebugTableauDragon
    {
        private const string MenuPath = "Rainbow Zoo/Debug/Tableau: Dragon In Every Slot";

        [MenuItem(MenuPath)]
        private static void Toggle()
        {
            bool on = !EditorPrefs.GetBool(ZooManager.DebugDragonTableauPref, false);
            EditorPrefs.SetBool(ZooManager.DebugDragonTableauPref, on);
            Debug.Log($"[Debug] Dragon in every tableau slot: {(on ? "ON" : "OFF")}.");

            // Takes effect immediately if the game is running; otherwise on the next tableau after entering Play.
            if (Application.isPlaying && ZooManager.Instance != null) ZooManager.Instance.DebugRefreshTableau();
        }

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, EditorPrefs.GetBool(ZooManager.DebugDragonTableauPref, false));
            return true;
        }
    }
}
