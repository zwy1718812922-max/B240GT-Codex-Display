# B240GT Codex Display 主题设计标准

版本：Theme Schema 1 / 2  
目标设备：Valkyrie B240-GT 480×480 LCD  
交付格式：Schema 1 使用 UTF-8 `.json`；Schema 2 使用 `.b240gt-theme` ZIP 主题包

## 1. 交付目标

主题只描述视觉层，不包含可执行代码。应用负责读取 Codex 额度、任务状态和系统信息，把实时数据填入主题。设计完成后，在控制中心点击“导入主题”选择 JSON 或 `.b240gt-theme` 文件，再在列表中预览并双击应用。

- Schema 1：适合纯色、几何、终端、海报类主题，只需一个 JSON。
- Schema 2：适合水墨、像素画、插画、照片纹理等图片型主题，使用主题包携带背景和装饰图片。
- 图片中不得烘焙额度、CPU、任务内容等动态数据；这些内容必须继续使用占位符实时绘制。

每个主题必须：

- 画布固定为 480×480。
- 主要数据在 1 米距离仍可辨认。
- 5 小时剩余额度必须是第一视觉层级。
- 每周额度、任务状态、重置时间至少显示其中两项。
- 文字和图形不得依赖屏幕边缘外的内容。
- 只使用本规范支持的元素、字体和动画。
- Schema 1 最终交付合法 JSON；Schema 2 最终交付包含 `manifest.json` 和图片资源的主题包。

## 2. 顶层结构

```json
{
  "schemaVersion": 2,
  "name": "主题名称",
  "author": "作者或 AI 名称",
  "description": "一句话视觉说明",
  "background": "#050814",
  "elements": []
}
```

字段规则：

| 字段 | 必填 | 规则 |
|---|---:|---|
| `schemaVersion` | 是 | `1` 为纯 JSON；`2` 为图片主题包 |
| `name` | 是 | 1–48 个字符，控制台显示名称 |
| `author` | 否 | 最多 80 个字符 |
| `description` | 否 | 最多 240 个字符 |
| `background` | 是 | `#RRGGBB` 或 `#RRGGBBAA` |
| `elements` | 是 | 1–160 个元素，按数组顺序从后景画到前景 |

## 3. 坐标与安全区

- 原点 `(0,0)` 位于左上角，X 向右，Y 向下。
- 画布为 `480×480`。
- 推荐安全区：`x=18–462`、`y=18–462`。
- 主额度数字推荐字号：64–110 px。
- 标签推荐字号：12–22 px。
- 最小有效线宽：2 px；主进度线推荐 8–18 px。
- 不要把重要文字放在最外侧 14 px，实体屏边框可能造成视觉遮挡。

应用提供独立的“显示 Codex 宠物”开关。宠物是覆盖在所有主题最上方的全局动画层，不属于主题 JSON。用户可以在控制中心拖动宠物，并在 50%–200% 范围缩放，因此它没有固定覆盖区；100% 默认尺寸约为 104×113 px，完整范围约为 52×57 至 208×226 px。设计主题时不要把唯一的关键数据集中在单一角落，并尽量给四角留出可替代的宠物停靠空间。关闭宠物后没有额外限制。

## 4. 通用元素字段

所有元素使用同一组字段，不需要的字段可以省略：

```json
{
  "type": "text",
  "x": 20,
  "y": 20,
  "width": 300,
  "height": 40,
  "radius": 0,
  "strokeWidth": 1,
  "fontSize": 20,
  "fontFamily": "ui",
  "fontWeight": "regular",
  "color": "#FFFFFF",
  "secondaryColor": "#202733",
  "opacity": 1,
  "text": "CODEX",
  "value": "",
  "source": "assets/background.png",
  "fit": "cover",
  "align": "left",
  "startAngle": -90,
  "sweepAngle": 360,
  "animation": null
}
```

颜色支持 `#RRGGBB` 和带透明度的 `#RRGGBBAA`。例如 `#00E5FF40` 表示低透明度青色。

## 5. 元素类型

### `image`（Schema 2）

把主题包内的 PNG、JPEG 或 WebP 资源绘制到画布。图片元素必须使用 Schema 2。

- `source`：相对于主题包根目录的安全路径，例如 `assets/background.png`。
- `fit`：`cover` 裁切铺满、`contain` 完整放入、`stretch` 拉伸填满。
- `(x,y,width,height)`：图片目标区域，宽高必须大于 0。
- `opacity`：0–1，可配合 `pulse`、`driftX`、`driftY`。
- 背景图片建议 480×480 或 1024×1024；程序会缩放到实体屏。
- 不允许绝对路径、`..`、远程 URL 或可执行资源。

Schema 2 主题包结构：

```text
My-Theme.b240gt-theme
├─ manifest.json
└─ assets/
   ├─ background.png
   └─ foreground.webp
```

`manifest.json` 使用与本规范相同的顶层结构。主题包最多 32 MB、64 个文件，解压后最多 48 MB；单张图片最多 2048×2048、16 MB。建议把生成式背景与实时数据层分开：背景只负责纸张、笔触、山水和装饰，文字、进度和状态图标仍由 JSON 元素绘制。

### `text`

显示固定文字或实时占位符。

- `(x,y)`：文字左上角。
- `width`：可用宽度；超出时自动省略。
- `align`：`left`、`center`、`right`。
- `fontFamily`：`ui`、`condensed`、`mono`。
- `fontWeight`：`regular`、`bold`。

### `rect`

矩形卡片或色块。

- `(x,y)`：左上角。
- `width`、`height`：尺寸。
- `color`：填充色。
- `secondaryColor`：描边色。
- `strokeWidth=0` 可关闭描边。

### `line`

从 `(x,y)` 画到 `(x+width,y+height)`。水平线使用 `height=0`，垂直线使用 `width=0`。

### `ellipse`

圆形或椭圆。

- `(x,y)`：中心点。
- `width`、`height`：完整直径。
- 省略尺寸时可使用 `radius`。

### `progress`

水平进度条。

- `(x,y)`：左上角。
- `width`、`height`：总尺寸。
- `color`：已使用部分。
- `secondaryColor`：剩余部分。
- `value`：实时数值字段。

### `ring`

环形进度。

- `(x,y)`：圆心。
- `radius`：半径。
- `strokeWidth`：环宽。
- `startAngle`：起始角度，顶部为 `-90`。
- `sweepAngle`：完整轨迹角度。
- `value`：实时数值字段。

### `statusIcon`

显示统一的 Codex 任务三态图标。

- `(x,y)`：图标中心。
- `radius`：建议 7–14 px。
- `color`：执行中状态使用的主题强调色。
- 无任务：灰色空心圆与减号。
- 正在任务：旋转的主题色进度环。
- 任务已完成：绿色圆形勾选。

每个主题必须至少包含一个 `statusIcon`，并建议在旁边使用 `{taskState}` 显示文字状态。

## 6. 实时文字占位符

在 `text` 字段内使用：

| 占位符 | 示例 |
|---|---|
| `{fiveHourPercent}` | `57%` |
| `{weekPercent}` | `73%` |
| `{fiveHourReset}` | `4H 23M` |
| `{weekReset}` | `2D 6H` |
| `{cpuPercent}` | `18%` |
| `{ramPercent}` | `50%` |
| `{codexMemoryMb}` | `229M` |
| `{memoryUsedMb}` | `16384M` |
| `{memoryTotalMb}` | `32768M` |
| `{taskState}` | `NO TASK`、`RUNNING`、`WAITING`、`COMPLETED` 或 `FAILED` |
| `{taskSummary}` | 最新用户任务标题，超过单行宽度时自动滚动 |
| `{taskSummaryLine1}` | 双行滚动标题的第一行 |
| `{taskSummaryLine2}` | 双行滚动标题的第二行，与第一行同步 |
| `{activeTasks}` | 活跃任务数量 |
| `{syncTime}` | `20:14` |
| `{syncTimeSeconds}` | `20:14:32` |
| `{totalTokens}` | 累计 token 数 |
| `{totalTokensShort}` | 紧凑 token 数，例如 `30.5M` |
| `{uptime}` | `12H 8M` |

多个占位符可以组合：

```json
{ "type": "text", "text": "CPU {cpuPercent}  RAM {ramPercent}" }
```

没有有效额度时，百分比显示 `--%`。真实零值显示 `0%`。百分比统一四舍五入，62.5% 显示为 63%。

任务状态依据日志事件更新。任务结束 10 分钟后宠物可恢复待机或低额度提醒。

为 `{taskSummary}` 指定 `width`，标题超出一行时滚动。双行布局使用 `{taskSummaryLine1}` 和 `{taskSummaryLine2}`，设置相同的宽度与字号。第二行接续第一行并同步滚动。

## 7. 进度数值字段

`progress` 和 `ring` 的 `value` 支持：

- `fiveHourRemaining`
- `weeklyRemaining`
- `cpuPercent`
- `ramPercent`
- `activeTasks`
- 直接填写 `0–100` 的数字字符串

## 8. 动画

动画为可选项，刷新率约 10 FPS。

```json
"animation": {
  "type": "pulse",
  "amplitude": 4,
  "speed": 0.8,
  "phase": 0
}
```

| 类型 | 效果 | 推荐参数 |
|---|---|---|
| `pulse` | 透明度呼吸 | `speed: 0.4–1.2` |
| `driftX` | 水平往返移动 | `amplitude: 2–12` |
| `driftY` | 垂直往返移动 | `amplitude: 2–12` |

`speed` 是每秒循环次数。避免给大量元素添加高速动画；建议每个主题最多 12 个动画元素。

## 9. 实体屏色彩注意事项

- 设备使用 BGR565，应用会自动编码，主题仍按普通 RGB 十六进制颜色设计。
- 实体屏会把非常浅的暖色洗向白色。想得到米黄色，建议从 `#D8C08F` 到 `#E2D2B2` 范围起步。
- 深色背景建议 RGB 各通道至少保留 3–8，避免暗部完全堵死。
- 高饱和蓝、青、紫在屏幕上表现最好；大面积纯白会显得刺眼。
- 不要用非常接近的两种暗色承担关键层级，RGB565 会压缩细微渐变。

## 10. 设计验收清单

- [ ] `manifest.json` 可以解析，`schemaVersion` 为 1 或 2。
- [ ] 480×480 安全区内无裁切。
- [ ] 5 小时额度是最大、最清晰的数据。
- [ ] 包含一个清晰可见的 `statusIcon` 三态任务图标。
- [ ] 额度、重置、任务、系统信息不存在文字重叠。
- [ ] 进度条或环的 `value` 使用受支持字段。
- [ ] 所有颜色为合法十六进制格式。
- [ ] 字体只使用 `ui`、`condensed`、`mono`。
- [ ] 动画幅度不会让元素移出安全区。
- [ ] 浅色主题考虑实体屏洗白补偿。
- [ ] 若准备启用 Codex 宠物，至少有一个角落可容纳默认 104×113 px 的宠物，并考虑用户可能将其放大到 200%。
- [ ] Schema 1 只交付 JSON；Schema 2 交付 `.b240gt-theme`，且所有图片引用均存在。

## 11. 可直接发送给其他 AI 的提示词

```text
请为 Valkyrie B240-GT 480×480 水冷屏设计一个 Codex 实时仪表盘主题，并严格输出一个符合 B240GT Theme Schema 1 的 UTF-8 JSON 对象。

设计目标：
- 风格：<在这里填写风格，例如“日式赛博工业”>
- 色彩：<在这里填写主色>
- 5 小时剩余额度必须是第一视觉层级。
- 同时显示每周剩余额度、5 小时重置时间、任务状态、CPU、RAM。
- 使用 480×480 坐标，重要内容放在 18–462 安全区。
- 只使用 text、rect、line、ellipse、progress、ring、statusIcon。
- 字体只使用 ui、condensed、mono。
- 可使用 pulse、driftX、driftY 动画，最多 12 个动画元素。
- 浅色背景必须为实体 LCD 预留洗白补偿。
- 不要输出 Markdown 代码围栏、解释、注释或任何 JSON 之外的内容。

可用文字占位符：
{fiveHourPercent} {weekPercent} {fiveHourReset} {weekReset}
{cpuPercent} {ramPercent} {codexMemoryMb} {taskState}
{taskSummary} {activeTasks} {syncTime} {totalTokens} {uptime}

progress/ring 的 value 可用：
fiveHourRemaining weeklyRemaining cpuPercent ramPercent activeTasks

顶层结构必须包含：
schemaVersion=1、name、author、description、background、elements。
```

图片型主题使用下面的提示词生成“干净底图”，再由设计 AI 编写 Schema 2 清单：

```text
请为 Valkyrie B240-GT 480×480 水冷屏生成一张图片型主题的干净视觉底板。

风格：<例如“中国水墨与宣纸水彩”>
布局：为 5 小时额度、每周额度、系统信息条、任务回复分别预留清晰空白区。
图片只负责纸张、笔触、山水、光影和装饰边框。
绝对不要生成任何字母、汉字、数字、百分号、额度、状态、Logo、水印或印章文字。
动态数据之后由 B240GT 程序实时绘制。
正方形构图，缩小到 480×480 后仍清晰，重要装饰不要贴最外侧 14 px。
```

把底图保存为 `assets/background.png`，在 `manifest.json` 中使用：

```json
{
  "type": "image",
  "source": "assets/background.png",
  "fit": "cover",
  "x": 0,
  "y": 0,
  "width": 480,
  "height": 480
}
```

## 12. 参考文件

- 完整示例：`examples/neon-grid.json`
- 图片主题包示例：`examples/watercolor-ink.b240gt-theme`
- JSON Schema：`b240gt-theme.schema.json`
