<p align="center"><img src="docs/logo.png" width="106" alt="Codex Switch Lite"></p>
<h1 align="center">Codex Switch Lite</h1>
<p align="center">在 Windows 上切换 Codex 原有登录方式和多个中转站。各站独立管理密钥、模型和思考档位。</p>
<p align="center"><a href="https://github.com/Stapler2005/codex-switch-lite/releases/latest/download/CodexSwitchLite-Windows.zip"><img src="docs/download-zh.png" width="284" alt="下载 Windows 便携版"></a></p>
<p align="center"><b>简体中文</b> · <a href="README.en.md">English</a> · <a href="docs/demo.mp4">15 秒演示</a> · <a href="CHANGELOG.md">更新记录</a> · <a href="LICENSE">MIT</a></p>
<p align="center">v1.4.0 · Stapler2005 · Windows x64 · .NET Framework 4.8 · 非官方项目</p>

![填写地址和密钥、识别模型、测试连接、切换并返回官方模式](docs/demo.gif)

演示使用真实界面和本机模拟站点，密钥为演示数据，等待过程经过剪辑。

<a id="download"></a>

## 下载与运行

在仓库的 **Releases → Latest → Assets** 下选择 **CodexSwitchLite-Windows.zip**，解压并运行 **CodexSwitchLite.exe**。源码压缩包不含可运行的程序。

## 第一次使用

使用 64 位 Windows 10 或 11、.NET Framework 4.8 和支持命令式认证的 Codex。打开、关闭按钮针对 Windows 打包安装的 Codex 桌面版。助手无需安装，也不需要 Python 或 Visual Studio。

1. 退出旧版助手，双击发行包里的 `CodexSwitchLite.exe`。可以先让 Codex 继续工作。
2. 选择 **新增中转站**，核对域名后填入 API 地址和该站的 API Key。只给网址填域名会默认使用 HTTPS 和 `/v1`；有自定义前缀时请填写站方给出的完整 API 根地址。密钥只放在密钥栏。
3. 让模型栏保持空白，点 **识别并保存**。助手读取模型列表、用域名命名并推荐一个文本模型。此时只保存站点，不切换 Codex。也可以点 **获取模型**，挑好模型和档位后再保存。
4. 核对主界面显示的模型。需要验证时点站点右侧的 **测试连接**，确认后会发一条简短消息，可能产生费用。
5. 等手头任务结束，关闭 Codex，等到主界面提示可以修改配置，再点击该站的 **切换**，最后点 **打开 Codex**。编辑使用中的站点后，点 **应用更新** 生效。

![只需填写地址和密钥的添加窗口](docs/quick.png)

## 自动识别到什么程度？

| 看到的结果 | 怎么选 |
| --- | --- |
| 站点返回了模型列表 | 优先保留已选模型；新站点优先考虑接口推荐、当前模型和名称带 Codex 的候选。过滤明显的图片、音频、嵌入等模型，供自动选择使用。推荐不代表价格最低或一定有调用权限。 |
| 没有模型列表，或只有非文本候选 | 向服务商确认准确的模型 ID，直接填入模型栏并保存。无需自己做 JSON。 |
| 接口或本地目录列出了档位 | 编辑时按所选模型显示助手认识的档位。新站默认用“自动”，不强制写入思考强度；“沿用”则保留官方模式的档位。 |
| 接口未声明档位 | 建议选“自动”。确认站点支持时可选“手动指定档位”，候选为 Low、Medium、High、XHigh、Max、Ultra。候选不表示服务商已验证支持。 |
| 需要自定义 Codex 菜单 | 在高级设置里选可信的本地 Codex 模型目录 JSON；保留原文件位置。它优先于在线信息。普通模型列表不是完整的 Codex 目录。 |

![示例接口只声明了 Low 和 High 两档](docs/detected.png)

**识别并保存** 只请求所填服务的 `GET /models`，不自动发送推理消息。**测试连接** 使用 `POST /responses` 的非流式文本请求；仅支持 Chat Completions 的站点不能直接替代。测试成功只说明这次请求收到了完整文本，不保证流式输出、工具调用或所有档位可用。助手测试 Ultra 时发送 `max`，不能据此判断它比 Max 消耗更多算力。勾选显示档位只修改本地显示偏好，最终菜单还取决于客户端与模型目录。

## 切回官方与恢复

- 日常切回时点 **官方模式 → 切换**。助手恢复记录的模型、思考档位和菜单偏好，沿用原有登录方式，不判断订阅状态。
- **还原备份** 用指定时间的配置替换当前整份文件。**恢复初始配置** 会回到初始快照，之后新增的其他配置也会被替换。两项操作前都先备份。
- 第一次从官方模式切换时自动留初始快照。全新环境也能使用；没有原文件时，首次切换会创建配置，恢复初始内容对应空配置。兼容已校验的旧版 v0 快照。
- 检测到 Codex 或相关进程仍在运行时，允许管理和测试站点，暂停写入配置和还原。若按钮一直不可用，检查托盘、终端和 ChatGPT 是否仍在运行。遇到未知服务商、显式 profile 或其他无法安全处理的配置，助手会停止切换。
- 回退到旧助手前，请在新版中切回官方模式并退出助手。旧版可能无法保留自动档位等新字段。请勿同时运行多个版本。

## 数据放在哪里？

助手使用 `CODEX_HOME` 指向的目录，默认是 `%USERPROFILE%\.codex`。切换修改 `config.toml`，不改登录文件 `auth.json`。新站点密钥不会作为明文写入配置。已有旧配置和旧备份可能仍包含历史密钥。

| 相对路径 | 内容 |
| --- | --- |
| `config-versions/switcher-data/` | 当前 Windows 用户加密的站点、历史绑定和认证所需的 `RelayAuth-*.exe` 副本 |
| `config-versions/switcher-history/` | 切换或恢复前的加密配置备份 |
| `config-versions/switcher-initial.dpapi` | 新安装首次离开官方模式时保存的初始快照 |

加密使用 Windows DPAPI，不能防范以同一用户身份运行的恶意程序。删除站点保留恢复所需的历史绑定，不会在服务商处撤销密钥。发现密钥泄露请立即在服务商后台作废并换新。使用中转站时，模型请求及其中的代码、对话会发给所选服务商，请只使用信任的地址。卸载前先切回官方模式；使用站点期间不要删除认证副本、历史绑定或所选的目录文件。

## 从源码构建

在 Windows PowerShell 中进入仓库根目录，运行：

```powershell
.\build.ps1
```

脚本调用本机 64 位 .NET Framework 编译器，输出 `CodexSwitchLite.exe`。界面、图标、Tomlyn 和依赖许可已嵌入，无需另放 DLL。发布程序未做代码签名。

## 开发者验证

```powershell
.\build.ps1 -Test
python workflow.py
python loopback.py
```

第一步运行程序检查并编译界面测试程序。后两步使用 Python 3.11+。界面测试需在可交互的 Windows 会话运行并安装 `cryptography`，仅为本机模拟服务临时生成证书。最后一步可选，需要 `codex.exe` 在 PATH 中且支持测试使用的参数。测试只使用演示密钥和隔离配置，输出到 `fixtures/` 与根目录的测试程序、截图无需提交。

主程序源码按功能划分：`App.cs` / `Panel.xaml` 是主窗口，`Editor.cs` / `Editor.xaml` 负责新增与编辑，`Discovery.cs` 和 `Connection.cs` 负责识别与测试，`Relays.cs`、`Config.cs` 和 `Reasoning.cs` 管理加密站点、配置与档位。

## 发布与许可

推送分支时，GitHub Actions 先编译和执行配置、界面测试，再在另一台 Windows 虚拟机上解压并启动 ZIP 中的程序。只有推送与程序版本一致的标签，或在默认分支手动选择发布，两项检查都通过后才会创建 Release。校验下载文件时请使用同一 Release 附带的 SHA256.txt。

<details>
<summary>查看主窗口</summary>

![使用演示数据的主界面](docs/panel.png)

</details>

作者：**[Stapler2005](https://github.com/Stapler2005)**。项目代码采用 [MIT](LICENSE)。随附的 Tomlyn 0.19.0 使用其[原始许可](lib/License.txt)。图标改编自用户提供的 AI 生成插画。第三方标识归各自权利人所有。
