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
    /// <summary>客户端发送单轴增量。服务端将它加到自己保存的当前值上。</summary>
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

    /// <summary>客户端请求清除目标槽位物品在当前摆放类型下的参数。</summary>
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

    /// <summary>服务端通知客户端同步单轴绝对值、恢复默认或打开调整窗口。</summary>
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
        /// <summary>0 同步 <see cref="Axis"/> 的绝对值，1 清除当前摆放参数，2 请求客户端打开窗口。</summary>
        [ProtoBuf.ProtoMember(8)] public int Reset { get; set; }
        [ProtoBuf.ProtoMember(9)] public string SlotId { get; set; }
    }

    /// <summary>客户端请求通过玩家的服务端剪贴板复制或粘贴六项摆放参数。</summary>
    [ProtoBuf.ProtoContract]
    public class PoseClipMessage : INetworkMessage
    {
        [ProtoBuf.ProtoMember(1)] public int Kind { get; set; }
        [ProtoBuf.ProtoMember(2)] public int Bx { get; set; }
        [ProtoBuf.ProtoMember(3)] public int By { get; set; }
        [ProtoBuf.ProtoMember(4)] public int Bz { get; set; }
        [ProtoBuf.ProtoMember(5)] public int SelIndex { get; set; }
        [ProtoBuf.ProtoMember(9)] public string SlotId { get; set; }
        /// <summary>为 <see langword="true"/> 时写入目标物品，为 <see langword="false"/> 时读取目标物品。</summary>
        [ProtoBuf.ProtoMember(10)] public bool Paste { get; set; }
    }

    /// <summary>服务端返回剪贴板操作结果，粘贴成功时客户端同步全部六项参数。</summary>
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
        /// <summary>0 表示粘贴成功，1 表示剪贴板为空，2 表示复制成功。</summary>
        [ProtoBuf.ProtoMember(13)] public int Code { get; set; }
    }

    public class PlaceModSystem : ModSystem
    {
        public const string ChannelName = "freeplace";

        internal static ICoreServerAPI ServerApi;

        private bool patched;

        public override void Start(ICoreAPI api)
        {
            if (patched) return;
            patched = true;
            try
            {
                new Harmony("setcor.freeplace").PatchAll();
                api.Logger.Notification("[freeplace] harmony patches applied");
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

        private static bool InReach(IServerPlayer player, BlockPos pos, IBlockAccessor blocks)
        {
            if (player.Entity.Pos.Dimension != pos.dimension) return false;

            // 两版游戏的距离 API 签名不同，均按眼睛到选区盒的最近距离计算，并留出 0.25 格余量。
            double reach = player.WorldData.PickingRange + 0.25f;
            Vec3d eye = player.Entity.Pos.XYZ.Add(player.Entity.LocalEyePos).Sub(pos.X, pos.InternalY, pos.Z);
            Cuboidf[] boxes = blocks.GetBlock(pos)?.GetSelectionBoxes(blocks, pos);
            if (boxes == null || boxes.Length == 0) return eye.Length() < reach;

            foreach (Cuboidf box in boxes)
            {
                if (box.ShortestDistanceFrom((float)eye.X, (float)eye.Y, (float)eye.Z) <= reach) return true;
            }
            return false;
        }

        private static string AccessError(IServerPlayer player, BlockPos pos)
        {
            IWorldAccessor world = ServerApi?.World;
            if (world?.BlockAccessor == null || player?.Entity == null || player.WorldData == null) return "err-no-target";
            if (!InReach(player, pos, world.BlockAccessor)) return "err-out-of-reach";
            if (world.Claims?.TestAccess(player, pos, EnumBlockAccessFlags.Use) != EnumWorldAccessResponse.Granted) return "err-no-access";
            return null;
        }

        private static BlockEntity GetPacketTarget(IServerPlayer player, BlockPos pos, PoseTarget kind)
        {
            string error = AccessError(player, pos);
            if (error != null)
            {
                player?.SendIngameError("freeplace-target", Lang.GetL(player.LanguageCode, "freeplace:" + error));
                return null;
            }

            BlockEntity be = ServerApi.World.BlockAccessor.GetBlockEntity(pos);
            return PlacePose.TargetOf(be) == kind ? be : null;
        }

        private static void OnDelta(IServerPlayer player, PoseDeltaMessage msg)
        {
            PoseTarget kind = (PoseTarget)msg.Kind;
            BlockEntity be = GetPacketTarget(player, new BlockPos(msg.Bx, msg.By, msg.Bz), kind);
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
                Bx = msg.Bx, By = msg.By, Bz = msg.Bz,
                SelIndex = msg.SelIndex,
                SlotId = msg.SlotId,
                Reset = 0
            }, player);
        }

        private static void OnResetRequest(IServerPlayer player, PoseResetMessage msg)
        {
            PoseTarget kind = (PoseTarget)msg.Kind;
            BlockEntity be = GetPacketTarget(player, new BlockPos(msg.Bx, msg.By, msg.Bz), kind);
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

            string error = AccessError(player, sel.Position);
            if (error != null) return TextCommandResult.Error(Lang.GetL(player.LanguageCode, "freeplace:" + error));

            BlockEntity be = ServerApi.World.BlockAccessor.GetBlockEntity(sel.Position);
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

        // 每位玩家的剪贴板保存在服务端内存，数组顺序与 FreePlaceApi.Read 一致。
        private static readonly System.Collections.Generic.Dictionary<string, float[]> Clip = new System.Collections.Generic.Dictionary<string, float[]>();

        private static void OnClip(IServerPlayer player, PoseClipMessage msg)
        {
            PoseTarget kind = (PoseTarget)msg.Kind;
            BlockEntity be = GetPacketTarget(player, new BlockPos(msg.Bx, msg.By, msg.Bz), kind);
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

        private TextCommandResult OnStatus(TextCommandCallingArgs args)
        {
            return TextCommandResult.Success(Loc.L("status-line", Mod.Info.Version));
        }
    }
}
