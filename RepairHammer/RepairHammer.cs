using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace RepairHammer;

[BepInPlugin(PluginGUID, PluginName, PluginVersion)]
[BepInDependency(Jotunn.Main.ModGuid)]
internal class RepairHammer : BaseUnityPlugin
{
    public const string PluginGUID = "orax.RepairHammer";
    public const string PluginName = "RepairHammer";
    public const string PluginVersion = "0.1.0";

    internal static ManualLogSource Log;
    internal static ConfigEntry<bool> EnableRepairHammer;
    internal static ConfigEntry<KeyboardShortcut> AreaRepairModifier;
    internal static ConfigEntry<float> AreaRepairRadius;

    private void Awake()
    {
        Log = base.Logger;
        Log.LogInfo("RepairHammer has landed");

        EnableRepairHammer = Config.Bind(
            "Repair",
            "EnableRepairHammer",
            true,
            "Add a craftable repair hammer that repairs any damaged structure, including "
                + "world generated ones, without needing the crafting station they were built at."
        );

        if (!EnableRepairHammer.Value)
        {
            return;
        }

        AreaRepairModifier = Config.Bind(
            "Repair",
            "AreaRepairModifier",
            new KeyboardShortcut(KeyCode.LeftShift),
            "Hold this key while hitting with the repair hammer to repair every damaged "
                + "structure around the aimed point. Set it to None to only repair one "
                + "structure at a time."
        );

        AreaRepairRadius = Config.Bind(
            "Repair",
            "AreaRepairRadius",
            20f,
            new ConfigDescription(
                "Radius in meters of the area repaired while the modifier key is held.",
                new AcceptableValueRange<float>(1f, 200f)
            )
        );

        RepairHammerItem.Register();
        new Harmony(PluginGUID).PatchAll(typeof(PieceTableGuard));
    }
}
