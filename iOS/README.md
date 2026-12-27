# Jarvis for iPhone

The iPhone version of [Jarvis for Android](../Android/Jarvis/README.md): hold a button, say what your Mac should do, and hear what happened. It works in the app, from Control Center, the Lock Screen, the Action button and Siri, also while the iPhone is locked.
You need iOS 26 or newer, and [Tailscale](https://tailscale.com) on the iPhone and the Mac.
This is new: so far it has been tested in the simulator, not yet on a real iPhone.

## Put it on your iPhone

It isn't in the App Store, so Xcode on your Mac installs it. A free Apple Account is enough; iOS then stops opening the app after 7 days, and you repeat step 4.

1. In Xcode, open **Settings › Apple Accounts** and add your Apple Account.
2. Create `iOS/Config/Local.xcconfig` with your own team and an id nobody else uses. Git ignores this file.

   ```
   DEVELOPMENT_TEAM = ABCDE12345
   APP_ID = com.example.jarvis
   ```

3. Connect the iPhone by cable and tap **Trust**. On the iPhone, switch on **Settings › Privacy & Security › Developer Mode**.
4. Open `iOS/Jarvis.xcodeproj`, choose your iPhone at the top and press **Run**.
5. The first time, iOS doesn't trust the app yet: on the iPhone, open **Settings › General › VPN & Device Management**, choose your account and tap **Trust**.

## Connect it

On the Mac, open **Aurafall › Settings › Phone**, switch it on and click **Show a code**. On the iPhone, tap **Scan Code**. The code works once, for 5 minutes.

A page can also open the app with `jarvis://pair?host=<mac>.<tailnet>.ts.net&code=<code>` (or `aurafall://`). The app then asks before it connects.

## Good to know

- **Without opening the app:** add the **Talk** control to Control Center or the Lock Screen, or choose it under **Settings › Action Button › Controls**. Two soft notes mean that it listens.
- **Headphones:** iOS doesn't let an app start recording with their button, unlike Android. The Action button is the closest thing.
- **Waiting for the reply:** while the iPhone is locked, the app stays awake by playing silence, for up to 30 minutes after the last news from the Mac. For longer jobs, open the app to see the reply.
- **Typed requests:** the reply is read out only if the iPhone isn't on silent. Lock the iPhone and it waits in the app instead.
- **Chinese:** choose the language you speak in the **More** menu, and switch on **Understand Chinese** on the Mac.

## Work on it

```bash
python3 Android/Jarvis/mock_mac.py    # a pretend Mac; explains itself at the top
xcodebuild test -project iOS/Jarvis.xcodeproj -scheme Jarvis -destination 'platform=iOS Simulator,name=iPhone 17'
```

In the simulator, open `jarvis://pair?host=127.0.0.1:47616&code=Ab3dE6gH9k` to connect to the pretend Mac. Debug builds hear the file in `JARVIS_HEARS` (16 kHz mono 16-bit samples) instead of the microphone.
The app icon is `iOS/App/AppIcon.icon`; Icon Composer, which comes with Xcode, opens it.
