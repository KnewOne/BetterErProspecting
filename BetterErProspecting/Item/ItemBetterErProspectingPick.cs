using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BetterErProspecting.Config;
using BetterErProspecting.Item.Data;
using BetterErProspecting.Prospecting;
using BetterErProspecting.Tracking;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using ModConfig = BetterErProspecting.Config.ModConfig;
using BetterErProspecting.Extensions;

namespace BetterErProspecting.Item;
public sealed partial class ItemBetterErProspectingPick : ItemProspectingPick {
    static SkillItem[] toolModes => ProspectingSystem.ToolModes;
    private static ModConfig Config => BetterErProspect.Config;

    public const int densityRadius = GlobalConstants.ChunkSize;

	public override bool OnBlockBrokenWith(IWorldAccessor world, Entity byEntity, ItemSlot itemslot, BlockSelection blockSel, float dropQuantityMultiplier = 1) {
        IPlayer byPlayer = (byEntity as EntityPlayer)?.Player!;
		int tm = GetToolMode(itemslot, byPlayer, blockSel);
        int damage = 1;

        if (byPlayer is IServerPlayer serverPlayer) {
            // Order here matters. If no tool modes are enabled, mult is still 1. If we swap these it would be zero.
            if (tm >= 0 && breakIsPropickable(world, blockSel, ref dropQuantityMultiplier)) {
                string skillItemCode = toolModes[tm].Code.Path;

                if (ProspectingSystem.modeDataStorage.TryGetValue(skillItemCode, out var modeData)) {
                    damage = modeData.Execute(this, world, serverPlayer, itemslot, blockSel);
                } else {
                    throw new ArgumentException($"Declared skill item code not handled for propick: {skillItemCode}");
                }
            }
        }

        world.BlockAccessor.GetBlock(blockSel.Position).OnBlockBroken(world, blockSel.Position, byPlayer, dropQuantityMultiplier);

		if (DamagedBy != null && DamagedBy.Contains(EnumItemDamageSource.BlockBreaking)) {
            DamageItem(world, byEntity, itemslot, damage);
		}

		return true;
	}


    internal int ProbeNode(IWorldAccessor world, IServerPlayer serverPlayer, ItemSlot itemslot, BlockSelection blockSel) {
        ProbeBlockNodeMode(world, serverPlayer.Entity, itemslot, blockSel, api.World.Config.GetAsInt("propickNodeSearchRadius"));
        return 1;
    }

    internal int ProbeDensity(IWorldAccessor world, IServerPlayer serverPlayer, ItemSlot itemslot, BlockSelection blockSel) {
        if (Config.NewDensityMode) {
            return ProbeBlockDensityMode(world, serverPlayer, blockSel);
        }

        if (Config.OneShotDensity) {
            PrintProbeResults(world, serverPlayer, itemslot, blockSel.Position);
            return 3;
        }

        base.ProbeBlockDensityMode(world, serverPlayer.Entity, itemslot, blockSel);
        return 1;
    }


	// Modded Density amount-based search. Square with chunkSize radius around current block. Whole mapheight
    private int ProbeBlockDensityMode(IWorldAccessor world, IServerPlayer serverPlayer, BlockSelection blockSel) {
		List<DelayedMessage> delayedMessages = [];
        List<DelayedMessage> debugMessages = [];
        var sapi = (world.Api as ICoreServerAPI)!;

        Dictionary<string, int> codeToFoundCount = ProspectingSystem.GenerateBlockData(sapi, blockSel.Position, debugMessages);

        if (!ProspectingSystem.generateReadigs(sapi, blockSel.Position, codeToFoundCount, out PropickReading readings, out var updatePairs, delayedMessages: delayedMessages)) {
            return 1;
        }

        var pptTracker = sapi.ModLoader.GetModSystem<PptTracker>();
        pptTracker?.UpdatePpt(updatePairs);

        sapi.ModLoader.GetModSystem<ModSystemOreMap>()?.DidProbe(readings, serverPlayer); // after updateppt, before .ToHumanReadable; latter modifies values, former needs to come to client first. Making a copy is expensive

        var textResults = readings.ToHumanReadable(serverPlayer.LanguageCode, ProspectingSystem.CodeToHandbook);
        serverPlayer.Info(textResults);

        debugMessages.ForEach(m => m.Send(serverPlayer));

        delayedMessages.ForEach(msg => msg.Send(serverPlayer));


        return Config.NewDensityDmg;
	}

	// Sphere search
    internal int ProbeProximity(IWorldAccessor world, IServerPlayer serverPlayer, ItemSlot _, BlockSelection blockSel) {
        int radius = Config.ProximitySearchRadius;

		BlockPos pos = blockSel.Position.Copy();
		int closestOre = -1;
		var cache = new Dictionary<string, string>();

        var blacklistedCodes = Config.DensityBlacklist.Distinct().ToHashSet();

        WalkBlocksSphere(world, pos, radius, (walkBlock, x, y, z) => {
            if (!IsOre(walkBlock, cache, out var _, out var typeKey)) return;
            if (blacklistedCodes.Contains(typeKey)) return;

			var distanceTo = (int)Math.Round(pos.DistanceTo(x, y, z));

			if (closestOre == -1 || closestOre > distanceTo) {
				closestOre = distanceTo;
			}
		});

		string messageKey;

        if (!Config.ProximityVagueDescriptors) {
			messageKey = closestOre != -1
				? "bettererprospecting:closest-ore-is"
				: "bettererprospecting:closest-ore-not-found";
			object[] messageArgs = closestOre != -1 ? [closestOre] : [radius];
            serverPlayer.Info(messageKey, messageArgs);
		} else {
			messageKey = closestOre != -1
				? "bettererprospecting:promimity-vague-ore-nearby"
				: "bettererprospecting:proximity-vague-ore-not-found";
            serverPlayer.Info(messageKey);
		}

        return Config.ProximityDmg;
	}

	// Square radius-based search
    internal int ProbeStone(IWorldAccessor world, IServerPlayer serverPlayer, ItemSlot __, BlockSelection blockSel) {
        int walkRadius = Config.StoneSearchRadius;
        bool distanceSearch = !Config.StonePercentSearch;

		StringBuilder sb = new StringBuilder();
        sb.AppendLine(serverPlayer.L("bettererprospecting:area-sample", walkRadius));

		Dictionary<string, (int Distance, int Count)> rockInfo = new();
        var blacklistedCodes = Config.StoneSearchBlackList.Distinct().ToHashSet();

		BlockPos blockPos = blockSel.Position.Copy();
		var blockEnd = blockPos.AddCopy(-walkRadius, 0, -walkRadius);
		blockEnd.Y = 1;
		var cache = new Dictionary<string, string>();

		api.World.BlockAccessor.WalkBlocks(blockPos.AddCopy(walkRadius, walkRadius, walkRadius), blockEnd,
			(walkBlock, x, y, z) => {
                if (!IsRock(walkBlock, cache, out string fullKey)) return;
                if (blacklistedCodes.Contains(fullKey)) return;
                int distance = -1;

                // No need for this in this case
                if (distanceSearch) {
                    distance = (int)blockSel.Position.DistanceTo(new BlockPos(x, y, z));
                }

                if (rockInfo.TryGetValue(fullKey, out var existing)) {
                    rockInfo[fullKey] = (Math.Min(existing.Distance, distance), existing.Count + 1);
                } else {
                    rockInfo[fullKey] = (distance, 1);
                }
            });


		if (rockInfo.Count == 0) {
            serverPlayer.Info("bettererprospecting:no-rocks-near");
            return Config.StoneDmg;
		}

        sb.AppendLine(serverPlayer.L("bettererprospecting:found-rocks"));

		int totalRocks = rockInfo.Values.Sum(v => v.Count);

        var output = Config.StonePercentSearch
			? rockInfo.OrderByDescending(kvp => kvp.Value.Count).ToList()
			: rockInfo.OrderBy(kvp => kvp.Value.Distance).ToList();

        PropickReading propickReading = new PropickReading {
            Position = blockPos.ToVec3d()
        };

        foreach (var (key, (distance, count)) in output) {
            var rockReading = new OreReading {
                DepositCode = key // should be rock-{andesite|granite|etc}
            };

            double percent = (double)count / totalRocks; // 0-1
			double percentScaled = Math.Max(percent * 100.0, 0.01); // 0.01-100

			// totalfactor is used by ToHumanReadable for sorting, but for display we will use PPT, which holds 0-100 percentage
			rockReading.TotalFactor = Math.Max(percent, 0.026);
			rockReading.PartsPerThousand = percentScaled; // will use a percentage instead

			propickReading.OreReadings[key] = rockReading;

			string itemLink = getHandbookLinkOrName(world, serverPlayer, key);

            if (distanceSearch) {
                sb.AppendLine(serverPlayer.L("stone-mode-blocks-away", itemLink, distance));
			} else {
                sb.AppendLine(CultureInfo.InvariantCulture, $"{itemLink}: {percentScaled:0.##} %");
			}
		}

        if (Config.StoneSearchCreatesReadings) {
			world.Api.ModLoader.GetModSystem<ModSystemOreMap>()?.DidProbe(propickReading, serverPlayer);
		}

        serverPlayer.Info(sb.ToString());
        return Config.StoneDmg;
	}

	// Cylinder Search
    internal int ProbeBorehole(IWorldAccessor world, IServerPlayer serverPlayer, ItemSlot __, BlockSelection blockSel) {
        int radius = Config.BoreholeRadius;
		BlockFacing face = blockSel.Face;

        if (!Config.BoreholeScansOre && !Config.BoreholeScansStone) {
            serverPlayer.Info("borehole-no-filter");
            return 1;
		}

		// It's MY mod. And I get to decide what's important for immersion:tm:
		if (face != BlockFacing.UP) {
            serverPlayer.Info("borehole-sample-upside");
            return 1;
		}

		StringBuilder sb = new StringBuilder();
        sb.Append(serverPlayer.L("bettererprospecting:borehole-sample-taken"));

		// Need to hold unique insertion order. OrderedHashSet where art thou ?
        var blockKeys = new OrderedDictionary<string, string?>();
		var cache = new Dictionary<string, string>();

		BlockPos blockPos = blockSel.Position.Copy();

        WalkBlocksCylinder(world, blockPos, radius, (walkBlock, _, _, _) => {
            if (Config.BoreholeScansOre && IsOre(walkBlock, cache, out string fullKey, out string oreKey)) {
                blockKeys.TryAdd(fullKey, ProspectingSystem.CodeToHandbook!.GetValueOrDefault(oreKey, null));
            } else if (Config.BoreholeScansStone && IsRock(walkBlock, cache, out fullKey, out _)) {
                blockKeys.TryAdd(fullKey, null);
			}

		});

		if (blockKeys.Count == 0) {
			sb.AppendLine();
            sb.AppendLine(serverPlayer.L("bettererprospecting:borehole-not-found"));
		} else {
            sb.AppendLine(serverPlayer.L("bettererprospecting:borehole-found"));
            var linkedNames = string.Join(", ", blockKeys.Select(kv => getHandbookLinkOrName(world, serverPlayer, kv.Key, handbookUrl: blockKeys[kv.Key])).ToList());
            sb.AppendLine(linkedNames);
            sb.AppendLine(PptTracker.trackPlayerBoreholeWp(serverPlayer, linkedNames));
        }

        serverPlayer.Info(sb.ToString());
        return Config.BoreholeDmg;
	}

	public override SkillItem[] GetToolModes(ItemSlot slot, IClientPlayer forPlayer, BlockSelection blockSel) {
		if (api is not ICoreClientAPI capi) {
            throw new NotImplementedException();
		}

        toolModes.Foreach(skill => {
            if (skill.Texture != null) return;
            var asset = ProspectingSystem.modeDataStorage[skill.Code.Path].TextureAssetLocation;
            skill.Texture = capi.Gui.LoadSvgWithPadding(asset, 48, 48, 5, ColorUtil.WhiteArgb);
            skill.TexturePremultipliedAlpha = false;
        });

		return toolModes;
	}

    // ReSharper disable once NullnessAnnotationConflictWithJetBrainsAnnotations
    public override int GetToolMode(ItemSlot slot, IPlayer byPlayer, BlockSelection blockSel) {
        return Math.Min(toolModes.Length - 1, slot.Itemstack!.Attributes.GetInt("toolMode"));
    }
}
