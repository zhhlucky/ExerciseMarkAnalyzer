using ExerciseMarkAnalyzer.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;

internal static class ConsensusErosionGuard
{
    private const int PageWidth = 531;
    private const int PageHeight = 1015;
    private const int DefaultSamplesPerShape = 32;
    private const double DefaultStableFraction = 0.85;
    private const int MaximumSamples = 32;
    private const int DilationRadius = 1;
    private static double _stableFraction = DefaultStableFraction;

    private static readonly NormalizedRectangle GuardRegion =
        new NormalizedRectangle(0.35, 0.40, 0.30, 0.20);

    [DataContract]
    private sealed class ShapeReport
    {
        [DataMember(Order = 1)]
        public string Shape { get; set; }

        [DataMember(Order = 2)]
        public int Samples { get; set; }

        [DataMember(Order = 3)]
        public bool ExpectedCorrect { get; set; }

        [DataMember(Order = 4)]
        public int BaselineExpectedDecisionMatches { get; set; }

        [DataMember(Order = 5)]
        public int BaselineExpectedMarkMatches { get; set; }

        [DataMember(Order = 6)]
        public int ConsensusAcceptedSamples { get; set; }

        [DataMember(Order = 7)]
        public int ConsensusStablePixels { get; set; }

        [DataMember(Order = 8)]
        public int CasesWithSuppressedTeacherPixels { get; set; }

        [DataMember(Order = 9)]
        public long TotalSuppressedTeacherPixels { get; set; }

        [DataMember(Order = 10)]
        public double AverageSuppressedTeacherPixels { get; set; }

        [DataMember(Order = 11)]
        public int AfterExpectedDecisionMatches { get; set; }

        [DataMember(Order = 12)]
        public int AfterExpectedMarkMatches { get; set; }

        [DataMember(Order = 13)]
        public int DecisionFlips { get; set; }

        [DataMember(Order = 14)]
        public int MarkRecognitionChanges { get; set; }

        [DataMember(Order = 15)]
        public int ErasedToNone { get; set; }

        [DataMember(Order = 16)]
        public bool TeacherMarkPreservationPassed { get; set; }

        [DataMember(Order = 17)]
        public bool DecisionSafetyPassed { get; set; }

        [DataMember(Order = 18)]
        public long PageArtworkStablePixels { get; set; }

        [DataMember(Order = 19)]
        public int PageArtworkCasesWithSuppressedTeacherPixels { get; set; }

        [DataMember(Order = 20)]
        public long PageArtworkTotalSuppressedTeacherPixels { get; set; }

        [DataMember(Order = 21)]
        public int PageArtworkAfterExpectedDecisionMatches { get; set; }

        [DataMember(Order = 22)]
        public int PageArtworkAfterExpectedMarkMatches { get; set; }

        [DataMember(Order = 23)]
        public int PageArtworkDecisionFlips { get; set; }

        [DataMember(Order = 24)]
        public int PageArtworkMarkRecognitionChanges { get; set; }

        [DataMember(Order = 25)]
        public int PageArtworkErasedToNone { get; set; }

        [DataMember(Order = 26)]
        public bool PageArtworkTeacherMarkPreservationPassed { get; set; }

        [DataMember(Order = 27)]
        public bool PageArtworkDecisionSafetyPassed { get; set; }
    }

    [DataContract]
    private sealed class GuardReport
    {
        public GuardReport()
        {
            Shapes = new List<ShapeReport>();
        }

        [DataMember(Order = 1)]
        public DateTime GeneratedUtc { get; set; }

        [DataMember(Order = 2)]
        public int SamplesPerShape { get; set; }

        [DataMember(Order = 3)]
        public double StableFraction { get; set; }

        [DataMember(Order = 4)]
        public int MaximumSamples { get; set; }

        [DataMember(Order = 5)]
        public int DilationRadius { get; set; }

        [DataMember(Order = 6)]
        public List<ShapeReport> Shapes { get; set; }

        [DataMember(Order = 7)]
        public bool TeacherMarkPreservationPassed { get; set; }

        [DataMember(Order = 8)]
        public bool DecisionSafetyPassed { get; set; }
    }

    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine(
                "Usage: ConsensusErosionGuard <output-directory> " +
                "<report.json> [samples-per-shape] [stable-fraction]");
            return 2;
        }

        string outputDirectory = Path.GetFullPath(args[0]);
        string reportPath = Path.GetFullPath(args[1]);
        int samples = args.Length < 3
            ? DefaultSamplesPerShape
            : Int32.Parse(args[2], CultureInfo.InvariantCulture);
        _stableFraction = args.Length < 4
            ? DefaultStableFraction
            : Double.Parse(args[3], CultureInfo.InvariantCulture);
        if (_stableFraction <= 0.0 || _stableFraction > 1.0)
        {
            Console.Error.WriteLine(
                "The stable fraction must be greater than 0 and at most 1.");
            return 4;
        }
        if (samples < 32)
        {
            Console.Error.WriteLine(
                "The erosion guard requires at least 32 samples per shape.");
            return 3;
        }
        Directory.CreateDirectory(outputDirectory);
        string reportDirectory = Path.GetDirectoryName(reportPath);
        if (!String.IsNullOrWhiteSpace(reportDirectory))
        {
            Directory.CreateDirectory(reportDirectory);
        }

        var report = new GuardReport
        {
            GeneratedUtc = DateTime.UtcNow,
            SamplesPerShape = samples,
            StableFraction = _stableFraction,
            MaximumSamples = MaximumSamples,
            DilationRadius = DilationRadius
        };
        report.Shapes.Add(EvaluateShape(
            "Cross",
            false,
            RedMarkKind.Cross,
            Path.Combine(outputDirectory, "cross"),
            samples,
            DrawCross));
        report.Shapes.Add(EvaluateShape(
            "Tick",
            true,
            RedMarkKind.Tick,
            Path.Combine(outputDirectory, "tick"),
            samples,
            DrawTick));
        report.Shapes.Add(EvaluateShape(
            "Circle",
            false,
            RedMarkKind.Circle,
            Path.Combine(outputDirectory, "circle"),
            samples,
            DrawCircle));
        report.Shapes.Add(EvaluateShape(
            "QuestionMark",
            false,
            RedMarkKind.QuestionMark,
            Path.Combine(outputDirectory, "question-mark"),
            samples,
            DrawQuestionMark));
        report.Shapes.Add(EvaluateShape(
            "PartialTick",
            false,
            RedMarkKind.PartialTickOrCross,
            Path.Combine(outputDirectory, "partial-tick"),
            samples,
            DrawPartialTick));
        report.Shapes.Add(EvaluateShape(
            "CrossDenseInk",
            false,
            RedMarkKind.Cross,
            Path.Combine(outputDirectory, "cross-dense-ink"),
            samples,
            DrawDenseCross));
        report.Shapes.Add(EvaluateShape(
            "TickDenseInk",
            true,
            RedMarkKind.Tick,
            Path.Combine(outputDirectory, "tick-dense-ink"),
            samples,
            DrawDenseTick));
        report.Shapes.Add(EvaluateShape(
            "SmallTickDenseInk",
            true,
            RedMarkKind.Tick,
            Path.Combine(outputDirectory, "small-tick-dense-ink"),
            samples,
            DrawSmallDenseTick));
        report.Shapes.Add(EvaluateShape(
            "SmallPartialTickDenseInk",
            false,
            RedMarkKind.OtherErrorMark,
            Path.Combine(
                outputDirectory,
                "small-partial-tick-dense-ink"),
            samples,
            DrawSmallDensePartialTick));
        report.Shapes.Add(EvaluateShape(
            "SmallCircleDenseInk",
            false,
            RedMarkKind.Circle,
            Path.Combine(outputDirectory, "small-circle-dense-ink"),
            samples,
            DrawSmallDenseCircle));
        report.Shapes.Add(EvaluateShape(
            "SmallQuestionMarkDenseInk",
            false,
            RedMarkKind.QuestionMark,
            Path.Combine(
                outputDirectory,
                "small-question-mark-dense-ink"),
            samples,
            DrawSmallDenseQuestionMark));
        report.TeacherMarkPreservationPassed = report.Shapes.All(
            item => item.TeacherMarkPreservationPassed);
        report.DecisionSafetyPassed = report.Shapes.All(
            item => item.DecisionSafetyPassed);

        WriteReport(reportPath, report);
        Console.WriteLine(
            "consensus-erosion-guard: samples-per-shape={0}; " +
            "stable-fraction={1:0.00}; preservation={2}; decision-safety={3}",
            samples,
            _stableFraction,
            report.TeacherMarkPreservationPassed ? "PASS" : "FAIL",
            report.DecisionSafetyPassed ? "PASS" : "FAIL");
        foreach (ShapeReport shape in report.Shapes)
        {
            Console.WriteLine(
                "shape={0}; baseline-decision={1}/{2}; " +
                "baseline-mark={3}/{2}; stable-pixels={4}; " +
                "suppressed-cases={5}/{2}; avg-suppressed={6:0.0}; " +
                "after-decision={7}/{2}; after-mark={8}/{2}; " +
                "decision-flips={9}; mark-changes={10}; erased-none={11}",
                shape.Shape,
                shape.BaselineExpectedDecisionMatches,
                shape.Samples,
                shape.BaselineExpectedMarkMatches,
                shape.ConsensusStablePixels,
                shape.CasesWithSuppressedTeacherPixels,
                shape.AverageSuppressedTeacherPixels,
                shape.AfterExpectedDecisionMatches,
                shape.AfterExpectedMarkMatches,
                shape.DecisionFlips,
                shape.MarkRecognitionChanges,
                shape.ErasedToNone);
            Console.WriteLine(
                "page-artwork-shape={0}; stable-pixels-total={1}; " +
                "suppressed-cases={2}/{3}; after-decision={4}/{3}; " +
                "after-mark={5}/{3}; decision-flips={6}; " +
                "mark-changes={7}; erased-none={8}; preservation={9}; " +
                "decision-safety={10}",
                shape.Shape,
                shape.PageArtworkStablePixels,
                shape.PageArtworkCasesWithSuppressedTeacherPixels,
                shape.Samples,
                shape.PageArtworkAfterExpectedDecisionMatches,
                shape.PageArtworkAfterExpectedMarkMatches,
                shape.PageArtworkDecisionFlips,
                shape.PageArtworkMarkRecognitionChanges,
                shape.PageArtworkErasedToNone,
                shape.PageArtworkTeacherMarkPreservationPassed
                    ? "PASS"
                    : "FAIL",
                shape.PageArtworkDecisionSafetyPassed
                    ? "PASS"
                    : "FAIL");
        }
        Console.WriteLine("guard-report=" + reportPath);

        // Teacher-mark erosion invalidates the production comparison, so any
        // preservation or decision-safety failure is a hard test failure.
        return report.TeacherMarkPreservationPassed &&
               report.DecisionSafetyPassed
            ? 0
            : 6;
    }

    private static ShapeReport EvaluateShape(
        string shape,
        bool expectedCorrect,
        RedMarkKind expectedMark,
        string directory,
        int samples,
        Action<Graphics> draw)
    {
        Directory.CreateDirectory(directory);
        var paths = new List<string>();
        for (int index = 0; index < samples; index++)
        {
            string path = Path.Combine(
                directory,
                String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}-{1:000}.jpg",
                    shape.ToLowerInvariant(),
                    index + 1));
            using (var bitmap = new Bitmap(
                PageWidth,
                PageHeight,
                PixelFormat.Format24bppRgb))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.White);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                draw(graphics);
                SaveJpeg(bitmap, path, 88L);
            }
            paths.Add(path);
        }

        BatchPrintedRedMaskReport maskReport;
        RedSuppressionMask mask = BatchPrintedRedMask.Build(
            paths,
            MaximumSamples,
            _stableFraction,
            DilationRadius,
            CancellationToken.None,
            out maskReport);
        if (mask == null)
        {
            throw new InvalidOperationException(
                "The erosion guard could not build a consensus mask.");
        }

        var report = new ShapeReport
        {
            Shape = shape,
            Samples = samples,
            ExpectedCorrect = expectedCorrect,
            ConsensusAcceptedSamples = maskReport.AcceptedSampleCount,
            ConsensusStablePixels = maskReport.StablePixelCount
        };
        foreach (string path in paths)
        {
            using (Bitmap bitmap = LoadBitmapUnlocked(path))
            {
                ClassificationResult before = MarkClassifier.Classify(
                    bitmap,
                    GuardRegion);
                RedMaskResult suppressed = RedMaskExtractor.Extract(
                    bitmap,
                    GuardRegion,
                    mask,
                    DilationRadius);
                ClassificationResult after = MarkClassifier.Classify(
                    suppressed);
                BatchPrintedRedMaskReport pageArtworkReport;
                RedSuppressionMask pageArtworkMask =
                    BatchPrintedRedMask.BuildPageArtworkMask(
                        bitmap,
                        DilationRadius,
                        out pageArtworkReport);
                RedMaskResult pageArtworkSuppressed =
                    RedMaskExtractor.Extract(
                        bitmap,
                        GuardRegion,
                        pageArtworkMask,
                        DilationRadius);
                ClassificationResult pageArtworkAfter =
                    MarkClassifier.Classify(pageArtworkSuppressed);

                if (IsExpectedDecision(before, expectedCorrect))
                {
                    report.BaselineExpectedDecisionMatches++;
                }
                if (before.MarkKind == expectedMark)
                {
                    report.BaselineExpectedMarkMatches++;
                }
                if (suppressed.SuppressedPixelCount > 0)
                {
                    report.CasesWithSuppressedTeacherPixels++;
                    report.TotalSuppressedTeacherPixels +=
                        suppressed.SuppressedPixelCount;
                }
                if (IsExpectedDecision(after, expectedCorrect))
                {
                    report.AfterExpectedDecisionMatches++;
                }
                if (after.MarkKind == expectedMark)
                {
                    report.AfterExpectedMarkMatches++;
                }
                if (before.Decision != after.Decision)
                {
                    report.DecisionFlips++;
                }
                if (before.MarkKind != after.MarkKind)
                {
                    report.MarkRecognitionChanges++;
                }
                if (after.MarkKind == RedMarkKind.None)
                {
                    report.ErasedToNone++;
                }
                report.PageArtworkStablePixels +=
                    pageArtworkReport.StablePixelCount;
                if (pageArtworkSuppressed.SuppressedPixelCount > 0)
                {
                    report.PageArtworkCasesWithSuppressedTeacherPixels++;
                    report.PageArtworkTotalSuppressedTeacherPixels +=
                        pageArtworkSuppressed.SuppressedPixelCount;
                }
                if (IsExpectedDecision(
                    pageArtworkAfter,
                    expectedCorrect))
                {
                    report.PageArtworkAfterExpectedDecisionMatches++;
                }
                if (pageArtworkAfter.MarkKind == expectedMark)
                {
                    report.PageArtworkAfterExpectedMarkMatches++;
                }
                if (before.Decision != pageArtworkAfter.Decision)
                {
                    report.PageArtworkDecisionFlips++;
                }
                if (before.MarkKind != pageArtworkAfter.MarkKind)
                {
                    report.PageArtworkMarkRecognitionChanges++;
                }
                if (pageArtworkAfter.MarkKind == RedMarkKind.None)
                {
                    report.PageArtworkErasedToNone++;
                }
            }
        }
        report.AverageSuppressedTeacherPixels = samples == 0
            ? 0.0
            : report.TotalSuppressedTeacherPixels / (double)samples;
        bool batchTeacherMarkPreservationPassed =
            report.CasesWithSuppressedTeacherPixels == 0 &&
            report.MarkRecognitionChanges == 0;
        bool batchDecisionSafetyPassed =
            report.AfterExpectedDecisionMatches == samples;
        report.PageArtworkTeacherMarkPreservationPassed =
            report.PageArtworkCasesWithSuppressedTeacherPixels == 0 &&
            report.PageArtworkMarkRecognitionChanges == 0;
        report.PageArtworkDecisionSafetyPassed =
            report.PageArtworkAfterExpectedDecisionMatches == samples;
        report.TeacherMarkPreservationPassed =
            batchTeacherMarkPreservationPassed &&
            report.PageArtworkTeacherMarkPreservationPassed;
        report.DecisionSafetyPassed =
            batchDecisionSafetyPassed &&
            report.PageArtworkDecisionSafetyPassed;
        return report;
    }

    private static bool IsExpectedDecision(
        ClassificationResult classification,
        bool expectedCorrect)
    {
        return classification.Decision != QuestionDecision.Unknown &&
               classification.IsCorrect == expectedCorrect;
    }

    private static void DrawCross(Graphics graphics)
    {
        using (var pen = CreatePen())
        {
            graphics.DrawLine(pen, 226, 468, 306, 548);
            graphics.DrawLine(pen, 306, 468, 226, 548);
        }
    }

    private static void DrawTick(Graphics graphics)
    {
        using (var pen = CreatePen())
        {
            graphics.DrawLines(
                pen,
                new[]
                {
                    new Point(220, 515),
                    new Point(252, 548),
                    new Point(318, 460)
                });
        }
    }

    private static void DrawCircle(Graphics graphics)
    {
        using (var pen = CreatePen())
        {
            graphics.DrawEllipse(pen, 228, 470, 76, 76);
        }
    }

    private static void DrawQuestionMark(Graphics graphics)
    {
        using (var font = new Font(
            "Microsoft YaHei",
            72,
            FontStyle.Bold,
            GraphicsUnit.Pixel))
        using (var brush = new SolidBrush(
            Color.FromArgb(224, 28, 36)))
        {
            graphics.DrawString(
                "?",
                font,
                brush,
                238,
                458,
                StringFormat.GenericTypographic);
        }
    }

    private static void DrawPartialTick(Graphics graphics)
    {
        using (var pen = CreatePen())
        {
            graphics.DrawLine(pen, 238, 480, 292, 536);
        }
    }

    private static void DrawDenseCross(Graphics graphics)
    {
        DrawDenseInkBackground(graphics);
        DrawCross(graphics);
    }

    private static void DrawDenseTick(Graphics graphics)
    {
        DrawDenseInkBackground(graphics);
        DrawTick(graphics);
    }

    private static void DrawSmallDenseTick(Graphics graphics)
    {
        DrawDenseInkBackground(graphics);
        using (var pen = CreatePen(4.0F))
        {
            graphics.DrawLines(
                pen,
                new[]
                {
                    new Point(244, 508),
                    new Point(256, 519),
                    new Point(289, 497)
                });
        }
    }

    private static void DrawSmallDensePartialTick(Graphics graphics)
    {
        DrawDenseInkBackground(graphics);
        using (var pen = CreatePen(4.0F))
        {
            graphics.DrawLine(pen, 247, 504, 280, 518);
        }
    }

    private static void DrawSmallDenseCircle(Graphics graphics)
    {
        DrawDenseInkBackground(graphics);
        using (var pen = CreatePen(4.0F))
        {
            graphics.DrawEllipse(pen, 253, 495, 26, 26);
        }
    }

    private static void DrawSmallDenseQuestionMark(Graphics graphics)
    {
        DrawDenseInkBackground(graphics);
        using (var font = new Font(
            "Microsoft YaHei",
            34,
            FontStyle.Bold,
            GraphicsUnit.Pixel))
        using (var brush = new SolidBrush(
            Color.FromArgb(224, 28, 36)))
        {
            graphics.DrawString(
                "?",
                font,
                brush,
                251,
                489,
                StringFormat.GenericTypographic);
        }
    }

    private static void DrawDenseInkBackground(Graphics graphics)
    {
        using (var pen = new Pen(Color.FromArgb(25, 25, 25), 2.2F))
        {
            for (int y = 462; y <= 552; y += 10)
            {
                graphics.DrawLine(pen, 210, y, 322, y);
            }
            for (int x = 214; x <= 318; x += 13)
            {
                graphics.DrawLine(pen, x, 458, x, 556);
            }
        }
    }

    private static Pen CreatePen()
    {
        return CreatePen(6.0F);
    }

    private static Pen CreatePen(float width)
    {
        var pen = new Pen(Color.FromArgb(224, 28, 36), width);
        pen.StartCap = LineCap.Round;
        pen.EndCap = LineCap.Round;
        pen.LineJoin = LineJoin.Round;
        return pen;
    }

    private static Bitmap LoadBitmapUnlocked(string path)
    {
        using (var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete))
        using (Image source = Image.FromStream(stream, true, true))
        {
            return new Bitmap(source);
        }
    }

    private static void SaveJpeg(Bitmap bitmap, string path, long quality)
    {
        ImageCodecInfo encoder = ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(item => item.FormatID == ImageFormat.Jpeg.Guid);
        if (encoder == null)
        {
            bitmap.Save(path, ImageFormat.Jpeg);
            return;
        }
        using (var parameters = new EncoderParameters(1))
        {
            parameters.Param[0] = new EncoderParameter(
                System.Drawing.Imaging.Encoder.Quality,
                quality);
            bitmap.Save(path, encoder, parameters);
        }
    }

    private static void WriteReport(string path, GuardReport report)
    {
        using (var output = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.Read))
        {
            var serializer = new DataContractJsonSerializer(
                typeof(GuardReport));
            serializer.WriteObject(output, report);
        }
    }
}
