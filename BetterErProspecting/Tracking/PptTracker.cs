using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using BetterErProspecting.Extensions;
using BetterErProspecting.Prospecting;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.CommandAbbr;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace BetterErProspecting.Tracking;

[ProtoContract]
public class PptData {
	[ProtoMember(1)]
	public double MinPpt = 1000.0;

    [ProtoMember(2)] public double MaxPpt;

    [ProtoIgnore] private readonly Lock _lock = new();

	public void Update(double ppt) {
		lock (_lock) {
			if (ppt < MinPpt) MinPpt = ppt;
			if (ppt > MaxPpt) MaxPpt = ppt;
		}
	}
}

[ProtoContract]
public class PptDataPacket(Dictionary<string, PptData> data) {
    [ProtoMember(1)] public Dictionary<string, PptData> codeToData { get; set; } = data;

    public PptDataPacket() : this(new Dictionary<string, PptData>()) {
    }
}

[ProtoContract]
public sealed class CreateBoreholeWpPacket {
    [ProtoMember(1)] public int hash { get; set; }
}

public class PptTracker : ModSystem {
	public static readonly ConcurrentDictionary<string, PptData> oreData = new();
	private const string SaveKey = "betterErProspectingPptData";
    private static string ChannelName => BetterErProspect.ModId + "-pptTracker";

    public const string ShouldReprospectNotifyKey = "betterErProspectingShouldReprospectNotify";
    public static int ShouldReprospectNotify;


	private IServerNetworkChannel serverChannel;
	private IClientNetworkChannel clientChannel;
	private ICoreServerAPI sapi;
	private ICoreClientAPI capi;

    public record BoreholeData(string text, Vec3d position);

    public static readonly ConcurrentDictionary<int, BoreholeData> hashToWaypointString = new();

    private static int lastClearedIndex;
    private static int hashCounter;
    private const int MaxSlots = 100000;

    private void ClearOldWaypoints(float dt) {
        int currentMax = hashCounter;
        if (currentMax >= lastClearedIndex) {
            for (int i = lastClearedIndex; i < currentMax; i++)
                hashToWaypointString.TryRemove(i, out _);
        } else {
            // wrapped since last clear
            for (int i = lastClearedIndex; i < MaxSlots; i++)
                hashToWaypointString.TryRemove(i, out _);
            for (int i = 0; i < currentMax; i++)
                hashToWaypointString.TryRemove(i, out _);
        }

        lastClearedIndex = currentMax;
    }


    public override void StartServerSide(ICoreServerAPI api) {
		base.StartServerSide(api);
        sapi = api;

		sapi.ChatCommands.GetOrCreate("btrpr")
			.RequiresPrivilege(Privilege.controlserver)
			.BeginSub("oreData")
				.RequiresPlayer()
				.WithDesc("Dumps all ores data from memory and file storage and rewrites from all existing ore readings. Best to reprospect first. May cause lags.")
				.WithExamples("/btrpr oreData")
				.HandleWith(DumpAndReload)
			.EndSub();

		serverChannel = api.Network.RegisterChannel(ChannelName)
            .RegisterMessageType<CreateBoreholeWpPacket>()
            .RegisterMessageType<PptDataPacket>()
            .SetMessageHandler<CreateBoreholeWpPacket>(OnServerRecieveBoreholeWpPacket);


        api.Event.RegisterGameTickListener(ClearOldWaypoints, (int)TimeSpan.FromHours(1).TotalMilliseconds);
		api.Event.PlayerJoin += OnPlayerJoin;
		api.Event.SaveGameLoaded += OnSaveGameLoaded;
		api.Event.GameWorldSave += OnSaveGameGettingSaved;
	}

	public override void StartClientSide(ICoreClientAPI api) {
		base.StartClientSide(api);
		capi = api;
        capi.RegisterLinkProtocol("btrprwayp", onCreateWaypointClicked);

		clientChannel = api.Network.RegisterChannel(ChannelName)
            .RegisterMessageType<CreateBoreholeWpPacket>()
			.RegisterMessageType<PptDataPacket>()
            .SetMessageHandler<PptDataPacket>(OnClientReceivePacket);
	}

    public static string trackPlayerBoreholeWp(IServerPlayer serverPlayer, string linkedNames) {
        if (hashCounter >= MaxSlots) hashCounter = 0;
        hashToWaypointString[hashCounter] = new BoreholeData(linkedNames, serverPlayer.Entity.Pos.XYZ);
        var rtn = $"<a href=\"btrprwayp://{hashCounter}\">{serverPlayer.L("borehole-waypoint-create")}</a>";
        hashCounter++;
        return rtn;
    }


    private void OnServerRecieveBoreholeWpPacket(IServerPlayer sP, CreateBoreholeWpPacket packet) {
        if (hashToWaypointString.TryGetValue(packet.hash, out BoreholeData bd)) {
            var rand = sapi.World.Rand;

            int color = ColorUtil.HsvToRgba(
                rand.Next(256), // Hue
                rand.Next(180, 256), // Saturation
                rand.Next(200, 256), // Value (brightness)
                255 // Alpha
            );

            Waypoint waypoint = new Waypoint() {
                Color = color,
                OwningPlayerUid = sP.PlayerUID,
                Position = bd.position,
                Title = $"Borehole results:\n{bd.text}",
                Icon = "propick"
            };

            var wpl = sapi.ModLoader.GetModSystem<WorldMapManager>().MapLayers.FirstOrDefault(ml => ml is WaypointMapLayer) as WaypointMapLayer;
            wpl?.AddWaypoint(waypoint, sP);
            sP.Info("borehole-waypoint-created");
        } else {
            sP.Info("borehole-waypoint-no-data");
        }
    }

    private void onCreateWaypointClicked(LinkTextComponent comp) {
        string target = comp.Href.Substring("btrprwayp://".Length);
        clientChannel.SendPacket(new CreateBoreholeWpPacket { hash = int.Parse(target) });
    }


	private void OnSaveGameLoaded() {
        byte[]? pptData = sapi.WorldManager.SaveGame.GetData(SaveKey);
        byte[]? notifyReprospectData = sapi.WorldManager.SaveGame.GetData(ShouldReprospectNotifyKey);

        if (notifyReprospectData != null) {
            ShouldReprospectNotify = SerializerUtil.Deserialize<int>(notifyReprospectData);
        } else if (pptData != null) {
            Mod.Logger.Notification("Found no ppt data for save file. Notifying the player to run reprospect");
            sapi.WorldManager.SaveGame.StoreData(ShouldReprospectNotifyKey, SerializerUtil.SerializedOne);
            ShouldReprospectNotify = 1;
        }

        if (pptData != null) {
            var loaded = SerializerUtil.Deserialize<Dictionary<string, PptData>>(pptData);
			if (loaded == null) return;
			foreach (var kvp in loaded) {
				oreData[kvp.Key] = kvp.Value;
			}

            Mod.Logger.Debug($"Loaded ppt data for {loaded.Count} ore codes from save");
            // Remove sometime later ( 1.23 ?). Fixing a 1.22 initial mod release loss of data on manual save
            sapi.Event.ServerRunPhase(EnumServerRunPhase.RunGame, FillOreDataFromReadings);
        }
	}

	private void OnSaveGameGettingSaved() {
        sapi.WorldManager.SaveGame.StoreData(ShouldReprospectNotifyKey, SerializerUtil.Serialize(ShouldReprospectNotify));

        if (oreData.IsEmpty) return;

		using var ms = new FastMemoryStream();
		var dataToSave = new Dictionary<string, PptData>(oreData);
		sapi.WorldManager.SaveGame.StoreData(SaveKey, SerializerUtil.Serialize(dataToSave, ms));

        Mod.Logger.Debug($"Saved ppt data for {dataToSave.Count} ore codes");
	}

    private void OnPlayerJoin(IServerPlayer serverPlayer) {
		if (oreData.IsEmpty)
			return;

		var packet = new PptDataPacket(new Dictionary<string, PptData>(oreData));
        serverChannel?.SendPacket(packet, serverPlayer);
	}

    private void OnClientReceivePacket(PptDataPacket packet) {
        if (packet?.codeToData == null)
            return;

        foreach (var kvp in packet.codeToData) {
            oreData[kvp.Key] = kvp.Value;
        }

        Mod.Logger.Debug($"Client received ppt data for ({string.Join(", ", packet.codeToData.Keys)}) ore codes");
    }

    public void UpdatePpt(List<(string oreCode, double ppt)> updatePairs) {
        var updatePacket = new PptDataPacket(new Dictionary<string, PptData>());

        foreach (var pair in updatePairs) {
            if (string.IsNullOrEmpty(pair.oreCode))
                return;

            var data = oreData.GetOrAdd(pair.oreCode, _ => new PptData());
            data.Update(pair.ppt);

            updatePacket.codeToData[pair.oreCode] = data;
        }

        serverChannel.BroadcastPacket(updatePacket);
	}

	public void AdjustFactor(PropickReading readings) {
		foreach (var reading in readings.OreReadings) {
			reading.Value.DepositCode = reading.Key;
			AdjustFactor(reading.Value);
		}
	}

	public void AdjustFactor(Dictionary<string, OreReading> OreReadings) {
		foreach (var reading in OreReadings) {
			reading.Value.DepositCode = reading.Key;
			AdjustFactor(reading.Value);
		}
	}

	public void AdjustFactor(List<PropickReading> readings) {
		foreach (var reading in readings) {
			AdjustFactor(reading);
		}
	}


	public void AdjustFactor(OreReading reading) {
		reading.TotalFactor = GetAdjustedFactor(reading);
	}

	public double GetAdjustedFactor(OreReading reading) {
		if (reading?.DepositCode == null || reading.DepositCode.StartsWith("rock-")) {
			return reading?.TotalFactor ?? 0.0;
		}

		if (!oreData.TryGetValue(reading.DepositCode, out var data)) {
			return reading.TotalFactor;
		}

		if (Math.Abs(data.MaxPpt - data.MinPpt) < 0.0001) {
			// First reading or no variance
			return 1.0;
		}

		double normalizedValue = (reading.PartsPerThousand - data.MinPpt) / (data.MaxPpt - data.MinPpt);
		double adjustedFactor = 0.04 + (normalizedValue * 0.96);
		return Math.Clamp(adjustedFactor, 0.04, 1.0);
	}

	private TextCommandResult DumpAndReload(TextCommandCallingArgs args) {
		Mod.Logger.Notification($"[BetterErProspecting] Starting dump and reload of all ore readings data. Initiated by {args.Caller.Player.PlayerName}...");

		using (var ms = new FastMemoryStream()) {
			var emptyDict = new Dictionary<string, PptData>();
			sapi.WorldManager.SaveGame.StoreData(SaveKey, SerializerUtil.Serialize(emptyDict, ms));
		}

		FillOreDataFromReadings();

        Mod.Logger.Notification($"Dump and reload complete. Tracked {oreData.Count} ore codes.");
		return TextCommandResult.Success($"Successfully reloaded ore readings data. Now tracking {oreData.Count} ore codes.");
	}

	private void FillOreDataFromReadings() {
        Mod.Logger.Notification($"Backfilling {ProspectingSystem.CodeToHandbook.Count} ore codes: {string.Join(", ", ProspectingSystem.CodeToHandbook.Keys)}");

		var allReadings = getAllPlayerReadings(sapi);

		// Update from each reading server-side
		foreach (var reading in allReadings) {
			foreach (var oreReading in reading.OreReadings) {
				var data = oreData.GetOrAdd(oreReading.Key, _ => new PptData());
				data.Update(oreReading.Value.PartsPerThousand);
			}
		}

        var updatePacket = new PptDataPacket(new Dictionary<string, PptData>());
		foreach (var data in oreData) {
            updatePacket.codeToData[data.Key] = data.Value;
		}

        serverChannel?.BroadcastPacket(updatePacket);
        Mod.Logger.Debug($"Backfilled from {allReadings.Count} readings");
	}

	// Fills per-player data in oml as well as returns list of all readings
	public static List<PropickReading> getAllPlayerReadings(ICoreServerAPI sapi) {
		var result = new List<PropickReading>();
		var oml = sapi.ModLoader?.GetModSystem<WorldMapManager>()?.MapLayers?.FirstOrDefault(ml => ml is OreMapLayer) as OreMapLayer;
		if (oml == null) {
            BetterErProspect.Logger.Warning("OreMapLayer not available for backfill");
			return result;
		}

		foreach (var playerUid in sapi.PlayerData.PlayerDataByUid.Keys) {
			result.AddRange(getOrLoadReadings(playerUid, oml, sapi));
		}

		return result;
	}

	public static List<PropickReading> getOrLoadReadings(string playeruid, OreMapLayer oml, ICoreServerAPI sapi) {
		if (oml.PropickReadingsByPlayer.TryGetValue(playeruid, out var orLoadReadings))
			return orLoadReadings;
		byte[] data = sapi.WorldManager.SaveGame.GetData("oreMapMarkers-" + playeruid);
		return data != null ? (oml.PropickReadingsByPlayer[playeruid] = SerializerUtil.Deserialize<List<PropickReading>>(data)) : (oml.PropickReadingsByPlayer[playeruid] = []);
	}

    public override void Dispose() {
        // World save happens after dispose was called. But if we don't dispose and clear this here, client would carry data over to another world.
        // If we clear data in client start, it will clear server data in SP.
        // If we clear data in save method, we would need to read it back which is less ideal.
        if (sapi != null) {
            OnSaveGameGettingSaved();
        }

        if (capi?.IsSinglePlayer == false || sapi is not null) {
            oreData.Clear();
        }
        base.Dispose();
    }
}
