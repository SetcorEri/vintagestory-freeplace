# 更新日志 / Changelog

## 1.2.2

- 新增：兼容 Chisel Unbound，凿刻块里的物品可以逐件调整（容器类按格）。
- 修复：架子上的物品会动到隔壁，现在按准星所指的那一件取槽位，斜放的架子也正常。

### English

- Added: Chisel Unbound compatibility — items inside chiseled blocks can be adjusted one by one (per slot for container parts).
- Fixed: items on shelves could move the wrong neighbour; the slot now follows the item under the cursor, slanted shelves included.

## 1.2.1

> 正式版。Chisel Unbound 兼容已实测验收：凿刻块里的容器方块可以按单格调整，复制粘贴正常。

### 新增 / Added

- **Chisel Unbound 兼容**：装了这个 mod 之后，塞进凿刻块里的方块/物品也能按 `[` 打开窗口微调，六个轴和按住连发、复制粘贴、恢复默认全都一样。
  - 目标识别走它自己的选中框 id（`chiselunbound:part/{编号}/{序号}`），鼠标指着哪一件就调哪一件。
  - **容器型部件按格单独调**：部件本身是个带多个槽位的容器（地面存储这类）时，用那个方块自己的 `GetSlotAt` 判定鼠标指着第几格，数值按「部件编号:槽位号」分开存，一格一格改，不会整个容器一起动。
  - 数值不挂在物品上（那些部件没有 ItemStack），而是跟着凿刻块方块实体一起存盘和同步：在它的 `ToTreeAttributes` / `FromTreeAttributes` 后面补一个 `freeplace` 子树，不动它自己的 key。
  - 网格变换钩在 `PartMeshPool.Move` 上，那里拿到的是 Clone 过的私有网格，不会改脏 Tesselator 里共享的默认网格；容器部件逐格绘制时同样先克隆再套变换，同款物品共用网格缓存也不会互相带偏。
  - 全程反射，没装 Chisel Unbound 就一条补丁都不打；它内部结构对不上时只打一条警告并跳过，不影响本 mod 其它功能。

### 说明 / Notes

- 兼容补丁不碰本体：所有新补丁只在「确认为 Chisel Unbound 部件的虚拟方块实体」时生效（要求 `PartAccess.Current` 指向的部件实体就是当前正在烘焙的那个实体），其它方块实体、以及没有存过数值的部件，一律走原版流程。
- 已核对 Chisel Unbound 1.0.1：`PartMeshPool.Move`、`ChiselParts.OnTesselation` / `ToTreeAttributes` / `FromTreeAttributes`、`PlacedPart.Id/Offset`、`parts` 字段全都没变，兼容补丁不需要改结构。1.0.1 只是补了 null 判断，并给带动画的渲染器（箱盖、会开合的篮子这类）加了 `OffsetRenderer`。
- 已知限制：走 `OffsetRenderer` 的那类部件不经过网格烘焙，网格微调对它们无效；它是靠挪相机实现的，旋转没法照搬，所以这半边暂不支持。
- 已知限制：用方块行为 `BEBehaviorDisplay` 渲染的书架 / 书柜这类，逐格支持还没接；砸进凿刻块后仍按整件部件调整。
- 部件识别改用 Chisel Unbound 自己的解析器（`PartAccess.Tracked` / `At`、选中框的 `PartPosition`），不再按坐标查方块实体——那样会拿到它临时造的虚拟实体。
- 网格变换按 `PartMeshPool` 与部件一对一配对，不再靠偏移量反查；同一偏移上有多件时直接放弃，避免把别的件一起带着动。

### 合入的改动 / Merged

- 服务端在调整、复制、粘贴、恢复默认时都校验玩家与目标方块的交互距离、维度和方块使用权限（领地）。走出范围或失去权限后，后续操作会被拒绝并提示。
- `build.ps1` 改为先校验并替换新包，再按文件名、包内版本号和模组 ID 清理其他 Free Place 发行包；重命名的备份和其他模组不受影响，目标被占用时旧版完整保留。
- 新增 512×512 模组图标 `modicon.png`，打包时一并写入；README 拆成中英文两份，语言文件与界面文案整理。
- 网络消息的方块坐标改用 `InternalY`，避免非主维度同坐标误伤。

## 1.0.2

### 新增 / Added

- **复制坐标 / 粘贴坐标**：记下一件物品的六个值（X/Y/Z 位移、RX/RY/RZ 旋转），再粘贴给别的物品，用于先手动摆好一件、再批量套用到整架书或一排刀。
- 剪贴板存在服务端、按玩家 UID 独立保存，粘贴时由服务端写入目标物品，避免客户端读到过期的本地属性。

### 改进 / Changed

- 窗口改为两列：左列 X/Y/Z 位移，右列 RX/RY/RZ 旋转；按钮加宽，横向铺满对话框。
- 窗口顶部说明拆成两行：第一行写步进（位移每步 0.02 格、旋转每步 1 度），第二行写「只调整指针所指的物品」。

### 修复 / Fixed

- 修复橱柜类方块（`BEBehaviorDisplay`）上的物品反复调整坐标后、同柜其他物品一起变透明的问题：不再整体清空共享的方块网格缓存（`MeshCache`），只把被改的那一块标记为需要重画。
- 修复英文语言包下窗口顶部说明折行后与第二行文字重叠：先量出文字宽度、按折行行数计算高度，下面的控件整体下移。
- 修复英文语言包下 `−` 按钮显示成方块：改用 ASCII 减号（某些语言的默认字体里没有 U+2212 的字形）。

## 1.0.0

### 新增 / Added

- 逐件微调已摆放物品的位移与旋转，六轴独立：X / Y / Z 位移，RX / RY / RZ 旋转。
- 支持工具架、地面存储、展示柜、卷轴架、书架（新旧两套渲染系统均覆盖）。
- 数值存在物品自身的 `ItemStack.Attributes` 里，随物品一起保存。
- 按住按钮连发（先等 0.32 秒，之后每 40 毫秒一步）。
- 「恢复默认」一键清掉这一件的全部微调。
- 热键、位移步进、旋转步进都可在 `ModConfig/freeplace-client.json` 里改。

