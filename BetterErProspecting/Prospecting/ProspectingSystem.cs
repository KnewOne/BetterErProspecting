using System.Diagnostics.CodeAnalysis;
using BetterErProspecting.Config;
using BetterErProspecting.Extensions;
using BetterErProspecting.Tracking;
using ProperVersion;
using Vintagestory.API.Client;
using Vintagestory.API.Common.CommandAbbr;

namespace BetterErProspecting.Prospecting;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Item;
using Item.Data;
using HydrateOrDiedrate;
using HydrateOrDiedrate.Wells.Aquifer;
using HydrateOrDiedrate.Wells.Aquifer.ModData;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

public class ProspectingSystem : ModSystem {
	private static ILogger logger => BetterErProspect.Logger;
    private static ModConfig Config => BetterErProspect.Config;
    private static ILogger log => BetterErProspect.Logger;

    private static ICoreAPI? _api;
    private PptTracker pptTracker = null!;

    //Server
    CancellationTokenSource _cts = new();
    private static ICoreServerAPI? _sapi;

    // Client
    private static ModSystemOreMap? modSystemOreMap;

    public static SkillItem[] ToolModes { get; private set; } = [];
    public static Dictionary<string, string> CodeToHandbook {
        get {
            // SP or Server
            if (_sapi != null) {
                if (field == null || field.Count == 0) RecalculateCodes();
                return field!;
            }

            // Client
            return modSystemOreMap!.prospectingMetaData.PageCodes;

        }
        // Server sets by calculating
        // Client sets by setting from ModSystemOreMap after broadcast from server
        set;
    }

    public override void Start(ICoreAPI api) {
        base.Start(api);
        _api = api;

        List<ModeData> modModes = [
            new("density", "textures/icons/heatmap.svg", (pick, w, p, s, b) => pick.ProbeDensity(w, p, s, b)) {
                IsEnabled = () => Config.EnableDensityMode
            },
            new("node", "textures/icons/rocks.svg", (pick, w, p, s, b) => pick.ProbeNode(w, p, s, b), "bettererprospecting:node") {
                IsEnabled = () => BetterErProspect.Api.World.Config.GetAsInt("propickNodeSearchRadius") > 0
            },
            new("proximity", "textures/icons/worldmap/spiral.svg", (pick, w, p, s, b) => pick.ProbeProximity(w, p, s, b), "bettererprospecting:proximity") {
                IsEnabled = () => Config.AddProximityMode
            },
            new("stone", "textures/icons/probe_stone.svg", (pick, w, p, s, b) => pick.ProbeStone(w, p, s, b), "bettererprospecting:stone", BetterErProspect.ModId) {
                IsEnabled = () => Config.AddStoneMode
            },
            new("borehole", "textures/icons/probe_borehole.svg", (pick, w, p, s, b) => pick.ProbeBorehole(w, p, s, b), "bettererprospecting:borehole", BetterErProspect.ModId) {
                IsEnabled = () => Config.AddBoreHoleMode
            }
        ];

        // Avoid duplicate register on client
        if (api is ICoreServerAPI or ICoreClientAPI { IsSinglePlayer: false }) {
            modModes.ForEach(RegisterMode);
            ConfigManager.ReloadTools += OnReloadTools;
        }
    }

    public override void StartServerSide(ICoreServerAPI api) {
		base.StartServerSide(api);
        _sapi = api;
        pptTracker = api.ModLoader.GetModSystem<PptTracker>()!;

		api.ChatCommands.GetOrCreate("btrpr")
			.RequiresPrivilege(Privilege.controlserver)
            .BeginSub("reprospectcancell")
            .WithExamples("/btrpr reprospectcancell")
            .HandleWith(CancelReprospect)
            .EndSub()
			.BeginSub("reprospect")
            .WithDesc("Regenerates prospecting data for all players ( including offline ). Optionally only for one player. Expensive operation.")
            .WithExamples("/btrpr reprospect", "/btrpr reprospect KnewOne")
            .WithArgs(new OnlinePlayerArgParser("player", api, isMandatoryArg: false))
            .HandleWith(Reprospect)
			.EndSub();
	}

    public override void StartClientSide(ICoreClientAPI api) {
        base.StartClientSide(api);
        modSystemOreMap = api.ModLoader.GetModSystem<ModSystemOreMap>()!;
    }

    public override void AssetsFinalize(ICoreAPI api) {
        base.AssetsFinalize(api);
        if (api is ICoreServerAPI or ICoreClientAPI { IsSinglePlayer: false }) {
            RegenerateToolModes(api);
        }
    }

    public static void RecalculateCodes() {
        if (_sapi == null) return;

        var ppws = ObjectCacheUtil.TryGet<ProPickWorkSpace>(_sapi, "propickworkspace")!;
        if (ppws.pageCodes.Count == 0) log.Error("Trying to recalculate codes before propick workspace finished loading, contact author");

        CodeToHandbook = ppws.pageCodes
            .Concat(Config.CustomTrackedOres)
            .GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.Last().Value);

        _sapi.Network.GetChannel("oremap").BroadcastPacket(new ProspectingMetaData { PageCodes = CodeToHandbook });
    }


    public static readonly System.Collections.Generic.OrderedDictionary<string, ModeData> modeDataStorage = new();

    /// <summary>
    ///  Register an outside mod's mode to the propicks
    /// </summary>
    /// <param name="modeData">Mode definition with the corresponding execution method</param>
    public static void RegisterMode(ModeData modeData) {
        var key = modeData.Skill.Code.Path;
        if (!modeDataStorage.TryAdd(key, modeData)) {
            log.Audit($"Trying to add an already existing mode {key}");
        }
    }

    private static void OnReloadTools() => RegenerateToolModes(_api!);

    public static void RegenerateToolModes(ICoreAPI api) {
        ObjectCacheUtil.Delete(api, "proPickToolModes");
        ToolModes = ObjectCacheUtil.GetOrCreate(api, "proPickToolModes", () => {
            if (modeDataStorage.TryGetValue("density", out var density)) {
                density.Skill.Name = Config.NewDensityMode ? Lang.Get("bettererprospecting:density-block-based") : Lang.Get("Density Search Mode (Long range, chance based search)");
            }

            return modeDataStorage.Values.Where(m => m.IsEnabled!.Invoke()).Select(m => m.Skill).ToArray();
        });
    }


    public static Dictionary<string, int> GenerateBlockData(ICoreServerAPI api, BlockPos blockPos, List<DelayedMessage>? debugMessages = null) {
        debugMessages ??= [];
        const int radius = ItemBetterErProspectingPick.densityRadius;

        int mapHeight = api.World.BlockAccessor.GetTerrainMapheightAt(blockPos);
        var blacklistedCodes = BetterErProspect.Config.DensityBlacklist.Distinct().ToHashSet();

        Dictionary<string, int> codeToFoundCount = new();
        var nopageVariant = new HashSet<string>();

        var blockCache = new Dictionary<string, string>();

        api.World.BlockAccessor.WalkBlocks(new BlockPos(blockPos.X - radius, mapHeight, blockPos.Z - radius), new BlockPos(blockPos.X + radius, 0, blockPos.Z + radius),
            (walkBlock, x, y, z) => {
                if (walkBlock.Variant == null)
                    return;

                bool isOre = ItemBetterErProspectingPick.IsOre(walkBlock, blockCache, out _, out var typeKey);
                bool isRock = !isOre && ItemBetterErProspectingPick.IsRock(walkBlock, blockCache, out _, out typeKey);

                if (!isOre && !isRock) return;
                if (blacklistedCodes.Contains(typeKey))
                    return;

                if (CodeToHandbook.ContainsKey(typeKey)) {
                    codeToFoundCount[typeKey] = codeToFoundCount.GetValueOrDefault(typeKey, 0) + 1;
                } else if (isOre) {
                    nopageVariant.Add(typeKey);
                }
            });

        if (Config.DebugMode) {
            if (nopageVariant.Count > 0) debugMessages.Add(new DelayedMessage("debug-bad-ppws-key", string.Join(", ", nopageVariant)));
            debugMessages.Add(new DelayedMessage("debug-bad-ppws-key-expected", string.Join(", ", CodeToHandbook.Keys)));
        }

        return codeToFoundCount;
    }

    /// Note: The readings aren't updated, that must be done manually from the update pairs.
    /// <returns>Bool stating if readings have been generated successfully</returns>
    public static bool generateReadigs(ICoreServerAPI sapi, BlockPos blockPos, Dictionary<string, int> codeToFoundOre, [NotNullWhen(returnValue: true)] out PropickReading? readings,
        out List<(string oreCode, double ppt)> updatePairs, List<DelayedMessage>? delayedMessages = null, bool shouldUpdatePairs = false) {
        delayedMessages ??= [];

        var world = sapi.World;
        var deposits = sapi.ModLoader.GetModSystem<GenDeposits>()?.Deposits;
        ProPickWorkSpace ppws = ObjectCacheUtil.TryGet<ProPickWorkSpace>(world.Api, "propickworkspace")!;
        if (deposits == null) {
            readings = null;
            updatePairs = [];
            return false;
        }

        const int radius = ItemBetterErProspectingPick.densityRadius;

        int mapHeight = world.BlockAccessor.GetTerrainMapheightAt(blockPos);
        const int zoneDiameter = 2 * radius;
        int zoneBlocks = zoneDiameter * zoneDiameter * mapHeight;

        readings = new PropickReading {
            Position = blockPos.ToVec3d()
        };

        updatePairs = new List<(string oreCode, double ppt)>();

        foreach (var (oreCode, empiricalAmount) in codeToFoundOre) {
            var reading = new OreReading {
                PartsPerThousand = (double)empiricalAmount / zoneBlocks * 1000
            };

            // This is basically vanilla logic
            IBlockAccessor blockAccess = world.BlockAccessor;
            int regsize = blockAccess.RegionSize;
            IMapRegion reg = world.BlockAccessor.GetMapRegion(blockPos.X / regsize, blockPos.Z / regsize);

            if (reg.OreMaps.TryGetValue(oreCode, out IntDataMap2D? map)) {
                int lx = blockPos.X % regsize;
                int lz = blockPos.Z % regsize;
                int noiseSize = map.InnerSize;
                float posXInRegionOre = (float)lx / regsize * noiseSize;
                float posZInRegionOre = (float)lz / regsize * noiseSize;
                int oreDist = map.GetUnpaddedColorLerped(posXInRegionOre, posZInRegionOre);
                int[] blockColumn = ppws.GetRockColumn(blockPos.X, blockPos.Z);
                ppws.depositsByCode[oreCode].GeneratorInst.GetPropickReading(blockPos, oreDist, blockColumn, out _, out double baseGameFactor);

                // We will be overwriting this with the patch anyway
                reading.TotalFactor = baseGameFactor;
            } else {
                logger.Warning($"Oremap for orecode withOreMap: true, {oreCode} not found. Value changed in an existing world ? Generating with base 0.13 factor");
                // Oremap doesn't exist. Leave at ultralow to allow ppt visibility
                reading.TotalFactor = 0.13;
            }

            readings.OreReadings[oreCode] = reading;
            updatePairs.Add((oreCode, reading.PartsPerThousand));
        }

        addMiscReadings(sapi, readings, blockPos, delayedMessages);

        if (PptTracker.ShouldReprospectNotify == 1) {
            delayedMessages.Add(new DelayedMessage("[BetterEr Prospecting] World requires a reprospect. Please ask a person with server control permissions to run '/btrpr reprospect' with a '/btrpr oreData` afterwards.",
                GlobalConstants.GeneralChatGroup));
        }

        if (shouldUpdatePairs) {
            sapi.ModLoader.GetModSystem<PptTracker>()!.UpdatePpt(updatePairs);
        }

        return true;
    }

    #region Reprospect

    private TextCommandResult CancelReprospect(TextCommandCallingArgs args) {
        var oldCts = Interlocked.Exchange(ref _cts, new CancellationTokenSource());
        oldCts.Cancel();
        oldCts.Dispose();
        isReprospecting = false;
        return TextCommandResult.Success("Done");
    }

	private TextCommandResult Reprospect(TextCommandCallingArgs args) {
		if (isReprospecting) {
			return TextCommandResult.Error("Please wait before the previous command ends");
		}

		var caller = args.Caller.Player as IServerPlayer;
		var targetPlayer = args.Parsers[0].GetValue() as IServerPlayer;

		// Background
		Task.Run(() => { _ = ReprospectTask(caller, targetPlayer); });

        return TextCommandResult.Success("[BetterEr Prospecting] Began reprospecting");
	}


    private bool isReprospecting;
    private readonly Lock notifyLock = new();

	// This might create lag or memory issues. Need more feedback on large world/many players
    public async Task ReprospectTask(IServerPlayer? caller, IServerPlayer? targetPlayer) {
        int processed = 0;
        int lastPercentNotified = -1;
        DateTime lastNotifyTime = DateTime.UtcNow;

        try {
            logger.Notification("Reprospecting started by {0} on {1}", caller == null ? "console" : caller.PlayerName, targetPlayer == null ? "all" : $"{targetPlayer} player");

            var oml = _sapi!.ModLoader.GetModSystem<WorldMapManager>()!.MapLayers.FirstOrDefault(ml => ml is OreMapLayer) as OreMapLayer;

			if (oml == null) {
				return;
			}

			if (isReprospecting)
				return;
			isReprospecting = true;
			chunkLoadTasks.Clear(); // Reruns

            int allPlayerReadingsCount = PptTracker.getAllPlayerReadings(_sapi).Count;

            void NotifyCallerProgressIfNeeded() {
                int current = Volatile.Read(ref processed);
                int percent = current / allPlayerReadingsCount * 100;

                lock (notifyLock) {
                    // throttle time
                    if ((DateTime.UtcNow - lastNotifyTime).Seconds < 20)
                        return;

                    // threshold step (e.g. every 10%)
                    if (percent / 10 == lastPercentNotified / 10)
                        return;

                    lastPercentNotified = percent;
                    lastNotifyTime = DateTime.UtcNow;
                }

                var message = $"[BetterEr Prospecting] Reprospect progress: {percent}% ({current}/{allPlayerReadingsCount})";

                caller?.General(message);
                logger.Notification(message);
            }

            var localLists = new ConcurrentQueue<(string oreCode, double ppt)>();

            // We could process all readings at the same time, but that might cause a lot of ram usage. Let's stick to oml per player ( huge cope )
			foreach (var (_, readings) in oml.PropickReadingsByPlayer) {

				// Step 1: Collect all unique chunks for this player's readings
				var chunksToLoad = new HashSet<(int cx, int cz)>();
				foreach (var reading in readings) {
					int bx = reading.Position.XInt;
					int bz = reading.Position.ZInt;

					foreach (var dx in new[] { -32, 0, 32 })
						foreach (var dz in new[] { -32, 0, 32 }) {
							int cx = (bx + dx) / GlobalConstants.ChunkSize;
							int cz = (bz + dz) / GlobalConstants.ChunkSize;
							chunksToLoad.Add((cx, cz));
						}
				}

				// Step 2: Ensure all chunks are loaded in parallel
				await Task.WhenAll(chunksToLoad.Select(c => EnsureChunkLoaded(c.cx, c.cz)));

				// Step 3: Process readings in parallel
                var updatedReadings = new PropickReading?[readings.Count];
                int index = 0;

                await Parallel.ForEachAsync(
                    readings,
                    new ParallelOptions {
                        MaxDegreeOfParallelism = BetterErProspect.Config.ReprospectParellelism > 0 ? BetterErProspect.Config.ReprospectParellelism : Environment.ProcessorCount / 4,
                        CancellationToken = _cts.Token
                    }, (reading, _) => {
                        try {
                            int i = Interlocked.Increment(ref index) - 1;
                            var result = reading;
                            var readingBlock = reading.Position.AsBlockPos;
                            var readingChunk = _sapi.WorldManager.GetChunk(readingBlock);

                            if (readingChunk != null) {
                                generateReadigs(
                                    _sapi,
                                    readingBlock,
                                    GenerateBlockData(_sapi, readingBlock),
                                    out PropickReading? newReading,
                                    out List<(string oreCode, double ppt)> updatePairs
                                );
                                updatePairs.ForEach(localLists.Enqueue);
                                result = newReading;
                            }

                            Interlocked.Increment(ref processed);
                            NotifyCallerProgressIfNeeded();
                            updatedReadings[i] = result;
                            return ValueTask.CompletedTask;
                        } catch (Exception exception) {
                            return ValueTask.FromException(exception);
                        }
                    }
                );

				// Step 4: Replace readings safely
				readings.Clear();
				readings.AddRange(updatedReadings);
			}

            pptTracker.UpdatePpt([.. localLists]);

			// Step 5: Serialize per player in parallel
            var savegame = _sapi.WorldManager.SaveGame;
			var serializeTasks = oml.PropickReadingsByPlayer.Select(val => Task.Run(() => {
				using var ms = new FastMemoryStream();
				savegame.StoreData("oreMapMarkers-" + val.Key, SerializerUtil.Serialize(val.Value, ms));
			})).ToArray();

			await Task.WhenAll(serializeTasks);

			// Step 6: Clear offline players
            var onlineUids = _sapi.World.AllOnlinePlayers.Select(p => p.PlayerUID).ToHashSet();
            oml.PropickReadingsByPlayer.RemoveAllByKey(onlineUids.Contains);
            PptTracker.ShouldReprospectNotify = 0;
            _sapi.WorldManager.SaveGame.StoreData(PptTracker.ShouldReprospectNotifyKey, SerializerUtil.SerializedOne);

			logger.Notification("[BetterEr Prospecting] Reprospecting finished");
		} catch (Exception ex) {
			logger.Error("[BetterEr Prospecting] Error during reprospecting: {0}", ex);
		} finally {
			isReprospecting = false;
            caller?.General($"[BetterEr Prospecting] Finished reprospecting. Processed {processed} readings.");
		}
	}

    private readonly ConcurrentDictionary<(int, int), Task> chunkLoadTasks = new();

    private Task EnsureChunkLoaded(int cx, int cz) {
        return chunkLoadTasks.GetOrAdd((cx, cz), _ => {
            var tcs = new TaskCompletionSource();
            var chunk = _sapi!.WorldManager.GetMapChunk(cx, cz);
            if (chunk != null) {
                tcs.SetResult();
                return tcs.Task;
            }

            var opts = new ChunkLoadOptions();
            opts.OnLoaded += () => tcs.TrySetResult();
            _sapi.WorldManager.LoadChunkColumnPriority(cx, cz, opts);
            return tcs.Task;
        });
    }

    #endregion

	#region Compat

    private static void addMiscReadings(ICoreServerAPI sapi, PropickReading readings, BlockPos blockPos, List<DelayedMessage> delayedMessages) {
        if (sapi.ModLoader.IsModEnabled("hydrateordiedrate")) addHoDReadingsIfCan(sapi, readings, blockPos, delayedMessages);
    }

    private static void addHoDReadingsIfCan(ICoreServerAPI sapi, PropickReading readings, BlockPos pos, List<DelayedMessage> delayedMessages) {
        HydrateOrDiedrateModSystem system = sapi.ModLoader.GetModSystem<HydrateOrDiedrateModSystem>()!;
        var minVer = new SemVer(2, 6, 0);
        if (SemVer.Parse(system.Mod.Info!.ModID) < minVer) {
            delayedMessages.Add(new DelayedMessage($"[BetterEr Prospecting] Please update HydrateOrDietrade to at least {minVer} for aquifer support"));
            return;
        }

        var world = sapi.World;
        var chnData = AquiferManager.GetAquiferChunkData(world, pos)?.Data;
        if (chnData == null) {
            return;
        }

        var hydrateConfig = HydrateOrDiedrate.Config.ModConfig.Instance;

        if (hydrateConfig.GroundWater.ShowAquiferProspectingDataOnMap) {
            readings.OreReadings.Add(AquiferData.OreReadingKey, chnData);
        }

        delayedMessages.Add(
            new DelayedMessage(AquiferManager.GetAquiferDirectionHint(world, pos)) {
                externalMod = true
            }
        );
    }
	#endregion

	public override void Dispose() {
        modeDataStorage.Values.Foreach(item => item.Skill.Dispose());
        modeDataStorage.Clear();
        modSystemOreMap = null;
        ToolModes.Foreach(item => item.Dispose());
        ToolModes = [];
        CodeToHandbook.Clear();
        ObjectCacheUtil.Delete(_api!, "proPickToolModes");
        ConfigManager.ReloadTools -= OnReloadTools;
        _sapi = null;
        _api = null;
		base.Dispose();
	}
}
