using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace BetterErProspecting.Config;

public class ModConfig {
    public static string ConfigName = "BetterErProspecting.json";
    public static ModConfig Instance { get; set; } = new();

    public static string[] SettingsForceLoad = [nameof(EnableDensityMode), nameof(NewDensityMode), nameof(AddBoreHoleMode), nameof(AddStoneMode), nameof(AddProximityMode)];
    public static string[] SettingsPatch = [nameof(NewDensityMode), nameof(StoneSearchCreatesReadings)];

    // Density

    [Category("Density")] [Display(Name = "EnableDensityMode-setting")] [Description("EnableDensityMode-description")]
    public bool EnableDensityMode = true;

    [Category("Density")] [Display(Name = "OneShotDensity-setting")] [Description("OneShotDensity-description")]
    public bool OneShotDensity = false;

    [Category("Density")] [Display(Name = "NewDensityMode-setting")] [Description("NewDensityMode-description")]
    public bool NewDensityMode = true;

    [Category("Density")] [Display(Name = "NewDensityDmg-setting")] [Description("NewDensityDmg-description")] [Range(1, 10)]
    public int NewDensityDmg = 3;

    [Category("Density")] [Display(Name = "DensityBlacklist-setting")] [Description("DensityBlacklist-description")]
    public List<string> DensityBlacklist = [];

    [Category("Density")] [Display(Name = "CustomTrackedOres-setting")] [Description("CustomTrackedOres-description")]
    // This is intentionally tracking only ores by forcing users to use the oreCode - worldgen folder, see ItemBetterErProspectingPick::IsOre
    public Dictionary<string, string> CustomTrackedOres = new();

    // Proximity

    [Category("Proximity")] [Display(Name = "AddProximityMode-setting")] [Description("AddProximityMode-description")]
    public bool AddProximityMode = true;

    [Category("Proximity")] [Display(Name = "ProximityVagueDescriptors-setting")] [Description("ProximityVagueDescriptors-description")]
    public bool ProximityVagueDescriptors = false;

    [Category("Proximity")] [Display(Name = "ProximitySearchRadius-setting")] [Description("ProximitySearchRadius-description")] [Range(1, 10)]
    public int ProximitySearchRadius = 5;

    [Category("Proximity")] [Display(Name = "ProximityDmg-setting")] [Description("ProximityDmg-description")] [Range(1, 10)]
    public int ProximityDmg = 2;

    // Stone

    [Category("Stone")] [Display(Name = "AddStoneMode-setting")] [Description("AddStoneMode-description")]
    public bool AddStoneMode = true;

    [Category("Stone")] [Display(Name = "StoneSearchCreatesReadings-setting")] [Description("StoneSearchCreatesReadings-description")]
    public bool StoneSearchCreatesReadings = false;

    [Category("Stone")] [Display(Name = "StonePercentSearch-setting")] [Description("StonePercentSearch-description")]
    public bool StonePercentSearch = true;

    [Category("Stone")] [Display(Name = "StoneSearchRadius-setting")] [Description("StoneSearchRadius-description")]
    public int StoneSearchRadius = 64;

    [Category("Stone")] [Display(Name = "StoneDmg-setting")] [Description("StoneDmg-description")] [Range(1, 10)]
    public int StoneDmg = 3;

    [Category("Stone")] [Display(Name = "StoneSearchBlackList-setting")] [Description("StoneSearchBlackList-description")]
    public List<string> StoneSearchBlackList = ["rock-suevite"];

    // Borehole

    [Category("Borehole")] [Display(Name = "AddBoreHoleMode-setting")] [Description("AddBoreHoleMode-description")]
    public bool AddBoreHoleMode = true;

    [Category("Borehole")] [Display(Name = "BoreholeDmg-setting")] [Description("BoreholeDmg-description")] [Range(1, 10)]
    public int BoreholeDmg = 4;

    [Category("Borehole")] [Display(Name = "BoreholeRadius-setting")] [Description("BoreholeRadius-description")] [Range(0, 32)]
    public int BoreholeRadius = 8;

    [Category("Borehole")] [Display(Name = "BoreholeScansOre-setting")] [Description("BoreholeScansOre-description")]
    public bool BoreholeScansOre = true;

    [Category("Borehole")] [Display(Name = "BoreholeScansStone-setting")] [Description("BoreholeScansStone-description")]
    public bool BoreholeScansStone = false;

    // Advanced

    [Category("Advanced")] [Display(Name = "DebugMode-setting")] [Description("DebugMode-description")]
    public bool DebugMode = false;

    [Category("Advanced")] [Display(Name = "ReprospectParellelism-setting")] [Description("ReprospectParellelism-description")] [Range(0, 100)]
    public int ReprospectParellelism = 0;

    [Category("Advanced")] [ReadOnly(true)] [Description("Informational. Do not edit manually")]
    public int Version = 0;
}
