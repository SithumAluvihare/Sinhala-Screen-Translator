# Privacy Policy for Sinhala Studio

_Last updated: 4 December 2026_

Sinhala Studio (Sinhala Studio - Text and voice translator) is a Windows app with two features: it reads English text you select on your screen and shows it in Sinhala, and it listens to English speech (your computer's sound or your microphone) and speaks it back in Sinhala. This page explains what happens to your data.

## The short version

- The app has no accounts, no ads and no analytics. The developer receives nothing from your PC.
- The English text you select, and the sound you choose to translate with Sinhala voice, are sent to Google's Gemini service, using your own Gemini API key.
- Screenshots never leave your PC.
- Nothing is recorded unless you start Sinhala voice yourself, and recording stops when you press Stop.

## What the app handles

**Screen contents.** When you press the shortcut or choose to translate a region, the app takes a picture of your screen so you can drag a box over it. Windows' built-in text recognition reads the text inside the box on your PC. The picture is kept in memory only and is discarded when the translation popup opens. It is never saved or sent anywhere.

**The selected text.** The recognised English text is sent over an encrypted connection (HTTPS) to Google's Gemini API (`generativelanguage.googleapis.com`) so that it can be translated or explained. It is sent with your own API key, under your own Google account.

**Sound, for Sinhala voice.** Only while Sinhala voice is running, the app records either the sound your computer is playing (for example a video or an online class) or your microphone, whichever you choose. The sound is streamed over an encrypted connection to Google's Gemini Live API, which returns the Sinhala speech and a written transcript. The sound is not saved on your PC. Recording stops when you press Stop, close the app, or an error stops the connection.

**Google's handling.** Google's handling of the text and sound you send is covered by the [Gemini API Additional Terms of Service](https://ai.google.dev/gemini-api/terms) and the [Google Privacy Policy](https://policies.google.com/privacy). On Gemini's free tier, Google may use what you submit to improve its products, so do not translate confidential or personal material with a free key.

**Your Gemini API keys.** Your key, and the optional separate key for Sinhala voice, are stored on your PC only, encrypted with Windows Data Protection so that only your Windows account can read them. They are sent only to Google, as part of each request.

**Tips and updates.** If you choose to give a tip, the purchase is handled entirely by the Microsoft Store; the app and the developer never see your payment details. The app asks the Microsoft Store whether a newer version is available, which sends no personal information.

**Settings, recent translations and transcripts.** Your settings (shortcut, models, options) and the number of translations you made today are stored in a file on your PC. The text of your recent translations and the voice transcript are kept in memory only and are erased when the app closes, unless you choose to copy the transcript or save it as a text file yourself.

## What the app does not do

- It does not collect, store or send any information to the developer.
- It does not use cookies, advertising or tracking.
- It does not read your screen except when you ask it to translate a region.
- It does not record sound except while Sinhala voice is running.

## Children

The app is intended for students. It collects no personal information from anyone. Creating a Gemini API key requires a Google account, which is subject to Google's own age requirements.

## Removing your data

Uninstalling the app removes its settings and the stored keys. You can delete or disable your API keys at any time in [Google AI Studio](https://aistudio.google.com/apikey).

## Changes

If this policy changes, the new version will be published at this address with a new date.

## Contact

Questions about this policy: **sithumaluvihare21@gmail.com**
