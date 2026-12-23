using BetterErProspecting.Tracking;
using HarmonyLib;
using Vintagestory.GameContent;

namespace BetterErProspecting.Patches.Density;
//Client and Server

[HarmonyPatch(typeof(PropickReading), nameof(PropickReading.ToHumanReadable))]
[HarmonyPatchCategory(nameof(PatchManager.PatchCategory.NewDensity))]
// old readings might need to change factor when new update ppt tracker values; better than sending the whole reading
public class ToHumanReadableAdjustFactor {
	static void Prefix(PropickReading __instance) {
        PptTracker.AdjustFactor(__instance.OreReadings);
	}
}
