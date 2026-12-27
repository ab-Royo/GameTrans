# 改动说明（基于 GameTrans 2.1.1，MIT，原作者 ab-Royo）

在原版基础上增加免费翻译模式与自定义 AI 接口，与 DeepSeek AI 并存：

- 设置 → 模型接口 → 翻译引擎：DeepSeek AI / Google 免费翻译 / 微软免费翻译 / 自定义 AI
- 自定义 AI：设置 → 模型接口 → 自定义 AI 接口，可保存多个 OpenAI 兼容接口
  （名称 / Base URL / API Key / 模型名，增删改、选中即当前使用）；预置 Gemini、
  通义千问、智谱、OpenRouter、本地 Ollama 模板选了新增接口、绝不覆盖已保存接口/Key（只填地址与示例模型，
  Key 用户自己填，DPAPI 加密保存）；F8 走视觉格式，模型不支持图片时中文提示；
  F9 纯文本；DeepSeek 与自定义 AI 设置分开两区、各自测试按钮只测自己；API 区可单独保存，新增/切换/删除接口与关窗口时自动落盘，已保存接口不消失；本地接口（如 Ollama）可不填 Key
- Google、微软免密钥；画面翻译（F8）先用 Windows 自带 OCR（Windows.Media.Ocr）认字再翻译，
  需安装对应语言的 OCR 语言包（Windows 设置 → 时间和语言 → 语言和区域 → 可选功能）；
  Google 需代理节点可达（走系统代理）
- 输入翻译（F9）同样支持三模式，译文复制剪贴板行为不变
- 切换引擎热键（默认 F10，可在设置 → 热键与识别区域修改或清除）：
  DeepSeek AI → Google 免费 → 微软免费 → 自定义 AI（当前选中的接口，气泡显示具体名称）
  循环切换并立即保存；未保存自定义接口时跳过自定义一档；
  托盘菜单也可切换；F9 输入窗底部与叠加层状态随引擎显示引擎名（免费模式不再显示模型名）
- 原有界面、快捷键、叠加层、DeepSeek API Key 的 DPAPI 存储逻辑未改动；
  旧配置兼容，默认仍为 DeepSeek
- 目标框架改为 net9.0-windows10.0.19041.0（为使用 Windows.Media.Ocr），
  仍支持 Windows 10 2004 及更高版本

新增文件：src/GameTrans/Core/FreeTranslateClient.cs、src/GameTrans/Core/CustomAiTemplates.cs
修改文件：Core/AppSettings.cs、Core/DeepSeekClient.cs、Core/SettingsStore.cs、
Core/HotkeyManager.cs、TrayApp.cs、UI/SettingsWindow.cs、UI/StartupWindow.cs、
UI/InputWindow.cs、SelfTest.cs、GameTrans.csproj、README.md、README.en.md

编译：dotnet publish src/GameTrans/GameTrans.csproj -c Release
（Linux 交叉编译需加 -p:EnableWindowsTargeting=true）

- 简洁主界面（引擎胶囊 + 截屏/输入大方块）与白天/黑夜模式自由切换；合并版主页面与常用设置同页，分开版为简洁主页 + 独立设置页。
- 设置页上半部分按预览图简化：外观/引擎胶囊切换、接口配置左右并排（细节收进「更多」）、快捷键三行。
