# 改动说明（基于 GameTrans 2.1.1，MIT，原作者 ab-Royo）

本 PR 只做一件事：多翻译接口。界面布局、皮肤、卡片排版均保持原版，
仅在原设置页「模型接口」卡、原启动页「运行状态」卡内增加对应设置项。

- 翻译引擎四档：DeepSeek AI（默认，需 API Key，直接看图）/ Google 免费翻译 /
  微软免费翻译（免 Key，F8 先用 Windows OCR 认字再翻译）/ 自定义 AI
  （OpenAI 兼容接口）。设置页与启动页均有引擎下拉，托盘菜单也可切换，
  切换后气泡提示并立即保存；各引擎配置独立保存、互不覆盖。
- 自定义 AI：设置 → 模型接口 → 自定义 AI 接口，可保存多个接口
  （名称 / Base URL / API Key / 模型名，增删改、选中即当前使用）；
  预置 Gemini、通义千问、智谱、OpenRouter、本地 Ollama 模板，
  选模板只新增接口、绝不覆盖已保存接口与 Key（Key 用户自己填，
  DPAPI 加密保存）；DeepSeek 与自定义 AI 分区、各自测试按钮只测自己；
  API 区可单独保存，新增 / 切换 / 删除接口与关窗口时自动落盘。
- 远程自定义接口强制 HTTPS：非 https 的远程地址在保存、测试与实际调用时
  都会被拦截并给出中文说明，防止 API Key 明文外泄；
  本地回环（localhost / 127.0.0.1，如 Ollama）允许 HTTP 且可不填 Key。
- 切换引擎热键默认不绑定：设置 → 热键与识别区域保留录制项，
  用户可自行绑定或清除；不绑定时用启动页 / 托盘菜单切换。
- 网络诊断（托盘）与启动页网络状态跟随当前引擎探测
  （DeepSeek / Google / 微软 / 当前自定义接口），切换引擎后自动重新探测，
  不再固定探测 DeepSeek。
- F8 免费模式需对应语言的 Windows OCR 语言包；Google 需代理节点可达
  （走系统代理）。F9 输入翻译四引擎均支持，复制剪贴板行为不变。
- 旧配置兼容：无 provider 字段时默认 DeepSeek，行为与旧版一致；
  目标框架改为 net9.0-windows10.0.19041.0（为使用 Windows.Media.Ocr），
  仍支持 Windows 10 2004 及更高版本。

新增文件：src/GameTrans/Core/FreeTranslateClient.cs、src/GameTrans/Core/CustomAiTemplates.cs
修改文件：Core/AppSettings.cs、Core/DeepSeekClient.cs、Core/SettingsStore.cs、
Core/HotkeyManager.cs、TrayApp.cs、ApiProbe.cs、UI/SettingsWindow.cs、
UI/StartupWindow.cs、UI/InputWindow.cs、SelfTest.cs、GameTrans.csproj、
README.md、README.en.md

编译：dotnet publish src/GameTrans/GameTrans.csproj -c Release
（Linux 交叉编译需加 -p:EnableWindowsTargeting=true）
