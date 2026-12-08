using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace FreePlace
{
    /// <summary>客户端 → 服务端：某个轴加减一点。</summary>
    [ProtoBuf.ProtoContract]
    public class PoseDeltaMessage : INetworkMessage
    {
        [ProtoBuf.ProtoMember(1)] public int Kind { get; set; }
        [ProtoBuf.ProtoMember(2)] public int Axis { get; set; }
        [ProtoBuf.ProtoMember(3)] public float Delta { get; set; }
        [ProtoBuf.ProtoMember(4)] public int Bx { get; set; }
        [ProtoBuf.ProtoMember(5)] public int By { get; set; }
        [ProtoBuf.ProtoMember(6)] public int Bz { get; set; }
        [ProtoBuf.ProtoMember(7)] public int SelIndex { get; set; }
        [ProtoBuf.ProtoMember(9)] public string SlotId { get; set; }
    }

    /// <summary>客户端 → 服务端：这一件物品的这套微调全部删掉。</summary>
    [ProtoBuf.ProtoContract]
    public class PoseResetMessage : INetworkMessage
    {
        [ProtoBuf.ProtoMember(1)] public int Kind { get; set; }
        [ProtoBuf.ProtoMember(2)] public int Bx { get; set; }
        [ProtoBuf.ProtoMember(3)] public int By { get; set; }
        [ProtoBuf.ProtoMember(4)] public int Bz { get; set; }
        [ProtoBuf.ProtoMember(5)] public int SelIndex { get; set; }
        [ProtoBuf.ProtoMember(9)] public string SlotId { get; set; }
    }

    /// <summary>服务端 → 客户端：这件物品这个轴已经是这个值了（或者已恢复默认），请重画。</summary>
    [ProtoBuf.ProtoContract]
    public class PoseRefreshMessage : INetworkMessage
    {
        [ProtoBuf.ProtoMember(1)] public int Kind { get; set; }
        [ProtoBuf.ProtoMember(2)] public int Axis { get; set; }
        [ProtoBuf.ProtoMember(3)] public float Value { get; set; }
        [ProtoBuf.ProtoMember(4)] public int Bx { get; set; }
        [ProtoBuf.ProtoMember(5)] public int By { get; set; }
        [ProtoBuf.ProtoMember(6)] public int Bz { get; set; }
        [ProtoBuf.ProtoMember(7)] public int SelIndex { get; set; }
        /// <summary>0 = 设某个轴的值，1 = 这套已整份恢复默认，2 = 请求客户端开窗。</summary>
        [ProtoBuf.ProtoMember(8)] public int Reset { get; set; }
        [ProtoBuf.ProtoMember(9)] public string SlotId { get; set; }
    }

    /// <summary>客户端 → 服务端：复制这一件的坐标，或者把剪贴板里的坐标粘到这一件上。</summary>
    [ProtoBuf.ProtoContract]
    public class PoseClipMessage : INetworkMessage
    {
        [ProtoBuf.ProtoMember(1)] public int Kind { get; set; }
        [ProtoBuf.ProtoMember(2)] public int Bx { get; set; }
        [ProtoBuf.ProtoMember(3)] public int By { get; set; }
        [ProtoBuf.ProtoMember(4)] public int Bz { get; set; }
        [ProtoBuf.ProtoMember(5)] public int SelIndex { get; set; }
        [ProtoBuf.ProtoMember(9)] public string SlotId { get; set; }
        /// <summary>true = 粘贴，false = 复制。</summary>
        [ProtoBuf.ProtoMember(10)] public bool Paste { get; set; }
    }

    /// <summary>服务端 → 客户端：剪贴板的六个轴值（或者只告诉客户端"粘好了/没东西可粘"）。</summary>
    [ProtoBuf.ProtoContract]
    public class PoseApplyMessage : INetworkMessage
    {
        [ProtoBuf.ProtoMember(1)] public int Kind { get; set; }
        [ProtoBuf.ProtoMember(2)] public float X { get; set; }
        [ProtoBuf.ProtoMember(3)] public float Y { get; set; }
        [ProtoBuf.ProtoMember(4)] public float Z { get; set; }
        [ProtoBuf.ProtoMember(5)] public float RX { get; set; }
        [ProtoBuf.ProtoMember(6)] public float RY { get; set; }
        [ProtoBuf.ProtoMember(7)] public float RZ { get; set; }
        [ProtoBuf.ProtoMember(8)] public int Bx { get; set; }
        [ProtoBuf.ProtoMember(9)] public int By { get; set; }
        [ProtoBuf.ProtoMember(10)] public int Bz { get; set; }
        [ProtoBuf.ProtoMember(11)] public int SelIndex { get; set; }
        [ProtoBuf.ProtoMember(12)] public string SlotId { get; set; }
        /// <summary>0 = 粘贴成功（带上六个值），1 = 剪贴板还是空的，2 = 复制成功。</summary>
        [ProtoBuf.ProtoMember(13)] public int Code { get; set; }
    }

    public class PlaceModSystem : ModSystem
    {
        public const string ChannelName = "freeplace";

        internal static ICoreServerAPI ServerApi;

        private bool patched;

        /// <summary>真正把 Harmony 补丁装上去，客户端服务端都跑一次。</summary>
        public override void Start(ICoreAPI api)
        {
            if (patched) return;
            patched = true;
            try
            {
                Harmony harmony = new Harmony("setcor.freeplace");
                harmony.PatchAll();
                api.Logger.Notification("[freeplace] harmony patches applied");

                // Chisel Unbound 在场才挂它那几条，没装就什么都不做
                ChiselCompat.Hook(api, harmony);
            }
            catch (Exception e)
            {
                api.Logger.Error("[freeplace] harmony patch failed: " + e);
            }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            ServerApi = api;

            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType(typeof(PoseDeltaMessage))
                .RegisterMessageType(typeof(PoseResetMessage))
                .RegisterMessageType(typeof(PoseRefreshMessage))
                .RegisterMessageType(typeof(PoseClipMessage))
                .RegisterMessageType(typeof(PoseApplyMessage))
                .SetMessageHandler<PoseDeltaMessage>(OnDelta)
                .SetMessageHandler<PoseResetMessage>(OnResetRequest)
                .SetMessageHandler<PoseClipMessage>(OnClip);

            api.ChatCommands.Create("freeplace")
                .WithDescription(Loc.L("cmd-desc"))
                .WithAdditionalInformation(Loc.L("cmd-desc-info"))
                .RequiresPrivilege(Privilege.chat)
                .BeginSubCommand("reset")
                    .WithDescription(Loc.L("cmd-reset-desc"))
                    .RequiresPlayer()
                    .HandleWith(OnResetCommand)
                .EndSubCommand()
                .BeginSubCommand("ui")
                    .WithDescription(Loc.L("cmd-ui-desc"))
                    .RequiresPlayer()
                    .HandleWith(OnUiCommand)
                .EndSubCommand()
                .HandleWith(OnStatus);
        }

        public override void StartClientSide(Vintagestory.API.Client.ICoreClientAPI api)
        {
            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType(typeof(PoseDeltaMessage))
                .RegisterMessageType(typeof(PoseResetMessage))
                .RegisterMessageType(typeof(PoseRefreshMessage))
                .RegisterMessageType(typeof(PoseClipMessage))
                .RegisterMessageType(typeof(PoseApplyMessage))
                .SetMessageHandler<PoseRefreshMessage>(msg => PlaceClient.OnRefresh(api, msg))
                .SetMessageHandler<PoseApplyMessage>(msg => PlaceClient.OnApply(api, msg));

            PlaceClient.Hook(api);
        }

        /// <summary>眼睛到这块方块选区盒的距离是否在交互范围内，并核对维度。</summary>
        private static bool InReach(IServerPlayer player, BlockPos pos, IBlockAccessor blocks)
        {
            if (player?.Entity == null || pos == null) return false;
            if (player.Entity.Pos.Dimension != pos.dimension) return false;

            double reach = player.WorldData.PickingRange + 0.25;
            Vec3d eye = player.Entity.Pos.XYZ.Add(player.Entity.LocalEyePos).Sub(pos.X, pos.InternalY, pos.Z);

            Cuboidf[] boxes = blocks.GetBlock(pos)?.GetSelectionBoxes(blocks, pos);
            if (boxes == null || boxes.Length == 0) return eye.Length() < reach;

            foreach (Cuboidf box in boxes)
            {
                if (box.ShortestDistanceFrom((float)eye.X, (float)eye.Y, (float)eye.Z) <= reach) return true;
            }
            return false;
        }

        /// <summary>返回语言包里的错误键；允许操作时返回 null。</summary>
        private static string AccessError(IServerPlayer player, BlockPos pos)
        {
            IWorldAccessor world = ServerApi?.World;
            if (world?.BlockAccessor == null || player?.Entity == null || player.WorldData == null) return "err-no-target";
            if (!InReach(player, pos, world.BlockAccessor)) return "err-out-of-reach";
            if (world.Claims?.TestAccess(player, pos, EnumBlockAccessFlags.Use) != EnumWorldAccessResponse.Granted) return "err-no-access";
            return null;
        }

        private static bool AllowOrNotify(IServerPlayer player, BlockPos pos)
        {
            string error = AccessError(player, pos);
            if (error == null) return true;
            player?.SendIngameError("freeplace-target", Lang.GetL(player.LanguageCode, "freeplace:" + error));
            return false;
        }

        private static BlockEntity GetPacketTarget(IServerPlayer player, BlockPos pos, PoseTarget kind)
        {
            if (!AllowOrNotify(player, pos)) return null;

            BlockEntity be = ServerApi.World.BlockAccessor.GetBlockEntity(pos);
            return PlacePose.TargetOf(be) == kind ? be : null;
        }

        private static void OnDelta(IServerPlayer player, PoseDeltaMessage msg)
        {
            if (player == null || ServerApi?.World?.BlockAccessor == null) return;

            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);

            // 凿刻块里的部件（Chisel Unbound），数值由我们自己按方块实体 + 部件编号存
            if (msg.Kind == (int)PoseTarget.Part)
            {
                if (!AllowOrNotify(player, pos)) return;

                long partId;
                bool parsed = long.TryParse(msg.SlotId, out partId);
                BlockEntity owner = parsed ? PartOwnerAt(pos, partId) : null;
                ServerApi.Logger?.Notification(string.Format(
                    "[freeplace] 部件轴改动 pos={0},{1},{2} 槽ID={3} 解析={4} 主人={5} 槽位={6} 轴={7} 增量={8:0.###}",
                    msg.Bx, msg.By, msg.Bz, msg.SlotId, parsed,
                    owner == null ? "无" : owner.GetType().Name + "@" + owner.Pos, msg.SelIndex, msg.Axis, msg.Delta));
                if (owner == null) return;

                bool slotMode = ChiselCompat.IsSlotMode(owner, partId, msg.SelIndex);
                float oldValue = slotMode
                    ? ChiselCompat.SlotGetAll(owner, partId, msg.SelIndex)[msg.Axis]
                    : ChiselCompat.Get(owner, partId, msg.Axis);
                float newValue = oldValue + msg.Delta;

                if (slotMode) ChiselCompat.SlotSet(owner, partId, msg.SelIndex, msg.Axis, newValue);
                else ChiselCompat.Set(owner, partId, msg.Axis, newValue);
                owner.MarkDirty(true, null);

                SendRefresh(player, PoseTarget.Part, msg.Axis, newValue, owner.Pos.X, owner.Pos.InternalY, owner.Pos.Z, msg.SelIndex, msg.SlotId, 0);
                return;
            }

            PoseTarget kind = (PoseTarget)msg.Kind;
            BlockEntity be = GetPacketTarget(player, pos, kind);
            if (be == null) return;

            ItemSlot slot = PlacePose.ResolveSlot(be, msg.SelIndex, msg.SlotId);
            if (slot?.Itemstack == null) return;

            float cur = PlacePose.Get(slot.Itemstack, kind, msg.Axis);
            float next = cur + msg.Delta;
            PlacePose.SetAxis(slot.Itemstack, kind, msg.Axis, next);
            slot.MarkDirty();
            be.MarkDirty();

            ServerApi.Network.GetChannel(ChannelName).SendPacket(new PoseRefreshMessage
            {
                Kind = (int)kind,
                Axis = msg.Axis,
                Value = next,
                Bx = be.Pos.X, By = be.Pos.InternalY, Bz = be.Pos.Z,
                SelIndex = msg.SelIndex,
                SlotId = msg.SlotId,
                Reset = 0
            }, player);
        }

        private static void OnResetRequest(IServerPlayer player, PoseResetMessage msg)
        {
            if (player == null || ServerApi?.World?.BlockAccessor == null) return;

            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);

            if (msg.Kind == (int)PoseTarget.Part)
            {
                if (!AllowOrNotify(player, pos)) return;

                long partId;
                if (!long.TryParse(msg.SlotId, out partId)) return;
                BlockEntity owner = PartOwnerAt(pos, partId);
                if (owner == null) return;

                if (ChiselCompat.IsSlotMode(owner, partId, msg.SelIndex)) ChiselCompat.SlotReset(owner, partId, msg.SelIndex);
                else ChiselCompat.Reset(owner, partId);
                owner.MarkDirty(true, null);
                SendRefresh(player, PoseTarget.Part, 0, 0f, owner.Pos.X, owner.Pos.InternalY, owner.Pos.Z, msg.SelIndex, msg.SlotId, 1);
                return;
            }

            PoseTarget kind = (PoseTarget)msg.Kind;
            BlockEntity be = GetPacketTarget(player, pos, kind);
            if (be == null) return;

            ItemSlot slot = PlacePose.ResolveSlot(be, msg.SelIndex, msg.SlotId);
            if (slot?.Itemstack != null) DoReset(player, be, kind, slot, msg.SelIndex, msg.SlotId);
        }

        private static void DoReset(IServerPlayer player, BlockEntity be, PoseTarget kind, ItemSlot slot, int selIndex, string slotId)
        {
            PlacePose.ResetTarget(slot.Itemstack, kind);
            slot.MarkDirty();
            be.MarkDirty();

            ServerApi.Network.GetChannel(ChannelName).SendPacket(new PoseRefreshMessage
            {
                Kind = (int)kind,
                Axis = 0,
                Value = 0f,
                Bx = be.Pos.X, By = be.Pos.InternalY, Bz = be.Pos.Z,
                SelIndex = selIndex,
                SlotId = slotId,
                Reset = 1
            }, player);
        }

        private static TextCommandResult OnResetCommand(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            BlockSelection sel = player?.CurrentBlockSelection;
            if (sel?.Position == null) return TextCommandResult.Error(Loc.L("err-no-target"));

            BlockPos ownPos = new BlockPos(sel.Position.X, sel.Position.Y, sel.Position.Z, sel.Position.dimension);
            string error = AccessError(player, ownPos);
            if (error != null) return TextCommandResult.Error(Lang.GetL(player.LanguageCode, "freeplace:" + error));

            BlockEntity be = ServerApi.World.BlockAccessor.GetBlockEntity(ownPos);

            long partId;
            if (ChiselCompat.Available && ChiselCompat.TryParsePartId(sel.SelectionBoxId, out partId))
            {
                BlockEntity owner = PartOwnerAt(ownPos, partId);
                if (owner == null) return TextCommandResult.Error(Loc.L("err-no-item"));

                ChiselCompat.Reset(owner, partId);
                owner.MarkDirty(true, null);
                SendRefresh(player, PoseTarget.Part, 0, 0f, owner.Pos.X, owner.Pos.InternalY, owner.Pos.Z, sel.SelectionBoxIndex, partId.ToString(), 1);
                return TextCommandResult.Success(Loc.L("msg-reset"));            }

            PoseTarget? t = PlacePose.TargetOf(be);
            if (t == null) return TextCommandResult.Error(Loc.L("err-no-target"));

            string slotId;
            int slotIndex;
            ItemSlot slot = PlacePose.SlotForSelection(be, sel, out slotIndex, out slotId);
            if (slot?.Itemstack == null) return TextCommandResult.Error(Loc.L("err-no-item"));

            DoReset(player, be, t.Value, slot, slotIndex, slotId);
            return TextCommandResult.Success(Loc.L("msg-reset"));
        }

        private static TextCommandResult OnUiCommand(TextCommandCallingArgs args)
        {
            IServerPlayer player = args.Caller.Player as IServerPlayer;
            if (player == null) return TextCommandResult.Error(Loc.L("err-no-target"));

            ServerApi.Network.GetChannel(ChannelName).SendPacket(new PoseRefreshMessage
            {
                Kind = -1,
                Reset = 2
            }, player);
            return TextCommandResult.Success(Loc.L("msg-ui-opened"));
        }

        /// <summary>服务端给每个玩家存的坐标剪贴板：key = 玩家 UID，值 = x,y,z,rx,ry,rz。</summary>
        private static readonly System.Collections.Generic.Dictionary<string, float[]> Clip = new System.Collections.Generic.Dictionary<string, float[]>();

        private static void OnClip(IServerPlayer player, PoseClipMessage msg)
        {
            if (player == null || ServerApi?.World?.BlockAccessor == null) return;

            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);

            if (msg.Kind == (int)PoseTarget.Part)
            {
                if (!AllowOrNotify(player, pos)) return;

                long partId;
                if (!long.TryParse(msg.SlotId, out partId)) return;
                BlockEntity owner = PartOwnerAt(pos, partId);
                if (owner == null) return;

                string partUid = player.PlayerUID;
                bool slotMode = ChiselCompat.IsSlotMode(owner, partId, msg.SelIndex);
                if (!msg.Paste)
                {
                    float[] copy = slotMode
                        ? ChiselCompat.SlotGetAll(owner, partId, msg.SelIndex)
                        : ChiselCompat.GetAll(owner, partId);
                    Clip[partUid] = copy;
                    SendApply(player, 2, PoseTarget.Part, copy, owner.Pos.X, owner.Pos.InternalY, owner.Pos.Z, msg.SelIndex, msg.SlotId);
                    return;
                }

                float[] source;
                if (!Clip.TryGetValue(partUid, out source) || source == null)
                {
                    SendApply(player, 1, PoseTarget.Part, null, owner.Pos.X, owner.Pos.InternalY, owner.Pos.Z, msg.SelIndex, msg.SlotId);
                    return;
                }

                if (slotMode) ChiselCompat.SlotSetAll(owner, partId, msg.SelIndex, source);
                else ChiselCompat.SetAll(owner, partId, source);
                owner.MarkDirty(true, null);
                SendApply(player, 0, PoseTarget.Part, source, owner.Pos.X, owner.Pos.InternalY, owner.Pos.Z, msg.SelIndex, msg.SlotId);
                return;
            }

            PoseTarget kind = (PoseTarget)msg.Kind;
            BlockEntity be = GetPacketTarget(player, pos, kind);
            if (be == null) return;

            ItemSlot slot = PlacePose.ResolveSlot(be, msg.SelIndex, msg.SlotId);
            if (slot?.Itemstack == null) return;

            string uid = player.PlayerUID;

            if (!msg.Paste)
            {
                float[] v = new float[6];
                for (int i = 0; i < 6; i++) v[i] = PlacePose.Get(slot.Itemstack, kind, i);
                Clip[uid] = v;
                SendApply(player, 2, kind, v, msg.Bx, msg.By, msg.Bz, msg.SelIndex, msg.SlotId);
                return;
            }

            float[] src;
            if (!Clip.TryGetValue(uid, out src) || src == null)
            {
                SendApply(player, 1, kind, null, msg.Bx, msg.By, msg.Bz, msg.SelIndex, msg.SlotId);
                return;
            }

            for (int i = 0; i < 6; i++) PlacePose.SetAxis(slot.Itemstack, kind, i, src[i]);
            slot.MarkDirty();
            be.MarkDirty();

            SendApply(player, 0, kind, src, msg.Bx, msg.By, msg.Bz, msg.SelIndex, msg.SlotId);
        }

        private static void SendApply(IServerPlayer player, int code, PoseTarget kind, float[] v, int bx, int by, int bz, int selIndex, string slotId)
        {
            PoseApplyMessage m = new PoseApplyMessage
            {
                Kind = (int)kind,
                Bx = bx, By = by, Bz = bz,
                SelIndex = selIndex,
                SlotId = slotId,
                Code = code
            };
            if (v != null && v.Length >= 6)
            {
                m.X = v[0]; m.Y = v[1]; m.Z = v[2];
                m.RX = v[3]; m.RY = v[4]; m.RZ = v[5];
            }
            ServerApi.Network.GetChannel(ChannelName).SendPacket(m, player);
        }

        /// <summary>
        /// 这块凿刻块里这一号部件的“主人”实体。用 Chisel Unbound 自己的解析器找，避免按坐标
        /// GetBlockEntity 拿到虚拟实体（展示格子之类）。
        /// </summary>
        private static BlockEntity PartOwnerAt(BlockPos pos, long partId)
        {
            if (pos == null || partId == 0) return null;

            BlockPos plain = new BlockPos(pos.X, pos.Y, pos.Z, pos.dimension);
            object behavior = ChiselCompat.PartsBehaviorAt(ServerApi.World.BlockAccessor, plain);
            if (behavior == null)
            {
                BlockEntity raw = ServerApi.World.BlockAccessor.GetBlockEntity(plain);
                behavior = ChiselCompat.BehaviorOf(raw);
            }
            if (behavior == null) return null;
            if (ChiselCompat.FindPart(behavior, partId) == null) return null;
            return ChiselCompat.EntityOf(behavior);
        }

        /// <summary>把服务端算好的值回传给客户端，客户端照着改本地一份并重画。</summary>
        private static void SendRefresh(IServerPlayer player, PoseTarget kind, int axis, float value,
            int bx, int by, int bz, int selIndex, string slotId, int reset)
        {
            ServerApi.Network.GetChannel(ChannelName).SendPacket(new PoseRefreshMessage
            {
                Kind = (int)kind,
                Axis = axis,
                Value = value,
                Bx = bx, By = by, Bz = bz,
                SelIndex = selIndex,
                SlotId = slotId,
                Reset = reset
            }, player);
        }

        private TextCommandResult OnStatus(TextCommandCallingArgs args)
        {
            return TextCommandResult.Success(Loc.L("status-line", Mod.Info.Version));
        }
    }
}
