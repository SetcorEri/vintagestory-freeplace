using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace FreePlace
{
    // 同款物品可以有不同的摆放参数，展示网格的缓存键也需要区分它们。
    [HarmonyPatch(typeof(BlockEntityDisplay), "getMeshCacheKey")]
    public class PatchDisplayCacheKey
    {
        private static void Postfix(ItemSlot slot, ref string __result)
        {
            try
            {
                string sig = PlacePose.Signature(slot?.Itemstack);
                if (!string.IsNullOrEmpty(sig)) __result = (__result ?? "") + "|fp:" + sig;
            }
            catch { }
        }
    }

    // 原版先决定物品在方块上的基础姿态，Postfix 再叠加玩家的调整。
    [HarmonyPatch(typeof(BlockEntityDisplay), "applyDefaultTranforms")]
    public class PatchDisplayTransforms
    {
        private static void Postfix(BlockEntityDisplay __instance, ItemStack stack, MeshData mesh)
        {
            try
            {
                if (stack == null || mesh == null) return;
                PoseTarget? t = PlacePose.TargetOf(__instance);
                if (t == null) return;
                PlacePose.Apply(stack, t.Value, mesh);
            }
            catch { }
        }
    }

    // 工具架按槽位生成网格。对同一网格再次调用时，相同的变换只能应用一次。
    [HarmonyPatch(typeof(BlockEntityToolrack), "loadToolMeshes")]
    public class PatchToolrackMeshes
    {
        private static void Postfix(BlockEntityToolrack __instance)
        {
            try
            {
                if (__instance?.inventory == null) return;

                MeshData[] meshes = AccessTools.Field(typeof(BlockEntityToolrack), "toolMeshes")?.GetValue(__instance) as MeshData[];
                if (meshes == null) return;

                for (int i = 0; i < meshes.Length && i < __instance.inventory.Count; i++)
                {
                    ItemSlot slot = __instance.inventory[i];
                    PlacePose.Apply(slot?.Itemstack, PoseTarget.Rack, meshes[i], true);
                }
            }
            catch { }
        }
    }

    // 书柜和橱柜也可能通过展示行为生成网格，需要单独扩展该行为的缓存键。
    [HarmonyPatch(typeof(BEBehaviorDisplay), "getMeshCacheKey")]
    public class PatchBehaviorCacheKey
    {
        private static void Postfix(ItemSlot slot, ref string __result)
        {
            try
            {
                string sig = PlacePose.Signature(slot?.Itemstack);
                if (!string.IsNullOrEmpty(sig)) __result = (__result ?? "") + "|fp:" + sig;
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(BEBehaviorDisplay), "applyDefaultTranforms")]
    public class PatchBehaviorTransforms
    {
        private static void Postfix(BEBehaviorDisplay __instance, ItemSlot slot, MeshData mesh)
        {
            try
            {
                if (slot?.Itemstack == null || mesh == null) return;
                PoseTarget? t = PlacePose.TargetOf(__instance.Blockentity);
                if (t == null) return;
                PlacePose.Apply(slot.Itemstack, t.Value, mesh);
            }
            catch { }
        }
    }
}
