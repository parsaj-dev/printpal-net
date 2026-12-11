using PrintPal.Cli;
using PrintPal.Core.Imaging;
using PrintPal.Core.Pipeline;
using PrintPal.Core.Shipping;
using SkiaSharp;

// printpal-cli: run the detection engine with no window and no printer.
//   printpal-cli <file.pdf|image> [out-dir]   crop every label in a file
//   printpal-cli --demo [out-dir]             the same, on a made-up Letter page

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("usage: printpal-cli <file.pdf|image> [out-dir]\n       printpal-cli --demo [out-dir]");
    return args.Length == 0 ? 2 : 0;
}

bool demo = args[0] == "--demo";
string outDir = args.Length > 1 ? args[1] : "out";
Directory.CreateDirectory(outDir);

string input = args[0];
if (demo)
{
    input = Path.Combine(outDir, "sample-page.pdf");
    SamplePage.WritePdf(input);
}
else if (!File.Exists(input))
{
    Console.Error.WriteLine($"No such file: {input}");
    return 1;
}

var options = new PipelineOptions();
var labels = new LabelPipeline().ProcessFile(input, options);

if (demo)
{
    using var page = Rasterizer.RasterizePdf(input, 100);
    Save(page, Path.Combine(outDir, "sample-page.png"));
}

foreach (var label in labels)
{
    var shipment = CarrierParser.Parse(label.Result.BarcodeData);
    string name = $"label-p{label.PageIndex + 1}-{label.RegionIndex + 1}.png";
    Save(label.RenderPrintImage(options), Path.Combine(outDir, name));
    Console.WriteLine(
        $"page {label.PageIndex + 1}: {label.Kind}, {shipment.Carrier} {shipment.Tracking ?? "-"}, " +
        $"confidence {label.Confidence:0.00}, method {label.Result.Method} -> {name}");
    foreach (var warning in label.Warnings) Console.WriteLine($"  warning: {warning}");
}

if (labels.Count == 0) Console.WriteLine("Nothing found.");
return 0;

static void Save(SKBitmap bitmap, string path)
{
    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    using var file = File.Create(path);
    data.SaveTo(file);
}
