using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace FreePlace
{
    /// <summary>物品保存摆放参数时使用的分类。同一物品在不同类型下可有独立的姿态。</summary>
    public enum PoseTarget
    {
        Rack = 0,
        Ground = 1,
        Shelf = 2,
        Display = 3
    }

    /// <summary>将物品属性中的摆放参数应用于对应类型的展示网格。</summary>
    /// <remarks>
    /// 每种摆放类型独占 <c>ItemStack.Attributes["freeplace"]</c> 下的一棵子树。
    /// <c>x/y/z</c> 表示位移（格），<c>rx/ry/rz</c> 表示旋转（度）。
    /// </remarks>
    public static class PlacePose
    {
        public const string RootKey = "freeplace";

        public const string KX = "x";
        public const string KY = "y";
        public const string KZ = "z";
        public const string KRX = "rx";
        public const string KRY = "ry";
        public const string KRZ = "rz";

        /// <summary>配置步长无效时使用的位移步长，单位为格。</summary>
        public const float MoveStep = 0.02f;
        /// <summary>旋转步长无效时使用的度数。新配置的默认值见 <see cref="FreePlaceClientConfig.RotStep"/>。</summary>
        public const float RotStep = 0.02f;

        private const float DegToRad = (float)(Math.PI / 180.0);

        // 工具架原地修改网格，用弱引用记录上次变换，避免相同变换重复累加。
        private static readonly ConditionalWeakTable<MeshData, string> Applied = new ConditionalWeakTable<MeshData, string>();

        public static string Key(PoseTarget t)
        {
            switch (t)
            {
                case PoseTarget.Rack: return "rack";
                case PoseTarget.Ground: return "ground";
                case PoseTarget.Shelf: return "shelf";
                default: return "display";
            }
        }

        public static string AxisKey(int axis)
        {
            switch (axis)
            {
                case 0: return KX;
                case 1: return KY;
                case 2: return KZ;
                case 3: return KRX;
                case 4: return KRY;
                default: return KRZ;
            }
        }

        public static bool IsRotation(int axis) => axis >= 3;

        public static float Get(ItemStack stack, PoseTarget t, int axis)
        {
            ITreeAttribute sub = Sub(stack, t);
            return sub == null ? 0f : sub.GetFloat(AxisKey(axis), 0f);
        }

        /// <summary>读取对应轴的客户端步长。配置值须大于 0.0005，否则使用该轴的备用步长。</summary>
        public static float StepFor(int axis)
        {
            float v = IsRotation(axis) ? PlaceClient.Cfg.RotStep : PlaceClient.Cfg.MoveStep;
            if (v > 0.0005f) return v;
            return IsRotation(axis) ? RotStep : MoveStep;
        }

        /// <summary>读取已有的属性子树，缺失时返回 <see langword="null"/>。</summary>
        public static ITreeAttribute Sub(ItemStack stack, PoseTarget t)
        {
            ITreeAttribute root = stack?.Attributes?.GetTreeAttribute(RootKey);
            return root?.GetTreeAttribute(Key(t));
        }

        /// <summary>写入单轴绝对值，按需创建属性子树。服务端保存和客户端同步均使用此方法。</summary>
        public static void SetAxis(ItemStack stack, PoseTarget t, int axis, float value)
        {
            if (stack?.Attributes == null) return;

            ITreeAttribute root = stack.Attributes.GetTreeAttribute(RootKey);
            if (root == null)
            {
                root = new TreeAttribute();
                stack.Attributes[RootKey] = root;
            }
            ITreeAttribute sub = root.GetTreeAttribute(Key(t));
            if (sub == null)
            {
                sub = new TreeAttribute();
                root[Key(t)] = sub;
            }
            sub.SetFloat(AxisKey(axis), value);
        }

        /// <summary>移除指定摆放类型的子树。最后一种类型被移除后，根键仍可能存在。</summary>
        public static void ResetTarget(ItemStack stack, PoseTarget t)
        {
            ITreeAttribute root = stack?.Attributes?.GetTreeAttribute(RootKey);
            if (root == null) return;
            root.RemoveAttribute(Key(t));
        }

        public static bool HasValues(ItemStack stack, PoseTarget t)
        {
            ITreeAttribute sub = Sub(stack, t);
            return sub != null && sub.Count > 0;
        }

        /// <summary>按固定的类型、轴顺序和数字格式生成缓存键后缀，使各语言环境使用相同的键。</summary>
        public static string Signature(ItemStack stack)
        {
            ITreeAttribute root = stack?.Attributes?.GetTreeAttribute(RootKey);
            if (root == null) return "";

            StringBuilder sb = new StringBuilder();
            foreach (PoseTarget t in new[] { PoseTarget.Rack, PoseTarget.Ground, PoseTarget.Shelf, PoseTarget.Display })
            {
                ITreeAttribute sub = root.GetTreeAttribute(Key(t));
                if (sub == null || sub.Count == 0) continue;
                sb.Append(Key(t)).Append(':')
                  .Append(Number(sub.GetFloat(KX, 0f))).Append(',')
                  .Append(Number(sub.GetFloat(KY, 0f))).Append(',')
                  .Append(Number(sub.GetFloat(KZ, 0f))).Append(',')
                  .Append(Number(sub.GetFloat(KRX, 0f))).Append(',')
                  .Append(Number(sub.GetFloat(KRY, 0f))).Append(',')
                  .Append(Number(sub.GetFloat(KRZ, 0f))).Append(';');
            }
            return sb.ToString();
        }

        private static string Number(float v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>先绕网格包围盒中心旋转，再沿方块坐标轴平移。两种变换均原地修改网格。</summary>
        /// <remarks><paramref name="skipIfSame"/> 为真时，跳过上次已在同一网格上应用的相同参数。</remarks>
        public static void Apply(ItemStack stack, PoseTarget t, MeshData mesh, bool skipIfSame = false)
        {
            if (mesh == null || stack?.Attributes == null) return;

            ITreeAttribute sub = Sub(stack, t);
            if (sub == null) return;

            float x = sub.GetFloat(KX, 0f), y = sub.GetFloat(KY, 0f), z = sub.GetFloat(KZ, 0f);
            float rx = sub.GetFloat(KRX, 0f), ry = sub.GetFloat(KRY, 0f), rz = sub.GetFloat(KRZ, 0f);
            if (x == 0f && y == 0f && z == 0f && rx == 0f && ry == 0f && rz == 0f) return;

            if (skipIfSame)
            {
                string sig = Key(t) + "|" + Number(x) + "," + Number(y) + "," + Number(z) + "," + Number(rx) + "," + Number(ry) + "," + Number(rz);
                string prev;
                if (Applied.TryGetValue(mesh, out prev) && prev == sig) return;
                Applied.Remove(mesh);
                Applied.Add(mesh, sig);
            }

            if (rx != 0f || ry != 0f || rz != 0f)
            {
                Vec3f c = Center(mesh);
                mesh.Rotate(c, rx * DegToRad, ry * DegToRad, rz * DegToRad);
            }
            if (x != 0f || y != 0f || z != 0f) mesh.Translate(x, y, z);
        }

        private static Vec3f Center(MeshData mesh)
        {
            float[] xyz = mesh.xyz;
            int n = mesh.VerticesCount;
            if (xyz == null || n <= 0) return new Vec3f(0.5f, 0.5f, 0.5f);

            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            int len = Math.Min(xyz.Length, n * 3);
            for (int i = 0; i + 2 < len; i += 3)
            {
                float px = xyz[i], py = xyz[i + 1], pz = xyz[i + 2];
                if (px < minX) minX = px; if (px > maxX) maxX = px;
                if (py < minY) minY = py; if (py > maxY) maxY = py;
                if (pz < minZ) minZ = pz; if (pz > maxZ) maxZ = pz;
            }
            if (minX > maxX) return new Vec3f(0.5f, 0.5f, 0.5f);
            return new Vec3f((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f);
        }

        /// <summary>根据方块实体或其展示行为选择摆放类型，无法识别时返回 <see langword="null"/>。</summary>
        public static PoseTarget? TargetOf(BlockEntity be)
        {
            if (be == null) return null;

            if (be is BlockEntityToolrack) return PoseTarget.Rack;

            if (be is BlockEntityDisplay display)
            {
                string code = display.AttributeTransformCode;
                if (code == "groundStorageTransform") return PoseTarget.Ground;
                if (code == "onshelfTransform") return PoseTarget.Shelf;
                return PoseTarget.Display;
            }

            // 部分书柜通过附加的展示行为提供网格和槽位。
            BEBehaviorDisplay behavior = BehaviorOf(be);
            if (behavior != null)
            {
                string code = behavior.AttributeTransformCode;
                if (code != null && code.IndexOf("shelf", StringComparison.OrdinalIgnoreCase) >= 0) return PoseTarget.Shelf;
                return PoseTarget.Display;
            }
            return null;
        }

        public static BEBehaviorDisplay BehaviorOf(BlockEntity be)
        {
            if (be == null) return null;
            try { return be.GetBehavior<BEBehaviorDisplay>(); }
            catch { return null; }
        }

        public static IInventory InventoryOf(BlockEntity be)
        {
            if (be == null) return null;
            if (be is IBlockEntityContainer container) return container.Inventory;

            try
            {
                BEBehaviorDisplay behavior = be.GetBehavior<BEBehaviorDisplay>();
                if (behavior != null) return behavior.Inventory;
            }
            catch { }

            object raw = be.GetType().GetField("inventory", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(be);
            return raw as IInventory;
        }

        /// <summary>优先返回指定的非空槽位，再尝试库存中的第一个非空槽位。</summary>
        public static ItemSlot SlotAt(BlockEntity be, int index)
        {
            IInventory inv = InventoryOf(be);
            if (inv == null) return null;

            if (index >= 0 && index < inv.Count)
            {
                ItemSlot hit = inv[index];
                if (hit?.Itemstack != null) return hit;
            }
            foreach (ItemSlot slot in inv)
            {
                if (slot?.Itemstack != null) return slot;
            }
            return null;
        }

        /// <summary>按编码后的字符串 ID 查找展示行为的槽位。</summary>
        public static ItemSlot SlotById(BlockEntity be, string slotId)
        {
            if (be == null || string.IsNullOrEmpty(slotId)) return null;
            try
            {
                BEBehaviorDisplay behavior = BehaviorOf(be);
                return behavior?.InventoryInv?[slotId];
            }
            catch { return null; }
        }

        /// <summary>从展示行为的选区标识中解码槽位 ID。</summary>
        public static string SlotIdAt(BlockEntity be, BlockSelection sel)
        {
            if (be == null || sel == null) return null;
            if (BehaviorOf(be) == null) return null;
            try
            {
                SlotLocation loc = BlockBehaviorDisplay.decodeSlotid(sel.SelectionBoxId);
                return loc?.EncodedLocation;
            }
            catch { return null; }
        }

        /// <summary>按网络消息中的槽位 ID 查找物品槽，无法解析 ID 时再尝试库存索引。</summary>
        public static ItemSlot ResolveSlot(BlockEntity be, int selIndex, string slotId)
        {
            ItemSlot byId = SlotById(be, slotId);
            if (byId != null) return byId;

            IInventory inv = InventoryOf(be);
            if (inv != null && selIndex >= 0 && selIndex < inv.Count) return inv[selIndex];
            return null;
        }

        /// <summary>返回槽位在方块库存中的索引，找不到时返回 -1。</summary>
        public static int IndexInInventory(BlockEntity be, ItemSlot slot)
        {
            if (slot == null) return -1;
            IInventory inv = InventoryOf(be);
            if (inv == null) return -1;
            for (int i = 0; i < inv.Count; i++)
            {
                if (inv[i] == slot) return i;
            }
            return -1;
        }

        /// <summary>将准星命中的选区映射到库存槽位，并给出后续请求所需的索引或槽位 ID。</summary>
        /// <returns>找到的槽位可能尚未放入物品。无法定位槽位时返回 <see langword="null"/>。</returns>
        public static ItemSlot SlotForSelection(BlockEntity be, BlockSelection sel, out int index, out string slotId)
        {
            index = -1;
            slotId = null;
            if (be == null || sel == null) return null;

            if (BehaviorOf(be) != null)
            {
                slotId = SlotIdAt(be, sel);
                ItemSlot byId = SlotById(be, slotId);
                if (byId != null) return byId;
                return null;
            }

            if (be is BlockEntityGroundStorage ground)
            {
                ItemSlot at = null;
                try { at = ground.GetSlotAt(sel); }
                catch { at = null; }
                if (at != null)
                {
                    index = IndexInInventory(be, at);
                    return at;
                }
                return null;
            }

            IInventory inv = InventoryOf(be);
            if (inv == null) return null;

            int box = sel.SelectionBoxIndex;
            // 传统书架的前五个选区属于架体，后面才是书本的选区。
            int bookOffset = be is BlockEntityBookshelf ? 5 : 0;

            if (bookOffset > 0 && box - bookOffset >= 0 && box - bookOffset < inv.Count)
            {
                index = box - bookOffset;
                return inv[index];
            }
            if (box >= 0 && box < inv.Count)
            {
                index = box;
                return inv[index];
            }
            return null;
        }

        /// <summary>使指定展示方块的客户端网格失效并请求重绘。</summary>
        public static void Refresh(ICoreClientAPI capi, BlockPos pos)
        {
            if (capi?.World?.BlockAccessor == null || pos == null) return;

            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
            if (be is BlockEntityDisplay display)
            {
                display.MarkMeshesDirty();
                display.updateMeshes();
            }
            else if (be is BlockEntityToolrack)
            {
                AccessTools.Field(typeof(BlockEntityToolrack), "meshesDirty")?.SetValue(be, true);
            }
            else
            {
                // MeshCache 按 ClassCode 共享。仅使当前实例失效，避免其他柜子的网格重复应用默认变换。
                BEBehaviorDisplay behavior = BehaviorOf(be);
                if (behavior != null)
                {
                    MethodInfo markDirty = AccessTools.Method(typeof(BEBehaviorDisplay), "MarkDisplayDirty");
                    if (markDirty != null)
                    {
                        try { markDirty.Invoke(behavior, new object[] { capi.World }); } catch { }
                    }
                    else
                    {
                        // 较早的游戏版本通过实例字段控制网格再生成。
                        AccessTools.Field(typeof(BEBehaviorDisplay), "meshesGenerated")?.SetValue(behavior, false);
                    }
                }
            }
            capi.World.BlockAccessor.MarkBlockDirty(pos);
        }
    }
}
