using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace FreePlace
{
    /// <summary>
    /// 展示方块（书架 / 展示柜 / 地面存储）的网格缓存键原本只有物品代码，
    /// 这里补上这一件物品的微调数值，否则同代码的两件物品会共用一份网格。
    /// </summary>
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

    /// <summary>
    /// 展示方块摆好默认变换之后再叠加上这件物品自己的微调。
    /// onDisplayTransform / onshelfTransform / groundStorageTransform 三条路最终都会走到这里。
    /// </summary>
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

    /// <summary>
    /// 工具架：原版把每格的网格缩放、平移、旋转摆好后，再叠加这一格的微调。
    /// 网格是原地改的，所以用 skipIfSame 防止重复贴同一份数值。
    /// </summary>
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

    /// <summary>
    /// 新版书架 / 书柜 / 橱柜这一套用的是方块行为 BEBehaviorDisplay，不是 BlockEntityDisplay，
    /// 所以缓存键和变换要单独挂一遍，否则这些方块上的东西调不动。
    /// </summary>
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

    /// <summary>
    /// 凿刻块里的容器型部件（地面存储这类有好几个槽位的方块）：只要其中某一格被单独调过，
    /// 就由我们自己一格一格地画，不再走它原本“整件一起套同一个偏移”的循环。
    /// 不是凿刻块部件、或者一格都没调过的时候，原样放行。
    /// </summary>
    [HarmonyPatch(typeof(BlockEntityDisplay), "OnTesselation")]
    public class PatchDisplayPartSlots
    {
        private static bool Prefix(BlockEntityDisplay __instance, ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
        {
            try
            {
                if (ChiselCompat.Available && ChiselCompat.DrawPartSlots(__instance, mesher, tessThreadTesselator)) return false;
            }
            catch { }
            return true;
        }
    }
}
