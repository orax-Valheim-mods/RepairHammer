using HarmonyLib;
using UnityEngine;

namespace RepairHammer;

/// <summary>
/// Build mods resize PieceTable.m_selectedPiece from the number of available
/// pieces, so a table without a single piece ends up with an empty array and every
/// GetSelectedIndex call throws (the vanilla method indexes the array with -1).
/// The repair hammer uses exactly such a table on purpose, and other mods query it
/// through the crosshair and the placement ghost. The vanilla code can not survive
/// the empty case at all, so answer the "nothing selected" index it would return
/// and leave every other case untouched.
/// </summary>
[HarmonyPatch(typeof(PieceTable), nameof(PieceTable.GetSelectedIndex))]
internal static class PieceTableGuard
{
    private static bool Prefix(PieceTable __instance, ref Vector2Int __result)
    {
        if (__instance.m_selectedPiece != null && __instance.m_selectedPiece.Length > 0)
        {
            return true;
        }

        __result = Vector2Int.zero;
        return false;
    }
}
