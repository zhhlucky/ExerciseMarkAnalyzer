using ExerciseMarkAnalyzer.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;

internal static class ThinPenMarkRegression
{
    private const int CanvasWidth = 360;
    private const int CanvasHeight = 220;

    private enum MarkShape
    {
        Tick,
        Cross,
        PartialTick,
        PartialCross,
        Circle
    }

    private enum Degradation
    {
        AntiAlias,
        Jpeg,
        ScaledJpeg
    }

    private sealed class Failure
    {
        public string Name;
        public string Message;
        public Bitmap Image;
    }

    public static int Main(string[] args)
    {
        string outputDirectory = args.Length > 0
            ? Path.GetFullPath(args[0])
            : null;
        if (!String.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        var failures = new List<Failure>();
        int positiveCases = 0;
        int negativeCases = 0;

        foreach (int width in new[] { 1, 2, 3, 4 })
        {
            foreach (Degradation degradation in Enum.GetValues(
                typeof(Degradation)))
            {
                foreach (MarkShape shape in Enum.GetValues(
                    typeof(MarkShape)))
                {
                    bool expectedCorrect = shape == MarkShape.Tick;
                    using (Bitmap image = CreateMarkedSample(
                        shape,
                        width,
                        degradation))
                    {
                        ClassificationResult result =
                            MarkClassifier.Classify(image);
                        positiveCases++;
                        string name = String.Format(
                            CultureInfo.InvariantCulture,
                            "{0}-{1}px-{2}",
                            shape,
                            width,
                            degradation);
                        string mismatch = ValidateMarkedResult(
                            shape,
                            expectedCorrect,
                            result);
                        if (mismatch != null)
                        {
                            failures.Add(new Failure
                            {
                                Name = name,
                                Message = mismatch,
                                Image = new Bitmap(image)
                            });
                        }
                    }
                }
            }
        }

        foreach (Degradation degradation in Enum.GetValues(
            typeof(Degradation)))
        {
            using (Bitmap blank = CreateBlankSample(degradation))
            {
                negativeCases++;
                AddNegativeFailure(
                    failures,
                    "Blank-" + degradation,
                    blank,
                    MarkClassifier.Classify(blank));
            }

            RedSuppressionMask printedMask;
            using (Bitmap printed = CreatePrintedRedSample(
                degradation,
                false,
                out printedMask))
            {
                negativeCases++;
                AddNegativeFailure(
                    failures,
                    "PrintedRed-" + degradation,
                    printed,
                    MarkClassifier.Classify(
                        printed,
                        new NormalizedRectangle(0, 0, 1, 1),
                        printedMask,
                        1));
            }

            RedSuppressionMask printedWithCrossMask;
            using (Bitmap printedWithCross = CreatePrintedRedSample(
                degradation,
                true,
                out printedWithCrossMask))
            {
                positiveCases++;
                ClassificationResult result = MarkClassifier.Classify(
                    printedWithCross,
                    new NormalizedRectangle(0, 0, 1, 1),
                    printedWithCrossMask,
                    1);
                if (result.IsCorrect)
                {
                    failures.Add(new Failure
                    {
                        Name = "PrintedRedWithThinCross-" + degradation,
                        Message = Describe(
                            "teacher cross must remain incorrect after " +
                            "printed-red suppression",
                            result),
                        Image = new Bitmap(printedWithCross)
                    });
                }
            }
        }

        foreach (Color ink in new[]
        {
            Color.FromArgb(105, 52, 58),
            Color.FromArgb(175, 112, 118)
        })
        {
            foreach (int width in new[] { 2, 3 })
            {
                foreach (MarkShape shape in new[]
                {
                    MarkShape.Tick,
                    MarkShape.Cross,
                    MarkShape.PartialTick,
                    MarkShape.PartialCross
                })
                {
                    using (Bitmap image = CreateRealInkSample(
                        shape,
                        width,
                        ink,
                        false))
                    {
                        positiveCases++;
                        ClassificationResult result =
                            MarkClassifier.Classify(image);
                        string mismatch = ValidateMarkedResult(
                            shape,
                            shape == MarkShape.Tick,
                            result);
                        if (mismatch != null)
                        {
                            failures.Add(new Failure
                            {
                                Name = String.Format(
                                    CultureInfo.InvariantCulture,
                                    "RealInk-{0}-{1}px-{2}-{3}-{4}",
                                    shape,
                                    width,
                                    ink.R,
                                    ink.G,
                                    ink.B),
                                Message = mismatch,
                                Image = new Bitmap(image)
                            });
                        }
                    }
                }
            }

            foreach (MarkShape compactShape in new[]
            {
                MarkShape.Tick,
                MarkShape.Cross,
                MarkShape.PartialCross
            })
            {
                using (Bitmap compact = CreateRealInkSample(
                    compactShape,
                    2,
                    ink,
                    true))
                {
                    positiveCases++;
                    ClassificationResult result =
                        MarkClassifier.Classify(compact);
                    string mismatch = ValidateMarkedResult(
                        compactShape,
                        compactShape == MarkShape.Tick,
                        result);
                    if (mismatch != null)
                    {
                        failures.Add(new Failure
                        {
                            Name = String.Format(
                                CultureInfo.InvariantCulture,
                                "CompactInk-{0}-{1}-{2}-{3}",
                                compactShape,
                                ink.R,
                                ink.G,
                                ink.B),
                            Message = mismatch,
                            Image = new Bitmap(compact)
                        });
                    }
                }
            }
        }

        using (Bitmap warmShadow = CreateWarmShadowSample())
        {
            negativeCases++;
            AddNegativeFailure(
                failures,
                "WarmPaperShadow",
                warmShadow,
                MarkClassifier.Classify(warmShadow));
        }

        WriteDiagnostics(outputDirectory, failures);
        Console.WriteLine(
            "thin-pen-cases={0}; negative-cases={1}; failures={2}",
            positiveCases,
            negativeCases,
            failures.Count);
        foreach (Failure failure in failures)
        {
            Console.WriteLine(
                "FAIL {0}: {1}",
                failure.Name,
                failure.Message);
            failure.Image.Dispose();
        }
        if (failures.Count != 0)
        {
            return 1;
        }

        Console.WriteLine(
            "thin-pen=PASS; widths=1,2,3,4; antialias=yes; jpeg=yes; " +
            "scale=70%; real-ink=yes; compact=24px; " +
            "blank=no-false-positive; warm-shadow=no-false-positive; " +
            "printed-red=suppressed");
        return 0;
    }

    private static string ValidateMarkedResult(
        MarkShape shape,
        bool expectedCorrect,
        ClassificationResult result)
    {
        if (result.Decision == QuestionDecision.Unknown)
        {
            return Describe("decision must be resolved", result);
        }
        if (result.IsCorrect != expectedCorrect)
        {
            return Describe(
                expectedCorrect
                    ? "complete tick must be correct"
                    : "error mark must be incorrect",
                result);
        }

        if (shape == MarkShape.Tick &&
            result.MarkKind != RedMarkKind.Tick)
        {
            return Describe("complete tick must be identified as Tick", result);
        }
        if ((shape == MarkShape.PartialTick ||
             shape == MarkShape.PartialCross) &&
            result.MarkKind != RedMarkKind.PartialTickOrCross &&
            result.MarkKind != RedMarkKind.OtherErrorMark)
        {
            return Describe(
                "partial mark must remain an error-mark category",
                result);
        }
        return null;
    }

    private static void AddNegativeFailure(
        IList<Failure> failures,
        string name,
        Bitmap image,
        ClassificationResult result)
    {
        if (!result.IsCorrect || result.MarkKind != RedMarkKind.None)
        {
            failures.Add(new Failure
            {
                Name = name,
                Message = Describe(
                    "blank or suppressed printed red must be None/correct",
                    result),
                Image = new Bitmap(image)
            });
        }
    }

    private static string Describe(
        string requirement,
        ClassificationResult result)
    {
        return String.Format(
            CultureInfo.InvariantCulture,
            "{0}; actual={1}/{2}; confidence={3:0.000}; redPixels={4}",
            requirement,
            result.IsCorrect ? "correct" : "incorrect",
            result.MarkKind,
            result.Confidence,
            result.RedPixelCount);
    }

    private static Bitmap CreateMarkedSample(
        MarkShape shape,
        int penWidth,
        Degradation degradation)
    {
        using (Bitmap original = CreateBasePage())
        {
            using (Graphics graphics = Graphics.FromImage(original))
            using (Pen pen = CreateTeacherPen(penWidth))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                DrawMark(graphics, pen, shape, 214, 125);
            }
            return ApplyDegradation(original, degradation);
        }
    }

    private static Bitmap CreateBlankSample(Degradation degradation)
    {
        using (Bitmap original = CreateBasePage())
        {
            return ApplyDegradation(original, degradation);
        }
    }

    private static Bitmap CreateRealInkSample(
        MarkShape shape,
        int penWidth,
        Color ink,
        bool compact)
    {
        using (Bitmap original = CreateBasePage())
        {
            using (Graphics graphics = Graphics.FromImage(original))
            using (var pen = new Pen(ink, penWidth))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                if (compact)
                {
                    DrawCompactMark(
                        graphics,
                        pen,
                        shape,
                        214,
                        125);
                }
                else
                {
                    DrawMark(
                        graphics,
                        pen,
                        shape,
                        214,
                        125);
                }
            }
            return JpegRoundTrip(original, 60L);
        }
    }

    private static Bitmap CreateWarmShadowSample()
    {
        using (Bitmap original = CreateBasePage())
        {
            using (Graphics graphics = Graphics.FromImage(original))
            using (var brush = new LinearGradientBrush(
                new Rectangle(130, 95, 150, 60),
                Color.FromArgb(250, 244, 238),
                Color.FromArgb(239, 220, 211),
                LinearGradientMode.Horizontal))
            {
                graphics.FillRectangle(brush, 130, 95, 150, 60);
            }
            return JpegRoundTrip(original, 55L);
        }
    }

    private static Bitmap CreatePrintedRedSample(
        Degradation degradation,
        bool includeTeacherCross,
        out RedSuppressionMask suppressionMask)
    {
        using (Bitmap original = CreateBasePage())
        {
            using (Graphics graphics = Graphics.FromImage(original))
            using (var printPen = new Pen(
                Color.FromArgb(198, 48, 58),
                2.0F))
            using (var teacherPen = CreateTeacherPen(1))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.DrawEllipse(printPen, 26, 29, 54, 30);
                graphics.DrawLine(printPen, 34, 44, 72, 44);
                if (includeTeacherCross)
                {
                    DrawMark(
                        graphics,
                        teacherPen,
                        MarkShape.Cross,
                        214,
                        125);
                }
            }

            Bitmap processed = ApplyDegradation(original, degradation);
            double scaleX = processed.Width / (double)CanvasWidth;
            double scaleY = processed.Height / (double)CanvasHeight;
            int left = Math.Max(0, (int)Math.Floor(20 * scaleX));
            int top = Math.Max(0, (int)Math.Floor(23 * scaleY));
            int right = Math.Min(
                processed.Width,
                (int)Math.Ceiling(87 * scaleX));
            int bottom = Math.Min(
                processed.Height,
                (int)Math.Ceiling(66 * scaleY));
            byte[] mask = new byte[processed.Width * processed.Height];
            for (int y = top; y < bottom; y++)
            {
                for (int x = left; x < right; x++)
                {
                    mask[y * processed.Width + x] = 1;
                }
            }
            suppressionMask = new RedSuppressionMask(
                processed.Width,
                processed.Height,
                mask);
            return processed;
        }
    }

    private static Bitmap CreateBasePage()
    {
        var bitmap = new Bitmap(
            CanvasWidth,
            CanvasHeight,
            PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        using (var textFont = new Font(
            "Microsoft YaHei",
            14,
            FontStyle.Regular,
            GraphicsUnit.Pixel))
        using (var linePen = new Pen(Color.FromArgb(65, 65, 65), 1.0F))
        {
            graphics.Clear(Color.FromArgb(250, 249, 246));
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            // A photographed or scanned black glyph has grayscale edges.
            // ClearType is intentionally disabled because its RGB subpixels
            // model a monitor screenshot, not ink printed on paper.
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.DrawString(
                "1. Calculate and write the answer:",
                textFont,
                Brushes.Black,
                18,
                79);
            graphics.DrawLine(linePen, 22, 159, 335, 159);
            graphics.DrawLine(linePen, 22, 187, 285, 187);
        }
        return bitmap;
    }

    private static Pen CreateTeacherPen(int width)
    {
        Color ink = (width & 1) == 0
            ? Color.FromArgb(188, 24, 43)
            : Color.FromArgb(165, 30, 46);
        var pen = new Pen(ink, width);
        pen.StartCap = LineCap.Round;
        pen.EndCap = LineCap.Round;
        pen.LineJoin = LineJoin.Round;
        return pen;
    }

    private static void DrawMark(
        Graphics graphics,
        Pen pen,
        MarkShape shape,
        int x,
        int y)
    {
        switch (shape)
        {
            case MarkShape.Tick:
                graphics.DrawLine(pen, x - 44, y - 4, x - 17, y + 24);
                graphics.DrawLine(pen, x - 17, y + 24, x + 50, y - 47);
                break;
            case MarkShape.Cross:
                graphics.DrawLine(pen, x - 43, y - 39, x + 43, y + 39);
                graphics.DrawLine(pen, x + 43, y - 39, x - 43, y + 39);
                break;
            case MarkShape.PartialTick:
                graphics.DrawLine(pen, x - 39, y - 5, x - 8, y + 27);
                break;
            case MarkShape.PartialCross:
                graphics.DrawLine(pen, x - 43, y - 39, x + 43, y + 39);
                break;
            case MarkShape.Circle:
                graphics.DrawEllipse(pen, x - 48, y - 43, 96, 82);
                break;
        }
    }

    private static void DrawCompactMark(
        Graphics graphics,
        Pen pen,
        MarkShape shape,
        int x,
        int y)
    {
        switch (shape)
        {
            case MarkShape.Tick:
                graphics.DrawLine(pen, x - 13, y, x - 4, y + 8);
                graphics.DrawLine(pen, x - 4, y + 8, x + 15, y - 14);
                break;
            case MarkShape.Cross:
                graphics.DrawLine(pen, x - 13, y - 12, x + 13, y + 12);
                graphics.DrawLine(pen, x + 13, y - 12, x - 13, y + 12);
                break;
            case MarkShape.PartialTick:
            case MarkShape.PartialCross:
                graphics.DrawLine(pen, x - 13, y - 12, x + 13, y + 12);
                break;
            case MarkShape.Circle:
                graphics.DrawEllipse(pen, x - 14, y - 12, 28, 24);
                break;
        }
    }

    private static Bitmap ApplyDegradation(
        Bitmap original,
        Degradation degradation)
    {
        if (degradation == Degradation.AntiAlias)
        {
            return new Bitmap(original);
        }
        if (degradation == Degradation.Jpeg)
        {
            return JpegRoundTrip(original, 48L);
        }

        int width = (int)Math.Round(original.Width * 0.70);
        int height = (int)Math.Round(original.Height * 0.70);
        using (var scaled = new Bitmap(
            width,
            height,
            PixelFormat.Format24bppRgb))
        {
            using (Graphics graphics = Graphics.FromImage(scaled))
            {
                graphics.Clear(Color.White);
                graphics.CompositingQuality =
                    CompositingQuality.HighQuality;
                graphics.InterpolationMode =
                    InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.DrawImage(
                    original,
                    new Rectangle(0, 0, width, height),
                    new Rectangle(
                        0,
                        0,
                        original.Width,
                        original.Height),
                    GraphicsUnit.Pixel);
            }
            return JpegRoundTrip(scaled, 55L);
        }
    }

    private static Bitmap JpegRoundTrip(Bitmap source, long quality)
    {
        ImageCodecInfo encoder = ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(item => item.FormatID == ImageFormat.Jpeg.Guid);
        using (var stream = new MemoryStream())
        {
            if (encoder == null)
            {
                source.Save(stream, ImageFormat.Jpeg);
            }
            else
            {
                using (var parameters = new EncoderParameters(1))
                {
                    parameters.Param[0] = new EncoderParameter(
                        System.Drawing.Imaging.Encoder.Quality,
                        quality);
                    source.Save(stream, encoder, parameters);
                }
            }
            stream.Position = 0;
            using (Image decoded = Image.FromStream(stream, true, true))
            {
                return new Bitmap(decoded);
            }
        }
    }

    private static void WriteDiagnostics(
        string outputDirectory,
        IList<Failure> failures)
    {
        if (String.IsNullOrWhiteSpace(outputDirectory))
        {
            return;
        }
        foreach (Failure failure in failures)
        {
            string safeName = new string(failure.Name.Select(character =>
                Path.GetInvalidFileNameChars().Contains(character)
                    ? '_'
                    : character).ToArray());
            string path = Path.Combine(outputDirectory, safeName + ".png");
            failure.Image.Save(path, ImageFormat.Png);
        }
        File.WriteAllLines(
            Path.Combine(outputDirectory, "failures.txt"),
            failures.Select(item => item.Name + ": " + item.Message).ToArray());
    }
}
