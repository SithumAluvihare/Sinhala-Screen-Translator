# Privacy Policy for Sinhala Screen Translator

_Last updated: 12 November 2026_

Sinhala Screen Translator is a Windows app that reads English text you select on your screen and shows it in Sinhala. This page explains what happens to your data.

## The short version

- The app has no accounts, no ads and no analytics. The developer receives nothing from your PC.
- The English text you select is sent to Google's Gemini service, using your own Gemini API key, to be translated.
- Screenshots never leave your PC.

## What the app handles

**Screen contents.** When you press the shortcut, the app takes a picture of your screen so you can drag a box over it. Windows' built-in text recognition reads the text inside the box on your PC. The picture is kept in memory only and is discarded when the translation popup opens. It is never saved or sent anywhere.

**The selected text.** The recognised English text is sent over an encrypted connection (HTTPS) to Google's Gemini API (`generativelanguage.googleapis.com`) so that it can be translated or explained. It is sent with your own API key, under your own Google account. Google's handling of that text is covered by the [Gemini API Additional Terms of Service](https://ai.google.dev/gemini-api/terms) and the [Google Privacy Policy](https://policies.google.com/privacy). On Gemini's free tier, Google may use submitted text to improve its products, so do not translate confidential or personal documents with a free key.

**Your Gemini API key.** The key is stored on your PC only, encrypted with Windows Data Protection so that only your Windows account can read it. It is sent only to Google, as part of each translation request.

**Settings and recent translations.** Your settings (chosen shortcut, model, options) are stored in a file on your PC. The last few translations are kept in memory so that repeating a selection is instant; they are erased when the app closes.

## What the app does not do

- It does not collect, store or send any information to the developer.
- It does not use cookies, advertising or tracking.
- It does not read your screen except at the moment you press the shortcut or click the tray icon.

## Children

The app is intended for students. It collects no personal information from anyone. Creating a Gemini API key requires a Google account, which is subject to Google's own age requirements.

## Removing your data

Uninstalling the app removes its settings and the stored key. You can delete or disable your API key at any time in [Google AI Studio](https://aistudio.google.com/apikey).

## Changes

If this policy changes, the new version will be published at this address with a new date.

## Contact

Questions about this policy: **sithumaluvihare21@gmail.com**
