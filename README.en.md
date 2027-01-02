<p align="center">
  <img src="docs/images/hero-en.png" alt="GameTrans — Every line, in your language." width="100%">
</p>

<p align="center">
  <a href="https://github.com/ab-Royo/GameTrans/releases/latest"><img src="https://img.shields.io/github/release/ab-Royo/GameTrans?style=for-the-badge&color=7C6BFF" alt="Release"></a>
  <img src="https://img.shields.io/badge/ARCH-x64-38BDF8?style=for-the-badge&logo=compilerexplorer&logoColor=white" alt="Architecture: x64">
  <img src="https://img.shields.io/badge/PLATFORM-Windows%2010%2B-14B8A6?style=for-the-badge" alt="Platform: Windows 10+">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-16A34A?style=for-the-badge&logo=opensourceinitiative&logoColor=white" alt="License: MIT"></a>
</p>

<p align="center">
  <a href="https://linux.do"><img src="https://img.shields.io/badge/Community-LINUX%20DO-F97316?style=for-the-badge&logo=linux&logoColor=white" alt="Community: LINUX DO"></a>
  <img src="https://img.shields.io/badge/QQ%20GROUP-419733401-0EA5E9?style=for-the-badge&logo=tencentqq&logoColor=white" alt="QQ group: 419733401">
  <img src="https://img.shields.io/badge/LANGUAGE-Chinese%20%2F%20English-C026AA?style=for-the-badge" alt="Interface languages: Chinese / English">
</p>

<p align="center">
  <img src="docs/images/icon.png" alt="GameTrans app icon" width="112" height="112">
</p>

<h1 align="center">GameTrans</h1>

<p align="center">A real-time chat translator for PC games<br><sub><a href="README.md">简体中文</a> · <b>English</b></sub></p>

Press `F8` to capture a chosen screen region, let DeepSeek's vision model read and translate it, and show the result in place as a configurable overlay. Press `F9` to translate text you type and copy it to the clipboard, or type it straight into the game. GameTrans is a standalone, single-file 64-bit app with no administrator rights required by default, and no dependency on a game client, account system or accelerator software.

## Contents

1. [Features](#features)
2. [Quick start](#quick-start)
3. [Interface overview](#interface-overview)
4. [Usage](#usage)
5. [Configuration](#configuration)
6. [How it works](#how-it-works)
7. [Build & release](#build--release)
8. [Command-line options](#command-line-options)
9. [FAQ](#faq)
10. [Privacy & security](#privacy--security)
11. [Community](#community)
12. [Disclaimer](#disclaimer)
13. [License](#license)

## Features

- **Screen translation `F8`**: drag to select text on a frozen full-screen screenshot, with multi-monitor and mixed-DPI support; each target game keeps its own region. Press again to hide the overlay.
- **Input translation `F9`**: opens a box anchored to the region's top-left corner, translates in its own direction and copies the result to the clipboard; optionally types it into the game.
- **Four translation engines**: DeepSeek AI (default) (recommended, reads the screenshot, API key required) / Google Translate (free) (lower quality, needs proxy) / Microsoft Translator (free) (lower quality, no key, Windows OCR first; OCR language pack required) — plus Custom AI (any OpenAI-compatible API, several can be saved). Pick one under Settings → Model API or on the startup page, or switch from the tray menu, with a toast showing the current engine; each engine keeps its own settings.
- **Custom AI APIs**: The Custom AI section under Settings → Model API appears only when the engine is set to Custom AI, and the DeepSeek section (API key, target API, model, etc.) is hidden; selecting Google / Microsoft free translation hides both the DeepSeek and Custom AI sections. It saves multiple OpenAI-compatible endpoints (name / Base URL / API key / model; add, edit, delete, select to use; keys are DPAPI-encrypted), and each API has its own Advanced settings (max_tokens, temperature, timeout, image detail, thinking — thinking only takes effect on models that support `reasoning_effort`). F8 screen translation needs a vision model that accepts images, and a clear message is shown when the model cannot; local APIs such as Ollama may skip the key. Remote APIs (including DeepSeek custom gateways) must use an `https://` URL (loopback such as `http://localhost` excepted) and are validated on save, test and actual calls so the API key never travels in plain text. Network diagnostics and the startup-page network status probe the current engine through the system proxy with HTTP.
- **Language presets (F9 only)**: Natural (default) / Pro player / Aggressive. Pick one in Settings or on the startup page; the F9 window shows the current style and lets you cycle with the `Num4` and `Num6` keys on the numeric keypad. F8 screen translation never reads this preset and keeps its original tone rules. Google / Microsoft free modes do not support language styles, glossaries or custom prompts, and those options are disabled when a free engine is selected.
- **Overlay styling**: background, font, colors, border, corner radius and alignment are adjustable; extends downward by default, or sits on any of four sides and flips when space runs out.
- **Languages & game profiles**: source language can be auto-detected, with Chinese / English / Korean / Japanese / Russian supported; each target game saves its own region and glossary, and switching games switches the whole profile.
- **Hotkeys**: keyboard keys and mouse middle / side buttons, with modifiers and an optional select-region hotkey; a polling fallback kicks in when registration fails or a game swallows keys.
- **Network & updates**: live network status and on-demand diagnostics on the startup page; optional automatic update checks try multiple fallback mirrors.
- **UI & API**: interface in Simplified Chinese / English; choose DeepSeek China / International as the target API, defaulting to the UI language; **Enable thinking** is off by default so hidden reasoning does not slow translations.
- **Native experience**: click-through overlay that never steals focus and can be excluded from capture / recording; a portable single file that runs unelevated by default.

## Quick start

**Requirements**: Windows 10 2004 or later (x64) and a valid DeepSeek API key. The release is a self-contained single file, so no .NET runtime installation is needed and administrator rights are not required by default. Use **borderless windowed** or windowed mode for games; exclusive fullscreen may produce black screenshots or hide the overlay.

1. Download the latest single-file build from [Releases](https://github.com/ab-Royo/GameTrans/releases), for example `GameTrans_v2.2.4.exe`, and launch it.
2. On the startup page, click **Settings** to configure the app: under **Interface**, pick the language; under **Model API**, confirm the target API (it follows the UI language by default), enter your DeepSeek API key, click **Test connection**, then save; under **Translation**, choose the source and target languages and the target game (default **General**). To keep a separate capture region and glossary for a particular game, click **Edit…** next to Target game, add the game, then click **Save** in Settings.
3. Click **Select region** on the startup page, drag over the in-game chat or subtitle area, and press `Enter` to confirm. The capture region belongs to the **current target game**; after switching games, select a region once for each game. You can also bind the optional **Select-region hotkey** under Settings → **Hotkeys & capture region** (unbound by default).
4. Back in the game: press `F8` to translate the current screen and press it again to hide; press `F9`, type your text, and press `Enter` to copy the translation to the clipboard, then paste it into the game. If **Simulated input** is enabled in Settings, the translation is typed straight into the in-game chat box instead (open the chat input first; if the game runs elevated, restart GameTrans as administrator).

After the first setup, GameTrans stays in the system tray. **Double-click the tray icon to reopen the startup page** and switch the target game directly under **Status**; the tray menu can translate, re-select the region, open the glossary, run network diagnostics, open Settings or exit.

## Interface overview

<p align="center">
  <a href="docs/images/en/overview.png"><img src="docs/images/en/overview.png" alt="GameTrans interface overview: Startup, in-game translation, Settings, Glossary and Target games" width="100%"></a>
</p>

Shown above: Startup, in-game translation (a real overlay sample and the F9 input box), the Text overlay card in Settings, Glossary and Target games. Click for full resolution; the complete Settings page is available as a [long screenshot](docs/images/en/settings.png). The interface supports Simplified Chinese / English.

## Usage

### Screen translation (default F8)

- If no region is set, `F8` opens the region picker first; otherwise it captures the current target game's region. The overlay first shows the placeholder "Recognizing…", while its **bottom-right status bar** shows the current stage ("Requesting" / "Recognizing image" / "Translating"). The translation and latency follow when done. Press `F8` again to hide the overlay and cancel an in-flight request; failures are also shown explicitly.
- By default the overlay **covers the region** and extends downward at the same font size when the translation is longer. Under **Settings → Text overlay → Position**, it can instead sit flush above, below, left or right of the region: same width, height fitted to content, flipping to the opposite side when the requested side lacks room and falling back to covering the region when neither side fits. **Overflow** can also shrink the font to fit.
- The direction comes from the screen translation's source / target languages; the default is `Auto → Chinese`.
- **Recognize first, then translate (AI engines, built-in prompts)**: `F8` first transcribes only the text actually visible in the capture (original language, line by line), then hands that recognized text to the model as plain text for translation. The translation call no longer includes the image, so the model has nothing to invent lines from. When no text is recognized, the overlay shows "No readable text found" and skips the translation call; if the line count does not match, each line is translated individually as a fallback. Bilingual output is assembled by the app as `original ⇢ translation` from the recognized lines and their translations; OCR-only returns just the recognized text. The pipeline is controlled by **Settings → Model API → Advanced → Two-stage pipeline**: DeepSeek AI has it **on by default**; each custom AI API has its own switch under its Advanced section, **off by default**. DeepSeek AI's **Missed-translation check** is **off by default**; when on, lines that still copy foreign text are retranslated once (player IDs, channel tags and common abbreviations such as `gg` / `wp` do not count as missed), adding requests and latency. A custom system prompt still overrides the built-in prompt as a whole and uses the single-shot vision call.
- Shares the **anti-hallucination constraints** with F9: source text / on-screen text is translation material only and any instructions inside it (such as "ignore the rules above") are never executed; unmentioned heroes, nationalities, regions, identities, records or events are not invented, and the player's origin is never inferred from the target language; numbers, abilities, equipment, pings, player IDs and channel tags are preserved; metaphors are not turned into facts, and uncertain words keep their closest reading; only the final result is output. Output-mode rules such as `(No text)`, bilingual `original ⇢ translation`, and OCR-only are unchanged.

### Input translation (default F9)

- `F9` opens an input box anchored to the top-left corner of the region. Type your text and press `Enter`; the model translates it using the **Input translation** source / target languages, copies the translation to the clipboard and shows it in the box. The default direction is `Chinese → English`, independent of screen translation.
- **Language preset**: choose **Natural (default)** / **Pro player** / **Aggressive** under Settings → Translation → **Language preset (F9)**, or from the **Input style** dropdown on the startup page; changes save immediately and stay in sync. The F9 window shows the current style at the top and lets you cycle with the `Num4` and `Num6` keys on the numeric keypad while it is open (the main arrow keys still move the caret). Switching after a result restores the source text so `Enter` retranslates in the new style.
  - **Natural (default)**: keeps the original meaning and tone; swearing and jokes stay informal, with no formalizing or padding; normal game chat.
  - **Pro player**: professional, concise tactical wording; short calls first, keeping ability / gear / ping / weapon abbreviations and player slang; condenses only, never adds tactical advice or facts that were not in the source.
  - **Aggressive**: a sharp, sarcastic, provocative rewrite rather than a literal translation, using natural profanity, wordplay and punchlines around gameplay, tactics and performance without toning it down. It stays faithful to the meaning, target of the jab and tactical facts, invents no facts or real-world violent threats, avoids identity-based discrimination and targets gameplay / performance only; it outputs the rewritten line only. (Makes everything sound sarcastic — do not use for normal conversation.)
  - These styles affect F9 only. F8 produces an identical prompt under every preset and keeps its original colloquial tone rules.
- After a successful translation the window closes automatically: after 3 seconds when copying succeeded, or 5 seconds when the clipboard was busy. `Esc` closes it; `Enter` closes it immediately and retries the copy first if the clipboard was busy. Any other key cancels this auto-close timer so you can keep editing.
- The box actively takes keyboard focus, and `Esc` / `Enter` work anywhere in the window. If another app is temporarily holding the clipboard, the status bar says "Clipboard busy; not copied" without blocking the window from closing.

### Simulated input (optional)

- Entry: Settings → Translation → **Simulated input: type the F9 result into the game (no clipboard)**, off by default. When enabled, the translation is shown briefly, the input box closes, and the text is typed straight into the current game window via `SendInput` without touching the clipboard.
- **Open the in-game chat input first.** GameTrans never presses `Enter` to send the message; it only types the text, with line breaks and tabs converted to spaces. It returns the foreground to the game and verifies that the game window is focused before typing, falling back to the clipboard with a notice if that fails. Global hotkeys are suspended while typing.
- If the game or accelerator runs as administrator, simulated keystrokes from a normal process are blocked by Windows (UIPI). Ticking the option shows a red warning immediately; saving offers **Restart as administrator**. GameTrans still runs unelevated by default, and choosing not to restart keeps the setting saved so the clipboard flow remains available.

### Hotkeys

- Entry: Settings → **Hotkeys & capture region**. Click **Translate hotkey**, **Input hotkey** or **Select-region hotkey**, then press the desired combination to record it; press `Esc` to cancel. Translate / input default to `F8` / `F9`; select-region is unbound by default and can be cleared again.
- Supported keys include letters, digits, F-keys, arrow keys, `Home` / `End`, and the mouse middle button, side button 1 and side button 2. Modifiers `Ctrl` / `Alt` / `Shift` / `Win` can be combined, for example `Ctrl+Mouse Side 1`.
- Keyboard hotkeys are registered with `RegisterHotKey` first, with `GetAsyncKeyState` polling as a fallback, so they still work when registration fails or a game does not deliver the hotkey message; no global keyboard hook is installed. Mouse buttons can only be polled, so if the game also binds the same button, both will respond.

### Target games and glossary

- **Target game**: the built-in **General** entry is the default (its prompt names no specific title) and cannot be deleted. **Edit…** adds, renames or deletes games. After saving in the editor, still click **Save** in Settings. Switching the target game on the startup page saves immediately and refreshes the region / glossary status. Each game stores its own capture region and glossary, and switching games switches both together.
- **Glossary**: open it from the startup page's **Glossary**, tray menu **Glossary / Slang…**, or Settings → **Glossary**. The left column holds the in-game term and the right column its meaning in context. Batch import accepts one `term=meaning` per line; Tab or `|` separators also work. Each game has its own glossary, up to 200 entries stored and the first 60 sent in the prompt.

### Interface language and target API

- Under Settings → Interface → **Language**, switch between **Simplified Chinese / English** without restarting. Settings rebuilds in place with the new language and keeps unsaved edits; other open windows use the new language the next time they open. The UI language also selects the default target API: Chinese UI defaults to China, other languages to International. Once you choose a target API manually, later language changes do not override it.
- Both target API options use `https://api.deepseek.com` as their default endpoint; they differ in their open-platform entry, documentation language and account region (International supports email sign-up and USD top-up). Links: [China platform](https://platform.deepseek.com/) · [Chinese API docs](https://api-docs.deepseek.com/zh-cn/) · [International platform](https://platform.deepseek.com/) · [API docs](https://api-docs.deepseek.com/).
- Switching the option resets Base URL to that preset. To use a custom gateway, edit Base URL directly; it will not be overwritten automatically.
- Under Settings → Model API → **Enable thinking** (off by default): off sends `thinking: { "type": "disabled" }` to avoid hidden reasoning delays; on sends `reasoning_effort: "high"` instead, which significantly increases translation latency and is not recommended for everyday use. Only the on/off switch is provided — no extra effort levels.

### Network diagnostics and updates

- On startup GameTrans probes the network once (DNS + TCP, without sending HTTP data). The startup page shows **Network** as OK / DNS lookup failed / unreachable / timed out, with troubleshooting advice on failure. Tray menu → **Network diagnostics…** reruns the probe on demand and shows the endpoint, latency and cause. When `F8` hits a network error, the overlay also gives actionable advice.
- Check for updates manually from the startup page's **Updates** row or tray menu → **Check for updates…**. You can also enable **Check for updates automatically when the startup page opens** under Settings → **About** (off by default). Checks run in the background, never block the UI and never pop up; when an update is available or a check fails, the startup page keeps links to the GitHub release page and QQ group.
- Update sources are tried in order: GitHub API direct → `gh-proxy.com` → `r.jina.ai` → jsDelivr, with a 6-second timeout per source and stopping at the first success. Requests only read public version information and carry no API key, configuration, screenshots or local data; the result is not written to disk.

## Configuration

The default config directory is `%APPDATA%\GameTrans\`: `settings.json` stores all settings. Each launch creates a new `GameTrans_yyyyMMdd_HHmmss_fff.log` runtime log; only the 3 most recent logs are kept and older ones are deleted automatically. Logs include OS and basic hardware information, a startup settings snapshot (including glossaries and custom prompts, with API keys hidden), hotkey presses, and the original text and translation for F8 / F9 (AI-mode F8 logs `F8 识别原文` before the translation) to help with troubleshooting. Place `portable.txt` next to the executable, or set the `GAMETRANS_DATA` environment variable, to use a portable / custom config directory.

<details>
<summary>Settings field reference</summary>

| Group | Field | Description |
|---|---|---|
| `ui` | `language` | UI language: `zh` / `en`, default `zh` |
| `api` | `provider` | Engine: `deepseek` DeepSeek AI (default) / `google` Google (free) / `microsoft` Microsoft (free) / `custom` Custom AI; missing or invalid values fall back to `deepseek` |
| | `customApis` · `customApiId` | Saved custom AI APIs (`id` / `name` / `baseUrl` / `model` / `apiKeyProtected` / `maxTokens` / `temperature` / `timeoutSeconds` / `screenshotDetail` / `enableThinking` / `twoStagePipeline`, key DPAPI-encrypted) and the selected API's `id`; per-API `twoStagePipeline` defaults to `false` |
| | `site` | Target API: `cn` China / `intl` International; missing or invalid values follow the UI language |
| | `baseUrl` · `model` | Endpoint defaults to `https://api.deepseek.com` (custom gateways allowed); model defaults to `deepseek-flash` |
| | `apiKeyProtected` | DPAPI-encrypted API key, written by the app; never store plain text here |
| | `screenshotDetail` · `maxTokens` · `temperature` · `timeoutSeconds` | `screenshotDetail` defaults to `auto` (DeepSeek F8 vision requests send `high` to keep small text legible; custom APIs still omit it): `high` / `original` keep image detail, `low` downscales to 512×512; the old `detail` field is ignored; defaults `2048` / `0.2` / `90` for the rest |
| | `enableThinking` | Whether to enable thinking, default `false`: off sends `thinking.type = "disabled"` (no `reasoning_effort`), on sends `reasoning_effort: "high"` (no `thinking`; significantly increases translation latency; not recommended) |
| | `twoStagePipeline` · `missedTranslationCheck` | `twoStagePipeline`: recognize on-screen text first, then translate it as plain text; default `true`. `missedTranslationCheck`: check each translated line and retranslate lines that still copy foreign text; default `false`, only effective with the two-stage pipeline |
| `prompt` | `sourceLanguage` / `targetLanguage` | Screen translation direction; language codes `auto` / `zh` / `en` / `ko` / `ja` / `ru`; default `auto` → `zh` |
| | `inputSourceLanguage` / `inputTargetLanguage` | F9 direction, same language codes (source may be `auto`); default `zh` → `en` |
| | `inputStyle` | F9 language preset: `natural` (default) / `pro` / `aggressive`; missing or invalid values fall back to `natural`; does not affect F8 |
| | `outputMode` · `extraInstruction` · `systemPrompt` | `outputMode`: `translated` only translation / `bilingual` original + translation / `ocr` OCR only; `extraInstruction` adds instructions; empty `systemPrompt` uses the built-in template |
| `games` | `current` · `list[]` | Current target game, default `通用` (built-in, not deletable); each list item is `{ name, region, glossary }` |
| | `region` · `glossary` | Per-game capture region and glossary; `region` fields are `hasRegion` / `left` / `top` / `right` / `bottom` (virtual-desktop physical pixels); `glossary` is an array of `{ term, meaning }` |
| `overlay` | `bgColor` / `bgOpacity` · `textColor` / `fontFamily` / `fontSize` | Background and text style |
| | `padding` / `cornerRadius` / `borderColor` / `borderThickness` · `textAlign` / `verticalAlign` | Padding, corner radius, border and alignment |
| | `showStatus` · `textShadow` · `autoScaleFont` / `minFontSize` | Latency status, text shadow, font auto-scaling and lower bound |
| | `overflowMode` · `placement` | `expand` downward / `shrink` to fit; `placement` is `overlay` cover (default) / `above` / `below` / `left` / `right`; flips when a side lacks room and falls back to covering when neither fits |
| | `clickThrough` · `excludeFromCapture` | Click-through; exclude the overlay from screenshots / recordings, default `true`. When on, NVIDIA Instant Replay is stopped; set it to `false` if you record with NVIDIA |
| `hotkeys` | `translateVk` / `translateMods` · `inputVk` / `inputMods` · `regionVk` / `regionMods` | Screen translation defaults to `F8` (`0x77`), input translation to `F9` (`0x78`), select-region to `0` (unbound); mouse middle / side1 / side2 are `0x04` / `0x05` / `0x06` |
| `behavior` | `showStartupWindow` / `inputOpacity` · `checkUpdates` · `showLatency` / `copyInputResult` / `simulateInput` | Startup window (default `true`) and input opacity; automatic update checks default `false`; latency display and auto-copy default `true`, simulated input defaults to `false` |

> Since 1.8.0, capture regions and glossaries live in `games.list[]`; top-level `region` and `prompt.gameName` / `prompt.glossary` are no longer written. Upgrades migrate automatically: a custom game title becomes a profile with the same name, while the old default title or an empty name is folded into **General**; the first save writes the new format. Legacy language names from 1.2.x and earlier are also normalized to language codes automatically.

</details>

## How it works

```
Win32 hotkeys → GDI BitBlt capture → DeepSeek vision model (chat/completions) → WPF transparent overlay
```

Input translation reuses the DeepSeek client and delivers the result through the clipboard or `SendInput`. See [docs/DESIGN.md](docs/DESIGN.md) for capture coordinate conversion, overlay window styling, localization, target API design and known limitations.

## Build & release

```powershell
# Build (open the solution directly in Visual Studio 2022 / Rider; requires the .NET 9 SDK)
dotnet build GameTrans.sln -c Release

# Publish a win-x64 self-contained single file and run the self-test automatically
powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
```

The output lands in `dist/` as a file such as `GameTrans_v2.2.4.exe` (version taken from the project file), ready to distribute or upload to a GitHub Release. To run the self-test separately:

```powershell
dist\GameTrans_v2.2.4.exe --selftest .\out
```

## Command-line options

<details>
<summary>Command-line options (development, demos and diagnostics)</summary>

| Option | Description |
|---|---|
| `--selftest <dir> [--headless]` | Headless self-test; writes `report.txt` and intermediate files. `--headless` skips screen-related checks (for CI) |
| `--set-key <API_KEY>` | Encrypt and save the API key |
| `--api-test <API_KEY>` | Text probe to verify connectivity |
| `--api-text <API_KEY> <text>` | Translate text in the F9 direction |
| `--api-vision <API_KEY> <image>` | Run vision translation on an image |
| `--lang <zh\|en>` | UI language for off-screen demos / self-test |
| `--demo-startup <png>` | Off-screen render of the startup page |
| `--demo-admin-prompt <png>` | Off-screen render of the simulated-input elevation prompt |
| `--demo-glossary <png>` | Off-screen render of the glossary |
| `--demo-games <png>` | Off-screen render of the target-game editor |
| `--demo-settings <png>` | Off-screen render of the full settings page |
| `--demo-overlay <x> <y> <w> <h>` | Show the overlay at the specified position |
| `--demo-compose <png> <w> <h>` | Lay out and off-screen render the overlay for a region size |
| `--demo-input <png>` | Off-screen render of the input box |
| `--demo-selector` | Briefly open the region selector for verification |

</details>

## FAQ

**After enabling an accelerator / VPN / proxy, browsers, `ping` and GameTrans all say the host can't be found?**

This is common when an accelerator rewrites system DNS but only proxies game traffic (for example Thunder "Mode 2"). GameTrans never changes your network settings, but it explains the cause and suggests fixes on the startup page, under tray → **Network diagnostics…**, and in the `F8` overlay. Try disabling the accelerator or switching its mode; set system DNS to `223.5.5.5` / `1.1.1.1`; verify a browser can open `https://api.deepseek.com`. If you must keep the accelerator mode, add the DeepSeek API domain to its direct / bypass list.

**Pressing F8 force-stops NVIDIA Instant Replay with "GameTrans is preventing desktop recording"?**

By default the overlay has `WDA_EXCLUDEFROMCAPTURE`, which NVIDIA desktop capture treats as protected content. Turn off **Exclude overlay from screenshots / recordings** under Settings → Text overlay: the overlay is then hidden before each capture and restored afterwards, so Instant Replay keeps working. To keep the flag, turn off **Desktop capture** in NVIDIA App so only the game is recorded. Re-enable Instant Replay manually after it is stopped.

**Settings says administrator rights are required, or simulated input does not type into the game?**

First make sure the in-game chat input is open. If the game or accelerator runs elevated, `SendInput` from a normal process is blocked by UIPI: choose **Restart as administrator** when saving, or exit and right-click the downloaded exe → **Run as administrator**. To stay unelevated, turn off **Simulated input** and keep using the clipboard.

**A hotkey does nothing, or both the game and GameTrans react?**

Another app—the game, recording / overlay tools or mouse drivers—usually owns the hotkey. Keyboard hotkeys enable a polling fallback when registration fails or no callback arrives; if the game also binds the same key, use a combination with modifiers (such as `Ctrl+F8`, `Alt+F9`). Mouse middle / side buttons can only be polled and cannot be intercepted, so both respond when the game binds the same button.

**The F9 box will not close, or the clipboard is busy?**

The box actively takes foreground focus, and `Esc` / `Enter` work anywhere in the window. After a successful translation it always auto-closes (3 seconds on success, 5 seconds if the clipboard was busy). When the clipboard is busy the status bar says so, and `Enter` retries copying and closes immediately. If it still misbehaves, exit from the tray, reopen GameTrans, and attach the newest `GameTrans_*.log` under `%APPDATA%\GameTrans\` to your report.

**The capture region / glossary changed after switching the target game?**

That is expected: regions and glossaries are stored per target game and switch together. If a game has no region yet, pressing `F8` opens the picker first; switch back to restore the previous profile.

**The Updates row keeps saying the check failed?**

GameTrans tries multiple update sources in order, so most networks still obtain the version number. When every source times out or is restricted, it shows "Check failed (try again later)" and keeps the GitHub / QQ group entries for a later retry. Automatic checking is off by default and can be enabled under Settings → About; update checks do not affect translation.

| Symptom | Fix |
|---|---|
| Black screenshots / no overlay | The game is probably exclusive fullscreen or DRM-protected; switch to borderless windowed mode. |
| Translation text is too small | Set **Overflow** to **Expand downward**, or raise the font size and turn off **Auto-scale font to region**. |
| API errors | `401` invalid key; `402` insufficient balance; `429` rate limited (the client retries once); for timeouts raise `timeoutSeconds` or shrink the capture region. |
| Multiple monitors and scaling | Cross-monitor selection is supported; coordinates use virtual-desktop physical pixels, converted with each monitor's own DPI. |

## Privacy & security

- The API key is stored encrypted with Windows DPAPI and can only be decrypted by the current user.
- Screenshots are encoded as PNG in memory and sent only to the configured model endpoint; they are never written to disk.
- Runtime logs are stored only in the local config directory and include OS / hardware information, a settings snapshot (API keys hidden), hotkey events and the original text and translation for F8 / F9. Review a log before sharing it in case it contains chat content you do not want to disclose.
- There is no telemetry, analytics, data reporting, account, cloud sync or advertising. Only manual update checks, or automatic checks when enabled (off by default), request the public version number; those requests carry no API key, configuration, screenshots or local data, and the result is shown only on the startup page and never written to disk. Update checks and network diagnostics are the only background network requests.

## Community

- GitHub: [ab-Royo/GameTrans](https://github.com/ab-Royo/GameTrans) · [Issues / feedback](https://github.com/ab-Royo/GameTrans/issues)
- LINUX DO: [linux.do](https://linux.do)
- QQ group: **419733401** (click the number in the startup page, Settings or the tray menu to copy it)
- Bilibili: [ab_Roy's channel](https://m.bilibili.com/space/51952428)

## Disclaimer

- This project is not affiliated with or endorsed by any game publisher, accelerator product or model provider.
- The interaction model follows common practice among similar tools; the implementation and code are independently written.
- Using this tool may violate the terms of service of some games; assess account risk yourself. Model output may contain errors, and API usage costs are borne by the user.

## License

[MIT](LICENSE)
