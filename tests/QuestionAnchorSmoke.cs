using ExerciseMarkAnalyzer.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

internal static class QuestionAnchorSmoke
{
    private sealed class SampleExpectation
    {
        public string Path;
        public string[] Primary;
        public string[] Secondary;
        public int[] HighResolutionScales;
    }

    public static int Main(string[] args)
    {
        string firstPath = args.Length >= 1
            ? args[0]
            : Environment.GetEnvironmentVariable("EXERCISEMARK_SAMPLE_ONE");
        string secondPath = args.Length >= 2
            ? args[1]
            : Environment.GetEnvironmentVariable("EXERCISEMARK_SAMPLE_TWO");
        var samples = new[]
        {
            new SampleExpectation
            {
                Path = firstPath,
                Primary = new[] { "7", "8", "9", "10" },
                Secondary = new[]
                {
                    "7（1）", "7（2）", "7（3）",
                    "8（1）", "8（2）"
                },
                HighResolutionScales = new int[0]
            },
            new SampleExpectation
            {
                Path = secondPath,
                Primary = new[]
                {
                    "1", "2", "3", "4", "5", "6", "7", "8"
                },
                Secondary = new[] { "6（1）", "6（2）" },
                HighResolutionScales = new[] { 2, 3 }
            }
        };

        int executed = 0;
        for (int index = 0; index < samples.Length; index++)
        {
            if (String.IsNullOrWhiteSpace(samples[index].Path) ||
                !File.Exists(samples[index].Path))
            {
                Console.WriteLine(
                    "SKIP missing sample: {0}", samples[index].Path);
                continue;
            }
            int status = RunSample(samples[index]);
            if (status != 0)
            {
                return status + index * 20;
            }
            executed++;
        }
        if (executed == 0)
        {
            Console.Error.WriteLine("No real question-anchor sample exists.");
            return 2;
        }
        Console.WriteLine(
            "question-anchor samples passed: {0}/{1}",
            executed,
            samples.Length);
        return 0;
    }

    private static int RunSample(SampleExpectation sample)
    {
        QuestionAnchorDetectionResult result =
            QuestionAnchorDetector.DetectAsync(sample.Path)
                .GetAwaiter()
                .GetResult();
        QuestionAnchor[] primary = result.Anchors
            .Where(anchor => anchor.Level == QuestionAnchorLevel.Primary)
            .OrderBy(anchor => anchor.AnchorBounds.Y)
            .ToArray();
        QuestionAnchor[] secondary = result.Anchors
            .Where(anchor => anchor.Level == QuestionAnchorLevel.Secondary)
            .OrderBy(anchor => anchor.AnchorBounds.Y)
            .ToArray();

        Console.WriteLine(
            "{0}: OCR={1} ({2}); fallback={3}; anchors={4}",
            Path.GetFileName(sample.Path),
            result.OcrAvailable,
            result.OcrLanguageTag,
            result.UsedLayoutFallback,
            result.Anchors.Count);
        foreach (QuestionAnchor anchor in result.Anchors)
        {
            Console.WriteLine(
                "  {0,-7} L{1} anchor=({2:0.000},{3:0.000},{4:0.000},{5:0.000}) regionY={6:0.000}..{7:0.000} confidence={8:0.00} source={9} raw={10}",
                anchor.Label,
                (int)anchor.Level,
                anchor.AnchorBounds.X,
                anchor.AnchorBounds.Y,
                anchor.AnchorBounds.Width,
                anchor.AnchorBounds.Height,
                anchor.Bounds.Y,
                anchor.Bounds.Bottom,
                anchor.Confidence,
                anchor.Source,
                anchor.RawText);
        }

        if (!primary.Select(anchor => anchor.Label)
                .SequenceEqual(sample.Primary))
        {
            Console.Error.WriteLine(
                "Primary mismatch. Expected [{0}], actual [{1}].",
                String.Join(",", sample.Primary),
                String.Join(
                    ",", primary.Select(anchor => anchor.Label)));
            return 3;
        }
        string[] actualSecondary = secondary
            .Select(anchor => anchor.Label)
            .ToArray();
        foreach (string expected in sample.Secondary)
        {
            if (!actualSecondary.Contains(expected))
            {
                Console.Error.WriteLine(
                    "Missing secondary anchor {0}; actual [{1}].",
                    expected,
                    String.Join(",", actualSecondary));
                return 4;
            }
        }
        if (actualSecondary.Any(label =>
            !sample.Secondary.Contains(label)))
        {
            Console.Error.WriteLine(
                "Unexpected secondary anchors: [{0}].",
                String.Join(",", actualSecondary.Where(label =>
                    !sample.Secondary.Contains(label))));
            return 5;
        }
        if (!IsReadingOrder(result.Anchors))
        {
            Console.Error.WriteLine("Anchors are not in reading order.");
            return 6;
        }
        if (!RegionsFormNonOverlappingLeafSegments(
                primary, secondary))
        {
            Console.Error.WriteLine(
                "Question regions do not form non-overlapping leaf segments.");
            return 7;
        }
        if (!SecondaryRegionsEndAtNextSiblingOrParent(
                primary, secondary))
        {
            Console.Error.WriteLine(
                "A secondary region has an invalid same-level boundary.");
            return 8;
        }
        using (var bitmap = new Bitmap(sample.Path))
        {
            QuestionAnchorDetectionResult fallback =
                QuestionAnchorDetector.Detect(bitmap);
            QuestionAnchor[] fallbackPrimary =
                fallback.Anchors
                    .Where(anchor =>
                        anchor.Level == QuestionAnchorLevel.Primary)
                    .OrderBy(anchor => anchor.AnchorBounds.Y)
                    .ToArray();
            if (!fallbackPrimary.Select(anchor => anchor.Label)
                    .SequenceEqual(sample.Primary))
            {
                Console.Error.WriteLine(
                    "No-OCR primary fallback mismatch. Expected [{0}], actual [{1}].",
                    String.Join(",", sample.Primary),
                    String.Join(
                        ",",
                        fallbackPrimary.Select(anchor => anchor.Label)));
                    return 9;
            }
            Console.WriteLine(
                "  no-OCR fallback: [{0}]",
                String.Join(
                    ",",
                    fallback.Anchors.Select(anchor => anchor.Label)));
        }
        int highResolutionStatus = RunHighResolutionCopies(sample);
        if (highResolutionStatus != 0)
        {
            return highResolutionStatus;
        }
        return 0;
    }

    private static int RunHighResolutionCopies(
        SampleExpectation sample)
    {
        if (sample.HighResolutionScales == null ||
            sample.HighResolutionScales.Length == 0)
        {
            return 0;
        }
        string temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "QuestionAnchorSmoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            using (var source = new Bitmap(sample.Path))
            {
                foreach (int scale in sample.HighResolutionScales)
                {
                    string path = Path.Combine(
                        temporaryDirectory,
                        "sample-" + scale + "x.png");
                    using (var enlarged = new Bitmap(
                        source.Width * scale,
                        source.Height * scale,
                        PixelFormat.Format24bppRgb))
                    {
                        using (Graphics graphics =
                            Graphics.FromImage(enlarged))
                        {
                            graphics.Clear(Color.White);
                            graphics.CompositingQuality =
                                CompositingQuality.HighQuality;
                            graphics.InterpolationMode =
                                InterpolationMode.HighQualityBicubic;
                            graphics.PixelOffsetMode =
                                PixelOffsetMode.HighQuality;
                            graphics.DrawImage(
                                source,
                                new Rectangle(
                                    0,
                                    0,
                                    enlarged.Width,
                                    enlarged.Height));
                        }
                        enlarged.Save(path, ImageFormat.Png);
                    }

                    QuestionAnchorDetectionResult result =
                        QuestionAnchorDetector.DetectAsync(path)
                            .GetAwaiter()
                            .GetResult();
                    string[] primary = result.Anchors
                        .Where(anchor =>
                            anchor.Level ==
                            QuestionAnchorLevel.Primary)
                        .OrderBy(anchor => anchor.AnchorBounds.Y)
                        .Select(anchor => anchor.Label)
                        .ToArray();
                    string[] secondary = result.Anchors
                        .Where(anchor =>
                            anchor.Level ==
                            QuestionAnchorLevel.Secondary)
                        .OrderBy(anchor => anchor.AnchorBounds.Y)
                        .Select(anchor => anchor.Label)
                        .ToArray();
                    Console.WriteLine(
                        "  high-resolution {0}x: {1}x{2}; engine-limit={3}; effective-cap={4}; anchors={5}",
                        scale,
                        source.Width * scale,
                        source.Height * scale,
                        Windows.Media.Ocr.OcrEngine.MaxImageDimension,
                        Math.Min(
                            Windows.Media.Ocr.OcrEngine.MaxImageDimension,
                            2600U),
                        result.Anchors.Count);
                    if (!primary.SequenceEqual(sample.Primary) ||
                        !secondary.SequenceEqual(sample.Secondary))
                    {
                        Console.Error.WriteLine(
                            "High-resolution {0}x mismatch. Primary [{1}], secondary [{2}].",
                            scale,
                            String.Join(",", primary),
                            String.Join(",", secondary));
                        return 10 + scale;
                    }
                }
            }
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, true);
            }
        }
        return 0;
    }

    private static bool IsReadingOrder(
        IList<QuestionAnchor> anchors)
    {
        for (int index = 1; index < anchors.Count; index++)
        {
            if (anchors[index].AnchorBounds.Y + 0.000001 <
                anchors[index - 1].AnchorBounds.Y)
            {
                return false;
            }
        }
        return true;
    }

    private static bool RegionsFormNonOverlappingLeafSegments(
        IList<QuestionAnchor> primary,
        IList<QuestionAnchor> secondary)
    {
        for (int parentIndex = 0;
             parentIndex < primary.Count;
             parentIndex++)
        {
            double parentBandBottom = parentIndex + 1 < primary.Count
                ? primary[parentIndex + 1].AnchorBounds.Y
                : 1.0;
            QuestionAnchor[] children = secondary
                .Where(anchor =>
                    anchor.AnchorBounds.Y >=
                        primary[parentIndex].AnchorBounds.Y &&
                    anchor.AnchorBounds.Y < parentBandBottom)
                .OrderBy(anchor => anchor.AnchorBounds.Y)
                .ToArray();
            double expectedPrimaryBottom = children.Length > 0
                ? children[0].AnchorBounds.Y
                : parentBandBottom;
            if (Math.Abs(
                    primary[parentIndex].Bounds.Bottom -
                    expectedPrimaryBottom) > 0.00001)
            {
                return false;
            }
        }
        return true;
    }

    private static bool SecondaryRegionsEndAtNextSiblingOrParent(
        IList<QuestionAnchor> primary,
        IList<QuestionAnchor> secondary)
    {
        for (int parentIndex = 0;
             parentIndex < primary.Count;
             parentIndex++)
        {
            QuestionAnchor parent = primary[parentIndex];
            double parentBandBottom = parentIndex + 1 < primary.Count
                ? primary[parentIndex + 1].AnchorBounds.Y
                : 1.0;
            QuestionAnchor[] children = secondary
                .Where(anchor =>
                    anchor.AnchorBounds.Y >= parent.AnchorBounds.Y &&
                    anchor.AnchorBounds.Y < parentBandBottom)
                .OrderBy(anchor => anchor.AnchorBounds.Y)
                .ToArray();
            for (int index = 0; index < children.Length; index++)
            {
                double expectedBottom = index + 1 < children.Length
                    ? children[index + 1].AnchorBounds.Y
                    : parentBandBottom;
                if (Math.Abs(
                        children[index].Bounds.Bottom -
                        expectedBottom) > 0.00001)
                {
                    return false;
                }
            }
        }
        return true;
    }
}
