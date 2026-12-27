# 贡献指南

## 开始前

请用中文说明要解决的现象、客户端版本、系统版本和复现步骤。使用模拟数据或打码后的局部截图。若涉及泄露凭据或误点风险，请勿在公开讨论中贴出敏感内容。

## 代码结构

| 文件 | 负责的内容 |
| --- | --- |
| `src/Assistant.cs` | 程序入口、本地记录、计划任务、每日重试判断 |
| `src/ClientPaths.cs` | 安装信息查找、路径校验和本地自选位置 |
| `src/ClientMenu.cs` | 读取 Windows 辅助功能控件，识别指定客户端 |
| `src/DailyClaim.cs` | 根据菜单文字决定下一步，避免重复提交 |
| `src/Dashboard.cs`、`src/*.xaml` | 窗口、签到状态、设置及按钮 |
| `src/Tests.cs` | 隔离测试与模拟预览图 |

## 验证修改

用 Visual Studio 2022 打开项目。日常使用不需要命令行。开发者也可以在 Visual Studio 开发者终端执行以下离线测试。

```powershell
msbuild AutoCheckin.csproj /t:SelfTest /p:Configuration=Release
```

成功后会在生成目录留下模拟预览图。若测试失败，错误信息保存在生成目录的 `AutoCheckin.exe.test.txt` 中。该文件可能包含本机路径，不要提交。

- 修改状态判断时，请覆盖已经签到、需要登录、找不到按钮、同名按钮、跨日和重复运行等情形。
- 保持「检查状态」不会提交领取。不要用真实领取或账号密码作为构建和测试的前置条件。
- 更新预览图时，只使用测试生成的图片，先人工检查再复制到 `docs/preview.png`。
- 提交前确认变更中没有本机用户目录、令牌、个人截图、编译输出或运行记录。

## 制作发布包

将 Release 构建的 `AutoCheckin.exe`、根目录的 `LICENSE` 和 `docs/使用说明.txt` 放到同一目录，再压缩为 Windows 运行包。源码单独归档。请勿把 `bin`、`obj` 或个人状态目录上传到源码仓库。
