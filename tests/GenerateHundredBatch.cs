using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal static class GenerateHundredBatch
{
    private const int DefaultCount = 100;
    private const int DefaultSeed = 20260728;
    private const int PhotoWidth = 660;
    private const int PhotoHeight = 1160;

    private sealed class QuestionSpec
    {
        public string Number;
        public double X;
        public double Y;
        public double Width;
        public double Height;
        public float MarkX;
        public float MarkY;
    }

    private enum SyntheticMark
    {
        None = 0,
        Tick = 1,
        Cross = 2,
        PartialTick = 3,
        Circle = 4,
        QuestionMark = 5
    }

    private struct DoublePoint
    {
        public DoublePoint(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X;
        public double Y;
    }

    private static readonly QuestionSpec[] LegacyQuestions =
    {
        new QuestionSpec
        {
            Number = "7",
            X = 0.0,
            Y = 0.019,
            Width = 1.0,
            Height = 0.201,
            MarkX = 480,
            MarkY = 80
        },
        new QuestionSpec
        {
            Number = "7(1)",
            X = 0.0,
            Y = 0.220,
            Width = 1.0,
            Height = 0.031,
            MarkX = 480,
            MarkY = 243
        },
        new QuestionSpec
        {
            Number = "7(2)",
            X = 0.0,
            Y = 0.251,
            Width = 1.0,
            Height = 0.046,
            MarkX = 480,
            MarkY = 278
        },
        new QuestionSpec
        {
            Number = "7(3)",
            X = 0.0,
            Y = 0.297,
            Width = 1.0,
            Height = 0.057,
            MarkX = 480,
            MarkY = 334
        },
        new QuestionSpec
        {
            Number = "8",
            X = 0.0,
            Y = 0.354,
            Width = 1.0,
            Height = 0.134,
            MarkX = 480,
            MarkY = 425
        },
        new QuestionSpec
        {
            Number = "8(1)",
            X = 0.0,
            Y = 0.488,
            Width = 1.0,
            Height = 0.027,
            MarkX = 480,
            MarkY = 505
        },
        new QuestionSpec
        {
            Number = "8(2)",
            X = 0.0,
            Y = 0.515,
            Width = 1.0,
            Height = 0.189,
            MarkX = 480,
            MarkY = 570
        },
        new QuestionSpec
        {
            Number = "9",
            X = 0.0,
            Y = 0.704,
            Width = 1.0,
            Height = 0.188,
            MarkX = 480,
            MarkY = 780
        },
        new QuestionSpec
        {
            Number = "10",
            X = 0.0,
            Y = 0.892,
            Width = 1.0,
            Height = 0.108,
            MarkX = 480,
            MarkY = 960
        }
    };

    private static readonly QuestionSpec[] EightQuestionQuestions =
    {
        new QuestionSpec
        {
            Number = "1",
            X = 0.000,
            Y = 0.016,
            Width = 1.00,
            Height = 0.092,
            MarkX = 500,
            MarkY = 55
        },
        new QuestionSpec
        {
            Number = "2",
            X = 0.000,
            Y = 0.107,
            Width = 1.00,
            Height = 0.096,
            MarkX = 500,
            MarkY = 163
        },
        new QuestionSpec
        {
            Number = "3",
            X = 0.000,
            Y = 0.203,
            Width = 1.00,
            Height = 0.075,
            MarkX = 500,
            MarkY = 266
        },
        new QuestionSpec
        {
            Number = "4",
            X = 0.000,
            Y = 0.278,
            Width = 1.00,
            Height = 0.180,
            MarkX = 500,
            MarkY = 395
        },
        new QuestionSpec
        {
            Number = "5",
            X = 0.000,
            Y = 0.458,
            Width = 1.00,
            Height = 0.199,
            MarkX = 500,
            MarkY = 610
        },
        new QuestionSpec
        {
            Number = "6",
            X = 0.000,
            Y = 0.657,
            Width = 1.00,
            Height = 0.023,
            MarkX = 500,
            MarkY = 770
        },
        new QuestionSpec
        {
            Number = "6(1)",
            X = 0.000,
            Y = 0.680,
            Width = 1.00,
            Height = 0.042,
            MarkX = 500,
            MarkY = 803
        },
        new QuestionSpec
        {
            Number = "6(2)",
            X = 0.000,
            Y = 0.723,
            Width = 1.00,
            Height = 0.055,
            MarkX = 500,
            MarkY = 858
        },
        new QuestionSpec
        {
            Number = "7",
            X = 0.000,
            Y = 0.778,
            Width = 1.00,
            Height = 0.113,
            MarkX = 500,
            MarkY = 945
        },
        new QuestionSpec
        {
            Number = "8",
            X = 0.000,
            Y = 0.891,
            Width = 1.00,
            Height = 0.109,
            MarkX = 500,
            MarkY = 1075
        }
    };

    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine(
                "Usage: GenerateHundredBatch <template.png> <output-directory> [count] [seed]");
            return 2;
        }

        string templatePath = Path.GetFullPath(args[0]);
        string outputRoot = Path.GetFullPath(args[1]);
        int count = args.Length >= 3
            ? Int32.Parse(args[2], CultureInfo.InvariantCulture)
            : DefaultCount;
        int seed = args.Length >= 4
            ? Int32.Parse(args[3], CultureInfo.InvariantCulture)
            : DefaultSeed;
        if (!File.Exists(templatePath))
        {
            Console.Error.WriteLine("Template not found: " + templatePath);
            return 3;
        }
        if (count < 1 || count > 150)
        {
            Console.Error.WriteLine("Count must be between 1 and 150.");
            return 4;
        }

        Directory.CreateDirectory(outputRoot);
        string pagesDirectory = Path.Combine(outputRoot, "pages");
        Directory.CreateDirectory(pagesDirectory);
        string manifestPath = Path.Combine(outputRoot, "manifest.tsv");
        string copiedTemplatePath = Path.Combine(outputRoot, "template.png");

        using (var source = new Bitmap(templatePath))
        using (var normalizedTemplate = new Bitmap(
            source.Width,
            source.Height,
            PixelFormat.Format24bppRgb))
        {
            using (Graphics graphics = Graphics.FromImage(normalizedTemplate))
            {
                graphics.Clear(Color.White);
                graphics.DrawImageUnscaled(source, 0, 0);
            }
            normalizedTemplate.Save(copiedTemplatePath, ImageFormat.Png);
            string layoutName;
            QuestionSpec[] questions = SelectQuestions(
                normalizedTemplate.Width,
                normalizedTemplate.Height,
                out layoutName);

            var manifest = new StringBuilder();
            manifest.AppendLine(
                "Page\tQuestion\tMark\tExpectedCorrect\tX\tY\tWidth\tHeight" +
                "\tMarkX\tMarkY");
            var distribution = new Dictionary<SyntheticMark, int>();
            foreach (SyntheticMark mark in Enum.GetValues(typeof(SyntheticMark)))
            {
                distribution[mark] = 0;
            }

            for (int pageIndex = 0; pageIndex < count; pageIndex++)
            {
                var random = new Random(unchecked(seed + pageIndex * 7919));
                using (var markedPage = new Bitmap(normalizedTemplate))
                {
                    for (int questionIndex = 0;
                        questionIndex < questions.Length;
                        questionIndex++)
                    {
                        QuestionSpec question = questions[questionIndex];
                        SyntheticMark mark = (SyntheticMark)random.Next(0, 6);
                        distribution[mark]++;
                        DrawMark(markedPage, question, mark);
                        bool expectedCorrect =
                            mark == SyntheticMark.None ||
                            mark == SyntheticMark.Tick;
                        manifest.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "student-{0:D3}\t{1}\t{2}\t{3}\t{4:R}\t{5:R}" +
                            "\t{6:R}\t{7:R}\t{8:R}\t{9:R}\r\n",
                            pageIndex + 1,
                            question.Number,
                            mark,
                            expectedCorrect ? 1 : 0,
                            question.X,
                            question.Y,
                            question.Width,
                            question.Height,
                            question.MarkX / normalizedTemplate.Width,
                            question.MarkY / normalizedTemplate.Height);
                    }

                    DoublePoint[] corners = CreatePhotoCorners(
                        markedPage.Width,
                        markedPage.Height,
                        random);
                    double brightness = 0.86 + random.NextDouble() * 0.25;
                    double shadowStrength = 0.05 + random.NextDouble() * 0.17;
                    bool shadowFromLeft = (pageIndex & 1) == 0;
                    using (Bitmap photo = WarpPage(
                        markedPage,
                        corners,
                        brightness,
                        shadowStrength,
                        shadowFromLeft))
                    {
                        string outputPath = Path.Combine(
                            pagesDirectory,
                            String.Format(
                                CultureInfo.InvariantCulture,
                                "student-{0:D3}.jpg",
                                pageIndex + 1));
                        SaveJpeg(photo, outputPath, 90L);
                    }
                }
            }

            File.WriteAllText(
                manifestPath,
                manifest.ToString(),
                new UTF8Encoding(true));
            Console.WriteLine(
                "generated={0}; seed={1}; layout={2}; questions={3}; " +
                "template={4}x{5}; photo={6}x{7}",
                count,
                seed,
                layoutName,
                questions.Length,
                normalizedTemplate.Width,
                normalizedTemplate.Height,
                PhotoWidth,
                PhotoHeight);
            Console.WriteLine(
                "marks: none={0}; tick={1}; cross={2}; partial={3}; circle={4}; question={5}",
                distribution[SyntheticMark.None],
                distribution[SyntheticMark.Tick],
                distribution[SyntheticMark.Cross],
                distribution[SyntheticMark.PartialTick],
                distribution[SyntheticMark.Circle],
                distribution[SyntheticMark.QuestionMark]);
            Console.WriteLine("template=" + copiedTemplatePath);
            Console.WriteLine("pages=" + pagesDirectory);
            Console.WriteLine("manifest=" + manifestPath);
        }
        return 0;
    }

    private static QuestionSpec[] SelectQuestions(
        int width,
        int height,
        out string layoutName)
    {
        double aspect = height / (double)Math.Max(1, width);
        if (aspect >= 2.02)
        {
            layoutName = "questions-1-to-8-with-6-subitems";
            return EightQuestionQuestions;
        }
        layoutName = "questions-7-to-10";
        return LegacyQuestions;
    }

    private static void DrawMark(
        Bitmap page,
        QuestionSpec question,
        SyntheticMark mark)
    {
        if (mark == SyntheticMark.None)
        {
            return;
        }

        float availableHeight = (float)(question.Height * page.Height);
        float scale = Math.Max(
            0.72f,
            Math.Min(1.0f, availableHeight / 34.0f));
        using (Graphics graphics = Graphics.FromImage(page))
        using (var pen = new Pen(
            Color.FromArgb(232, 28, 48),
            4.4f * scale))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            float x = question.MarkX;
            float y = question.MarkY;
            switch (mark)
            {
                case SyntheticMark.Tick:
                    graphics.DrawLine(
                        pen,
                        x - 11 * scale,
                        y,
                        x - 3 * scale,
                        y + 8 * scale);
                    graphics.DrawLine(
                        pen,
                        x - 3 * scale,
                        y + 8 * scale,
                        x + 15 * scale,
                        y - 11 * scale);
                    break;
                case SyntheticMark.Cross:
                    graphics.DrawLine(
                        pen,
                        x - 11 * scale,
                        y - 10 * scale,
                        x + 11 * scale,
                        y + 10 * scale);
                    graphics.DrawLine(
                        pen,
                        x + 11 * scale,
                        y - 10 * scale,
                        x - 11 * scale,
                        y + 10 * scale);
                    break;
                case SyntheticMark.PartialTick:
                    graphics.DrawLine(
                        pen,
                        x - 8 * scale,
                        y - 8 * scale,
                        x + 10 * scale,
                        y + 10 * scale);
                    break;
                case SyntheticMark.Circle:
                    graphics.DrawEllipse(
                        pen,
                        x - 13 * scale,
                        y - 11 * scale,
                        27 * scale,
                        23 * scale);
                    break;
                case SyntheticMark.QuestionMark:
                    using (var font = new Font(
                        "Microsoft YaHei",
                        22 * scale,
                        FontStyle.Bold,
                        GraphicsUnit.Pixel))
                    using (var brush = new SolidBrush(pen.Color))
                    {
                        graphics.DrawString(
                            "?",
                            font,
                            brush,
                            x - 8 * scale,
                            y - 15 * scale,
                            StringFormat.GenericTypographic);
                    }
                    break;
            }
        }
    }

    private static DoublePoint[] CreatePhotoCorners(
        int sourceWidth,
        int sourceHeight,
        Random random)
    {
        double scale = 0.91 + random.NextDouble() * 0.075;
        double angle = (-2.7 + random.NextDouble() * 5.4) *
            Math.PI / 180.0;
        double centerX = PhotoWidth * 0.5 +
            (-9.0 + random.NextDouble() * 18.0);
        double centerY = PhotoHeight * 0.5 +
            (-8.0 + random.NextDouble() * 16.0);
        double halfWidth = sourceWidth * scale * 0.5;
        double halfHeight = sourceHeight * scale * 0.5;
        var corners = new[]
        {
            Rotate(-halfWidth, -halfHeight, centerX, centerY, angle),
            Rotate(halfWidth, -halfHeight, centerX, centerY, angle),
            Rotate(halfWidth, halfHeight, centerX, centerY, angle),
            Rotate(-halfWidth, halfHeight, centerX, centerY, angle)
        };

        // Independent corner offsets create a mild, deterministic projective
        // skew rather than only an affine rotation/shear.
        double perspective = 5.0 + random.NextDouble() * 8.0;
        corners[0].X += -perspective + random.NextDouble() * 5.0;
        corners[0].Y += random.NextDouble() * 6.0;
        corners[1].X += perspective - random.NextDouble() * 5.0;
        corners[1].Y += -4.0 + random.NextDouble() * 8.0;
        corners[2].X += -perspective * 0.45 + random.NextDouble() * 5.0;
        corners[2].Y += -3.0 + random.NextDouble() * 6.0;
        corners[3].X += perspective * 0.45 - random.NextDouble() * 5.0;
        corners[3].Y += -3.0 + random.NextDouble() * 6.0;
        return corners;
    }

    private static DoublePoint Rotate(
        double x,
        double y,
        double centerX,
        double centerY,
        double angle)
    {
        double cosine = Math.Cos(angle);
        double sine = Math.Sin(angle);
        return new DoublePoint(
            centerX + x * cosine - y * sine,
            centerY + x * sine + y * cosine);
    }

    private static Bitmap WarpPage(
        Bitmap source,
        DoublePoint[] destinationCorners,
        double brightness,
        double shadowStrength,
        bool shadowFromLeft)
    {
        double[] transform = SolveDestinationToSource(
            destinationCorners,
            source.Width,
            source.Height);
        if (transform == null)
        {
            throw new InvalidOperationException(
                "Could not create the synthetic perspective transform.");
        }

        using (var source24 = new Bitmap(
            source.Width,
            source.Height,
            PixelFormat.Format24bppRgb))
        {
            using (Graphics graphics = Graphics.FromImage(source24))
            {
                graphics.Clear(Color.White);
                graphics.DrawImageUnscaled(source, 0, 0);
            }

            var output = new Bitmap(
                PhotoWidth,
                PhotoHeight,
                PixelFormat.Format24bppRgb);
            Rectangle sourceRectangle = new Rectangle(
                0,
                0,
                source24.Width,
                source24.Height);
            Rectangle outputRectangle = new Rectangle(
                0,
                0,
                output.Width,
                output.Height);
            BitmapData sourceData = source24.LockBits(
                sourceRectangle,
                ImageLockMode.ReadOnly,
                PixelFormat.Format24bppRgb);
            BitmapData outputData = output.LockBits(
                outputRectangle,
                ImageLockMode.WriteOnly,
                PixelFormat.Format24bppRgb);
            try
            {
                int sourceLength = Math.Abs(sourceData.Stride) * source24.Height;
                int outputLength = Math.Abs(outputData.Stride) * output.Height;
                var sourceBytes = new byte[sourceLength];
                var outputBytes = new byte[outputLength];
                Marshal.Copy(sourceData.Scan0, sourceBytes, 0, sourceLength);

                int background = 205;
                for (int y = 0; y < output.Height; y++)
                {
                    int row = y * outputData.Stride;
                    int vertical = (int)Math.Round(
                        8.0 * y / Math.Max(1.0, output.Height - 1.0));
                    byte value = (byte)Math.Max(
                        0,
                        Math.Min(255, background - vertical));
                    for (int x = 0; x < output.Width; x++)
                    {
                        int offset = row + x * 3;
                        outputBytes[offset] = value;
                        outputBytes[offset + 1] = value;
                        outputBytes[offset + 2] = value;
                    }
                }

                int minimumX = Math.Max(
                    0,
                    (int)Math.Floor(MinimumX(destinationCorners)) - 2);
                int maximumX = Math.Min(
                    output.Width - 1,
                    (int)Math.Ceiling(MaximumX(destinationCorners)) + 2);
                int minimumY = Math.Max(
                    0,
                    (int)Math.Floor(MinimumY(destinationCorners)) - 2);
                int maximumY = Math.Min(
                    output.Height - 1,
                    (int)Math.Ceiling(MaximumY(destinationCorners)) + 2);

                for (int y = minimumY; y <= maximumY; y++)
                {
                    int outputRow = y * outputData.Stride;
                    for (int x = minimumX; x <= maximumX; x++)
                    {
                        double denominator =
                            transform[6] * x +
                            transform[7] * y +
                            1.0;
                        if (Math.Abs(denominator) < 1e-9)
                        {
                            continue;
                        }
                        double sourceX = (
                            transform[0] * x +
                            transform[1] * y +
                            transform[2]) / denominator;
                        double sourceY = (
                            transform[3] * x +
                            transform[4] * y +
                            transform[5]) / denominator;
                        if (sourceX < 0.0 ||
                            sourceY < 0.0 ||
                            sourceX > source24.Width - 1.001 ||
                            sourceY > source24.Height - 1.001)
                        {
                            continue;
                        }

                        int left = (int)sourceX;
                        int top = (int)sourceY;
                        int right = Math.Min(source24.Width - 1, left + 1);
                        int bottom = Math.Min(source24.Height - 1, top + 1);
                        double horizontal = sourceX - left;
                        double vertical = sourceY - top;
                        int topLeft = top * sourceData.Stride + left * 3;
                        int topRight = top * sourceData.Stride + right * 3;
                        int bottomLeft = bottom * sourceData.Stride + left * 3;
                        int bottomRight = bottom * sourceData.Stride + right * 3;
                        double normalizedX =
                            sourceX / Math.Max(1.0, source24.Width - 1.0);
                        double shadowCoordinate = shadowFromLeft
                            ? 1.0 - normalizedX
                            : normalizedX;
                        double shade = brightness * (
                            1.0 -
                            shadowStrength *
                            shadowCoordinate *
                            shadowCoordinate);
                        int destination = outputRow + x * 3;
                        for (int channel = 0; channel < 3; channel++)
                        {
                            double topValue =
                                sourceBytes[topLeft + channel] * (1.0 - horizontal) +
                                sourceBytes[topRight + channel] * horizontal;
                            double bottomValue =
                                sourceBytes[bottomLeft + channel] * (1.0 - horizontal) +
                                sourceBytes[bottomRight + channel] * horizontal;
                            double sampled =
                                (topValue * (1.0 - vertical) +
                                 bottomValue * vertical) *
                                shade;
                            outputBytes[destination + channel] = (byte)Math.Max(
                                0,
                                Math.Min(255, (int)Math.Round(sampled)));
                        }
                    }
                }
                Marshal.Copy(outputBytes, 0, outputData.Scan0, outputLength);
            }
            finally
            {
                source24.UnlockBits(sourceData);
                output.UnlockBits(outputData);
            }
            return output;
        }
    }

    private static double[] SolveDestinationToSource(
        DoublePoint[] destination,
        int sourceWidth,
        int sourceHeight)
    {
        var source = new[]
        {
            new DoublePoint(0, 0),
            new DoublePoint(sourceWidth - 1.0, 0),
            new DoublePoint(sourceWidth - 1.0, sourceHeight - 1.0),
            new DoublePoint(0, sourceHeight - 1.0)
        };
        var matrix = new double[8, 9];
        for (int index = 0; index < 4; index++)
        {
            double x = destination[index].X;
            double y = destination[index].Y;
            double u = source[index].X;
            double v = source[index].Y;
            int first = index * 2;
            matrix[first, 0] = x;
            matrix[first, 1] = y;
            matrix[first, 2] = 1.0;
            matrix[first, 6] = -u * x;
            matrix[first, 7] = -u * y;
            matrix[first, 8] = u;
            matrix[first + 1, 3] = x;
            matrix[first + 1, 4] = y;
            matrix[first + 1, 5] = 1.0;
            matrix[first + 1, 6] = -v * x;
            matrix[first + 1, 7] = -v * y;
            matrix[first + 1, 8] = v;
        }

        for (int column = 0; column < 8; column++)
        {
            int pivot = column;
            double pivotValue = Math.Abs(matrix[pivot, column]);
            for (int row = column + 1; row < 8; row++)
            {
                double candidate = Math.Abs(matrix[row, column]);
                if (candidate > pivotValue)
                {
                    pivot = row;
                    pivotValue = candidate;
                }
            }
            if (pivotValue < 1e-12)
            {
                return null;
            }
            if (pivot != column)
            {
                for (int entry = column; entry < 9; entry++)
                {
                    double temporary = matrix[column, entry];
                    matrix[column, entry] = matrix[pivot, entry];
                    matrix[pivot, entry] = temporary;
                }
            }

            double divisor = matrix[column, column];
            for (int entry = column; entry < 9; entry++)
            {
                matrix[column, entry] /= divisor;
            }
            for (int row = 0; row < 8; row++)
            {
                if (row == column)
                {
                    continue;
                }
                double factor = matrix[row, column];
                for (int entry = column; entry < 9; entry++)
                {
                    matrix[row, entry] -= factor * matrix[column, entry];
                }
            }
        }

        var result = new double[8];
        for (int index = 0; index < result.Length; index++)
        {
            result[index] = matrix[index, 8];
        }
        return result;
    }

    private static double MinimumX(DoublePoint[] points)
    {
        double value = points[0].X;
        for (int index = 1; index < points.Length; index++)
        {
            value = Math.Min(value, points[index].X);
        }
        return value;
    }

    private static double MaximumX(DoublePoint[] points)
    {
        double value = points[0].X;
        for (int index = 1; index < points.Length; index++)
        {
            value = Math.Max(value, points[index].X);
        }
        return value;
    }

    private static double MinimumY(DoublePoint[] points)
    {
        double value = points[0].Y;
        for (int index = 1; index < points.Length; index++)
        {
            value = Math.Min(value, points[index].Y);
        }
        return value;
    }

    private static double MaximumY(DoublePoint[] points)
    {
        double value = points[0].Y;
        for (int index = 1; index < points.Length; index++)
        {
            value = Math.Max(value, points[index].Y);
        }
        return value;
    }

    private static void SaveJpeg(Bitmap bitmap, string path, long quality)
    {
        ImageCodecInfo encoder = null;
        foreach (ImageCodecInfo candidate in ImageCodecInfo.GetImageEncoders())
        {
            if (candidate.FormatID == ImageFormat.Jpeg.Guid)
            {
                encoder = candidate;
                break;
            }
        }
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
}
