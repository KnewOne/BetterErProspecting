using System;
using System.IO;
using System.Linq;
using BetterErProspecting.Config;
using BetterErProspecting.Item;
using BetterErProspecting.Patches;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace BetterErProspecting;

public class BetterErProspect : ModSystem {
	public static ILogger Logger { get; private set; }
	public static ICoreAPI Api { get; private set; }
	public static ModConfig Config => ModConfig.Instance;
    public static Harmony harmony { get; private set; }
    public static string ModId { get; private set; }

    public override void Start(ICoreAPI api) {
		base.Start(api);
        ModId = Mod.Info!.ModID;

        harmony = new Harmony(ModId);
		Api = api;
		Logger = Mod.Logger;

        ConfigManager.LoadFileConfig();
        api.StoreModConfig(Config, ModConfig.ConfigName);

        ConfigManager.handle();
        PatchManager.handle();
        api.RegisterItemClass("ItemProspectingPick", typeof(ItemBetterErProspectingPick));
        Logger.Debug("ItemProspectingPick item re-registered to mod's implementation");
	}


    public override void Dispose() {
        harmony?.UnpatchAll(ModId);
		ModConfig.Instance = null;
		harmony = null;
		Logger = null;
		Api = null;
		base.Dispose();
	}
}

