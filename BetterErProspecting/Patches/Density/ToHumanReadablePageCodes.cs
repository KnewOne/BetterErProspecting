using System.Collections.Generic;
using BetterErProspecting.Prospecting;
using HarmonyLib;
using Vintagestory.GameContent;

namespace BetterErProspecting.Patches.Density;

[HarmonyPatch(typeof(PropickReading), nameof(PropickReading.ToHumanReadable))]
[HarmonyPriority(Priority.First)]
// Include custom ore - for other mods
public class ToHumanReadablePageCodes {
    static void Prefix(ref Dictionary<string, string> pageCodes) {
        pageCodes = ProspectingSystem.CodeToHandbook;
    }
}
