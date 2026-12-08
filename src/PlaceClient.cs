using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace FreePlace
{
    /// <summary>客户端本地设置，存在 ModConfig 目录，改热键和步进都不用重新打包。</summary>
    public class FreePlaceClientConfig
    {
        public const string DefaultHotkey = "BracketLeft";

        /// <summary>打开窗口的热键，默认左方括号 [ 。填 GlKeys 里的键名，比如 BracketLeft / BracketRight / J / K。</summary>
        public string Hotkey { get; set; } = DefaultHotkey;

        /// <summary>位移每按一次走多少格，默认 0.02。</summary>
        public float MoveStep { get; set; } = 0.02f;

        /// <summary>旋转每按一次转多少度，默认 1 度（0.02 度肉眼看不出来）。</summary>
        public float RotStep { get; set; } = 1f;
    }

    /// <summary>
    /// 按下就生效的按钮。原版按钮是"松开时"才触发 onClick，
    /// 想要按住连发必须在按下那一刻就开始。
    /// </summary>
    public class RepeatButton : GuiElementTextButton
    {
        private readonly Action onPress;

        public RepeatButton(ICoreClientAPI capi, string text, CairoFont font, ElementBounds bounds, Action onPress)
            : base(capi, text, font, font, () => true, bounds, EnumButtonStyle.Normal)
        {
            this.onPress = onPress;
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            base.OnMouseDownOnElement(api, args);
            try { onPress?.Invoke(); } catch { }
        }
    }

    /// <summary>
    /// 摆放微调窗口：X / Y / Z 位移和 RX / RY / RZ 旋转各一对 ± 按钮，
    /// 步进从配置文件读（位移 0.02 格、旋转 1 度）；按住按钮会连续发（先等 0.32 秒，之后每 40 毫秒一次）。
    /// 另外有"恢复默认"和"关闭"。每次点击只改"正看着的这一个物品"。
    /// </summary>
    public class GuiDialogPlacePose : GuiDialog
    {
        private readonly PoseTarget kind;
        private readonly BlockPos pos;
        private readonly int selIndex;
        private readonly string slotId;

        private long tickId = -1;
        private int repeatAxis = -2;
        private float repeatDir;
        private long repeatStart;
        private long lastRepeat;

        public override string ToggleKeyCombinationCode => null;

        public GuiDialogPlacePose(ICoreClientAPI capi, PoseTarget kind, BlockPos pos, int selIndex, string slotId) : base(capi)
        {
            this.kind = kind;
            this.pos = pos;
            this.selIndex = selIndex;
            this.slotId = slotId;

            ElementBounds bgBounds = ElementStdBounds.DialogBackground()
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            CairoFont font = CairoFont.WhiteSmallText();

            // 英文比中文长，一行放不下会自动折行，折成几行要把下面的控件整体下移，
            // 否则第二行说明会叠在折行出来的文字上。所以先量宽度，按行数算高度，不写死坐标。
            string hint1 = Loc.L("ui-hint-1", Num(PlacePose.StepFor(0)), Num(PlacePose.StepFor(3)));
            string hint2 = Loc.L("ui-hint-2");

            const float hintWidth = 340f;
            float hint1Lines = 1f;
            try { hint1Lines = Math.Max(1f, (float)Math.Ceiling(font.GetTextExtents(hint1).Width / hintWidth)); }
            catch { }

            float hint1Height = hint1Lines * 20f;
            float hint2Y = 26f + hint1Height;
            float rowsY = hint2Y + 20f + 12f;

            GuiComposer compo = capi.Gui.CreateCompo("freeplacepose", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(bgBounds, true, 5, 0.75f)
                .AddDialogTitleBar(Title(), OnTitleBarCloseClicked)
                .BeginChildElements(bgBounds)
                .AddStaticText(hint1, font, ElementBounds.Fixed(0, 26, hintWidth, hint1Height))
                .AddStaticText(hint2, font, ElementBounds.Fixed(0, hint2Y, hintWidth, 20));

            // 左列 X/Y/Z 位移，右列 RX/RY/RZ 旋转，两边各三行
            for (int i = 0; i < 6; i++)
            {
                int axis = i;
                float baseX = axis >= 3 ? 170 : 0;
                float y = rowsY + (axis % 3) * 30;
                compo.AddStaticText(AxisLabel(axis), font, ElementBounds.Fixed(baseX, y + 4, 44, 24));
                // 用 ASCII 的减号：U+2212 在部分语言的默认字体里没有字形，会显示成方块
                compo.AddInteractiveElement(new RepeatButton(capi, "-", font, ElementBounds.Fixed(baseX + 50, y, 48, 26), () => Step(axis, -1f)), "fp-minus-" + axis);
                compo.AddInteractiveElement(new RepeatButton(capi, "+", font, ElementBounds.Fixed(baseX + 102, y, 48, 26), () => Step(axis, 1f)), "fp-plus-" + axis);
            }

            float clipY = rowsY + 3 * 30 + 8;
            compo.AddButton(Loc.L("btn-copy"), OnCopyClicked, ElementBounds.Fixed(0, clipY, 163, 28), EnumButtonStyle.Normal)
                 .AddButton(Loc.L("btn-paste"), OnPasteClicked, ElementBounds.Fixed(177, clipY, 163, 28), EnumButtonStyle.Normal);

            float bottom = clipY + 34;
            compo.AddButton(Loc.L("btn-reset"), OnResetClicked, ElementBounds.Fixed(0, bottom, 163, 28), EnumButtonStyle.Normal)
                 .AddButton(Loc.L("btn-close"), OnCloseClicked, ElementBounds.Fixed(177, bottom, 163, 28), EnumButtonStyle.Normal)
                 .EndChildElements();

            SingleComposer = compo.Compose();

            tickId = capi.Event.RegisterGameTickListener(OnTick, 40);
            capi.Event.MouseUp += GlobalMouseUp;
        }

        public override void OnGuiClosed()
        {
            StopRepeat();
            try { capi.Event.MouseUp -= GlobalMouseUp; } catch { }
            if (tickId >= 0)
            {
                capi.Event.UnregisterGameTickListener(tickId);
                tickId = -1;
            }
        }

        private void GlobalMouseUp(MouseEvent e)
        {
            StopRepeat();
        }

        private void StopRepeat()
        {
            repeatAxis = -2;
        }

        private void OnTick(float dt)
        {
            if (repeatAxis < 0) return;

            // 松开鼠标就停。这里读的是原始按键状态，跟对话框是否抢焦点无关
            if (!capi.Input.MouseButton.Left)
            {
                StopRepeat();
                return;
            }

            long now = Environment.TickCount64;
            if (now - repeatStart < 320) return;
            if (now - lastRepeat < 40) return;

            lastRepeat = now;
            Send(repeatAxis, repeatDir);
        }

        private static string Num(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        private static string AxisLabel(int axis)
        {
            switch (axis)
            {
                case 0: return "X";
                case 1: return "Y";
                case 2: return "Z";
                case 3: return "RX";
                case 4: return "RY";
                default: return "RZ";
            }
        }

        private string Title()
        {
            switch (kind)
            {
                case PoseTarget.Rack: return Loc.L("ui-title-rack");
                case PoseTarget.Ground: return Loc.L("ui-title-ground");
                case PoseTarget.Shelf: return Loc.L("ui-title-shelf");
                case PoseTarget.Part: return Loc.L("ui-title-part");
                default: return Loc.L("ui-title-display");
            }
        }

        private bool Step(int axis, float dir)
        {
            Send(axis, dir);

            repeatAxis = axis;
            repeatDir = dir;
            repeatStart = Environment.TickCount64;
            lastRepeat = repeatStart;
            return true;
        }

        private void Send(int axis, float dir)
        {
            if (pos == null) return;

            capi.Network.GetChannel(PlaceModSystem.ChannelName).SendPacket(new PoseDeltaMessage
            {
                Kind = (int)kind,
                Axis = axis,
                Delta = PlacePose.StepFor(axis) * dir,
                Bx = pos.X,
                By = pos.InternalY,
                Bz = pos.Z,
                SelIndex = selIndex,
                SlotId = slotId
            });
        }

        private bool OnCopyClicked()
        {
            SendClip(false);
            return true;
        }

        private bool OnPasteClicked()
        {
            SendClip(true);
            return true;
        }

        /// <summary>复制 / 粘贴都走服务端：剪贴板放在服务端，粘的时候由服务端把六个值写进目标物品。</summary>
        private void SendClip(bool paste)
        {
            if (pos == null) return;

            capi.Network.GetChannel(PlaceModSystem.ChannelName).SendPacket(new PoseClipMessage
            {
                Kind = (int)kind,
                Bx = pos.X,
                By = pos.InternalY,
                Bz = pos.Z,
                SelIndex = selIndex,
                SlotId = slotId,
                Paste = paste
            });
        }

        private bool OnResetClicked()
        {
            if (pos == null) return true;

            capi.Network.GetChannel(PlaceModSystem.ChannelName).SendPacket(new PoseResetMessage
            {
                Kind = (int)kind,
                Bx = pos.X,
                By = pos.InternalY,
                Bz = pos.Z,
                SelIndex = selIndex,
                SlotId = slotId
            });
            return true;
        }

        private bool OnCloseClicked()
        {
            TryClose();
            return true;
        }

        private void OnTitleBarCloseClicked()
        {
            TryClose();
        }
    }

    public static class PlaceClient
    {
        private static int partRefreshLogs;
        private static int targetLogs;
        private static GuiDialogPlacePose dialog;

        public static FreePlaceClientConfig Cfg = new FreePlaceClientConfig();

        public static void Hook(ICoreClientAPI capi)
        {
            FreePlaceClientConfig loaded = capi.LoadModConfig<FreePlaceClientConfig>("freeplace-client.json");
            if (loaded == null)
            {
                capi.StoreModConfig(Cfg, "freeplace-client.json");
            }
            else
            {
                Cfg = loaded;
                // 上一版默认是 H，读到 H 就当还没改过，换成 [ 并存回去
                if (string.IsNullOrEmpty(Cfg.Hotkey) || Cfg.Hotkey.Trim().Equals("H", StringComparison.OrdinalIgnoreCase))
                {
                    Cfg.Hotkey = FreePlaceClientConfig.DefaultHotkey;
                    capi.StoreModConfig(Cfg, "freeplace-client.json");
                }
            }

            capi.Event.MouseDown += e => OnMouseDown(capi, e);

            GlKeys key = ParseKey(Cfg.Hotkey);
            capi.Input.RegisterHotKey("freeplacepose", Loc.L("hotkey-pose"), key, HotkeyType.GUIOrOtherControls, false, false, false);
            capi.Input.SetHotKeyHandler("freeplacepose", hotkey =>
            {
                OpenForLooking(capi);
                return true;
            });
        }

        /// <summary>热键从配置文件读，写成 GlKeys 里的名字，读不出来就回落到 [。</summary>
        private static GlKeys ParseKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return GlKeys.LBracket;
            try { return (GlKeys)Enum.Parse(typeof(GlKeys), name.Trim(), true); }
            catch { return GlKeys.LBracket; }
        }

        private static void OnMouseDown(ICoreClientAPI capi, MouseEvent e)
        {
            if (e.Button != EnumMouseButton.Right) return;
            if ((e.Modifiers & (int)EnumModifierKey.CTRL) == 0) return;
            if (OpenForLooking(capi)) e.Handled = true;
        }

        /// <summary>按玩家正看着的方块打开对应的那套微调。返回 true 表示已经打开。</summary>
        public static bool OpenForLooking(ICoreClientAPI capi)
        {
            IPlayer player = capi.World?.Player;
            BlockSelection sel = player?.CurrentBlockSelection;
            if (sel?.Position == null) return false;

            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(sel.Position);

            // Chisel Unbound 塞在凿刻块里的部件：先看选中位置的 PartPosition，拿不到就用它自己的解析器按编号找。
            // 绝对不要按坐标 GetBlockEntity —— 那样拿到的是它造的虚拟实体（展示格子之类），找不到部件行为。
            if (ChiselCompat.Available)
            {
                BlockPos blockPos = new BlockPos(sel.Position.X, sel.Position.Y, sel.Position.Z, sel.Position.dimension);
                long partId = 0;
                object part = ChiselCompat.PartFromSelection(sel);
                string from = "PartPosition";

                if (part != null)
                {
                    partId = ChiselCompat.IdOfPart(part);
                }
                else if (ChiselCompat.TryParsePartId(sel.SelectionBoxId, out partId))
                {
                    from = "解析器";
                    object behavior = ChiselCompat.PartsBehaviorAt(capi.World.BlockAccessor, blockPos);
                    capi.Logger?.Notification(string.Format(
                        "[freeplace] 解析器找部件 pos={0} id={1} 部件行为={2}",
                        blockPos, partId, behavior == null ? "无" : behavior.GetType().Name));
                    if (behavior != null) part = ChiselCompat.FindPart(behavior, partId);
                }

                if (part != null && partId != 0)
                {
                    BlockEntity owner = ChiselCompat.OwnerEntityOfPart(part);
                    capi.Logger?.Notification(string.Format(
                        "[freeplace] 瞄准部件 来源={0} pos={1} 框={2} id={3} 主人={4}",
                        from, blockPos, sel.SelectionBoxIndex, partId,
                        owner == null ? "无" : owner.GetType().Name + "@" + owner.Pos));

                    if (owner == null)
                    {
                        capi.ShowChatMessage("[freeplace] " + Loc.L("err-no-item"));
                        return false;
                    }

                    // 这一件部件如果是里面还分好几格的容器（地面存储之类），就先算出指着的是哪一格，
                    // 之后只挪那一格；算不出来就退回整件部件。
                    int partSlot = 0;
                    if (ChiselCompat.IsSlotPart(owner, partId))
                    {
                        int hitSlot = ChiselCompat.SlotForPartHit(part, sel);
                        if (hitSlot >= 0)
                        {
                            partSlot = hitSlot;
                            capi.Logger?.Notification(string.Format(
                                "[freeplace] 瞄准槽位 部件={0} 槽位={1}/{2} 框={3}",
                                partId, hitSlot, ChiselCompat.PartSlotCount(owner, partId), sel.SelectionBoxIndex));
                        }
                        else
                        {
                            capi.Logger?.Notification(string.Format(
                                "[freeplace] 槽位算不出来 部件={0} 框={1}，退回整件", partId, sel.SelectionBoxIndex));
                        }
                    }

                    Open(capi, PoseTarget.Part, blockPos, partSlot, partId.ToString());
                    return true;                }

                if (partId != 0)
                {
                    capi.ShowChatMessage("[freeplace] " + Loc.L("err-no-item"));
                    return false;
                }
            }

            PoseTarget? t = PlacePose.TargetOf(be);
            if (t == null)
            {
                capi.ShowChatMessage("[freeplace] " + Loc.L("err-no-target"));
                return false;
            }

            string slotId;
            int slotIndex;
            ItemSlot slot = PlacePose.SlotForSelection(be, sel, out slotIndex, out slotId);
            if (slot?.Itemstack == null)
            {
                capi.ShowChatMessage("[freeplace] " + Loc.L("err-no-item"));
                return false;
            }

            if (targetLogs < 12)
            {
                targetLogs++;
                capi.Logger?.Notification(string.Format(
                    "[freeplace] 选中格子 实体={0} 框={1} 槽位={2} 物品={3}",
                    be.GetType().Name, sel.SelectionBoxIndex, slotIndex,
                    slot.Itemstack.Collectible?.Code?.ToString() ?? "?"));
            }

            Open(capi, t.Value, sel.Position, slotIndex, slotId);
            return true;
        }

        private static void Open(ICoreClientAPI capi, PoseTarget kind, BlockPos pos, int selIndex, string slotId)
        {
            if (dialog != null && dialog.IsOpened()) dialog.TryClose();
            dialog = new GuiDialogPlacePose(capi, kind, pos, selIndex, slotId);
            dialog.TryOpen();
        }

        /// <summary>客户端这边按坐标找挂 ChiselParts 的那个凿刻块实体；优先用它自己的解析器。</summary>
        private static BlockEntity PartOwnerAt(ICoreClientAPI capi, BlockPos pos)
        {
            if (pos == null) return null;
            BlockPos plain = new BlockPos(pos.X, pos.Y, pos.Z, pos.dimension);
            object behavior = ChiselCompat.PartsBehaviorAt(capi.World.BlockAccessor, plain);
            if (behavior == null) behavior = ChiselCompat.BehaviorOf(capi.World.BlockAccessor.GetBlockEntity(plain));
            return ChiselCompat.EntityOf(behavior);
        }

        /// <summary>服务端回话：先把本地的这一份数值同步过来，再让方块重画。</summary>
        public static void OnRefresh(ICoreClientAPI capi, PoseRefreshMessage msg)
        {
            if (msg.Reset == 2)
            {
                OpenForLooking(capi);
                return;
            }

            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);
            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
            PoseTarget kind = (PoseTarget)msg.Kind;

            // 凿刻块里的部件：数值是我们自己按位置+编号存的，不走 ItemStack。
            // 取实体也要用它自己的解析器，按坐标取有可能拿到虚拟实体。
            if (kind == PoseTarget.Part)
            {
                BlockEntity owner = PartOwnerAt(capi, pos);
                long id;
                if (owner != null && long.TryParse(msg.SlotId, out id))
                {
                    bool slotMode = ChiselCompat.IsSlotMode(owner, id, msg.SelIndex);
                    if (msg.Reset == 1)
                    {
                        if (slotMode) ChiselCompat.SlotReset(owner, id, msg.SelIndex);
                        else ChiselCompat.Reset(owner, id);
                    }
                    else if (slotMode) ChiselCompat.SlotSet(owner, id, msg.SelIndex, msg.Axis, msg.Value);
                    else ChiselCompat.Set(owner, id, msg.Axis, msg.Value);

                    if (partRefreshLogs < 8)
                    {
                        partRefreshLogs++;
                        capi.Logger?.Notification(string.Format(
                            "[freeplace] 客户端收到部件数值 id={0} 槽位={1} 逐槽={2} 轴={3} 值={4:0.###} 重设={5} 主人={6}",
                            id, msg.SelIndex, slotMode, msg.Axis, msg.Value, msg.Reset, owner.GetType().Name + "@" + owner.Pos));
                    }
                    PlacePose.Refresh(capi, owner.Pos);
                }
                return;
            }

            if (be != null)
            {
                ItemSlot slot = PlacePose.ResolveSlot(be, msg.SelIndex, msg.SlotId);
                if (slot?.Itemstack != null)
                {
                    if (msg.Reset == 1) PlacePose.ResetTarget(slot.Itemstack, kind);
                    else PlacePose.SetAxis(slot.Itemstack, kind, msg.Axis, msg.Value);
                }
            }
            PlacePose.Refresh(capi, pos);
        }

        /// <summary>复制 / 粘贴的回话：Code 2 是复制好了，1 是剪贴板空的，0 是把六个值粘到这一件上了。</summary>
        public static void OnApply(ICoreClientAPI capi, PoseApplyMessage msg)
        {
            if (msg.Code == 2)
            {
                capi.ShowChatMessage("[freeplace] " + Loc.L("msg-copied"));
                return;
            }
            if (msg.Code == 1)
            {
                capi.ShowChatMessage("[freeplace] " + Loc.L("err-clip-empty"));
                return;
            }

            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);
            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
            PoseTarget kind = (PoseTarget)msg.Kind;

            if (kind == PoseTarget.Part)
            {
                BlockEntity owner = PartOwnerAt(capi, pos);
                long id;
                if (owner != null && long.TryParse(msg.SlotId, out id))
                {
                    bool slotMode = ChiselCompat.IsSlotMode(owner, id, msg.SelIndex);
                    if (slotMode)
                    {
                        ChiselCompat.SlotSet(owner, id, msg.SelIndex, 0, msg.X);
                        ChiselCompat.SlotSet(owner, id, msg.SelIndex, 1, msg.Y);
                        ChiselCompat.SlotSet(owner, id, msg.SelIndex, 2, msg.Z);
                        ChiselCompat.SlotSet(owner, id, msg.SelIndex, 3, msg.RX);
                        ChiselCompat.SlotSet(owner, id, msg.SelIndex, 4, msg.RY);
                        ChiselCompat.SlotSet(owner, id, msg.SelIndex, 5, msg.RZ);
                    }
                    else
                    {
                        ChiselCompat.Set(owner, id, 0, msg.X);
                        ChiselCompat.Set(owner, id, 1, msg.Y);
                        ChiselCompat.Set(owner, id, 2, msg.Z);
                        ChiselCompat.Set(owner, id, 3, msg.RX);
                        ChiselCompat.Set(owner, id, 4, msg.RY);
                        ChiselCompat.Set(owner, id, 5, msg.RZ);
                    }
                    PlacePose.Refresh(capi, owner.Pos);
                }
                capi.ShowChatMessage("[freeplace] " + Loc.L("msg-pasted"));
                return;
            }

            if (be != null)
            {
                ItemSlot slot = PlacePose.ResolveSlot(be, msg.SelIndex, msg.SlotId);
                if (slot?.Itemstack != null)
                {
                    PlacePose.SetAxis(slot.Itemstack, kind, 0, msg.X);
                    PlacePose.SetAxis(slot.Itemstack, kind, 1, msg.Y);
                    PlacePose.SetAxis(slot.Itemstack, kind, 2, msg.Z);
                    PlacePose.SetAxis(slot.Itemstack, kind, 3, msg.RX);
                    PlacePose.SetAxis(slot.Itemstack, kind, 4, msg.RY);
                    PlacePose.SetAxis(slot.Itemstack, kind, 5, msg.RZ);
                }
            }
            PlacePose.Refresh(capi, pos);
            capi.ShowChatMessage("[freeplace] " + Loc.L("msg-pasted"));
        }
    }
}
