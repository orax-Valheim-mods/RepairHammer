using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using Jotunn.Utils;
using UnityEngine;

namespace RepairHammer;

/// <summary>
/// Creates the repair hammer by cloning the vanilla hammer, so the model, sounds
/// and animations stay the ones of the game. It is a separate item on purpose:
/// the vanilla hammer keeps its own behaviour, so other mods touching its repair
/// do not compete with this one.
/// </summary>
internal static class RepairHammerItem
{
    internal const string PrefabName = "RepairHammer";
    internal const string ItemName = "Repair hammer";
    private const float BaseDurability = 1000f;
    private const string IconResourceName = "RepairHammer.repair_hammer.png";

    internal static void Register()
    {
        PrefabManager.OnVanillaPrefabsAvailable += AddRepairHammer;
    }

    private static void AddRepairHammer()
    {
        PrefabManager.OnVanillaPrefabsAvailable -= AddRepairHammer;

        // No crafting station on purpose: like the vanilla hammer, the repair
        // hammer is hand crafted from the inventory. It costs a single wood, so
        // Jotunn builds the recipe from this requirement by itself.
        ItemConfig config = new ItemConfig
        {
            Name = ItemName,
            Description =
                "A heavy hammer that repairs any damaged structure, even the ones no player built.",
            Requirements = new[] { new RequirementConfig("Wood", 1) },
        };

        Sprite icon = LoadIcon();
        if (icon != null)
        {
            config.Icons = new[] { icon };
        }

        CustomItem hammer = new CustomItem(PrefabName, "Hammer", config);
        if (!hammer.IsValid())
        {
            RepairHammer.Log.LogError("Could not create the repair hammer item");
            return;
        }

        // The item needs a piece table to be held in build mode. An empty one
        // keeps the bare handed attack away without letting the hammer build
        // anything; the repair itself comes from RepairHammerBehaviour.
        if (hammer.ItemDrop != null)
        {
            hammer.ItemDrop.m_itemData.m_shared.m_buildPieces = CreateEmptyPieceTable();
            // The item is cloned from the vanilla hammer, so its durability must
            // be raised to the value wanted by this mod.
            hammer.ItemDrop.m_itemData.m_shared.m_maxDurability = BaseDurability;
            hammer.ItemDrop.m_itemData.m_durability = BaseDurability;
        }

        AddBehaviour(hammer.ItemPrefab);

        ItemManager.Instance.AddItem(hammer);
    }

    /// <summary>
    /// The icon ships inside the assembly, so the item does not depend on a file
    /// next to the DLL (which lives in the BepInEx scripts folder when developing).
    /// </summary>
    private static Sprite LoadIcon()
    {
        Assembly assembly = typeof(RepairHammerItem).Assembly;
        using Stream stream = assembly.GetManifestResourceStream(IconResourceName);
        if (stream == null)
        {
            RepairHammer.Log.LogError(
                $"Could not find the icon resource {IconResourceName} in the assembly"
            );
            return null;
        }

        byte[] data = new byte[stream.Length];
        int read = 0;
        while (read < data.Length)
        {
            int count = stream.Read(data, read, data.Length - read);
            if (count <= 0)
            {
                break;
            }

            read += count;
        }

        // ImageConversion is loaded through Jotunn: referencing the module directly
        // pulls a netstandard 2.1 dependency this net48 project cannot use.
        Texture2D texture = AssetUtils.LoadImage(data);
        if (texture == null)
        {
            RepairHammer.Log.LogError("Could not decode the repair hammer icon");
            return null;
        }

        texture.name = "RepairHammerIcon";
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Trilinear;
        texture.hideFlags = HideFlags.DontUnloadUnusedAsset;

        Sprite sprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f)
        );
        sprite.name = "RepairHammerIcon";
        sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }

    private static PieceTable CreateEmptyPieceTable()
    {
        GameObject tableObject = new GameObject("RepairHammerPieceTable");
        UnityEngine.Object.DontDestroyOnLoad(tableObject);

        PieceTable table = tableObject.AddComponent<PieceTable>();
        table.m_canRemovePieces = false;
        table.m_canRemoveFeasts = false;
        table.UpdateAvailable(new HashSet<string>(), Player.m_localPlayer, false, false);
        EnsureSelectionArrays(table);
        return table;
    }

    /// <summary>
    /// Build mods resize the selection arrays from the category list, and several
    /// of them read those arrays for every build table. With no piece at all the
    /// array can end up empty, and then PieceTable.GetSelectedIndex throws on each
    /// frame the hammer is held (other mods call it through the crosshair and the
    /// placement ghost). One entry per category keeps the table safe to query.
    /// </summary>
    internal static void EnsureSelectionArrays(PieceTable table)
    {
        if (table == null)
        {
            return;
        }

        int count = Enum.GetValues(typeof(Piece.PieceCategory)).Length;
        if (table.m_selectedPiece == null || table.m_selectedPiece.Length < count)
        {
            Array.Resize(ref table.m_selectedPiece, count);
        }

        if (table.m_lastSelectedPiece == null || table.m_lastSelectedPiece.Length < count)
        {
            Array.Resize(ref table.m_lastSelectedPiece, count);
        }
    }

    /// <summary>
    /// The game only instantiates the "attach" child of an item prefab as the
    /// held model, so the repair behaviour has to live on that child to run while
    /// the hammer is equipped.
    /// </summary>
    private static void AddBehaviour(GameObject prefab)
    {
        Transform attach = prefab.transform.Find("attach") ?? prefab.transform.Find("attach_skin");
        if (attach == null)
        {
            RepairHammer.Log.LogError(
                "The repair hammer prefab has no attach child, repairs will not work"
            );
            return;
        }

        if (attach.GetComponent<RepairHammerBehaviour>() == null)
        {
            attach.gameObject.AddComponent<RepairHammerBehaviour>();
        }
    }
}
