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
                .SetMessageHandler<PoseDeltaMessage>(OnDelta)
                .SetMessageHandler<PoseResetMessage>(OnResetRequest);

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
                .SetMessageHandler<PoseRefreshMessage>(msg => PlaceClient.OnRefresh(api, msg));

            PlaceClient.Hook(api);
        }

        private static void OnDelta(IServerPlayer player, PoseDeltaMessage msg)
        {
            if (player == null || ServerApi?.World?.BlockAccessor == null) return;

            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);
            BlockEntity be = ServerApi.World.BlockAccessor.GetBlockEntity(pos);
            PoseTarget? t = PlacePose.TargetOf(be);
            if (t == null || (int)t.Value != msg.Kind) return;

            ItemSlot slot = PlacePose.ResolveSlot(be, msg.SelIndex, msg.SlotId);
            if (slot?.Itemstack == null) return;

            PoseTarget kind = t.Value;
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
            if (player == null || ServerApi?.World?.BlockAccessor == null) return;

            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);
            BlockEntity be = ServerApi.World.BlockAccessor.GetBlockEntity(pos);
            PoseTarget? t = PlacePose.TargetOf(be);
            if (t == null || (int)t.Value != msg.Kind) return;

            DoReset(player, be, t.Value, msg.Bx, msg.By, msg.Bz, msg.SelIndex, msg.SlotId);
        }

        private static void DoReset(IServerPlayer player, BlockEntity be, PoseTarget kind, int bx, int by, int bz, int selIndex, string slotId)
        {
            ItemSlot slot = PlacePose.ResolveSlot(be, selIndex, slotId);
            if (slot?.Itemstack == null) return;

            PlacePose.ResetTarget(slot.Itemstack, kind);
            slot.MarkDirty();
            be.MarkDirty();

            ServerApi.Network.GetChannel(ChannelName).SendPacket(new PoseRefreshMessage
            {
                Kind = (int)kind,
                Axis = 0,
                Value = 0f,
                Bx = bx, By = by, Bz = bz,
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

            BlockEntity be = ServerApi.World.BlockAccessor.GetBlockEntity(sel.Position);
            PoseTarget? t = PlacePose.TargetOf(be);
            if (t == null) return TextCommandResult.Error(Loc.L("err-no-target"));

            string slotId;
            int slotIndex;
            ItemSlot slot = PlacePose.SlotForSelection(be, sel, out slotIndex, out slotId);
            if (slot?.Itemstack == null) return TextCommandResult.Error(Loc.L("err-no-item"));

            DoReset(player, be, t.Value, sel.Position.X, sel.Position.Y, sel.Position.Z, slotIndex, slotId);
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

        private TextCommandResult OnStatus(TextCommandCallingArgs args)
        {
            return TextCommandResult.Success(Loc.L("status-line", Mod.Info.Version));
        }
    }
}
