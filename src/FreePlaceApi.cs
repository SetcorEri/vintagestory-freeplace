using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace FreePlace
{
    /// <summary>供其他模组读写物品的摆放参数，并将其应用于展示网格。</summary>
    /// <remarks>
    /// 轴索引 0 至 2 对应 X、Y、Z 位移（格），3 至 5 对应 RX、RY、RZ 旋转（度）。
    /// 调用 <see cref="Set"/> 或 <see cref="Reset"/> 后，调用方负责标记槽位和方块实体变更。
    /// </remarks>
    public static class FreePlaceApi
    {
        /// <summary>物品属性中存放各类摆放参数的根键。检查特定类型的记录请使用 <see cref="Has"/>。</summary>
        public const string RootKey = PlacePose.RootKey;

        /// <summary>检查物品在指定摆放类型下是否存有属性。显式写入 <c>0</c> 也算一条记录。</summary>
        public static bool Has(ItemStack stack, PoseTarget kind) => PlacePose.HasValues(stack, kind);

        /// <summary>读取指定轴的位移或旋转角度，缺少记录时返回零。</summary>
        public static float Get(ItemStack stack, PoseTarget kind, int axis) => PlacePose.Get(stack, kind, axis);

        /// <summary>以绝对值覆盖指定轴的位移或旋转角度。</summary>
        public static void Set(ItemStack stack, PoseTarget kind, int axis, float value) => PlacePose.SetAxis(stack, kind, axis, value);

        /// <summary>移除 <paramref name="kind"/> 对应的参数，使物品在该类展示位置恢复默认姿态。</summary>
        public static void Reset(ItemStack stack, PoseTarget kind) => PlacePose.ResetTarget(stack, kind);

        /// <summary>按 X、Y、Z、RX、RY、RZ 顺序返回六个值的副本。</summary>
        public static float[] Read(ItemStack stack, PoseTarget kind)
        {
            float[] v = new float[6];
            for (int i = 0; i < 6; i++) v[i] = PlacePose.Get(stack, kind, i);
            return v;
        }

        /// <summary>识别方块实体的摆放类型，无法识别时返回 <see langword="null"/>。</summary>
        public static PoseTarget? TargetOf(BlockEntity be) => PlacePose.TargetOf(be);

        /// <summary>在已完成默认变换的网格上，原地叠加物品的旋转和位移。</summary>
        /// <remarks>对同一份网格重复调用会累加变换。</remarks>
        public static void ApplyToMesh(ItemStack stack, PoseTarget kind, MeshData mesh) => PlacePose.Apply(stack, kind, mesh);

        /// <summary>生成区分同款物品摆放参数的网格缓存键后缀。各类型均无记录时返回空字符串。</summary>
        public static string Signature(ItemStack stack) => PlacePose.Signature(stack);

        /// <summary>根据客户端本地的物品属性重绘指定方块，通常在同步参数后调用。</summary>
        public static void Refresh(ICoreClientAPI capi, BlockPos pos) => PlacePose.Refresh(capi, pos);
    }
}
