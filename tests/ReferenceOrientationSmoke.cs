using ExerciseMarkAnalyzer.Core;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

internal static class ReferenceOrientationSmoke
{
    private static readonly int[] SourceRotations =
    {
        0,
        90,
        180,
        270
    };

    private static readonly int[] ExpectedCorrections =
    {
        0,
        270,
        180,
        90
    };

    private static int Main(string[] args)
    {
        if (args == null ||
            args.Length < 1 ||
            args.Length > 2)
        {
            Console.Error.WriteLine(
                "Usage: ReferenceOrientationSmoke " +
                "<upright-reference-image> [sideways-reference-image]");
            return 2;
        }

        var inputPath = Path.GetFullPath(args[0]);
        if (!File.Exists(inputPath))
        {
            Console.Error.WriteLine(
                "Reference image does not exist: " + inputPath);
            return 2;
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "ExerciseMarkAnalyzer-OrientationSmoke-" +
            Guid.NewGuid().ToString("N"));
        var inputDirectory = Path.Combine(root, "inputs");
        var selectorTemporaryDirectory =
            Path.Combine(root, "selector-temp");

        try
        {
            Directory.CreateDirectory(inputDirectory);
            Directory.CreateDirectory(selectorTemporaryDirectory);

            using (var source = LoadBitmapUnlocked(inputPath))
            {
                if (source.Width >= source.Height)
                {
                    throw new InvalidOperationException(
                        "The regression baseline must be an upright " +
                        "portrait reference image.");
                }

                for (var index = 0;
                    index < SourceRotations.Length;
                    index++)
                {
                    RunOrientationCase(
                        source,
                        SourceRotations[index],
                        ExpectedCorrections[index],
                        inputDirectory,
                        selectorTemporaryDirectory);
                }

                RunBlankPageCase(
                    source.Size,
                    inputDirectory,
                    selectorTemporaryDirectory);
                RunDeclaredUprightLayoutCase(
                    source.Size,
                    inputDirectory,
                    selectorTemporaryDirectory);
            }
            if (args.Length == 2)
            {
                RunSidewaysIntegrationCase(
                    Path.GetFullPath(args[1]),
                    selectorTemporaryDirectory);
            }

            AssertNoOrientationDirectories(
                selectorTemporaryDirectory,
                "after all regression cases");
            Console.WriteLine(
                "orientation-regression=OK; rotations=4; " +
                "blank-rejected=yes; declared-upright-fallback=yes; " +
                "sideways-reference=" +
                (args.Length == 2 ? "8" : "skipped") + "; " +
                "temporary-directories=clean");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private static void RunOrientationCase(
        Bitmap uprightSource,
        int sourceRotation,
        int expectedCorrection,
        string inputDirectory,
        string selectorTemporaryDirectory)
    {
        var path = Path.Combine(
            inputDirectory,
            "source-rotation-" + sourceRotation + ".png");
        using (var rotated =
            ReferenceOrientationSelector.CreateRotatedCopy(
                uprightSource,
                sourceRotation))
        {
            rotated.Save(path, ImageFormat.Png);
        }

        var result = ReferenceOrientationSelector
            .SelectAsync(
                path,
                selectorTemporaryDirectory,
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        PrintResult(
            "source-rotation-" + sourceRotation,
            result);
        AssertNoOrientationDirectories(
            selectorTemporaryDirectory,
            "after source rotation " + sourceRotation);

        if (!result.IsAccepted)
        {
            throw new InvalidOperationException(
                String.Format(
                    CultureInfo.InvariantCulture,
                    "Source rotation {0} was rejected. {1}",
                    sourceRotation,
                    result.Message));
        }
        if (result.AppliedRotationDegrees != expectedCorrection)
        {
            throw new InvalidOperationException(
                String.Format(
                    CultureInfo.InvariantCulture,
                    "Source rotation {0} expected correction {1}, " +
                    "but selector returned {2}.",
                    sourceRotation,
                    expectedCorrection,
                    result.AppliedRotationDegrees));
        }
    }

    private static void RunBlankPageCase(
        Size sourceSize,
        string inputDirectory,
        string selectorTemporaryDirectory)
    {
        var path = Path.Combine(inputDirectory, "blank-page.png");
        using (var blank = new Bitmap(
            sourceSize.Width,
            sourceSize.Height,
            PixelFormat.Format24bppRgb))
        using (var graphics = Graphics.FromImage(blank))
        {
            graphics.Clear(Color.White);
            blank.Save(path, ImageFormat.Png);
        }

        var result = ReferenceOrientationSelector
            .SelectAsync(
                path,
                selectorTemporaryDirectory,
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        PrintResult("blank-page", result);
        AssertNoOrientationDirectories(
            selectorTemporaryDirectory,
            "after blank-page rejection");

        if (result.IsAccepted)
        {
            throw new InvalidOperationException(
                "A pure white page must be rejected, but orientation " +
                "selection accepted rotation " +
                result.AppliedRotationDegrees + ".");
        }

        var declaredResult = ReferenceOrientationSelector
            .SelectAsync(
                path,
                selectorTemporaryDirectory,
                CancellationToken.None,
                true)
            .GetAwaiter()
            .GetResult();
        AssertNoOrientationDirectories(
            selectorTemporaryDirectory,
            "after declared blank-page rejection");
        if (declaredResult.IsAccepted)
        {
            throw new InvalidOperationException(
                "The declared-upright fallback must not accept a " +
                "blank page.");
        }
    }

    private static void RunDeclaredUprightLayoutCase(
        Size sourceSize,
        string inputDirectory,
        string selectorTemporaryDirectory)
    {
        var width = Math.Max(720, sourceSize.Width);
        var height = Math.Max(
            width + 240,
            sourceSize.Height);
        var path = Path.Combine(
            inputDirectory,
            "layout-only-portrait.png");
        using (var page = new Bitmap(
            width,
            height,
            PixelFormat.Format24bppRgb))
        using (var graphics = Graphics.FromImage(page))
        using (var pen = new Pen(Color.Black, 3))
        {
            graphics.Clear(Color.White);
            graphics.DrawRectangle(
                pen,
                28,
                28,
                width - 56,
                height - 56);
            var top = 110;
            var step = (height - 190) / 8;
            for (var index = 0; index < 8; index++)
            {
                var y = top + index * step;
                graphics.FillEllipse(
                    Brushes.Black,
                    62,
                    y + 10,
                    16,
                    16);
                graphics.DrawRectangle(
                    pen,
                    108,
                    y,
                    width - 190,
                    Math.Max(34, step / 2));
                graphics.DrawLine(
                    pen,
                    60,
                    y + step - 18,
                    width - 60,
                    y + step - 18);
            }
            page.Save(path, ImageFormat.Png);
        }

        var strictResult = ReferenceOrientationSelector
            .SelectAsync(
                path,
                selectorTemporaryDirectory,
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        PrintResult("layout-only-strict", strictResult);
        if (strictResult.IsAccepted)
        {
            throw new InvalidOperationException(
                "Layout-only page unexpectedly passed strict " +
                "text-direction selection.");
        }

        var declaredResult = ReferenceOrientationSelector
            .SelectAsync(
                path,
                selectorTemporaryDirectory,
                CancellationToken.None,
                true)
            .GetAwaiter()
            .GetResult();
        PrintResult("layout-only-declared-upright", declaredResult);
        AssertNoOrientationDirectories(
            selectorTemporaryDirectory,
            "after declared-upright layout fallback");
        if (!declaredResult.IsAccepted ||
            !declaredResult.UsedDeclaredUprightFallback ||
            declaredResult.AppliedRotationDegrees != 0)
        {
            throw new InvalidOperationException(
                "A clear portrait layout was not accepted through " +
                "the declared-upright fallback.");
        }
    }

    private static void RunSidewaysIntegrationCase(
        string path,
        string selectorTemporaryDirectory)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                "Sideways integration reference was not found.",
                path);
        }
        var result = ReferenceOrientationSelector
            .SelectAsync(
                path,
                selectorTemporaryDirectory,
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        PrintResult("sideways-reference", result);
        AssertNoOrientationDirectories(
            selectorTemporaryDirectory,
            "after sideways integration reference");
        if (!result.IsAccepted ||
            result.AppliedRotationDegrees != 270 ||
            result.Best == null)
        {
            throw new InvalidOperationException(
                "The known sideways reference must be corrected by 270°.");
        }

        var anchors = result.Best.AnchorDetection;
        var layout = result.Best.LayoutDetection;
        var primaryLabels = anchors.Anchors
            .Where(item =>
                item.Level == QuestionAnchorLevel.Primary)
            .Select(item => item.LocalLabel)
            .ToArray();
        if (!primaryLabels.SequenceEqual(
            new[] { "2", "3", "4", "5", "6", "7", "8" }))
        {
            throw new InvalidOperationException(
                "The known reference no longer exposes the expected " +
                "2-through-8 anchor sequence.");
        }
        if (!QuestionRegionPlanner
                .ShouldCompleteMissingLeadingQuestion(
                    anchors,
                    layout) ||
            layout.Regions.Count != 8 ||
            layout.Regions.Any(item =>
                item.Width * item.Height >= 0.30))
        {
            throw new InvalidOperationException(
                "The sideways reference was not completed to exactly " +
                "eight bounded question regions.");
        }
        Console.WriteLine(
            "sideways-reference: rotation=270; anchors=7; " +
            "leading-completion=yes; final-regions=8; giant-regions=0");
    }

    private static void PrintResult(
        string caseName,
        ReferenceOrientationResult result)
    {
        Console.WriteLine(
            String.Format(
                CultureInfo.InvariantCulture,
                "case={0}; accepted={1}; applied={2}; " +
                "confidence={3:0.000}; margin={4:0.000}",
                caseName,
                result.IsAccepted ? "yes" : "no",
                result.AppliedRotationDegrees,
                result.OrientationConfidence,
                result.Margin));

        foreach (var candidate in result.Candidates
            .OrderBy(item => item.AppliedRotationDegrees))
        {
            var layoutCount =
                candidate.LayoutDetection == null ||
                candidate.LayoutDetection.Regions == null
                    ? 0
                    : candidate.LayoutDetection.Regions.Count;
            Console.WriteLine(
                String.Format(
                    CultureInfo.InvariantCulture,
                    "  candidate={0}; score={1:0.000}; " +
                    "eligible={2}; anchors={3}; primary={4}; " +
                    "trusted={5}; ocr={6}; layout={7}",
                    candidate.AppliedRotationDegrees,
                    candidate.Score,
                    candidate.IsEligible ? "yes" : "no",
                    candidate.AnchorCount,
                    candidate.PrimaryAnchorCount,
                    candidate.TrustedAnchorCount,
                    candidate.OcrAnchorCount,
                    layoutCount));
        }
    }

    private static void AssertNoOrientationDirectories(
        string selectorTemporaryDirectory,
        string stage)
    {
        if (!Directory.Exists(selectorTemporaryDirectory))
        {
            throw new InvalidOperationException(
                "Selector temporary root unexpectedly disappeared " +
                stage + ".");
        }

        var leftovers = Directory.GetDirectories(
            selectorTemporaryDirectory,
            ".orientation-*",
            SearchOption.TopDirectoryOnly);
        if (leftovers.Length != 0)
        {
            throw new InvalidOperationException(
                String.Format(
                    CultureInfo.InvariantCulture,
                    "Selector left {0} .orientation temporary " +
                    "director{1} {2}: {3}",
                    leftovers.Length,
                    leftovers.Length == 1 ? "y" : "ies",
                    stage,
                    String.Join(", ", leftovers)));
        }
    }

    private static Bitmap LoadBitmapUnlocked(string path)
    {
        using (var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete))
        using (var image = Image.FromStream(stream, true, true))
        {
            return new Bitmap(image);
        }
    }
}
