# 改动说明（基于 GameTrans 2.1.1，MIT，原作者 ab-Royo）

本 PR 的主题是多翻译接口；在保留原版视觉风格的前提下，按维护者反馈调整了
设置页、启动页与 F9 输入窗口的相关布局。

- 翻译引擎四档：DeepSeek AI（默认）（推荐，需 API Key，直接看图）/
  Google 免费翻译（效果差）（需外网）/ 微软免费翻译（效果差，免 Key，F8 先用 Windows OCR 认字再翻译）/ 自定义 AI
  （OpenAI 兼容接口）。设置页与启动页均有引擎下拉，托盘菜单也可切换，
  切换后气泡提示并立即保存；各引擎配置独立保存、互不覆盖。
- 自定义 AI：仅在翻译引擎选择「自定义 AI」时显示设置 → 模型接口下的
  自定义 AI 接口区，可保存多个接口（名称 / Base URL / API Key / 模型名，
  增删改、选中即当前使用，Key 用 DPAPI 加密保存）；DeepSeek 与自定义 AI
  分区、各自测试按钮只测自己；API 区可单独保存，新增 / 切换 / 删除接口
  与关窗口时自动落盘。
- 远程接口强制 HTTPS：非 https 的远程地址（含 DeepSeek 自定义网关）在保存、测试与实际调用时
  都会被拦截并给出中文说明，防止 API Key 明文外泄；
  本地回环（localhost / 127.0.0.1，如 Ollama）允许 HTTP 且可不填 Key。
- 不提供切换引擎热键；用启动页或托盘菜单切换。
- 网络诊断（托盘）与启动页网络状态跟随当前引擎、通过系统代理做 HTTP 探测
  （DeepSeek / Google / 微软 / 当前自定义接口），切换引擎后自动重新探测，
  并丢弃旧引擎的在途探测结果。
- F8 免费模式需对应语言的 Windows OCR 语言包；Google 需代理节点可达
  （走系统代理）；大选区会按 Windows OCR 最大图像尺寸等比缩放。
  F9 输入翻译四引擎均支持，复制剪贴板行为不变；免费模式不支持语言风格、
  术语表和自定义提示词，界面会标记为不可用。
- 旧配置兼容：无 provider 字段时默认 DeepSeek，行为与旧版一致；
  目标框架改为 net9.0-windows10.0.19041.0（为使用 Windows.Media.Ocr），
  仍支持 Windows 10 2004 及更高版本。

新增文件：src/GameTrans/Core/FreeTranslateClient.cs
修改文件：Core/AppSettings.cs、Core/DeepSeekClient.cs、Core/SettingsStore.cs、
Core/HotkeyManager.cs、Core/NetworkDiagnostics.cs、TrayApp.cs、ApiProbe.cs、UI/SettingsWindow.cs、
UI/StartupWindow.cs、UI/InputWindow.cs、SelfTest.cs、GameTrans.csproj、
UI/Theme.cs、README.md、README.en.md

编译：dotnet publish src/GameTrans/GameTrans.csproj -c Release
（Linux 交叉编译需加 -p:EnableWindowsTargeting=true）
