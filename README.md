<p>
  <img src="assets/sender.svg" width="72" alt="Kvanity Sender logo">
  <img src="assets/receiver.svg" width="72" alt="Kvanity Receiver logo">
</p>

# Kvanity

Moves text and small files between two Windows PCs that share no network. One screen shows a
stream of QR codes, the other PC reads them with its camera.

Website: <https://oguzcanozdemir.github.io/Kvanity/>

| App | Runs on | Download |
|---|---|---|
| **Kvanity Sender** | the PC that has the data | [`release/KvanitySender.exe`](release/KvanitySender.exe) |
| **Kvanity Receiver** | the PC with the camera | [`release/KvanityReceiver.exe`](release/KvanityReceiver.exe) |

Each app is a single exe with nothing to install. They need Windows 10 or 11 with .NET Framework
4.7.2 or later, which current versions of both include.

## Use

1. Open **Kvanity Receiver**. The camera starts by itself.
2. Open **Kvanity Sender** on the other PC. Type or paste text, or drop a file on the window.
3. Press **Start sending** and point the camera at that screen. All the codes should fit in the picture.
4. When the Receiver shows **Received**, copy or save the result and stop the Sender.

Files can be up to 20 MB, but this is made for small ones. The Sender starts with one large code at
a time, about 1 KB a second at *Balanced* and 4 KB at *Fast*. **Codes at once** can show 2, 4 or 8
side by side. Smaller codes are harder to read, so use them with a sharp camera held close, or in
full screen. The Receiver finds them by itself and can be limited to 4, 2 or 1.

| Sender shortcut | |
|---|---|
| `Ctrl+Enter` | Start sending |
| `F11` | Full screen |
| `Space`, `Left`, `Right`, `Esc` in full screen | Pause, slower, faster, close |
| `1`, `2`, `4`, `8` in full screen | Codes at once |

Both apps have Light, Dark and Midnight themes, or follow Windows.

## How nothing gets lost

- Codes repeat in a loop, so a missed code is picked up on a later round. They can arrive in any order.
- Every code carries a CRC32, a session number and its own position. A misread code is thrown away.
- Each round draws the same data as a different pattern, so one pattern the camera cannot read never blocks a transfer.
- The result is accepted only if its SHA-256 matches the original. Otherwise it is collected again.
- For long transfers the Receiver lists the missing codes. Type them into the Sender to show only those.

## No picture from the camera?

The Receiver tries the Windows camera interface, Media Foundation and DirectShow in turn and
remembers what worked. If none gives a picture, close other apps that use the camera and check
**Options > Camera privacy settings**. **Options > Copy diagnostic report** collects the details.

## Build

`./build.sh`, or `dotnet build` on `src/Sender/Sender.csproj` and `src/Receiver/Receiver.csproj`.

- `src/Shared`: protocol, QR drawing and reading, themes and controls
- `src/Sender`, `src/Receiver`: the two apps
- `tests/ProtocolTests`: loss and corruption tests on the protocol, and reading several codes through a simulated camera
- `tests/end-to-end.ps1`: sends a file from one real app to the other on Windows
- `tools/make_logo.py`: draws the logo and icons
- `docs`: the website. `tools/SiteCodes` makes the live codes on it

Uses [ZXing.Net](https://github.com/micjahn/ZXing.Net) and [FlashCap](https://github.com/kekyo/FlashCap).
