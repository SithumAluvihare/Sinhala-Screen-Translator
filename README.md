# Sinhala Studio – Text and voice translator

**Get it:** [Microsoft Store](https://apps.microsoft.com/detail/9NN5N1CMMW77) · **Website:** https://sithumaluvihare.github.io/Sinhala-Screen-Translator/

English to Sinhala for students, on screen and out loud. The app opens a dashboard with two features:

**Translate screen text.** Press **Ctrl+Shift+T**, drag a box around any English text on screen (a PDF paragraph, a web page, a scanned page), and the Sinhala translation streams into a small popup beside it.

- Works in any app, because it reads the screen with Windows' built-in OCR.
- Keeps technical terms, formulas and numbers in English.
- **Explain** turns a hard paragraph into a short, simple explanation in Sinhala.
- Selecting a single word gives a dictionary entry: meanings, a short explanation and an example.

**Sinhala voice.** Press the round button and hear English speech in Sinhala, live, with an English and Sinhala transcript.

- **Computer sound** translates anything playing on the PC: YouTube, Zoom, Teams, a recorded lecture. The app leaves its own Sinhala voice out of the recording, so it never translates itself.
- **Microphone** translates what's said in the room.
- Copy the transcript, or save it as a text file.

Both use Google Gemini with your own free API key.

## Requirements

- Windows 10 version 2004 or later, or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build it
- The English language in Windows, with its optical character recognition (OCR) feature. This is normally already present on English Windows; see Troubleshooting if it isn't.
- A free Gemini API key from [Google AI Studio](https://aistudio.google.com/apikey). Sinhala voice currently needs a key that starts with `AIza` (see Troubleshooting).

## Run it

Open a terminal in this folder:

```
dotnet run --project SinhalaTranslator
```

Or open `SinhalaTranslator.sln` in Visual Studio and press F5.

On first launch the dashboard and a setup window open. Click **Get a free key**, create a key in Google AI Studio, paste it in, and click **Test and save**.

## Use it

The dashboard opens when you start the app. Closing it hides it: the app keeps running in the system tray (the green **සි** icon) so the shortcut still works. Click the tray icon to open the dashboard again.

### Translate screen text

1. Press **Ctrl+Shift+T**, or click **Start selecting** on the dashboard. The screen freezes and dims.
2. Drag a box around the English text. **Esc** or right-click cancels.
3. The Sinhala translation appears beside your selection.
4. **Copy** copies it (or only the part you've selected). **Show English** shows what OCR read, so you can spot misread words.
5. **Explain** replaces the translation with a simple explanation in Sinhala; **Translation** switches back.
6. Select just one word (up to three) to get a dictionary entry instead of a translation.
7. **Esc**, the close button, or clicking anywhere else closes the popup. Drag the popup's header to move it.

The dashboard counts today's translations and lists recent ones; click one to read the Sinhala again. The list is kept in memory only and is cleared when the app closes.

### Sinhala voice

1. Choose **Sinhala voice** at the top of the dashboard.
2. Choose **Computer sound** or **Microphone**.
3. Press the round orange button and play your video, join your class, or start speaking.
4. The Sinhala voice plays and the transcript fills in. Press the button again to stop. Voice keeps running if you close the dashboard; stop it from the tray menu too.

With **Computer sound**, other apps (YouTube, Zoom...) are turned down while the Sinhala voice speaks and come back up when it stops, so the translation is easy to hear. **English while Sinhala speaks** sets how quiet they go (20% by default; drag it to the right end to never lower them). The recording is boosted by the same amount, so Gemini still hears the English clearly. The original volumes are saved first, so if the app ever closes unexpectedly while apps are turned down, they're turned back up the next time it starts.

If the translation falls behind, the dashboard says by how much. Slowing a video to 0.75× lets it catch up.

### Updates and support

When the Microsoft Store has a newer version, a banner on the dashboard offers **Update now** (and the tray shows a notice if the dashboard is closed). After an update, a one-time banner says what's new.

**Support** in the dashboard's bottom bar lets students leave an optional tip through the Microsoft Store, or rate the app. Tips are add-ons set up in Partner Center (see [packaging/PUBLISHING.md](packaging/PUBLISHING.md)); they unlock nothing.

### Settings

Open **Settings** from the dashboard or the tray menu to change the key, the translation model, the voice model, the shortcut, an optional separate voice key, and whether the app starts when you sign in to Windows.

## Build a single .exe to share

```
dotnet publish SinhalaTranslator -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The result is in `SinhalaTranslator\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish\SinhalaTranslator.exe`. It runs on PCs without .NET installed. Use `--self-contained false` for a much smaller file that needs the .NET 10 Desktop Runtime.

## Publish to the Microsoft Store

```
powershell -ExecutionPolicy Bypass -File packaging/build-msix.ps1
```

builds the Store package (version 2.0.0 by default; pass `-Version 2.0.1` and so on for later updates). The full walk-through is in [packaging/PUBLISHING.md](packaging/PUBLISHING.md). The listing text is in [packaging/store-listing/listing.md](packaging/store-listing/listing.md) and the privacy policy in [PRIVACY.md](PRIVACY.md).

## How it works

### Screen translation

| Step | Where | File |
|---|---|---|
| Global shortcut | Win32 `RegisterHotKey` | `HotkeyManager.cs` |
| Freeze the screen | GDI screen copy of all monitors | `ScreenCapture.cs` |
| Drag a box | Full-screen WPF window over the frozen image | `SelectionOverlay.xaml(.cs)` |
| Read the text | `Windows.Media.Ocr`, image enlarged 2x first | `OcrService.cs` |
| Rejoin lines into paragraphs | Fixes line breaks and hyphenated words | `Core/OcrTextJoiner.cs` |
| Translate, explain or look up | Gemini `streamGenerateContent` over HTTPS | `Core/GeminiClient.cs`, `Core/TranslationMode.cs` |
| Show the result | Popup placed beside the selection, hidden from screen capture | `TranslationPanel.xaml(.cs)`, `Core/PanelPlacement.cs` |

Only the recognised English text goes to Google. The screenshot never leaves your PC. The last 40 results are remembered, so translating the same paragraph again is instant and doesn't use your quota.

### Sinhala voice

| Step | Where | File |
|---|---|---|
| Record computer sound | Windows process loopback capture, excluding this app's own sound | `Voice/ProcessLoopbackCapture.cs` |
| Record the microphone | WASAPI via NAudio | `Voice/AudioCapture.cs` |
| Convert to 16 kHz mono, 100 ms chunks | Box-filter downsampling | `Core/Voice/PcmDownsampler.cs` |
| Translate speech | Gemini Live API (`gemini-3.5-live-translate-preview`) over a WebSocket | `Core/Voice/LiveSession.cs`, `Core/Voice/LiveProtocol.cs` |
| Keep it running | Switches to a fresh session before Google ends one, retries network drops | `Core/Voice/LiveTranslator.cs` |
| Play the Sinhala | WASAPI output, queued back to back | `Voice/SinhalaPlayer.cs` |
| Transcript and lag meter | Turns close after 3.5 s of quiet; lag is the smallest backlog over 5 s | `Core/Voice/Transcript.cs`, `Core/Voice/LagMeter.cs` |

Computer sound capture that leaves out the app's own voice needs Windows 10 build 20348 or later (every Windows 11). On older Windows 10 the app records everything instead; Gemini is told not to repeat Sinhala, so the echo mostly stays silent.

### Keys and settings

`%LOCALAPPDATA%\SinhalaTranslator\settings.json`, with keys encrypted by Windows DPAPI (`Settings.cs`, `SetupWindow.xaml(.cs)`). The dashboard is `DashboardWindow.xaml(.cs)`.

### Models

The default translation model is `gemini-3.5-flash-lite`, which is the fastest. When you test your key, the Model list fills with the models your key can use. Pick a full Flash model such as `gemini-3.8-flash` if you want more natural Sinhala and don't mind a slightly slower reply. Google retires models over time; if translation starts failing with "Model not available", pick another model in Settings. The voice model can be changed in Settings too, if Google renames the preview model.

## Tests

The Gemini client, the Live API protocol and reconnection logic, audio conversion, transcript, lag meter, error handling, OCR line joining, popup placement and cache don't depend on Windows. They have tests that run on any OS:

```
dotnet run --project tests/CoreTests
```

## Troubleshooting

- **"English OCR needed"**: open Windows **Settings > Time & language > Language & region**. Add **English (United States)** if it isn't listed. Otherwise open its **Language options** and install **Optical character recognition** if it's offered.
- **"Another app is already using Ctrl+Shift+T"**: pick a different shortcut in Settings, or click **Start selecting** on the dashboard. Browsers use Ctrl+Shift+T to reopen a closed tab; while this app runs, the shortcut starts a translation instead, so choose another one if you want the browser behaviour back.
- **Sinhala voice says the key isn't accepted**: Google's newer keys (starting `AQ.`) work for screen translation but are refused by the Live API. Add a key that starts with `AIza` under **Settings > Voice key**.
- **"Your API key isn't working"**: create a new key in Google AI Studio and paste it in Settings.
- **"Too many requests"** or **quota used up**: the free tier has per-minute and per-day limits. Wait a minute.
- **Microphone blocked**: turn on microphone access in Windows **Settings > Privacy & security > Microphone**, including "Let desktop apps access your microphone".
- **Misread text**: zoom in on the page before selecting; larger text OCRs much better. Use **Show English** to check what was read.

## Privacy

Your keys are stored encrypted on your PC and are sent only to Google. The text you translate, and the sound you send to Sinhala voice, go to Google's Gemini; nothing is recorded unless Sinhala voice is running. On Gemini's free tier, Google may use what you send to improve its products, so don't translate confidential material with a free key. Full policy: [PRIVACY.md](PRIVACY.md).
