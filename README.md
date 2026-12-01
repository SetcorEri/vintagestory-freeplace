# 自由摆放 / Free Place

**本项目使用 AI 进行开发。**

This project is developed with AI.

一个给《复古物语》(Vintage Story) 用的独立小 mod：原版把物品放上工具架、地面、书架、展示柜时，位置和朝向是写死在渲染里的；这个 mod 让**每一件**摆放的物品都能单独微调位置和旋转，数值存在物品自己身上，可一键恢复默认。

独立 mod，不依赖任何其他 mod，也不会改动别的 mod 的文件，装上就能用。

---

## 中文

### 支持范围

凡是走原版"摆上去显示"那一套的方块都覆盖：

- 工具架（Tool Rack）
- 地面存储（Ground Storage）——用 `GetSlotAt` 按鼠标点在格子里的象限定位
- 展示柜（Display Case）
- 卷轴架（Scroll Rack）
- 书架 / 书柜（Bookshelf）——新旧两套渲染系统都挂（`BlockEntityDisplay` 与 `BEBehaviorDisplay`）

### 用法

1. 用热键 **`[`**（左方括号）对着方块打开窗口（想换键改配置文件里的 `Hotkey`）。
2. 窗口左列是 `X` `Y` `Z` 位移，右列是 `RX` `RY` `RZ` 旋转，每行一个 `−` 一个 `+`。
3. 单击走一步；**按住不放会连发**（先等 0.32 秒，之后每 40 毫秒一步）。
4. `恢复默认` 把这一件物品的所有数值清掉，回到调整前的姿态。
5. `复制坐标` 记下这一件的六个值；对着别的物品点 `粘贴坐标`，就把同一套姿态套上去，适合批量摆一架子书或一排刀。
6. 关闭窗口后重新看一眼，网格会立刻重画。

一格里摆多件物品时（比如地面 4 格、书架 4 格），**鼠标指向哪一件就改哪一件**：定位规则按各方块自己的方式走（地面按点击象限，书架按 `SelectionBoxIndex − 5`，其余按 `SelectionBoxIndex`，行为版书架按 slotId）。

### 配置

首次启动会在 `ModConfig/freeplace-client.json` 生成：

```json
{
  "Hotkey": "BracketLeft",
  "MoveStep": 0.02,
  "RotStep": 1.0
}
```

- `Hotkey`：`GlKeys` 里的键名，比如 `BracketLeft`、`BracketRight`、`J`、`K`。
- `MoveStep`：位移步进，单位格，默认 0.02。
- `RotStep`：旋转步进，单位**度**，默认 1。想更细可以写 `0.2`，但 0.02 度肉眼看不出来。

改完重启游戏生效。

### 命令

- `/freeplace` —— 显示 mod 运行状态
- `/freeplace reset` —— 清掉当前这件物品的微调
- `/freeplace ui` —— 直接开窗口

### 已知限制

- 地面存储的"堆叠（Stacking）"布局不走单件变换，无法微调。
- 地面存储里物品温度 ≥ 500°C 时会切到 `GroundStorageRenderer`（`ModelTransformsRenderer` 路径），绕开网格烘焙，微调不生效；常温物品正常。
- 烹饪锅（Cooking Pot）是独立方块实体，不属于摆设系统，不在范围内。

### 卸载

卸载 mod 不会丢物品：槽位里的东西一件不少，只是恢复成原版的整齐摆放；微调值写在物品自身的属性里，重新装回 mod 后会再次读取，摆回去还是原来的样子。

### 兼容

1.22 与 1.23 都能跑：两份游戏 DLL 都基于 `System.Runtime 10.0.0.0`，工程直接用 `net10.0` 编一份产物通用。

### 编译

需要 .NET SDK 10。工程引用游戏目录下的 DLL，用 `GameDir` 指定：

```powershell
dotnet build -c Release -p:GameDir="E:\复古物语\1.22.7"
```

或者用 `build.ps1`（默认打包到 `dist`，加 `-Install` 直接装进数据目录 Mods）：

```powershell
pwsh -File .\build.ps1 -GameDir "E:\复古物语\1.22.7" -DataDir "E:\复古物语\1.23" -Install
```

---

## English

### What it covers

Any block that uses vanilla's "display an item on it" rendering path:

- Tool Rack
- Ground Storage (located by `GetSlotAt`, using the quadrant of the hit position)
- Display Case
- Scroll Rack
- Bookshelf (both rendering systems are patched: `BlockEntityDisplay` and the newer `BEBehaviorDisplay`)

### Usage

1. Press **`[`** (left bracket) while looking at the block (change it via `Hotkey` in the config file).
2. The left column is `X` `Y` `Z` for offset, the right column is `RX` `RY` `RZ` for rotation, each with `−` and `+`.
3. One click moves one step; **holding the button repeats** (320 ms initial delay, then a step every 40 ms).
4. `Reset` clears every stored value for that single item, restoring the vanilla transform.
5. `Copy pose` remembers the six values of this item; `Paste pose` stamps the same set onto another item — handy for furnishing a whole shelf or a row of knives at once.
6. Reopen the block and the mesh is rebuilt immediately.

When a slot holds several items (ground storage 4-slot, bookshelf 4-slot), **the item under your cursor is the one that moves** — each block type resolves its own slot (ground storage by hit quadrant, bookshelf by `SelectionBoxIndex − 5`, others by `SelectionBoxIndex`, behaviour-based shelves by slot id).

### Config

`ModConfig/freeplace-client.json` is generated on first launch:

```json
{
  "Hotkey": "BracketLeft",
  "MoveStep": 0.02,
  "RotStep": 1.0
}
```

- `Hotkey`: a `GlKeys` name, e.g. `BracketLeft`, `BracketRight`, `J`, `K`.
- `MoveStep`: offset step in blocks, default `0.02`.
- `RotStep`: rotation step in **degrees**, default `1`. `0.02` degrees is invisible to the eye.

Restart the game after editing.

### Commands

- `/freeplace` — print the mod status line
- `/freeplace reset` — clear the tweaks of the item you are looking at
- `/freeplace ui` — open the dialog directly

### Known limitations

- Ground storage "Stacking" layout does not go through per-item transforms.
- Items hotter than 500 °C in ground storage switch to `GroundStorageRenderer` (`ModelTransformsRenderer`), bypassing baked meshes, so tweaks do not apply. Cold items are fine.
- Cooking Pot is a separate block entity and is not part of the display system.

### Uninstalling

Removing the mod loses nothing: items stay in their slots and simply fall back to vanilla placement. The tweaks live in the item's own attributes, so reinstalling the mod reads them back and the poses return.

### Compatibility

Works on both 1.22 and 1.23: the game DLLs of both versions target `System.Runtime 10.0.0.0`, so a single `net10.0` build serves both.

### Building

.NET SDK 10 required. Point `GameDir` at your install:

```powershell
dotnet build -c Release -p:GameDir="<path to Vintage Story>"
```

## 更新日志 / Changelog

完整记录见 [CHANGELOG.md](CHANGELOG.md)。

- **1.0.2**（当前）—— 新增「复制坐标 / 粘贴坐标」，窗口改成左右两列（左位移、右旋转），修复橱柜类方块上物品反复调整后变透明的问题。
- **1.0.0** —— 首发：六轴逐件微调、按住连发、恢复默认。

## License

MIT
