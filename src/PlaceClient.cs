using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace FreePlace
{
    /// <summary>客户端从 <c>ModConfig/freeplace-client.json</c> 加载的热键与步长。</summary>
    public class FreePlaceClientConfig
    {
        public const string DefaultHotkey = "BracketLeft";

        /// <summary>打开调整窗口的 <see cref="GlKeys"/> 键名，默认为左方括号。</summary>
        public string Hotkey { get; set; } = DefaultHotkey;

        /// <summary>每步位移的格数。</summary>
        public float MoveStep { get; set; } = 0.02f;

        /// <summary>每步旋转的度数。</summary>
        public float RotStep { get; set; } = 1f;
    }

    /// <summary>按下鼠标即触发首步，使单击和长按共用同一个起点。</summary>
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

    /// <summary>调整开窗时选定的槽位。移动准星后，窗口仍指向原槽位。</summary>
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

            // 按译文宽度估算第一条提示的行数，给第二条提示和按钮留出空间。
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

            for (int i = 0; i < 6; i++)
            {
                int axis = i;
                float baseX = axis >= 3 ? 170 : 0;
                float y = rowsY + (axis % 3) * 30;
                compo.AddStaticText(AxisLabel(axis), font, ElementBounds.Fixed(baseX, y + 4, 44, 24));
                // 部分游戏字体缺少 U+2212，按钮使用 ASCII 减号。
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

            // 即使对话框失焦，也能通过鼠标按键状态结束连发。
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
                // 迁移旧版默认键 H。配置中没有记录它是否由玩家手动指定。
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

        /// <summary>为当前准星指向的物品请求打开调整窗口。</summary>
        /// <returns>找到有物品的槽位并发起开窗请求时返回 <see langword="true"/>。</returns>
        public static bool OpenForLooking(ICoreClientAPI capi)
        {
            IPlayer player = capi.World?.Player;
            BlockSelection sel = player?.CurrentBlockSelection;
            if (sel?.Position == null) return false;

            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(sel.Position);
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

            Open(capi, t.Value, sel.Position, slotIndex, slotId);
            return true;
        }

        private static void Open(ICoreClientAPI capi, PoseTarget kind, BlockPos pos, int selIndex, string slotId)
        {
            if (dialog != null && dialog.IsOpened()) dialog.TryClose();
            dialog = new GuiDialogPlacePose(capi, kind, pos, selIndex, slotId);
            dialog.TryOpen();
        }

        /// <summary>处理服务端的开窗请求，或同步目标槽位的参数并刷新网格。</summary>
        public static void OnRefresh(ICoreClientAPI capi, PoseRefreshMessage msg)
        {
            if (msg.Reset == 2)
            {
                OpenForLooking(capi);
                return;
            }

            BlockPos pos = new BlockPos(msg.Bx, msg.By, msg.Bz);
            BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
            if (be != null)
            {
                ItemSlot slot = PlacePose.ResolveSlot(be, msg.SelIndex, msg.SlotId);
                PoseTarget kind = (PoseTarget)msg.Kind;
                if (slot?.Itemstack != null)
                {
                    if (msg.Reset == 1) PlacePose.ResetTarget(slot.Itemstack, kind);
                    else PlacePose.SetAxis(slot.Itemstack, kind, msg.Axis, msg.Value);
                }
            }
            PlacePose.Refresh(capi, pos);
        }

        /// <summary>显示剪贴板操作结果，并在粘贴成功后更新目标网格。</summary>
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
            if (be != null)
            {
                ItemSlot slot = PlacePose.ResolveSlot(be, msg.SelIndex, msg.SlotId);
                PoseTarget kind = (PoseTarget)msg.Kind;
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
