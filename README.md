# SPT 综合修改器

SPT Workbench 是面向 **SPT 5.0.0** 的 Windows 桌面修改器。你可以从角色库存直接打开物品模板，也可以把可添加的官方物品放进角色库存。

## 使用

退出游戏和服务端，备份存档。完整解压发布包，使用 .NET 10 Windows Desktop Runtime 运行 `SPT-Workbench.exe`。首次使用时选择游戏目录和角色。详细步骤和备份位置见 [使用说明](使用说明.txt)。

| 操作 | 生效范围 | 写入时机 |
| --- | --- | --- |
| 修改角色、进度、库存或发送系统邮件 | 当前存档 | 点击「保存存档」 |
| 从物品页加入库存 | 当前 PMC | 回到库存页点击「保存存档」 |
| 应用或还原物品模板 / 战局规则（物资倍率、Boss、保险、藏身处、跳蚤、体能） | 使用该服务端的角色和 AI | 立即写入并同步 `checks.dat`，重启服务端后生效 |
| 浏览 13 张高清分层战术地图 | 仅本地查看（无需加载存档） | 只读查看 |

![角色资料](Preview/Profile.png)

![物品数值](Preview/ItemTuner.png)

## 项目来源与许可

本项目基于两个开源项目进行二次开发，新增统一界面、跨页联动、SPT 5.0.0 适配、写入冲突检查与批量还原。源码和发布包均保留两份 MIT 许可声明。

- 存档模块来自 [SkiTles55/SPT-AKI-Profile-Editor 4.1.1](https://github.com/SkiTles55/SPT-AKI-Profile-Editor/tree/4.1.1)。授权见 [LICENSE](LICENSE)。
- 物品模块来自 [Amoption/SPT-ItemTuner](https://github.com/Amoption/SPT-ItemTuner/tree/07217d5b3c2cf5f4ce1acf78eb61d20f8847b7c0)，保留在主项目的 `ItemTuner` 子目录，授权见 [ItemTuner/LICENSE](SPT-AKI%20Profile%20Editor/ItemTuner/LICENSE)。
- 战术地图矢量图层、点位与中文翻译来自 [01Jeffrey/SPT-DynamicMaps-zh-CN](https://github.com/01Jeffrey/SPT-DynamicMaps-zh-CN)、Tarkov.dev (MIT) 与 Shebuka，保留在 `Maps` 目录及对应许可声明中。
- 本分支将两者编译为同一 WPF 应用，主窗口和分组导航在 `MainWindow.xaml` 和 `Resources/Workbench.xaml`。物品编辑器在 `ItemTuner/TunerPanel.xaml`。界面默认中文，原工程的部分本地化仍供存档页面使用。
- `ServerInstallation` 统一解析和核对服务端目录。全局模板独立写入，存档保存前有冲突检测。新版本存档保存时保留未编辑的生命值精度和藏身处容器。编辑模板后刷新库存使用的尺寸和堆叠信息，同时保留待保存的角色改动。
- 发布包不包括 4.1.1 的辅助模组，也不使用原版的更新检查。ItemTuner 的独立入口和命令行选项未注册到整合版。

## 构建与验证

在 Windows 上安装 .NET 10 SDK 和 PowerShell 7。打开 `SPT-Workbench.slnx`，或在项目根目录运行以下命令。仅构建程序无需本地游戏文件。

```powershell
dotnet build .\SPT-Workbench.slnx -c Release
dotnet publish '.\SPT-AKI Profile Editor\SPT-AKI Profile Editor.csproj' -c Release -o .\publish -p:DebugType=None -p:DebugSymbols=false
```

运行集成测试需要本机已有角色。请把下方示例路径替换为包含 `SPT_Runtime` 的游戏目录。

```powershell
.\Test-Workbench.ps1 -GameRoot 'D:\Games\SPT'
```

测试脚本读取一个已有 PMC 存档、模板和必要的数据库文件，复制到独立临时目录。它要求测试标识与空的 Server.exe 文件，完成后脚本清理临时目录。可追加 `-Package '..\SPT-Workbench-SPT5.0.0.zip'` 使用本地构建的发布包程序集复测。

测试覆盖存档无改动保存、口袋与展示架隔离、空加成列表扩仓、角色切换、外部写入冲突、无效备份拦截、商人声望精度、自动修复停止条件、服务端目录（`Server.exe`/`SPT.Server.exe`）自动识别与路径反推、服务端战局规则写入与基线还原、系统邮件自动拆堆与带勾标记、13 张战术地图加载。界面测试执行保存命令并检查备份、完成弹窗及 18 个页面加载。测试未在游戏内运行，也未遍历所有第三方模组和任务分支。
