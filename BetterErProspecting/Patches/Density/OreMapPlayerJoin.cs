using System.Collections.Generic;
using System.Reflection.Emit;
using BetterErProspecting.Prospecting;
using HarmonyLib;
using Vintagestory.GameContent;

namespace BetterErProspecting.Patches.Density;
//Server

[HarmonyPatch(typeof(ModSystemOreMap), "Event_PlayerJoin")]
// Send to client codes with custom ores included
public static class ModSystemOreMap_EventPlayerJoin_Patch {
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
        var matcher = new CodeMatcher(instructions);

        matcher.MatchStartForward(new CodeMatch(OpCodes.Ldfld, AccessTools.Field(typeof(ProPickWorkSpace), "pageCodes")));

        if (matcher.IsInvalid) {
            BetterErProspect.Logger.Error("Failed to find ProPickWorkSpace.pageCodes for ModSystemOreMap patch");
            return instructions;
        }

        // Mutate in place so any labels/exception blocks on the instruction survive
        matcher.Instruction.opcode = OpCodes.Pop;
        matcher.Instruction.operand = null;

        matcher.Advance().Insert(new CodeInstruction(OpCodes.Call, AccessTools.PropertyGetter(typeof(ProspectingSystem), nameof(ProspectingSystem.CodeToHandbook))));

        return matcher.InstructionEnumeration();
    }
}
