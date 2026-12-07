Download Flint.zip, unzip it, drag Flint into Applications and open it.

**macOS will block it the first time.** Flint is self-signed, not signed through the Apple Developer Program. To allow it once:

1. Open Flint. When the warning appears, click **Done**.
2. Go to Apple menu > **System Settings** > **Privacy & Security**.
3. Scroll to **Security** and click **Open Anyway** next to the Flint message.
4. Enter your password or use Touch ID, then click **Open Anyway** again.

On macOS 15 and later, right-click > Open no longer skips the warning. Terminal alternative: `xattr -dr com.apple.quarantine /Applications/Flint.app`

If you already have Flint, it updates itself and you don't need to do this again.
