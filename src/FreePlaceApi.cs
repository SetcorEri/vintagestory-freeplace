using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace FreePlace
{
    /// <summary>
    /// 给别的 mod（比如自由锻造）用的接口层。
    /// 别的 mod 只要在自己的 modinfo 里把 freeplace 写成依赖，就能直接读/写某一件物品的摆放微调，
    /// 不用去碰 ItemStack.Attributes 的细节，也不用自己再写一套 UI 和网络通道。
    /// </summary>
    public static class FreePlaceApi
    {
        /// <summary>所有微调都挂在这个根键下，方便外部判断“这件物品有没有被改过”。</summary>
        public const string RootKey = PlacePose.RootKey;

        /// <summary>这件物品在某个摆放场合下的微调是否非零（也就是“被调过”）。</summary>
        public static bool Has(ItemStack stack, PoseTarget kind) => PlacePose.HasValues(stack, kind);

        /// <summary>取某个轴的微调量（位移单位是格，旋转单位是度），没有就是 0。</summary>
        public static float Get(ItemStack stack, PoseTarget kind, int axis) => PlacePose.Get(stack, kind, axis);

        /// <summary>直接写某个轴的绝对值，逐格 0.05 / 逐度 5 那种增量由调用方自己算。</summary>
        public static void Set(ItemStack stack, PoseTarget kind, int axis, float value) => PlacePose.SetAxis(stack, kind, axis, value);

        /// <summary>把某一场合下的微调整份清掉，等于回到“没有微调”的状态。</summary>
        public static void Reset(ItemStack stack, PoseTarget kind) => PlacePose.ResetTarget(stack, kind);

        /// <summary>把某一场合下的六个轴一次读完：下标 0..2 是 x/y/z，3..5 是 rx/ry/rz。</summary>
        public static float[] Read(ItemStack stack, PoseTarget kind)
        {
            float[] v = new float[6];
            for (int i = 0; i < 6; i++) v[i] = PlacePose.Get(stack, kind, i);
            return v;
        }

        /// <summary>这类方块的这一格属于哪种摆放场合；不支持就返回 null。</summary>
        public static PoseTarget? TargetOf(BlockEntity be) => PlacePose.TargetOf(be);

        /// <summary>
        /// 如果调用方自己会烘焙网格（比如自由锻造那种按体素生成刀身的物品），
        /// 生成完再调一次这个，把玩家微调叠上去，和原版方块上的表现就一致了。
        /// </summary>
        public static void ApplyToMesh(ItemStack stack, PoseTarget kind, MeshData mesh) => PlacePose.Apply(stack, kind, mesh);

        /// <summary>网格缓存键要带上微调数值，否则同款的两件物品会共用一份网格。</summary>
        public static string Signature(ItemStack stack) => PlacePose.Signature(stack);

        /// <summary>改完数值后让客户端把眼前这个方块重画一遍。</summary>
        public static void Refresh(ICoreClientAPI capi, BlockPos pos) => PlacePose.Refresh(capi, pos);
    }
}
