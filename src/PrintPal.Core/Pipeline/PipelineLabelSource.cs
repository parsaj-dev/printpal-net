using PrintPal.Core.Configuration;
using PrintPal.Core.Queue;
using SkiaSharp;

namespace PrintPal.Core.Pipeline;

/// <summary>Adapts a <see cref="ProcessedLabel"/> to the queue's <see cref="IPrintableLabel"/>.</summary>
public sealed class PipelineLabel : IPrintableLabel
{
    public PipelineLabel(ProcessedLabel label) => Label = label;

    public ProcessedLabel Label { get; }
    public string Kind => Label.Kind;
    public bool IsPrintable => Label.IsPrintable;
    public int PageIndex => Label.PageIndex;
    public int RegionIndex => Label.RegionIndex;
    public IReadOnlyList<string> BarcodeData => Label.Result.BarcodeData;

    public int PrintDpi(AppConfig config) => Label.PrintDpi(PipelineLabelSource.OptionsFrom(config));

    /// <summary>A copy of the (cached) render, because the queue disposes what it is handed and a retry needs the original.</summary>
    public SKBitmap RenderPrintImage(AppConfig config, bool fullPage) =>
        Label.RenderPrintImage(PipelineLabelSource.OptionsFrom(config), fullPage).Copy();
}

/// <summary>Runs the real detection pipeline for <see cref="PrintQueue"/>.</summary>
public sealed class PipelineLabelSource : ILabelSource
{
    private readonly LabelPipeline _pipeline;

    public PipelineLabelSource(LabelPipeline? pipeline = null) => _pipeline = pipeline ?? new LabelPipeline();

    public static PipelineOptions OptionsFrom(AppConfig config) => new()
    {
        DetectDpi = config.DetectDpi,
        PrintDpi = config.PrintDpi,
        CropMarginInches = config.CropMarginInches,
        SplitNup = config.SplitNup,
    };

    public IReadOnlyList<IPrintableLabel> Process(string source, AppConfig config, bool useLearnedCrops) =>
        _pipeline.ProcessFile(source, OptionsFrom(config)).Select(l => (IPrintableLabel)new PipelineLabel(l)).ToList();
}
