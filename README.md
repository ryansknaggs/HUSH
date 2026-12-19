# Hush for Windows

Hush is a dictation app for 64-bit Windows. Run `dist\Hush-Setup-2.2.1-x64.msi` to install it for your Windows account, with Start menu and desktop shortcuts. It starts in the mini bar at sign-in. You can disable it in **Windows Settings → Apps → Startup**. The MSI includes all the offline models and is unsigned. If an older copy is running, copy any unsaved dictations you want to keep and choose **Quit Hush** before starting the installed copy. Both use the same profile.

For portable use, open the published `Hush.exe`. Keep `models-en`, `models`, `correction`, and `notices` beside the executable. No Python, GPU, API key, or separately installed .NET runtime is needed for offline use.

## Choose how much work runs on your PC

In **AI providers**, choose each step separately. Hush defaults to offline processing. The status in the upper right shows your applied choices.

| Goal | Speech to text | Text cleanup |
| --- | --- | --- |
| Free offline dictation | On device | On device |
| Reduce CPU and memory use with one API | OpenAI, Grok or Custom API | On device |
| Keep recordings local and edit the transcript online | On device | OpenAI, Claude, Grok or Custom API |
| Offload both steps | A speech API | A text API, which can use the same service |

Enter the provider's API key in the app. **Test connection** uses a second of silence for speech and a sample sentence for text. **Apply changes** saves the settings. Each step has its own key field. An API account may have usage charges. **Use on-device only** stops future requests. To erase a connection, select it, choose **Forget** and apply. Changing a custom URL clears its key field.

Speech APIs receive only the current recording as a mono WAV after recording stops. They bypass Parakeet and the local correction model. English filler removal and dictionary replacements still work. Speech API failures require a new recording. Text APIs receive only the current transcript before dictionary substitutions. Check the result for changes in meaning. Hush keeps the transcript if the cleanup call fails. Provider retention policies apply to requests. Hush does not include previous dictations, clipboard contents or a dictionary file.

For **Custom API**, enter the server's model ID and an OpenAI-compatible URL for multipart audio transcription or chat completions. A root URL or a URL ending in `/v1` selects `/v1/audio/transcriptions` or `/v1/chat/completions` automatically. Use HTTPS for remote servers. HTTP works only on loopback. Bearer keys are optional for custom servers. Redirects are blocked.

## Choose your colors

**Settings → Appearance** defaults to **System**. Hush follows your Windows app color mode at startup and when it changes. Pick **Light** or **Dark** to override Windows for Hush. The choice is saved independently of your accent color.

Open **Settings → Theme color**. Pick a swatch to change the recorder, waveform, dock and app accents immediately. Choose **Custom** to mix a color. Use **Add to Custom Colors** in the Windows picker and confirm with **OK** to keep a swatch for later. Hush remembers your choice and up to 16 custom swatches. Darker and lighter shades keep the controls legible. Select **Hush green** to return to the default.

## Dictate into another app

1. Wait for **Ready to dictate** and select your microphone.
2. Click a text field in another app. Hold **Ctrl + Alt + Space** while you speak.
3. Release any of the three keys to stop recording and transcribe. Let go of all keys and keep the text field focused for automatic typing. The × on the recorder discards the recording.

To preview text in Hush, click **Start dictation**, speak, then click **Stop dictation**. **Settings** lets you change the push-to-talk shortcut or turn off automatic typing. **Dictionary** applies case-insensitive literal replacements to complete words and phrases. Adding the same phrase again updates its spelling.

If another program owns the shortcut, pick a different one in Settings. If the microphone is unavailable, check Windows microphone privacy settings for desktop apps and select an active input. If a program blocks simulated typing or its editor does not expose an accessible, editable field, use **Copy** beside the transcript. Check the result before pasting again. Windows accepting keystrokes does not guarantee that the receiving program displayed them.

## Correct yourself as you speak

**Settings → Spoken self-corrections** is on by default in English. Keep holding the shortcut while you correct yourself. Hush looks for corrections within the same recording, before applying your dictionary. This works from the dock and the main window too.

| Say | Result |
| --- | --- |
| Let’s meet Tuesday, actually, make that Wednesday. | Let’s meet Wednesday. |
| Let's meet Tuesday, actually I mean let's meet Wednesday. | Let's meet Wednesday. |
| Send it to Alex, sorry, to Jordan. | Send it to Jordan. |
| I want red, I mean blue. | I want blue. |

Hush uses [Yapp Tidy](https://huggingface.co/struan-assembly/yapp-tidy) locally to identify words to remove. It requires a cue and a confident edit, so some corrections will stay as spoken. Check important names, dates, and numbers. Choose **Copy original** on a corrected entry in **Recent dictations** to recover the speech recognizer’s wording before cleanup. The original is only available while the entry remains in this session, even when saved history is enabled.

The first correction may take a few seconds while the model loads. If the correction files are missing or damaged, Hush continues dictating with the regular formatting and displays a warning. Restore the `correction` folder and restart Hush. Multilingual mode skips self-correction.

## Keep Hush at the edge of your screen

- **Minimize**, **Dock**, and the floating panel’s minus button all go directly to the mini bar. Click the bar to start or stop dictation, or hold your shortcut. The line opens into a live voice meter during recording. Drag anywhere on the bar to move it. Right-click for **Compact dock**, **Dictation panel**, or **Open Hush**.
- Drag the dotted grip to the **left**, **right**, or **bottom** of any screen. Hush snaps to the nearest edge and remembers the monitor and position. Choose an edge from **…** to center the dock there, or set it under **Settings → Dock position**.
- Use the chevron to expand the strip, the minus to return to the mini bar, or the square with an arrow to reopen Hush. The tray icon also opens Hush. For tray-only mode, choose **… → Hide in tray** or close the main window.
- With your text field focused, click the dock microphone to start and click the stop square to finish. The keyboard shortcut still uses hold-to-talk. The × beside the recorder discards the audio. The waveform responds to microphone levels only during recording and settles during pauses. The resting graphic does not use your microphone.

## Speech and privacy

- English uses [NVIDIA Parakeet TDT v2](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v2). Multilingual uses [v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3), which recognizes 25 languages automatically. Both are the quantized 0.6B ONNX exports from [sherpa-onnx](https://k2-fsa.github.io/sherpa/onnx/pretrained_models/offline-transducer/nemo-transducer-models.html). [Silero VAD](https://github.com/snakers4/silero-vad) detects speech. See `notices` for attribution and licenses.
- In offline mode Hush loads one speech recognizer at a time and loads the correction model on demand. Audio stays in memory on this PC unless you explicitly select a speech API. Recording ends on shortcut release, manual stop, or at five minutes. The app does not listen for a wake word.
- Hush keeps the last 50 transcripts in memory until quit. Closing the main window leaves it in the tray. Quit from Settings or the tray menu. Open the app again to restore its window.
- Settings, API keys and dictionary entries are stored under `%LOCALAPPDATA%\Hush\Dictation\profile-v1.dat`, protected by Windows DPAPI for the current account. Saving history there requires opting in and includes the current list. Turning it off rewrites the profile without transcripts. If a save fails, the previous file can still contain history.
- The shortcut and dock microphone target the original window and editable field. Hush rejects detected password fields, control characters and automatic input over 8,192 UTF-16 units. Avoid dictating secrets. The receiving app and the system clipboard have their own storage policies. Hush uses the clipboard only when you press **Copy** or **Copy original**.

## Build and verify

Use Windows x64, PowerShell, curl.exe, tar.exe, and the .NET 10 SDK. In a clean checkout, run the model script first. It checks pinned SHA-256 hashes before extraction. Skip that step if both speech directories and the correction directory are already populated. Upstream model replacements require reviewing the changed release and updating both the download hashes and the runtime model checks.

```powershell
.\scripts\Get-Models.ps1
dotnet restore Hush.slnx -p:SelfContained=true
dotnet build Hush.slnx -c Release --no-restore -p:SelfContained=true
foreach ($folder in @('models-en', 'models')) {
    $env:HUSH_TEST_MODELS = (Resolve-Path -LiteralPath $folder).Path
    dotnet test tests/Hush.Tests/Hush.Tests.csproj -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Test failure' }
}
dotnet publish src/Hush/Hush.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -o dist/Hush
# Optional offline MSI with WiX Toolset 5 on PATH
.\scripts\Build-Installer.ps1
```

Integration tests use upstream sample audio, including a quiet repeat, plus silence and noise. They do not activate the physical microphone or send input to external apps. Without `HUSH_TEST_MODELS` the two sample-based tests are skipped. The sample recordings stay out of the distributable.

Source modules under `src/Hush` separate capture in `Audio`, speech decoding in `Speech`, English self-correction in `Correction`, session state and formatting in `Dictation`, encrypted persistence in `Storage`, and hotkey and focus checks in `Windows`. WPF presentation lives in the main window and `Views`.
