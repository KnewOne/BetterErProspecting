using System;
using System.IO;
using System.Linq;
using BetterErProspecting.Patches;
using BetterErProspecting.Prospecting;
using BetterErProspecting.Tracking;
using ConfigKit;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace BetterErProspecting.Config;

public class ConfigManager : ModSystem {
    public static event Action ReloadTools;
    private static ICoreAPI Api => BetterErProspect.Api;
    private static ModConfig Config => ModConfig.Instance;

    private IServerNetworkChannel serverChannel;
    private IClientNetworkChannel clientChannel;

    private static string ChannelName => BetterErProspect.ModId + "-configChannel";

    private static bool configSyncedByManager = true;

    public static void handle() {
        if (Api.ModLoader.IsModEnabled("configkit")) {
            SubscribeToConfigKit();
        } else if (Api.ModLoader.IsModEnabled("integratedmodmanager")) {
            Api.Event.RegisterEventBusListener(HandleIMM, filterByEventName: "imm." + BetterErProspect.ModId);
        } else {
            configSyncedByManager = false;
        }
    }

    public override void StartServerSide(ICoreServerAPI api) {
        base.StartServerSide(api);

        serverChannel = api.Network.RegisterChannel(ChannelName).RegisterMessageType<ModConfig>();

        api.Event.PlayerJoin += player => {
            if (!configSyncedByManager) serverChannel.SendPacket(Config, player);
        };
    }

    public override void StartClientSide(ICoreClientAPI api) {
        base.StartClientSide(api);
        clientChannel = api.Network.RegisterChannel(ChannelName).RegisterMessageType<ModConfig>().SetMessageHandler((ModConfig mConfig) => {
                ModConfig.Instance = mConfig;
                api.StoreModConfig(Config, ModConfig.ConfigName);
                doBusywork();
            }
        );
    }

    private static void HandleIMM(string eventName, ref EnumHandling handling, IAttribute data) {
        LoadFileConfig();
        doBusywork();
    }

    private static void SubscribeToConfigKit() {
        ConfigKitModSystem system = Api.ModLoader.GetModSystem<ConfigKitModSystem>()!;
        system.RegisterManagedConfig(BetterErProspect.ModId, Config, ModConfig.ConfigName, onConfigSaved: doBusywork);
    }

    private static void doBusywork() {
        // Configkit has option to track updates per config entry, but it gets updated on keystroke, so it's easier to do stuff per config save
        // IMM sends only notification of config update, so we'd need to reload fully either way
        PatchManager.handle();
        ProspectingSystem.RecalculateCodes();
        ReloadTools();
    }

    private const int CurrentVersion = 1;

    public static void LoadFileConfig() {
        try {
            string path = Path.Join(GamePaths.ModConfig, ModConfig.ConfigName);
            ModConfig.Instance = HandleMigrations(JObject.Parse(File.ReadAllText(path)));
        } catch (Exception) {
            ModConfig.Instance = new ModConfig { Version = CurrentVersion };
            BetterErProspect.Logger.Notification("Failed to load config from file. Creating a default config");
        }

    }

    private static ModConfig HandleMigrations(JObject json) {
        int version = json["Version"]?.Value<int>() ?? 0;


        switch (version) {
            case 0:
                var prevBl = json["DensityBlackListedOres"].Value<string>().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct();
                json.Add("DensityBlacklist", new JArray(prevBl));

                prevBl = json["StoneSearchBlackList"].Value<string>().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct();
                json.Remove("StoneSearchBlackList");
                json["StoneSearchBlackList"] = new JArray(prevBl);
                json["Version"] = 1;
                break;
        }

        return json.ToObject<ModConfig>(new JsonSerializer { ObjectCreationHandling = ObjectCreationHandling.Replace })!;
    }
}
