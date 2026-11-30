# TaskbarLite

**在 Windows 任务栏托盘左侧显示 CPU 温度 / 显卡温度 / 网速的轻量小工具。** 单文件 exe（85 KB），免安装、免运行库、几乎不占 CPU。

**下载**：[TaskbarLite.exe](dist/TaskbarLite.exe) ｜ [Releases](https://github.com/lastbbm/Taskbarlite/releases)（单文件，双击即用）

![任务栏效果](docs/taskbar.png)

```
CPU  73°C   ↓387B/s
GPU  54°C   ↑  0B/s
```

- 两列布局（温度一列、网速一列），可切回单行
- 背景全透明，自动跟随任务栏配色 / 深色浅色主题
- **自己占一块位置**：任务栏占满时程序按钮也不会压到读数上（右键可关掉）
- 左键无反应，右键出菜单：文字大小、刷新间隔、显示项、开机自启、位置微调、诊断
- 温度来源自动选择最优（戴尔/联想/华硕/惠普 EC、NVIDIA、AMD、ACPI…），读不到会显示 `--`
- 支持 Windows 10 / 11，系统自带 .NET Framework 即可运行

## 运行

双击 `dist/TaskbarLite.exe` 即可。启动时会请求一次管理员权限（原因见下），托盘图标左侧就会出现读数。

| 操作 | 结果 |
| --- | --- |
| **右键**点击读数（整块区域，含文字之间的空白） | 打开设置菜单 |
| 左键点击读数 | 什么也不做（不会抢焦点、也不会有任何反应） |
| 菜单 → 文字大小 | 11 / 13 / 14 / 16 / 18 / 22 px，或放大 / 缩小逐级调 |
| 菜单 → 开机自动启动 | 写入任务计划程序（最高权限，开机不弹 UAC） |
| 菜单 → 分两列显示 | 两列 / 单行切换 |
| 菜单 → 预留任务栏位置 | 打开 / 关闭"给自己占一块位置"；关掉后程序按钮可以排到读数下面 |
| 菜单 → 位置微调 | 左右各微调 10px，或恢复默认 |
| 菜单 → 刷新间隔 | 0.5 / 1 / 2 / 5 秒 |
| 菜单 → 诊断信息 / 读不到温度？ | 查看每个温度来源的探测结果、排查建议 |
| 菜单 → 退出 | 关闭程序 |

> 菜单是 Win32 原生弹出菜单（不是 WinForms 的 ContextMenuStrip）。因为这个读数窗口是
> `WS_EX_NOACTIVATE` 的覆盖层、进程平时不持有前台权限，WinForms 的下拉菜单在这种窗口上
> 收不到点击（悬停高亮正常，但点菜单项无效）。原生模态菜单没有这个问题。

设置保存在 `HKCU\Software\TaskbarLite`，删除该键即恢复默认。

## 温度来源（自动选择最优）

内置多个来源，启动时逐个探测，**自动挑"可用且读数合理"里优先级最高的那个**；某个来源中途失效（比如独显休眠）会自动换下一个。右键「诊断信息」能看到每个来源是否可用、当前用的是哪个。

| 优先级 | 来源 | 覆盖 | 说明 |
| --- | --- | --- | --- |
| 3 | NVIDIA NVML（`nvml.dll`） | N 卡（含笔记本独显） | 驱动自带，显卡温度最准；独显休眠时先显示 `--`，唤醒后自动恢复 |
| 4 | AMD ADL（`atiadlxx.dll`） | A 卡 / Ryzen APU | `PMLog` 遥测（RDNA 及以后）→ `OverdriveN` → `Overdrive5`，全部只读 |
| 5 | ASUS ATKACPI（EC） | ROG / 天选 / TUF / 幻 / Ally | `\\.\ATKACPI` + `DSTS`（device `0x00120094` / `0x00120097`），只读 |
| 6 | Dell / Alienware AWCC WMI | 戴尔 G 系列、外星人 | `Thermal_Information` EC 传感器，CPU + 显卡 |
| 7 | Lenovo GameZone WMI | 拯救者 / LOQ / IdeaPad Gaming | `GetCPUTemp` / `GetGPUTemp`；2025+ 机型自动改走 `LENOVO_OTHER_METHOD` |
| 8 | HP InstrumentedBIOS | 惠普商用机（EliteBook / ProBook / Z） | `HP_BIOSNumericSensor`；消费级暗影精灵一般没有 |
| 10 | LibreHardwareMonitor / OpenHardwareMonitor 的共享 WMI | 任意品牌（只要装了并运行） | 直接读 `root\LibreHardwareMonitor` / `root\OpenHardwareMonitor`，**换品牌也精确** |
| 50 | ACPI 热区（`MSAcpi_ThermalZoneTemperature`） | 部分台式机 / 笔记本 | 系统通用近似值，可能偏高偏低 |
| 60 | 性能计数器热区（`ThermalZoneInformation`） | 部分 Intel 平台 | 同上，近似值 |
| — | 网速 | 全平台 | `iphlpapi!GetIfTable`，与温度无关 |

每条都是独立探测、失败静默跳过；某个来源中途失效（独显休眠等）会自动重选。右键「诊断信息」能直接看到每个来源的探测结果和最终采用哪个。

## 各品牌实测/预期覆盖

| 机型 | CPU 温度 | 显卡温度 |
| --- | --- | --- |
| 戴尔 G 系列 / 外星人 | ✅ EC | ✅ NVML（独显）/ EC |
| 联想拯救者 / LOQ / IdeaPad Gaming | ✅ GameZone | ✅ NVML（独显）/ GameZone |
| 华硕 ROG / 天选 / TUF / 幻 / Ally | ✅ ATKACPI | ✅ ATKACPI（读得到就是 EC 值）/ NVML（独显） |
| 惠普商用（EliteBook / ProBook / Z） | ⚠️ 有传感器，但厂商值本身有偏差（实测 −6~+8°C） | ⚠️ 同上 |
| 惠普暗影精灵 / 光影精灵 | ❌ 没有用户态接口（装 LHM 即可） | ✅ NVML / ADL（独显） |
| 微星 / 机械革命 / 神舟 / 宏碁 Nitro | ❌ 厂商不提供（接口跟着自家控制中心驱动走） | ✅ NVML / ADL（独显） |
| 任意品牌 + 运行 LibreHardwareMonitor | ✅ | ✅ |
| 纯核显机器 | 见上面几行 | ❌ Intel 核显没有用户态温度接口 |

**为什么不是"随便哪台机器都能读温度"**：Windows 没有通用的用户态温度接口。要在任意品牌上都拿到精确值必须装内核驱动，而开了「内存完整性（HVCI）」的机器会把通用驱动方案（WinRing0 一类）拦掉。所以这里的策略是：能用厂商接口就用厂商接口，其次用 ACPI 近似，实在没有就老实显示 `--`，并允许借道 LibreHardwareMonitor / OpenHardwareMonitor。

## 兼容性

| 项目 | 支持情况 |
| --- | --- |
| Windows 11 | 支持（24H2 / 25H2 实测） |
| Windows 10 | 支持（1809 及以上）。任务栏只有 40px 高时，两列布局会**按任务栏高度自动缩字号**；开了「小任务栏按钮」（30px）也装得下 |
| Windows 8.1 / 7 | 未测试，不保证 |
| 32 位系统 | 能运行（AnyCPU），但 NVML 等厂商 64 位接口不可用，温度靠 WMI / ACPI |
| .NET | 仅用系统自带 .NET Framework 4.x，免安装 |
| 任务栏位置 | 底部/顶部均可；竖排任务栏（左右）会自动隐藏读数 |
| 多显示器 | 只挂在主显示器的任务栏上 |
| 高 DPI | 按任务栏所在显示器 DPI 自动缩放（100%~200% 实测） |
| 浅色/深色主题 | 自动跟随（含「强调色显示在任务栏」） |

首次运行如果被 SmartScreen 拦下，点「更多信息 → 仍要运行」即可（exe 没有数字签名）。

## 为什么需要管理员权限

CPU/显卡的厂商 EC 接口（戴尔 AWCC、联想 GameZone）和 ACPI 热区在 Windows 上都被限制为**仅管理员可查询**（非管理员返回「拒绝访问」）。程序的处理方式：

1. 启动时若是普通权限，自动请求一次 UAC 提权（可拒绝，拒绝后仍显示网速，温度显示 `--`）；
2. 「开机自动启动」用**任务计划程序 + 最高权限 + 登录触发**，所以开机时不会弹 UAC；
3. 菜单里可关闭「启动时请求管理员权限」，以普通权限运行。

## 数据来源汇总

| 数据 | 接口 | 需要管理员 |
| --- | --- | --- |
| CPU 温度 | 上表按优先级自动选（NVML 只用显卡 → CPU 主要靠厂商 EC / LHM / ACPI） | 多数情况是 |
| 显卡温度 | NVML → 厂商 EC 传感器 → LHM/OHM → 无 | 否（NVML）/ 是（EC） |
| 网速 | `iphlpapi!GetIfTable`（`MIB_IFROW`），按速率挑活动网卡，排除 loopback / tunnel / 未连接 | 否 |

## 资源占用（实测）

| 指标 | 数值 |
| --- | --- |
| CPU | 60 秒平均 **0.17%**（单核），约 0.011% 整机 |
| 内存 | 工作集 ~61 MB，私有 ~45 MB（裸 WinForms 基线约 22 MB，其余主要是 WMI/System.Management 与本进程 GDI+） |
| 启动 | 从双击到读数出现约 **0.3 秒**（含 9 个温度来源的探测） |
| exe 体积 | 85 KB（单文件，无外部 DLL） |
| 刷新 | 网速 1 秒一次；温度 2 秒一次（可调）；另有 200ms 的 z 序看门狗（只做几次 `GetWindow` 判断，被盖住才置顶）和 100ms 的占位核对（只读一个矩形，被改回去才 `SetWindowPos`） |

温度每次读取约 6ms（WMI 调用），所以默认每 2 秒读一次；网速读取是 3µs 级的系统调用。

## 实现要点

- **定位**：`FindWindow("Shell_TrayWnd")` 取任务栏矩形，`FindWindowEx(..., "TrayNotifyWnd", ...)` 取托盘区左边界，窗口右对齐到它左侧 3px，垂直居中；每秒重新核对一次，任务栏位置 / 尺寸 / 显示器变化后自动跟随。
- **占位（不被程序按钮压住）**：读数窗口是覆盖层，本身不占任务栏布局，任务栏按钮会一路排到它后面，任务栏占满时按钮就压在读数文字上。所以这里对任务栏内部的任务按钮列表（`MSTaskListWClass`）做一次 `SetWindowPos`，把它的宽度收到读数窗口左边界，explorer 就只在这块宽度里排按钮，右边那段自然空出来只属于读数。只对别人的窗口发公开的 `SetWindowPos`，**不碰 rebar band、不注入进程**，所以不会像插 band 那样把 explorer 搞崩。explorer 每次重排任务栏（新开 / 关闭程序、改 DPI）都会把宽度改回去，所以另有一个 100ms 的轻量核对：读一个矩形，被改回去了才再收窄（实测新开窗口时按钮最多闪 25~50ms 就收回去）。退出、切到竖排任务栏、关掉这个开关时都会还原宽度。
- **边界对齐**：任务栏按钮是从左往右一个个排的，宽度按按钮数量和标题长度算，超出按钮区的部分直接被裁掉。如果收窄后的边界正好切在某个按钮中间，读数左边就会留一条按钮残边——看上去还是"程序钻到读数下面"。所以收窄之后会用 MSAA（`AccessibleObjectFromWindow` + `IAccessible.accLocation`）读一遍按钮的真实矩形，**裁剪到按钮中间时把边界挪到那个按钮的左边界**，最多修正 3 次；MSAA 失败就退回原来的宽度，绝不影响读数本身。
- **不会被任务栏盖住**：explorer 每次被点击/激活都会把自己重新顶到最前面（隐藏掉我们的覆盖层）。所以单独有一个 200ms 的看门狗，只做一次 z 序判断（`GetTopWindow` + `GetWindow(GW_HWNDNEXT)` 找到我们和任务栏谁在上面），**被盖住时才**重新置顶——既不会和任务栏抢 z 序闪屏，也不会出现"点一下任务栏读数就消失"。
- **窗口**：`WS_POPUP` + `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_LAYERED`，不进 Alt+Tab、不抢焦点、不占任务栏按钮；点它不会把前台窗口顶掉。
- **菜单**：原生 `TrackPopupMenuEx`（模态），弹菜单期间停掉刷新定时器并临时允许前台，关闭后立刻把焦点还给原来的窗口。
- **绘制**：GDI+ 渲染到 32bpp 位图 → 手动预乘 alpha → `UpdateLayeredWindow`，所以文字边缘和任务栏背景是真正的透明融合。
- **整块都能点**：分层窗口对 `alpha == 0` 的像素是"鼠标穿透"的（只有文字笔画能点中，很难点）。所以背景不用全透明，而是填 `alpha = 1` 的黑——视觉上看不出（0.4% 黑，实测任务栏底色差 1~2/255），但整块矩形都能接右键。
- **不跳字**：数值右对齐在固定槽宽内（温度按 `100°C`、网速按 `999K/s` 预留），数字位数变化时布局不抖动。
- **DPI**：清单里声明 `PerMonitorV2`，按任务栏所在显示器的 DPI 自行换算字号与尺寸。
- **自动隐藏任务栏**：检测到任务栏收起时自动隐藏读数。

## 编译

需要 Windows 自带的 .NET Framework 4.x 编译器（无需安装 .NET SDK / Visual Studio）：

```powershell
.\build.ps1            # 输出 dist\TaskbarLite.exe
.\build.ps1 -Run       # 编译并启动
```

重新生成图标（可选，需要 Python + Pillow）：`python tools\make_icon.py`

源码两个文件：[`src/TaskbarLite.cs`](src/TaskbarLite.cs)（界面 / 任务栏窗口 / 菜单 / 网速）和 [`src/TempSources.cs`](src/TempSources.cs)（温度来源插件层），C# 5 语法以兼容系统自带 `csc.exe`。

调试参数：

```powershell
TaskbarLite.exe --selftest          # 无界面自检，输出 dist\selftest.txt（含所有温度来源的探测结果）
TaskbarLite.exe --shot out.png      # 只渲染一张预览图
TaskbarLite.exe --no-elevate        # 不提权，直接以普通权限运行
```

## 已知限制

- 只显示在**主显示器**的水平任务栏上（竖排任务栏、副屏任务栏不显示）。
- 任务栏真的排满时，占位必然要让出整块的位置，所以最右边的一两个按钮会显示不出来（等于把那个位置让给了读数）。不想要就右键关掉「预留任务栏位置」。
- 占位依赖任务栏里的 `MSTaskListWClass`（Win10 / Win11 都有）。系统改了任务栏内部结构、找不到它的时候，程序照常显示，只是不再占位。
- 用任务管理器**强制结束**进程时，"还原宽度"这一步不会执行；任务栏被收窄的那块会在下一次任务栏重排（开 / 关一个程序窗口）时自动恢复。
- 没有厂商 EC 接口、也没装 LibreHardwareMonitor 的品牌机，CPU 温度可能只能给 ACPI 近似值或显示 `--`（见上文"温度来源"）。
- 不开「开机自动启动」时，每次手动启动都会请求一次管理员权限。

## 参考

- [zhongyang219/TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor)：任务栏窗口定位 / 托盘区避让 / DPI 处理的参考实现
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)：其 WinRing0→PawnIO 的迁移说明证明了「驱动读温度」在开了内存完整性的机器上不可行；`Interop/AtiAdlxx.cs` 是 AMD ADL 的 P/Invoke 参照
- [Linux kernel: alienware-wmi](https://docs.kernel.org/wmi/devices/alienware-wmi.html)：Dell AWCC WMI 协议（`Thermal_Information` 各操作码）
- [tcc-g15](https://github.com/AlexIII/tcc-g15)：Dell G15 上该 WMI 接口的社区逆向成果
- [Linux kernel: lenovo-wmi-gamezone](https://docs.kernel.org/wmi/devices/lenovo-wmi-gamezone.html) / [lenovo-wmi-other](https://docs.kernel.org/wmi/devices/lenovo-wmi-other.html)：联想 GameZone / OtherMethod 的 MOF 与方法号
- [LenovoLegionToolkit](https://github.com/LenovoLegionToolkit-Team/LenovoLegionToolkit)：`GetCPUTemp`/`GetGPUTemp` 的实际调用方式
- [seerge/g-helper](https://github.com/seerge/g-helper)（`app/AsusACPI.cs`、`app/Gpu/AMD/AmdAdl2.cs`）：华硕 ATKACPI 的 `DSTS` 结构与温度 device id、AMD PMLog 的最小用法
- [Linux kernel: hp-wmi-sensors](https://docs.kernel.org/hwmon/hp-wmi-sensors.html)：HP `HP_BIOSNumericSensor` 的字段与单位换算规则
- [NVIDIA NVML](https://developer.nvidia.com/nvidia-management-library-nvml)：`nvmlDeviceGetTemperature`
- [Kyome22/RunCat365](https://github.com/runcat-dev/RunCat365)：另一种思路（改托盘图标动画），非任务栏内嵌
