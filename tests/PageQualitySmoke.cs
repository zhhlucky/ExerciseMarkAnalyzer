using ExerciseMarkAnalyzer.Core;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

internal static class PageQualitySmoke
{
    private static int Main(string[] args)
    {
        if (args != null && args.Length > 0)
        {
            return InspectDirectory(args[0]);
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "ExerciseMarkAnalyzer-QualitySmoke-" +
            Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var sharpPath = Path.Combine(root, "sharp-portrait.png");
            var blurPath = Path.Combine(root, "blur-portrait.jpg");
            var landscapePath = Path.Combine(root, "landscape.png");
            CreateSharpPage(sharpPath);
            CreateBlurredPage(sharpPath, blurPath);
            CreateLandscapePage(landscapePath);

            var sharp = PageQualityInspector.Inspect(
                sharpPath,
                1200,
                1800);
            var blurred = PageQualityInspector.Inspect(
                blurPath,
                1200,
                1800);
            var landscape = PageQualityInspector.Inspect(
                landscapePath,
                1800,
                1200);

            Print("sharp", sharp);
            Print("blurred", blurred);
            Print("landscape", landscape);
            Require(sharp.IsAccepted, "清晰竖版页应通过预检。");
            Require(!blurred.IsAccepted, "明显模糊页应被拦截。");
            Require(!landscape.IsAccepted, "横版页应被拦截。");
            Console.WriteLine("page-quality=PASS");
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

    private static int InspectDirectory(string directory)
    {
        try
        {
            var files = Directory.GetFiles(directory)
                .Where(path =>
                    path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var inspections = files
                .AsParallel()
                .AsOrdered()
                .WithDegreeOfParallelism(4)
                .Select(path =>
                    PageQualityInspector.Inspect(path, 0, 0))
                .ToArray();
            stopwatch.Stop();
            var rejected = inspections.Count(item => !item.IsAccepted);
            var lowerResolution = inspections.Count(
                item => item.IsAccepted &&
                    !item.MeetsRecommendedResolution);
            Console.WriteLine(
                "batch-quality: pages={0}; accepted={1}; rejected={2}; lower-resolution={3}; elapsed={4:0.00}s",
                files.Length,
                files.Length - rejected,
                rejected,
                lowerResolution,
                stopwatch.Elapsed.TotalSeconds);
            for (var index = 0; index < inspections.Length; index++)
            {
                if (!inspections[index].IsAccepted)
                {
                    Console.WriteLine(
                        "REJECT {0}: {1}; sharpness={2:0.000}; edge={3:0.00000}",
                        Path.GetFileName(files[index]),
                        inspections[index].BlockingReason,
                        inspections[index].SharpnessScore,
                        inspections[index].StrongEdgeRatio);
                }
            }
            return rejected == 0 ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void CreateSharpPage(string path)
    {
        using (var bitmap = new Bitmap(
            1200,
            1800,
            PixelFormat.Format24bppRgb))
        using (var graphics = Graphics.FromImage(bitmap))
        using (var title = new Font("Microsoft YaHei UI", 32))
        using (var body = new Font("Microsoft YaHei UI", 22))
        using (var red = new Pen(Color.Red, 9))
        {
            graphics.Clear(Color.White);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.DrawString(
                "竖版练习清晰度测试",
                title,
                Brushes.Black,
                85,
                55);
            for (var row = 0; row < 18; row++)
            {
                var y = 150 + row * 82;
                graphics.DrawString(
                    (row + 1) + "、请完成下面的计算并写出答案。",
                    body,
                    Brushes.Black,
                    80,
                    y);
                graphics.DrawLine(
                    Pens.LightGray,
                    80,
                    y + 56,
                    1110,
                    y + 56);
            }
            graphics.DrawLine(red, 925, 285, 970, 330);
            graphics.DrawLine(red, 970, 330, 1060, 235);
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    private static void CreateBlurredPage(
        string sourcePath,
        string outputPath)
    {
        using (var source = new Bitmap(sourcePath))
        using (var tiny = new Bitmap(90, 135))
        {
            using (var graphics = Graphics.FromImage(tiny))
            {
                graphics.InterpolationMode =
                    InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(
                    source,
                    new Rectangle(0, 0, tiny.Width, tiny.Height));
            }
            using (var blurred = new Bitmap(
                source.Width,
                source.Height,
                PixelFormat.Format24bppRgb))
            using (var graphics = Graphics.FromImage(blurred))
            {
                graphics.InterpolationMode =
                    InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(
                    tiny,
                    new Rectangle(0, 0, blurred.Width, blurred.Height));
                blurred.Save(outputPath, ImageFormat.Jpeg);
            }
        }
    }

    private static void CreateLandscapePage(string path)
    {
        using (var bitmap = new Bitmap(
            1800,
            1200,
            PixelFormat.Format24bppRgb))
        using (var graphics = Graphics.FromImage(bitmap))
        using (var font = new Font("Microsoft YaHei UI", 28))
        {
            graphics.Clear(Color.White);
            for (var row = 0; row < 12; row++)
            {
                graphics.DrawString(
                    (row + 1) + "、横版页面",
                    font,
                    Brushes.Black,
                    80,
                    65 + row * 88);
            }
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    private static void Print(
        string label,
        PageQualityInspection inspection)
    {
        Console.WriteLine(
            "{0}: accepted={1}; contrast={2:0.000}; sharpness={3:0.000}; edge={4:0.00000}; reason={5}",
            label,
            inspection.IsAccepted,
            inspection.ContrastScore,
            inspection.SharpnessScore,
            inspection.StrongEdgeRatio,
            inspection.BlockingReason ?? "-");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
