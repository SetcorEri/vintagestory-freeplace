using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace FreePlace
{
    /// <summary>
    /// 和 SaltyWater 的 Chisel Unbound 的对接层。
    ///
    /// Chisel Unbound 会把方块/物品塞进凿刻块的“雕刻空间”里，每一个这样的部件是一个挂在
    /// ChiselParts 行为下的虚拟方块实体（PlacedPart），由 ChiselParts.OnTesselation 逐个
    /// 烘焙进区块网格，再经 PartMeshPool.Move 按摆放偏移平移。
    ///
    /// 这些部件没有 ItemStack，原版那套“数值存在物品属性里”的存法用不上，按 [ 也根本找不到
    /// 目标。这里的做法：
    ///   1. 认出鼠标指着的部件（选中框 id 是 chiselunbound:part/{部件编号}/{序号}）；
    ///   2. 微调值存在内存缓存里，跟着 ChiselParts 自己的方块实体数据一起存盘和同步
    ///      （在它的 ToTreeAttributes / FromTreeAttributes 后面补一个我们自己的子树）；
    ///   3. 烘焙网格时把这件部件的数值叠上去——钩在 PartMeshPool.Move 上，这一步拿到的
    ///      永远是刚 Clone 出来的私有网格，改它不会污染 Tesselator 里共享的默认网格。
    ///
    /// 全程反射，没装 Chisel Unbound 就一条补丁都不打。存盘用的是我们自己的 key，
    /// 不写、也不删它自己那几个 key。
    /// </summary>
    public static class ChiselCompat
    {
        public const string PartPrefix = "chiselunbound:part/";

        private const string RootKey = "freeplace";
        private const string ChiselKey = "chisel";
        private const string ChiselSlotsKey = "chiselSlots";

        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        private static Type partsType;
        private static Type poolType;
        private static Type placedType;

        private static MethodInfo onTessMethod;
        private static MethodInfo moveMethod;
        private static MethodInfo toTreeMethod;
        private static MethodInfo fromTreeMethod;

        private static FieldInfo partsField;
        private static FieldInfo poolOffsetField;
        private static ConstructorInfo poolCtor;
        private static FieldInfo partAccessCurrentField;
        private static Type partPaAccess;
        private static Type partPositionType;
        private static PropertyInfo partPositionProp;
        private static MethodInfo trackedMethod;
        private static MethodInfo atMethod;
        private static MethodInfo findMethod;

        private static PropertyInfo partIdProp;
        private static PropertyInfo partOffsetProp;
        private static PropertyInfo partOwnerProp;
        private static PropertyInfo partBlockProp;
        private static PropertyInfo partEntityProp;
        private static PropertyInfo partPositionProp2;
        private static MethodInfo partBoxesMethod;
        private static MethodInfo enterMethod;
        private static MethodInfo displayGetMeshMethod;
        private static FieldInfo displayMatricesField;

        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static readonly Dictionary<Type, FieldInfo> PartsFieldByType = new Dictionary<Type, FieldInfo>();

        [ThreadStatic] private static object currentParts;
        [ThreadStatic] private static Dictionary<object, object> PoolParts;
        private static int MoveLogs;
        private static int TessLogs;

        /// <summary>方块坐标 → 部件编号 → 六个数值。服务端和客户端各存一份，靠方块实体同步对齐。</summary>
        private static readonly Dictionary<string, Dictionary<long, float[]>> Cache =
            new Dictionary<string, Dictionary<long, float[]>>();

        /// <summary>
        /// 方块坐标 → “部件编号:槽位号” → 六个数值。
        /// 塞进凿刻块里的容器方块（地面存储之类）有好几个槽位，一件一件调时用这一份，
        /// 和整件部件的 Cache 分开存，互不干扰。
        /// </summary>
        private static readonly Dictionary<string, Dictionary<string, float[]>> SlotCache =
            new Dictionary<string, Dictionary<string, float[]>>();

        private static bool hooked;

        public static bool Available => partsType != null;

        /// <summary>启动时装补丁。返回 true 表示 Chisel Unbound 在场并且已经挂上。</summary>
        public static bool Hook(ICoreAPI api, Harmony harmony)
        {
            if (hooked) return true;

            partsType = AccessTools.TypeByName("ChiselUnbound.ChiselParts");
            poolType = AccessTools.TypeByName("ChiselUnbound.PartMeshPool");
            placedType = AccessTools.TypeByName("ChiselUnbound.PlacedPart");

            if (partsType == null || poolType == null || placedType == null)
            {
                partsType = null;
                return false;
            }

            onTessMethod = AccessTools.Method(partsType, "OnTesselation");
            moveMethod = AccessTools.Method(poolType, "Move");
            toTreeMethod = AccessTools.Method(partsType, "ToTreeAttributes", new[] { typeof(ITreeAttribute) });
            fromTreeMethod = AccessTools.Method(partsType, "FromTreeAttributes", new[] { typeof(ITreeAttribute), typeof(IWorldAccessor) });

            partsField = AccessTools.Field(partsType, "parts");
            poolOffsetField = AccessTools.Field(poolType, "offset");
            poolCtor = AccessTools.Constructor(poolType);

            partPaAccess = AccessTools.TypeByName("ChiselUnbound.PartAccess");
            partAccessCurrentField = partPaAccess == null ? null : AccessTools.Field(partPaAccess, "Current");

            partPositionType = AccessTools.TypeByName("ChiselUnbound.PartPosition");
            partPositionProp = partPositionType == null ? null : partPositionType.GetProperty("Part", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            trackedMethod = partPaAccess == null ? null : AccessTools.Method(partPaAccess, "Tracked");
            atMethod = partPaAccess == null ? null : AccessTools.Method(partPaAccess, "At");
            findMethod = AccessTools.Method(partsType, "Find", new[] { typeof(long) });

            partIdProp = placedType.GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            partOffsetProp = placedType.GetProperty("Offset", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            partOwnerProp = placedType.GetProperty("Owner", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            partBlockProp = placedType.GetProperty("Block", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            partEntityProp = placedType.GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            partPositionProp2 = placedType.GetProperty("Position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            partBoxesMethod = AccessTools.Method(placedType, "Boxes", new[] { typeof(bool) });

            if (partPaAccess != null)
            {
                foreach (MethodInfo m in partPaAccess.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name != "Enter" || m.GetParameters().Length != 4) continue;
                    enterMethod = m;
                    break;
                }
            }

            displayGetMeshMethod = AccessTools.Method(typeof(BlockEntityDisplay), "getMesh", new[] { typeof(ItemSlot) });
            displayMatricesField = AccessTools.Field(typeof(BlockEntityDisplay), "tfMatrices");

            if (onTessMethod == null || moveMethod == null || toTreeMethod == null || fromTreeMethod == null
                || partsField == null || poolOffsetField == null || partIdProp == null || partOffsetProp == null)
            {
                api?.Logger?.Warning("[freeplace] Chisel Unbound 在场，但内部结构没对上，跳过兼容补丁");
                partsType = null;
                return false;
            }

            try
            {
                harmony.Patch(onTessMethod,
                    prefix: new HarmonyMethod(typeof(ChiselCompat).GetMethod(nameof(TessPrefix), AnyStatic)),
                    postfix: new HarmonyMethod(typeof(ChiselCompat).GetMethod(nameof(TessPostfix), AnyStatic)));

                harmony.Patch(moveMethod,
                    postfix: new HarmonyMethod(typeof(ChiselCompat).GetMethod(nameof(MovePostfix), AnyStatic)));

                if (poolCtor != null)
                {
                    harmony.Patch(poolCtor,
                        postfix: new HarmonyMethod(typeof(ChiselCompat).GetMethod(nameof(PoolCtorPostfix), AnyStatic)));
                }

                harmony.Patch(toTreeMethod,
                    postfix: new HarmonyMethod(typeof(ChiselCompat).GetMethod(nameof(ToTreePostfix), AnyStatic)));

                harmony.Patch(fromTreeMethod,
                    postfix: new HarmonyMethod(typeof(ChiselCompat).GetMethod(nameof(FromTreePostfix), AnyStatic)));

                api?.Logger?.Notification("[freeplace] 已挂上 Chisel Unbound 兼容补丁");
                hooked = true;
                return true;
            }
            catch (Exception e)
            {
                api?.Logger?.Warning("[freeplace] 挂 Chisel Unbound 兼容补丁失败: " + e.Message);
                partsType = null;
                return false;
            }
        }

        /// <summary>选中框 id 是不是 Chisel Unbound 的部件，是的话把部件编号解出来。</summary>
        public static bool TryParsePartId(string selectionBoxId, out long id)
        {
            id = 0;
            if (string.IsNullOrEmpty(selectionBoxId)) return false;
            if (!selectionBoxId.StartsWith(PartPrefix, StringComparison.Ordinal)) return false;

            int slash = selectionBoxId.IndexOf('/', PartPrefix.Length);
            if (slash <= PartPrefix.Length) return false;

            return long.TryParse(selectionBoxId.Substring(PartPrefix.Length, slash - PartPrefix.Length), out id) && id != 0;
        }

        /// <summary>备选路径：ChiselUnbound 选中部件时会把选中的 Position 换成 PartPosition，从那里也能掏到部件编号。</summary>
        public static bool TryGetPartIdFromPosition(BlockSelection selection, out long id)
        {
            id = 0;
            if (selection == null || placedType == null) return false;

            object position = selection.Position;
            if (position == null || position.GetType() != partPositionType) return false;

            try
            {
                object part = partPositionProp.GetValue(position);
                if (part == null) return false;
                object value = partIdProp.GetValue(part);
                if (value == null) return false;
                id = (long)value;
                return id != 0;
            }
            catch { return false; }
        }

        /// <summary>
        /// 选中框的 Position 被 ChiselUnbound 换成了 PartPosition，里面直接揣着部件本体。
        /// 这是唯一可靠的入口：按坐标去 GetBlockEntity 会拿到它临时造的虚拟实体（GroundStorage 之类）。
        /// </summary>
        public static object PartFromSelection(BlockSelection selection)
        {
            if (selection == null || partPositionType == null || partPositionProp == null) return null;
            object position = selection.Position;
            if (position == null || position.GetType() != partPositionType) return null;
            try { return partPositionProp.GetValue(position); }
            catch { return null; }
        }

        public static long IdOfPart(object part)
        {
            if (part == null || partIdProp == null) return 0;
            try { return (long)(partIdProp.GetValue(part) ?? 0L); }
            catch { return 0; }
        }

        /// <summary>部件的主人是那个挂着 parts 数组的行为（ChiselParts），它的 Blockentity 才是真正的凿刻块实体。</summary>
        public static object OwnerBehaviorOfPart(object part)
        {
            if (part == null || partOwnerProp == null) return null;
            try { return partOwnerProp.GetValue(part); }
            catch { return null; }
        }

        public static BlockEntity OwnerEntityOfPart(object part)
        {
            object behavior = OwnerBehaviorOfPart(part);
            return behavior is BlockEntityBehavior beb ? beb.Blockentity : null;
        }

        /// <summary>
        /// 用 Chisel Unbound 自己的解析器找这块凿刻块上的部件行为：
        /// Tracked 查它登记的 Space，At 走 MicroBlockAt。两条都绕开了“按坐标 GetBlockEntity”
        /// 会拿到虚拟实体（展示格子之类）的坑。
        /// </summary>
        public static object PartsBehaviorAt(IBlockAccessor access, BlockPos pos)
        {
            if (access == null || pos == null || partPaAccess == null) return null;

            try
            {
                if (trackedMethod != null)
                {
                    object behavior = trackedMethod.Invoke(null, new object[] { access, pos });
                    if (behavior != null) return behavior;
                }
            }
            catch { }

            try
            {
                if (atMethod != null) return atMethod.Invoke(null, new object[] { access, pos });
            }
            catch { }

            return null;
        }

        /// <summary>部件行为所在的方块实体（真正挂着 ChiselParts 的那个凿刻块）。</summary>
        public static BlockEntity EntityOf(object behavior)
        {
            return behavior is BlockEntityBehavior beb ? beb.Blockentity : null;
        }

        /// <summary>从部件行为里按编号取部件本体。</summary>
        public static object FindPart(object behavior, long id)
        {
            if (behavior == null || id == 0) return null;

            if (findMethod != null)
            {
                try
                {
                    object part = findMethod.Invoke(behavior, new object[] { id });
                    if (part != null) return part;
                }
                catch { }
            }

            FieldInfo f = PartsFieldOf(behavior.GetType()) ?? partsField;
            Array parts = f?.GetValue(behavior) as Array;
            if (parts == null) return null;
            foreach (object part in parts)
            {
                if (part == null) continue;
                if (IdOfPart(part) == id) return part;
            }
            return null;
        }

        /// <summary>这个凿刻块里还有没有这一号部件（服务端校验时用）。</summary>
        public static bool HasPart(object partsBehavior, long id)
        {
            if (partsBehavior == null || partsField == null) return false;
            FieldInfo f = PartsFieldOf(partsBehavior.GetType()) ?? partsField;
            if (f == null) return false;
            Array parts = f.GetValue(partsBehavior) as Array;
            if (parts == null) return false;

            foreach (object part in parts)
            {
                if (part == null) continue;
                long value = (long)(partIdProp.GetValue(part) ?? 0L);
                if (value == id) return true;
            }
            return false;
        }

        /// <summary>
        /// 按“它自己那个类型上有没有 parts 字段”来认部件行为，而不是比类型引用。
        /// 客户端和服务端各自加载一份 mod 程序集时引用不等，直接比类型会认不出来。
        /// </summary>
        private static FieldInfo PartsFieldOf(Type type)
        {
            if (type == null) return null;
            FieldInfo cached;
            if (PartsFieldByType.TryGetValue(type, out cached)) return cached;

            FieldInfo found = null;
            try
            {
                foreach (FieldInfo candidate in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (candidate.Name != "parts" || !candidate.FieldType.IsArray) continue;
                    Type element = candidate.FieldType.GetElementType();
                    if (element == null || element.Name != "PlacedPart") continue;
                    found = candidate;
                    break;
                }
            }
            catch { }

            PartsFieldByType[type] = found;
            return found;
        }

        public static object BehaviorOf(BlockEntity be)
        {
            if (be?.Behaviors == null) return null;
            try
            {
                foreach (BlockEntityBehavior behavior in be.Behaviors)
                {
                    if (behavior == null) continue;
                    if (PartsFieldOf(behavior.GetType()) != null) return behavior;
                }
            }
            catch { }
            return null;
        }

        // ---------------- 数值的读写 ----------------

        public static float Get(BlockEntity be, long id, int axis)
        {
            float[] v = Entry(be, id, false);
            return v == null ? 0f : v[axis];
        }

        public static float[] GetAll(BlockEntity be, long id)
        {
            float[] v = Entry(be, id, false);
            return v == null ? new float[6] : new[] { v[0], v[1], v[2], v[3], v[4], v[5] };
        }

        public static void Set(BlockEntity be, long id, int axis, float value)
        {
            float[] v = Entry(be, id, true);
            if (v == null) return;
            v[axis] = value;
        }

        public static void SetAll(BlockEntity be, long id, float[] values)
        {
            if (values == null) return;
            float[] v = Entry(be, id, true);
            if (v == null) return;
            for (int i = 0; i < 6 && i < values.Length; i++) v[i] = values[i];
        }

        /// <summary>这一件恢复默认：把我们给它存的那一份删掉。</summary>
        public static void Reset(BlockEntity be, long id)
        {
            if (be == null) return;
            Dictionary<long, float[]> byId = PosesAt(PosKey(be), false);
            if (byId == null) return;
            byId.Remove(id);
        }

        // ---------------- 容器型部件：按里面的槽位一件一件调 ----------------

        /// <summary>部件自己那块容器方块的本体（Chisel Unbound 给它造的虚拟方块实体）。</summary>
        public static BlockEntity PartEntityOf(object part)
        {
            if (part == null || partEntityProp == null) return null;
            try { return partEntityProp.GetValue(part) as BlockEntity; }
            catch { return null; }
        }

        /// <summary>部件里一共有几个能单独摆的槽位；不是容器型部件就是 0。</summary>
        public static int PartSlotCount(BlockEntity owner, long id)
        {
            if (owner == null || id == 0) return 0;
            object behavior = BehaviorOf(owner);
            object part = behavior == null ? null : FindPart(behavior, id);
            BlockEntity ent = PartEntityOf(part);
            if (ent == null) return 0;

            try
            {
                if (ent is BlockEntityDisplay display)
                {
                    IInventory inv = ((IBlockEntityContainer)display).Inventory;
                    return inv == null ? 0 : inv.Count;
                }
                BEBehaviorDisplay behaviorDisplay = ent.GetBehavior<BEBehaviorDisplay>();
                if (behaviorDisplay != null && behaviorDisplay.Inventory != null)
                    return behaviorDisplay.Inventory.Count;
            }
            catch { }
            return 0;
        }

        /// <summary>槽位号在不在范围内；在就是“逐槽位模式”，不在就还按整件部件走。</summary>
        public static bool IsSlotMode(BlockEntity owner, long id, int slot)
        {
            int count = PartSlotCount(owner, id);
            return slot >= 0 && slot < count;
        }

        public static float[] SlotGetAll(BlockEntity be, long id, int slot)
        {
            float[] v = SlotEntry(be, id, slot, false);
            return v == null ? new float[6] : new[] { v[0], v[1], v[2], v[3], v[4], v[5] };
        }

        public static void SlotSet(BlockEntity be, long id, int slot, int axis, float value)
        {
            float[] v = SlotEntry(be, id, slot, true);
            if (v == null || axis < 0 || axis > 5) return;
            v[axis] = value;
        }

        public static void SlotSetAll(BlockEntity be, long id, int slot, float[] values)
        {
            if (values == null) return;
            float[] v = SlotEntry(be, id, slot, true);
            if (v == null) return;
            for (int i = 0; i < 6 && i < values.Length; i++) v[i] = values[i];
        }

        public static void SlotReset(BlockEntity be, long id, int slot)
        {
            if (be == null) return;
            Dictionary<string, float[]> byKey = SlotsAt(PosKey(be), false);
            if (byKey == null) return;
            byKey.Remove(SlotKey(id, slot));
        }

        public static bool HasSlot(BlockEntity be, long id, int slot)
        {
            return SlotEntry(be, id, slot, false) != null;
        }

        public static bool HasAnySlot(BlockEntity be, long id)
        {
            Dictionary<string, float[]> byKey = SlotsAt(PosKey(be), false);
            if (byKey == null) return false;
            string prefix = id.ToString(CultureInfo.InvariantCulture) + ":";
            foreach (string key in byKey.Keys)
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static string SlotKey(long id, int slot)
        {
            return id.ToString(CultureInfo.InvariantCulture) + ":" + slot.ToString(CultureInfo.InvariantCulture);
        }

        private static float[] SlotEntry(BlockEntity be, long id, int slot, bool create)
        {
            if (be == null || id == 0) return null;
            Dictionary<string, float[]> byKey = SlotsAt(PosKey(be), create);
            if (byKey == null) return null;

            string key = SlotKey(id, slot);
            float[] v = null;
            if (!byKey.TryGetValue(key, out v))
            {
                if (!create) return null;
                v = new float[6];
                byKey[key] = v;
            }
            return v;
        }

        private static Dictionary<string, float[]> SlotsAt(string key, bool create)
        {
            if (key == null) return null;
            Dictionary<string, float[]> byKey = null;
            if (SlotCache.TryGetValue(key, out byKey)) return byKey;
            if (!create) return null;

            byKey = new Dictionary<string, float[]>();
            SlotCache[key] = byKey;
            return byKey;
        }

        /// <summary>
        /// 鼠标指着容器型部件里的哪一格：拿它自己的 GetSlotAt 算，和原版点物品的判定一模一样。
        /// 选中位置本来就已经是 PartPosition，HitPosition 也是这一格内部的坐标，直接喂进去就行。
        /// </summary>
        public static int SlotForPartHit(object part, BlockSelection selection)
        {
            if (part == null || selection == null) return -1;
            BlockEntity ent = PartEntityOf(part);
            if (ent == null) return -1;

            MethodInfo getSlotAt = null;
            try { getSlotAt = AccessTools.Method(ent.GetType(), "GetSlotAt", new[] { typeof(BlockSelection) }); }
            catch { }
            if (getSlotAt == null) return -1;

            BlockSelection local = selection.Clone();
            try
            {
                if (partPositionProp2 != null) local.Position = partPositionProp2.GetValue(part) as BlockPos;
                object block = partBlockProp?.GetValue(part);
                if (block is Block b) local.Block = b;
            }
            catch { }

            ItemSlot slot = null;
            try { slot = getSlotAt.Invoke(ent, new object[] { local }) as ItemSlot; }
            catch { return -1; }
            if (slot == null) return -1;

            try
            {
                IInventory inv = ent is BlockEntityDisplay display
                    ? ((IBlockEntityContainer)display).Inventory
                    : (ent.GetBehavior<BEBehaviorDisplay>()?.Inventory);
                if (inv == null) return -1;
                for (int i = 0; i < inv.Count; i++)
                {
                    if (ReferenceEquals(inv[i], slot)) return i;
                }
            }
            catch { }
            return -1;
        }

        /// <summary>
        /// 容器型部件正在烘焙，并且这一格里我们存过数值：不用它原来的整件循环，
        /// 自己一格一格地克隆网格、套变换、再加进池里，这样只有被调的那一格会动。
        /// 返回 true 表示已经画完了，原来的实现不要再跑。
        /// </summary>
        public static bool DrawPartSlots(BlockEntity be, ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            try
            {
                object part = CurrentPart();
                if (part == null) return false;
                if (!ReferenceEquals(PartEntityOf(part), be)) return false;

                BlockEntity owner = OwnerOf(part);
                long id = IdOfPart(part);
                if (owner == null || id == 0) return false;
                if (!HasAnySlot(owner, id)) return false;
                if (!(be is BlockEntityDisplay display)) return false;

                if (displayMatricesField == null || displayGetMeshMethod == null || partIdProp == null) return false;

                float[][] matrices = displayMatricesField.GetValue(display) as float[][];
                if (matrices == null)
                {
                    try { display.updateMeshes(); }
                    catch { }
                    matrices = displayMatricesField.GetValue(display) as float[][];
                }

                IInventory inv = ((IBlockEntityContainer)display).Inventory;
                if (inv == null) return false;

                int count = display.DisplayedItems;
                for (int i = 0; i < count; i++)
                {
                    ItemSlot slot = inv[i];
                    if (slot == null || slot.Empty) continue;

                    MeshData baseMesh = displayGetMeshMethod.Invoke(display, new object[] { slot }) as MeshData;
                    if (baseMesh == null) continue;

                    MeshData mesh = baseMesh.Clone();
                    if (matrices != null && i < matrices.Length && matrices[i] != null)
                        mesh.MatrixTransform(matrices[i]);

                    float[] pose = SlotEntry(owner, id, i, false);
                    if (pose != null) PlacePose.ApplyMesh(mesh, pose[0], pose[1], pose[2], pose[3], pose[4], pose[5]);

                    mesher.AddMeshData(mesh);
                }

                // 原来最后那句 base.OnTesselation 就是把各个行为再走一遍，这里照着做
                if (be.Behaviors != null)
                {
                    for (int i = 0; i < be.Behaviors.Count; i++)
                    {
                        BlockEntityBehavior behavior = be.Behaviors[i];
                        if (behavior != null) behavior.OnTesselation(mesher, tesselator);
                    }
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>当前正在烘焙的部件（Chisel Unbound 自己的 PartAccess.Current）。</summary>
        public static BlockEntity CurrentPartEntity()
        {
            return PartEntityOf(CurrentPart());
        }

        /// <summary>这块凿刻块上这一件部件是不是容器型（能逐槽位调）。</summary>
        public static bool IsSlotPart(BlockEntity owner, long id)
        {
            return PartSlotCount(owner, id) > 0;
        }

        private static float[] Entry(BlockEntity be, long id, bool create)
        {
            Dictionary<long, float[]> byId = PosesAt(PosKey(be), create);
            if (byId == null) return null;

            float[] v = null;
            if (!byId.TryGetValue(id, out v))
            {
                if (!create) return null;
                v = new float[6];
                byId[id] = v;
            }
            return v;
        }

        private static string PosKey(BlockEntity be)
        {
            BlockPos pos = be?.Pos;
            if (pos == null) return null;
            return PosKey(pos.X, pos.Y, pos.Z);
        }

        private static string PosKey(int x, int y, int z)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}", x, y, z);
        }

        private static Dictionary<long, float[]> PosesAt(string key, bool create)
        {
            if (key == null) return null;
            Dictionary<long, float[]> byId = null;
            if (Cache.TryGetValue(key, out byId)) return byId;
            if (!create) return null;

            byId = new Dictionary<long, float[]>();
            Cache[key] = byId;
            return byId;
        }

        // ---------------- 跟着它自己的方块实体数据存盘 / 同步 ----------------

        /// <summary>它写完自己的 key 之后，再把我们这一份补回同一个树里。</summary>
        private static void ToTreePostfix(object __instance, ITreeAttribute tree)
        {
            try
            {
                if (tree == null || __instance == null) return;

                BlockEntity be = ((BlockEntityBehavior)__instance).Blockentity;
                string posKey = PosKey(be);
                if (posKey == null) return;

                Dictionary<long, float[]> byId = PosesAt(posKey, false);
                Dictionary<string, float[]> bySlot = SlotsAt(posKey, false);

                bool hasPart = byId != null && byId.Count > 0;
                bool hasSlot = bySlot != null && bySlot.Count > 0;
                if (!hasPart && !hasSlot) return;

                ITreeAttribute root = new TreeAttribute();
                ITreeAttribute chisel = new TreeAttribute();
                if (hasPart)
                {
                    foreach (KeyValuePair<long, float[]> kv in byId)
                    {
                        float[] v = kv.Value;
                        if (v == null) continue;
                        if (v[0] == 0f && v[1] == 0f && v[2] == 0f && v[3] == 0f && v[4] == 0f && v[5] == 0f) continue;

                        chisel[kv.Key.ToString(CultureInfo.InvariantCulture)] = PosesToTree(v);
                    }
                }
                if (chisel.Count > 0) root[ChiselKey] = chisel;

                ITreeAttribute slots = new TreeAttribute();
                if (hasSlot)
                {
                    foreach (KeyValuePair<string, float[]> kv in bySlot)
                    {
                        float[] v = kv.Value;
                        if (v == null) continue;
                        if (v[0] == 0f && v[1] == 0f && v[2] == 0f && v[3] == 0f && v[4] == 0f && v[5] == 0f) continue;

                        slots[kv.Key] = PosesToTree(v);
                    }
                }
                if (slots.Count > 0) root[ChiselSlotsKey] = slots;

                tree[RootKey] = root;
            }
            catch { }
        }

        private static ITreeAttribute PosesToTree(float[] v)
        {
            ITreeAttribute part = new TreeAttribute();
            part.SetFloat(PlacePose.KX, v[0]);
            part.SetFloat(PlacePose.KY, v[1]);
            part.SetFloat(PlacePose.KZ, v[2]);
            part.SetFloat(PlacePose.KRX, v[3]);
            part.SetFloat(PlacePose.KRY, v[4]);
            part.SetFloat(PlacePose.KRZ, v[5]);
            return part;
        }

        private static float[] PosesFromTree(ITreeAttribute part)
        {
            float[] v = new float[6];
            v[0] = part.GetFloat(PlacePose.KX, 0f);
            v[1] = part.GetFloat(PlacePose.KY, 0f);
            v[2] = part.GetFloat(PlacePose.KZ, 0f);
            v[3] = part.GetFloat(PlacePose.KRX, 0f);
            v[4] = part.GetFloat(PlacePose.KRY, 0f);
            v[5] = part.GetFloat(PlacePose.KRZ, 0f);
            return v;
        }

        /// <summary>读回我们那一份（服务端读存档、客户端收同步都走这里）。</summary>
        private static void FromTreePostfix(object __instance, ITreeAttribute tree)
        {
            try
            {
                if (tree == null || __instance == null) return;

                BlockEntity be = ((BlockEntityBehavior)__instance).Blockentity;
                string key = PosKey(be);
                if (key == null) return;

                Dictionary<long, float[]> byId = new Dictionary<long, float[]>();
                Dictionary<string, float[]> bySlot = new Dictionary<string, float[]>();
                ITreeAttribute root = tree.GetTreeAttribute(RootKey);

                ITreeAttribute chisel = root?.GetTreeAttribute(ChiselKey);
                if (chisel != null)
                {
                    foreach (KeyValuePair<string, IAttribute> kv in chisel)
                    {
                        long id;
                        if (!long.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) continue;

                        ITreeAttribute part = kv.Value as ITreeAttribute;
                        if (part == null) continue;

                        byId[id] = PosesFromTree(part);
                    }
                }

                ITreeAttribute slots = root?.GetTreeAttribute(ChiselSlotsKey);
                if (slots != null)
                {
                    foreach (KeyValuePair<string, IAttribute> kv in slots)
                    {
                        ITreeAttribute part = kv.Value as ITreeAttribute;
                        if (part == null) continue;
                        bySlot[kv.Key] = PosesFromTree(part);
                    }
                }

                if (byId.Count == 0) Cache.Remove(key);
                else Cache[key] = byId;

                if (bySlot.Count == 0) SlotCache.Remove(key);
                else SlotCache[key] = bySlot;
            }
            catch { }
        }

        // ---------------- 网格：跟着部件的摆放偏移把微调叠上去 ----------------

        private static void TessPrefix(object __instance)
        {
            currentParts = __instance;
            PoolParts = null;

            if (TessLogs < 20)
            {
                TessLogs++;
                LogPartsTable(__instance);
            }
        }

        /// <summary>把这块凿刻块当前的部件清单（编号、偏移、已保存的姿态）打一行出来，排查用。</summary>
        private static void LogPartsTable(object behavior)
        {
            try
            {
                if (behavior == null) return;
                FieldInfo f = PartsFieldOf(behavior.GetType()) ?? partsField;
                Array parts = f?.GetValue(behavior) as Array;
                BlockEntity be = EntityOf(behavior);
                int count = parts?.Length ?? 0;

                string text = "[freeplace] 部件表 " + (be?.Pos?.ToString() ?? "?") + " 共 " + count + ": ";
                if (parts != null)
                {
                    foreach (object part in parts)
                    {
                        if (part == null) continue;
                        Vec3i o = partOffsetProp.GetValue(part) as Vec3i;
                        long id = IdOfPart(part);
                        float[] v = Entry(be, id, false);
                        string blockCode = "?";
                        try
                        {
                            object block = partBlockProp?.GetValue(part);
                            object code = block?.GetType().GetProperty("Code")?.GetValue(block);
                            if (code != null) blockCode = code.ToString();
                        }
                        catch { }
                        string entityType = "?";
                        try
                        {
                            object ent = partEntityProp?.GetValue(part);
                            if (ent != null) entityType = ent.GetType().Name;
                        }
                        catch { }

                        text += "[" + id + " 方块=" + blockCode + " 实体=" + entityType + " 偏移=" + (o == null ? "?" : o.X + "," + o.Y + "," + o.Z) + " 姿态=";
                        if (v == null) text += "无";
                        else text += string.Format(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##},{2:0.##},{3:0.##},{4:0.##},{5:0.##}", v[0], v[1], v[2], v[3], v[4], v[5]);
                        text += "] ";
                    }
                }

                be?.Api?.Logger?.Notification(text);
            }
            catch { }
        }

        private static void TessPostfix()
        {
            currentParts = null;
            PoolParts = null;
        }

        /// <summary>
        /// 每个部件在烘焙前都会 new 一个 PartMeshPool，此刻 PartAccess.Current 就是这一件。
        /// 把 pool 和部件配好对，Move 的时候就不用再猜是哪一件了。
        /// </summary>
        private static void PoolCtorPostfix(object __instance)
        {
            try
            {
                if (__instance == null) return;
                object part = CurrentPart();
                if (part == null) return;

                if (PoolParts == null) PoolParts = new Dictionary<object, object>(16, ReffEq.Instance);
                PoolParts[__instance] = part;
            }
            catch { }
        }

        private sealed class ReffEq : IEqualityComparer<object>
        {
            public static readonly ReffEq Instance = new ReffEq();
            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        /// <summary>
        /// PartMeshPool.Move 里拿到的 mesh 已经是 Clone 过的私有副本（原来是 Tesselator 里共享的默认网格），
        /// 所以在这里原地改是安全的。
        /// </summary>
        private static void MovePostfix(object __instance, ref MeshData __result)
        {
            try
            {
                if (__result == null) return;

                object part = null;
                if (PoolParts != null) PoolParts.TryGetValue(__instance, out part);
                if (part == null) part = CurrentPart();

                BlockEntity owner = OwnerOf(part);
                long id = part == null ? 0L : IdOfPart(part);

                string via = part == null ? "偏移" : "池配对";

                if (id == 0)
                {
                    // 兜底：按偏移反查，但只有“这个偏移上没有第二件”时才敢用，否则会误伤别的部件
                    Vec3i offset = poolOffsetField.GetValue(__instance) as Vec3i;
                    if (offset == null || currentParts == null) return;
                    owner = ((BlockEntityBehavior)currentParts).Blockentity;
                    id = FindUniqueIdAt(currentParts, offset);
                }
                if (id == 0 || owner == null) return;

                float[] v = Entry(owner, id, false);
                if (v == null) return;

                PlacePose.ApplyMesh(__result, v[0], v[1], v[2], v[3], v[4], v[5]);

                if (MoveLogs < 40)
                {
                    MoveLogs++;
                    Vec3i off = (CurrentPart() != null ? partOffsetProp.GetValue(CurrentPart()) : null) as Vec3i;
                    owner.Api?.Logger?.Notification(string.Format(
                        "[freeplace] 应用网格 id={0} 来源={1} 偏移={2} 顶点={3} 位移 {4:0.###},{5:0.###},{6:0.###} 旋转 {7:0.###},{8:0.###},{9:0.###}",
                        id, via, off == null ? "?" : string.Format("{0},{1},{2}", off.X, off.Y, off.Z),
                        __result.VerticesCount, v[0], v[1], v[2], v[3], v[4], v[5]));
                }
            }
            catch { }
        }

        /// <summary>ChiselUnbound 在烘焙部件时用 PartAccess.Enter 圈定了“当前部件”，直接读它最准。</summary>
        private static object CurrentPart()
        {
            if (partAccessCurrentField == null) return null;
            try { return partAccessCurrentField.GetValue(null); }
            catch { return null; }
        }

        private static BlockEntity OwnerOf(object part)
        {
            if (part == null) return null;
            try
            {
                if (partOwnerProp != null)
                {
                    object behavior = partOwnerProp.GetValue(part);
                    if (behavior is BlockEntityBehavior beb) return beb.Blockentity;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 按偏移反查部件编号，但只有“这个偏移上只有一件”时才返回。
        /// 多件共用同一个偏移（比如都贴在同一个面上）时必须返回 0，否则会把别人的位移套到自己身上。
        /// </summary>
        private static long FindUniqueIdAt(object behavior, Vec3i offset)
        {
            FieldInfo f = PartsFieldOf(behavior.GetType()) ?? partsField;
            Array parts = f?.GetValue(behavior) as Array;
            if (parts == null) return 0;

            long only = 0;
            foreach (object part in parts)
            {
                if (part == null) continue;
                Vec3i o = partOffsetProp.GetValue(part) as Vec3i;
                if (o == null) continue;
                if (o.X != offset.X || o.Y != offset.Y || o.Z != offset.Z) continue;

                long id = (long)(partIdProp.GetValue(part) ?? 0L);
                if (only != 0 && only != id) return 0;
                only = id;
            }
            return only;
        }
    }
}
