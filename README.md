# Sinhala Screen Translator

**Get it:** [Microsoft Store](https://apps.microsoft.com/detail/9NN5N1CMMW77) · **Website:** https://sithumaluvihare.github.io/Sinhala-Screen-Translator/

Press **Ctrl+Shift+T**, drag a box around any English text on screen (a PDF paragraph, a web page, a scanned page), and the Sinhala translation streams into a small popup beside it.

- Works in any app, because it reads the screen with Windows' built-in OCR.
- Translates with Google Gemini, using your own free API key.
- Keeps technical terms, formulas and numbers in English.
- **Explain** turns a hard paragraph into a short, simple explanation in Sinhala.
- Selecting a single word gives a dictionary entry: meanings, a short explanation and an example.
- Runs quietly in the system tray.

## Requirements

- Windows 10 version 2004 or later, or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build it
- The English language in Windows, with its optical character recognition (OCR) feature. This is normally already present on English Windows; see Troubleshooting if it isn't.
- A free Gemini API key from [Google AI Studio](https://aistudio.google.com/apikey)

## Run it

Open a terminal in this folder:

```
dotnet run --project SinhalaTranslator
```

Or open `SinhalaTranslator.sln` in Visual Studio and press F5.

On first launch a setup window asks for your Gemini key. Click **Get a free key**, create a key in Google AI Studio, paste it in, and click **Test and save**. After that the app sits in the system tray (the green **සි** icon).

## Use it

1. Press **Ctrl+Shift+T** (or left-click the tray icon). The screen freezes and dims.
2. Drag a box around the English text. **Esc** or right-click cancels.
3. The Sinhala translation appears beside your selection.
4. **Copy** copies it (or only the part you've selected). **Show English** shows what OCR read, so you can spot misread words.
5. **Explain** replaces the translation with a simple explanation in Sinhala; **Translation** switches back.
6. Select just one word (up to three) to get a dictionary entry instead of a translation.
7. **Esc**, the close button, or clicking anywhere else closes the popup. Drag the popup's header to move it.

Right-click the tray icon for **Settings** and **Exit**. In Settings you can change the key, the model and the shortcut, and choose to start the app when you sign in to Windows.

## Build a single .exe to share

```
dotnet publish SinhalaTranslator -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The result is in `SinhalaTranslator\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish\SinhalaTranslator.exe`. It runs on PCs without .NET installed. Use `--self-contained false` for a much smaller file that needs the .NET 10 Desktop Runtime.

## Publish to the Microsoft Store

```
powershell -ExecutionPolicy Bypass -File packaginguild-msix.ps1
```

builds the Store package. The full walk-through, from opening a developer account to submitting, is in [packaging/PUBLISHING.md](packaging/PUBLISHING.md). The listing text is in [packaging/store-listing/listing.md](packaging/store-listing/listing.md) and the privacy policy in [PRIVACY.md](PRIVACY.md).

## How it works

| Step | Where | File |
|---|---|---|
| Global shortcut | Win32 `RegisterHotKey` | `HotkeyManager.cs` |
| Freeze the screen | GDI screen copy of all monitors | `ScreenCapture.cs` |
| Drag a box | Full-screen WPF window over the frozen image | `SelectionOverlay.xaml(.cs)` |
| Read the text | `Windows.Media.Ocr`, image enlarged 2x first | `OcrService.cs` |
| Rejoin lines into paragraphs | Fixes line breaks and hyphenated words | `Core/OcrTextJoiner.cs` |
| Translate, explain or look up | Gemini `streamGenerateContent` over HTTPS | `Core/GeminiClient.cs`, `Core/TranslationMode.cs` |
| Show the result | Popup placed beside the selection, hidden from screen capture | `TranslationPanel.xaml(.cs)`, `Core/PanelPlacement.cs` |
| Key and settings | `%LOCALAPPDATA%\SinhalaTranslator\settings.json`, key encrypted with Windows DPAPI | `Settings.cs`, `SetupWindow.xaml(.cs)` |

Only the recognised English text goes to Google. The screenshot never leaves your PC. The last 40 results are remembered, so translating the same paragraph again is instant and doesn't use your quota.

### Models

The default model is `gemini-3.5-flash-lite`, which is the fastest. When you test your key, the Model list fills with the models your key can use. Pick a full Flash model such as `gemini-3.8-flash` if you want more natural Sinhala and don't mind a slightly slower reply. Google retires models over time; if translation starts failing with "Model not available", pick another model in Settings.

## Tests

The Gemini client, error handling, OCR line joining, popup placement and cache don't depend on Windows. They have tests that run on any OS:

```
dotnet run --project tests/CoreTests
```

## Troubleshooting

- **"English OCR needed"**: open Windows **Settings > Time & language > Language & region**. Add **English (United States)** if it isn't listed. Otherwise open its **Language options** and install **Optical character recognition** if it's offered.
- **"Another app is already using Ctrl+Shift+T"**: pick a different shortcut in Settings, or translate by clicking the tray icon. Browsers use Ctrl+Shift+T to reopen a closed tab; while this app runs, the shortcut starts a translation instead, so choose another one if you want the browser behaviour back.
- **"Your API key isn't working"**: create a new key in Google AI Studio and paste it in Settings.
- **"Too many requests"**: the free tier has per-minute and per-day limits. Wait a minute.
- **Misread text**: zoom in on the page before selecting; larger text OCRs much better. Use **Show English** to check what was read.

## Privacy

Your API key is stored encrypted on your PC and is sent only to Google. On Gemini's free tier, Google may use the text you send to improve its products, so don't translate confidential documents with a free key.
