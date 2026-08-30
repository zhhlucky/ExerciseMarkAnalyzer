using ExerciseMarkAnalyzer.Core;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

internal static class A3PortraitSmoke
{
    private static int Main()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "ExerciseMarkAnalyzer-A3Smoke-" +
            Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var pagePath = Path.Combine(root, "a3-portrait-two-column.png");
            CreateA3PortraitPage(pagePath);
            using (var page = new Bitmap(pagePath))
            {
                var detection = QuestionDetector.DetectDetailed(page);
                var quality = PageQualityInspector.Inspect(
                    pagePath,
                    page.Width,
                    page.Height);
                var left = detection.Regions.Count(item =>
                    item.X + item.Width * 0.5 < 0.5);
                var right = detection.Regions.Count - left;
                Console.WriteLine(
                    "a3-portrait: columns={0}; regions={1}; left={2}; right={3}; quality={4}; confidence={5:0.000}",
                    detection.ColumnCount,
                    detection.Regions.Count,
                    left,
                    right,
                    quality.IsAccepted,
                    detection.Confidence);
                Require(
                    detection.ColumnCount == 2,
                    "A3竖版双栏没有识别为两栏。");
                Require(
                    left >= 4 && right >= 4,
                    "A3竖版双栏漏掉一侧题区。");
                Require(
                    quality.IsAccepted,
                    "清晰A3竖版页没有通过拍摄质量预检。");

                var fullAnchors = QuestionAnchorDetector
                    .DetectAsync(pagePath)
                    .GetAwaiter()
                    .GetResult();
                var leftPath = Path.Combine(root, "left.png");
                var rightPath = Path.Combine(root, "right.png");
                using (var leftImage = page.Clone(
                    new Rectangle(0, 0, 800, page.Height),
                    PixelFormat.Format24bppRgb))
                using (var rightImage = page.Clone(
                    new Rectangle(800, 0, 800, page.Height),
                    PixelFormat.Format24bppRgb))
                {
                    leftImage.Save(leftPath, ImageFormat.Png);
                    rightImage.Save(rightPath, ImageFormat.Png);
                }
                var leftAnchors = QuestionAnchorDetector
                    .DetectAsync(leftPath)
                    .GetAwaiter()
                    .GetResult();
                var rightAnchors = QuestionAnchorDetector
                    .DetectAsync(rightPath)
                    .GetAwaiter()
                    .GetResult();
                var combined = TwoColumnQuestionAnchorDetector
                    .DetectAsync(
                        pagePath,
                        0.5,
                        root,
                        System.Threading.CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
                Console.WriteLine(
                    "anchors: full={0}; left={1}; right={2}; combined={3}; labels-left={4}; labels-right={5}",
                    fullAnchors.Anchors.Count,
                    leftAnchors.Anchors.Count,
                    rightAnchors.Anchors.Count,
                    combined.Anchors.Count,
                    String.Join(
                        ",",
                        leftAnchors.Anchors.Select(item => item.Label)),
                    String.Join(
                        ",",
                        rightAnchors.Anchors.Select(item => item.Label)));
                Require(
                    combined.HasBothColumns &&
                    combined.Anchors.Count ==
                        leftAnchors.Anchors.Count +
                        rightAnchors.Anchors.Count,
                    "A3双栏题号没有按左右栏完整合并。");
                Require(
                    !Directory.GetFiles(
                        root,
                        ".two-column-*.png").Any(),
                    "双栏识别临时文件没有自动清理。");
            }
            Console.WriteLine("a3-portrait=PASS");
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

    private static void CreateA3PortraitPage(string path)
    {
        using (var page = new Bitmap(
            1600,
            2260,
            PixelFormat.Format24bppRgb))
        using (var graphics = Graphics.FromImage(page))
        using (var title = new Font("Microsoft YaHei UI", 34))
        using (var body = new Font("Microsoft YaHei UI", 23))
        using (var thin = new Pen(Color.LightGray, 2))
        {
            graphics.Clear(Color.White);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.DrawString(
                "A3竖版双栏练习",
                title,
                Brushes.Black,
                585,
                45);
            DrawColumn(graphics, body, thin, 70, 735, 1);
            DrawColumn(graphics, body, thin, 865, 735, 7);
            page.Save(path, ImageFormat.Png);
        }
    }

    private static void DrawColumn(
        Graphics graphics,
        Font font,
        Pen thin,
        int left,
        int width,
        int firstQuestion)
    {
        for (var index = 0; index < 6; index++)
        {
            var number = firstQuestion + index;
            var top = 155 + index * 335;
            graphics.DrawString(
                number + "、计算下面各题，并写出解答过程。",
                font,
                Brushes.Black,
                left,
                top);
            graphics.DrawString(
                "（1）24×36 =        （2）验算：________",
                font,
                Brushes.Black,
                left + 28,
                top + 68);
            graphics.DrawString(
                "答：________________________________",
                font,
                Brushes.Black,
                left + 28,
                top + 142);
            graphics.DrawLine(
                thin,
                left,
                top + 265,
                left + width,
                top + 265);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
