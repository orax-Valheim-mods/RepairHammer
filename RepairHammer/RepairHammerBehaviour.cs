using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace RepairHammer;

internal enum RepairOutcome
{
    NotHandled,
    Repaired,
    AlreadyIntact,
}

/// <summary>
/// Repair action of the repair hammer. It runs from the item prefab instead of
/// patching Player.Repair or the vanilla hammer, so both hammers keep their own
/// rules and other repair mods can not break this one.
/// </summary>
public class RepairHammerBehaviour : MonoBehaviour
{
    private static readonly AccessTools.FieldRef<Player, int> RemoveRayMask =
        AccessTools.FieldRefAccess<Player, int>("m_removeRayMask");

    private void Update()
    {
        if (!TryGetHeldHammer(out Player player, out ItemDrop.ItemData hammer))
        {
            return;
        }

        // The hammer has nothing to build, so mods resizing or querying its piece
        // table can leave the selection array empty; a single check per frame is
        // cheap and keeps PieceTable.GetSelectedIndex from throwing.
        RepairHammerItem.EnsureSelectionArrays(hammer.m_shared.m_buildPieces);

        // An empty piece selection menu would only show an empty list, and while
        // it is open the game zeroes the mouse look: the camera stops turning
        // although the character still moves. Keep it closed for this hammer.
        if (Hud.instance != null && Hud.IsPieceSelectionVisible())
        {
            Hud.HidePieceSelection();
            PlayerController.SetTakeInputDelay(0.1f);
        }

        if (!ZInput.GetButtonDown("Attack") && !ZInput.GetButtonDown("JoyPlace"))
        {
            return;
        }

        if (player.IsDead() || Hud.InRadial() || Hud.IsPieceSelectionVisible())
        {
            return;
        }

        Attack attack = hammer.m_shared.m_attack;
        if (!player.HaveStamina(attack.m_attackStamina))
        {
            if (Hud.instance != null)
            {
                Hud.instance.StaminaBarEmptyFlash();
            }
            return;
        }

        if (!TryFindTarget(player, out Component target, out Vector3 aimPoint))
        {
            return;
        }

        int repairedCount;
        if (IsAreaRepairHeld())
        {
            repairedCount = RepairAround(player, aimPoint, RepairHammer.AreaRepairRadius.Value);
            if (repairedCount <= 0)
            {
                player.Message(MessageHud.MessageType.TopLeft, "Nothing to repair around here");
                return;
            }

            // The singular is spelled out so the message never reads "1 structures".
            player.Message(
                MessageHud.MessageType.TopLeft,
                repairedCount == 1
                    ? "Repaired 1 structure in the area"
                    : $"Repaired {repairedCount} structures in the area"
            );
        }
        else
        {
            if (target == null || !PrivateArea.CheckAccess(target.transform.position))
            {
                return;
            }

            string name = TargetName(target);
            RepairOutcome outcome = Repair(target);
            if (outcome == RepairOutcome.NotHandled)
            {
                return;
            }

            if (outcome == RepairOutcome.AlreadyIntact)
            {
                player.Message(
                    MessageHud.MessageType.TopLeft,
                    Localization.instance.Localize(name + " $msg_doesnotneedrepair")
                );
                return;
            }

            player.Message(
                MessageHud.MessageType.TopLeft,
                Localization.instance.Localize("$msg_repaired", name)
            );
            repairedCount = 1;
        }

        // The vanilla hammer pays one swing per repaired piece, so an area repair
        // charges the same price for every structure it mended. Stamina and
        // durability both clamp, so a large area cannot leave them negative.
        player.GetComponent<ZSyncAnimation>()?.SetTrigger(attack.m_attackAnimation);
        player.UseStamina(attack.m_attackStamina * repairedCount);
        player.UseEitr(attack.m_attackEitr * repairedCount);
        if (hammer.m_shared.m_useDurability)
        {
            hammer.m_durability -=
                hammer.m_shared.m_useDurabilityDrain * repairedCount * Game.m_durabilityRate;
        }
    }

    /// <summary>
    /// The hammer has no piece to select, so the build HUD falls back to
    /// "$hud_nothingtobuild". Show the label the vanilla hammer uses in its repair
    /// mode instead; the token is part of the game localization, so it reads like
    /// the rest of the interface in every language. LateUpdate runs after the Hud
    /// update that writes the fallback label each frame.
    /// </summary>
    private void LateUpdate()
    {
        if (Hud.instance == null || !TryGetHeldHammer(out Player _, out ItemDrop.ItemData _))
        {
            return;
        }

        Hud.instance.m_buildSelection.text = Localization.instance.Localize("$piece_repair");
    }

    /// <summary>
    /// Resolves the player holding this hammer, so both the repair action and the
    /// build HUD label only run for the item this behaviour is attached to.
    /// </summary>
    private bool TryGetHeldHammer(out Player player, out ItemDrop.ItemData hammer)
    {
        player = Player.m_localPlayer;
        hammer = null;
        if (player == null || transform.GetComponentInParent<Player>() != player)
        {
            return false;
        }

        hammer = player.RightItem;
        return hammer != null && hammer.m_shared.m_name == RepairHammerItem.ItemName;
    }

    /// <summary>
    /// Whether the modifier that switches the hammer to an area repair is held.
    /// A shortcut without a main key disables the area repair, which is how a
    /// player keeps the hammer strictly single target.
    /// </summary>
    private static bool IsAreaRepairHeld()
    {
        KeyboardShortcut shortcut = RepairHammer.AreaRepairModifier.Value;
        return shortcut.MainKey != KeyCode.None && shortcut.IsPressed();
    }

    /// <summary>
    /// Repairs every damageable structure around the aimed point, so a player can
    /// mend a whole wall instead of clicking each piece of it.
    /// </summary>
    private static int RepairAround(Player player, Vector3 center, float radius)
    {
        HashSet<Component> repairedTargets = new HashSet<Component>();
        int repaired = 0;
        // The player's remove ray mask already covers every layer a repairable
        // structure is built on, and triggers are skipped by default so effect
        // volumes cannot pull an unrelated structure into the area.
        Collider[] colliders = Physics.OverlapSphere(center, radius, RemoveRayMask(player));
        foreach (Collider collider in colliders)
        {
            Component target = collider.GetComponentInParent<WearNTear>();
            target ??= collider.GetComponentInParent<Destructible>();
            if (target == null || !repairedTargets.Add(target))
            {
                continue;
            }

            if (!PrivateArea.CheckAccess(target.transform.position))
            {
                continue;
            }

            if (Repair(target) == RepairOutcome.Repaired)
            {
                repaired++;
            }
        }

        return repaired;
    }

    private static bool TryFindTarget(Player player, out Component target, out Vector3 aimPoint)
    {
        target = null;
        aimPoint = Vector3.zero;
        if (
            !Physics.Raycast(
                GameCamera.instance.transform.position,
                GameCamera.instance.transform.forward,
                out RaycastHit hitInfo,
                50f,
                RemoveRayMask(player)
            )
            || Vector3.Distance(player.m_eye.position, hitInfo.point) >= player.m_maxPlaceDistance
        )
        {
            return false;
        }

        aimPoint = hitInfo.point;
        target = hitInfo.collider.GetComponentInParent<WearNTear>();
        target ??= hitInfo.collider.GetComponentInParent<Destructible>();
        return true;
    }

    private static string TargetName(Component target)
    {
        Hoverable hoverable = target.GetComponent<Hoverable>();
        if (hoverable != null && !string.IsNullOrEmpty(hoverable.GetHoverName()))
        {
            return hoverable.GetHoverName();
        }

        return target.gameObject.name.Replace("(Clone)", string.Empty);
    }

    private static RepairOutcome Repair(Component target)
    {
        if (target is WearNTear wearNTear)
        {
            return wearNTear.Repair() ? RepairOutcome.Repaired : RepairOutcome.AlreadyIntact;
        }

        if (target is Destructible destructible)
        {
            return RepairDestructible(destructible);
        }

        return RepairOutcome.NotHandled;
    }

    /// <summary>
    /// Destructibles (boulders, props without a WearNTear) keep their health in
    /// the ZDO. Restoring it needs to happen where the object is owned.
    /// </summary>
    private static RepairOutcome RepairDestructible(Destructible destructible)
    {
        ZNetView nview = destructible.GetComponent<ZNetView>();
        if (nview == null || !nview.IsValid() || !nview.IsOwner())
        {
            return RepairOutcome.NotHandled;
        }

        float maxHealth =
            destructible.m_health
            + Game.m_worldLevel
                * destructible.m_health
                * Game.instance.m_worldLevelMineHPMultiplier;
        ZDO zdo = nview.GetZDO();
        if (zdo.GetFloat(ZDOVars.s_health, maxHealth) >= maxHealth)
        {
            return RepairOutcome.AlreadyIntact;
        }

        zdo.Set(ZDOVars.s_health, maxHealth);
        return RepairOutcome.Repaired;
    }
}
