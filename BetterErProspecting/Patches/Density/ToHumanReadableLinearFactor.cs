using System.Collections.Generic;
using System.Reflection.Emit;
using BetterErProspecting.Config;
using HarmonyLib;
using Vintagestory.GameContent;

namespace BetterErProspecting.Patches.Density;
// Both

[HarmonyPatch(typeof(PropickReading), nameof(PropickReading.ToHumanReadable))]
public class ToHumanReadableLinearFactor {
	static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
		var matcher = new CodeMatcher(instructions);

        matcher.Start().MatchStartForward(new CodeMatch(OpCodes.Ldc_R8, 7.5));

		if (matcher.IsInvalid) {
            BetterErProspect.Logger.Error("[PropickReadingPatch] Failed to find the 7.5 multiplication pattern");
			return instructions;
		}

		matcher.SetOperandAndAdvance(Constants.LinearFactorValue);

		return matcher.InstructionEnumeration();
	}
}
