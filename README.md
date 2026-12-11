# PrintPal .NET

[![CI](https://github.com/parsaj-dev/printpal-net/actions/workflows/ci.yml/badge.svg)](https://github.com/parsaj-dev/printpal-net/actions/workflows/ci.yml)

A C# / .NET 8 desktop app that finds the shipping label on a PDF or image, crops it, turns it upright and prints it on a thermal label printer. It is a rebuild of [PrintPal](https://github.com/parsaj-dev/PrintPal), my Python app that does this job at a shop counter every day.

![A Letter page with a label and instructions on the left, the cropped label on the right](docs/demo.png)

*Left: a made-up Letter page, the way carriers email a label. Right: what the engine hands to the printer. Reproduce it with `dotnet run --project samples/PrintPal.Cli -- --demo out`.*

This repository is the public edition. Day-to-day development happens in a private repository; the code here is the same architecture with sample configuration and made-up test data only.

## What is in it

| Project | Target | What it holds |
|---|---|---|
| `src/PrintPal.Core` | `net8.0` | The engine. No UI and no Windows dependencies. |
| `src/PrintPal.Presentation` | `net8.0` | MVVM view models (CommunityToolkit.Mvvm) and the service interfaces they depend on: file dialogs, printers, clipboard, dispatcher. No WPF references, so the UI logic is unit-tested on Linux. |
| `src/PrintPal.App` | `net8.0-windows` | A thin WPF shell: XAML views, converters, and the Windows implementations of the services (`System.Drawing.Printing` for the spooler). `App.xaml.cs` is the only composition root. |
| `samples/PrintPal.Cli` | `net8.0` | A command-line front end for the engine. Runs anywhere .NET does. |
| `tests/*` | xUnit | 186 engine tests and 31 view-model tests. |

Inside `PrintPal.Core`:

- **Imaging**: a greyscale buffer, binary closing with separable running sums, and 8-connected components.
- **Detection**: separate strategies for label media and document media, block growth anchored on the barcodes, N-up splitting, rotation from barcode direction, and a re-scan quality gate.
- **Pipeline**: multi-page files, cheap previews, and print-resolution renders of just the cropped region.
- **Shipping**: carrier and tracking-number recognition from barcode payloads (UPS, USPS, FedEx, DHL, Canada Post, Purolator), and opt-in routing of labels and full-page documents to different printers.
- **Queue**: a batch print queue with retry.
- **History**: SQLite history with thumbnails and reprint.
- **Configuration**: a hand-editable TOML file, read tolerantly and written atomically. See [`samples/config.sample.toml`](samples/config.sample.toml).
- **Stickers**: sheets of cut-apart date stickers.

Libraries: SkiaSharp for imaging, PDFium (through PDFtoImage) for rasterizing PDFs, ZXing.Net for barcodes, Microsoft.Data.Sqlite and Tomlyn.

## How the detection works

The page's physical size picks the strategy:

- A page whose short side is 6.5 in or less is the label. Its white margin is trimmed.
- On a Letter or A4 sheet, the ink is closed with a kernel of about 0.35 in. Then the connected component that overlaps the barcodes is kept and grown through vertically aligned blocks across gaps of up to 0.7 in. This reattaches the address without reaching the instructions.

A quiet-zone margin is added and the crop is rotated upright from the barcode direction. Confidence drops if a barcode falls outside the crop.

The barcode scanner sits behind `IBarcodeScanner`. The detection tests inject fake barcodes, and the end-to-end tests render real CODE_128 labels onto synthetic Letter pages and PDFs.

## Design decisions

- **Three layers, one direction.** App depends on Presentation, Presentation depends on Core. Everything that touches Windows sits behind an interface in Presentation, so 217 tests run on Linux and only the thin shell needs Windows.
- **Physical units, not pixels.** Thresholds are in inches and converted at the page's DPI, so a 200 dpi scan and a 300 dpi PDF behave the same.
- **Detect small, print sharp.** Detection runs at 200 dpi. For printing, only the cropped region of the PDF is rasterized again at print DPI, instead of scaling the preview up.
- **Routing is a pure function.** `Router.PrinterFor` takes a page kind and a config and returns a decision with its reason. No printer is touched, so every case is a one-line test.
- **Tolerant config.** Unknown keys are ignored, bad values fall back to defaults and are clamped, and saves go through a temp file so a crash never leaves half a config.

## Build, test, run

```bash
dotnet build PrintPal.sln     # the WPF project also builds on Linux (EnableWindowsTargeting)
dotnet test

# the engine without a window or a printer
dotnet run --project samples/PrintPal.Cli -- --demo out
dotnet run --project samples/PrintPal.Cli -- path/to/label.pdf out
```

On Windows, `dotnet run --project src/PrintPal.App` starts the app. On NixOS, `./run-dotnet.sh` wraps `nix shell nixpkgs#dotnet-sdk_8`.

## CI

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs two jobs on every push to `main` and on pull requests:

- **Linux**: all tests, then the demo run, which must read the sample label's tracking number back.
- **Windows**: build, all tests, a self-contained win-x64 publish, and a smoke test that starts the published app with `--smoke-test`, waits for the main window to render and expects a clean exit. The build is uploaded as the `PrintPal-win-x64` artifact.

## Ported from the Python app, and not

**Ported:**
- Detection, N-up splitting, the pipeline and routing
- Carrier and tracking parsing
- Print size and position geometry, the batch queue with retry, history and reprint, config, and date stickers
- Label, Queue, History, Stickers and Settings tabs
- Drag-and-drop, and Ctrl+O/V/P/R

**Not ported:**
- Learned crops and the crop-adjust tool
- The virtual printer (XPS capture) and XPS/TIFF input
- Tray mode, the single-instance hand-off and dark mode

**Differences:** ZXing replaces zbar. ZXing reports a 1D barcode as a scanline, so the box around it is estimated.

**What has not been verified:** nobody has yet printed a real label from this build on a real printer. CI proves that it builds, that the tests pass, that the package publishes and that the window opens on Windows.

## License

MIT. See [LICENSE](LICENSE).
