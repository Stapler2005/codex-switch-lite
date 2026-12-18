<p align="center"><img src="docs/logo.png" width="106" alt="Codex Switch Lite"></p>
<h1 align="center">Codex Switch Lite</h1>
<p align="center"><b>Switch between your original Codex sign-in and multiple API providers on Windows.</b><br>Bring a URL and a key. The app can find a model and check what it supports (｡･ω･｡)ﾉ</p>
<p align="center"><a href="https://github.com/Stapler2005/codex-switch-lite/releases/latest/download/CodexSwitchLite-Windows.zip"><img src="docs/download-en.png" width="284" alt="Download for Windows"></a></p>
<p align="center"><a href="README.md">简体中文</a> · <b>English</b> · <a href="docs/demo.mp4">15-second demo</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="LICENSE">MIT</a></p>
<p align="center">v1.5.1 · Stapler2005 · Windows x64 · .NET Framework 4.8 · Unofficial project</p>

![Add a provider, check reasoning and image input, choose the optional Ultra preset, then switch back](docs/demo.gif)

<p align="center"><sub>Real v1.5.1 controls with a mock provider and sample key. Waits are shortened. Replace the demo address (127.0.0.1) with your provider’s API URL.</sub></p>

## Pick your first step

- **New provider?** Enter the API URL and key, click **检测可用思考档位** and review the suggested model and cost before you run any checks.
- **Skip inference charges?** Leave the model blank and choose **识别并保存** to fetch the model list only.
- **Two keys for one endpoint?** Give each profile its own name, model and reasoning setting. Switch back to restore your original preferences.

**New in v1.5.1:** A successful Max check makes Ultra available as an optional local preset. That saves one request and leaves the choice to you. Automatic collaboration remains unverified. [How detection works](#reading-detection-results).

<a id="download"></a>

## Download

Under **Releases → Latest → Assets**, choose **CodexSwitchLite-Windows.zip**. Extract the ZIP and open **CodexSwitchLite.exe**. The interface is in Simplified Chinese. No installer, Python or Visual Studio is needed.

Use Windows 10 or 11 x64, .NET Framework 4.8 and a Codex version that supports command-based provider authentication. Opening or closing Codex from the app targets the packaged Windows desktop client. The executable is unsigned. To verify a release, compare the archive hash with the SHA256.txt attached to the same release.

## Connect a provider

1. Exit any older switcher window. Codex may keep running while you edit a provider. Select **新增中转站** (Add provider).
2. Enter the API URL and key. For a bare hostname the app assumes HTTPS and appends `/v1`. If the service uses a different prefix, enter its full API base URL. Always check the destination before sending credentials.
3. Select **检测可用思考档位** (Detect available reasoning levels). If the model is blank, review the suggested model and cost prompt. Select **保存站点** to save the result. You can also choose **获取模型** or type a model ID first. To skip inference, use **识别并保存** with a blank model.
4. Check the chosen model. **测试连接** (Test) sends a short request after confirmation and can cost money. The test requires a complete text response from the non-streaming Responses endpoint. It does not check tool use or streaming.
5. Let current tasks finish and exit Codex. Click **切换** (Switch) next to the provider and **打开 Codex** (Open Codex). For edits to an active provider, click **应用更新** (Apply changes) after Codex exits.

<p align="center"><img src="docs/quick.png" width="510" alt="API URL and key with the model left blank"></p>

## Model selection and reasoning

Discovery requests `GET /models` from the chosen API base. It prefers the previous selection, the provider's suggestion, your current model and coding-oriented candidates. Obvious audio, image and embedding models are skipped for automatic suggestions. A listing does not guarantee permission, affordability or Responses compatibility. Chat Completions alone is insufficient.

| Setting | What it means |
| --- | --- |
| 自动 (Auto) | Do not set a fixed reasoning effort. This is the default for new providers. |
| 沿用 (Inherit) | Keep the original effort from official mode. |
| Advertised levels | Show recognized levels for the selected model, with a trusted local catalog taking precedence over online hints. |
| 手动指定档位 (Manual) | When the service omits levels, opt in to Low, Medium, High, XHigh, Max or Ultra. Availability is unverified. The regular connection test mirrors the local Codex Ultra preset by sending max. |
| 高级设置 (Advanced) | Optionally rename a provider or select an existing Codex catalog JSON. Keep it in place. A plain model list is not a full catalog. |

For two keys on one endpoint, save each under a different name. **沿用同站目录** (Reuse local catalog) appears when the exact API base URL and selected model match another saved profile with a local catalog. Saving makes an independent JSON copy and enables local menu entries without copying credentials. Clear the catalog to return to the provider's last fetched model list.

### Reading detection results

**检测可用思考档位** checks one provider, key and model. After confirmation it sends **up to six potentially billable requests**: Low, Medium, High, XHigh, Max and one randomly generated image. No user files are uploaded. Stop cancels pending requests; sent requests may be charged.

- Only complete replies that match the expected answer, model ID and effort qualify. The response does not measure actual reasoning. See **查看检测详情** for individual results.
- **A confirmed Max unlocks an optional local Ultra preset.** Detection never sends a separate `ultra` request or automatically switches your default to Ultra. The Codex build tested locally sent `max` for both choices. **Automatic collaboration remains unverified.**
- If v1.5.0 saved a successful Max check for this model, use **编辑** (Edit), optionally choose Ultra, and click **保存站点** (Save) without retesting. For the active provider, exit Codex and click **应用更新**. Cancel leaves the old profile and catalog intact.
- A correct color sequence verifies visual input. Only explicit unsupported-image errors count as negative; other results remain inconclusive. Authorization failures and rate limits stop the run and preserve previous settings.
- Saving generates a private copy from an exact local model match where available. Without a matching template, detections are saved but the Codex menu and image configuration may be limited. Save does not switch the active configuration. Run detection again after changing the key or model.

<p align="center"><img src="docs/detected.png" width="510" alt="Five verified levels and an optional Ultra preset, with the image check passed"></p>

## Return or recover

Use **官方模式 → 切换** for normal use. It restores the remembered model and reasoning preferences, using your existing sign-in. It does not check subscription status. **还原备份** replaces the full configuration with an encrypted backup. **恢复初始配置** restores the initial snapshot, including unrelated settings as they were at the time. Both save the current configuration first. An initially missing file is represented by empty configuration content.

Switching and restoring are blocked while relevant Codex or ChatGPT processes are detected. Check the system tray and terminal sessions. Unknown providers, explicit profiles and conflicting configuration can also prevent a switch. Return to official mode before downgrading or removing the switcher. Older versions may not preserve new settings.

<p align="center"><img src="docs/panel.png" width="550" alt="Active demo provider in the main window"></p>

## Privacy and storage

The app uses `CODEX_HOME` or `%USERPROFILE%\.codex`. It edits `config.toml` and leaves `auth.json` alone. New keys are not stored as plaintext in the configuration. Old configurations may still contain old keys. Do not share these files.

- `config-versions/switcher-data/`: profiles, historical bindings and the local RelayAuth helper executable. Keep these while a provider is active.
- `config-versions/switcher-data/catalogs/`: independent copies of detected or reused catalogs. History may reference these files.
- `config-versions/switcher-history/`: encrypted configuration backups.
- `config-versions/switcher-initial.dpapi`: the initial snapshot created when first leaving official mode on new setups.

Windows DPAPI protects data for the current Windows account. It does not protect against malicious software running as you. Deleting a profile retains historical bindings for restoration and does not revoke the key. Revoke leaked credentials with the provider. When using a third-party provider, your requests, including code and conversation content, go to that provider.

## Build and verify

In PowerShell at the repository root:

~~~powershell
.\build.ps1                       # Compile CodexSwitchLite.exe
.\build.ps1 -Test                 # Run core checks and compile the UI test runner
python -X utf8 workflow.py       # Local HTTPS and WPF workflows
python -X utf8 loopback.py       # Optional local Codex CLI integration
.\scripts\package.ps1            # Build the portable ZIP and SHA256.txt
.\scripts\smoke.ps1 -PackageDirectory .\release
~~~

The build uses the .NET Framework compiler and embeds the interface, icon and Tomlyn. Python tests require Python 3.11+; the UI suite also needs cryptography and Pillow. The optional integration test needs a compatible codex.exe on PATH. The tests use isolated directories and sample credentials. Close existing switcher instances before the ZIP startup check.

On GitHub, the Windows workflow compiles and tests the app, then opens the packaged binary on a separate Windows runner. Branch pushes do not publish. A matching version tag or an explicit publish run from the default branch releases the tested ZIP after both jobs succeed.

This is my first little project on GitHub. If it saved you a config edit, a star would make my day (˶ᵔ ᵕ ᵔ˶)

[Report a problem](https://github.com/Stapler2005/codex-switch-lite/issues) with your Windows and app versions, the steps you took and the error message. Redact keys and personal paths, and keep your full configuration private.

Code by **[Stapler2005](https://github.com/Stapler2005)** under the [MIT license](LICENSE). Bundled Tomlyn 0.19.0 retains its [own license](lib/License.txt). The app icon is adapted from a user-provided AI-generated illustration. Third-party marks belong to their respective owners.
