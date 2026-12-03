# Publishing to the Microsoft Store

Everything the Store needs from this project is prepared. The steps below are the ones only you can do, because they involve your own Microsoft account.

## 1. Open a developer account

1. Go to [Partner Center](https://partner.microsoft.com/dashboard) and sign in with a Microsoft account.
2. Register as an **individual** developer. Microsoft has made individual registration free in most countries; the sign-up page shows whether a fee applies to you.

## 2. Reserve the app name

1. In Partner Center choose **Apps and games > New product > MSIX or PWA app**.
2. Reserve the name **Sinhala Studio - Text and voice translator** (or another name if it is taken; then also change the two `DisplayName` values in `AppxManifest.xml`).

## 3. Copy your identity values into the project

1. In the new product, open **Product management > Product identity**.
2. Copy the three values into [store-identity.json](store-identity.json):

| Partner Center | store-identity.json |
|---|---|
| Package/Identity/Name | `identityName` |
| Package/Identity/Publisher (starts with `CN=`) | `publisher` |
| Package/Properties/PublisherDisplayName | `publisherDisplayName` |

## 4. Build the package

```
powershell -ExecutionPolicy Bypass -File packaging\build-msix.ps1
```

This creates `packaging\out\SinhalaStudio_2.0.0.0_x64.msix` (about 87 MB; it includes .NET so students need nothing else installed). It is unsigned on purpose: the Store signs it.

For each later update, raise the version: `-Version 2.0.1`, `-Version 2.1.0`, and so on. The Store refuses a version it has already seen.

### Optional: try the packaged app first

Turn on **Windows Settings > System > For developers > Developer Mode**, then:

```
powershell -ExecutionPolicy Bypass -File packaging\build-msix.ps1 -Install
```

The app appears in the Start menu like a Store app. Check the first-run setup, a translation, and the **Start automatically** setting, then uninstall it from the Start menu.

## 5. Put the privacy policy online

The Store requires a web address for the privacy policy because the app sends text over the internet.

1. Put your contact email at the bottom of [PRIVACY.md](../PRIVACY.md).
2. Publish it anywhere public. The simplest is a public GitHub repository: push this project and use the address of `PRIVACY.md` there, or turn on GitHub Pages.

## 6. Fill in the submission

In Partner Center, work down the submission page:

- **Pricing and availability**: Free. All markets, or at least Sri Lanka.
- **Properties**: category Education or Productivity. Paste the privacy policy address. Add a support contact.
- **Age ratings**: answer the questionnaire (no violence, no user-to-user communication, no purchases). The app shares the selected text with a third party (Google), so answer that question accordingly.
- **Packages**: upload the `.msix` file. Partner Center will note that it uses the restricted `runFullTrust` capability; that is normal for desktop apps. From version 2 the package also declares the `microphone` capability for Sinhala voice; Windows asks the student before the app can use the microphone.
- **Store listing**: text is in [store-listing/listing.md](store-listing/listing.md). Under **Store logos**, upload the poster, box art and tile images from the `store-listing` folder (each file name says which size it is; `make-store-art.ps1` redraws them). Add at least one screenshot.
- **Notes for certification**: paste the section from `listing.md`. It tells the tester how to get a free key, which avoids a rejection for "app could not be tested".

### Screenshots

At least one is required, PNG, 1366 x 768 or larger. Three or four work best:

1. A textbook PDF with a paragraph selected and the Sinhala popup beside it.
2. The **Explain** view of the same paragraph.
3. A single word looked up (the dictionary entry).
4. The setup window.

The popup is normally hidden from screen capture, so the Snipping Tool will not show it. For screenshots, start the app like this instead, which leaves the popup visible:

```
dotnet run --project SinhalaTranslator -- --allow-capture
```

The popup closes when it loses focus, so capture the whole screen with the **PrtSc** key rather than opening the Snipping Tool first.

## 7. Submit

Click **Submit to the Store**. Certification usually takes one to three working days. If it fails, the report says exactly which rule and why; fix that and resubmit.

## Things that commonly cause rejection

- No working privacy policy address.
- The tester could not use the app (covered by the certification notes).
- Listing text or screenshots that mention features the app does not have.
- Using "Google" or "Gemini" in the app **name** or logo. Mentioning them in the description is fine.

## Publishing an update (for example version 2.0)

1. Build the new package. The version is 2.0.0 by default; raise it for each later update (`-Version 2.0.1`, `-Version 2.1.0`):

   ```
   powershell -ExecutionPolicy Bypass -File packaging\build-msix.ps1
   ```

2. In Partner Center, open the app and choose **Start update** (or **Update** on the existing submission).
3. Under **Packages**, remove the old package and upload the new `.msix`.
4. Under **Store listings**, paste the updated description, features and "What's new in this version" from [store-listing/listing.md](store-listing/listing.md). Add screenshots of the new dashboard and Sinhala voice.
5. If Partner Center asks again why the app needs `runFullTrust`, mention that it also records computer sound or the microphone, only while Sinhala voice is running.
6. Paste the updated **Notes for certification** from `listing.md` and submit.

## Renaming the app to "Sinhala Studio - Text and voice translator"

1. In Partner Center, open the app, go to **Product management > Manage product names**, and reserve **Sinhala Studio - Text and voice translator**. The Store link and your existing users stay the same.
2. The package already uses that name (`Package/Properties/DisplayName` in `AppxManifest.xml`). The Start menu shows the short name **Sinhala Studio**. If Partner Center says the display name doesn't match a reserved name, set the `DisplayName` under `uap:VisualElements` to the full name as well and build again.
3. In the submission's **Store listings**, choose the new name in the **Product name** list and upload the new poster and box art from `store-listing` (they now show the new name).
4. The old name can be released later under **Manage product names**, once the update is live.

## Setting up tips (the Support button)

The app lists every consumable add-on of the app as a tip, cheapest first, and shows nothing to buy until you create some.

1. In Partner Center, open the app and choose **Add-ons > Create a new add-on**.
2. Choose **Developer-managed consumable**. Give it a product ID such as `tip_small`.
3. In the add-on's submission:
   - **Pricing and availability:** pick a price tier (for example USD 0.99). Repeat for `tip_medium` (2.99) and `tip_large` (4.99) if you want three choices.
   - **Properties:** content type **Software as service** is fine; it unlocks nothing.
   - **Store listings:** the title is what students see on the button, for example **Small tip – buy me a tea**, **Medium tip** and **Big tip**. Add a one-line description: "An optional tip to support Sinhala Studio. It doesn't unlock anything."
4. Submit each add-on. They go through certification like the app; once live, they appear in the Support window automatically, with no app update needed.

Microsoft keeps its store fee and pays the rest with your app income (Sri Lanka is supported for bank payouts; the minimum payout is USD 50).

## Telling existing users about an update

- **The Store updates apps automatically** for most users, usually within a day or two of the update going live.
- **From version 2.0 on,** the app checks the Store at start-up and every six hours, and shows an **Update now** banner (and a tray notice when the window is closed) when a newer version is ready.
- **After updating,** existing users see a one-time "New in 2.0: Sinhala voice" banner on the dashboard.
- **Version 1.0 has no update check,** so users who turned off automatic updates won't be told inside the app. Reach them through the website, social media, or the "What's new in this version" text on the Store page.
