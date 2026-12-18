<p align="center"><img src="docs/logo.png" width="106" alt="Codex Switch Lite"></p>
<h1 align="center">Codex Switch Lite</h1>
<p align="center"><b>在 Windows 上，一键切换 Codex 官方模式和多个中转站。</b><br>填好地址和密钥，选模型、测档位的事就交给助手吧 (｡･ω･｡)ﾉ</p>
<p align="center"><a href="https://github.com/Stapler2005/codex-switch-lite/releases/latest/download/CodexSwitchLite-Windows.zip"><img src="docs/download-zh.png" width="284" alt="下载 Windows 便携版"></a></p>
<p align="center"><b>简体中文</b> · <a href="README.en.md">English</a> · <a href="docs/demo.mp4">15 秒演示</a> · <a href="CHANGELOG.md">更新记录</a> · <a href="LICENSE">MIT</a></p>
<p align="center">v1.5.1 · Stapler2005 · Windows x64 · .NET Framework 4.8 · 非官方项目</p>

![用地址和密钥添加中转站，检测思考档位和图片输入，选择 Ultra 本地预设，再切回官方模式](docs/demo.gif)

<p align="center"><sub>这是 v1.5.1 的实际界面，演示使用模拟密钥并压缩了等待时间。画面里的 127.0.0.1 只通往本机测试站，使用时请填自己的 API 地址。</sub></p>

## 让助手帮你试，还是自己选？

- **第一次接入**：只填 API 地址和密钥，点「检测可用思考档位」。先看推荐模型和费用，再决定要不要测。
- **先省下测试费**：模型留空，点「识别并保存」。助手只查模型列表，不发推理请求。
- **同一站有两把 Key**：用不同名字分别保存，各自选模型和档位。切回官方模式时，原来的设置也会回来。

**v1.5.1 的小变化**：检测到 Max 后，就可以选 Ultra 本地预设啦。少发一次请求，也不会替你改选 Ultra。自动协作能力尚未验证。[检测结果怎么看？](#检测结果怎么看)

<a id="download"></a>

## 下载与运行

在仓库的 **Releases → Latest → Assets** 下选择 **CodexSwitchLite-Windows.zip**，解压并运行 **CodexSwitchLite.exe**。源码压缩包不含可运行的程序。

## 第一次使用

使用 64 位 Windows 10 或 11、.NET Framework 4.8 和支持命令式认证的 Codex。打开、关闭按钮针对 Windows 打包安装的 Codex 桌面版。助手无需安装，也不需要 Python 或 Visual Studio。

1. 退出旧版助手，双击发行包里的 `CodexSwitchLite.exe`。可以先让 Codex 继续工作。
2. 选择 **新增中转站**，核对域名后填入 API 地址和该站的 API Key。只给网址填域名会默认使用 HTTPS 和 `/v1`；有自定义前缀时请填写站方给出的完整 API 根地址。密钥只放在密钥栏。
3. 点 **检测可用思考档位**。模型留空时先获取列表，核对弹窗中的推荐模型和费用后确认。查看结果，点 **保存站点**。也可先用 **获取模型** 自选模型，或手填准确 ID。只想保存、不发推理测试时，直接点 **识别并保存**。
4. 核对主界面显示的模型。需要验证时点站点右侧的 **测试连接**，确认后会发一条简短消息，可能产生费用。
5. 等手头任务结束，关闭 Codex，等到主界面提示可以修改配置，再点击该站的 **切换**，最后点 **打开 Codex**。编辑使用中的站点后，点 **应用更新** 生效。

<p align="center"><img src="docs/quick.png" width="510" alt="填写 API 地址和密钥，模型可以留空"></p>

## 自动识别到什么程度？

| 看到的结果 | 怎么选 |
| --- | --- |
| 站点返回了模型列表 | 优先保留已选模型；新站点优先考虑接口推荐、当前模型和名称带 Codex 的候选。过滤明显的图片、音频、嵌入等模型，供自动选择使用。推荐不代表价格最低或一定有调用权限。 |
| 没有模型列表，或只有非文本候选 | 向服务商确认准确的模型 ID，直接填入模型栏并保存。无需自己做 JSON。 |
| 接口或本地目录列出了档位 | 编辑时按所选模型显示助手认识的档位。新站默认用“自动”，不强制写入思考强度；“沿用”则保留官方模式的档位。 |
| 接口未声明档位 | 建议选“自动”。确认站点支持时可选“手动指定档位”，候选为 Low、Medium、High、XHigh、Max、Ultra。候选不表示服务商已验证支持。 |
| 需要自定义 Codex 菜单 | 在高级设置里选可信的本地 Codex 模型目录 JSON；保留原文件位置。它优先于在线信息。普通模型列表不是完整的 Codex 目录。 |

<p align="center"><img src="docs/detected.png" width="510" alt="检测示例：接口确认五档和图片输入，另可选 Ultra 本地预设"></p>

**识别并保存** 只请求所填服务的 `GET /models`，不自动发送推理消息。**测试连接** 使用 `POST /responses` 的非流式文本请求；仅支持 Chat Completions 的站点不能直接替代。测试成功只说明这次请求收到了完整文本，不保证流式输出、工具调用或所有档位可用。普通连接测试按本机 Codex 的 Ultra 预设发送 `max`。勾选显示档位只修改本地显示偏好，最终菜单还取决于客户端与模型目录。

### 同一个地址使用第二把密钥

保留旧站，另建一个名称不同的站点。已有记录只需编辑，无需重填已保存的密钥。同一 API 根地址、同一模型有本地目录时，可点 **沿用同站目录**。保存时会复制独立的目录并勾选显示全部档位，默认强度仍可选“自动”。新旧密钥权限可能不同。本地目录只列出其中的模型；清除目录即可恢复该站最近获取的模型列表。

### 检测结果怎么看？

**检测可用思考档位** 只测当前站点的一把密钥和一个模型。确认后最多发送 **6 次可能计费的请求**：Low、Medium、High、XHigh、Max 各一次，再测一次图片输入。图片是程序生成的随机色块，不读取个人图片。点“停止”会取消后续请求，已发出的请求仍可能计费。

- 只有完整回答符合要求、模型 ID 和档位都一致，才算接口确认。可在 **查看检测详情** 中核对结果。接口回报不能证明后台实际算力。
- **Max 通过后，可选 Ultra 本地预设。** 助手不会单独测试 `ultra`，也不会自动把默认档位改为 Ultra。本机测试的 Codex 在这两档都发送 `max`。**自动协作能力尚未验证。**
- 如果 v1.5.0 已保存该模型的 Max 通过记录，直接点 **编辑**，按需选择 Ultra，再点 **保存站点**，无需重复检测。当前站点需等 Codex 退出后点 **应用更新**。取消编辑会保留原记录和目录。
- 图片顺序正确才标记“已通过”。明确拒绝图片时才标记不支持，其他结果记作“未确认”。认证失败或限流会中止，保留原设置。
- 保存时优先使用已选目录、同站同模型目录或本机匹配的 Codex 目录作为模板，写入独立副本。匹配不到时仅保存检测结果和可设置的档位，部分客户端菜单与图片能力无法自动启用。编辑中的结果不会立即切换 Codex。更改密钥或模型后请重新检测。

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
| `config-versions/switcher-data/catalogs/` | 检测或沿用同站目录后保存的本地 JSON 副本，历史配置可能仍在引用 |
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

第一步运行程序检查并编译界面测试程序。后两步使用 Python 3.11+。界面测试需在可交互的 Windows 会话运行并安装 `cryptography` 和 `Pillow`，用于临时证书和校验图片像素。最后一步可选，需要 `codex.exe` 在 PATH 中且支持测试使用的参数。测试只使用演示密钥和隔离配置，输出到 `fixtures/` 与根目录的测试程序、截图无需提交。

主程序源码按功能划分：`App.cs` / `Panel.xaml` 是主窗口，`Editor.cs` / `Editor.xaml` 负责新增与编辑，`Discovery.cs` 和 `Connection.cs` 负责识别与测试，`Relays.cs`、`Config.cs` 和 `Reasoning.cs` 管理加密站点、配置与档位。

## 发布与许可

推送分支时，GitHub Actions 先编译和执行配置、界面测试，再在另一台 Windows 虚拟机上解压并启动 ZIP 中的程序。只有推送与程序版本一致的标签，或在默认分支手动选择发布，两项检查都通过后才会创建 Release。校验下载文件时请使用同一 Release 附带的 SHA256.txt。

<details>
<summary>查看主窗口</summary>

<p align="center"><img src="docs/panel.png" width="550" alt="已切换到演示站点的主界面"></p>

</details>

这是我第一次把自己的小工具放到 GitHub 上。如果它帮你少改了一次配置，欢迎点个 Star，让我知道它也帮到了你 (´▽｀ʃ♡ƪ)

遇到问题？欢迎到 [Issues](https://github.com/Stapler2005/codex-switch-lite/issues) 留下 Windows 和助手版本、操作步骤、报错文字。请遮住密钥和私人路径，不要上传整份配置。

作者：**[Stapler2005](https://github.com/Stapler2005)**。项目代码采用 [MIT](LICENSE)。随附的 Tomlyn 0.19.0 使用其[原始许可](lib/License.txt)。图标改编自用户提供的 AI 生成插画。第三方标识归各自权利人所有。
