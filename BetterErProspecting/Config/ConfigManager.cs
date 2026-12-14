using System;
using System.IO;
using System.Linq;
using BetterErProspecting.Item;
using BetterErProspecting.Patches;
using ConfigKit;
using ConfigLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using IConfig = ConfigKit.IConfig;
using ISetting = ConfigKit.ISetting;

namespace BetterErProspecting.Config;

public static class ConfigManager {
    public static event Action ReloadTools;
    private static ICoreAPI Api => BetterErProspect.Api;
    private static ModConfig Config => ModConfig.Instance;

    public static void handle() {
        if (Api.ModLoader.IsModEnabled("configkit")) {
            SubscribeToConfigKit();
        } else if (Api.ModLoader.IsModEnabled("integratedmodmanager")) {
            // stands down for configlib-patches.json
            // this will never work so long as configlib/configkit exists. if either is moved to a standalone code-only version, it will work alongside
            Api.Event.RegisterEventBusListener(HandleIMM, filterByEventName: "imm." + BetterErProspect.ModId);
        }
    }

    private static void HandleIMM(string eventName, ref EnumHandling handling, IAttribute data) {
        LoadFileConfig();
        PatchManager.handle();
        ReloadTools();
    }

    private static void SubscribeToConfigKit() {
        ConfigKitModSystem system = Api.ModLoader.GetModSystem<ConfigKitModSystem>()!;
        system.RegisterManagedConfig(BetterErProspect.ModId, Config, ModConfig.ConfigName, onSettingChanged: SettingChanged);

        void SettingChanged(string settingYamlCode) {
            if (ModConfig.SettingsForceLoad.Contains(settingYamlCode) || settingYamlCode == nameof(ModConfig.CustomTrackedOres)) {
                ReloadTools();
            }

            if (ModConfig.SettingsPatch.Contains(settingYamlCode)) {
                PatchManager.handle();
            }
        }
    }

    private const int CurrentVersion = 1;

    public static void LoadFileConfig() {
        try {
            string path = Path.Join(GamePaths.ModConfig, ModConfig.ConfigName);
            ModConfig.Instance = HandleMigrations(JObject.Parse(File.ReadAllText(path)));
        } catch (Exception) {
            ModConfig.Instance = new ModConfig();
            BetterErProspect.Logger.Notification("Failed to load config from file. Creating a default config");
        }

        ModConfig.Instance.Version = CurrentVersion;
    }

    private static ModConfig HandleMigrations(JObject json) {
        int version = json["Version"]?.Value<int>() ?? 0;


        switch (version) {
            case 0:
                var prevBl = json["DensityBlackListedOres"].Value<string>().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct();
                json.Add("DensityBlackListOres", new JArray(prevBl));

                prevBl = json["StoneSearchBlackList"].Value<string>().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct();
                json.Remove("StoneSearchBlackList");
                json["StoneSearchBlackList"] = new JArray(prevBl);

                break;
        }

        return json.ToObject<ModConfig>(new JsonSerializer { ObjectCreationHandling = ObjectCreationHandling.Replace })!;
    }
}
