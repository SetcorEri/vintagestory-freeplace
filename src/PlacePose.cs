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
    /// <summary>摆放目标：工具架 / 地面 / 书架 / 展示柜（其它 BlockEntityDisplay 派生）。</summary>
    public enum PoseTarget
    {
        Rack = 0,
        Ground = 1,
        Shelf = 2,
        Display = 3
    }

    /// <summary>
    /// 每个物品堆叠自己的摆放微调：
    /// 数据存在 ItemStack.Attributes["freeplace"][目标名] 下，键为 x/y/z（位移，单位格）和 rx/ry/rz（旋转，单位度）。
    /// 都为零就等于原版，所以"恢复默认"= 直接把这一份子树删掉。
    /// </summary>
    public static class PlacePose
    {
        public const string RootKey = "freeplace";

        public const string KX = "x";
        public const string KY = "y";
        public const string KZ = "z";
        public const string KRX = "rx";
        public const string KRY = "ry";
        public const string KRZ = "rz";

        /// <summary>位移每次 0.02 格。</summary>
        public const float MoveStep = 0.02f;
        /// <summary>旋转每次 0.02 度。</summary>
        public const float RotStep = 0.02f;

        private const float DegToRad = (float)(Math.PI / 180.0);

        // 工具架的网格是原地修改的，同一块网格重复打补丁会越转越偏，这里记一下已经贴过哪份数值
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

        /// <summary>实际步进从客户端配置读（位移默认 0.02 格、旋转默认 1 度），读不到就用常量兜底。</summary>
        public static float StepFor(int axis)
        {
            float v = IsRotation(axis) ? PlaceClient.Cfg.RotStep : PlaceClient.Cfg.MoveStep;
            if (v > 0.0005f) return v;
            return IsRotation(axis) ? RotStep : MoveStep;
        }

        /// <summary>读出某个目标那一份子树（不存在返回 null，不做任何创建）。</summary>
        public static ITreeAttribute Sub(ItemStack stack, PoseTarget t)
        {
            ITreeAttribute root = stack?.Attributes?.GetTreeAttribute(RootKey);
            return root?.GetTreeAttribute(Key(t));
        }

        /// <summary>写入某个轴的绝对值（只在服务端用）。</summary>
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

        /// <summary>把某个目标整份微调删掉，等于恢复成原版坐标。</summary>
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

        /// <summary>
        /// 网格缓存键的尾巴：同一物品代码的两件东西可能数值不同，不带上就会共用一份网格。
        /// </summary>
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

        /// <summary>
        /// 把这一件物品的微调贴到它的网格上。
        /// 旋转绕这件物品自己的包围盒中心（就地打转），再按方块坐标平移。
        /// </summary>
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

        /// <summary>判断这个方块实体属于哪一套姿态；不支持的方块返回 null。</summary>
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

            // 新版书架 / 书柜这类方块用的是 BlockEntityBehavior 版本（BEBehaviorDisplay），
            // 方块实体本身不是 BlockEntityDisplay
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

        /// <summary>取这个方块实体里第 index 格（取不到就退化为第一件非空物品）。</summary>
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

        /// <summary>书的架子这类方块，格子是按字符串 id 存的，按 id 取。</summary>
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

        /// <summary>玩家瞄着的那个格子对应的字符串 id（只有行为版展示方块才有）。</summary>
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

        public static ItemSlot ResolveSlot(BlockEntity be, int selIndex, string slotId)
        {
            ItemSlot byId = SlotById(be, slotId);
            if (byId != null) return byId;

            IInventory inv = InventoryOf(be);
            if (inv != null && selIndex >= 0 && selIndex < inv.Count) return inv[selIndex];
            return null;
        }

        /// <summary>这个槽位在方块实体库存里的下标（找不到返回 -1）。</summary>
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

        /// <summary>
        /// 玩家鼠标指着的是哪一格。各家的映射规则不一样：
        /// 地面存储要按命中点算象限（原版 GetSlotAt）；书架前面有 5 个方块自身的选区盒，要减 5；
        /// 展示柜 / 工具架 / 卷轴架直接用 SelectionBoxIndex；行为版书架按选区盒的字符串 id。
        /// 返回 null 表示这一格没有东西或者判断不出来。
        /// </summary>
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

        /// <summary>改完让眼前这个方块重新生成网格（客户端）。</summary>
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
                // 行为版（橱柜、书柜这一类）：只把这一块标脏，绝不能去 Clear() 那个 MeshCache。
                // MeshCache 是按 ClassCode 全局共享的字典，清一次等于让所有同类方块一起重新烘焙；
                // 而烘焙时又会在已经带过默认变换的网格上再叠一遍，反复调几下之后柜子上的东西会越缩越小，
                // 最后像消失了一样（要拿起来重新放下才恢复）。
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
                        // 1.22.x 没有这个方法：直接把它自己那个"网格已生成"的标记清掉，效果相同
                        AccessTools.Field(typeof(BEBehaviorDisplay), "meshesGenerated")?.SetValue(behavior, false);
                    }
                }
            }
            capi.World.BlockAccessor.MarkBlockDirty(pos);
        }
    }
}
